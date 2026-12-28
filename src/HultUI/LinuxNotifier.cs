using HultUI.Core.Localization;
using HultUI.Core.Platform;
using Tmds.DBus.Protocol;

namespace HultUI;

/// <summary>
/// The desktop's notification server (<c>org.freedesktop.Notifications</c>) on the session bus:
/// GNOME Shell, Plasma, mako, dunst (docs/design/NOTIFICATIONS.md §4). No <c>notify-send</c>.
/// </summary>
/// <remarks>
/// <para><b>Calls are queued.</b> Every call goes to the server in order on a worker, so the UI thread
/// never waits on a round trip (or on the server being started by D-Bus activation). Each tag's
/// notification id comes back from <c>Notify</c> and is kept, so the same tag replaces it and
/// <c>Cancel</c> closes it.</para>
/// <para><b>Clicks.</b> Each notification carries the <c>default</c> action, which is what a click on
/// its body invokes. <c>ActionInvoked</c> comes back with its id; the server's
/// <c>ActivationToken</c> (spec 1.2), sent just before, lets the window come forward on Wayland.</para>
/// <para><b>Buttons</b> are actions of their own after <c>default</c>, keyed by the button's id
/// (docs/design/NOTIFICATION-BUTTONS.md §7). The token is used only for a button that opens the app.
/// A server without the <c>actions</c> capability shows no buttons.</para>
/// <para><b>Scheduling</b> is a timer in the app (Linux has no system scheduler for this), which wakes at
/// the due time or every minute, whichever is sooner, and reads the wall clock: .NET's timers run on a
/// clock that stops while the computer sleeps.</para>
/// </remarks>
internal sealed class LinuxNotifier : NotifierBase
{
    internal const string Service = "org.freedesktop.Notifications";
    internal const string ObjectPath = "/org/freedesktop/Notifications";
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    private readonly string? _address;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, uint> _idByTag = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, string> _tagById = [];
    private readonly Dictionary<uint, string> _tokenById = [];
    private readonly Dictionary<uint, IReadOnlyList<NotificationButton>> _buttonsById = [];
    private readonly Dictionary<string, (SystemNotification Notification, DateTimeOffset At)> _scheduled = new(StringComparer.Ordinal);
    private ITimer? _timer;
    private Task _queue = Task.CompletedTask;
    private DBusConnection? _connection;
    private Task<DBusConnection?>? _connecting;
    private string[] _capabilities = [];
    private bool _reported;

    /// <param name="busAddress">The bus to use: null for the session bus (<c>DBUS_SESSION_BUS_ADDRESS</c>),
    /// empty for none.</param>
    /// <param name="time">The clock and timers: the system's, or a test's.</param>
    public LinuxNotifier(string? busAddress = null, TimeProvider? time = null, Func<Application?>? target = null,
        Func<NotificationSetup>? setup = null)
        : base(target, setup)
    {
        var address = busAddress ?? DBusAddress.Session;
        _address = string.IsNullOrEmpty(address) ? null : address;
        _time = time ?? TimeProvider.System;
    }

    public override bool IsSupported => _address is not null;
    public override ScheduleSupport Scheduling => IsSupported ? ScheduleSupport.WhileRunning : ScheduleSupport.None;

    /// <summary>Allowed when a server answers on the bus; Unknown while none has, or none answers within
    /// <see cref="PermissionWait"/> (the getter waits for a connection being made, never longer). A
    /// desktop's switch for one app (GNOME has one) can't be read.</summary>
    public override NotificationPermission Permission =>
        IsSupported && Connect() is var connecting && connecting.Wait(PermissionWait) && connecting.Result is not null
            ? NotificationPermission.Allowed
            : NotificationPermission.Unknown;

    private static readonly TimeSpan PermissionWait = TimeSpan.FromSeconds(2);

    protected override DateTimeOffset Now => _time.GetUtcNow();

    protected override void ShowCore(SystemNotification notification) => Enqueue(c => NotifyAsync(c, notification));

    protected override void ScheduleCore(SystemNotification notification, DateTimeOffset at)
    {
        lock (_gate) _scheduled[notification.Tag] = (notification, at);
        Rearm();
    }

    protected override void CancelShownCore(string tag) => Enqueue(c => CloseAsync(c, tag));

    protected override void CancelScheduledCore(string tag)
    {
        lock (_gate)
            if (!_scheduled.Remove(tag)) return;
        Rearm();
    }

    protected override void CancelAllCore()
    {
        lock (_gate) _scheduled.Clear();
        Rearm();
        Enqueue(async c =>
        {
            string[] tags;
            lock (_gate) tags = [.. _idByTag.Keys];
            foreach (var tag in tags) await CloseAsync(c, tag);
        });
    }

    /// <summary>Waits for every call made so far to reach the server: for tests.</summary>
    internal Task FlushAsync()
    {
        lock (_gate) return _queue;
    }

    /// <summary>The tags the server shows a notification for, as far as this side knows: for tests.</summary>
    internal IReadOnlyCollection<string> KnownTags()
    {
        lock (_gate) return [.. _idByTag.Keys];
    }

    /// <summary>The tags scheduled and not yet shown: for tests.</summary>
    internal IReadOnlyCollection<string> ScheduledTags()
    {
        lock (_gate) return [.. _scheduled.Keys];
    }

    /// <summary>
    /// The body as the server shows it: with <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> escaped where it
    /// reads markup (<c>body-markup</c>), and as it is where it doesn't, since such a server shows
    /// markup as plain text.
    /// </summary>
    internal static string Body(string body, bool markup) =>
        markup ? body.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") : body;

    // ──── The queue ────

    private void Enqueue(Func<DBusConnection, Task> call)
    {
        lock (_gate)
        {
            _queue = _queue.ContinueWith(_ => Attempt(call),
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    /// <summary>Makes the call, connecting first; once more on a new connection if the bus closed the
    /// old one (the session's bus restarted, or the server went and came back).</summary>
    private async Task Attempt(Func<DBusConnection, Task> call)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (await Connect() is { } connection) await call(connection);
                return;
            }
            catch (DBusConnectionException) when (attempt == 0)
            {
                Forget();
            }
            catch (Exception e)
            {
                Report(e);
                return;
            }
        }
    }

    /// <summary>Drops the connection, and with it every id the server gave: they were its.</summary>
    private void Forget()
    {
        DBusConnection? old;
        lock (_gate)
        {
            old = _connection;
            _connection = null;
            _connecting = null;
            _idByTag.Clear();
            _tagById.Clear();
            _tokenById.Clear();
            _buttonsById.Clear();
        }
        old?.Dispose();
    }

    private void Report(Exception e)
    {
        bool first;
        lock (_gate)
        {
            first = !_reported;
            _reported = true;
        }
        Console.Error.WriteLine(first
            ? $"[HultUI] Notifications: the desktop's notification server could not be reached: {e}"
            : $"[HultUI] Notifications: {e.Message}");
    }

    // ──── The calls ────

    private async Task NotifyAsync(DBusConnection connection, SystemNotification notification)
    {
        var setup = Setup;
        bool markup, actions;
        uint replaces;
        lock (_gate)
        {
            markup = _capabilities.Contains("body-markup");
            actions = _capabilities.Contains("actions");
            replaces = _idByTag.GetValueOrDefault(notification.Tag);
        }
        uint id = await connection.CallMethodAsync(NotifyMessage(connection, setup, notification, replaces, markup, actions),
            static (Message message, object? _) => message.GetBodyReader().ReadUInt32(), null);
        lock (_gate)
        {
            if (_idByTag.Remove(notification.Tag, out var old))
            {
                _tagById.Remove(old);
                _buttonsById.Remove(old);
            }
            _idByTag[notification.Tag] = id;
            _tagById[id] = notification.Tag;
            if (actions && notification.Buttons.Count > 0) _buttonsById[id] = notification.Buttons;
        }
    }

    private static MessageBuffer NotifyMessage(DBusConnection connection, NotificationSetup setup, SystemNotification notification,
        uint replaces, bool markup, bool actions)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service,
            member: "Notify", signature: "susssasa{sv}i", flags: MessageFlags.None);
        writer.WriteString(setup.DisplayName);
        writer.WriteUInt32(replaces);
        writer.WriteString(setup.IconPath is { } icon && File.Exists(icon) ? Path.GetFullPath(icon) : "");
        writer.WriteString(notification.Title);
        writer.WriteString(Body(notification.Body, markup));
        writer.WriteArray(actions ? Actions(notification) : Array.Empty<string>());
        var hints = writer.WriteDictionaryStart();
        writer.WriteDictionaryEntryStart();
        writer.WriteString("desktop-entry");
        writer.WriteVariantString(setup.AppId);
        writer.WriteDictionaryEntryStart();
        writer.WriteString("urgency");
        writer.WriteVariantByte(1);   // normal
        writer.WriteDictionaryEnd(hints);
        writer.WriteInt32(-1);        // the server's own timeout
        return writer.CreateMessage();
    }

    /// <summary>The notification's actions as <c>Notify</c> takes them, key then label: the body's
    /// <c>default</c>, then a pair per button, keyed by its id.</summary>
    internal static string[] Actions(SystemNotification notification)
    {
        var actions = new string[2 + 2 * notification.Buttons.Count];
        actions[0] = "default";
        actions[1] = HultUIStrings.Current.OpenNotification;
        for (int i = 0; i < notification.Buttons.Count; i++)
        {
            actions[2 + 2 * i] = notification.Buttons[i].Id;
            actions[3 + 2 * i] = notification.Buttons[i].Label;
        }
        return actions;
    }

    private async Task CloseAsync(DBusConnection connection, string tag)
    {
        uint id;
        lock (_gate)
        {
            if (!_idByTag.Remove(tag, out id)) return;
            _tagById.Remove(id);
            _tokenById.Remove(id);
            _buttonsById.Remove(id);
        }
        await connection.CallMethodAsync(Call(connection, "CloseNotification", "u", id));
    }

    /// <summary>A call to the server with no arguments, or one <c>u</c>.</summary>
    private static MessageBuffer Call(DBusConnection connection, string member, string signature, uint argument = 0)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service,
            member: member, signature: signature, flags: MessageFlags.None);
        if (signature == "u") writer.WriteUInt32(argument);
        return writer.CreateMessage();
    }

    // ──── The connection and the server's signals ────

    private Task<DBusConnection?> Connect()
    {
        lock (_gate)
        {
            // After a failed attempt the next call tries again: a server may start later in the session.
            if (_connecting is { IsCompletedSuccessfully: true, Result: null }) _connecting = null;
            // On the pool, never on the caller's context: Permission waits for it, and on the UI thread
            // a continuation posted back there would wait for that wait to end.
            return _connecting ??= Task.Run(ConnectAsync);
        }
    }

    private async Task<DBusConnection?> ConnectAsync()
    {
        if (_address is null) return null;
        var connection = new DBusConnection(_address);
        try
        {
            await connection.ConnectAsync();
            var rule = new MatchRule { Type = MessageType.Signal, Interface = Service, Path = ObjectPath };
#pragma warning disable CS0618 // the overload the AT-SPI bridge uses too
            await connection.AddMatchAsync(rule,
                static (Message message, object? _) => Signal.Read(message),
                (Exception? error, Signal signal, object? _, object? _) =>
                {
                    if (error is null) OnSignal(signal);
                },
                ObserverFlags.None, null, null, emitOnCapturedContext: false);
#pragma warning restore CS0618
            var capabilities = await connection.CallMethodAsync(Call(connection, "GetCapabilities", ""),
                static (Message message, object? _) => message.GetBodyReader().ReadArrayOfString(), null);
            lock (_gate)
            {
                _capabilities = capabilities;
                _connection = connection;
            }
            return connection;
        }
        catch (Exception e)
        {
            connection.Dispose();
            Report(e);
            return null;
        }
    }

    private void OnSignal(Signal signal)
    {
        string? tag = null, token = null;
        NotificationButton? button = null;
        lock (_gate)
        {
            switch (signal.Member)
            {
                case "ActivationToken":
                    if (_tagById.ContainsKey(signal.Id)) _tokenById[signal.Id] = signal.Text;
                    return;
                case "ActionInvoked" when signal.Text == "default" && _tagById.TryGetValue(signal.Id, out var clicked):
                    tag = clicked;
                    _tokenById.Remove(signal.Id, out token);
                    break;
                case "ActionInvoked" when _tagById.TryGetValue(signal.Id, out var pressed)
                        && _buttonsById.TryGetValue(signal.Id, out var buttons)
                        && buttons.FirstOrDefault(b => b.Id == signal.Text) is { } match:
                    // The server closes the notification after an action (HultUI never sets
                    // "resident"), and says so with NotificationClosed.
                    tag = pressed;
                    button = match;
                    _tokenById.Remove(signal.Id, out token);
                    break;
                case "NotificationClosed" when _tagById.Remove(signal.Id, out var closed):
                    // The person dismissed it, or it expired: a new Notify for the tag makes a new one.
                    _idByTag.Remove(closed);
                    _tokenById.Remove(signal.Id);
                    _buttonsById.Remove(signal.Id);
                    return;
                default:
                    return;
            }
        }
        if (button is null) OnActivated(tag, token);
        else OnPressed(new(tag, button.Id), button.OpensApp, button.OpensApp ? token : null);
    }

    private readonly record struct Signal(string Member, uint Id, string Text)
    {
        public static Signal Read(Message message)
        {
            var member = message.MemberAsString ?? "";
            var reader = message.GetBodyReader();
            return member switch
            {
                "ActionInvoked" or "ActivationToken" => new(member, reader.ReadUInt32(), reader.ReadString()),
                "NotificationClosed" => new(member, reader.ReadUInt32(), ""),
                _ => new(member, 0, ""),
            };
        }
    }

    // ──── The schedule ────

    /// <summary>Sets the timer for the next due notification, at most a minute away, or stops it.</summary>
    private void Rearm()
    {
        lock (_gate)
        {
            if (_scheduled.Count == 0)
            {
                _timer?.Dispose();
                _timer = null;
                return;
            }
            var next = _scheduled.Values.Min(s => s.At) - _time.GetUtcNow();
            var wait = next < TimeSpan.Zero ? TimeSpan.Zero : next > LongestWait ? LongestWait : next;
            if (_timer is null) _timer = _time.CreateTimer(_ => Tick(), null, wait, Timeout.InfiniteTimeSpan);
            else _timer.Change(wait, Timeout.InfiniteTimeSpan);
        }
    }

    private void Tick()
    {
        var now = _time.GetUtcNow();
        List<SystemNotification> due;
        lock (_gate)
            due = [.. _scheduled.Values.Where(s => s.At <= now).Select(s => s.Notification)];
        // Show takes each off the schedule (one notification per tag), then rearms through it.
        foreach (var notification in due) Show(notification);
        Rearm();
    }
}
