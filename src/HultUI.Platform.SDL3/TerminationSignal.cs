using System.Runtime.InteropServices;
using HultUI.Core.Platform;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Hears SIGTERM on Linux, which is how a desktop ends its apps when the user logs out or shuts down, and
/// <c>kill</c> and <c>dotnet watch</c> end one. SDL takes the signal only where nobody has it, and .NET
/// has: the process ended on the spot, no window told (seen 2027-01-02). It cannot be refused. A
/// second one ends the process as it always did, so an app that hangs can still be ended.
/// </summary>
internal sealed class TerminationSignal : IDisposable
{
    private readonly ISessionEndFollower _follower;
    private readonly PosixSignalRegistration _registration;
    private int _told;

    public TerminationSignal(ISessionEndFollower follower)
    {
        _follower = follower;
        _registration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
    }

    private void OnSignal(PosixSignalContext context)
    {
        if (Interlocked.Exchange(ref _told, 1) == 1) return;
        context.Cancel = true;   // the process goes when its loop has ended
        _follower.SessionEnds(new SessionEndAsk(SessionEndReason.CloseApp, canBlock: false));
    }

    public void Dispose() => _registration.Dispose();
}
