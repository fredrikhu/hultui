using System.Buffers;
using System.Collections.Generic;

namespace HultUI.Core.Reactivity;

/// <summary>
/// A derived reactive value that lazily recomputes when its dependencies change.
/// Acts as both a subscriber (to its inputs) and a source (to its consumers).
/// </summary>
public sealed class Computed<T> : IReactiveSource, IReactiveNode, IDependencyTracker
{
    private readonly Func<T> _compute;
    private readonly IEqualityComparer<T> _comparer;
    private T _value;
    private bool _dirty = true;
    // The last run threw, so _value is older than the inputs. Kept apart from _dirty, which says the
    // subscribers have been told: a computed left dirty by a throw told nobody of the change that
    // mended it, and an effect reading it never ran again.
    private bool _failed;
    // The code _value was computed with: hot reload can replace what _compute does (CodeUpdates).
    private byte _code;
    private int _version;
    private HashSet<IReactiveNode>? _subscribers;
    private List<IReactiveSource>? _dependencies;

    public Computed(Func<T> compute, IEqualityComparer<T>? comparer = null)
    {
        _compute = compute;
        _comparer = comparer ?? EqualityComparer<T>.Default;
        _value = default!;
    }

    /// <summary>
    /// Gets the computed value. Recomputes if dirty. Tracks the read in the current scope.
    /// </summary>
    public T Value
    {
        get
        {
            ReactiveScope.TrackRead(this);
            if (IsStale)
                Recompute();
            return _value;
        }
    }

    /// <summary>
    /// Read the current cached value without tracking or recomputing.
    /// </summary>
    public T Peek() => _value;

    int IReactiveSource.Version => _version;

    void IReactiveSource.Refresh()
    {
        if (IsStale)
            Recompute();
    }

    private bool IsStale => _dirty || _failed || _code != CodeUpdates.Version;

    private void Recompute()
    {
        _code = CodeUpdates.Version;

        // Unsubscribe from old dependencies
        if (_dependencies is not null)
        {
            foreach (var dep in _dependencies)
                dep.Unsubscribe(this);
            _dependencies.Clear();
        }

        // Track new dependencies by setting ourselves as the current subscriber
        var previous = ReactiveScope.SetSubscriber(this);
        try
        {
            T newValue;
            try
            {
                newValue = _compute();
            }
            catch
            {
                // Still subscribed to what it read before it threw: the next change of that marks
                // it dirty and tells the subscribers, and until then every read tries again.
                _dirty = false;
                _failed = true;
                throw;
            }
            _dirty = false;

            // The first value after a throw is news even when it equals the last good one: whoever
            // read the computed meanwhile got the exception and stopped half way.
            bool recovered = _failed;
            _failed = false;
            if (recovered || !_comparer.Equals(_value, newValue))
            {
                _value = newValue;
                _version++;
                NotifySubscribers();
            }
        }
        finally
        {
            ReactiveScope.SetSubscriber(previous);
        }
    }

    void IReactiveNode.NotifyDirty()
    {
        if (_dirty) return; // Already dirty, avoid redundant propagation
        _dirty = true;
        NotifySubscribers();
    }

    private void NotifySubscribers()
    {
        // Snapshot before notifying: a subscriber can unsubscribe, subscribe or be disposed while
        // it is told, and an effect that runs at once reads this computed again, recomputes it
        // and notifies from inside the walk that told it — the inner notify rents a buffer of its
        // own. Rented, as Signal's is: a write upstream comes through here, twice when the value
        // changes (the dirty mark, then the new value), and a List copy cost 64 bytes each time.
        int count = _subscribers?.Count ?? 0;
        if (count == 0) return;

        var snapshot = ArrayPool<IReactiveNode>.Shared.Rent(count);
        try
        {
            _subscribers!.CopyTo(snapshot, 0);
            for (int i = 0; i < count; i++)
                snapshot[i].NotifyDirty();
        }
        finally
        {
            // Cleared on return: a pooled buffer holding the last notified nodes would keep
            // whole component trees alive until the buffer was next rented.
            ArrayPool<IReactiveNode>.Shared.Return(snapshot, clearArray: true);
        }
    }

    void IReactiveSource.Subscribe(IReactiveNode subscriber)
    {
        _subscribers ??= [];
        _subscribers.Add(subscriber);
    }

    void IReactiveSource.Unsubscribe(IReactiveNode subscriber)
    {
        _subscribers?.Remove(subscriber);
    }

    void IDependencyTracker.AddDependency(IReactiveSource source)
    {
        _dependencies ??= [];
        _dependencies.Add(source);
    }

    public override string ToString() => $"Computed({(_failed ? "failed" : _dirty ? "dirty" : _value?.ToString() ?? "null")})";
}
