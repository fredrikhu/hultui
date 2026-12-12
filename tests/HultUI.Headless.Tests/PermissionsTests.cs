using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="Permissions"/> answered by a headless session's <see cref="HeadlessPermissions"/>
/// (docs/design/PERMISSIONS.md §6): a status per permission, a question only for a denied one, the
/// answer brought to the UI thread, and the desktop's Windows privacy switches.
/// </summary>
public sealed class PermissionsTests
{
    /// <summary>The answer of a request that needed no wait.</summary>
    private static PermissionStatus Answered(Task<PermissionStatus> asked)
    {
        Assert.True(asked.IsCompleted, "the request is still waiting");
        return asked.Result;
    }

    /// <summary>Runs <paramref name="work"/> on a pool thread, as a worker the app started (the
    /// application flows to it with the ExecutionContext), and hands back what it returned.</summary>
    private static T OnAWorker<T>(Func<T> work)
    {
        T result = default!;
        Task.Run(() => { result = work(); }).Wait();
        return result;
    }

    [Fact]
    public void Unset_EverythingIsGranted_WithNoQuestion()
    {
        using var session = HeadlessSession.Create();

        Assert.Equal(PermissionStatus.Granted, Permissions.Check(AppPermission.Microphone));
        Assert.Equal(PermissionStatus.Granted, Answered(Permissions.RequestAsync(AppPermission.Notifications)));
        Assert.Equal(PermissionStatus.Granted, Permissions.Check("android.permission.ACCESS_FINE_LOCATION"));
        Assert.Empty(session.Permissions.Questions);
    }

    [Fact]
    public void Denied_AsksTheQuestion_AndTakesTheAnswer()
    {
        using var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Microphone] = PermissionStatus.Denied;
        session.Permissions.EnqueueAnswer(PermissionStatus.Granted);

        Assert.Equal(PermissionStatus.Granted, Answered(Permissions.RequestAsync(AppPermission.Microphone)));
        Assert.Equal(["android.permission.RECORD_AUDIO"], session.Permissions.Questions);
        Assert.Equal(PermissionStatus.Granted, Permissions.Check(AppPermission.Microphone));
    }

    [Fact]
    public void AQuestionWithNoScriptedAnswer_IsDontAllow()
    {
        using var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Camera] = PermissionStatus.Denied;

        Assert.Equal(PermissionStatus.Denied, Answered(Permissions.RequestAsync(AppPermission.Camera)));
        Assert.Single(session.Permissions.Questions);
    }

    [Fact]
    public void TheDeniedThenBlockedPath_AsOnAndroid11()
    {
        using var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Microphone] = PermissionStatus.Denied;
        session.Permissions.EnqueueAnswer(PermissionStatus.Denied);    // Don't allow
        session.Permissions.EnqueueAnswer(PermissionStatus.Blocked);   // Don't allow, the second time

        Assert.Equal(PermissionStatus.Denied, Answered(Permissions.RequestAsync(AppPermission.Microphone)));
        Assert.Equal(PermissionStatus.Blocked, Answered(Permissions.RequestAsync(AppPermission.Microphone)));
        // Blocked: no more questions, and the app sends the person to the settings.
        Assert.Equal(PermissionStatus.Blocked, Answered(Permissions.RequestAsync(AppPermission.Microphone)));
        Assert.Equal(2, session.Permissions.Questions.Count);
        Assert.True(Permissions.OpenAppSettings(AppPermission.Microphone));
        Assert.Equal([AppPermission.Microphone], session.Permissions.SettingsOpened);
    }

    [Theory]
    [InlineData(PermissionStatus.Blocked)]
    [InlineData(PermissionStatus.NotDeclared)]
    [InlineData(PermissionStatus.Granted)]
    public void OnlyADeniedPermission_IsAsked(PermissionStatus status)
    {
        using var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Notifications] = status;
        session.Permissions.EnqueueAnswer(PermissionStatus.Granted);

        Assert.Equal(status, Answered(Permissions.RequestAsync(AppPermission.Notifications)));
        Assert.Empty(session.Permissions.Questions);
    }

    [Fact]
    public void AnAndroidName_IsTheSamePermission_AsItsMember()
    {
        using var session = HeadlessSession.Create();
        session.Permissions["android.permission.POST_NOTIFICATIONS"] = PermissionStatus.Blocked;
        session.Permissions["android.permission.ACCESS_FINE_LOCATION"] = PermissionStatus.Denied;

        Assert.Equal(PermissionStatus.Blocked, Permissions.Check(AppPermission.Notifications));
        Assert.Equal(PermissionStatus.Blocked, session.Permissions[AppPermission.Notifications]);
        Assert.Equal(PermissionStatus.Denied, Permissions.Check("android.permission.ACCESS_FINE_LOCATION"));
        Assert.Equal(PermissionStatus.Denied, Answered(Permissions.RequestAsync("android.permission.ACCESS_FINE_LOCATION")));
        Assert.Equal(["android.permission.ACCESS_FINE_LOCATION"], session.Permissions.Questions);
    }

    [Fact]
    public void ABlankAndroidName_IsRefused()
    {
        using var session = HeadlessSession.Create();

        Assert.ThrowsAny<ArgumentException>(() => Permissions.Check(" "));
        Assert.ThrowsAny<ArgumentException>(() => { _ = Permissions.RequestAsync(""); });
    }

    [Fact]
    public void AHeldQuestion_AnswersTwoRequestsAtOnce_OnTheUiThread_AtTheNextPump()
    {
        using var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Microphone] = PermissionStatus.Denied;
        session.Permissions.HoldQuestions = true;
        int uiThread = Environment.CurrentManagedThreadId;

        // One from the UI thread, one from a worker the app started: both wait on the one question.
        var fromUi = Permissions.RequestAsync(AppPermission.Microphone);
        var fromWorker = OnAWorker(() => Permissions.RequestAsync(AppPermission.Microphone));
        var threads = new List<int>();
        foreach (var asked in new[] { fromUi, fromWorker })
            asked.ContinueWith(_ => { lock (threads) threads.Add(Environment.CurrentManagedThreadId); },
                TaskContinuationOptions.ExecuteSynchronously);

        Assert.Equal(1, session.Permissions.OpenQuestions);
        Assert.Single(session.Permissions.Questions);
        Assert.Equal(PermissionStatus.Denied, Permissions.Check(AppPermission.Microphone));

        session.Permissions.Answer(PermissionStatus.Granted);
        Assert.False(fromUi.IsCompleted, "the answer came before the UI thread's turn");

        session.PumpFrame();

        Assert.Equal(PermissionStatus.Granted, Answered(fromUi));
        Assert.Equal(PermissionStatus.Granted, Answered(fromWorker));
        Assert.Equal([uiThread, uiThread], threads);
        Assert.Equal(PermissionStatus.Granted, Permissions.Check(AppPermission.Microphone));
    }

    [Fact]
    public void AQuestionAnsweredAfterTheAppIsGone_StillCompletes()
    {
        var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Camera] = PermissionStatus.Denied;
        session.Permissions.HoldQuestions = true;
        var permissions = session.Permissions;
        var asked = Permissions.RequestAsync(AppPermission.Camera);

        session.Dispose();
        permissions.Answer(PermissionStatus.Denied);

        Assert.Equal(PermissionStatus.Denied, Answered(asked));
    }

    [Fact]
    public void AnAnswerPostedToAnAppThatGoesBeforeItsNextFrame_StillCompletes()
    {
        var session = HeadlessSession.Create();
        session.Permissions[AppPermission.Camera] = PermissionStatus.Denied;
        session.Permissions.HoldQuestions = true;
        var asked = Permissions.RequestAsync(AppPermission.Camera);
        session.Permissions.Answer(PermissionStatus.Granted);
        Assert.False(asked.IsCompleted);

        // The activity destroyed with the answer in the queue: no frame drains it.
        session.Dispose();

        Assert.Equal(PermissionStatus.Granted, Answered(asked));
    }

    [Fact]
    public void SessionsSideBySide_EachAnswerForThemselves()
    {
        using var first = HeadlessSession.Create();
        using var second = HeadlessSession.Create();
        first.Permissions[AppPermission.Microphone] = PermissionStatus.Blocked;

        first.Window.SetRoot(Core.Builders.Text.New("first"));
        Assert.Equal(PermissionStatus.Blocked, Permissions.Check(AppPermission.Microphone));
        second.Window.SetRoot(Core.Builders.Text.New("second"));
        Assert.Equal(PermissionStatus.Granted, Permissions.Check(AppPermission.Microphone));
    }

    [Fact]
    public void OpenAppSettings_SaysWhetherThereIsAPage()
    {
        using var session = HeadlessSession.Create();
        session.Permissions.HasSettings = false;

        Assert.False(Permissions.OpenAppSettings());
        Assert.Equal([(AppPermission?)null], session.Permissions.SettingsOpened);
    }

    // ──── The desktop's ────

    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    [Fact]
    public void Windows_NoSwitchSet_IsGranted()
    {
        Assert.Equal(PermissionStatus.Granted, DesktopPermissions.WindowsConsent("microphone", (_, _) => null));
        Assert.Equal(PermissionStatus.Granted, DesktopPermissions.WindowsConsent("microphone", (_, _) => "Allow"));
    }

    [Theory]
    [InlineData(true, Store + "microphone")]                  // Microphone access (the device)
    [InlineData(false, Store + "microphone")]                 // Let apps access your microphone
    [InlineData(false, Store + @"microphone\NonPackaged")]    // Let desktop apps access your microphone
    public void Windows_AnySwitchOff_IsBlocked(bool machine, string key)
    {
        var status = DesktopPermissions.WindowsConsent("microphone",
            (m, k) => m == machine && k == key ? "deny" : "Allow");

        Assert.Equal(PermissionStatus.Blocked, status);
    }

    [Fact]
    public void Windows_TheCameraIsWebcam()
    {
        var read = new List<string>();
        DesktopPermissions.WindowsConsent("webcam", (_, k) => { read.Add(k); return null; });

        Assert.All(read, k => Assert.StartsWith(Store + "webcam", k));
        Assert.Equal(3, read.Count);
    }

    [Fact]
    public void TheDesktop_AsksNothing_AndGrantsWhatItHasNoSwitchFor()
    {
        var desktop = new DesktopPermissions();

        Assert.Equal(PermissionStatus.Granted, desktop.Check(Permissions.Key.Of(AppPermission.Notifications)));
        Assert.Equal(PermissionStatus.Granted, desktop.Check(Permissions.Key.Of("android.permission.ACCESS_FINE_LOCATION")));
        Assert.Equal(PermissionStatus.Granted,
            Answered(desktop.RequestAsync(Permissions.Key.Of("android.permission.READ_CONTACTS"))));
        Assert.False(desktop.OpenSettings(null));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(PermissionStatus.Granted, desktop.Check(Permissions.Key.Of(AppPermission.Microphone)));
            Assert.False(desktop.OpenSettings(AppPermission.Microphone));
        }
    }
}
