using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Headless;
using Meridian.Core;
using Meridian.Tests.Fixtures;
using Xunit;

namespace Meridian.Tests;

/// <summary>A folder's defaults made and changed in the app, never in a file by hand: the folder's
/// ⋯ menu and the tree header open its <c>_folder.req</c> as a tab with Headers and Auth; what it
/// sets reaches the wire for every request below, as the loopback server's <c>/headers</c> and
/// <c>/whoami</c> mirrors show.</summary>
public class FolderDefaultsViewTests : IClassFixture<TestHttpServer>, IDisposable
{
    private readonly TestHttpServer _server;
    private readonly string _root = Directory.CreateTempSubdirectory("meridian-folder-").FullName;

    public FolderDefaultsViewTests(TestHttpServer server)
    {
        _server = server;
        // No _folder.req anywhere: a collection cloned from elsewhere, or made before folders had one.
        Write("users/list.req", $"GET {_server.Origin}/headers\nname List\n");
        Write("users/whoami.req", $"GET {_server.Origin}/whoami\nname Whoami\n");
        Write("health.req", $"GET {_server.Origin}/headers\nname Health\n");
        Write("envs/local.env", "token=folder-tok\nteam=payments\napi_key=k-1\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string FolderFile(string folder) => Path.Combine(_root, folder, "_folder.req");

    private void Hosted(Action<HeadlessSession, MeridianApp> body)
    {
        using var session = HeadlessSession.Create(1600, 900);
        MeridianApp? app = null;
        try
        {
            app = new MeridianApp(session.Application, session.Window.Window,
                keyring: new EnvironmentsViewTests.FakeKeyring());
            session.Application.SetRoot(app.Mount());
            app.OpenWorkspace(_root);
            session.PumpFrame();
            body(session, app);
        }
        finally
        {
            app?.Dispose();
        }
    }

    private static void Click(HeadlessSession session, string automationId)
    {
        var el = session.Window.FindByAutomationId(automationId);
        Assert.True(el != null, $"#{automationId} not found");
        el!.Click();
        session.PumpFrames(2);
    }

    private static void Menu(HeadlessSession session, string actionsId, string entry)
    {
        Click(session, actionsId);
        Click(session, "popover-" + entry);
    }

    /// <summary>Replaces what a box holds with <paramref name="text"/>.</summary>
    private static void Fill(HeadlessSession session, string automationId, string text)
    {
        Click(session, automationId);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.TypeText(text);
        session.PumpFrames(2);
    }

    private static void Save(HeadlessSession session)
    {
        session.Window.PressKey(KeyCode.S, KeyModifiers.Ctrl);
        session.PumpFrames(2);
    }

    private static string SendAndRead(HeadlessSession session, MeridianApp app)
    {
        Click(session, "send");
        session.PumpUntil(() => app.ActiveTab!.Result != null && app.ActiveTab.Sending == null,
            TimeSpan.FromSeconds(10));
        return app.ActiveTab!.Result!.Response!.Body.Text;
    }

    private static AccessibilityNode Node(HeadlessSession session, string automationId) =>
        Walk(session.Window.AccessibilityTree).Single(n => n.AutomationId == automationId);

    private static bool Contains(HeadlessSession session, string text) =>
        Walk(session.Window.AccessibilityTree).Any(n =>
            n.Name?.Contains(text, StringComparison.Ordinal) == true
            || n.Value?.Contains(text, StringComparison.Ordinal) == true);

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var descendant in Walk(child))
                yield return descendant;
    }

    [Fact]
    public void AFolderHeaderMadeInTheAppGoesWithEveryRequestBelow()
    {
        Hosted((session, app) =>
        {
            Menu(session, "folder-actions-users", "Headers and auth…");
            Assert.True(app.ActiveTab!.IsFolder);
            Assert.True(Contains(session, "Defaults for users/"));
            // A folder's defaults are headers and auth: no request line, nothing else to edit.
            Assert.Null(session.Window.FindByAutomationId("url-input"));
            Assert.NotNull(session.Window.FindByAutomationId("subtab-headers"));
            Assert.NotNull(session.Window.FindByAutomationId("subtab-auth"));
            Assert.Null(session.Window.FindByAutomationId("subtab-params"));
            Assert.Null(session.Window.FindByAutomationId("subtab-body"));

            Click(session, "add-header");
            Fill(session, "header-name-0", "X-Team");
            Fill(session, "header-value-0", "{{team}}");
            Assert.False(File.Exists(FolderFile("users")), "nothing is written before Ctrl S");
            Save(session);
            Assert.Contains("header X-Team: {{team}}", File.ReadAllText(FolderFile("users")));

            // The requests below list it, from where, and send it.
            Click(session, "req-list");
            Assert.Equal("X-Team: {{team}}, from the defaults of users/",
                Node(session, "inherited-header-0").Name);
            Assert.True(Contains(session, "Headers 1"));
            Assert.Contains("X-Team: payments", SendAndRead(session, app));

            // A request outside the folder doesn't.
            Click(session, "req-health");
            Assert.Null(session.Window.FindByAutomationId("inherited-header-0"));
            Assert.DoesNotContain("X-Team", SendAndRead(session, app));
        });
    }

    [Fact]
    public void ARequestsOwnHeaderAndANearerFoldersWinOverTheCollections()
    {
        Write("_folder.req", "header X-Team: core\nheader X-Client: meridian\n");
        Write("users/_folder.req", "header x-team: users\n");
        Write("users/list.req", $"GET {_server.Origin}/headers\nname List\nheader X-Client: list\n");
        Hosted((session, app) =>
        {
            Click(session, "req-list");
            var head = SendAndRead(session, app);
            Assert.Contains("x-team: users", head);
            Assert.DoesNotContain("core", head);
            Assert.Contains("X-Client: list", head);
            Assert.DoesNotContain("X-Client: meridian", head);
            Assert.Equal("x-team: users, from the defaults of users/", Node(session, "inherited-header-0").Name);
            Assert.Null(session.Window.FindByAutomationId("inherited-header-1"));   // X-Client is the request's own
        });
    }

    [Fact]
    public void CollectionAuthIsSetFromScratchInTheTreeHeader()
    {
        Hosted((session, app) =>
        {
            Menu(session, "collection-actions", "Headers and auth for every request…");
            Assert.True(app.ActiveTab!.IsFolder);
            Click(session, "subtab-auth");
            Assert.True(Contains(session, "The requests below send no credentials"));
            Click(session, "auth-kind-bearer");
            Assert.Equal("{{token}}", Node(session, "auth-token").Value);
            Save(session);
            Assert.Contains("auth bearer {{token}}", File.ReadAllText(Path.Combine(_root, "_folder.req")));

            // Two folders down, the request inherits it, says from where, and sends it.
            Click(session, "req-whoami");
            Click(session, "subtab-auth");
            Assert.NotNull(session.Window.FindByAutomationId("auth-inheritance"));
            Assert.True(Contains(session, "Auth inherited"));
            Assert.Equal("Bearer folder-tok", SendAndRead(session, app));
        });
    }

    [Fact]
    public void ARequestsAuthTabOffersTheSameAuthForItsWholeFolder()
    {
        Hosted((session, app) =>
        {
            Click(session, "req-whoami");
            Click(session, "subtab-auth");
            Click(session, "auth-for-folder");
            Assert.True(app.ActiveTab!.IsFolder);
            Assert.Equal(FolderFile("users"), app.ActiveTab.Path);
            Assert.Equal(MeridianApp.EditorTab.Auth, app.ActiveTab.SubTab);

            Click(session, "auth-kind-bearer");
            Save(session);
            Click(session, "req-whoami");
            Assert.Equal("Bearer folder-tok", SendAndRead(session, app));
        });
    }

    [Fact]
    public void AFolderInheritsFromTheFolderAboveAndMayOverrideIt()
    {
        Write("_folder.req", "auth bearer {{token}}\n");
        Hosted((session, app) =>
        {
            Menu(session, "folder-actions-users", "Headers and auth…");
            Click(session, "subtab-auth");
            Assert.NotNull(session.Window.FindByAutomationId("auth-inheritance"));
            Assert.True(Contains(session, "override for this folder"));

            Click(session, "auth-override");
            Click(session, "auth-kind-apikey");
            Save(session);
            Assert.Contains("auth apikey", File.ReadAllText(FolderFile("users")));
            Assert.Equal("auth bearer {{token}}\n", File.ReadAllText(Path.Combine(_root, "_folder.req")));   // untouched

            Click(session, "req-whoami");
            Assert.Equal("none", SendAndRead(session, app));   // the key goes in X-Api-Key, not Authorization
            Click(session, "req-health");
            Click(session, "subtab-auth");
            Assert.NotNull(session.Window.FindByAutomationId("auth-inheritance"));   // the collection's still
        });
    }

    [Fact]
    public void UnsavedFolderEditsAlreadyApplyAndAnInheritedEditJoinsThem()
    {
        Write("users/_folder.req", "auth bearer {{token}}\n");
        Hosted((session, app) =>
        {
            Menu(session, "folder-actions-users", "Headers and auth…");
            Click(session, "add-header");
            Fill(session, "header-name-0", "X-Draft");
            Fill(session, "header-value-0", "yes");
            Assert.True(app.ActiveTab!.Dirty);

            // The request sees the open tab's document, as a run takes an open request's.
            Click(session, "req-list");
            Assert.Contains("X-Draft: yes", SendAndRead(session, app));

            // Changing the inherited auth from the request edits the open defaults, not the file.
            Click(session, "subtab-auth");
            Click(session, "auth-kind-basic");
            Assert.Equal("auth bearer {{token}}\n", File.ReadAllText(FolderFile("users")));
            var defaults = app.OpenTabs.Single(t => t.IsFolder);
            Assert.Equal("basic {{user}} {{password}}", defaults.Doc.Auth!.Args);
            Assert.True(defaults.Dirty);
        });
    }

    [Fact]
    public void SendingADefaultsTabSaysWhyNot()
    {
        Hosted((session, app) =>
        {
            Menu(session, "folder-actions-users", "Headers and auth…");
            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpFrames(2);
            Assert.Null(app.ActiveTab!.Result);
            Assert.True(Contains(session, "A folder's defaults aren't sent"));
        });
    }

    // ── What a request inherits is kept while typing (plan 17 round 22) ──

    private const string OrderPath = "shop/orders/eu/order.req";

    private void WriteOrder(string ownHeader = "Accept: application/json") =>
        Write(OrderPath, $"POST {_server.Origin}/headers\nname Order\nheader {ownHeader}\nbody json\n{{\"a\": 1}}\nend\n");

    private static void TypeKeys(HeadlessSession session, string text)
    {
        foreach (var ch in text)
        {
            session.Window.TypeText(ch.ToString());
            session.PumpFrames(2);
        }
    }

    private static string[] Inherited(MeridianApp app) =>
        app.InheritedHeaders(app.ActiveTab!).Select(h => $"{h.Name}: {h.Value}").ToArray();

    [Fact]
    public void TypingInARequestThreeFoldersDownLooksUpNoFolderFile()
    {
        Write("_folder.req", "header X-Team: core\n");
        Write("shop/orders/_folder.req", "header X-Area: {{team}}\nauth bearer {{token}}\n");
        WriteOrder();
        Hosted((session, app) =>
        {
            Click(session, "req-order");
            Assert.Equal(["X-Team: core", "X-Area: {{team}}"], Inherited(app));

            // The URL, the Chain count moving with it (a variable typed), so the editor builds too.
            Click(session, "url-display");
            session.Window.PressKey(KeyCode.End);
            session.PumpFrames(2);
            int lookups = app.FolderFileLookups;
            TypeKeys(session, "?page=2&q={{size}}");
            Assert.Equal(lookups, app.FolderFileLookups);
            Assert.EndsWith("?page=2&q={{size}}", app.ActiveTab!.Doc.Url);

            // A header value of its own.
            Click(session, "subtab-headers");
            Click(session, "header-value-0");
            session.Window.PressKey(KeyCode.End);
            lookups = app.FolderFileLookups;
            TypeKeys(session, ", text/plain");
            Assert.Equal(lookups, app.FolderFileLookups);

            // The body.
            Click(session, "subtab-body");
            Click(session, "body-editor");
            session.Window.PressKey(KeyCode.End, KeyModifiers.Ctrl);
            lookups = app.FolderFileLookups;
            TypeKeys(session, " {{size}} more text");
            Assert.Equal(lookups, app.FolderFileLookups);

            // And what it inherits is what the folders say: both headers, the auth, and the Chain counts
            // the folder's {{team}} and {{token}} beside the {{size}} typed.
            Assert.Equal(["X-Team: core", "X-Area: {{team}}"], Inherited(app));
            Assert.Equal(Path.Combine(_root, "shop", "orders"), app.EffectiveAuth(app.ActiveTab!).InheritedFrom);
            Assert.True(Contains(session, "Chain 3"));
        });
    }

    [Fact]
    public void AFolderFileChangedOrMadeOutsideShowsWhenTheWatcherSeesIt()
    {
        Write("_folder.req", "header X-Team: core\n");
        WriteOrder();
        Hosted((session, app) =>
        {
            Click(session, "req-order");
            Assert.Equal(["X-Team: core"], Inherited(app));

            File.WriteAllText(FolderFile(""), "header X-Team: edge\nauth bearer {{token}}\n");
            Assert.Equal(["X-Team: core"], Inherited(app));   // kept until the watcher says: no stat a key
            session.PumpUntil(() => Inherited(app) is ["X-Team: edge"], TimeSpan.FromSeconds(10));
            Assert.Equal(_root, app.EffectiveAuth(app.ActiveTab!).InheritedFrom);
            Assert.True(Contains(session, "X-Team: edge, from the defaults of"));

            // A folder that had none gets one.
            Write("shop/_folder.req", "header X-Shop: yes\n");
            session.PumpUntil(() => Inherited(app).Length == 2, TimeSpan.FromSeconds(10));
            Assert.Equal(["X-Team: edge", "X-Shop: yes"], Inherited(app));
            Assert.Contains("X-Shop: yes", SendAndRead(session, app));
        });
    }

    [Fact]
    public void AnOpenDefaultsTabsEditsShowBelowUntilItClosesUnsavedAndAfterItSaves()
    {
        Write("shop/orders/_folder.req", "header X-Area: eu\n");
        WriteOrder();
        Hosted((session, app) =>
        {
            Click(session, "req-order");
            Assert.Equal(["X-Area: eu"], Inherited(app));

            // Unsaved edits in the defaults tab already apply, auth included.
            app.OpenFolderDefaults(Path.Combine(_root, "shop", "orders"));
            session.PumpFrames(2);
            Fill(session, "header-value-0", "us");
            Click(session, "subtab-auth");
            Click(session, "auth-kind-bearer");
            Click(session, "req-order");
            Assert.Equal(["X-Area: us"], Inherited(app));
            Assert.True(Contains(session, "X-Area: us, from the defaults of"));
            Assert.Equal(AuthKind.Bearer, app.EffectiveAuth(app.ActiveTab!).Spec.Kind);

            // Closed unsaved, the file's apply again.
            app.OpenFolderDefaults(Path.Combine(_root, "shop", "orders"));
            session.PumpFrames(2);
            int open = app.OpenTabCount;
            session.Window.PressKey(KeyCode.W, KeyModifiers.Ctrl);
            session.PumpFrames(2);
            Assert.Equal(open - 1, app.OpenTabCount);
            Click(session, "req-order");
            Assert.Equal(["X-Area: eu"], Inherited(app));
            Assert.Equal(AuthKind.None, app.EffectiveAuth(app.ActiveTab!).Spec.Kind);

            // Edited, saved and closed: the file's new lines apply.
            app.OpenFolderDefaults(Path.Combine(_root, "shop", "orders"));
            session.PumpFrames(2);
            Fill(session, "header-value-0", "apac");
            Save(session);
            session.Window.PressKey(KeyCode.W, KeyModifiers.Ctrl);
            session.PumpFrames(2);
            Click(session, "req-order");
            Assert.Equal(["X-Area: apac"], Inherited(app));
            Assert.Contains("X-Area: apac", SendAndRead(session, app));
        });
    }

    [Fact]
    public void ARequestsOwnHeaderNamesAndAuthDecideWhatItInheritsAsTheyChange()
    {
        Write("_folder.req", "header X-Team: core\nauth bearer {{token}}\n");
        WriteOrder(ownHeader: "X-Team: mine");
        Hosted((session, app) =>
        {
            Click(session, "req-order");
            Assert.Empty(Inherited(app));   // its own X-Team hides the folder's

            Fill(session, "header-name-0", "X-Mine");
            Assert.Equal(["X-Team: core"], Inherited(app));
            Assert.True(Contains(session, "X-Team: core, from the defaults of"));

            Click(session, "subtab-auth");
            Assert.Equal(_root, app.EffectiveAuth(app.ActiveTab!).InheritedFrom);
            Click(session, "auth-override");
            Assert.Null(app.EffectiveAuth(app.ActiveTab!).InheritedFrom);
            Assert.Null(session.Window.FindByAutomationId("auth-inheritance"));
        });
    }

    [Fact]
    public void ARenamedFolderTakesItsRequestsAndWhatTheyInheritAlong()
    {
        Write("shop/orders/_folder.req", "header X-Area: eu\n");
        WriteOrder();
        Hosted((session, app) =>
        {
            Click(session, "req-order");
            Assert.Equal(Path.Combine(_root, "shop", "orders"), app.InheritedHeaders(app.ActiveTab!).Single().Folder);

            app.RenameFolder(Path.Combine(_root, "shop"), "store");
            session.PumpFrames(2);
            Assert.Equal(Path.Combine(_root, "store", "orders", "eu", "order.req"), app.ActiveTab!.Path);
            Assert.Equal(Path.Combine(_root, "store", "orders"), app.InheritedHeaders(app.ActiveTab!).Single().Folder);
        });
    }

    [Fact]
    public void TheRunnerSendsTheFoldersHeaders()
    {
        Write("users/_folder.req", "header X-Team: {{team}}\n");
        Hosted((session, app) =>
        {
            app.StartRun();
            session.PumpUntil(() => app.LastRunSummaryForTests != null, TimeSpan.FromSeconds(10));
            var results = app.LastRunSummaryForTests!.Results;
            var list = results.Single(r => r.Path.EndsWith("list.req", StringComparison.Ordinal));
            Assert.Contains("X-Team: payments", list.Send!.Response!.Body.Text);
            var health = results.Single(r => r.Path.EndsWith("health.req", StringComparison.Ordinal));
            Assert.DoesNotContain("X-Team", health.Send!.Response!.Body.Text);
        });
    }
}
