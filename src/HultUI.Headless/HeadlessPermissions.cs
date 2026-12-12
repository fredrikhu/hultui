namespace HultUI.Headless;

/// <summary>
/// The permissions of a headless session (<see cref="HeadlessSession.Permissions"/>), which
/// <see cref="Permissions"/> answers from while the session's app runs: a status for each
/// permission, and what the person answers when the system would ask (docs/design/PERMISSIONS.md §6).
///
/// <para>It acts as Android does. A request for a permission that is <see cref="PermissionStatus.Denied"/>
/// shows a question, which the next scripted answer settles; granted, blocked and undeclared ones come
/// back at once, with no question. Unset, every permission is granted, as on the desktop, so a test that
/// never thinks of permissions sees no question.</para>
/// </summary>
/// <example>
/// <code>
/// session.Permissions[AppPermission.Microphone] = PermissionStatus.Denied;
/// session.Permissions.EnqueueAnswer(PermissionStatus.Blocked);   // "Don't allow", a second time
/// // ... the app asks ...
/// Assert.Single(session.Permissions.Questions);
/// </code>
/// </example>
public sealed class HeadlessPermissions : IPermissionPlatform
{
    private readonly object _gate = new();
    private readonly Dictionary<string, PermissionStatus> _status = new(StringComparer.Ordinal);
    private readonly Queue<PermissionStatus> _answers = new();
    private readonly List<string> _questions = [];
    private readonly List<(string Permission, TaskCompletionSource<PermissionStatus> Done)> _open = [];
    private readonly List<AppPermission?> _settingsOpened = [];

    /// <summary>Where <paramref name="permission"/> stands: granted until set.</summary>
    public PermissionStatus this[AppPermission permission]
    {
        get => Get(Permissions.Key.Of(permission));
        set => Set(Permissions.Key.Of(permission), value);
    }

    /// <summary>Where the Android permission named <paramref name="androidPermission"/> stands:
    /// granted until set. The names of <see cref="AppPermission"/>'s members
    /// (<c>android.permission.RECORD_AUDIO</c>) are those permissions.</summary>
    public PermissionStatus this[string androidPermission]
    {
        get => Get(Permissions.Key.Of(androidPermission));
        set => Set(Permissions.Key.Of(androidPermission), value);
    }

    /// <summary>
    /// What the person answers the next question with: <see cref="PermissionStatus.Granted"/> for
    /// Allow, <see cref="PermissionStatus.Denied"/> for Don't allow, <see cref="PermissionStatus.Blocked"/>
    /// for Don't allow when it is the last time the system asks. Answers are used in order; a question
    /// past the end is answered Don't allow, as a question closed without an answer would be.
    /// The permission takes the answer as its status.
    /// </summary>
    public void EnqueueAnswer(PermissionStatus answer)
    {
        lock (_gate) _answers.Enqueue(answer);
    }

    /// <summary>
    /// Whether questions wait for <see cref="Answer"/> instead of taking the scripted answers at once:
    /// for a test of what the app shows while the question is open.
    /// </summary>
    public bool HoldQuestions { get; set; }

    /// <summary>The permissions a question was shown for, in order (by Android name:
    /// <c>android.permission.RECORD_AUDIO</c>).</summary>
    public IReadOnlyList<string> Questions
    {
        get { lock (_gate) return [.. _questions]; }
    }

    /// <summary>How many held questions are open.</summary>
    public int OpenQuestions
    {
        get { lock (_gate) return _open.Count; }
    }

    /// <summary>Answers the oldest held question (<see cref="HoldQuestions"/>). The app's
    /// <c>await</c> goes on in the session's next pump.</summary>
    public void Answer(PermissionStatus answer)
    {
        (string Permission, TaskCompletionSource<PermissionStatus> Done) open;
        lock (_gate)
        {
            if (_open.Count == 0) throw new InvalidOperationException("No question is open.");
            open = _open[0];
            _open.RemoveAt(0);
            // Every request for it waits on the one question, as on Android.
            _status[open.Permission] = answer;
        }
        open.Done.TrySetResult(answer);
    }

    /// <summary>The settings pages the app opened, in order: null for the app's own
    /// (<see cref="Permissions.OpenAppSettings()"/>), else the permission's.</summary>
    public IReadOnlyList<AppPermission?> SettingsOpened
    {
        get { lock (_gate) return [.. _settingsOpened]; }
    }

    /// <summary>Whether <see cref="Permissions.OpenAppSettings()"/> finds a page to open (it does
    /// on Android). Set false for a platform with none.</summary>
    public bool HasSettings { get; set; } = true;

    private PermissionStatus Get(Permissions.Key key)
    {
        lock (_gate) return _status.TryGetValue(key.AndroidName, out var status) ? status : PermissionStatus.Granted;
    }

    private void Set(Permissions.Key key, PermissionStatus status)
    {
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status), status, null);
        lock (_gate) _status[key.AndroidName] = status;
    }

    PermissionStatus IPermissionPlatform.Check(Permissions.Key permission) => Get(permission);

    Task<PermissionStatus> IPermissionPlatform.RequestAsync(Permissions.Key permission)
    {
        lock (_gate)
        {
            var now = _status.TryGetValue(permission.AndroidName, out var s) ? s : PermissionStatus.Granted;
            if (now != PermissionStatus.Denied) return Task.FromResult(now);
            // A question already open for it: this request waits on that one.
            foreach (var (name, done) in _open)
                if (name == permission.AndroidName) return done.Task;
            _questions.Add(permission.AndroidName);
            if (HoldQuestions)
            {
                // Completed in Answer, which hands it to the app's queue there and then (Permissions
                // posts it to the UI thread), so the test's next pump finds it.
                var done = new TaskCompletionSource<PermissionStatus>();
                _open.Add((permission.AndroidName, done));
                return done.Task;
            }
            var answer = _answers.Count > 0 ? _answers.Dequeue() : PermissionStatus.Denied;
            _status[permission.AndroidName] = answer;
            return Task.FromResult(answer);
        }
    }

    bool IPermissionPlatform.OpenSettings(AppPermission? permission)
    {
        lock (_gate) _settingsOpened.Add(permission);
        return HasSettings;
    }
}
