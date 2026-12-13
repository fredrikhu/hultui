using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using HultUI.Core.Platform;
using HultUI.WindowsToasts;
using Microsoft.Win32;

namespace HultUI;

/// <summary>
/// Windows' toasts for an unpackaged app (docs/design/NOTIFICATIONS.md §3). The app is registered for
/// the current user under its <see cref="NotificationSetup.AppId"/> (name, icon, and the COM class a
/// click starts it through); toasts are made from <c>ToastGeneric</c> XML with the tag as both their
/// <c>Tag</c> and their <c>launch</c> argument, in one <see cref="Group"/>, and an action per button
/// (docs/design/NOTIFICATION-BUTTONS.md §6). Windows keeps scheduled toasts itself, so they show with
/// the app closed and across a restart.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsNotifier : NotifierBase
{
    /// <summary>The group every HultUI toast is in, with its tag.</summary>
    internal const string Group = "hultui";

    /// <summary>The argument the registered COM server is started with (COM adds <c>-Embedding</c>).</summary>
    internal const string LaunchArgument = Notifications.LaunchArgument;

    private const string ToastClass = "Windows.UI.Notifications.ToastNotification";
    private const string ScheduledClass = "Windows.UI.Notifications.ScheduledToastNotification";

    private readonly Lock _gate = new();
    private readonly IToastNotificationManagerStatics _statics;
    private readonly IToastNotificationFactory _toasts;
    private readonly IScheduledToastNotificationFactory _scheduled;
    private NotificationSetup? _registered;
    private IToastNotifier? _notifier;

    /// <param name="setup">Who the app is: <see cref="Notifications.Setup"/>, or a test's.</param>
    /// <param name="target">The application clicks are raised in: the current one, or a test's.</param>
    public WindowsNotifier(Func<NotificationSetup>? setup = null, Func<Application?>? target = null) : base(target, setup)
    {
        _statics = WinRt.Factory<IToastNotificationManagerStatics>("Windows.UI.Notifications.ToastNotificationManager", WinRt.IidManagerStatics);
        _toasts = WinRt.Factory<IToastNotificationFactory>(ToastClass, WinRt.IidToastFactory);
        _scheduled = WinRt.Factory<IScheduledToastNotificationFactory>(ScheduledClass, WinRt.IidScheduledFactory);
    }

    /// <summary>Toasts go straight to the Action Center, with no pop-up: for tests.</summary>
    internal bool SuppressPopups { get; set; }

    /// <summary>Whether the registry is written and the click handler registered: off for tests that
    /// make a notifier only to read the XML.</summary>
    internal bool RegistersApp { get; init; } = true;

    public override bool IsSupported => true;
    public override ScheduleSupport Scheduling => ScheduleSupport.WhenClosed;

    public override NotificationPermission Permission
    {
        get
        {
            try
            {
                Notifier().get_Setting(out int setting);
                // NotificationSetting: Enabled, or disabled for the app, for the user, by policy, by manifest.
                return setting == 0 ? NotificationPermission.Allowed : NotificationPermission.Denied;
            }
            catch (COMException)
            {
                // 0x80070490 for an app id Windows has not yet seen a toast from.
                return NotificationPermission.Unknown;
            }
        }
    }

    internal override void Configure(NotificationSetup setup)
    {
        lock (_gate) Register(setup);
    }

    protected override void ShowCore(SystemNotification notification)
    {
        _toasts.CreateToastNotification(Document(notification), out var toast);
        var named = (IToastNotification2)toast;
        using (var tag = new HString(notification.Tag)) named.put_Tag(tag.Handle);
        using (var group = new HString(Group)) named.put_Group(group.Handle);
        if (SuppressPopups) named.put_SuppressPopup(1);
        Notifier().Show(toast);
    }

    protected override void ScheduleCore(SystemNotification notification, DateTimeOffset at)
    {
        _scheduled.CreateScheduledToastNotification(Document(notification), at.ToFileTime(), out var toast);
        var named = (IScheduledToastNotification2)toast;
        using (var tag = new HString(notification.Tag)) named.put_Tag(tag.Handle);
        using (var group = new HString(Group)) named.put_Group(group.Handle);
        if (SuppressPopups) named.put_SuppressPopup(1);
        Notifier().AddToSchedule(toast);
    }

    protected override void CancelShownCore(string tag)
    {
        var history = History();
        using var t = new HString(tag);
        using var group = new HString(Group);
        using var app = new HString(AppId());
        history.RemoveGroupedTagWithId(t.Handle, group.Handle, app.Handle);
    }

    protected override void CancelScheduledCore(string tag)
    {
        var notifier = Notifier();
        foreach (var (toast, toastTag, toastGroup) in ScheduledToasts(notifier))
            if (toastGroup == Group && toastTag == tag) notifier.RemoveFromSchedule(toast);
    }

    protected override void CancelAllCore()
    {
        // Everything under the app's id: the id is the app, whichever group a toast is in (an app moving
        // onto HultUI may have scheduled its own before).
        var notifier = Notifier();
        foreach (var (toast, _, _) in ScheduledToasts(notifier)) notifier.RemoveFromSchedule(toast);
        using var app = new HString(AppId());
        History().ClearWithId(app.Handle);
    }

    /// <summary>The tags of this app's toasts in the Action Center, in HultUI's group: for tests.</summary>
    internal IReadOnlyList<string> ShownTags()
    {
        lock (_gate)
        {
            using var app = new HString(AppId());
            ((IToastNotificationHistory2)History()).GetHistoryWithId(app.Handle, out var toasts);
            toasts.get_Size(out uint count);
            var tags = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                toasts.GetAt(i, out var toast);
                var named = (IToastNotification2)toast;
                named.get_Group(out nint group);
                named.get_Tag(out nint tag);
                if (WinRt.Take(group) == Group) tags.Add(WinRt.Take(tag));
                else WinRt.Take(tag);
            }
            return tags;
        }
    }

    /// <summary>The tags of this app's scheduled toasts in HultUI's group: for tests.</summary>
    internal IReadOnlyList<string> ScheduledTags()
    {
        lock (_gate)
            return [.. ScheduledToasts(Notifier()).Where(t => t.Group == Group).Select(t => t.Tag)];
    }

    /// <summary>The toast's XML: the tag as its launch argument (what a click hands the activator), the
    /// title and the body as ToastGeneric's two text lines, and an action per button, whose arguments
    /// are <see cref="ButtonArguments"/> (docs/design/NOTIFICATION-BUTTONS.md §6).</summary>
    internal static string Xml(SystemNotification notification)
    {
        var xml = new StringBuilder()
            .Append($"<toast launch=\"{SecurityElement.Escape(notification.Tag)}\"><visual><binding template=\"ToastGeneric\">")
            .Append($"<text>{SecurityElement.Escape(notification.Title)}</text><text>{SecurityElement.Escape(notification.Body)}</text>")
            .Append("</binding></visual>");
        if (notification.Buttons.Count > 0)
        {
            xml.Append("<actions>");
            foreach (var button in notification.Buttons)
                xml.Append($"<action content=\"{SecurityElement.Escape(button.Label)}\" ")
                    .Append($"arguments=\"{SecurityElement.Escape(ButtonArguments(notification.Tag, button))}\" ")
                    .Append($"activationType=\"{(button.OpensApp ? "foreground" : "background")}\"/>");
            xml.Append("</actions>");
        }
        return xml.Append("</toast>").ToString();
    }

    /// <summary>What a press on a button hands the activator: <c>hultui-button:</c>, then <c>f</c> for a
    /// button that opens the app or <c>b</c> for one that doesn't, the id and the tag, split by colons.
    /// An id has no colon, so the tag may.</summary>
    internal static string ButtonArguments(string tag, NotificationButton button) =>
        $"{SystemNotification.ReservedTagStart}{(button.OpensApp ? 'f' : 'b')}:{button.Id}:{tag}";

    /// <summary>The press in a toast's arguments; null for a tap on the body (the tag), and for
    /// arguments that start like a press but aren't one.</summary>
    internal static (NotificationButtonPress Press, bool OpensApp)? ParseButtonArguments(string arguments)
    {
        var prefix = SystemNotification.ReservedTagStart;
        if (!arguments.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var rest = arguments.AsSpan(prefix.Length);
        if (rest.Length < 2 || rest[0] is not ('f' or 'b') || rest[1] != ':') return null;
        bool opensApp = rest[0] == 'f';
        rest = rest[2..];
        int colon = rest.IndexOf(':');
        if (colon <= 0 || colon == rest.Length - 1) return null;
        return (new NotificationButtonPress(rest[(colon + 1)..].ToString(), rest[..colon].ToString()), opensApp);
    }

    /// <summary>
    /// The CLSID a click starts the app through: a name-based UUID (RFC 4122 version 5) of the app id,
    /// so it is the same on every machine and every run, and an installer can find it again under the
    /// app id's <c>CustomActivator</c>.
    /// </summary>
    internal static Guid ActivatorClsid(string appId)
    {
        Span<byte> name = stackalloc byte[16 + Encoding.UTF8.GetByteCount(appId)];
        ActivatorNamespace.TryWriteBytes(name[..16], bigEndian: true, out _);
        Encoding.UTF8.GetBytes(appId, name[16..]);
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(name, hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);   // version 5
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);   // RFC 4122 variant
        return new Guid(hash[..16], bigEndian: true);
    }

    // HultUI's own namespace for app ids' CLSIDs. Never change it: installed apps' keys are named by it.
    private static readonly Guid ActivatorNamespace = new("3c1b8f5e-6a0d-4f7e-9a51-2f4d6b0c8e17");

    /// <summary>The registry keys the app is registered under: the app id's, and its activator CLSID's.</summary>
    internal static (string AppKey, string ClsidKey) RegistryKeys(string appId) =>
        (@"Software\Classes\AppUserModelId\" + appId, $@"Software\Classes\CLSID\{ActivatorClsid(appId):B}");

    private string AppId()
    {
        lock (_gate) return (_registered ?? Setup).AppId;
    }

    private IToastNotifier Notifier()
    {
        lock (_gate)
        {
            var setup = Setup;
            if (_notifier is null || _registered != setup) Register(setup);
            return _notifier!;
        }
    }

    private IToastNotificationHistory History()
    {
        ((IToastNotificationManagerStatics2)_statics).get_History(out var history);
        return history;
    }

    private void Register(NotificationSetup setup)
    {
        if (RegistersApp)
        {
            var clsid = ActivatorClsid(setup.AppId);
            WriteRegistry(setup, clsid);
            ToastActivator.Register(clsid, this);
        }
        using var id = new HString(setup.AppId);
        _statics.CreateToastNotifierWithId(id.Handle, out var notifier);
        _notifier = notifier;
        _registered = setup;
        if (!Known(notifier)) Introduce(notifier, setup.AppId);
    }

    /// <summary>Whether Windows has seen a toast from the app id: its setting reads only once it has.</summary>
    private static bool Known(IToastNotifier notifier)
    {
        try
        {
            notifier.get_Setting(out _);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>
    /// Shows Windows the app: a toast with no pop-up, removed at once. Windows drops a scheduled toast
    /// for an app id it has never seen a toast from (it leaves the schedule at its time and never shows),
    /// so an app whose first notification is a scheduled one would lose it.
    /// </summary>
    private void Introduce(IToastNotifier notifier, string appId)
    {
        const string Tag = "hultui-hello", IntroGroup = "hultui-setup";
        try
        {
            _toasts.CreateToastNotification(Document(new(Tag, "", "")), out var toast);
            var named = (IToastNotification2)toast;
            using (var tag = new HString(Tag)) named.put_Tag(tag.Handle);
            using (var group = new HString(IntroGroup)) named.put_Group(group.Handle);
            named.put_SuppressPopup(1);
            notifier.Show(toast);
            using var t = new HString(Tag);
            using var g = new HString(IntroGroup);
            using var app = new HString(appId);
            History().RemoveGroupedTagWithId(t.Handle, g.Handle, app.Handle);
        }
        catch (COMException e)
        {
            Console.Error.WriteLine($"[HultUI] Notifications: could not introduce the app to Windows ({e.Message}); its first scheduled toast may not show.");
        }
    }

    private static void WriteRegistry(NotificationSetup setup, Guid clsid)
    {
        var (appKey, clsidKey) = RegistryKeys(setup.AppId);
        using (var key = Registry.CurrentUser.CreateSubKey(appKey))
        {
            key.SetValue("DisplayName", setup.DisplayName);
            if (setup.IconPath is { } icon && File.Exists(icon)) key.SetValue("IconUri", Path.GetFullPath(icon));
            else key.DeleteValue("IconUri", throwOnMissingValue: false);
            if (setup.AccentColor is { } c) key.SetValue("IconBackgroundColor", $"{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}");
            else key.DeleteValue("IconBackgroundColor", throwOnMissingValue: false);
            key.SetValue("CustomActivator", clsid.ToString("B"));
        }
        // Where COM starts the app for a click while it is closed: this exe, so a moved or rebuilt app
        // is found again on its next start.
        using var server = Registry.CurrentUser.CreateSubKey(clsidKey + @"\LocalServer32");
        server.SetValue("", $"\"{Environment.ProcessPath}\" {LaunchArgument}");
    }

    private static IXmlDocument Document(SystemNotification notification)
    {
        var document = WinRt.Activate<IXmlDocumentIO>("Windows.Data.Xml.Dom.XmlDocument");
        using var xml = new HString(Xml(notification));
        document.LoadXml(xml.Handle);
        return (IXmlDocument)document;
    }

    private static List<(IScheduledToastNotification Toast, string Tag, string Group)> ScheduledToasts(IToastNotifier notifier)
    {
        notifier.GetScheduledToastNotifications(out var list);
        list.get_Size(out uint count);
        var toasts = new List<(IScheduledToastNotification, string, string)>((int)count);
        for (uint i = 0; i < count; i++)
        {
            list.GetAt(i, out var toast);
            var named = (IScheduledToastNotification2)toast;
            named.get_Tag(out nint tag);
            named.get_Group(out nint group);
            toasts.Add((toast, WinRt.Take(tag), WinRt.Take(group)));
        }
        return toasts;
    }

    /// <summary>A click on the body (the tag) or a press on a button (<see cref="ButtonArguments"/>),
    /// from the COM activator on a COM thread.</summary>
    internal void Clicked(string arguments)
    {
        if (ParseButtonArguments(arguments) is { } pressed) OnPressed(pressed.Press, pressed.OpensApp);
        else if (arguments.StartsWith(SystemNotification.ReservedTagStart, StringComparison.Ordinal))
            Console.Error.WriteLine($"[HultUI] Notifications: a press with arguments HultUI doesn't read, dropped: \"{arguments}\"");
        else if (arguments.Length > 0) OnActivated(arguments);
    }
}

/// <summary>
/// The COM class a click on a toast, or a press on one of its buttons, reaches the app through
/// (<c>INotificationActivationCallback</c>),
/// registered in the process's multithreaded apartment so clicks arrive on COM's own threads, whatever
/// the UI thread's apartment and whether or not it is pumping messages.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class ToastActivator
{
    private const uint ClsctxLocalServer = 0x4;
    private const uint RegclsMultipleUse = 0x1;

    private static readonly Lock s_gate = new();
    private static WindowsNotifier? s_target;
    private static Guid s_clsid;
    private static uint s_cookie;
    private static nint s_mtaUsage;
    private static nint s_factory;

    /// <summary>Takes clicks for <paramref name="clsid"/> from now on, for <paramref name="target"/>.</summary>
    public static void Register(Guid clsid, WindowsNotifier target)
    {
        lock (s_gate)
        {
            s_target = target;
            if (s_cookie != 0 && s_clsid == clsid) return;
            if (s_mtaUsage == 0) WinRt.Check(CoIncrementMTAUsage(out s_mtaUsage), "CoIncrementMTAUsage");
            if (s_factory == 0) s_factory = WinRt.Wrappers.GetOrCreateComInterfaceForObject(new ActivatorFactory(), CreateComInterfaceFlags.None);
            int hr = 0;
            uint cookie = 0;
            uint old = s_cookie;
            // On a thread of the multithreaded apartment, which the usage count keeps alive after it
            // ends: the app's UI thread is single-threaded (apps are [STAThread]), and a class object
            // registered there would wait for its message loop.
            var thread = new Thread(() =>
            {
                if (old != 0) CoRevokeClassObject(old);
                hr = CoRegisterClassObject(clsid, s_factory, ClsctxLocalServer, RegclsMultipleUse, out cookie);
            })
            { IsBackground = true, Name = "HultUI toast activator" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            thread.Join();
            WinRt.Check(hr, "CoRegisterClassObject");
            s_cookie = cookie;
            s_clsid = clsid;
        }
    }

    /// <summary>Stops taking clicks: for tests, which register a test app id's class.</summary>
    internal static void Revoke()
    {
        lock (s_gate)
        {
            if (s_cookie == 0) return;
            uint cookie = s_cookie;
            var thread = new Thread(() => CoRevokeClassObject(cookie)) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            thread.Join();
            s_cookie = 0;
            s_target = null;
        }
    }

    /// <summary>Whether a class object is registered, and for which CLSID: for tests.</summary>
    internal static Guid? Registered
    {
        get
        {
            lock (s_gate) return s_cookie != 0 ? s_clsid : null;
        }
    }

    /// <summary>How many clicks COM has delivered to this process: for tests.</summary>
    internal static int Delivered;

    internal static void Deliver(string tag)
    {
        Interlocked.Increment(ref Delivered);
        WindowsNotifier? target;
        lock (s_gate) target = s_target;
        target?.Clicked(tag);
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoRegisterClassObject(in Guid clsid, nint unknown, uint context, uint flags, out uint cookie);

    [LibraryImport("ole32.dll")]
    private static partial int CoRevokeClassObject(uint cookie);

    [LibraryImport("ole32.dll")]
    private static partial int CoIncrementMTAUsage(out nint cookie);
}

[SupportedOSPlatform("windows")]
[GeneratedComClass]
internal sealed partial class ActivationCallback : INotificationActivationCallback
{
    public int Activate(nint appUserModelId, nint invokedArgs, nint data, uint count)
    {
        try
        {
            ToastActivator.Deliver(Marshal.PtrToStringUni(invokedArgs) ?? "");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[HultUI] Notifications: a click could not be delivered: {e}");
        }
        return 0;
    }
}

[SupportedOSPlatform("windows")]
[GeneratedComClass]
internal sealed partial class ActivatorFactory : IClassFactory
{
    private const int ClassENoAggregation = unchecked((int)0x80040110);

    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0) return ClassENoAggregation;
        nint unknown = WinRt.Wrappers.GetOrCreateComInterfaceForObject(new ActivationCallback(), CreateComInterfaceFlags.None);
        try
        {
            return Marshal.QueryInterface(unknown, iid, out instance);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public int LockServer(int doLock) => 0;
}
