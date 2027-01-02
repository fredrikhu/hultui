using HultUI.Core.Platform;

namespace HultUI.Headless;

public sealed partial class HeadlessSession
{
    private SessionEndAsk? _ending;

    /// <summary>
    /// Asks whether the user's session may end, as Windows does before it signs out or shuts down:
    /// <c>Application.SessionEnding</c> is raised at once, on this thread. Nothing ends yet: go on with
    /// <see cref="EndSession"/>, or with <see cref="CancelSessionEnd"/> for a user who turned back.
    /// </summary>
    /// <returns>What the app answered. While it waits for work
    /// (<see cref="SessionEndRequest.WaitFor"/>), <see cref="HeadlessSessionEnd.IsWaiting"/> is true, until a
    /// pump after the work is done.</returns>
    public HeadlessSessionEnd AskToEndSession(SessionEndReason reason = SessionEndReason.ShutDown)
    {
        ThrowIfDisposed();
        Application.Enter();
        var ask = new SessionEndAsk(reason, canBlock: true);
        _platform.SessionEnd?.SessionEndAsked(ask);
        return new HeadlessSessionEnd(ask);
    }

    /// <summary>The user chose "Cancel" on the shutdown screen: <c>Application.SessionEndCancelled</c> is raised
    /// at once, if the app had been asked. An app that is still finishing its work after
    /// <see cref="EndSession"/> stays open too.</summary>
    public void CancelSessionEnd()
    {
        ThrowIfDisposed();
        Application.Enter();
        _ending?.CallOff();
        _ending = null;
        _platform.SessionEnd?.SessionStays();
    }

    /// <summary>
    /// Ends the session, whatever the app answered: <c>Application.Terminating</c> is raised and every window
    /// closes, once the work the app had it wait for is done. An app that was not asked, or that blocked, is
    /// asked first with <see cref="SessionEndRequest.CanBlock"/> false, as after "Shut down anyway".
    /// </summary>
    /// <returns><see cref="HeadlessSessionEnd.IsWaiting"/> while the app still has work to finish.</returns>
    public HeadlessSessionEnd EndSession(SessionEndReason reason = SessionEndReason.ShutDown)
    {
        ThrowIfDisposed();
        Application.Enter();
        var ask = _ending = new SessionEndAsk(reason, canBlock: false);
        _platform.SessionEnd?.SessionEnds(ask);
        return new HeadlessSessionEnd(ask);
    }
}

/// <summary>What the app answers when its session is to end (<see cref="HeadlessSession.AskToEndSession"/>).</summary>
public sealed class HeadlessSessionEnd
{
    private readonly SessionEndAsk _ask;

    internal HeadlessSessionEnd(SessionEndAsk ask) => _ask = ask;

    /// <summary>The app has something to finish first (<see cref="SessionEndRequest.WaitFor"/>).</summary>
    public bool IsWaiting => !_ask.IsAnswered;

    /// <summary>The app blocked the session's end (<see cref="SessionEndRequest.Block"/>).</summary>
    public bool IsBlocked => _ask.IsBlocked;

    /// <summary>What Windows would show beside the app's name while it waits or is blocked.</summary>
    public string? Reason => _ask.Text;
}
