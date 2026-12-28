using HultUI.Testing;
using Tmds.DBus.Protocol;
using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The Linux desktop's preferences from a settings portal of the test's own, on a D-Bus daemon of its
/// own: both the portal's settings and GNOME's, what changes, and a portal that is slow, old or not
/// there. Linux only (it needs dbus-daemon).
/// </summary>
public sealed class LinuxDesktopPreferencesTests
{
    private const string Appearance = LinuxDesktopPreferences.Appearance, Interface = LinuxDesktopPreferences.GnomeInterface,
        A11y = LinuxDesktopPreferences.GnomeA11y;

    /// <summary>With all the time a busy machine may take for the portal's first answer.</summary>
    private static LinuxDesktopPreferences On(PrivateBus bus, Action? changed = null) =>
        new(changed ?? (() => { }), bus.Address) { FirstAnswer = TimeSpan.FromSeconds(10) };

    [Fact]
    public void WithoutABus_NothingIsAskedFor()
    {
        using var preferences = new LinuxDesktopPreferences(() => { }, "");
        preferences.Start();

        Assert.Equal((false, false, 1f), (preferences.ReducedMotion, preferences.Contrast.IsHigh, preferences.TextScale));
        Assert.False(preferences.Update());
    }

    [Theory]
    // The portal's own.
    [InlineData(1u, null, null, null, true, false)]
    [InlineData(null, null, 1u, null, false, true)]
    [InlineData(0u, null, 0u, null, false, false)]
    // GNOME's: either saying so is enough, since an older portal has no reduced-motion.
    [InlineData(null, false, null, true, true, true)]
    [InlineData(0u, false, 0u, true, true, true)]
    [InlineData(0u, true, 0u, false, false, false)]
    public void ReadsThePortalsSettings_AndGnomes(uint? reducedMotion, bool? animations, uint? contrast, bool? highContrast, bool reduced, bool high)
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = new FakePortal();
        portal.Set(Interface, "font-name", "Cantarell 11");   // what nobody asked about
        if (reducedMotion is { } r) portal.Set(Appearance, "reduced-motion", r);
        if (contrast is { } c) portal.Set(Appearance, "contrast", c);
        if (animations is { } a) portal.Set(Interface, "enable-animations", a);
        if (highContrast is { } h) portal.Set(A11y, "high-contrast", h);
        portal.Set(Interface, "text-scaling-factor", 1.25);
        bus.Serve(LinuxDesktopPreferences.Service, portal);

        using var preferences = On(bus);
        Assert.Equal(reduced, preferences.ReducedMotion);
        Assert.Equal(high, preferences.Contrast.IsHigh);
        Assert.Null(preferences.Contrast.Colors);
        Assert.Equal(1.25f, preferences.TextScale);
        Assert.False(preferences.Update());   // read, and nothing changed since
    }

    [Fact]
    public void AChange_CallsBack_AndIsSeenFromTheNextUpdate()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxDesktopPreferences.Service, new FakePortal());
        using var called = new SemaphoreSlim(0);
        using var preferences = On(bus, () => called.Release());
        Assert.False(preferences.ReducedMotion);
        while (called.Wait(0)) { }

        portal.Change(Interface, "enable-animations", false);
        Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
        Assert.False(preferences.ReducedMotion);   // not under the app's feet
        Assert.True(preferences.Update());
        Assert.True(preferences.ReducedMotion);
        Assert.False(preferences.Update());

        // The portal now says the same in its own words: a change of its settings, not of what is asked for.
        portal.Change(Appearance, "reduced-motion", 1u);
        Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
        Assert.False(preferences.Update());

        portal.Change(A11y, "high-contrast", true);
        Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
        portal.Change(Interface, "text-scaling-factor", 1.5);
        Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(preferences.Update());
        Assert.Equal((true, 1.5f), (preferences.Contrast.IsHigh, preferences.TextScale));
    }

    /// <summary>SDL reads the colour scheme's signal only as it pumps events, so the loop is woken for it.</summary>
    [Fact]
    public void AChangeOfTheColourScheme_CallsBack_WithNothingNew()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var portal = bus.Serve(LinuxDesktopPreferences.Service, new FakePortal());
        using var called = new SemaphoreSlim(0);
        using var preferences = On(bus, () => called.Release());
        Assert.False(preferences.ReducedMotion);
        while (called.Wait(0)) { }

        portal.Change(Appearance, "color-scheme", 1u);

        Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
        Assert.False(preferences.Update());
    }

    /// <summary>A portal that takes its time holds the app up for a moment at most, and its answer is
    /// then a change. The moment is for the first property read alone: of the reads after it the quickest
    /// is timed, since a busy machine can hold any one of them up, and a wait of 250 ms would each.</summary>
    [Fact]
    public void ASlowPortal_IsWaitedForOnce_AndItsAnswerIsAChange()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        using var gate = new ManualResetEventSlim();
        var portal = new FakePortal { Gate = gate };
        portal.Set(Appearance, "contrast", 1u);
        bus.Serve(LinuxDesktopPreferences.Service, portal);
        using var called = new SemaphoreSlim(0);
        using var preferences = new LinuxDesktopPreferences(() => called.Release(), bus.Address);

        var waited = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(preferences.Contrast.IsHigh);
        Assert.InRange(waited.ElapsedMilliseconds, 200, 5000);
        long least = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            waited.Restart();
            Assert.False(preferences.ReducedMotion);
            least = Math.Min(least, waited.ElapsedMilliseconds);
        }
        Assert.InRange(least, 0, 200);

        gate.Set();
        Assert.True(called.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(preferences.Update());
        Assert.True(preferences.Contrast.IsHigh);
    }

    /// <summary>A bus with no portal on it, as in a container.</summary>
    [Fact]
    public void WithoutAPortal_NothingIsAskedFor()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        using var preferences = On(bus);

        Assert.Equal((false, false, 1f), (preferences.ReducedMotion, preferences.Contrast.IsHigh, preferences.TextScale));
    }

    private sealed class FakePortal : IPathMethodHandler
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, Dictionary<string, VariantValue>> _settings = [];
        private DBusConnection? _connection;

        /// <summary>When there is one, answers wait for it.</summary>
        public ManualResetEventSlim? Gate { get; init; }

        public string Path => LinuxDesktopPreferences.ObjectPath;
        public bool HandlesChildPaths => false;

        public void Set(string ns, string key, VariantValue value)
        {
            lock (_gate)
            {
                if (!_settings.TryGetValue(ns, out var keys)) _settings[ns] = keys = [];
                keys[key] = value;
            }
        }

        /// <summary>The user changes a setting: once the portal has been read, so that there is someone to tell.</summary>
        public void Change(string ns, string key, VariantValue value)
        {
            Set(ns, key, value);
            DBusConnection connection;
            lock (_gate) connection = _connection!;
            using var writer = connection.GetMessageWriter();
            writer.WriteSignalHeader(path: Path, @interface: LinuxDesktopPreferences.Interface, member: "SettingChanged", signature: "ssv");
            writer.WriteString(ns);
            writer.WriteString(key);
            writer.WriteVariant(value);
            Assert.True(connection.TrySendMessage(writer.CreateMessage()));
        }

        public async ValueTask HandleMethodAsync(MethodContext context)
        {
            lock (_gate) _connection = context.Connection;
            if (context.Request.InterfaceAsString != LinuxDesktopPreferences.Interface || context.Request.MemberAsString != "ReadAll")
            {
                context.ReplyUnknownMethodError();
                return;
            }
            var asked = Asked(context);
            if (Gate is { } gate)
            {
                context.DisposesAsynchronously = true;
                await Task.Run(gate.Wait);
            }
            Reply(context, asked);
            if (Gate is not null) context.Dispose();
        }

        private static string[] Asked(MethodContext context) => context.Request.GetBodyReader().ReadArrayOfString();

        private void Reply(MethodContext context, string[] asked)
        {
            using var writer = context.CreateReplyWriter("a{sa{sv}}");
            var all = writer.WriteDictionaryStart();
            lock (_gate)
                foreach (var (ns, keys) in _settings)
                {
                    if (!asked.Contains(ns)) continue;
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString(ns);
                    var each = writer.WriteDictionaryStart();
                    foreach (var (key, value) in keys)
                    {
                        writer.WriteDictionaryEntryStart();
                        writer.WriteString(key);
                        writer.WriteVariant(value);
                    }
                    writer.WriteDictionaryEnd(each);
                }
            writer.WriteDictionaryEnd(all);
            context.Reply(writer.CreateMessage());
        }
    }
}
