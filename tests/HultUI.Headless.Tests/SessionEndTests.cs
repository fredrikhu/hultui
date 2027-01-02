using HultUI.Core.Builders;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The end of the user's session (Windows' sign-out and shutdown, an installer that closes the app, SIGTERM on
/// Linux): the app is asked (<see cref="Application.SessionEnding"/>), may have it wait or block it, and is
/// told what came of it. Windows ended the app without a word: no <see cref="Window.CloseRequested"/>, no
/// <see cref="Window.Closed"/>, so neither unsaved work nor what an app saves on a close was kept.
/// </summary>
public class SessionEndTests
{
    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(400, 300);
        public readonly List<string> Told = [];
        public Application App => Session.Application;

        public Rig(Action<SessionEndRequest>? ending = null)
        {
            Session.Window.SetRoot(Box.New().Children(Text.New("content")));
            Session.PumpFrame();
            App.SessionEnding += request =>
            {
                Told.Add($"ending {request.Reason}{(request.CanBlock ? "" : ", no block")}");
                ending?.Invoke(request);
            };
            App.SessionEndCancelled += () => Told.Add("cancelled");
            App.Terminating += () => Told.Add("terminating");
            App.PrimaryWindow.CloseRequested += _ => Told.Add("close requested");
            App.PrimaryWindow.Closed += () => Told.Add("closed");
        }

        public void Dispose() => Session.Dispose();
    }

    [Fact]
    public void AnAppThatSaysNothing_LetsTheSessionEnd_AndItsWindowsAreTold()
    {
        using var rig = new Rig();

        var answer = rig.Session.AskToEndSession(SessionEndReason.SignOut);
        Assert.False(answer.IsWaiting || answer.IsBlocked);
        Assert.True(rig.App.PrimaryWindow.IsOpen);

        rig.Session.EndSession(SessionEndReason.SignOut);
        Assert.Equal(["ending SignOut", "terminating", "closed"], rig.Told);
        Assert.False(rig.App.IsRunning);
    }

    [Fact]
    public void AnAppWithoutAWindow_IsToldToo()
    {
        using var rig = new Rig();
        rig.App.ExitMode = ExitMode.OnQuit;
        rig.App.PrimaryWindow.Close();
        rig.Session.Application.RunFrame(TimeSpan.Zero);
        rig.Told.Clear();

        rig.Session.AskToEndSession();
        rig.Session.EndSession();
        Assert.Equal(["ending ShutDown", "terminating"], rig.Told);
        Assert.False(rig.App.IsRunning);
    }

    [Fact]
    public void ABlock_IsTheUsersToDecide_AndCancelBringsThemBack()
    {
        using var rig = new Rig(request => request.Block("Report.txt is not saved."));
        rig.App.SessionEnding += request => request.Block("Notes.txt is not saved.");

        var answer = rig.Session.AskToEndSession();
        Assert.True(answer.IsBlocked);
        Assert.Equal("Report.txt is not saved. Notes.txt is not saved.", answer.Reason);

        rig.Session.CancelSessionEnd();
        Assert.Equal(["ending ShutDown", "cancelled"], rig.Told);
        Assert.True(rig.App.PrimaryWindow.IsOpen && rig.App.IsRunning);
    }

    /// <summary>The last chance to keep a draft.</summary>
    [Fact]
    public void ShuttingDownAnyway_AsksOnceMore_WithNoBlock()
    {
        int drafts = 0;
        using var rig = new Rig(request =>
        {
            if (!request.CanBlock) drafts++;
            request.Block("Report.txt is not saved.");
            Assert.Equal(request.CanBlock, request.IsBlocked);
        });

        rig.Session.AskToEndSession();
        rig.Session.EndSession();
        Assert.Equal(["ending ShutDown", "ending ShutDown, no block", "terminating", "closed"], rig.Told);
        Assert.Equal(1, drafts);
    }

    /// <summary>SIGTERM, which asks nothing.</summary>
    [Fact]
    public void AnEndNobodyAskedAbout_IsAskedWithNoBlock()
    {
        using var rig = new Rig();
        rig.Session.EndSession(SessionEndReason.CloseApp);
        Assert.Equal(["ending CloseApp, no block", "terminating", "closed"], rig.Told);
    }

    [Fact]
    public void WorkIsWaitedFor_WhileTheAppRuns()
    {
        var saved = new TaskCompletionSource();
        using var rig = new Rig(request => request.WaitFor(saved.Task, "Saving Report.txt."));

        var answer = rig.Session.AskToEndSession();
        Assert.True(answer.IsWaiting);
        Assert.Equal("Saving Report.txt.", answer.Reason);
        rig.Session.PumpFrame();
        Assert.True(answer.IsWaiting);

        saved.SetResult();
        rig.Session.PumpFrame();
        Assert.False(answer.IsWaiting || answer.IsBlocked);
        Assert.Equal(["ending ShutDown"], rig.Told);
    }

    /// <summary>"Shut down anyway" while the save goes on: the app is not asked again, which would save
    /// twice at once, and closes when that save is done.</summary>
    [Fact]
    public void AnEndWhileWorkIsWaitedFor_WaitsForTheSameWork()
    {
        var saved = new TaskCompletionSource();
        using var rig = new Rig(request => request.WaitFor(saved.Task, "Saving Report.txt."));

        rig.Session.AskToEndSession();
        var end = rig.Session.EndSession();
        rig.Session.PumpFrame();
        Assert.True(end.IsWaiting);
        Assert.True(rig.App.PrimaryWindow.IsOpen);

        saved.SetResult();
        rig.Session.Application.RunFrame(TimeSpan.Zero);
        Assert.False(end.IsWaiting);
        Assert.Equal(["ending ShutDown", "terminating", "closed"], rig.Told);
        Assert.False(rig.App.IsRunning);
    }

    /// <summary>A save that failed is unsaved work: the session is blocked, the app is told why it failed,
    /// and the exception never ends it, listener or not.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorkThatFails_Blocks(bool listens)
    {
        bool fails = true;
        using var rig = new Rig(request =>
            request.WaitFor(fails ? Task.FromException(new IOException("disk full")) : Task.CompletedTask, "Saving Report.txt."));
        var failures = new List<string>();
        if (listens) rig.App.UnhandledException += report => { failures.Add(report.Exception.Message); report.Handled = true; };

        var answer = rig.Session.AskToEndSession();
        Assert.True(answer.IsBlocked);
        Assert.Equal("Not everything could be saved.", answer.Reason);
        if (listens) Assert.Equal(["disk full"], failures);

        // Anyway: asked once more, as after a block.
        fails = false;
        rig.Session.EndSession();
        Assert.Equal(["ending ShutDown", "ending ShutDown, no block", "terminating", "closed"], rig.Told);
    }

    /// <summary>Windows is told yes while a long save goes on (it waits at the end instead), so a save that
    /// fails then cannot block. The app gets its last chance all the same.</summary>
    [Fact]
    public void WorkThatFailsAfterTheEndBegan_AsksOnceMore_WithNoBlock()
    {
        var saved = new TaskCompletionSource();
        var draft = new TaskCompletionSource();
        using var rig = new Rig(request => request.WaitFor(request.CanBlock ? saved.Task : draft.Task, "Saving Report.txt."));
        var failures = new List<string>();
        rig.App.UnhandledException += report => { failures.Add(report.Exception.Message); report.Handled = true; };

        rig.Session.AskToEndSession();
        var end = rig.Session.EndSession();
        saved.SetException(new IOException("disk full"));
        rig.Session.PumpFrame();
        Assert.Equal(["disk full"], failures);
        Assert.Equal(["ending ShutDown", "ending ShutDown, no block"], rig.Told);
        Assert.True(end.IsWaiting);

        draft.SetResult();
        rig.Session.Application.RunFrame(TimeSpan.Zero);
        Assert.False(end.IsWaiting);
        Assert.Equal(["ending ShutDown", "ending ShutDown, no block", "terminating", "closed"], rig.Told);
    }

    /// <summary>"Cancel" while a long save goes on at the end: the app stays open, also when the save is
    /// done, and the next shutdown asks it again.</summary>
    [Fact]
    public void ACancelWhileTheEndWaits_KeepsTheAppOpen()
    {
        var saved = new TaskCompletionSource();
        using var rig = new Rig(request => request.WaitFor(saved.Task, "Saving Report.txt."));
        rig.Session.AskToEndSession();
        rig.Session.EndSession();
        rig.Session.CancelSessionEnd();

        saved.SetResult();
        rig.Session.PumpFrame();
        Assert.Equal(["ending ShutDown", "cancelled"], rig.Told);
        Assert.True(rig.App.IsRunning && rig.App.PrimaryWindow.IsOpen);

        rig.Session.AskToEndSession();
        rig.Session.EndSession();
        Assert.Equal(["ending ShutDown", "cancelled", "ending ShutDown", "terminating", "closed"], rig.Told);
    }

    [Fact]
    public void CancelledWork_CountsAsDone()
    {
        using var rig = new Rig(request => request.WaitFor(Task.FromCanceled(new CancellationToken(true)), "Downloading."));
        var answer = rig.Session.AskToEndSession();
        Assert.False(answer.IsWaiting || answer.IsBlocked);
    }

    /// <summary>A handler that throws may have been about to block.</summary>
    [Fact]
    public void AHandlerThatThrows_Blocks()
    {
        using var rig = new Rig(_ => throw new InvalidOperationException("broken"));
        rig.App.UnhandledException += report => report.Handled = true;
        var answer = rig.Session.AskToEndSession();
        Assert.True(answer.IsBlocked);
        Assert.Equal("Not everything could be saved.", answer.Reason);
    }

    /// <summary>An answer given after an <c>await</c> comes too late, and says so.</summary>
    [Fact]
    public void ABlockAfterTheHandlersReturned_Throws()
    {
        SessionEndRequest? kept = null;
        using var rig = new Rig(request => kept = request);
        rig.Session.AskToEndSession();
        Assert.Throws<InvalidOperationException>(() => kept!.Block("Too late."));
        Assert.Throws<InvalidOperationException>(() => kept!.WaitFor(Task.CompletedTask, "Too late."));
    }

    [Fact]
    public void ACancelNobodyWasAskedAbout_IsNotTold()
    {
        using var rig = new Rig();
        rig.Session.CancelSessionEnd();
        Assert.Empty(rig.Told);
    }

    /// <summary>The next shutdown is a new question.</summary>
    [Fact]
    public void AfterACancel_TheAppIsAskedAgain()
    {
        bool dirty = true;
        using var rig = new Rig(request => { if (dirty) request.Block("Report.txt is not saved."); });
        rig.Session.AskToEndSession();
        rig.Session.CancelSessionEnd();
        dirty = false;
        Assert.False(rig.Session.AskToEndSession().IsBlocked);
        rig.Session.EndSession();
        Assert.Equal(["ending ShutDown", "cancelled", "ending ShutDown", "terminating", "closed"], rig.Told);
    }

    /// <summary>An app's own quit is no end of the session.</summary>
    [Fact]
    public void Quit_TellsNoTerminating()
    {
        using var rig = new Rig();
        rig.App.Quit();
        Assert.Equal(["closed"], rig.Told);
    }
}
