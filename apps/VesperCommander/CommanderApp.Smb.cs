namespace VesperCommander;

/// <summary>
/// Opening a Windows share on Linux (<see cref="SmbShares"/>): the desktop mounts it off the UI
/// thread, perhaps after asking for a password in its own dialog, and the pane then moves to the
/// folder it was mounted on. Until then the notice line says what is being opened.
/// </summary>
public partial class CommanderApp
{
    // Each pane's latest navigation (CommanderApp.Navigate counts them): a mount that comes back
    // after the pane has gone somewhere else is not followed.
    private readonly int[] _smbOpen = new int[2];

    private void MountThenNavigate(char side, PendingNav nav, SmbShares.Location location, int ticket)
    {
        int i = Si(side);
        var opening = $"Opening {location}…";
        Notice(opening);
        Task.Run(() => SmbShares.Mount(location)).ContinueWith(t => _app.Post(() =>
        {
            // The notice goes whatever happens next: it said what was on its way, and it has come.
            if (_notice == opening) Notice(null);
            if (_smbOpen[i] != ticket) return;         // the pane went somewhere else meanwhile
            var (path, error) = t.IsCompletedSuccessfully ? t.Result : (null, t.Exception?.InnerException?.Message);
            if (path is null)
            {
                Notice(error ?? $"Couldn't open {location}");
                return;
            }
            Navigate(side, nav with { Path = path });
        }), TaskScheduler.Default);
    }
}
