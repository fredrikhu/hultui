using HultUI;
using HultUI.Core.Reactivity;

namespace Junction;

public partial class JunctionApp
{
    // ── One reload of a repository at a time ─────────────────────────────
    //
    // A reload that a newer one replaces is dropped when it lands, but its git commands run to
    // their end. On a repository whose git status takes seconds, with something writing a file a
    // second, each event started the next status beside the ones still walking the working tree:
    // every one of them slower for it, and none landing, since each was replaced before it did (a
    // 3 s status and a save a second: 32 statuses in 40 s, up to 4 at once, and the counts on
    // screen those of before the first save).
    //
    // So what the watcher hears, a refused load's retry and a background fetch that brought
    // something wait while a reload of the repository runs, and become one reload when it ends.
    // The app's own actions (RefreshAll) do not wait, and what waited then goes with them: their
    // loads read the repository after it.

    /// <summary>What waits for a repository's running reload to end.</summary>
    [Flags]
    private enum HeldReload
    {
        /// <summary>The working tree or the index changed (<see cref="OnWorkingTreeChange"/>).</summary>
        WorkTree = 1,
        /// <summary>HEAD, a ref or the config changed (<see cref="OnExternalChange"/>).</summary>
        Refs = 2,
        /// <summary>A load git refused is due again (<see cref="RetryLoads"/>).</summary>
        Retry = 4,
    }

    /// <summary>What waits, by repository, and the effect that hears its running loads end.</summary>
    private readonly Dictionary<string, (HeldReload What, Effect Ended)> _heldReloads = new(PathComparer);

    /// <summary>Whether <paramref name="what"/> has to wait for a reload of <paramref name="path"/>
    /// that is still running; if so it is kept, with whatever waits already, and runs when that ends.</summary>
    private bool HoldReload(string path, HeldReload what)
    {
        if (_heldReloads.TryGetValue(path, out var held))
        {
            _heldReloads[path] = held with { What = held.What | what };
            return true;
        }
        if (!ReactiveScope.Untracked(() => ReloadRunning(path, what))) return false;
        // The effect runs again each time one of the loads it read starts or ends. Posted, not run
        // from it: the reload disposes it, and starts loads.
        _heldReloads[path] = (what, new Effect(() =>
        {
            if (!ReloadRunning(path, _heldReloads.TryGetValue(path, out var now) ? now.What : what))
                _app.Post(() => RunHeldReload(path));
        }));
        return true;
    }

    private void RunHeldReload(string path)
    {
        // Gone: a reload of the app's own covered it. Running: a load started since the effect
        // posted this, and the effect hears it end.
        if (!_heldReloads.TryGetValue(path, out var held)
            || ReactiveScope.Untracked(() => ReloadRunning(path, held.What))) return;
        DropHeldReload(path);
        // A retry loads everything again, and so does a ref moving. A change heard beside a retry
        // starts its budget over, as it does when neither waits.
        if (held.What == HeldReload.Retry) RetryLoads(path);
        else if (held.What == HeldReload.WorkTree) OnWorkingTreeChange(path);
        else OnExternalChange(path);
    }

    /// <summary>Forgets what waits for <paramref name="path"/>. Whether anything did.</summary>
    private bool DropHeldReload(string path)
    {
        if (!_heldReloads.Remove(path, out var held)) return false;
        held.Ended.Dispose();
        return true;
    }

    /// <summary>Whether a load that <paramref name="what"/> would start again is still running. Each
    /// repository has a summary and its worktrees; the views' loads are looked at for the one on
    /// screen only, whose slots are there.</summary>
    private bool ReloadRunning(string path, HeldReload what)
    {
        if (_summaryLoaders.For(path).IsLoading || _worktreeLoaders.For(path).IsLoading) return true;
        if (!PathEquals(path, _activeRepoPath)) return false;
        if (_changesLoaders.For(path).IsLoading) return true;
        return what != HeldReload.WorkTree
            && (_historyLoaders.For(path).IsLoading || _tagsLoaders.For(path).IsLoading);
    }
}
