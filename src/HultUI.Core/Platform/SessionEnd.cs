namespace HultUI.Core.Platform;

/// <summary>Why the app is asked to end (<c>SessionEndRequest.Reason</c>). More may come, so a
/// <c>switch</c> over it needs a default.</summary>
public enum SessionEndReason
{
    /// <summary>The computer shuts down or restarts. Windows does not say which of the two.</summary>
    ShutDown,

    /// <summary>The user signs out.</summary>
    SignOut,

    /// <summary>This app is asked to end, and the system says no more: an installer that replaces its
    /// files (Windows' Restart Manager), or Linux's SIGTERM, which is also how a desktop there ends its
    /// apps when the user logs out.</summary>
    CloseApp,
}

/// <summary>
/// A platform that hears the session end: Windows' sign-out and shutdown, SIGTERM on Linux, and the
/// headless platform, whose session drives it (docs/design/SESSION-END.md).
/// </summary>
internal interface ISessionEndPlatform
{
    /// <summary>Who to tell, from now on. Before the first window.</summary>
    void FollowSessionEnd(ISessionEndFollower follower);
}

/// <summary>The application's side: told by the platform, on any thread. None of it waits or throws.</summary>
internal interface ISessionEndFollower
{
    /// <summary>The system asks whether the session may end. The app answers
    /// <paramref name="ask"/> when it knows.</summary>
    void SessionEndAsked(SessionEndAsk ask);

    /// <summary>The session goes on after all: the user turned back, or another app blocked it.</summary>
    void SessionStays();

    /// <summary>The session ends now, whatever was answered, asked or not. The app answers when it has
    /// saved and closed; what the process does after that it has a few seconds for.</summary>
    void SessionEnds(SessionEndAsk ask);
}

/// <summary>One question from the system, between the thread it came on and the UI thread.</summary>
internal sealed class SessionEndAsk(SessionEndReason reason, bool canBlock, Action? changed = null)
{
    private enum State { Asked, Waits, Agreed, Blocked }

    private volatile string? _text;
    private volatile State _state;
    private volatile bool _calledOff;

    public SessionEndReason Reason { get; } = reason;

    /// <summary>Whether a no would be heard: not when the user shuts down anyway.</summary>
    public bool CanBlock { get; } = canBlock;

    /// <summary>What the system shows beside the app's name while it waits for it or is blocked.</summary>
    public string? Text => _text;

    public bool IsAnswered => _state is State.Agreed or State.Blocked;

    /// <summary>The app has heard it, objects to nothing, and has work to finish first.</summary>
    public bool Waits => _state == State.Waits;

    public bool IsBlocked => _state == State.Blocked;

    /// <summary>The user turned back while the app finished its work for the end: it does not end.</summary>
    public bool IsCalledOff => _calledOff;

    public void CallOff() => _calledOff = true;

    /// <summary>The answer is yes, once the app has finished <paramref name="text"/>.</summary>
    public void Wait(string text) => Set(State.Waits, text);

    /// <summary>The session may end.</summary>
    public void Agree() => Set(State.Agreed, null);

    /// <summary>It may not, for this.</summary>
    public void Block(string text) => Set(State.Blocked, text);

    // On the UI thread alone.
    private void Set(State state, string? text)
    {
        if (IsAnswered) return;
        _text = text;
        _state = state;
        changed?.Invoke();
    }
}
