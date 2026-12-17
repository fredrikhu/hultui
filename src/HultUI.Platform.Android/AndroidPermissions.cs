using System.Collections.Concurrent;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using SDL;
using Log = Android.Util.Log;

namespace HultUI.Platform.Android;

/// <summary>
/// Android's runtime permissions, behind <see cref="HultUI.Permissions"/> (docs/design/PERMISSIONS.md §4).
/// </summary>
/// <remarks>
/// <para><b>Through SDL.</b> The question is asked with <c>SDL_RequestAndroidPermission</c>, which
/// numbers every request in the process, SDL's own included (its audio recording asks for
/// <c>RECORD_AUDIO</c> itself, its camera for <c>CAMERA</c>): no request code of HultUI's can meet
/// one of SDL's. SDL calls back on the thread Android answers on: the main thread, after a question;
/// the calling thread, at once, when Android answers without one. So it is called on the main
/// thread, and everything here but <see cref="Check"/> runs there.</para>
/// <para><b>One question at a time.</b> Android shows one; a second request while one is open is
/// cancelled at once, with an empty answer that SDL reports as a no. Requests wait in a queue, two
/// for one permission share a question, and a request cancelled that way (one of SDL's own was
/// open) is asked again when the activity is back in front.</para>
/// <para><b>Only in front.</b> A request waits until the activity is resumed: from the background
/// Android may never show the question, and the activity would then refuse every later one.</para>
/// <para><b>Denied or blocked.</b> Android says only granted or not. Not granted is
/// <see cref="PermissionStatus.Denied"/> while Android would explain (its "rationale"): the person
/// said no once. With no rationale it is either never asked, or never asked again (two noes from
/// Android 11; "Don't ask again" on Android 10). The difference is kept here: a permission the
/// person said no to (<see cref="SaidNo"/>). After a request, a no with no rationale is blocked when
/// there was one before (the second no), when the person said no before, or when the answer came
/// faster than anyone reads a question (<see cref="NoQuestionWithin"/>): Android answered by itself.
/// Otherwise a question showed and was closed with no choice (Back, a tap outside), and Android asks
/// again next time. Whether a question showed cannot be seen from the activity: Android starts its
/// question's activity even when it answers by itself, so the app's activity pauses and loses its
/// window's focus either way (measured on API 35).</para>
/// </remarks>
internal sealed unsafe class AndroidPermissions : IPermissionPlatform
{
    private const string Tag = "HultUI";
    private const int MaxCancelled = 3;

    /// <summary>An answer sooner than this had no question behind it: a question takes a quarter of
    /// a second to slide in, and longer to read. Android's own answer without one came in 45 ms on
    /// the emulator.</summary>
    private static readonly TimeSpan NoQuestionWithin = TimeSpan.FromMilliseconds(500);

    private readonly Activity _activity;
    private readonly ISharedPreferences? _remembered;
    private readonly HashSet<string> _declared;
    private readonly ConcurrentDictionary<string, bool> _reportedUndeclared = new();
    private readonly Handler _main = new(Looper.MainLooper!);

    // The main thread's alone.
    private readonly List<Question> _queue = [];
    private Question? _asking;
    private bool _resumed;
    // A question Android cancelled waits for the activity's next resume, or a second, before it is
    // asked again: asked at once, Android cancels it again while the other question is open.
    private bool _holdForOther;
    private bool _destroyed;
    private bool _inSdlCall;
    private int _nextId;

    /// <summary>The one live instance, for SDL's callback, which carries only a number.</summary>
    private static AndroidPermissions? s_current;

    /// <summary>Made in the activity's <c>OnCreate</c>, on the main thread, before its first resume.</summary>
    public AndroidPermissions(Activity activity)
    {
        _activity = activity;
        _remembered = activity.GetSharedPreferences("hultui.permissions", FileCreationMode.Private);
        _declared = DeclaredPermissions(activity);
        s_current = this;
    }

    private static HashSet<string> DeclaredPermissions(Activity activity)
    {
        try
        {
            var name = activity.PackageName!;
#pragma warning disable CA1422 // obsolete from Android 13, where the PackageInfoFlags form does the same
            var info = activity.PackageManager!.GetPackageInfo(name, PackageInfoFlags.Permissions);
#pragma warning restore CA1422
            return new HashSet<string>(info?.RequestedPermissions ?? [], StringComparer.Ordinal);
        }
        catch (PackageManager.NameNotFoundException)
        {
            return [];
        }
    }

    // ──── Where it stands: any thread ────

    public PermissionStatus Check(HultUI.Permissions.Key permission)
    {
        string name = permission.AndroidName;
        if (IsOldNotifications(permission)) return NotificationsOn() ? PermissionStatus.Granted : PermissionStatus.Blocked;
        if (!Declared(name)) return PermissionStatus.NotDeclared;
        if (Has(name))
        {
            Forget(name);
            return PermissionStatus.Granted;
        }
        if (_activity.ShouldShowRequestPermissionRationale(name))
        {
            Remember(name);
            return PermissionStatus.Denied;
        }
        return SaidNo(name) ? PermissionStatus.Blocked : PermissionStatus.Denied;
    }

    /// <summary>Notifications before Android 13: no permission to ask for, only the app's
    /// notifications switch in the settings.</summary>
    private static bool IsOldNotifications(HultUI.Permissions.Key permission) =>
        permission.Known == AppPermission.Notifications && !OperatingSystem.IsAndroidVersionAtLeast(33);

    private bool NotificationsOn() =>
        (_activity.GetSystemService(Context.NotificationService) as NotificationManager)?.AreNotificationsEnabled() ?? true;

    private bool Has(string name) => _activity.CheckSelfPermission(name) == Permission.Granted;

    /// <summary>Whether the manifest lists <paramref name="name"/>; logs it once when it does not.</summary>
    private bool Declared(string name)
    {
        if (_declared.Contains(name)) return true;
        if (_reportedUndeclared.TryAdd(name, true))
            Log.Error(Tag, $"Permissions: {name} is not in this app's manifest, so Android refuses it without asking. "
                + $"Add [assembly: UsesPermission(\"{name}\")] to the app.");
        return false;
    }

    /// <summary>Whether the person said no to <paramref name="name"/> before (kept across runs: Android
    /// keeps its own record across them too).</summary>
    private bool SaidNo(string name) => _remembered?.GetBoolean(name, false) ?? false;

    private void Remember(string name)
    {
        if (_remembered is not null && !SaidNo(name)) _remembered.Edit()!.PutBoolean(name, true)!.Apply();
    }

    private void Forget(string name)
    {
        if (_remembered is not null && SaidNo(name)) _remembered.Edit()!.Remove(name)!.Apply();
    }

    // ──── Asking ────

    public Task<PermissionStatus> RequestAsync(HultUI.Permissions.Key permission)
    {
        var now = Check(permission);
        // Granted and undeclared need no question; old notifications have none to ask. Blocked is
        // asked all the same: Android answers at once when it is, and shows the question when the
        // person reset it in the settings since.
        if (now is PermissionStatus.Granted or PermissionStatus.NotDeclared || IsOldNotifications(permission))
            return Task.FromResult(now);
        var done = new TaskCompletionSource<PermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        _activity.RunOnUiThread(() => Enqueue(permission.AndroidName, done));
        return done.Task;
    }

    private void Enqueue(string name, TaskCompletionSource<PermissionStatus> done)
    {
        if (_destroyed)
        {
            done.TrySetResult(Check(HultUI.Permissions.Key.Of(name)));
            return;
        }
        var question = _asking is { } open && open.Permission == name ? open : _queue.Find(q => q.Permission == name);
        if (question is null) _queue.Add(question = new Question(name));
        question.Waiting.Add(done);
        Ask();
    }

    /// <summary>Asks the next question, when the activity is in front and none is open.</summary>
    private void Ask()
    {
        while (_asking is null && _resumed && !_holdForOther && !_destroyed && _queue.Count > 0)
        {
            var question = _queue[0];
            _queue.RemoveAt(0);
            if (Has(question.Permission))
            {
                // Allowed meanwhile (another request, the settings).
                Settle(question, PermissionStatus.Granted);
                continue;
            }
            question.Id = ++_nextId;
            question.RationaleBefore = _activity.ShouldShowRequestPermissionRationale(question.Permission);
            question.Started = Stopwatch.GetTimestamp();
            _asking = question;
            bool started;
            byte[] name = Encoding.UTF8.GetBytes(question.Permission + "\0");
            _inSdlCall = true;
            try
            {
                fixed (byte* p = name)
                    started = global::SDL.SDL3.SDL_RequestAndroidPermission(p, &SdlAnswered, (IntPtr)question.Id);
            }
            finally
            {
                _inSdlCall = false;
            }
            if (!started && _asking == question)
            {
                Log.Warn(Tag, $"Permissions: SDL could not ask for {question.Permission}: {(global::SDL.SDL3.SDL_GetError())}");
                _asking = null;
                Settle(question, Check(HultUI.Permissions.Key.Of(question.Permission)));
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SdlAnswered(IntPtr userdata, byte* permission, SDLBool granted)
    {
        try
        {
            s_current?.Answered((int)userdata, granted);
        }
        catch (Exception e)
        {
            // Never into SDL's frame.
            Log.Error(Tag, "Permissions: an answer could not be handled: " + e);
        }
    }

    /// <summary>SDL's answer, on the main thread.</summary>
    private void Answered(int id, bool granted)
    {
        // A question settled already, when the activity went: nothing waits on it.
        if (_asking is not { } question || question.Id != id) return;
        _asking = null;
        if (_inSdlCall && !granted)
        {
            // Android answered inside the request with no question: one was open already (SDL's own, or
            // the app's own RequestPermissions), and Android cancels the second. Asked again once the
            // activity is back in front; after three such answers, it says where it stands.
            if (++question.Cancelled >= MaxCancelled)
            {
                Settle(question, Check(HultUI.Permissions.Key.Of(question.Permission)));
                return;
            }
            Log.Info(Tag, $"Permissions: {question.Permission}: another question was open; asking again later");
            _queue.Insert(0, question);
            // Back in front asks again; so does a second, should the other question never show.
            _holdForOther = true;
            _main.PostDelayed(() =>
            {
                _holdForOther = false;
                Ask();
            }, 1000);
            return;
        }
        var took = Stopwatch.GetElapsedTime(question.Started);
        var status = granted || Has(question.Permission) ? PermissionStatus.Granted : AfterNo(question, took);
        if (status == PermissionStatus.Granted) Forget(question.Permission);
        Log.Info(Tag, $"Permissions: {question.Permission}: {status} after {(long)took.TotalMilliseconds} ms "
            + $"(rationale {question.RationaleBefore} -> {_activity.ShouldShowRequestPermissionRationale(question.Permission)})");
        Settle(question, status);
        Ask();
    }

    /// <summary>Where a permission Android just refused stands (see the class's remarks).</summary>
    private PermissionStatus AfterNo(Question question, TimeSpan took)
    {
        string name = question.Permission;
        if (_activity.ShouldShowRequestPermissionRationale(name))
        {
            Remember(name);
            return PermissionStatus.Denied;
        }
        // The second no; a no said before; or no question at all. A question Android starts cold (its
        // process asleep) may take longer: the no said before still tells.
        if (question.RationaleBefore || SaidNo(name) || took < NoQuestionWithin)
        {
            Remember(name);
            return PermissionStatus.Blocked;
        }
        // Shown, and closed with no choice (Back, a tap outside): Android asks again next time.
        Forget(name);
        return PermissionStatus.Denied;
    }

    private static void Settle(Question question, PermissionStatus status)
    {
        foreach (var done in question.Waiting) done.TrySetResult(status);
        question.Waiting.Clear();
    }

    public bool OpenSettings(AppPermission? permission)
    {
        try
        {
            var package = _activity.PackageName;
            var intent = permission == AppPermission.Notifications && OperatingSystem.IsAndroidVersionAtLeast(26)
                ? new Intent(global::Android.Provider.Settings.ActionAppNotificationSettings)
                    .PutExtra(global::Android.Provider.Settings.ExtraAppPackage, package)
                : new Intent(global::Android.Provider.Settings.ActionApplicationDetailsSettings,
                    global::Android.Net.Uri.FromParts("package", package, null));
            _activity.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            // A device with no such page (some TVs).
            return false;
        }
    }

    // ──── The activity's life: main thread ────

    internal void Resumed()
    {
        _resumed = true;
        _holdForOther = false;
        Ask();
    }

    internal void Paused() => _resumed = false;

    /// <summary>The activity going: every open request says where its permission stands now, so none
    /// waits for an answer that would come to an activity that is gone.</summary>
    internal void Destroyed()
    {
        _destroyed = true;
        var open = new List<Question>(_queue);
        if (_asking is { } asking) open.Insert(0, asking);
        _asking = null;
        _queue.Clear();
        foreach (var question in open)
        {
            var status = Check(HultUI.Permissions.Key.Of(question.Permission));
            Log.Info(Tag, $"Permissions: {question.Permission}: the activity went with the request open: {status}");
            Settle(question, status);
        }
        if (s_current == this) s_current = null;
    }

    private sealed class Question(string permission)
    {
        public readonly string Permission = permission;
        public readonly List<TaskCompletionSource<PermissionStatus>> Waiting = [];
        public int Id;
        public bool RationaleBefore;
        public long Started;
        public int Cancelled;
    }
}
