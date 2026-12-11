using Tmds.DBus.Protocol;

namespace Aperture;

/// <summary>
/// The Linux desktop's answers to what the download queue asks (<see cref="DesktopDownloads"/>):
/// the desktop keeps the session from suspending while bytes move, and NetworkManager says
/// whether the connection is metered and when that changes.
///
/// <para><b>Awake.</b> What Windows' system-required power request is: the session kept from going to
/// sleep on its own, while the screen may still lock and blank. Asked of the desktop's own power
/// manager where it has one (<see cref="Inhibit"/>), so it shows where the desktop lists what is
/// blocking sleep — Plasma's battery applet, with the reason — and is let go if Aperture dies.</para>
///
/// <para><b>Metered.</b> NetworkManager's own <c>Metered</c> property: the person's setting for the
/// connection, else its guess (a phone's hotspot announces itself). A machine without NetworkManager
/// counts as unmetered, as every Linux machine did before.</para>
///
/// <para>Each bus is connected once, when first needed, and kept: one session bus for the portal, one
/// system bus for NetworkManager. One that cannot be reached is not asked again.</para>
/// </summary>
internal static class LinuxDownloadHost
{
    private const string Portal = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const uint InhibitSuspend = 4;

    private const string NetworkManager = "org.freedesktop.NetworkManager";
    private const string NetworkManagerPath = "/org/freedesktop/NetworkManager";

    private static readonly Lazy<DBusConnection?> s_session = new(() => Connect(DBusAddress.Session));
    private static readonly Lazy<DBusConnection?> s_system = new(() => Connect(DBusAddress.System));

    private static DBusConnection? Connect(string? address)
    {
        if (string.IsNullOrEmpty(address)) return null;
        var connection = new DBusConnection(address);
        try
        {
            Wait(() => connection.ConnectAsync().AsTask());
            return connection;
        }
        catch (Exception)
        {
            connection.Dispose();
            return null;
        }
    }

    /// <summary>Waits for a bus call from a thread with no synchronization context. Connected from a UI
    /// thread (or a test's), the connection's reading loop would belong to that thread's context, and a
    /// wait on it there never ends.</summary>
    private static T Wait<T>(Func<Task<T>> call) => Task.Run(call).GetAwaiter().GetResult();

    private static void Wait(Func<Task> call) => Task.Run(call).GetAwaiter().GetResult();

    // ── Awake ────────────────────────────────────────────────────────────

    /// <summary>Keeps the session from suspending until disposed. Returns at once: the desktop is
    /// asked on a pool thread, and a hold let go before it answers is released when it does.</summary>
    public static IDisposable KeepAwake(string reason) => new Hold(() => Inhibit(reason));

    /// <summary>A hold whose request is still on its way when it may be let go. <paramref name="take"/>
    /// asks for it and answers how to let it go (null when nothing was held); each runs once, on a
    /// pool thread.</summary>
    internal sealed class Hold : IDisposable
    {
        private readonly Task<Action?> _taken;
        private int _disposed;

        public Hold(Func<Action?> take)
        {
            _taken = Task.Run(() =>
            {
                try { return take(); }
                catch (Exception) { return null; }
            });
        }

        /// <summary>The request, for tests: done once the desktop has answered.</summary>
        internal Task<Action?> Taken => _taken;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _taken.ContinueWith(t =>
            {
                try { t.Result?.Invoke(); }
                catch (Exception) { /* the service is gone, and the hold with it */ }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Asks the desktop to keep the session from suspending, the first that answers of: its
    /// power manager (<c>org.freedesktop.PowerManagement.Inhibit</c>: Plasma, Xfce), GNOME's session
    /// manager, then the desktop portal. Answers how to let go, or null when none would hold it.
    ///
    /// <para>The first two let go on their own when Aperture's bus connection ends, so a crash leaves
    /// nothing held. The portal does not, which is why it is the last: it is there for a desktop
    /// without either, or an Aperture in a sandbox, where it is the only one to ask.</para></summary>
    private static Action? Inhibit(string reason)
    {
        if (s_session.Value is not { } bus) return null;

        if (TryCall(bus, "org.freedesktop.PowerManagement", "/org/freedesktop/PowerManagement/Inhibit",
                "org.freedesktop.PowerManagement.Inhibit", "Inhibit", "ss",
                (ref MessageWriter w) => { w.WriteString("Aperture"); w.WriteString(reason); },
                static (Message m, object? _) => (object)m.GetBodyReader().ReadUInt32()) is uint cookie)
            return () => Call(bus, "org.freedesktop.PowerManagement", "/org/freedesktop/PowerManagement/Inhibit",
                "org.freedesktop.PowerManagement.Inhibit", "UnInhibit", "u", (ref MessageWriter w) => w.WriteUInt32(cookie));

        if (TryCall(bus, "org.gnome.SessionManager", "/org/gnome/SessionManager",
                "org.gnome.SessionManager", "Inhibit", "susu",
                (ref MessageWriter w) =>
                {
                    w.WriteString(AppId);
                    w.WriteUInt32(0);            // no X11 window to name
                    w.WriteString(reason);
                    w.WriteUInt32(InhibitSuspend);
                },
                static (Message m, object? _) => (object)m.GetBodyReader().ReadUInt32()) is uint gnomeCookie)
            return () => Call(bus, "org.gnome.SessionManager", "/org/gnome/SessionManager",
                "org.gnome.SessionManager", "Uninhibit", "u", (ref MessageWriter w) => w.WriteUInt32(gnomeCookie));

        if (TryCall(bus, Portal, PortalPath, "org.freedesktop.portal.Inhibit", "Inhibit", "sua{sv}",
                (ref MessageWriter w) =>
                {
                    w.WriteString("");           // no window: Aperture's is a Wayland surface the portal can't name
                    w.WriteUInt32(InhibitSuspend);
                    var options = w.WriteDictionaryStart();
                    w.WriteDictionaryEntryStart();
                    w.WriteString("reason");
                    w.WriteVariantString(reason);
                    w.WriteDictionaryEnd(options);
                },
                static (Message m, object? _) => (object)m.GetBodyReader().ReadObjectPathAsString()) is string request)
            return () => Call(bus, Portal, request, "org.freedesktop.portal.Request", "Close", "", static (ref MessageWriter _) => { });

        return null;
    }

    /// <summary>The desktop file id Aperture is installed under (packaging/linux): GNOME names the
    /// program holding the session awake by it.</summary>
    private const string AppId = "org.hultui.Aperture";

    private delegate void Body(ref MessageWriter writer);

    /// <summary>A method call's answer, or null when the service is not there or refused.</summary>
    private static object? TryCall(DBusConnection bus, string destination, string path, string @interface,
        string member, string signature, Body body, MessageValueReader<object> reply)
    {
        try
        {
            var message = Build(bus, destination, path, @interface, member, signature, body);
            return Wait(() => bus.CallMethodAsync(message, reply, null));
        }
        catch (Exception e) when (e is DBusErrorReplyException or DBusConnectionException)
        {
            return null;       // not on this desktop, or it said no
        }
    }

    private static void Call(DBusConnection bus, string destination, string path, string @interface,
        string member, string signature, Body body)
    {
        var message = Build(bus, destination, path, @interface, member, signature, body);
        Wait(() => bus.CallMethodAsync(message));
    }

    private static MessageBuffer Build(DBusConnection bus, string destination, string path, string @interface,
        string member, string signature, Body body)
    {
        var writer = bus.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(destination: destination, path: path, @interface: @interface,
                member: member, signature: signature);
            body(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    // ── Metered ──────────────────────────────────────────────────────────

    private static readonly Lock s_gate = new();
    private static long s_askedAt = long.MinValue;
    private static bool s_metered;

    /// <summary>Whether NetworkManager says the connection is metered. Asked at most every two
    /// seconds, as the Windows answer is: the queue asks before each download and while it waits.</summary>
    public static bool IsMetered()
    {
        lock (s_gate)
        {
            long now = Environment.TickCount64;
            if (now - s_askedAt < 2000) return s_metered;
            s_askedAt = now;
            return s_metered = MeteredFrom(ReadMetered());
        }
    }

    /// <summary>NetworkManager's <c>NMMetered</c>: 1 yes and 3 guessed yes are metered; 0 unknown, 2 no
    /// and 4 guessed no are not, and neither is no answer at all.</summary>
    internal static bool MeteredFrom(uint? value) => value is 1 or 3;

    /// <summary>NetworkManager's <c>Metered</c>, or null when there is no NetworkManager to ask.</summary>
    internal static uint? ReadMetered()
    {
        if (s_system.Value is not { } bus) return null;
        try
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: NetworkManager, path: NetworkManagerPath,
                @interface: "org.freedesktop.DBus.Properties", member: "Get", signature: "ss");
            writer.WriteString(NetworkManager);
            writer.WriteString("Metered");
            var message = writer.CreateMessage();
            return Wait(() => bus.CallMethodAsync(message,
                static (Message m, object? _) => m.GetBodyReader().ReadVariantValue().GetUInt32(), null));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Calls <paramref name="changed"/>, on a pool thread, when NetworkManager's properties
    /// change and the connection's metered state is no longer what it was: a network switched, or the
    /// person marked this one metered, which no address change announces. Null when there is no
    /// NetworkManager to listen to.</summary>
    public static IDisposable? WatchMetered(Action changed)
    {
        if (s_system.Value is not { } bus) return null;
        bool last = MeteredFrom(ReadMetered());
        var recheck = new Lock();
        void Recheck()
        {
            lock (recheck)
            {
                bool now = MeteredFrom(ReadMetered());
                lock (s_gate) { s_metered = now; s_askedAt = Environment.TickCount64; }
                if (now == last) return;
                last = now;
            }
            changed();
        }
        var rule = new MatchRule
        {
            Type = MessageType.Signal,
            Sender = NetworkManager,
            Path = NetworkManagerPath,
            Interface = "org.freedesktop.DBus.Properties",
            Member = "PropertiesChanged",
            Arg0 = NetworkManager,
        };
        try
        {
            return Wait(() => bus.AddMatchAsync(rule,
                // Not here: this runs on the connection's reading thread, and the property read
                // waits for a reply only that thread can read.
                notification =>
                {
                    if (!notification.IsCompletion) ThreadPool.QueueUserWorkItem(_ => Recheck());
                },
                emitOnCapturedContext: false).AsTask());
        }
        catch (Exception)
        {
            return null;
        }
    }
}
