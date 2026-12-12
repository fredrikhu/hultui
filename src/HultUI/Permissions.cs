using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace HultUI;

/// <summary>What an app asks the person's leave for while it runs (docs/design/PERMISSIONS.md).
/// For anything else on Android, pass the permission's own name to <see cref="Permissions"/>.</summary>
public enum AppPermission
{
    /// <summary>Recording sound. Android's <c>RECORD_AUDIO</c>; on Windows, the microphone's
    /// privacy settings.</summary>
    Microphone,

    /// <summary>Showing notifications. Android's <c>POST_NOTIFICATIONS</c> from Android 13; before
    /// it there is no permission, and it is granted unless notifications are off for the app.</summary>
    Notifications,

    /// <summary>The camera. Android's <c>CAMERA</c>; on Windows, the camera's privacy settings.</summary>
    Camera,
}

/// <summary>Where a permission stands (docs/design/PERMISSIONS.md §3).</summary>
public enum PermissionStatus
{
    /// <summary>The app has it.</summary>
    Granted,

    /// <summary>The app does not have it, and asking shows the system's question.</summary>
    Denied,

    /// <summary>The app does not have it, and the system will not ask again: tell the person to turn
    /// it on in the settings, and offer <see cref="Permissions.OpenAppSettings(AppPermission)"/>.
    /// On Android, after two refusals (one, with "Don't ask again", on Android 10); on Windows, when a
    /// privacy setting is off.</summary>
    Blocked,

    /// <summary>The app's manifest does not list it (Android), so the system refuses it without
    /// asking. A mistake in the app, not the person's choice: add <c>[assembly: UsesPermission(...)]</c>.
    /// HultUI also logs it.</summary>
    NotDeclared,
}

/// <summary>
/// The person's leave for the microphone, notifications, the camera, and on Android any other
/// runtime permission: where it stands, and asking for it (docs/design/PERMISSIONS.md).
/// </summary>
/// <remarks>
/// <para><b>Android.</b> The system's question runs on Android's main thread, one at a time: requests
/// made together wait their turn, and two for the same permission share one question. A request
/// made while the app is in the background waits until it is back on screen. The answer comes back
/// on HultUI's UI thread. Registered by <c>HultUI.Platform.Android</c>'s activity.</para>
/// <para><b>Windows.</b> No question exists for a desktop app. The microphone and the camera are
/// <see cref="PermissionStatus.Blocked"/> when one of Windows' privacy switches for them is off
/// (the device's, the person's for apps, or the person's for desktop apps), else granted.
/// Notifications are granted. Asking says where it stands.</para>
/// <para><b>Linux.</b> Everything is granted: there is no such permission for a desktop app, and
/// under Flatpak the portals ask the person themselves when the app uses the device.</para>
/// <para><b>Tests.</b> In a HultUI.Headless session the session's <c>Permissions</c> answers:
/// a status for each permission and the person's answer to each question, set by the test.</para>
/// </remarks>
public static class Permissions
{
    /// <summary>Where <paramref name="permission"/> stands now. Never asks. Any thread.</summary>
    public static PermissionStatus Check(AppPermission permission) => Platform.Check(Key.Of(permission));

    /// <summary>Where the Android permission named <paramref name="androidPermission"/>
    /// (<c>"android.permission.ACCESS_FINE_LOCATION"</c>) stands now. Granted elsewhere. Any thread.</summary>
    public static PermissionStatus Check(string androidPermission) => Platform.Check(Key.Of(androidPermission));

    /// <summary>
    /// Asks for <paramref name="permission"/> where the system can ask, and says where it stands
    /// after. Granted, blocked and undeclared come back at once, with no question. Any thread; the
    /// answer comes back on HultUI's UI thread when it has to wait for the person.
    /// </summary>
    public static Task<PermissionStatus> RequestAsync(AppPermission permission) =>
        OnUiThread(Platform.RequestAsync(Key.Of(permission)));

    /// <summary><see cref="RequestAsync(AppPermission)"/> for the Android permission named
    /// <paramref name="androidPermission"/>, as the device's Android version knows it. Granted at
    /// once elsewhere.</summary>
    public static Task<PermissionStatus> RequestAsync(string androidPermission) =>
        OnUiThread(Platform.RequestAsync(Key.Of(androidPermission)));

    /// <summary>Opens the system's settings for this app, where the person turns its permissions
    /// on: Android's app info page. False where there is none (Windows and Linux, for an app that
    /// is not packaged).</summary>
    public static bool OpenAppSettings() => Platform.OpenSettings(null);

    /// <summary>Opens the system's settings page for <paramref name="permission"/>: on Android the
    /// app's info page (its notification settings, for notifications), on Windows the privacy page
    /// for the microphone or the camera, or notifications. False where there is none.</summary>
    public static bool OpenAppSettings(AppPermission permission) => Platform.OpenSettings(permission);

    // ──── The platform's side ────

    private static readonly IPermissionPlatform BuiltIn = new DesktopPermissions();
    private static IPermissionPlatform? s_platform;

    /// <summary>A platform package's permissions, used from now on: Android's, which this
    /// <c>net11.0</c> assembly cannot reach (docs/design/ANDROID-PLATFORM.md §2). Null goes back to
    /// the built-in desktop ones.</summary>
    internal static void UsePlatform(IPermissionPlatform? platform) => s_platform = platform;

    /// <summary>The application's own, for a headless session's; else the registered platform's;
    /// else the desktop's.</summary>
    private static IPermissionPlatform Platform =>
        Application.ForCallingCode?.Platform is IPermissionSource { Permissions: { } own } ? own
        : s_platform ?? BuiltIn;

    /// <summary>
    /// The platform's answer, completed on the UI thread of the application the caller runs for, so
    /// code after an <c>await</c> runs there even without a synchronization context. An answer
    /// already there stays on the caller's thread. Should that application go before it runs the
    /// completion (an Android activity destroyed with a question open), it completes on the thread
    /// that answered: the task never hangs.
    /// </summary>
    private static Task<PermissionStatus> OnUiThread(Task<PermissionStatus> answer)
    {
        if (answer.IsCompleted || Application.ForCallingCode is not { } app) return answer;
        var result = new TaskCompletionSource<PermissionStatus>();
        answer.ContinueWith(done =>
        {
            void Complete()
            {
                if (done.IsFaulted) result.TrySetException(done.Exception!.InnerExceptions);
                else if (done.IsCanceled) result.TrySetCanceled();
                else result.TrySetResult(done.Result);
            }
            if (!app.PostUnlessGone(Complete)) Complete();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return result.Task;
    }

    /// <summary>The Android names of <see cref="AppPermission"/>'s members.</summary>
    internal const string RecordAudio = "android.permission.RECORD_AUDIO";
    internal const string PostNotifications = "android.permission.POST_NOTIFICATIONS";
    internal const string Camera = "android.permission.CAMERA";

    /// <summary>A permission as the platform is asked about it: one of HultUI's, with its Android
    /// name, or only an Android name. <see cref="Of(string)"/> gives one of HultUI's for its Android
    /// name, so both spellings are one permission.</summary>
    internal readonly record struct Key(AppPermission? Known, string AndroidName)
    {
        public static Key Of(AppPermission permission) => new(permission, permission switch
        {
            AppPermission.Microphone => RecordAudio,
            AppPermission.Notifications => PostNotifications,
            AppPermission.Camera => Camera,
            _ => throw new ArgumentOutOfRangeException(nameof(permission), permission, null),
        });

        public static Key Of(string androidPermission)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(androidPermission);
            return androidPermission switch
            {
                RecordAudio => Of(AppPermission.Microphone),
                PostNotifications => Of(AppPermission.Notifications),
                Camera => Of(AppPermission.Camera),
                _ => new(null, androidPermission),
            };
        }

        public override string ToString() => AndroidName;
    }
}

/// <summary>Where permissions come from: the desktop's, Android's, a headless session's.</summary>
internal interface IPermissionPlatform
{
    PermissionStatus Check(Permissions.Key permission);

    /// <summary>Asks where the system can, and says where it stands after. The task may complete
    /// on any thread; <see cref="Permissions"/> brings it to the UI thread.</summary>
    Task<PermissionStatus> RequestAsync(Permissions.Key permission);

    /// <summary>The app's settings, or the page for <paramref name="permission"/>; false where
    /// there is none.</summary>
    bool OpenSettings(AppPermission? permission);
}

/// <summary>A windowing platform with permissions of its own: a headless session's, so sessions side
/// by side each answer for themselves.</summary>
internal interface IPermissionSource
{
    IPermissionPlatform Permissions { get; }
}

/// <summary>
/// Windows and Linux (docs/design/PERMISSIONS.md §5). Neither has a question to ask a desktop app.
/// Windows keeps the microphone and the camera behind privacy switches, read from the registry
/// where its Settings app keeps them; everything else is granted.
/// </summary>
internal sealed class DesktopPermissions : IPermissionPlatform
{
    public PermissionStatus Check(Permissions.Key permission)
    {
        if (!OperatingSystem.IsWindows()) return PermissionStatus.Granted;
        return permission.Known switch
        {
            AppPermission.Microphone => WindowsConsent("microphone"),
            AppPermission.Camera => WindowsConsent("webcam"),
            // Once HultUI shows notifications, ToastNotifier.Setting says whether they are off for it.
            _ => PermissionStatus.Granted,
        };
    }

    public Task<PermissionStatus> RequestAsync(Permissions.Key permission) => Task.FromResult(Check(permission));

    public bool OpenSettings(AppPermission? permission)
    {
        if (!OperatingSystem.IsWindows()) return false;
        // An app that is not packaged has no settings page of its own: only the privacy pages.
        string? page = permission switch
        {
            AppPermission.Microphone => "ms-settings:privacy-microphone",
            AppPermission.Camera => "ms-settings:privacy-webcam",
            AppPermission.Notifications => "ms-settings:notifications",
            _ => null,
        };
        if (page is null) return false;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    /// <summary>
    /// Windows' three switches for a device a desktop app uses, where Settings → Privacy keeps them:
    /// the device's ("Microphone access", for every user), the person's for apps ("Let apps access
    /// your microphone") and the person's for desktop apps ("Let desktop apps access your
    /// microphone"). Any one at <c>Deny</c> keeps the device from this app, and only the person can
    /// turn it on, in Settings. A switch never set is on. The keys under <c>NonPackaged</c> name the
    /// programs that used the device and when; they are not switches.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static PermissionStatus WindowsConsent(string capability) => WindowsConsent(capability, ReadConsent);

    /// <summary><see cref="WindowsConsent(string)"/> with the switches read by
    /// <paramref name="read"/>(machine-wide, key under the hive): its <c>Value</c>, or null.</summary>
    internal static PermissionStatus WindowsConsent(string capability, Func<bool, string, string?> read)
    {
        static bool Deny(string? value) => string.Equals(value, "Deny", StringComparison.OrdinalIgnoreCase);
        return Deny(read(true, ConsentStore + capability))
            || Deny(read(false, ConsentStore + capability))
            || Deny(read(false, ConsentStore + capability + @"\NonPackaged"))
                ? PermissionStatus.Blocked
                : PermissionStatus.Granted;
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadConsent(bool machine, string path)
    {
        try
        {
            using var key = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(path);
            return key?.GetValue("Value") as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            // Unreadable: the capture call says whether the device is there for the app.
            return null;
        }
    }
}
