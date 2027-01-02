using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Threading;

namespace HultUI;

// The end of the user's session: sign-out, shutdown, an installer that closes the app
// (docs/design/SESSION-END.md).
public sealed partial class Application
{
    /// <summary>
    /// Raised on the UI thread when the system asks whether the user's session may end: Windows signs out,
    /// shuts down or restarts, or an installer needs the app closed. With no handler, or one that says
    /// nothing, it may. To lose nothing, save here, have the system wait for a save
    /// (<see cref="SessionEndRequest.WaitFor"/>), or let the user decide
    /// (<see cref="SessionEndRequest.Block"/>):
    /// <code>
    /// app.SessionEnding += request =>
    /// {
    ///     if (!document.IsDirty) return;
    ///     if (request.CanBlock) request.Block($"{document.Name} has changes that are not saved.");
    ///     else document.SaveDraft();   // the user shuts down anyway
    /// };
    /// app.SessionEndCancelled += AskToSave;   // the user is back
    /// </code>
    /// <para><see cref="Window.CloseRequested"/> is not raised for it: an app that answers that by hiding in
    /// the tray would keep Windows from shutting down.</para>
    /// <para>When the session does end, <see cref="Terminating"/> is raised, every window closes with
    /// <see cref="Window.Closed"/>, and <see cref="Run"/> returns. What follows <see cref="Run"/> has about
    /// five seconds, or one after "Shut down anyway". On Linux, where a desktop ends its apps with SIGTERM and does not ask,
    /// <see cref="SessionEndRequest.CanBlock"/> is false. Not raised on Android, nor for a control hosted in a
    /// WinForms form, whose own <c>FormClosing</c> is.</para>
    /// </summary>
    public event Action<SessionEndRequest>? SessionEnding;

    /// <summary>
    /// Raised on the UI thread when the session goes on after <see cref="SessionEnding"/>: the user chose
    /// "Cancel" on Windows' shutdown screen, for this app or another one. An app that blocked asks about its
    /// unsaved work now.
    /// </summary>
    public event Action? SessionEndCancelled;

    // What the handlers last said, until the session goes on. UI thread.
    private SessionEndRequest? _sessionEnd;
    private Task _sessionEndWork = Task.CompletedTask;
    private bool _toldTerminating;

    /// <summary>Raises <see cref="Terminating"/>, once: Android says it both as an event of its own and
    /// with a quit.</summary>
    private void TellTerminating()
    {
        if (_toldTerminating) return;
        _toldTerminating = true;
        UnhandledExceptions.Call(Terminating);
    }

    /// <summary>The platform's calls, brought to the UI thread. In order: each is posted from the one thread
    /// the system talks to.</summary>
    private sealed class SessionEndFollower(Application app) : ISessionEndFollower
    {
        public void SessionEndAsked(SessionEndAsk ask) => OnUIThread(() => app.AskSessionEnd(ask));
        public void SessionStays() => OnUIThread(app.SessionStays);
        public void SessionEnds(SessionEndAsk ask) => OnUIThread(() => app.EndSession(ask));

        // At once for a headless session, which is driven on the UI thread.
        private void OnUIThread(Action action)
        {
            if (UIThread.IsCurrent && Current == app) action();
            else app.Post(action);
        }
    }

    private void AskSessionEnd(SessionEndAsk ask)
    {
        // "Shut down anyway" while a save is waited for: the same save goes on.
        if (ask.CanBlock || _sessionEnd is null or { IsBlocked: true } || _sessionEndWork.IsCompleted)
            RaiseSessionEnding(ask);
        Answer(ask, _sessionEnd!);
    }

    private void RaiseSessionEnding(SessionEndAsk ask)
    {
        var request = _sessionEnd = new SessionEndRequest(ask.Reason, ask.CanBlock);
        bool failed = true;
        try
        {
            SessionEnding?.Invoke(request);
            failed = false;
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler)) throw;
        }
        finally
        {
            request.Close(failed);
            _sessionEndWork = Task.WhenAll(request.Work);
        }
    }

    /// <summary>Answers now when a handler blocked or there is nothing to wait for, else when the work is
    /// done.</summary>
    private void Answer(SessionEndAsk ask, SessionEndRequest request)
    {
        if (request.IsBlocked)
        {
            ask.Block(request.BlockText ?? HultUIStrings.Current.SessionEndNotSaved);
            return;
        }
        WhenWorkIsDone(ask, request, () =>
        {
            if (TellFailedWork(request) && ask.CanBlock)
            {
                // Not saved: the user decides, and shutting down anyway asks the app again.
                request.Close(failed: true);
                ask.Block(HultUIStrings.Current.SessionEndNotSaved);
            }
            else ask.Agree();
        });
    }

    private void WhenWorkIsDone(SessionEndAsk ask, SessionEndRequest request, Action then)
    {
        if (_sessionEndWork.IsCompleted)
        {
            then();
            return;
        }
        ask.Wait(request.WaitText);
        _sessionEndWork.ContinueWith(_ => Post(then), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Whether work the handlers had the session wait for failed. Its exceptions are told, once,
    /// and never end the application, which still holds what was not saved.</summary>
    private static bool TellFailedWork(SessionEndRequest request)
    {
        bool failed = false;
        foreach (var work in request.Work)
        {
            if (work.Exception is not { } exceptions) continue;
            failed = true;
            if (request.ToldFailures) continue;
            foreach (var e in exceptions.InnerExceptions)
                UnhandledExceptions.ReportOnly(e, UnhandledExceptionSource.PostedWork, "Work the session's end waited for");
        }
        request.ToldFailures = true;
        return failed;
    }

    private void SessionStays()
    {
        if (_sessionEnd is null) return;
        _sessionEnd = null;
        UnhandledExceptions.Call(SessionEndCancelled);
    }

    private void EndSession(SessionEndAsk ask)
    {
        if (_quitRequested)
        {
            ask.Agree();
            return;
        }
        // Never asked, or blocked and ended all the same: the last chance to keep what would be lost.
        if (_sessionEnd is null or { IsBlocked: true }) RaiseSessionEnding(ask);
        var request = _sessionEnd!;
        WhenWorkIsDone(ask, request, () =>
        {
            if (TellFailedWork(request) && request.CanBlock && !ask.IsCalledOff)
            {
                // It failed when it was too late to block for it: the same last chance.
                RaiseSessionEnding(ask);
                request = _sessionEnd!;
                WhenWorkIsDone(ask, request, End);
            }
            else End();
        });

        void End()
        {
            try
            {
                TellFailedWork(request);
                if (_quitRequested || ask.IsCalledOff) return;
                TellTerminating();
                Quit();
            }
            finally { ask.Agree(); }
        }
    }
}
