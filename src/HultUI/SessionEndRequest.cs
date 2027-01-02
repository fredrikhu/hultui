using HultUI.Core.Platform;

namespace HultUI;

/// <summary>
/// The system asks whether the user's session may end, handed to <see cref="Application.SessionEnding"/>.
/// Say nothing and it may. <see cref="WaitFor"/> has it wait until something is saved, and
/// <see cref="Block"/> has the user decide.
/// </summary>
public sealed class SessionEndRequest
{
    private List<string>? _blocks, _waits;
    private List<Task>? _work;
    private bool _over;

    internal SessionEndRequest(SessionEndReason reason, bool canBlock)
    {
        Reason = reason;
        CanBlock = canBlock;
    }

    /// <summary>What is about to happen: a shutdown, a sign-out, or this app alone being closed.</summary>
    public SessionEndReason Reason { get; }

    /// <summary>
    /// Whether <see cref="Block"/> does anything. False when the session ends whatever the app says: the
    /// user has chosen "Shut down anyway", or a desktop on Linux is ending it. Keep what would be lost
    /// somewhere then, a draft to bring back at the next start; there is no later chance to ask.
    /// </summary>
    public bool CanBlock { get; }

    /// <summary>Whether a handler blocked it.</summary>
    public bool IsBlocked { get; private set; }

    /// <summary>
    /// Stops the shutdown until the user decides. Windows shows <paramref name="reason"/> beside the app's
    /// name, with "Shut down anyway" and "Cancel". After "Cancel" <see cref="Application.SessionEndCancelled"/>
    /// is raised: the time to ask about the unsaved work. After "Shut down anyway"
    /// <see cref="Application.SessionEnding"/> is raised once more, with <see cref="CanBlock"/> false, and the
    /// app has about a second. Any
    /// handler may block, whatever the others do. Does nothing while <see cref="CanBlock"/> is false.
    /// </summary>
    /// <param name="reason">What would be lost, as a short sentence: "Report.txt has changes that are not
    /// saved." People read it in a hurry.</param>
    /// <exception cref="InvalidOperationException">The handlers have returned: an <c>await</c> before the
    /// call lets them. Decide before the first one.</exception>
    public void Block(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ThrowIfOver();
        if (!CanBlock) return;
        IsBlocked = true;
        if (_blocks?.Contains(reason) != true) (_blocks ??= []).Add(reason);
    }

    /// <summary>
    /// Has the session wait until <paramref name="work"/> is done: a document on its way to the disk, a
    /// copy that should not stop in the middle. The app goes on running meanwhile. After five to nine
    /// seconds Windows shows <paramref name="reason"/> beside the app's name, with "Shut down anyway" and "Cancel".
    /// Work that fails blocks the session, as <see cref="Block"/> does, and its exception goes to
    /// <see cref="Application.UnhandledException"/>. After about four seconds it is too late to block, and
    /// <see cref="Application.SessionEnding"/> is raised again instead, with <see cref="CanBlock"/> false.
    /// <para>"Shut down anyway" ends the app at once, in the middle of the work: write to a new file and move
    /// it over the old one. While <see cref="CanBlock"/> is false the work is waited for all the same, but
    /// Windows may end the app after a second, so keep it short.</para>
    /// </summary>
    /// <param name="work">What to wait for. Cancelled counts as done.</param>
    /// <param name="reason">What is going on, as a short sentence: "Saving Report.txt."</param>
    /// <exception cref="InvalidOperationException">The handlers have returned.</exception>
    public void WaitFor(Task work, string reason)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ThrowIfOver();
        (_work ??= []).Add(work);
        if (!work.IsCompleted && _waits?.Contains(reason) != true) (_waits ??= []).Add(reason);
    }

    private void ThrowIfOver()
    {
        if (_over)
            throw new InvalidOperationException("The SessionEnding handlers have returned, and the system has its answer. " +
                "Call Block and WaitFor before the handler's first await.");
    }

    /// <summary>The handlers have returned, or one threw (<paramref name="failed"/>): what it was to keep
    /// may be unsaved work, so that blocks, in the system's own words.</summary>
    internal void Close(bool failed)
    {
        _over = true;
        if (failed && CanBlock) IsBlocked = true;
    }

    internal string? BlockText => _blocks is null ? null : string.Join(' ', _blocks);

    internal string WaitText => _waits is null ? "" : string.Join(' ', _waits);

    /// <summary>What the handlers asked to wait for.</summary>
    internal IReadOnlyList<Task> Work => _work ?? [];

    /// <summary>Whether the application has been told what of <see cref="Work"/> failed.</summary>
    internal bool ToldFailures { get; set; }
}
