using System.Collections;
using System.Reflection;
using HultUI.Headless;
using Junction.Git;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// One reload of a repository at a time. Each event of the watcher started a <c>git status</c> beside
/// the ones still walking the working tree: with a status of three seconds and a save a second, 32 in
/// 40 seconds and up to four at once, none of them landing. What is heard while a reload runs now
/// waits for its end and becomes one more. The statuses are held, so the counts are exact.
/// </summary>
[Collection("JunctionDiff")]
public class HeldReloadTests
{
    [Fact]
    public void SavesWhileAStatusRunsBecomeOneMore()
    {
        Hosted((session, app, repo, _) =>
        {
            using var git = new HeldGit(repo, IsStatus);
            repo.Write("0.txt", "0\n");
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpUntil(() => git.Waiting == 1, Wait);
            for (int i = 1; i <= 5; i++)
            {
                repo.Write($"{i}.txt", $"{i}\n");
                Invoke(app, "OnWorkingTreeChange", repo.Path);
                session.PumpFrames(3);
            }
            Assert.Equal(1, git.Started);

            git.Release();
            session.PumpUntil(() => Dirty(app, repo.Path) == 6 && Idle(app, repo.Path), Wait);
            session.PumpFrames(5);
            Assert.Equal(2, git.Started);
        });
    }

    /// <summary>A branch made while a save's status runs waits with the saves, and what runs then is its
    /// reload, the refs and the working tree both.</summary>
    [Fact]
    public void ARefThatMovesWhileAStatusRunsIsReadAfterIt()
    {
        Hosted((session, app, repo, _) =>
        {
            using var git = new HeldGit(repo, IsStatus);
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpUntil(() => git.Waiting == 1, Wait);
            repo.Git("branch", "another");
            Invoke(app, "OnExternalChange", repo.Path);
            repo.Write("a.txt", "a\n");
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpFrames(3);
            Assert.Equal(1, git.Started);
            Assert.DoesNotContain("another", Branches(app, repo.Path));

            git.Release();
            session.PumpUntil(() => Branches(app, repo.Path).Contains("another") && Idle(app, repo.Path), Wait);
            Assert.Equal(1, Dirty(app, repo.Path));
            session.PumpFrames(5);
            Assert.Equal(2, git.Started);
        });
    }

    /// <summary>What the reader does is not kept waiting, and its reload, which reads the repository after
    /// all that was heard, is the last one.</summary>
    [Fact]
    public void TheAppsOwnReloadDoesNotWait_AndCoversWhatDid()
    {
        Hosted((session, app, repo, _) =>
        {
            using var git = new HeldGit(repo, IsStatus);
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpUntil(() => git.Waiting == 1, Wait);
            repo.Write("a.txt", "a\n");
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpFrames(3);
            Assert.Equal(1, git.Started);

            Invoke(app, "RefreshAll");
            session.PumpUntil(() => git.Waiting == 2, Wait);
            git.Release();
            session.PumpUntil(() => Dirty(app, repo.Path) == 1 && Idle(app, repo.Path), Wait);
            session.PumpFrames(5);
            Assert.Equal(2, git.Started);
        });
    }

    [Fact]
    public void AnotherRepositoryDoesNotWait()
    {
        Hosted((session, app, repo, other) =>
        {
            using var git = new HeldGit(repo, IsStatus);
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpUntil(() => git.Waiting == 1, Wait);
            other.Write("a.txt", "a\n");
            Invoke(app, "OnWorkingTreeChange", other.Path);
            session.PumpUntil(() => Dirty(app, other.Path) == 1, Wait);
            Assert.Equal(1, git.Waiting);
        });
    }

    /// <summary>A refused load's retry that comes due while a reload runs waits for it, and is still that
    /// retry: it does not start the budget over.</summary>
    [Fact]
    public void ARetryThatWaitedKeepsItsBudget()
    {
        Hosted((session, app, repo, _) =>
        {
            using var git = new HeldGit(repo, IsStatus);
            Invoke(app, "OnWorkingTreeChange", repo.Path);
            session.PumpUntil(() => git.Waiting == 1, Wait);
            var retries = (IDictionary)Field(app, "_loadRetries")!;
            retries[repo.Path] = 1;
            ((HashSet<string>)Field(app, "_retryPending")!).Add(repo.Path);
            Invoke(app, "RetryLoadAfter", repo.Path, TimeSpan.Zero);
            session.PumpUntil(() => ((ICollection)Field(app, "_heldReloads")!).Count == 1, Wait);
            Assert.Equal(1, git.Started);

            git.Release();
            session.PumpUntil(() => git.Started == 2 && Idle(app, repo.Path), Wait);
            Assert.Equal(1, retries[repo.Path]);
        });
    }

    // ── Harness ──────────────────────────────────────────────────────────

    private const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static bool IsStatus(IReadOnlyList<string> args) => args.Contains("status");

    private static object? Field(JunctionApp app, string name) => typeof(JunctionApp).GetField(name, All)!.GetValue(app);

    private static object? Invoke(JunctionApp app, string method, params object?[] args) =>
        typeof(JunctionApp).GetMethod(method, All)!.Invoke(app, args);

    private static object Loader(JunctionApp app, string field, string path)
    {
        var keyed = Field(app, field)!;
        return keyed.GetType().GetMethod("For")!.Invoke(keyed, [path])!;
    }

    /// <summary>A member of the repository's summary, as the sidebar shows it.</summary>
    private static object Summary(JunctionApp app, string path, string member)
    {
        var loader = Loader(app, "_summaryLoaders", path);
        var summary = loader.GetType().GetProperty("Value")!.GetValue(loader)!;
        return summary.GetType().GetProperty(member)!.GetValue(summary)!;
    }

    private static int Dirty(JunctionApp app, string path) => (int)Summary(app, path, "Dirty");

    private static IEnumerable<string> Branches(JunctionApp app, string path) =>
        ((IReadOnlyList<GitBranch>)Summary(app, path, "Branches")).Select(b => b.Name);

    /// <summary>Nothing of the repository's is loading, and nothing waits for that.</summary>
    private static bool Idle(JunctionApp app, string path) =>
        ((ICollection)Field(app, "_heldReloads")!).Count == 0
        && !new[] { "_summaryLoaders", "_worktreeLoaders", "_changesLoaders", "_historyLoaders", "_tagsLoaders" }
            .Select(f => Loader(app, f, path)).Any(l => (bool)l.GetType().GetProperty("IsLoading")!.GetValue(l)!);

    /// <summary>Two clean repositories in one workspace, the first open on History, their first loads done;
    /// the watchers disposed: the test's own calls are the events.</summary>
    private static void Hosted(Action<HeadlessSession, JunctionApp, TempRepo, TempRepo> body)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        using var other = TempRepo.CreateWithInitialCommit();
        using var session = HeadlessSession.Create(1440, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [repo.Path, other.Path],
                ActiveRepoPath = repo.Path,
                Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path, other.Path] }],
                ActiveWorkspaceId = "w1",
            });
            session.Application.SetRoot(app.Mount());
            session.PumpFrame();
            foreach (var w in ((IDictionary)Field(app, "_watchers")!).Values) ((IDisposable)w!).Dispose();
            session.PumpUntil(() => Field(app, "_selectedCommitHash") is not null
                && Idle(app, repo.Path) && Idle(app, other.Path), Wait);
            session.PumpFrames(5);
            body(session, app, repo, other);
        }
        finally { app?.Dispose(); }
    }
}
