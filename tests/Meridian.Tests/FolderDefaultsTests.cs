using Meridian.Core;
using Xunit;

namespace Meridian.Tests;

/// <summary>What a request inherits from the <c>_folder.req</c> files above it: headers, nearest
/// first and its own over all; the walk ends at the collection root; a folder's file starts at the
/// folder above. The runner and the CLI's loader send them, and the chain counts what they use.</summary>
public class FolderDefaultsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("meridian-defaults-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private IReadOnlyList<FolderDefaults.InheritedHeader> Inherited(string path) =>
        FolderDefaults.Headers(path, ReqDocument.Parse(File.ReadAllText(path)), _root, FolderDefaults.ReadFromDisk);

    [Fact]
    public void TheNearestFolderWinsAndTheRequestsOwnHeaderWinsOverAll()
    {
        Write("_folder.req", "header X-Client: meridian\nheader X-Team: core\nheader Accept: */*\n");
        Write("users/_folder.req", "header x-team: users\nheader X-Trace: 1\n");
        var request = Write("users/admins/list.req", "GET https://api.example/admins\nheader Accept: application/json\n");

        var inherited = Inherited(request);

        // Sent outermost first; X-Team from users/ (any letter case), Accept the request's own.
        Assert.Equal(
            [("X-Client", "meridian", _root), ("x-team", "users", Path.Combine(_root, "users")), ("X-Trace", "1", Path.Combine(_root, "users"))],
            inherited.Select(h => (h.Name, h.Value, h.Folder)));
        Assert.Equal(
            [("X-Client", "meridian"), ("x-team", "users"), ("X-Trace", "1"), ("Accept", "application/json")],
            FolderDefaults.Sent(inherited, ReqDocument.Parse(File.ReadAllText(request))));
    }

    [Fact]
    public void AFolderSendsANameTwiceIfItSaysSo()
    {
        Write("_folder.req", "header Via: a\nheader Via: b\n");
        var request = Write("list.req", "GET https://api.example/\n");
        Assert.Equal(["a", "b"], Inherited(request).Select(h => h.Value));
    }

    [Fact]
    public void AFolderFileInheritsFromTheFolderAboveNotItself()
    {
        var own = Write("users/_folder.req", "header X-Team: users\n");
        Write("_folder.req", "header X-Client: meridian\nauth bearer {{token}}\n");

        Assert.Equal([_root], FolderDefaults.FoldersAbove(own, _root));
        Assert.Equal(["X-Client"], Inherited(own).Select(h => h.Name));
        var (auth, from) = Auth.Effective(own, ReqDocument.Parse(File.ReadAllText(own)), _root, FolderDefaults.ReadFromDisk);
        Assert.Equal(AuthKind.Bearer, auth.Kind);
        Assert.Equal(_root, from);

        // The root's own file has nothing above it in the collection.
        Assert.Empty(FolderDefaults.FoldersAbove(Path.Combine(_root, "_folder.req"), _root));
    }

    [Fact]
    public void TheWalkStopsAtTheCollectionRootAndNotAtANameThatMerelyStartsTheSame()
    {
        var outside = _root + "-other";
        Directory.CreateDirectory(outside);
        try
        {
            File.WriteAllText(Path.Combine(outside, "_folder.req"), "header X-Leak: yes\n");
            var stray = Path.Combine(outside, "list.req");
            File.WriteAllText(stray, "GET https://api.example/\n");
            Assert.Empty(FolderDefaults.FoldersAbove(stray, _root));
            Assert.Empty(FolderDefaults.Headers(stray, ReqDocument.Parse(File.ReadAllText(stray)), _root, FolderDefaults.ReadFromDisk));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void TheChainCountsWhatTheFoldersHeadersAndTheAuthUse()
    {
        Write("_folder.req", "header X-Tenant: {{tenant}}\nauth bearer {{token}}\n");
        var request = Write("charges/list.req", "GET {{base_url}}/charges\n");
        var doc = ReqDocument.Parse(File.ReadAllText(request));
        var (auth, _) = Auth.Effective(request, doc, _root, FolderDefaults.ReadFromDisk);

        var node = Chain.Analyze(request, doc, FolderDefaults.Templates(Inherited(request), auth));

        Assert.Equal(["base_url", "tenant", "token"], node.Uses);
    }

    [Fact]
    public async Task TheRunnerRunsTheLoginFirstWhenOnlyTheFoldersAuthUsesItsToken()
    {
        Directory.CreateDirectory(Path.Combine(_root, "envs"));
        File.WriteAllText(Path.Combine(_root, "envs", "local.env"), "base_url=http://127.0.0.1:1\n");
        Write("charges/_folder.req", "auth bearer {{token}}\n");
        // "a-list" sorts before "login": without the folder's auth in the chain it would run first.
        Write("charges/a-list.req", "GET {{base_url}}/charges\n");
        Write("charges/login.req", "POST {{base_url}}/login\nextract body $.token -> token\n");

        var loaded = CollectionLoader.Load(_root, "local", new EnvironmentsViewTests.FakeKeyring(), out var error);
        Assert.Null(error);
        Assert.Equal(AuthKind.Bearer, loaded!.Requests.Single(r => r.Path.EndsWith("a-list.req", StringComparison.Ordinal)).Auth!.Kind);

        using var engine = new HttpEngine();
        var summary = await new CollectionRunner(engine).RunAsync(
            loaded.Requests, loaded.Environment, stopOnFailure: false, onResult: null, CancellationToken.None);

        Assert.Equal(["login.req", "a-list.req"], summary.Results.Select(r => Path.GetFileName(r.Path)));
    }

    [Fact]
    public void TheCollectionLoaderGivesEachRequestItsFoldersHeaders()
    {
        Directory.CreateDirectory(Path.Combine(_root, "envs"));
        File.WriteAllText(Path.Combine(_root, "envs", "local.env"), "base_url=http://localhost:1\n");
        Write("users/_folder.req", "header X-Team: users\n");
        Write("users/list.req", "GET {{base_url}}/users\n");
        Write("health.req", "GET {{base_url}}/health\n");

        var loaded = CollectionLoader.Load(_root, "local", new EnvironmentsViewTests.FakeKeyring(), out _)!;

        Assert.Equal(["X-Team"], loaded.Requests.Single(r => r.Path.EndsWith("list.req", StringComparison.Ordinal))
            .FolderHeaders!.Select(h => h.Name));
        Assert.Empty(loaded.Requests.Single(r => r.Path.EndsWith("health.req", StringComparison.Ordinal)).FolderHeaders!);
    }
}
