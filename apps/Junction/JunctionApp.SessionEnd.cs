using HultUI;

namespace Junction;

// Windows signs out or shuts down while git is at work.
public partial class JunctionApp
{
    /// <summary>Waits for git to finish what the user asked for: ended in the middle of a commit, a rebase or a
    /// pull it leaves the repository half done, with its index lock behind. A fetch and a push can stop
    /// anywhere.</summary>
    private void OnSessionEnding(SessionEndRequest request)
    {
        if (GitIsChangingTheRepository) request.WaitFor(WhenGitIsDone(), "Git is changing a repository.");
    }

    private bool GitIsChangingTheRepository => !_stagingChain.IsCompleted || _remoteOp == RemoteOp.Pull;

    private async Task WhenGitIsDone()
    {
        while (GitIsChangingTheRepository) await Task.Delay(100);
    }
}
