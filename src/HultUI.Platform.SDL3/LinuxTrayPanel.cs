using Tmds.DBus.Protocol;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Whether a Linux panel shows status icons now, from <c>org.kde.StatusNotifierWatcher</c> on the session
/// bus: KDE, most small panels, and GNOME with an extension have one.
///
/// <para><b>Why not ask SDL.</b> It looks once, as an icon is made, and where it finds no panel it closes
/// the D-Bus connection the rest of SDL uses. Nor does it register again with a panel that started later
/// or restarted. So SDL is asked for an icon only while there is a panel, and again for each new one.</para>
///
/// <para><b>Waiting.</b> As <see cref="LinuxDesktopPreferences"/>: asked on a worker, the first answer is
/// waited for once and briefly, and a later one is a change.</para>
/// </summary>
internal sealed class LinuxTrayPanel : IDisposable
{
    internal const string Service = "org.kde.StatusNotifierWatcher";
    internal const string ObjectPath = "/StatusNotifierWatcher";
    private const string Bus = "org.freedesktop.DBus", Registered = "IsStatusNotifierHostRegistered";

    private readonly Action _changed;
    private readonly string? _address;
    private readonly TimeSpan _firstAnswer;
    private readonly Lock _gate = new();   // over the two, which the pump has to see change together
    private volatile bool _there;
    private volatile bool _stale;
    private volatile bool _disposed;
    private Task? _first;
    private bool _waited;
    private DBusConnection? _connection;

    /// <param name="changed">Called, from a worker, when a panel came or went.</param>
    /// <param name="busAddress">The bus to use: null for the session bus, empty for none.</param>
    /// <param name="firstAnswer">How long the first answer is waited for: null for 250 ms.</param>
    public LinuxTrayPanel(Action changed, string? busAddress = null, TimeSpan? firstAnswer = null)
    {
        _changed = changed;
        _firstAnswer = firstAnswer ?? TimeSpan.FromMilliseconds(250);
        var address = busAddress ?? DBusAddress.Session;
        _address = string.IsNullOrEmpty(address) ? null : address;
    }

    public bool IsThere
    {
        get
        {
            if (!_waited)
            {
                _waited = true;
                if (_address is not null) _first ??= Task.Run(ConnectAsync);
                if (_first is { } first && first.Wait(_firstAnswer)) _stale = false;
            }
            return _there;
        }
    }

    /// <summary>Whether a panel is there, and whether one came, went or was replaced since the last time. The two in
    /// one: an icon made for a panel whose coming was told only after was taken away and made again.</summary>
    public (bool There, bool Changed) Update()
    {
        lock (_gate)
        {
            bool changed = _stale;
            _stale = false;
            return (_there, changed);
        }
    }

    /// <summary>Asks the panel again after a while, and calls back, from a worker, once it has answered that it is
    /// there. It may take its time. A panel that went meanwhile is a change, as ever, and calls nothing back.</summary>
    public void WhenItAnswers(TimeSpan after, Action answered) => _ = Task.Run(async () =>
    {
        await Task.Delay(after);
        await AskAsync();
        if (_there && !_disposed) answered();
    });

    private async Task ConnectAsync()
    {
        try
        {
            var connection = _connection = new DBusConnection(_address!);
            await connection.ConnectAsync();
            // Before the question, so that no change falls between the two.
            await Watch(connection, Bus, "/org/freedesktop/DBus", Bus, "NameOwnerChanged", static (message, me) =>
            {
                var reader = message.GetBodyReader();
                if (reader.ReadString() != Service) return;
                reader.ReadString();
                me.OwnerChanged(reader.ReadString());
            });
            await Watch(connection, Service, ObjectPath, Service, "StatusNotifierHostRegistered", static (_, me) => me.Set(true));
            await Watch(connection, Service, ObjectPath, Service, "StatusNotifierHostUnregistered", static (_, me) => me.Ask());
            await AskAsync();
        }
        catch (Exception)
        {
            // No bus: no panel.
        }
    }

    private ValueTask<IDisposable> Watch(DBusConnection connection, string sender, string path, string @interface, string signal,
        Action<Message, LinuxTrayPanel> seen) =>
        connection.WatchSignalAsync(sender, path, @interface, signal,
            (Message message, object? me) =>
            {
                seen(message, (LinuxTrayPanel)me!);
                return 0;
            },
            static (Notification<int> _) => { }, ObserverFlags.None, false, this);

    private void OwnerChanged(string owner)
    {
        // Another watcher knows nothing of the icons the last one had.
        Set(false);
        if (owner.Length > 0) Ask();
    }

    private void Ask() => _ = AskAsync();

    private async Task AskAsync()
    {
        try
        {
            Set(await _connection!.CallMethodAsync(Question(_connection), static (Message message, object? _) =>
                message.GetBodyReader().ReadVariantValue() is { Type: VariantValueType.Bool } value && value.GetBool(), null));
        }
        catch (Exception)
        {
            Set(false);   // no watcher
        }
    }

    private static MessageBuffer Question(DBusConnection connection)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: "org.freedesktop.DBus.Properties",
            member: "Get", signature: "ss", flags: MessageFlags.NoAutoStart);
        writer.WriteString(Service);
        writer.WriteString(Registered);
        return writer.CreateMessage();
    }

    private void Set(bool there)
    {
        lock (_gate)
        {
            if (_there == there || _disposed) return;
            _there = there;
            _stale = true;
        }
        _changed();
    }

    public void Dispose()
    {
        _disposed = true;
        _connection?.Dispose();
    }
}
