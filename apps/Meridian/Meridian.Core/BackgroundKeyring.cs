using System.Collections.Concurrent;

namespace Meridian.Core;

/// <summary>
/// The keyring as the window uses it: every call into the store runs on one worker thread, in the
/// order made, and the window reads what it has learned without waiting on the store.
///
/// <para>A store can stop to ask the person something: the Secret Service to unlock the login
/// keyring, the macOS keychain to let Meridian read an item. Its call returns once they answer, and
/// on the UI thread that froze the window, the prompt's own repaint included, for as long as they
/// took. Here the caller waits at most <see cref="Patience"/> for a call: a store that answers at
/// once (the Credential Manager, a keyring already unlocked, a test's fake) behaves as if called
/// directly. A call that takes longer leaves its entry unknown (<see cref="Knows"/>) and its answer
/// arrives through <c>post</c>, on the UI thread, which then calls <c>changed</c>; no later call
/// waits until the worker has caught up, so one prompt never costs the window more than one wait.</para>
///
/// <para>A store or forget that outlives the wait has already changed what <see cref="Get"/>
/// answers, so the table shows it at once; one the store then refuses is reported through
/// <c>refused</c> and its entry read again. Everything but the worker runs on the thread that
/// makes the calls.</para>
/// </summary>
public sealed class BackgroundKeyring : IKeyring, IDisposable
{
    private readonly Action<Action> _post;
    private readonly Action _changed;
    private readonly Action<string?, string>? _refused;
    private readonly Dictionary<(string Root, string? Environment, string Key), string?> _known = new();
    private readonly HashSet<(string Root, string? Environment, string Key)> _reading = new();
    /// <summary>How many writes each entry has had: an answer to a call made before the latest
    /// write is out of date when it lands, and changes nothing.</summary>
    private readonly Dictionary<(string Root, string? Environment, string Key), int> _writes = new();
    private readonly BlockingCollection<Pending> _queue = new();
    private readonly Thread _worker;
    private int _outstanding;
    private bool _stalled;
    private TaskCompletionSource? _idle;

    /// <param name="store">The store itself: <see cref="DefaultKeyring"/>, or a test's.</param>
    /// <param name="post">Hands an answer to the thread that makes the calls.</param>
    /// <param name="changed">Called there when an answer that outlived the wait has landed.</param>
    /// <param name="refused">Called there when the store refused a value it was given to keep,
    /// with the entry's environment (null for the shared value) and key.</param>
    public BackgroundKeyring(IKeyring store, Action<Action> post, Action changed, Action<string?, string>? refused = null)
    {
        Store = store;
        _post = post;
        _changed = changed;
        _refused = refused;
        _worker = new Thread(Work) { IsBackground = true, Name = "Meridian keyring" };
        _worker.Start();
    }

    /// <summary>The store the calls go to.</summary>
    public IKeyring Store { get; }

    /// <summary>How long a call waits for the store before it goes on without the answer.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>True while a call has not landed: the store is busy, or waiting on the person.</summary>
    public bool Busy => _outstanding > 0;

    /// <summary>Completes when every call made so far has landed.</summary>
    public Task WhenIdle()
    {
        if (_outstanding == 0) return Task.CompletedTask;
        return (_idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }

    /// <summary>The value this machine's keyring holds, as far as known: null both for no entry and
    /// for an entry still being read, which <see cref="Knows"/> tells apart. Asking starts the read.</summary>
    public string? Get(string workspaceRoot, string? environment, string key)
    {
        var entry = (workspaceRoot, environment, key);
        if (_known.TryGetValue(entry, out var value)) return value;
        if (_reading.Add(entry))
        {
            int writes = Writes(entry);
            Call(store => store.Get(workspaceRoot, environment, key), null, answer =>
            {
                if (Writes(entry) != writes) return;
                _reading.Remove(entry);
                _known[entry] = (string?)answer;
            });
        }
        return _known.GetValueOrDefault(entry);
    }

    /// <summary>True when <see cref="Get"/>'s answer for the entry is the store's, false while it is
    /// still being read. Asking starts the read.</summary>
    public bool Knows(string workspaceRoot, string? environment, string key)
    {
        Get(workspaceRoot, environment, key);
        return _known.ContainsKey((workspaceRoot, environment, key));
    }

    /// <summary>Keeps a value. False when the store refused it within the wait; a refusal after
    /// that comes through <c>refused</c>.</summary>
    public bool Set(string workspaceRoot, string? environment, string key, string value)
    {
        var entry = (workspaceRoot, environment, key);
        bool knew = _known.TryGetValue(entry, out var before);
        int writes = Write(entry);
        _known[entry] = value;
        var call = Call(store => store.Set(workspaceRoot, environment, key, value), false, answer =>
        {
            if (Writes(entry) != writes) return;   // a later write decides
            if (!(bool)answer!)
            {
                if (knew) _known[entry] = before;
                else _known.Remove(entry);   // read again: the store has what it had
            }
        }, deferred: answer => { if (!(bool)answer!) _refused?.Invoke(environment, key); });
        return call.Landed ? (bool)call.Answer! : true;
    }

    /// <summary>Forgets a value. True when there was one: the store's answer within the wait, else
    /// what was known of it.</summary>
    public bool Delete(string workspaceRoot, string? environment, string key)
    {
        var entry = (workspaceRoot, environment, key);
        bool had = _known.GetValueOrDefault(entry) != null;
        Write(entry);
        _known[entry] = null;
        var call = Call(store => store.Delete(workspaceRoot, environment, key), false, _ => { });
        return call.Landed ? (bool)call.Answer! : had;
    }

    /// <summary>Runs work that reads and writes several entries — moving an environment's values to
    /// its new name — on the worker against the store itself, after every call made before it, so it
    /// decides on what the store holds rather than on what is known here. The entries it may change are
    /// read again afterwards.</summary>
    public void Run(string workspaceRoot, IEnumerable<(string? Environment, string Key)> touches, Action<IKeyring> work)
    {
        // Unknown until read again, and read after the work, which runs first.
        foreach (var entry in touches.Select(t => (workspaceRoot, t.Environment, t.Key)))
        {
            Write(entry);
            _known.Remove(entry);
        }
        Call(store => { work(store); return null; }, null, _ => { });
    }

    private int Writes((string, string?, string) entry) => _writes.GetValueOrDefault(entry);

    /// <summary>Counts a write to the entry: a read under way no longer decides it.</summary>
    private int Write((string, string?, string) entry)
    {
        _reading.Remove(entry);
        return _writes[entry] = Writes(entry) + 1;
    }

    public void Dispose() => _queue.CompleteAdding();

    // ── The worker ───────────────────────────────────────────────────────

    /// <summary>One call into the store: the work, run on the worker; what its answer changes here,
    /// run once on the calling thread; and what only an answer that outlived the wait does.</summary>
    private sealed class Pending(Func<IKeyring, object?> work, object? failed, Action<object?> land, Action<object?>? deferred)
    {
        public readonly Func<IKeyring, object?> Work = work;
        public readonly object? Failed = failed;
        public readonly Action<object?> Land = land;
        public readonly Action<object?>? Deferred = deferred;
        public readonly ManualResetEventSlim Done = new();
        public object? Answer;
        public bool Landed;
    }

    /// <param name="failed">The answer when the store throws: no value, nothing kept or forgotten.</param>
    private Pending Call(Func<IKeyring, object?> work, object? failed, Action<object?> land, Action<object?>? deferred = null)
    {
        var pending = new Pending(work, failed, land, deferred);
        _outstanding++;
        try
        {
            _queue.Add(pending);
        }
        catch (InvalidOperationException)   // disposed: nothing will answer
        {
            _outstanding--;
            return pending;
        }
        if (!_stalled && pending.Done.Wait(Patience)) Land(pending, inline: true);
        else _stalled = true;
        return pending;
    }

    private void Work()
    {
        foreach (var pending in _queue.GetConsumingEnumerable())
        {
            try
            {
                pending.Answer = pending.Work(Store);
            }
            catch (Exception)
            {
                pending.Answer = pending.Failed;
            }
            pending.Done.Set();
            _post(() => Land(pending, inline: false));
        }
    }

    /// <summary>Applies an answer, once: on the calling thread when it came within the wait, else
    /// from the post, which then says the window has something new to show.</summary>
    private void Land(Pending pending, bool inline)
    {
        if (pending.Landed) return;
        pending.Landed = true;
        pending.Land(pending.Answer);
        if (!inline)
        {
            pending.Deferred?.Invoke(pending.Answer);
            _changed();
        }
        if (--_outstanding == 0)
        {
            _stalled = false;
            var idle = _idle;
            _idle = null;
            idle?.SetResult();
        }
    }
}
