using System.Reflection;
using Junction.Git;

namespace Junction.Tests;

/// <summary>
/// Git commands against one repository that wait at the door until they are let go: a repository
/// where they take seconds, without the seconds. Loads go to the thread pool, as in the
/// running app, from the moment one is made until the headless session ends: the session's own queue
/// runs them inside the frame, which would wait with them.
/// </summary>
internal sealed class HeldGit : IDisposable
{
    private readonly ManualResetEventSlim _open = new(false);
    private readonly IDisposable _hook;
    private int _started, _waiting;

    /// <param name="holds">Which commands wait, by their arguments. Asked on the threads that start
    /// them, and again while they wait: one it no longer names goes on.</param>
    public HeldGit(TempRepo repo, Func<IReadOnlyList<string>, bool> holds)
    {
        typeof(HultUI.Window).Assembly.GetType("HultUI.AsyncWork")!
            .GetMethod("SetScheduler", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [null]);
        _hook = GitProcess.BeforeRun(repo.Path, args =>
        {
            if (!holds(args)) return;
            Interlocked.Increment(ref _started);
            Interlocked.Increment(ref _waiting);
            while (!_open.Wait(5) && holds(args)) { }
            Interlocked.Decrement(ref _waiting);
        });
    }

    /// <summary>The held commands started so far, waiting or not.</summary>
    public int Started => Volatile.Read(ref _started);

    /// <summary>Those waiting now.</summary>
    public int Waiting => Volatile.Read(ref _waiting);

    /// <summary>Lets all of them go, and every later one through.</summary>
    public void Release() => _open.Set();

    public void Dispose()
    {
        _open.Set();
        _hook.Dispose();
    }
}
