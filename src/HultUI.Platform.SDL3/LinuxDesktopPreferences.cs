using HultUI.Core.Platform;
using Tmds.DBus.Protocol;

namespace HultUI.Platform.SDL3;

/// <summary>
/// The Linux desktop's preferences, from the settings portal
/// (<c>org.freedesktop.portal.Settings</c>) on the session bus.
///
/// <para><b>Which settings.</b> The portal's own, <c>org.freedesktop.appearance</c>, has
/// <c>reduced-motion</c> and <c>contrast</c>, the first only in recent portals; it has no text size. GNOME
/// passes its own settings through the same portal, so those are asked for in the same call:
/// <c>enable-animations</c> (off is what "Reduce animation" sets), <c>high-contrast</c> and
/// <c>text-scaling-factor</c>. Either saying so is the user saying so. No GNOME library and no dconf.</para>
///
/// <para><b>Waiting.</b> The portal is asked on a worker, as the first window is made. A property read
/// before the answer waits for it, once and no longer than <see cref="FirstAnswer"/>; an answer later
/// than that is a change.</para>
/// </summary>
internal sealed class LinuxDesktopPreferences : IDesktopPreferences
{
    internal const string Service = "org.freedesktop.portal.Desktop";
    internal const string ObjectPath = "/org/freedesktop/portal/desktop";
    internal const string Interface = "org.freedesktop.portal.Settings";
    internal const string Appearance = "org.freedesktop.appearance";
    internal const string GnomeInterface = "org.gnome.desktop.interface";
    internal const string GnomeA11y = "org.gnome.desktop.a11y.interface";

    /// <summary>The most the first property read waits for the portal. A test of what it answers gives it longer,
    /// since on a busy machine even a quick portal takes more.</summary>
    internal TimeSpan FirstAnswer = TimeSpan.FromMilliseconds(250);

    private readonly record struct Values(bool PortalReduced, bool AnimationsOff, bool PortalContrast, bool GnomeContrast, float TextScale)
    {
        public bool ReducedMotion => PortalReduced || AnimationsOff;
        public bool HighContrast => PortalContrast || GnomeContrast;
        /// <summary>What the app sees of them.</summary>
        public (bool, bool, float) Seen => (ReducedMotion, HighContrast, TextScale);
    }

    private readonly Action _changed;
    private readonly string? _address;
    private readonly Lock _gate = new();
    private Values _read = new(false, false, false, false, 1f);   // under _gate, written by the connection
    private Values _values;                                       // the UI thread's
    private volatile bool _stale;
    private Task? _first;
    private DBusConnection? _connection;

    /// <param name="changed">Called, from a worker, when there is something to take in.</param>
    /// <param name="busAddress">The bus to use: null for the session bus, empty for none.</param>
    public LinuxDesktopPreferences(Action changed, string? busAddress = null)
    {
        _changed = changed;
        _values = _read;
        var address = busAddress ?? DBusAddress.Session;
        _address = string.IsNullOrEmpty(address) ? null : address;
    }

    public bool ReducedMotion => Now().ReducedMotion;
    public ContrastPreference Contrast => new(Now().HighContrast);
    public float TextScale => Now().TextScale;

    private bool _waited;

    private Values Now()
    {
        if (!_waited)
        {
            _waited = true;
            Start();
            if (_first is { } first && first.Wait(FirstAnswer)) Take();
        }
        return _values;
    }

    private bool Take()
    {
        _stale = false;   // before the read: a change that lands after it marks them again
        var before = _values;
        lock (_gate) _values = _read;
        return _values.Seen != before.Seen;
    }

    // Nothing has been said before the first read, so nothing can have changed.
    public bool Update() => _stale && _waited && Take();

    public void Start()
    {
        if (_address is not null) _first ??= Task.Run(ConnectAsync);
    }

    private async Task ConnectAsync()
    {
        try
        {
            var connection = _connection = new DBusConnection(_address!);
            await connection.ConnectAsync();
            // Before the read, so that no change falls between the two. Both are taken in as the
            // connection reads them, in the order the portal sent them.
            await connection.WatchSignalAsync(Service, ObjectPath, Interface, "SettingChanged",
                static (Message message, object? me) =>
                {
                    var reader = message.GetBodyReader();
                    ((LinuxDesktopPreferences)me!).Changed(reader.ReadString(), reader.ReadString(), reader.ReadVariantValue());
                    return 0;
                },
                static (Notification<int> _) => { }, ObserverFlags.None, false, this);
            await connection.CallMethodAsync(ReadAllMessage(connection), static (Message message, object? me) =>
            {
                ((LinuxDesktopPreferences)me!).ReadAll(message.GetBodyReader());
                return 0;
            }, this);
        }
        catch (Exception)
        {
            // No bus, no portal, or one without the interface: the desktop states no preference.
        }
    }

    private static MessageBuffer ReadAllMessage(DBusConnection connection)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Interface,
            member: "ReadAll", signature: "as", flags: MessageFlags.None);
        writer.WriteArray(new[] { Appearance, GnomeInterface, GnomeA11y });
        return writer.CreateMessage();
    }

    /// <summary><c>a{sa{sv}}</c>: a namespace, and its keys.</summary>
    private void ReadAll(Reader reader)
    {
        Values values;
        lock (_gate) values = _read;
        var end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            var ns = reader.ReadString();
            foreach (var (key, value) in reader.ReadDictionaryOfStringToVariantValue())
                values = With(values, ns, key, value);
        }
        Set(values);
    }

    private void Changed(string ns, string key, VariantValue value)
    {
        Values values;
        lock (_gate) values = _read;
        Set(With(values, ns, key, value));
        // SDL follows the colour scheme itself, but reads its signal only as it pumps events: an idle
        // app would hear of it at the next event of its window.
        if (ns == Appearance && key == "color-scheme") _changed();
    }

    private void Set(Values values)
    {
        lock (_gate)
        {
            if (values == _read) return;
            _read = values;
        }
        _stale = true;
        _changed();
    }

    private static Values With(Values v, string ns, string key, VariantValue value) => (ns, key, value.Type) switch
    {
        (Appearance, "reduced-motion", VariantValueType.UInt32) => v with { PortalReduced = value.GetUInt32() == 1 },
        (Appearance, "contrast", VariantValueType.UInt32) => v with { PortalContrast = value.GetUInt32() == 1 },
        (GnomeInterface, "enable-animations", VariantValueType.Bool) => v with { AnimationsOff = !value.GetBool() },
        (GnomeInterface, "text-scaling-factor", VariantValueType.Double) when value.GetDouble() is > 0 and var scale =>
            v with { TextScale = (float)scale },
        (GnomeA11y, "high-contrast", VariantValueType.Bool) => v with { GnomeContrast = value.GetBool() },
        _ => v,
    };

    public void Dispose() => _connection?.Dispose();
}
