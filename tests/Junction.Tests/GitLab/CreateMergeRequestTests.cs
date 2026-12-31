using System.Reflection;
using System.Web;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using Junction.Git;
using Junction.GitLab;
using Xunit;

namespace Junction.Tests.GitLab;

/// <summary>
/// Phase 3, hosted against recordings: the create-merge-request card pre-filled from the
/// branch and sent as the form GitLab expects; the push confirm quoting a protected branch's
/// rule before git is asked, with the lease greyed where force is not allowed; the composer
/// offering open issues on <c>#</c> and saying what a closing keyword will do; and a bare
/// <c>#7</c> in a History subject linking to the project's issue without any
/// <c>.issuetracker</c> file.
/// </summary>
public class CreateMergeRequestTests
{
    private const string Api = "/api/v4";
    private const string Feature = "feature/2.4.0/payments/PC-1042-refund-splitting";

    [Theory]
    [InlineData("PC-1042-refund-splitting", "PC-1042: refund splitting")]
    [InlineData("refund-splitting", "refund splitting")]
    [InlineData("1042-split-refunds", "1042 split refunds")]
    [InlineData("main", "main")]
    public void TheTitleComesFromTheLeaf(string leaf, string title)
    {
        Assert.Equal(title, JunctionApp.TitleFromLeaf(leaf));
    }

    [Theory]
    [InlineData("1042-split-refunds", "1042")]
    [InlineData("PC-1042-refund-splitting", "1042")]
    [InlineData("fix-typo", null)]
    [InlineData("v2-cleanup", null)]
    public void TheIssueComesFromTheLeaf(string leaf, string? issue)
    {
        Assert.Equal(issue, JunctionApp.IssueFromLeaf(leaf));
    }

    [Fact]
    public void TheCardIsPrefilledAndSendsTheFormGitLabExpects()
    {
        var handler = Routes();
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));

            // One commit over main: its subject is the title; the leaf's ticket closes no
            // GitLab issue (PC-1042 is not one of the open iids), so no Closes line.
            var title = (TextInputElement)ById(session, "create-mr-title")!;
            Assert.Equal("PC-1042: split a refund across tenders", title.Text);
            Assert.True(title.SpellCheck);
            Assert.Null(ById(session, "create-mr-push-note"));      // upstream set, nothing ahead
            // The protection rules load behind the card; the line appears when they land.
            session.PumpUntil(() => TreeHas(session, "main is protected — maintainers can merge; the request waits for one of them."), TimeSpan.FromSeconds(15));
            Assert.True(TreeHas(session, "delete source"));          // the project's default, in the summary

            session.Window.FindByRole(AccessibilityRole.Button, "Create merge request")!.Click();
            session.PumpUntil(() => !app.CreateMergeRequestOpen, TimeSpan.FromSeconds(10));

            var post = handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Post);
            Assert.Equal($"{Api}/projects/7781/merge_requests", post.Request.RequestUri!.AbsolutePath);
            var form = HttpUtility.ParseQueryString(post.Body!);
            Assert.Equal(Feature, form["source_branch"]);
            Assert.Equal("main", form["target_branch"]);
            Assert.Equal("PC-1042: split a refund across tenders", form["title"]);
            Assert.Equal("true", form["remove_source_branch"]);
            Assert.Equal("true", form["squash"]);
            Assert.Null(form["draft"]);

            session.PumpUntil(() => TreeHas(session, "Created !412"), TimeSpan.FromSeconds(5));
            Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Open"));   // the toast's action
        }, handler);
    }

    /// <summary>The card is a dialog named by its title, on a backdrop that is no button
    /// (ModalDialogRoleTests has the other cards).</summary>
    [Fact]
    public void TheCardIsADialogNamedByItsTitle()
    {
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpFrames(3);

            var dialog = session.Window.FindByRole(AccessibilityRole.Dialog, "Create merge request");
            Assert.NotNull(dialog);
            Assert.Same(ById(session, "create-mr"), dialog.Element);
            Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Create merge request"));

            session.Window.PressKey(KeyCode.Escape);
            session.PumpFrames(3);
            Assert.Null(session.Window.FindByRole(AccessibilityRole.Dialog, "Create merge request"));
        });
    }

    [Fact]
    public void ADraftWithADescriptionSendsBoth()
    {
        var handler = Routes();
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);   // found in the tree is a frame short of laid out
            session.Window.Click(ById(session, "create-mr-draft")!);
            session.PumpFrame();
            // PC-1042 names an open issue in the recording, so once the issues land the
            // description is pre-filled with the closing line; typing appends to it.
            session.PumpUntil(() => DescriptionHas(session, "Closes #1042"), TimeSpan.FromSeconds(15));
            session.Window.Click(ById(session, "create-mr-description")!);
            session.Window.TypeText(" (draft)");
            session.PumpFrame();
            Assert.True(TreeHas(session, "draft · squash · delete source"));

            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => !app.CreateMergeRequestOpen, TimeSpan.FromSeconds(10));

            var form = HttpUtility.ParseQueryString(handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Post).Body!);
            Assert.Equal("true", form["draft"]);
            Assert.StartsWith("Draft: ", form["title"]);
            Assert.Contains("Closes #1042", form["description"]);
            Assert.EndsWith(" (draft)", form["description"]);
        }, handler);
    }

    /// <summary>The description is edited as rich text — headings, bold, lists, typed with
    /// Markdown's own shortcuts — and GitLab is sent the Markdown it reads.</summary>
    [Fact]
    public void TheDescriptionIsEditedAsRichTextAndSentAsMarkdown()
    {
        var handler = Routes();
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpUntil(() => DescriptionHas(session, "Closes #1042"), TimeSpan.FromSeconds(15));
            session.PumpFrames(2);   // found in the tree is a frame short of laid out

            var editor = (RichTextEditorElement)ById(session, "create-mr-description")!;
            Assert.True(editor.SpellCheck);
            session.Window.Click(editor);
            session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
            session.Window.PressKey(KeyCode.Delete);
            session.Window.TypeText("## Why");
            session.Window.PressKey(KeyCode.Enter);
            session.Window.TypeText("Because **this** matters");
            session.Window.PressKey(KeyCode.Enter);
            session.Window.TypeText("- one");
            session.Window.PressKey(KeyCode.Enter);
            session.Window.TypeText("two");
            session.PumpFrame();
            Assert.Equal(HultUI.Core.RichText.BlockKind.Heading, BlockKindOf(editor, 0));
            Assert.Equal(HultUI.Core.RichText.BlockKind.BulletItem, BlockKindOf(editor, 2));

            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => !app.CreateMergeRequestOpen, TimeSpan.FromSeconds(10));

            var form = HttpUtility.ParseQueryString(handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Post).Body!);
            Assert.Equal("## Why\n\nBecause **this** matters\n\n- one\n- two", form["description"]);
        }, handler);
    }

    /// <summary>The bar's Table button puts a table at the caret, Tab walks its cells, and
    /// GitLab is sent the pipe table it reads.</summary>
    [Fact]
    public void TheTableButtonInsertsATableSentAsAPipeTable()
    {
        var handler = Routes();
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpUntil(() => DescriptionHas(session, "Closes #1042"), TimeSpan.FromSeconds(15));
            session.PumpFrames(2);   // found in the tree is a frame short of laid out

            var editor = (RichTextEditorElement)ById(session, "create-mr-description")!;
            session.Window.Click(editor);
            session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
            session.Window.PressKey(KeyCode.Delete);
            session.PumpFrame();
            session.Window.Click(ById(session, "richtext-table")!);
            session.PumpFrame();
            Assert.NotNull(editor.State.CurrentTable);

            string[] cells = ["Step", "Who", "When", "Build", "CI", "Now", "Ship", "Me", "Later"];
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) session.Window.PressKey(KeyCode.Tab);
                session.Window.TypeText(cells[i]);
            }
            session.PumpFrame();

            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => !app.CreateMergeRequestOpen, TimeSpan.FromSeconds(10));

            var form = HttpUtility.ParseQueryString(handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Post).Body!);
            Assert.Equal(
                "| Step | Who | When |\n| --- | --- | --- |\n| Build | CI | Now |\n| Ship | Me | Later |",
                form["description"]);
        }, handler);
    }

    /// <summary>The description editor offers only what Markdown can say: no underline,
    /// colour or alignment for GitLab to drop.</summary>
    [Fact]
    public void TheDescriptionOffersOnlyMarkdownsFormats()
    {
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            var editor = (RichTextEditorElement)ById(session, "create-mr-description")!;
            Assert.Equal(HultUI.RichText.Markdown.RichMarkdown.Features, editor.Features);
            Assert.NotNull(ById(session, "richtext-bold"));
            Assert.Null(ById(session, "richtext-underline"));
            Assert.Null(ById(session, "richtext-aligncenter"));
        });
    }

    /// <summary>A character typed into the description builds nothing: the editor holds its text
    /// and caret and grows itself, and of the card only the formatting bar could show the change.
    /// It built the window on every character (126.3 KB a character). When the bar does change,
    /// the caret going into bold text, the window builds once and the chrome stays as it is.</summary>
    [Fact]
    public void TypingTheDescription_BuildsNothing_AndTheBarFollowsTheCaret()
    {
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpUntil(() => DescriptionHas(session, "Closes #1042"), TimeSpan.FromSeconds(15));
            session.PumpFrames(2);
            var editor = (RichTextEditorElement)ById(session, "create-mr-description")!;
            session.Window.Click(editor);
            session.PumpFrames(2);

            // Counted as each event ends: a frame may bring a rebuild from elsewhere (a loader
            // landing), which is not the typing's.
            foreach (var ch in " and plain")
            {
                int builds = app.Builds, chrome = app.ChromeBuilds;
                session.Window.TypeText(ch.ToString());
                Assert.Equal(0, app.Builds - builds);
                Assert.Equal(0, app.ChromeBuilds - chrome);
                session.PumpFrames(2);
            }
            session.Window.TypeText(" **this**");
            session.PumpFrames(2);
            Assert.True(DescriptionHas(session, "Closes #1042 and plain this"));
            Assert.Same(editor, ById(session, "create-mr-description"));

            bool Bold() => ((ButtonElement)ById(session, "richtext-bold")!).AccessibleToggled == true;
            session.Window.PressKey(KeyCode.Left);
            session.PumpFrames(2);
            Assert.True(Bold());

            // Back out of the bold a character at a time: the key that changes the bar builds the
            // window once, the chrome not at all, and the others build nothing.
            int flips = 0;
            for (int i = 0; i < 6; i++)
            {
                bool was = Bold();
                int builds = app.Builds, chrome = app.ChromeBuilds;
                session.Window.PressKey(KeyCode.Left);
                int built = app.Builds - builds;
                Assert.Equal(0, app.ChromeBuilds - chrome);
                session.PumpFrames(2);
                bool now = Bold();
                Assert.Equal(now != was ? 1 : 0, built);
                if (now != was) flips++;
            }
            Assert.Equal(1, flips);
            Assert.False(Bold());
        });
    }

    /// <summary>A pasted picture is uploaded to the project and linked in the description, and is drawn
    /// from what was pasted. The request is not made while the description is without it.</summary>
    [Fact]
    public void APastedPictureIsUploaded_AndTheRequestWaitsForIt()
    {
        using var arrives = new ManualResetEventSlim();
        var handler = Routes().Map(UploadRoute, _ => { arrives.Wait(TimeSpan.FromSeconds(30)); return Uploaded(); });
        Hosted((repo, session, app) =>
        {
            var editor = PastePicture(session, app);
            Assert.True(editor.IsAddingImages);
            Assert.True(TreeHas(session, "Uploading picture…"));
            Assert.False(PrimaryOn(session));
            Assert.Same(editor, session.Window.Window.FocusedElement);

            // Typed on, and submitted too early: nothing is sent.
            session.Window.TypeText("after");
            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpFrames(3);
            Assert.True(app.CreateMergeRequestOpen);
            Assert.True(TreeHas(session, "The picture is still uploading"));
            Assert.DoesNotContain(handler.Seen, Creates);

            arrives.Set();
            session.PumpUntil(() => PrimaryOn(session), TimeSpan.FromSeconds(10));
            Assert.False(editor.IsAddingImages);
            Assert.Same(editor, session.Window.Window.FocusedElement);
            session.PumpUntil(() => editor.ImageResolver!("/uploads/0a1b2c/image.png") is { IsLoaded: true, IntrinsicSize.Width: 40 }, TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(handler.Seen, s => s.Request.Method == System.Net.Http.HttpMethod.Get
                && s.Request.RequestUri!.AbsolutePath.Contains("/uploads/", StringComparison.Ordinal));

            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => !app.CreateMergeRequestOpen, TimeSpan.FromSeconds(10));
            var form = HttpUtility.ParseQueryString(handler.Seen.Single(Creates).Body!);
            Assert.Equal("![image](/uploads/0a1b2c/image.png)\n\nafter", form["description"]);
        }, handler);

        static bool Creates((System.Net.Http.HttpRequestMessage Request, string? Body) s) =>
            s.Request.Method == System.Net.Http.HttpMethod.Post && s.Request.RequestUri!.AbsolutePath.EndsWith("/merge_requests", StringComparison.Ordinal);
    }

    /// <summary>A refused upload says why in the card, puts nothing in the description, and lets the
    /// request be made without it. The next picture pasted takes the message away.</summary>
    [Fact]
    public void AFailedUploadSaysWhy_UntilTheNextPicture()
    {
        var handler = Routes().MapJson(UploadRoute, "<html></html>", 413);
        Hosted((repo, session, app) =>
        {
            var editor = PastePicture(session, app);
            session.PumpUntil(() => ById(session, "create-mr-error") is not null, TimeSpan.FromSeconds(10));
            Assert.True(TreeHas(session, "Could not upload the picture: it is larger than gitlab.com allows"));
            Assert.True(PrimaryOn(session));
            Assert.DoesNotContain(editor.Document.Blocks, b => b.Image is not null);

            handler.Map(UploadRoute, _ => Uploaded());
            session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
            session.PumpUntil(() => PrimaryOn(session) && editor.Document.Blocks.Any(b => b.Image is not null), TimeSpan.FromSeconds(10));
            Assert.Null(ById(session, "create-mr-error"));
        }, handler);
    }

    /// <summary>Closing the card calls the upload off.</summary>
    [Fact]
    public void ClosingTheCardCallsTheUploadOff()
    {
        using var arrives = new ManualResetEventSlim();
        var handler = Routes().Map(UploadRoute, _ => { arrives.Wait(TimeSpan.FromSeconds(30)); return Uploaded(); });
        Hosted((repo, session, app) =>
        {
            var editor = PastePicture(session, app);
            session.Window.PressKey(KeyCode.Escape);
            session.PumpUntil(() => !app.CreateMergeRequestOpen, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            Assert.False(editor.IsAddingImages);
            arrives.Set();
            session.PumpFrames(3);
            Assert.DoesNotContain(editor.Document.Blocks, b => b.Image is not null);

            // The card opened next knows nothing of it.
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => PrimaryOn(session), TimeSpan.FromSeconds(10));
        }, handler);
    }

    private const string UploadRoute = $"POST {Api}/projects/7781/uploads";

    private static System.Net.Http.HttpResponseMessage Uploaded() => FakeGitLabHandler.Json(
        """{"id":5,"alt":"image","url":"/uploads/0a1b2c/image.png","markdown":"![image](/uploads/0a1b2c/image.png)"}""", 201);

    /// <summary>Opens the card, empties the description and pastes a screenshot there.</summary>
    private static RichTextEditorElement PastePicture(HeadlessSession session, JunctionApp app)
    {
        app.OpenCreateMergeRequest(Feature);
        session.PumpUntil(() => ById(session, "create-mr") is not null && DescriptionHas(session, "Closes #1042"), TimeSpan.FromSeconds(15));
        session.PumpFrames(2);
        var editor = (RichTextEditorElement)ById(session, "create-mr-description")!;
        session.Window.Click(editor);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.PressKey(KeyCode.Delete);
        session.Window.Clipboard.SetData(new Dictionary<string, byte[]> { [ClipboardFormats.Png] = FakeGitLabHandler.Png(40, 30) });
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        session.PumpFrames(2);
        return editor;
    }

    /// <summary>A character in the title builds nothing: the field holds its text, and only the
    /// primary button reads the title, for whether there is one. Emptied, the button is off, and
    /// the first character that is not a space puts it back. It built the window and its chrome on
    /// every character (256.5 KB a character).</summary>
    [Fact]
    public void TypingTheTitle_BuildsOnlyWhenItEmptiesOrFills()
    {
        Hosted((repo, session, app) =>
        {
            app.OpenCreateMergeRequest(Feature);
            session.PumpUntil(() => ById(session, "create-mr") is not null, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            var title = (TextInputElement)ById(session, "create-mr-title")!;
            session.Window.Click(title);
            session.Window.PressKey(KeyCode.End);
            session.PumpFrames(2);
            Assert.True(PrimaryOn(session));

            int Built(Action act)
            {
                int builds = app.Builds, chrome = app.ChromeBuilds;
                act();
                Assert.Equal(0, app.ChromeBuilds - chrome);
                int n = app.Builds - builds;
                session.PumpFrames(2);
                return n;
            }

            foreach (var ch in " now")
                Assert.Equal(0, Built(() => session.Window.TypeText(ch.ToString())));
            Assert.Equal(1, Built(() => { session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl); session.Window.PressKey(KeyCode.Backspace); }));
            Assert.False(PrimaryOn(session));
            Assert.Equal(0, Built(() => session.Window.TypeText(" ")));
            Assert.False(PrimaryOn(session));
            Assert.Equal(1, Built(() => session.Window.TypeText("S")));
            Assert.True(PrimaryOn(session));
            Assert.Equal(0, Built(() => session.Window.TypeText("p")));
            Assert.Same(title, ById(session, "create-mr-title"));
            Assert.Equal(" Sp", title.Text);
        });
    }

    private static bool PrimaryOn(HeadlessSession session) =>
        Root(session) is { } root && LayoutProbe.Descendants<Element>(root, e => e.Key == "create-mr-primary-on").Count > 0;

    private static bool DescriptionHas(HeadlessSession session, string text) =>
        ById(session, "create-mr-description") is RichTextEditorElement d && d.Document.ToPlainText().Contains(text);

    private static HultUI.Core.RichText.BlockKind BlockKindOf(RichTextEditorElement editor, int block) =>
        editor.Document[block].Kind;

    [Fact]
    public void AnExistingMergeRequestOpensInsteadOfASecondCard()
    {
        Hosted((_, session, app) =>
        {
            // The recorded !412 is from this very branch: its chip on the Branches row says
            // the merge requests have loaded.
            session.Window.PressKey(KeyCode.Digit5);
            session.PumpUntil(() => ById(session, "mr-chip") is not null, TimeSpan.FromSeconds(15));
            app.OpenCreateMergeRequest(Feature);
            session.PumpFrames(2);
            Assert.False(app.CreateMergeRequestOpen);
            Assert.True(app.MergeRequestsOpen);
            Assert.True(TreeHas(session, "!412 already exists for"));
        }, Routes(withMr: true));
    }

    [Fact]
    public void ThePushConfirmQuotesTheProtectedRuleAndGreysTheLease()
    {
        Hosted((_, session, app) =>
        {
            session.Window.PressKey(KeyCode.Digit5);
            session.PumpUntil(() => TreeHas(session, "MAIN"), TimeSpan.FromSeconds(15));
            // Wait for the protection rules before asking, or the card is built without them.
            session.PumpUntil(() => Root(session) is { } r && LayoutProbe.Descendants<Element>(r, e => e.TooltipText?.StartsWith("main is protected") == true).Count > 0,
                TimeSpan.FromSeconds(15));

            session.Window.PressKey(KeyCode.P);   // the selected row is main, the current branch
            session.PumpFrames(2);

            Assert.True(TreeHas(session, "main is protected on gitlab.com — maintainers can push, force push is not allowed."));
            Assert.NotNull(ById(session, "dialog-check-off"));
            Assert.True(TreeHas(session, "— not allowed on this branch"));
            Assert.True(TreeHas(session, "Publish"));   // main has no upstream in this repo
            session.Window.PressKey(KeyCode.Escape);
        });
    }

    [Fact]
    public void TheComposerOffersOpenIssuesAndSaysWhatAClosingKeywordDoes()
    {
        Hosted((repo, session, app) =>
        {
            repo.Write("new.txt", "x\n");
            session.Window.PressKey(KeyCode.Digit4);
            session.PumpUntil(() => SummaryField(session) is not null, TimeSpan.FromSeconds(15));
            session.PumpFrames(2);
            var summary = SummaryField(session)!;

            session.Window.Click(summary);
            session.Window.TypeText("Fix #10");
            session.PumpUntil(() => ById(session, "issue-suggestions") is not null, TimeSpan.FromSeconds(15));
            Assert.True(TreeHas(session, "Split refunds across original tenders"));
            Assert.True(TreeHas(session, "Refund report is off by one day"));

            session.Window.PressKey(KeyCode.Enter);   // picks #1042, the first
            session.PumpFrames(2);
            Assert.Equal("Fix #1042 ", summary.Text);
            Assert.Null(ById(session, "issue-suggestions"));
            Assert.True(TreeHas(session, "Fix #1042 (\"Split refunds across original tenders\") will close the issue when this reaches main."));
        });
    }

    /// <summary>Esc closes the list and leaves the text; the next character opens it again.</summary>
    [Fact]
    public void EscapeClosesTheIssueList_AndTheNextCharacterOpensIt()
    {
        Hosted((repo, session, app) =>
        {
            repo.Write("new.txt", "x\n");
            session.Window.PressKey(KeyCode.Digit4);
            session.PumpUntil(() => SummaryField(session) is not null, TimeSpan.FromSeconds(15));
            session.PumpFrames(2);
            var summary = SummaryField(session)!;
            session.Window.Click(summary);
            session.Window.TypeText("Fix #1");
            session.PumpUntil(() => ById(session, "issue-suggestions") is not null, TimeSpan.FromSeconds(15));

            session.Window.PressKey(KeyCode.Escape);
            session.PumpFrames(3);
            Assert.Null(ById(session, "issue-suggestions"));
            Assert.Equal("Fix #1", summary.Text);

            session.Window.TypeText("0");
            session.PumpFrames(3);
            Assert.NotNull(ById(session, "issue-suggestions"));
        });
    }

    /// <summary>↓, ↑ and Esc in the issue list build the composer alone, as a character does: the
    /// list is the composer's. They built the window and its chrome (212 KB a key).</summary>
    [Fact]
    public void TheIssueListsKeys_BuildTheComposerAlone()
    {
        Hosted((_, session, app) =>
        {
            session.Window.PressKey(KeyCode.Digit4);
            session.PumpUntil(() => SummaryField(session) is not null, TimeSpan.FromSeconds(15));
            session.PumpFrames(2);
            var summary = SummaryField(session)!;
            session.Window.Click(summary);
            session.Window.TypeText("Fix #1");
            session.PumpUntil(() => ById(session, "issue-suggestions") is not null, TimeSpan.FromSeconds(15));
            session.PumpFrames(2);
            string? Highlighted() => Root(session) is { } root
                ? LayoutProbe.Descendants<Element>(root, e => e.Key is { } k && k.StartsWith("issue-", StringComparison.Ordinal) && k.EndsWith("#s", StringComparison.Ordinal)).FirstOrDefault()?.Key
                : null;
            var first = Highlighted();
            Assert.NotNull(first);

            foreach (var (key, check) in new (KeyCode, Action)[]
                     {
                         (KeyCode.Down, () => Assert.NotEqual(first, Highlighted())),
                         (KeyCode.Up, () => Assert.Equal(first, Highlighted())),
                         (KeyCode.Escape, () => Assert.Null(ById(session, "issue-suggestions"))),
                     })
            {
                int builds = app.Builds, chrome = app.ChromeBuilds, composer = app.ComposerBuilds;
                session.Window.PressKey(key);
                session.PumpFrames(2);
                Assert.Equal(0, app.Builds - builds);
                Assert.Equal(0, app.ChromeBuilds - chrome);
                Assert.Equal(1, app.ComposerBuilds - composer);
                check();
            }
            Assert.Same(summary, session.Window.Window.FocusedElement);
            Assert.Equal("Fix #1", summary.Text);
        }, arrange: repo => repo.Write("new.txt", "x\n"));
    }

    /// <summary>A character builds the composer alone (ComposerPart), and only when the list or
    /// the hint it shows moves: the list opens and narrows, the hint comes and goes, and the
    /// window is not built for any of it. A character that moves neither builds nothing (15.4 KB
    /// a character on GitLab, with no issue being typed).</summary>
    [Fact]
    public void TypingInTheComposer_BuildsItAlone_AndItsListAndHintFollow()
    {
        Hosted((_, session, app) =>
        {
            session.Window.PressKey(KeyCode.Digit4);
            session.PumpUntil(() => SummaryField(session) is not null, TimeSpan.FromSeconds(15));
            session.PumpFrames(2);
            var summary = SummaryField(session)!;
            session.Window.Click(summary);
            session.PumpFrames(2);

            int builds = app.Builds;
            foreach (var ch in "Closes ")
            {
                int composer = app.ComposerBuilds;
                session.Window.TypeText(ch.ToString());
                session.PumpFrames(2);
                Assert.Equal(composer, app.ComposerBuilds);
            }
            foreach (var ch in "#10")
            {
                int composer = app.ComposerBuilds;
                session.Window.TypeText(ch.ToString());
                session.PumpFrames(2);
                Assert.True(app.ComposerBuilds > composer, $"'{ch}' moved the list and did not build the composer");
            }
            // The issue list's load landing builds the part, as a character does.
            session.PumpUntil(() => ById(session, "issue-suggestions") is not null, TimeSpan.FromSeconds(15));
            Assert.Equal(builds, app.Builds);
            Assert.True(TreeHas(session, "Split refunds across original tenders"));

            // Picking one closes the list and the reference shows in the hint.
            session.Window.PressKey(KeyCode.Enter);
            session.PumpFrames(2);
            Assert.Null(ById(session, "issue-suggestions"));
            Assert.NotNull(ById(session, "closing-hint"));

            // Erased back to the keyword, the hint goes, and no character built the window.
            int window = app.Builds;
            while (summary.Text.EndsWith(' ') || summary.Text.Contains('#'))
            {
                session.Window.PressKey(KeyCode.Backspace);
                session.PumpFrames(2);
            }
            Assert.Null(ById(session, "closing-hint"));
            Assert.Equal(window, app.Builds);
        }, arrange: repo => repo.Write("new.txt", "x\n"));
    }

    [Fact]
    public void ABareIssueNumberInAHistorySubjectLinksToTheProject()
    {
        Hosted((repo, session, app) =>
        {
            session.PumpUntil(() => Subject(session, "Fixes #7 for good") is { Links.Count: 1 }, TimeSpan.FromSeconds(15));
            var link = Subject(session, "Fixes #7 for good")!.Links![0];
            Assert.Equal("https://gitlab.com/acme/core-api/-/issues/7", link.Target);
            Assert.Equal("#7", "Fixes #7 for good".Substring(link.Start, link.Length));
        });
    }

    // ── Hosting ──────────────────────────────────────────────────────────────────────

    private static FakeGitLabHandler Routes(bool withMr = false) =>
        new FakeGitLabHandler()
            .Map($"GET {Api}/projects/acme%2Fcore-api", "project")
            .Map($"GET {Api}/projects/7781/protected_branches?per_page=100&page=1", "protected_branches")
            .MapJson($"GET {Api}/projects/7781/merge_requests?state=opened&order_by=updated_at&sort=desc&with_merge_status_recheck=true&per_page=100&page=1",
                withMr ? FakeGitLabHandler.Recording("merge_requests_page1") : "[]")
            .MapJson($"GET {Api}/projects/7781/pipelines?order_by=updated_at&sort=desc&per_page=100&page=1", "[]")
            .Map($"GET {Api}/projects/7781/issues?state=opened&order_by=updated_at&sort=desc&per_page=100&page=1", "issues")
            .MapJson($"GET {Api}/projects/7781/members/all?per_page=100&page=1", "[]")
            .MapJson($"GET {Api}/projects/7781/labels?with_counts=false&per_page=100&page=1", "[]")
            .Map($"POST {Api}/projects/7781/merge_requests", _ =>
                FakeGitLabHandler.Json(FakeGitLabHandler.Recording("merge_requests_page1").TrimStart('[').Split(",\n{")[0]))
            .Map($"GET {Api}/projects/7781/merge_requests/412/approvals", "approvals")
            .Map($"GET {Api}/projects/7781/merge_requests/412/discussions?per_page=100&page=1", "discussions")
            .MapJson($"GET {Api}/projects/7781/merge_requests/412/diffs?per_page=100&page=1", "[]");

    /// <param name="arrange">Puts what the test needs into the working tree, before the app
    /// opens.</param>
    private static void Hosted(Action<TempRepo, HeadlessSession, JunctionApp> body, FakeGitLabHandler? handler = null,
        Action<TempRepo>? arrange = null)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Git("remote", "add", "origin", "https://gitlab.com/acme/core-api.git");
        repo.Git("commit", "--allow-empty", "-m", "Fixes #7 for good");
        // A feature branch one commit ahead of main, "published": its remote-tracking ref
        // exists and is its upstream, so the card has nothing to push first.
        repo.Git("checkout", "-q", "-b", Feature);
        repo.Write("src/Orders.cs", "class Orders {}\n");
        repo.Git("add", "src/Orders.cs");
        repo.Git("commit", "-q", "-m", "PC-1042: split a refund across tenders");
        repo.Git("update-ref", "refs/remotes/origin/" + Feature, "HEAD");
        repo.Git("branch", "-q", "--set-upstream-to=origin/" + Feature);
        repo.Git("update-ref", "refs/remotes/origin/main", "main");
        repo.Git("checkout", "-q", "main");
        // A file written once the app is open is heard by its watcher, which reloads the Changes
        // view 300 ms later and builds the window when the reload lands. A test that counts
        // builds has finished by then on a fast machine; on a slow runner the reload landed
        // inside the count (CI, 2026-12-14: 7 window builds over the composer's typing,
        // expected 6). Written before the app opens, the file is in the first load and the
        // watcher never hears of it. Settle spends the change reports of the folders the setup
        // made (see TempRepo.Settle).
        arrange?.Invoke(repo);
        repo.Settle();
        handler ??= Routes();

        var store = new InMemoryCredentialStore();
        store.Write(GitLabAccounts.Service("gitlab.com"), GitLabAccounts.TokenAccount, "glpat-test");
        var settings = new JunctionSettingsData
        {
            RepositoryPaths = [repo.Path],
            ActiveRepoPath = repo.Path,
            Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
            ActiveWorkspaceId = "w1",
        };
        settings.GitLabAccounts.Add(new GitLabAccountData
        {
            Host = "gitlab.com", WebBaseUrl = "https://gitlab.com", UserId = 42, Username = "dosei", Name = "Dana Osei",
            Kind = GitLabTokenKind.Pat, Scopes = ["api"], ExpiresAt = DateTimeOffset.UtcNow.AddDays(200),
        });

        using var session = HeadlessSession.Create(1440, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, settings,
                credentialStore: store, gitLabHandler: _ => handler);
            session.Application.SetRoot(app.Mount());
            session.PumpFrame();
            // The repository's summary says whether its remote is on GitLab, and it lands a frame
            // or more after mount (later when a file event restarts the load); until it does,
            // every GitLab command answers "not on GitLab". The mark by the repository's name is
            // how the app shows it knows, and a user cannot reach those commands before it.
            session.PumpUntil(() => ById(session, "gitlab-mark") is not null, TimeSpan.FromSeconds(15));
            body(repo, session, app);
        }
        finally { app?.Dispose(); }
    }

    private static Element? Root(HeadlessSession session) =>
        (Element?)typeof(HultUI.Window)
            .GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(session.Window.Window);

    private static bool TreeHas(HeadlessSession session, string text) =>
        Root(session) is { } root &&
        LayoutProbe.Descendants<TextElement>(root, t => t.Content.Contains(text, StringComparison.Ordinal)).Count > 0;

    private static TextInputElement? SummaryField(HeadlessSession session) =>
        Root(session) is { } root
            ? LayoutProbe.Descendants<TextInputElement>(root, t => t.Placeholder == "Summary (required)").FirstOrDefault()
            : null;

    private static TextElement? Subject(HeadlessSession session, string text) =>
        Root(session) is { } root
            ? LayoutProbe.Descendants<TextElement>(root, t => t.Content == text).FirstOrDefault()
            : null;

    private static Element? ById(HeadlessSession session, string id) =>
        Root(session) is { } root
            ? LayoutProbe.Descendants<Element>(root, e => e.AutomationId == id).FirstOrDefault()
            : null;
}
