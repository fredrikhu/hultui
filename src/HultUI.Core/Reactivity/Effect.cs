using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI.Core.Reactivity;

/// <summary>
/// A side effect that automatically re-runs when its dependencies change.
/// The effect function is executed immediately on creation, then re-runs
/// whenever any Signal or Computed it read during execution changes.
/// </summary>
public sealed class Effect : IReactiveNode, IDependencyTracker, IDisposable
{
    private readonly Action _run;
    private List<IReactiveSource>? _dependencies;
    private List<int>? _depVersions;
    private bool _dirty;
    private bool _disposed;
    private bool _executing;
    private bool _firstRun = true;

    /// <summary>How many effects are running on this thread, one inside another: a build that places
    /// a child component runs the child's inside its own.</summary>
    [ThreadStatic] internal static int Running;

    public Effect(Action run)
    {
        _run = run;
        bool made = false;
        try
        {
            Execute();
            made = true;
        }
        finally
        {
            // Nobody has it to dispose of, and it would run at every change of what it read.
            if (!made) Dispose();
        }
    }

    /// <summary>
    /// Runs the effect, tracking dependencies. Called on creation and when re-scheduled.
    /// </summary>
    internal void Execute() => Execute(force: false);

    /// <summary>
    /// Runs the effect, re-tracking its dependencies.
    /// </summary>
    /// <param name="force">
    /// Skips the "did any dependency actually change?" check. Used when something
    /// <b>outside</b> the reactive graph invalidated the effect — e.g. a component's
    /// <c>MarkDirty()</c> after non-reactive state changed. No dependency version has
    /// moved, but the effect must still re-run <i>and</i> re-collect its dependencies,
    /// so that sources first read during this run are subscribed to.
    /// </param>
    internal void Execute(bool force)
    {
        if (_disposed) return;

        // Its component is in a popup that closed and is fading: it is built when the picture is gone.
        if (LeavingPicture.Count > 0 && Builder is { } builder && LeavingPicture.Holds(builder))
        {
            _dirty = false;
            return;
        }

        // A forced run re-entered from inside the effect body (MarkDirty called during
        // Build) would recurse; ignore it, matching NotifyDirty's behaviour while executing.
        if (force && _executing) return;

        // On subsequent runs, check if any dependency actually changed.
        // Force dirty Computeds to refresh, then compare versions.
        if (!force && !_firstRun && _dependencies is not null && _depVersions is not null)
        {
            bool anyChanged = false;
            for (int i = 0; i < _dependencies.Count; i++)
            {
                var dep = _dependencies[i];
                try
                {
                    dep.Refresh(); // Forces Computed recompute if dirty
                }
                catch
                {
                    // A computed that throws is a change. The body reads it, and gets the exception
                    // where it can catch it; thrown from here, it left the effect marked dirty and
                    // so never scheduled again.
                    anyChanged = true;
                    break;
                }
                if (dep.Version != _depVersions[i])
                {
                    anyChanged = true;
                    break;
                }
            }
            if (!anyChanged)
            {
                _dirty = false;
                return; // Skip: no dependency value actually changed
            }
        }

        _dirty = false;
        _executing = true;
        _firstRun = false;

        // Unsubscribe from old dependencies
        ClearDependencies();

        // Track new dependencies
        var previous = ReactiveScope.SetSubscriber(this);
        ref int running = ref Running; // one lookup of the thread's count for both
        running++;
        try
        {
            try
            {
                _run();
            }
            finally
            {
                running--;
                _executing = false;
                ReactiveScope.SetSubscriber(previous);

                // Snapshot current dependency versions
                if (_dependencies is not null)
                {
                    _depVersions ??= new List<int>(_dependencies.Count);
                    _depVersions.Clear();
                    foreach (var dep in _dependencies)
                        _depVersions.Add(dep.Version);
                }
            }
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e, Builder, UnhandledExceptionSource.Build))
        {
            // Out here it is over: subscribed to what it read before it threw, and free to run again
            // when the app's answer to this writes to one of those. A component's build is an effect.
            var failed = Builder;
            if (!UnhandledExceptions.Handle(e,
                    failed is null ? UnhandledExceptionSource.Effect : UnhandledExceptionSource.Build, failed))
                throw;
        }
        // What went wrong further in, in a child's first build or an event this one raised.
        UnhandledExceptions.Release();
    }

    // The element this effect builds the content of.
    private Element? Builder => _run.Target is ComponentHost or ErrorBoundary ? (Element)_run.Target : null;

    void IReactiveNode.NotifyDirty()
    {
        if (_disposed || _dirty || _executing) return;
        _dirty = true;
        ReactiveRuntime.ScheduleEffect(this);
    }

    /// <summary>Taken out of the queue without being run: the next change schedules it.</summary>
    internal void Unschedule() => _dirty = false;

    void IDependencyTracker.AddDependency(IReactiveSource source)
    {
        _dependencies ??= [];
        _dependencies.Add(source);
    }

    private void ClearDependencies()
    {
        if (_dependencies is null) return;
        foreach (var dep in _dependencies)
            dep.Unsubscribe(this);
        _dependencies.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearDependencies();
    }
}
