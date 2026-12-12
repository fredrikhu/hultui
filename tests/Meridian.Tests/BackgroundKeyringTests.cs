using System.Collections.Concurrent;
using System.Diagnostics;
using Meridian.Core;
using Xunit;

namespace Meridian.Tests;

/// <summary>The keyring as the window calls it: on its own thread, so a store that stops to ask the
/// person (unlock the login keyring, let Meridian read an item) leaves the caller free. A gated
/// store stands in for the prompt; posts run when the test drains them, as the window's do on its
/// next frame.</summary>
public class BackgroundKeyringTests
{
    private const string Root = "/src/payments-api";

    /// <summary>A store in a dictionary whose calls wait while <see cref="Prompting"/> is on — the
    /// person has yet to answer — at most long enough that a broken test fails rather than hangs.</summary>
    private sealed class GatedStore : IKeyring
    {
        private readonly ConcurrentDictionary<string, string> _values = new();
        private readonly ManualResetEventSlim _answered = new(true);
        public bool Refuse, Throw;
        public int Calls;

        public bool Prompting
        {
            set { if (value) _answered.Reset(); else _answered.Set(); }
        }

        private static string Entry(string? env, string key) => $"{env}|{key}";
        public string? Peek(string? env, string key) => _values.GetValueOrDefault(Entry(env, key));
        public void Put(string? env, string key, string value) => _values[Entry(env, key)] = value;

        private void Wait()
        {
            _answered.Wait(TimeSpan.FromSeconds(20));
            Interlocked.Increment(ref Calls);
            if (Throw) throw new InvalidOperationException("the store broke");
        }

        public string? Get(string workspaceRoot, string? environment, string key)
        {
            Wait();
            return Peek(environment, key);
        }

        public bool Set(string workspaceRoot, string? environment, string key, string value)
        {
            Wait();
            if (Refuse) return false;
            Put(environment, key, value);
            return true;
        }

        public bool Delete(string workspaceRoot, string? environment, string key)
        {
            Wait();
            return _values.TryRemove(Entry(environment, key), out _);
        }
    }

    /// <summary>The window's side: the posts it has yet to run, what changed, what was refused.</summary>
    private sealed class Window
    {
        private readonly ConcurrentQueue<Action> _posts = new();
        public int Changes;
        public readonly List<(string? Env, string Key)> Refusals = [];

        public BackgroundKeyring Keyring(IKeyring store, int patienceMs = 200) =>
            new(store, _posts.Enqueue, () => Changes++, (env, key) => Refusals.Add((env, key)))
            {
                Patience = TimeSpan.FromMilliseconds(patienceMs),
            };

        /// <summary>Runs posts until every call has landed.</summary>
        public void Settle(BackgroundKeyring keyring)
        {
            var deadline = Stopwatch.StartNew();
            while (keyring.Busy)
            {
                Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(10), "the keyring never answered");
                while (_posts.TryDequeue(out var post)) post();
                Thread.Sleep(1);
            }
            while (_posts.TryDequeue(out var post)) post();
        }
    }

    [Fact]
    public void AStoreThatAnswersAtOnceIsAsIfCalledDirectly()
    {
        var store = new GatedStore();
        store.Put("dev", "client_secret", "s3cret");
        var window = new Window();
        using var keyring = window.Keyring(store);

        Assert.Equal("s3cret", keyring.Get(Root, "dev", "client_secret"));
        Assert.True(keyring.Knows(Root, "dev", "client_secret"));
        Assert.Null(keyring.Get(Root, null, "client_secret"));
        Assert.True(keyring.Knows(Root, null, "client_secret"));   // no entry, and known to be none

        Assert.True(keyring.Set(Root, null, "api_key", "k1"));
        Assert.Equal("k1", store.Peek(null, "api_key"));
        Assert.True(keyring.Delete(Root, "dev", "client_secret"));
        Assert.Null(store.Peek("dev", "client_secret"));
        Assert.False(keyring.Delete(Root, "dev", "client_secret"));

        Assert.False(keyring.Busy);
        Assert.Equal(0, window.Changes);   // nothing landed late: nothing to build again
    }

    [Fact]
    public void AStoreWaitingOnThePersonLeavesTheCallerFree()
    {
        var store = new GatedStore { Prompting = true };
        store.Put("dev", "client_secret", "s3cret");
        store.Put(null, "api_key", "k1");
        var window = new Window();
        using var keyring = window.Keyring(store, patienceMs: 300);

        // The first call waits its patience, then goes on without the answer.
        Assert.Null(keyring.Get(Root, "dev", "client_secret"));
        Assert.False(keyring.Knows(Root, "dev", "client_secret"));
        Assert.True(keyring.Busy);

        // Later calls don't wait at all while the store is still busy: one prompt, one wait.
        var later = Stopwatch.StartNew();
        Assert.Null(keyring.Get(Root, null, "api_key"));
        Assert.True(keyring.Set(Root, "prod", "client_secret", "p"));   // taken at its word for now
        Assert.Equal("p", keyring.Get(Root, "prod", "client_secret"));
        Assert.True(later.Elapsed < TimeSpan.FromMilliseconds(250), $"later calls waited {later.ElapsedMilliseconds} ms");
        var idle = keyring.WhenIdle();
        Assert.False(idle.IsCompleted);

        store.Prompting = false;   // the person answers
        window.Settle(keyring);

        Assert.True(idle.IsCompleted);
        Assert.Equal("s3cret", keyring.Get(Root, "dev", "client_secret"));
        Assert.Equal("k1", keyring.Get(Root, null, "api_key"));
        Assert.Equal("p", store.Peek("prod", "client_secret"));
        Assert.True(window.Changes > 0, "an answer that came late must ask for a build");
        Assert.Empty(window.Refusals);
    }

    [Fact]
    public void AValueRefusedAfterTheWaitIsReportedAndReadAgain()
    {
        var store = new GatedStore { Prompting = true, Refuse = true };
        store.Put("dev", "client_secret", "old");
        var window = new Window();
        using var keyring = window.Keyring(store, patienceMs: 50);

        Assert.True(keyring.Set(Root, "dev", "client_secret", "new"));
        Assert.Equal("new", keyring.Get(Root, "dev", "client_secret"));   // shown at once

        store.Prompting = false;
        window.Settle(keyring);
        Assert.Equal([("dev", "client_secret")], window.Refusals);
        Assert.Equal("old", keyring.Get(Root, "dev", "client_secret"));   // read again: the store has what it had
    }

    [Fact]
    public void ARefusalWithinTheWaitIsTheCallersAnswer()
    {
        var store = new GatedStore { Refuse = true };
        var window = new Window();
        using var keyring = window.Keyring(store);

        Assert.False(keyring.Set(Root, "dev", "client_secret", "new"));
        Assert.Null(keyring.Get(Root, "dev", "client_secret"));
        Assert.Empty(window.Refusals);   // the caller says so itself
    }

    [Fact]
    public void AReadOvertakenByAWriteChangesNothing()
    {
        var store = new GatedStore { Prompting = true };
        store.Put("dev", "client_secret", "old");
        var window = new Window();
        using var keyring = window.Keyring(store, patienceMs: 50);

        Assert.Null(keyring.Get(Root, "dev", "client_secret"));   // the read waits on the prompt
        keyring.Set(Root, "dev", "client_secret", "new");          // then a store, behind it

        store.Prompting = false;
        window.Settle(keyring);
        Assert.Equal("new", keyring.Get(Root, "dev", "client_secret"));   // not the read's "old"
        Assert.Equal("new", store.Peek("dev", "client_secret"));
    }

    [Fact]
    public void WorkOnTheStoreRunsAfterTheCallsBeforeIt()
    {
        var store = new GatedStore { Prompting = true };
        var window = new Window();
        using var keyring = window.Keyring(store, patienceMs: 50);

        keyring.Set(Root, "dev", "client_secret", "v");
        // A rename's move, decided on what the store holds once the store above has landed.
        keyring.Run(Root, [("dev", "client_secret"), ("development", "client_secret")], s =>
        {
            if (s.Get(Root, "dev", "client_secret") is { } value && s.Set(Root, "development", "client_secret", value))
                s.Delete(Root, "dev", "client_secret");
        });
        Assert.False(keyring.Knows(Root, "development", "client_secret"));

        store.Prompting = false;
        window.Settle(keyring);
        Assert.Equal("v", keyring.Get(Root, "development", "client_secret"));
        Assert.Null(keyring.Get(Root, "dev", "client_secret"));
        Assert.Null(store.Peek("dev", "client_secret"));
    }

    [Fact]
    public void AStoreThatThrowsHoldsNothingAndKeepsNothing()
    {
        var store = new GatedStore { Throw = true };
        var window = new Window();
        using var keyring = window.Keyring(store);

        Assert.Null(keyring.Get(Root, "dev", "client_secret"));
        Assert.True(keyring.Knows(Root, "dev", "client_secret"));
        Assert.False(keyring.Set(Root, "dev", "client_secret", "v"));
        Assert.False(keyring.Busy);
    }
}
