using System.Reflection;
using System.Text;
using HultUI.Core.Animation;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using Junction.GitLab;
using Junction.Tests.GitLab;
using Junction.Theme;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// The title bar, the sidebar and the toolbar are chrome parts — child components the app
/// keeps while it rebuilds around them (JunctionApp.Chrome.cs). The risk is a value they show
/// changing while they are kept: a stale branch name, an old dirty count, a tab still lit.
///
/// <para>The oracle is a full build. Every check here compares the chrome on screen with the
/// chrome a forced rebuild of all three parts makes, after the selection moves that keep it
/// (which must not build it) and after each value it shows changes the way the app changes
/// it.</para>
/// </summary>
public class ChromePartTests
{
    // ── The view-only paths ──────────────────────────────────────────────

    /// <summary>Every path that rebuilds the view and keeps the chrome: the selection moves and
    /// cursors of History, Branches, Tags, Files and the Commit file list, the search boxes and
    /// the find bar. Each rebuilds the window, builds no chrome, and leaves the chrome exactly as
    /// a full build would make it. A character in the composer's fields builds no window at
    /// all, nor does a key in the Files tree or the Commit file list that moves nothing, nor a
    /// plain step of History's, Branches' or Tags' list that moves only what the list draws.</summary>
    [Fact]
    public void ViewOnlyMoves_RebuildTheView_AndKeepTheChromeAFullBuildWouldMake()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            void ViewOnly(string name, Action act)
            {
                AssertChromeIsAFullBuild(fx, "before " + name);
                int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
                act();
                s.PumpFrames(3);
                Assert.True(fx.App.Builds > builds, $"{name} did not rebuild the window");
                Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome ({fx.App.ChromeBuilds - chrome} part builds)");
                AssertChromeIsAFullBuild(fx, "after " + name);
            }
            // A key that moves nothing, or only what a list draws itself, builds nothing, and leaves
            // the chrome as it was.
            void NoBuild(string name, Action act)
            {
                Settle(fx);   // what the key before opened has landed
                int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
                act();
                s.PumpFrames(3);
                Assert.True(fx.App.Builds == builds, $"{name} built the window");
                Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome");
                AssertChromeIsAFullBuild(fx, "after " + name);
            }
            void Key(KeyCode k, KeyModifiers m = KeyModifiers.None) => s.Window.PressKey(k, m);

            // History. A plain step with the caret on the one commit selected is the list's to draw;
            // a wider selection, or a caret off it, is the rows' and builds.
            NoBuild("History Down", () => Key(KeyCode.Down));
            NoBuild("History Up", () => Key(KeyCode.Up));
            ViewOnly("History Shift+Down", () => Key(KeyCode.Down, KeyModifiers.Shift));
            ViewOnly("History Ctrl+Down", () => Key(KeyCode.Down, KeyModifiers.Ctrl));
            ViewOnly("History End", () => Key(KeyCode.End));
            NoBuild("History Home", () => Key(KeyCode.Home));
            Focus(fx, "history-search");
            ViewOnly("History search typing", () => s.Window.TypeText("ch"));
            Unfocus(fx);

            // Branches. A plain step moves the caret and the pick together, also the first step,
            // which picks a branch where none was: the list's tint takes the pick's colour.
            Switch(fx, KeyCode.Digit5);
            NoBuild("Branches Down", () => Key(KeyCode.Down));
            NoBuild("Branches Up", () => Key(KeyCode.Up));
            NoBuild("Branches End", () => Key(KeyCode.End));

            // Tags: no row shows the caret.
            Switch(fx, KeyCode.Digit6);
            NoBuild("Tags Down", () => Key(KeyCode.Down));
            NoBuild("Tags Down again", () => Key(KeyCode.Down));
            NoBuild("Tags Up", () => Key(KeyCode.Up));

            // Files: the cursor opens each file it lands on (the browsed commit's tree is files
            // only). A key past the top moves nothing and builds nothing.
            Switch(fx, KeyCode.Digit7);
            Key(KeyCode.End); s.PumpFrames(3);
            ViewOnly("Files Up", () => Key(KeyCode.Up));
            ViewOnly("Files Up again", () => Key(KeyCode.Up));
            ViewOnly("Files Home", () => Key(KeyCode.Home));
            NoBuild("Files Up past the top", () => Key(KeyCode.Up));

            // Commit: the file list's cursor (the commit's one file: Down moves nothing), the next
            // commit, and the find bar.
            Switch(fx, KeyCode.Digit2);
            Key(KeyCode.Home); s.PumpFrames(3);
            Switch(fx, KeyCode.Digit3);
            NoBuild("Commit file Down", () => Key(KeyCode.Down));
            NoBuild("Commit file Down again", () => Key(KeyCode.Down));
            ViewOnly("Commit next commit", () => Key(KeyCode.Down, KeyModifiers.Ctrl));
            ViewOnly("Commit previous commit", () => Key(KeyCode.Up, KeyModifiers.Ctrl));
            ViewOnly("Commit find bar opens", () => Key(KeyCode.F, KeyModifiers.Ctrl));
            ViewOnly("Commit find typing", () => s.Window.TypeText("change"));
            Key(KeyCode.Escape); s.PumpFrames(3);
            Unfocus(fx);

            // Changes: the composer's two fields.
            Switch(fx, KeyCode.Digit4);
            foreach (var (field, text) in new[] { ("composer-summary", "Fix"), ("composer-description", "Body") })
            {
                Focus(fx, field);
                int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
                s.Window.TypeText(text);
                s.PumpFrames(3);
                Assert.Equal(builds, fx.App.Builds);
                Assert.Equal(chrome, fx.App.ChromeBuilds);
                AssertChromeIsAFullBuild(fx, "after typing in " + field);
            }
        });
    }

    /// <summary>A character in a prompt's fields or the rebase reword builds nothing: the field shows
    /// what was typed, and only the confirm, the validator and Save read it. Each one built the
    /// whole window, chrome too (plan 17 round 10: 194 KB a character over Changes). What they read
    /// is what was typed.</summary>
    [Fact]
    public void APromptOrRewordCharacter_BuildsNothing_AndWhatReadsTheFieldReadsWhatWasTyped()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            void BuildsNothing(string what, Action keys)
            {
                // The toast of the step before (the branch made, the name refused) builds the view
                // when it goes, two seconds of frames after it came: that is not the characters'.
                s.PumpUntil(() => !Get<HultUI.Core.Builders.ToastHost>(fx.App, "_toasts").IsShowing, Wait);
                int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
                keys();
                s.PumpFrames(3);
                Assert.True(fx.App.Builds == builds, $"{what}: {fx.App.Builds - builds} builds");
                Assert.True(fx.App.ChromeBuilds == chrome, $"{what}: {fx.App.ChromeBuilds - chrome} chrome builds");
            }
            TextInputElement Field() => Assert.IsType<TextInputElement>(s.Window.Window.FocusedElement);

            // The new-branch prompt: the confirm creates the branch the field holds, and checks it out.
            Invoke(fx.App, "PromptNewBranch");
            s.PumpFrames(4);
            BuildsNothing("the prompt", () =>
            {
                s.Window.TypeText("topic/typex");
                s.Window.PressKey(KeyCode.Backspace);
                s.Window.TypeText("d");
            });
            var name = Field().Text;
            Assert.Contains("topic/typed", name);
            s.Window.PressKey(KeyCode.Enter);
            s.PumpUntil(() => fx.A.Git("rev-parse", "--abbrev-ref", "HEAD").Stdout.Trim() == name, Wait);
            Settle(fx);
            AssertChromeIsAFullBuild(fx, "after the branch the prompt made");

            // The new-worktree prompt's second field: the validator reads the branch typed there and
            // keeps the prompt open.
            Invoke(fx.App, "PromptNewWorktree");
            s.PumpFrames(4);
            var second = Descendants(Root(s)).First(e => e.Key == "dialog-input-2");
            second.Focus();
            s.PumpFrames(2);
            BuildsNothing("the second field", () => s.Window.TypeText("a..b"));
            s.Window.PressKey(KeyCode.Enter);
            s.PumpFrames(3);
            Assert.NotNull(typeof(JunctionApp).GetField("_dialog", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App));
            Assert.Contains("..", Get<HultUI.Core.Builders.ToastHost>(fx.App, "_toasts").Message ?? "");
            s.Window.PressKey(KeyCode.Escape);
            s.PumpFrames(3);
            Settle(fx);

            // The rebase reword: Save keeps the message typed.
            Switch(fx, KeyCode.Digit2);
            var commits = (System.Collections.IList)Get<object>(Get<object>(Get<object>(fx.App, "_history"), "Value"), "Commits");
            Invoke(fx.App, "OpenRebase", commits[2]!);
            s.PumpUntil(() => Get<object?>(fx.App, "_rebase") is not null, Wait);
            s.PumpFrames(3);
            var rows = (System.Collections.IList)Get<object>(Get<object>(fx.App, "_rebase"), "Rows");
            Invoke(fx.App, "OpenRewordRow", rows[0]!);
            s.PumpFrames(4);
            var area = Assert.IsType<TextAreaElement>(s.Window.Window.FocusedElement);
            BuildsNothing("the reword", () => s.Window.TypeText(" reworded"));
            var message = area.Text;
            Assert.Contains("reworded", message);
            Invoke(fx.App, "SaveReword");
            s.PumpFrames(3);
            Assert.Equal(message, Get<string>(rows[0]!, "Reword"));
            Assert.True(HasText(Root(s), message), "the rebase card shows the message typed");
            AssertChromeIsAFullBuild(fx, "after the reword");
        });
    }

    /// <summary>A character in the add-repository folder field and the merge requests' filter
    /// builds the view, for the hint, the button and the rows kept, and not the chrome, which shows
    /// nothing of either (118.6 KB a character); nor does the folder check that lands.</summary>
    [Fact]
    public void AFolderOrFilterCharacter_BuildsTheViewAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            Invoke(fx.App, "OpenAddRepo");
            s.PumpFrames(4);
            Assert.IsType<TextInputElement>(s.Window.Window.FocusedElement);
            int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
            s.Window.TypeText("no-such-folder");
            s.PumpUntil(() => HasText(Root(s), "Folder not found"), Wait);
            Assert.True(fx.App.Builds > builds, "the hint needs a build");
            Assert.Equal(chrome, fx.App.ChromeBuilds);
            Assert.DoesNotContain(Descendants(Root(s)), e => e.Key == "modal-primary-on");

            foreach (var _ in "no-such-folder") s.Window.PressKey(KeyCode.Backspace);
            s.Window.TypeText(fx.B.Path);
            s.PumpUntil(() => HasText(Root(s), "Git repository found"), Wait);
            Assert.Contains(Descendants(Root(s)), e => e.Key == "modal-primary-on");
            Assert.Equal(chrome, fx.App.ChromeBuilds);
            AssertChromeIsAFullBuild(fx, "after the folder field");
        });

        HostedOnGitLab(new HostedAnswers(), (repo, session, app) =>
        {
            typeof(JunctionApp).GetMethod("OpenMergeRequests", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, [null]);
            session.PumpFrames(4);
            (typeof(JunctionApp).GetField("_mrSearchRef", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)
                as HultUI.Core.Reactivity.Ref<TextInputElement>)!.Current!.Focus();
            session.PumpFrames(2);
            var before = (Sig(Part(session, "titlebar")), Sig(Part(session, "toolbar")), Sig(Part(session, "sidebar-expanded")));
            int builds = app.Builds, chrome = app.ChromeBuilds;
            session.Window.TypeText("ab");
            session.PumpFrames(3);
            Assert.True(app.Builds - builds >= 2, $"{app.Builds - builds} builds for two characters");
            Assert.Equal(chrome, app.ChromeBuilds);
            Assert.True(Descendants(Root(session)).OfType<TextElement>().Any(t => t.Content.StartsWith("Nothing matches \"ab\"", StringComparison.Ordinal)),
                "the list says what it filtered by");
            FullRebuild(app);
            session.PumpFrames(3);
            Assert.Equal(before, (Sig(Part(session, "titlebar")), Sig(Part(session, "toolbar")), Sig(Part(session, "sidebar-expanded"))));
        });
    }

    /// <summary>A toast that comes builds everything, as the change it reports may be the chrome's;
    /// one that goes builds the view, where the toast was, and not the chrome (plan 17 round 10:
    /// a toast over Changes 366 → 227 KB, flash to gone).</summary>
    [Fact]
    public void AToastGoing_BuildsTheViewAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            bool Shown() => Descendants(Root(s)).Any(e => e.Key == "toast");
            int chrome = fx.App.ChromeBuilds;
            Invoke(fx.App, "Flash", "Copied 1a2b3c4", null!);
            s.PumpFrames(2);
            Assert.True(Shown());
            Assert.True(fx.App.ChromeBuilds >= chrome + 3, $"{fx.App.ChromeBuilds - chrome} part builds for a toast that came");

            int builds = fx.App.Builds;
            chrome = fx.App.ChromeBuilds;
            s.PumpFrame(TimeSpan.FromSeconds(1.8));      // the hold ran out; fading
            s.PumpFrame(TimeSpan.FromMilliseconds(300));  // gone
            s.PumpFrames(2);
            Assert.False(Shown());
            Assert.True(fx.App.Builds > builds, "the toast went without a build");
            Assert.Equal(chrome, fx.App.ChromeBuilds);
            AssertChromeIsAFullBuild(fx, "after the toast");
        });
    }

    /// <summary>Clicks and keys that change only the view build it and no chrome part: a line or a
    /// hunk picked for staging and the picks cleared, a prompt opened and closed without confirming
    /// (Escape, Cancel, a click beside it), a popover closed with Escape, the search key of History,
    /// Branches, Tags, Files and the merge requests, the merge requests' filter cleared with Escape,
    /// and a folder closed and opened in Files and in a commit's files.
    /// Each built the title bar, the toolbar and the sidebar too (plan 17 round 10: 118.6 KB a
    /// click). A prompt confirmed still builds the chrome, as what it did may be the chrome's: here
    /// a branch made and checked out, which the title bar shows.</summary>
    [Fact]
    public void ViewOnlyClicks_BuildTheViewAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            void ViewOnly(string name, Func<Action> act)
            {
                // A second click this soon would be a double-click: let the clock run past it.
                s.PumpFrame(TimeSpan.FromSeconds(1));
                s.PumpFrames(2);
                var run = act();
                int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
                run();
                s.PumpFrames(3);
                Assert.True(fx.App.Builds > builds, $"{name} did not rebuild the window");
                Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome ({fx.App.ChromeBuilds - chrome} part builds)");
                AssertChromeIsAFullBuild(fx, "after " + name);
            }
            Action Click(Element e) => () => s.Window.Click(e);
            Action Key(KeyCode k) => () => s.Window.PressKey(k);

            // Changes: a line of the diff and its hunk picked for staging, and the picks cleared.
            // The watcher reports the write 300 ms later and the window rebuilds, chrome and all:
            // that has to land before anything is counted.
            int gen = DataGen(fx.App, fx.A.Path);
            fx.A.Write("three.txt", "three\nfour\nfive\n");
            s.PumpUntil(() => DataGen(fx.App, fx.A.Path) > gen, Wait);
            Switch(fx, KeyCode.Digit4);
            s.PumpUntil(() => DiffRow(fx, "four") is not null, Wait);
            Settle(fx);
            ViewOnly("a line picked", () => Click(DiffRow(fx, "four")!));
            Assert.Single(Get<HashSet<Junction.Git.GitDiffLine>>(fx.App, "_stageSel"));
            ViewOnly("the line let go", () => Click(DiffRow(fx, "four")!));
            ViewOnly("the hunk picked", () => Click(DiffRow(fx, "@@")!));
            Assert.Equal(2, Get<HashSet<Junction.Git.GitDiffLine>>(fx.App, "_stageSel").Count);
            ViewOnly("the hunk let go", () => Click(DiffRow(fx, "@@")!));
            ViewOnly("a line picked again", () => Click(DiffRow(fx, "five")!));
            ViewOnly("Clear", () => Click(ButtonWith(fx, "Clear")));
            Assert.Empty(Get<HashSet<Junction.Git.GitDiffLine>>(fx.App, "_stageSel"));

            // A prompt opened and closed without confirming, three ways.
            bool Open() => Get<object?>(fx.App, "_dialog") is not null;
            ViewOnly("a prompt opens", () => () => Invoke(fx.App, "PromptNewBranch"));
            Assert.True(Open());
            ViewOnly("Escape closes it", () => Key(KeyCode.Escape));
            Assert.False(Open());
            ViewOnly("a prompt opens again", () => () => Invoke(fx.App, "PromptNewBranch"));
            ViewOnly("Cancel closes it", () => Click(ButtonWith(fx, "Cancel")));
            Assert.False(Open());
            ViewOnly("a tag prompt opens", () => () => Invoke(fx.App, "PromptNewTag"));
            ViewOnly("a click beside it closes it", () => () => s.Window.Click(6, 890));
            Assert.False(Open());

            // A popover from the toolbar (opening it builds the chrome: the menu is the toolbar's),
            // closed with Escape.
            s.PumpFrame(TimeSpan.FromSeconds(1));
            s.Window.Click(Descendants(Part(fx, "toolbar")).First(e => e.AccessibleName == "Stash"));
            s.PumpFrames(3);
            Assert.NotNull(Get<object?>(fx.App, "_popover"));
            ViewOnly("Escape closes the popover", () => Key(KeyCode.Escape));
            Assert.Null(Get<object?>(fx.App, "_popover"));

            // The search keys.
            foreach (var view in new[] { KeyCode.Digit2, KeyCode.Digit5, KeyCode.Digit6, KeyCode.Digit7 })
            {
                Switch(fx, view);
                ViewOnly($"/ in {fx.App.View}", () => Key(KeyCode.Slash));
                Assert.IsType<TextInputElement>(s.Window.Window.FocusedElement);
                Unfocus(fx);
            }

            // A folder closed and opened: in Files, and in the Commit tab's file list, on the newest
            // commit (the one with a folder).
            // Selected outright: the fixture's commits share a second, and the branches and tags on
            // the one before put that one first in History about half the time.
            Invoke(fx.App, "SetCommitSelection", fx.A.Head);
            Invoke(fx.App, "Rerender");
            s.PumpFrames(3);
            Switch(fx, KeyCode.Digit7);
            s.PumpUntil(() => TryFolder(fx, "src") is not null, Wait);
            bool SrcFilesShown() => Descendants(Root(s)).Any(e => e.Key is string k && k.StartsWith("f:src/", StringComparison.Ordinal));
            if (!SrcFilesShown()) { s.Window.Click(Folder(fx, "src")); s.PumpFrames(3); }
            Assert.True(SrcFilesShown());
            ViewOnly("a folder closes in Files", () => Click(Folder(fx, "src")));
            Assert.False(SrcFilesShown());
            ViewOnly("it opens again", () => Click(Folder(fx, "src")));
            Assert.True(SrcFilesShown());
            Switch(fx, KeyCode.Digit3);
            ViewOnly("a folder closes in the commit's files", () => Click(Folder(fx, "src")));
            ViewOnly("it opens again", () => Click(Folder(fx, "src")));

            // A prompt confirmed: the branch it made is checked out, and the title bar says so.
            Switch(fx, KeyCode.Digit4);
            int chrome = fx.App.ChromeBuilds;
            Invoke(fx.App, "PromptNewBranch");
            s.PumpFrames(3);
            s.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
            s.Window.TypeText("walked");
            s.Window.PressKey(KeyCode.Enter);
            s.PumpUntil(() => HasText(Part(fx, "titlebar"), "walked"), Wait);
            Assert.True(fx.App.ChromeBuilds > chrome, "the confirmed prompt built no chrome");
            Settle(fx);
            AssertChromeIsAFullBuild(fx, "after the confirmed prompt");
        });

        // The merge requests: Escape clearing the filter, and the key that focuses it.
        HostedOnGitLab(new HostedAnswers(), (repo, session, app) =>
        {
            typeof(JunctionApp).GetMethod("OpenMergeRequests", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, [null]);
            session.PumpFrames(4);
            var field = (typeof(JunctionApp).GetField("_mrSearchRef", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)
                as HultUI.Core.Reactivity.Ref<TextInputElement>)!.Current!;
            field.Focus();
            session.PumpFrames(2);
            session.Window.TypeText("ab");
            session.PumpFrames(3);
            void ViewOnly(string name, Action act)
            {
                int builds = app.Builds, chrome = app.ChromeBuilds;
                act();
                session.PumpFrames(3);
                Assert.True(app.Builds > builds, $"{name} did not rebuild the window");
                Assert.True(app.ChromeBuilds == chrome, $"{name} built the chrome ({app.ChromeBuilds - chrome} part builds)");
            }
            ViewOnly("Escape clearing the filter", () => session.Window.PressKey(KeyCode.Escape));
            Assert.Equal("", field.Text);
            Assert.Equal("", Get<string>(app, "_mrQuery"));
            session.Window.Window.ClearFocus();
            session.PumpFrames(2);
            ViewOnly("/ in the merge requests", () => session.Window.PressKey(KeyCode.Slash));
            Assert.Equal("mr-search", session.Window.Window.FocusedElement?.AutomationId);
            var kept = (Sig(Part(session, "titlebar")), Sig(Part(session, "toolbar")), Sig(Part(session, "sidebar-expanded")));
            FullRebuild(app);
            session.PumpFrames(3);
            Assert.Equal(kept, (Sig(Part(session, "titlebar")), Sig(Part(session, "toolbar")), Sig(Part(session, "sidebar-expanded"))));
        });
    }

    /// <summary>A History selection made by the pointer or Ctrl+Space builds the view and no chrome
    /// part, as the arrows do: a row clicked, Ctrl+clicked, Shift+clicked and right-clicked, and the
    /// focused commit toggled. Each built the title bar, the toolbar and the sidebar too, 10 part
    /// builds (plan 17 round 21: a click 165 → 55 KB, Ctrl+Space 297 → 186). The selection is
    /// what each one makes it, and the window is what a full build draws.</summary>
    [Fact]
    public void AHistorySelectionByThePointer_BuildsTheViewAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            var selected = Get<HashSet<string>>(fx.App, "_selectedCommitHashes");
            string Hash(string subject) => fx.A.Git("log", "--format=%H", "-1", "--fixed-strings", "--grep", subject).Stdout.Trim();
            void Row(string subject, KeyModifiers mods = KeyModifiers.None, MouseButton button = MouseButton.Left)
            {
                var list = Get<Element>(Get<object>(fx.App, "_commitListRef"), "Current");
                var text = Descendants(list).OfType<TextElement>().First(t => t.Content == subject);
                s.Window.Click(text, button, mods);
            }

            SelectionViewOnly(fx, "a row clicked", () => Row("change 1"));
            Assert.Equal([Hash("change 1")], selected);
            SelectionViewOnly(fx, "a row Ctrl+clicked", () => Row("change 2", KeyModifiers.Ctrl));
            Assert.Equal(new[] { Hash("change 1"), Hash("change 2") }.Order(), selected.Order());
            // The anchor, change 2, down to change 0. (The fixture's commits share a second, so only
            // the neighbours of the newest may trade places in the list: the range is these three.)
            SelectionViewOnly(fx, "a row Shift+clicked", () => Row("change 0", KeyModifiers.Shift));
            Assert.Equal(new[] { Hash("change 0"), Hash("change 1"), Hash("change 2") }.Order(), selected.Order());
            SelectionViewOnly(fx, "Ctrl+Space", () => s.Window.PressKey(KeyCode.Space, KeyModifiers.Ctrl));
            Assert.Equal(new[] { Hash("change 1"), Hash("change 2") }.Order(), selected.Order());   // the focused one let go
            SelectionViewOnly(fx, "a row clicked into one", () => Row("change 3"));
            Assert.Equal([Hash("change 3")], selected);
            SelectionViewOnly(fx, "a row right-clicked", () => Row("change 1", button: MouseButton.Right));
            Assert.Equal([Hash("change 1")], selected);
            s.Window.PressKey(KeyCode.Escape);   // the row's menu
            s.PumpFrames(3);
        });
    }

    /// <summary>A Branches selection by the pointer, Ctrl+Space or a tree key, a folder opened or closed
    /// and a row activated by assistive tech build the view once and no chrome part: the chrome shows
    /// no selection, compare or folder. Each built the title bar, the toolbar and the sidebar too, and
    /// a folder's click or key the view twice (plan 17 round 21: a click 251 → 141 KB, Right/Left
    /// 149 → 39, a folder's click 398 → 249).</summary>
    [Fact]
    public void ABranchesSelectionOrFolder_BuildsTheViewOnceAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            fx.A.Git("branch", "feature/one");
            fx.A.Git("branch", "feature/two");
            Switch(fx, KeyCode.Digit5);
            s.PumpUntil(() => TryRefRow(fx, "branchdir:feature") is not null, Wait);
            Settle(fx);
            var picked = Get<HashSet<string>>(fx.App, "_selectedBranches");
            bool Shown(string name) => TryRefRow(fx, name) is not null;

            SelectionViewOnly(fx, "a row clicked", () => ClickRow(fx, RefRow(fx, "alpha")), once: true);
            Assert.Equal(["alpha"], picked.Select(Short));
            SelectionViewOnly(fx, "a row Ctrl+clicked", () => ClickRow(fx, RefRow(fx, "beta"), KeyModifiers.Ctrl), once: true);
            Assert.Equal(["alpha", "beta"], picked.Select(Short).Order());
            Assert.NotNull(Get<object?>(fx.App, "_branchCompare"));
            SelectionViewOnly(fx, "Ctrl+Space", () => s.Window.PressKey(KeyCode.Space, KeyModifiers.Ctrl), once: true);
            Assert.Equal(["alpha"], picked.Select(Short));

            Assert.True(Shown("feature/one"));
            SelectionViewOnly(fx, "a folder clicked shut", () => ClickRow(fx, RefRow(fx, "branchdir:feature")), once: true);
            Assert.False(Shown("feature/one"));
            SelectionViewOnly(fx, "Right opening it", () => s.Window.PressKey(KeyCode.Right), once: true);
            Assert.True(Shown("feature/one"));
            SelectionViewOnly(fx, "Right into it", () => s.Window.PressKey(KeyCode.Right), once: true);
            Assert.Equal(["feature/one"], picked.Select(Short));
            SelectionViewOnly(fx, "Left out of it", () => s.Window.PressKey(KeyCode.Left), once: true);
            SelectionViewOnly(fx, "Left closing it", () => s.Window.PressKey(KeyCode.Left), once: true);
            Assert.False(Shown("feature/one"));

            var list = (HultUI.Core.Accessibility.IAccessibleItemSource)Get<Element>(Get<object>(fx.App, "_branchScrollRef"), "Current");
            int folder = Get<int>(fx.App, "_branchSel");
            SelectionViewOnly(fx, "the folder activated", () => list.ActivateItem(folder), once: true);
            Assert.True(Shown("feature/one"));
            SelectionViewOnly(fx, "a branch activated", () => list.ActivateItem(folder + 2), once: true);
            Assert.Equal(["feature/two"], picked.Select(Short));
        });
    }

    /// <summary>A Tags folder clicked, opened, stepped into and out of and closed builds the view once
    /// and no chrome part (plan 17 round 21: Right/Left 145 → 34 KB).</summary>
    [Fact]
    public void ATagsFolderOrStep_BuildsTheViewOnceAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            fx.A.Git("tag", "rel/a");
            fx.A.Git("tag", "rel/b");
            Switch(fx, KeyCode.Digit6);
            s.PumpUntil(() => TryRefRow(fx, "tagdir:rel") is not null, Wait);
            Settle(fx);
            bool Shown() => TryRefRow(fx, "tag:rel/a") is not null;

            Assert.True(Shown());
            SelectionViewOnly(fx, "a folder clicked shut", () => ClickRow(fx, RefRow(fx, "tagdir:rel")), once: true);
            Assert.False(Shown());
            SelectionViewOnly(fx, "Right opening it", () => s.Window.PressKey(KeyCode.Right), once: true);
            Assert.True(Shown());
            int folder = Get<int>(fx.App, "_tagSel");
            SelectionViewOnly(fx, "Right into it", () => s.Window.PressKey(KeyCode.Right), once: true);
            Assert.Equal(folder + 1, Get<int>(fx.App, "_tagSel"));
            SelectionViewOnly(fx, "Left out of it", () => s.Window.PressKey(KeyCode.Left), once: true);
            Assert.Equal(folder, Get<int>(fx.App, "_tagSel"));
            SelectionViewOnly(fx, "Left closing it", () => s.Window.PressKey(KeyCode.Left), once: true);
            Assert.False(Shown());
        });
    }

    /// <summary>Ctrl+Space in Changes, and a file staged or unstaged by its box, build the view and no
    /// chrome part when nothing the chrome shows moves: the dirty count stays as it was. Each built
    /// the title bar, the toolbar and the sidebar too, a stage twice: for the move, and for the
    /// reload behind it (plan 17 round 22: Ctrl+Space 150 → 35 KB, 10 → 0 part builds; a stage and
    /// an unstage 20 → 0). The reload still asks for the summary and the worktrees at the new
    /// generation, and the window is what a full build draws.</summary>
    [Fact]
    public void ACtrlSpaceOrAStageInChanges_BuildsTheViewAndNoChrome()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            fx.A.Write("three.txt", "three\nfour\n");
            fx.A.Write("new.txt", "new\n");
            Switch(fx, KeyCode.Digit4);
            s.PumpUntil(() => TryRefRow(fx, "u:new.txt") is not null && ChangesBadge(fx) == "2", Wait);
            Settle(fx);
            int Picked() => Get<System.Collections.IEnumerable>(fx.App, "_changeSelection").Cast<object>().Count();

            int picked = Picked();
            SelectionViewOnly(fx, "Ctrl+Space", () => s.Window.PressKey(KeyCode.Space, KeyModifiers.Ctrl), once: true);
            Assert.NotEqual(picked, Picked());
            SelectionViewOnly(fx, "Ctrl+Space again", () => s.Window.PressKey(KeyCode.Space, KeyModifiers.Ctrl), once: true);
            Assert.Equal(picked, Picked());

            StageViewOnly(fx, "a file staged", "u:new.txt");
            Assert.NotNull(TryRefRow(fx, "s:new.txt"));
            StageViewOnly(fx, "a file unstaged", "s:new.txt");
            Assert.NotNull(TryRefRow(fx, "u:new.txt"));
            Assert.Equal("2", ChangesBadge(fx));
        });
    }

    /// <summary>After a stage, an unstage, a discard and a commit every chrome part shows what a
    /// full build makes, and so does the window. A stage or an unstage that moves the dirty count
    /// (the halves of a rename staged into one entry, and apart again) builds the parts that read
    /// the summary as it lands, the Changes tab among them, and not the six tabs that show no count,
    /// which a full build makes again.</summary>
    [Fact]
    public void AfterAStageUnstageDiscardOrCommit_TheChromeIsAFullBuild()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            // A rename on disk: three.txt deleted and renamed.txt untracked, two entries.
            File.Move(System.IO.Path.Combine(fx.A.Path, "three.txt"), System.IO.Path.Combine(fx.A.Path, "renamed.txt"));
            Switch(fx, KeyCode.Digit4);
            s.PumpUntil(() => TryRefRow(fx, "u:renamed.txt") is not null && ChangesBadge(fx) == "2", Wait);
            Settle(fx);

            StageViewOnly(fx, "the new name staged", "u:renamed.txt");
            Assert.Equal("2", ChangesBadge(fx));
            StageMovesTheCount(fx, "the old name staged, a rename", "u:three.txt", "1");
            StageMovesTheCount(fx, "the rename unstaged", "s:renamed.txt", "2");

            // A discard and a commit reload everything, chrome too.
            Invoke(fx.App, "PromptDiscardPaths", (IReadOnlyList<string>)["renamed.txt"]);
            s.PumpFrames(3);
            Assert.NotNull(Get<object?>(fx.App, "_dialog"));
            s.Window.PressKey(KeyCode.Enter);
            s.PumpUntil(() => ChangesBadge(fx) == "1" && TryRefRow(fx, "u:renamed.txt") is null, Wait);
            Assert.False(File.Exists(System.IO.Path.Combine(fx.A.Path, "renamed.txt")));
            Settle(fx);
            AssertChromeIsAFullBuild(fx, "after a discard");
            AssertFrameIsAFullBuild(fx, "after a discard");

            var head = fx.A.Head;
            Focus(fx, "composer-summary");
            s.Window.TypeText("three gone");
            Unfocus(fx);
            Invoke(fx.App, "DoCommit");
            s.PumpUntil(() => fx.A.Head != head && ChangesBadge(fx) is null, Wait);
            Settle(fx);
            AssertChromeIsAFullBuild(fx, "after a commit");
            AssertFrameIsAFullBuild(fx, "after a commit");
        });
    }

    /// <summary>A file staged or unstaged by its box builds the view and no chrome part (the count
    /// it shows has not moved); the chrome and the window are what a full build makes.</summary>
    private static void StageViewOnly(Fixture fx, string name, string row)
    {
        var s = fx.Session;
        s.PumpFrame(TimeSpan.FromSeconds(1));   // past a double-click
        Settle(fx);
        int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
        ClickStageBox(fx, row);
        Settle(fx);
        Assert.True(fx.App.Builds > builds, $"{name} did not rebuild the window");
        Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome ({fx.App.ChromeBuilds - chrome} part builds)");
        AssertChromeIsAFullBuild(fx, "after " + name);
        Settle(fx);
        AssertFrameIsAFullBuild(fx, "after " + name);
    }

    /// <summary>A file staged or unstaged by its box moves the dirty count to <paramref name="badge"/>:
    /// the Changes tab builds for it, through the summary it reads, and the six tabs that show no
    /// count do not. The chrome and the window are what a full build makes.</summary>
    private static void StageMovesTheCount(Fixture fx, string name, string row, string badge)
    {
        var s = fx.Session;
        s.PumpFrame(TimeSpan.FromSeconds(1));
        Settle(fx);
        int[] TabBuilds() => Get<HultUI.Core.Components.Part?[]>(fx.App, "_viewTabParts").Select(p => p?.Builds ?? 0).ToArray();
        const int changes = 3;   // the tabs: Overview, History, Commit, Changes, Branches, Tags, Files
        var before = TabBuilds();
        Assert.NotEqual(badge, ChangesBadge(fx));
        ClickStageBox(fx, row);
        s.PumpUntil(() => ChangesBadge(fx) == badge, Wait);
        Settle(fx);
        var after = TabBuilds();
        Assert.True(after[changes] > before[changes], $"{name}: the Changes tab did not build for its count");
        for (int i = 0; i < after.Length; i++)
            if (i != changes)
                Assert.True(after[i] == before[i], $"{name} built tab {i}, which shows no count ({after[i] - before[i]} builds)");
        AssertChromeIsAFullBuild(fx, "after " + name);
        Settle(fx);
        AssertFrameIsAFullBuild(fx, "after " + name);
    }

    /// <summary>Clicks the staging box of a Changes row and waits for what it set off to land: git's
    /// answer, and the reload behind it (the working tree, the summary and the worktrees at the new
    /// generation).</summary>
    private static void ClickStageBox(Fixture fx, string row)
    {
        var a = fx.A.Path;
        int gen = DataGen(fx.App, a);
        var box = Descendants(RefRow(fx, row)).First(e => e.TooltipText is "Stage" or "Unstage");
        fx.Session.Window.Click(box);
        fx.Session.PumpUntil(() => DataGen(fx.App, a) > gen
            && Get<System.Collections.ICollection>(fx.App, "_pendingStage").Count == 0
            && LoadedKey(fx.App, "_changesLoaders", a) is { } k && k.StartsWith($"{a}|{DataGen(fx.App, a)}|", StringComparison.Ordinal)
            && LoadedKey(fx.App, "_summaryLoaders", a) == $"{a}#{DataGen(fx.App, a)}"
            && LoadedKey(fx.App, "_worktreeLoaders", a) == $"{a}|{DataGen(fx.App, a)}", Wait);
    }

    /// <summary>A plain step in History with the caret on the one commit selected builds nothing: the
    /// list moves its selected index, whose tint and "Details" it draws itself, and the selection
    /// moves with it. Each step built the view (plan 17 round 21: 13.9 → 0.5 KB a key). With nothing
    /// focused a step still builds, whose after-hook gives the list the focus.</summary>
    [Fact]
    public void AHistoryStep_BuildsNothing_AndShowsAndTellsWhatABuildDid()
    {
        Hosted(fx =>
        {
            var list = Get<VirtualListElement<Git.GitCommit>>(Get<object>(fx.App, "_commitListRef"), "Current");
            var selected = Get<HashSet<string>>(fx.App, "_selectedCommitHashes");
            int last = list.Items.Count - 1;
            StepsBuildNothing(fx, list, [(KeyCode.Down, 1), (KeyCode.Down, 2), (KeyCode.Up, 1), (KeyCode.End, last), (KeyCode.Home, 0)], at =>
            {
                Assert.Equal(list.Items[at].Hash, Get<string>(fx.App, "_selectedCommitHash"));
                Assert.Equal([list.Items[at].Hash], selected);
            });

            fx.Session.Window.Window.ClearFocus();
            Settle(fx);
            int builds = fx.App.Builds;
            fx.Session.Window.PressKey(KeyCode.Down);
            fx.Session.PumpFrames(3);
            Assert.Equal(builds + 1, fx.App.Builds);
            Assert.Same(list, fx.Session.Window.Window.FocusedElement);
            Assert.Equal(1, list.SelectedIndex);
        });
    }

    /// <summary>A step in Branches from the branch picked under the caret onto another builds nothing:
    /// the pick moves with the caret, and the list draws its tint (plan 17 round 21: four Downs over
    /// a fixture's folders and branches, one of them between two branches, 45.9 → 36.3 KB a key).
    /// The first step, which picks where nothing was, builds nothing either (round 22): the list's
    /// tint takes the pick's colour.</summary>
    [Fact]
    public void ABranchesStepBetweenBranches_BuildsNothing_AndShowsAndTellsWhatABuildDid()
    {
        Hosted(fx =>
        {
            Switch(fx, KeyCode.Digit5);
            var list = Get<VirtualListElement<JunctionApp.BranchRowItem>>(Get<object>(fx.App, "_branchScrollRef"), "Current");
            var picked = Get<HashSet<string>>(fx.App, "_selectedBranches");
            Assert.Empty(picked);
            int last = list.Items.Count - 1;
            StepsBuildNothing(fx, list, [(KeyCode.Down, 1), (KeyCode.Down, 2), (KeyCode.Up, 1), (KeyCode.End, last), (KeyCode.Home, 0)], at =>
            {
                Assert.Equal(at, Get<int>(fx.App, "_branchSel"));
                Assert.Equal([list.Items[at].Node.Item.FullName], picked);
                Assert.Null(Get<object?>(fx.App, "_branchCompare"));
                Assert.Equal(list.Items[at].Node.Item.Hash, Get<string>(fx.App, "_selectedCommitHash"));
            });
        });
    }

    /// <summary>
    /// Plain steps over folder rows build nothing (plan 17 round 22: a clone whose 243 remote branches
    /// sit in folders, 20 Downs from the top of its table 40.8 → 1.9 KB a key, 20 builds → 0): onto a
    /// folder, off one onto a branch, past the end on a folder, and Up back across them. A folder holds
    /// no pick, so the branch the caret left for it keeps the pick and draws its tint, and a step from
    /// the folder onto a branch moves the pick there and clears the old pick's tint. Each step shows and
    /// tells what a build did: the window, the reader's tree and focus, the keyboard focus, the pick
    /// and the commit the Commit tab opens on (the pick's tip).
    /// </summary>
    [Fact]
    public void ABranchesStepOverFolders_BuildsNothing_AndShowsAndTellsWhatABuildDid()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            fx.A.Git("branch", "feature/one");
            fx.A.Git("branch", "feature/two");
            // Remote-tracking branches in folders, as a clone has them, each at a commit of its own.
            fx.A.Git("update-ref", "refs/remotes/origin/main", "HEAD");
            fx.A.Git("update-ref", "refs/remotes/origin/topic/a", "HEAD~1");
            fx.A.Git("update-ref", "refs/remotes/origin/topic/b", "HEAD~2");
            Switch(fx, KeyCode.Digit5);
            s.PumpUntil(() => TryRefRow(fx, "branchdir:feature") is not null && TryRefRow(fx, "branchdir:origin/topic") is not null, Wait);
            Settle(fx);
            var list = Get<VirtualListElement<JunctionApp.BranchRowItem>>(Get<object>(fx.App, "_branchScrollRef"), "Current");
            var picked = Get<HashSet<string>>(fx.App, "_selectedBranches");
            int last = list.Items.Count - 1;
            Assert.True(list.Items.Count(r => r.Node.IsFolder) >= 3, "the fixture has its folders");
            Assert.True(list.Layout.AbsoluteContentBox.Height > list.Items.Count * 44f, "every row is on screen");

            string? pick = null;   // the pick as the walk has left it
            void Moved(int at)
            {
                var node = list.Items[at].Node;
                if (!node.IsFolder) pick = node.Item.FullName;
                Assert.Equal(at, Get<int>(fx.App, "_branchSel"));
                Assert.Equal(pick is null ? [] : [pick], picked);
                Assert.Null(Get<object?>(fx.App, "_branchCompare"));
                Assert.Same(list, s.Window.Window.FocusedElement);
                // The tint under the caret is the list's, in the pick's colour on the pick; a row draws
                // the pick's tint itself only away from the caret, and no other row draws one.
                Assert.Equal(new RowHighlight(node.IsFolder ? Nocturne.Neutral900 : Nocturne.Accent900,
                    new HultUI.Core.Primitives.CornerRadius(Nocturne.RadiusRow)), list.SelectionHighlight);
                for (int i = 0; i < list.Items.Count; i++)
                {
                    var n = list.Items[i].Node;
                    if (n.IsFolder) continue;
                    var row = list.Children.Skip(1).OfType<BoxElement>().Single(r => r.Key is { } k
                        && (k == n.Item.Name || k.StartsWith(n.Item.Name + "#", StringComparison.Ordinal)));
                    bool tinted = n.Item.FullName == pick && i != at;
                    Assert.True(row.BackgroundColor == (tinted ? Nocturne.Accent900 : HultUI.Core.Primitives.Color.Transparent),
                        $"{n.Item.Name}'s row {(tinted ? "lost" : "kept")} the pick's tint with the caret on {at}");
                }
                if (pick is { } p)
                    Assert.Equal(list.Items.First(r => !r.Node.IsFolder && r.Node.Item.FullName == p).Node.Item.Hash,
                        Get<string>(fx.App, "_selectedCommitHash"));
            }
            void PastTheEnd(KeyCode key)
            {
                Settle(fx);
                int at = list.SelectedIndex, builds = fx.App.Builds, made = fx.App.BranchRowsMade;
                s.Window.PressKey(key);
                s.PumpFrames(3);
                Assert.True(fx.App.Builds == builds, $"{key} past the end built the window");
                Assert.Equal(at, list.SelectedIndex);
                Assert.Equal(made, fx.App.BranchRowsMade);
                Moved(at);
                AssertFrameIsAFullBuild(fx, $"after {key} past the end", list);
            }

            StepsBuildNothing(fx, list, [.. Enumerable.Range(1, last).Select(i => (KeyCode.Down, i))], Moved);
            PastTheEnd(KeyCode.Down);
            StepsBuildNothing(fx, list, [.. Enumerable.Range(0, last).Reverse().Select(i => (KeyCode.Up, i))], Moved);
            PastTheEnd(KeyCode.Up);

            // Past the end on a folder, as on a clone's table as it opens: origin closed is the last row.
            int origin = Enumerable.Range(0, list.Items.Count).Single(i => list.Items[i].Node is { IsFolder: true, Path: "origin" });
            StepsBuildNothing(fx, list, [.. Enumerable.Range(1, origin).Select(i => (KeyCode.Down, i))], Moved);
            s.Window.PressKey(KeyCode.Left);   // closes it: a build
            s.PumpFrames(3);
            Assert.Equal(origin, list.Items.Count - 1);
            PastTheEnd(KeyCode.Down);
            PastTheEnd(KeyCode.Down);
        });
    }

    /// <summary>A step in Tags builds nothing: no row shows the caret, which the list draws (plan 17
    /// round 21: 34.0 → 0.2 KB a key).</summary>
    [Fact]
    public void ATagsStep_BuildsNothing_AndShowsAndTellsWhatABuildDid()
    {
        Hosted(fx =>
        {
            Switch(fx, KeyCode.Digit6);
            var list = Get<VirtualListElement<HultUI.Core.Builders.TreeNode<Git.GitTag>>>(Get<object>(fx.App, "_tagScrollRef"), "Current");
            int last = list.Items.Count - 1;
            StepsBuildNothing(fx, list, [(KeyCode.Down, 1), (KeyCode.Down, 2), (KeyCode.Up, 1), (KeyCode.End, last), (KeyCode.Home, 0)], at =>
            {
                Assert.Equal(at, Get<int>(fx.App, "_tagSel"));
                Assert.Equal(list.Items[at].Item.Hash, Get<string>(fx.App, "_selectedCommitHash"));
            });
        });
    }

    /// <summary>Each key moves the list's selected index to its row and builds nothing, chrome or view;
    /// <paramref name="moved"/> checks the app's selection went with it. A reader is told what the
    /// build told it, in the key's frame and nothing after: the two rows traded their selected state
    /// and keyboard focus, and the focus went to the new row. The window is what a full build draws,
    /// every row of the list made again.</summary>
    private static void StepsBuildNothing<T>(Fixture fx, VirtualListElement<T> list, (KeyCode Key, int To)[] steps, Action<int> moved)
    {
        var s = fx.Session;
        Settle(fx);
        Assert.Same(list, s.Window.Window.FocusedElement);
        // The reader is UI Automation's: Windows only.
        using var reader = OperatingSystem.IsWindows() ? HeadlessUiaReader.Install(s.Window) : null;
        foreach (var (key, to) in steps)
        {
            string name = $"{fx.App.View} {key} to {to}";
            Settle(fx);
            int from = list.SelectedIndex;
            Assert.NotEqual(from, to);
            if (OperatingSystem.IsWindows()) reader!.Clear();
            int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
            s.Window.PressKey(key);
            s.PumpFrame(TimeSpan.FromMilliseconds(16));
            var inFrame = OperatingSystem.IsWindows() ? reader!.Raised.ToArray() : [];
            for (int i = 0; i < 3; i++) s.PumpFrame(TimeSpan.FromMilliseconds(100));
            Assert.True(fx.App.Builds == builds, $"{name} built the window");
            Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome");
            Assert.Equal(to, list.SelectedIndex);
            moved(to);

            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(inFrame, reader!.Raised.ToArray());
                var rows = reader.Node(list.Id)!.Children;
                ulong old = rows[from].ElementId.Value, now = rows[to].ElementId.Value;
                ulong[] Told(int property) => inFrame
                    .Where(e => e.Kind == HeadlessUiaEventKind.Property && e.Id == property)
                    .Select(e => e.Element?.Value ?? 0).Order().ToArray();
                Assert.Equal(new[] { old, now }.Order(), Told(HeadlessUiaReader.IsSelectedProperty));
                Assert.Equal(new[] { old, now }.Order(), Told(HeadlessUiaReader.HasKeyboardFocusProperty));
                Assert.Equal([now], reader.FocusEvents().Select(e => e?.Value ?? 0));
            }
            // What the reader has and where the keyboard is are what a full build leaves too.
            string? told = OperatingSystem.IsWindows() ? ReaderSig(reader!, list) : null;
            var focused = s.Window.Window.FocusedElement;
            AssertFrameIsAFullBuild(fx, "after " + name, list);
            Assert.Same(focused, s.Window.Window.FocusedElement);
            if (OperatingSystem.IsWindows()) Assert.Equal(told, ReaderSig(reader!, list));
        }
    }

    /// <summary>What a reader has of a list: each item's name, selected state and keyboard focus, and
    /// the element UI Automation's focus is on.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string ReaderSig(HeadlessUiaReader reader, Element list)
    {
        var sb = new StringBuilder();
        foreach (var item in reader.Node(list.Id)!.Children)
            sb.Append(item.Name).Append(" selected=").Append(item.IsSelected).Append(" expanded=").Append(item.Expanded)
                .Append(" focused=").Append(item.IsFocused).Append('\n');
        return sb.Append("focus=").Append(reader.GetFocus()?.Value).ToString();
    }

    /// <summary>The act rebuilds the window (exactly once with <paramref name="once"/>) and builds no
    /// chrome part; the chrome is what a full build makes, and so, once what the act set off has
    /// landed, is every pixel of the window.</summary>
    private static void SelectionViewOnly(Fixture fx, string name, Action act, bool once = false)
    {
        var s = fx.Session;
        // A second click this soon would be a double-click: let the clock run past it.
        s.PumpFrame(TimeSpan.FromSeconds(1));
        Settle(fx);
        int builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
        act();
        s.PumpFrames(3);
        Assert.True(fx.App.Builds > builds, $"{name} did not rebuild the window");
        Assert.True(!once || fx.App.Builds == builds + 1, $"{name}: {fx.App.Builds - builds} builds");
        Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome ({fx.App.ChromeBuilds - chrome} part builds)");
        AssertChromeIsAFullBuild(fx, "after " + name);
        Settle(fx);
        AssertFrameIsAFullBuild(fx, "after " + name);
    }

    /// <summary>Clicks a table row near its left end, in the name's cell (its middle may be a button).</summary>
    private static void ClickRow(Fixture fx, Element row, KeyModifiers mods = KeyModifiers.None)
    {
        var box = row.Layout.AbsoluteBorderBox;
        fx.Session.Window.Click(box.X + 40, box.Y + box.Height / 2, MouseButton.Left, mods);
    }

    /// <summary>A realized row of the Branches or Tags table by its key, with or without its state suffix.</summary>
    private static Element? TryRefRow(Fixture fx, string key) =>
        Descendants(Root(fx.Session)).FirstOrDefault(e => e.Key is string k
            && (k == key || k.StartsWith(key + "#", StringComparison.Ordinal)));

    private static Element RefRow(Fixture fx, string key) =>
        TryRefRow(fx, key) ?? throw new Xunit.Sdk.XunitException($"no row \"{key}\" in {fx.App.View}");

    private static string Short(string fullName) => fullName.StartsWith("refs/heads/", StringComparison.Ordinal) ? fullName[11..] : fullName;

    // ── What the chrome shows ────────────────────────────────────────────

    /// <summary>View: the toolbar's lit tab. A tab switch writes the View signal, which the
    /// toolbar reads itself — no MarkDirty is involved.</summary>
    [Fact]
    public void TheLitTab_FollowsTheView()
    {
        Hosted(fx =>
        {
            Assert.Equal(Nocturne.Accent, Tab(fx, "History").BorderColor);
            Assert.NotEqual(Nocturne.Accent, Tab(fx, "Branches").BorderColor);
            Switch(fx, KeyCode.Digit5);
            Assert.Equal(Nocturne.Accent, Tab(fx, "Branches").BorderColor);
            Assert.NotEqual(Nocturne.Accent, Tab(fx, "History").BorderColor);
            KeyViewOnly(fx);
            Assert.Equal(Nocturne.Accent, Tab(fx, "Branches").BorderColor);
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>Each view tab is a part of its own, lit by a Computed of View: a switch, by its key
    /// or a click on its tab, builds the tab that goes dark and the one that lights up — two part
    /// builds, and no build of the toolbar, whose git actions show nothing of the view (it built
    /// whole on every switch when it read View itself). Wide and compact.</summary>
    [Theory]
    [InlineData(1440)]
    [InlineData(1200)]
    public void AViewSwitch_BuildsTheTwoTabsWhoseLightMoved_AndNoMoreOfTheToolbar(int width)
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            s.Window.SetClientSize(width, 900);
            Settle(fx);
            var toolbar = Get<HultUI.Core.Components.Part>(fx.App, "_toolbarPart");
            int last = Array.IndexOf(TabLabels, "History");
            foreach (bool click in new[] { false, true })
                foreach (int to in new[] { 0, 2, 3, 4, 5, 6, 1 })
                {
                    string how = $"{(click ? "a click on" : "the key of")} {TabLabels[to]} at {width}";
                    if (click) s.PumpFrame(TimeSpan.FromSeconds(1));   // no double-click with the last one
                    var tabs = Get<HultUI.Core.Components.Part?[]>(fx.App, "_viewTabParts");
                    var before = tabs.Select(p => p!.Builds).ToArray();
                    int bar = toolbar.Builds, chrome = fx.App.ChromeBuilds;
                    if (click) s.Window.Click(Tab(fx, TabLabels[to]));
                    else s.Window.PressKey(TabKeys[to]);
                    Settle(fx);
                    Assert.True(toolbar.Builds == bar, $"{how} built the toolbar");
                    var built = Enumerable.Range(0, tabs.Length).Where(i => tabs[i]!.Builds != before[i]).ToArray();
                    Assert.True(built.SequenceEqual(new[] { last, to }.Order()),
                        $"{how} built the tabs [{string.Join(", ", built.Select(i => TabLabels[i]))}], not {TabLabels[last]} and {TabLabels[to]}");
                    Assert.True(fx.App.ChromeBuilds - chrome == 2, $"{how}: {fx.App.ChromeBuilds - chrome} part builds");
                    last = to;
                }
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>After every switch exactly one tab is lit, the view's, and every tab is named as
    /// its texts read ("Changes 4 1": its badge counts the working tree's one change) — by the
    /// tab's own name in the compact chrome, which shows no texts. Kept through view-only keys
    /// and equal to a full build. A tab reading View untracked would keep its light.</summary>
    [Theory]
    [InlineData(1440)]
    [InlineData(1200)]
    public void AfterASwitch_TheViewsTabAloneIsLit_AndEveryTabKeepsItsName(int width)
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            int gen = DataGen(fx.App, fx.A.Path);
            fx.A.Write("three.txt", "three\nfour\n");
            s.PumpUntil(() => DataGen(fx.App, fx.A.Path) > gen && ChangesBadge(fx) == "1", Wait);
            s.Window.SetClientSize(width, 900);
            Settle(fx);
            bool compact = width < 1406;
            foreach (bool click in new[] { false, true })
                foreach (int to in new[] { 0, 2, 3, 4, 5, 6, 1 })
                {
                    string how = $"{(click ? "a click on" : "the key of")} {TabLabels[to]} at {width}";
                    if (click) s.PumpFrame(TimeSpan.FromSeconds(1));
                    if (click) s.Window.Click(Tab(fx, TabLabels[to]));
                    else s.Window.PressKey(TabKeys[to]);
                    Settle(fx);
                    Assert.Equal(Enum.Parse<JunctionView>(TabLabels[to]), fx.App.View);
                    var lit = TabLabels.Where(l => Tab(fx, l).BorderColor == Nocturne.Accent).ToArray();
                    Assert.True(lit.SequenceEqual(new[] { TabLabels[to] }), $"after {how} the lit tabs are [{string.Join(", ", lit)}]");
                    for (int i = 0; i < TabLabels.Length; i++)
                    {
                        string name = $"{TabLabels[i]} {i + 1}{(TabLabels[i] == "Changes" ? " 1" : "")}";
                        var tab = Tab(fx, TabLabels[i]);
                        string read = compact ? tab.AccessibleName ?? ""
                            : string.Join(" ", Descendants(tab).OfType<TextElement>().Select(t => t.Content));
                        Assert.True(read == name, $"after {how} the {TabLabels[i]} tab reads \"{read}\", not \"{name}\"");
                    }
                }
            KeyViewOnly(fx);
            Assert.Equal(Nocturne.Accent, Tab(fx, "History").BorderColor);
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>The tabs are the same elements before and after a switch, a full build and a
    /// crossing of the compact breakpoint: their parts patch them in place, so the tab under the
    /// pointer stays hovered and a reader's node for each tab stays the node it was. The pointer
    /// rests on the tab it clicked, which lit up under it.</summary>
    [Fact]
    public void TheTabs_StayTheSameElements_AndTheOneUnderThePointerStaysHovered()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            Element[] Tabs() => TabLabels.Select(l => (Element)Tab(fx, l)).ToArray();
            void Same(Element[] was, string after)
            {
                var now = Tabs();
                for (int i = 0; i < was.Length; i++)
                    Assert.True(ReferenceEquals(was[i], now[i]), $"the {TabLabels[i]} tab is a new element after {after}");
            }
            var tabs = Tabs();
            var tags = Tab(fx, "Tags");
            var box = tags.Layout.AbsoluteBorderBox;
            s.Window.MoveMouse(box.X + box.Width / 2, box.Y + box.Height / 2);
            s.PumpFrames(2);
            Assert.True(tags.IsHovered);
            s.Window.PressKey(KeyCode.Digit5);
            Settle(fx);
            Same(tabs, "a switch by key");
            Assert.True(tags.IsHovered, "the hovered tab lost its hover in a switch");

            s.PumpFrame(TimeSpan.FromSeconds(1));
            s.Window.Click(tags);
            Settle(fx);
            Same(tabs, "a click on a tab");
            Assert.True(tags.IsHovered && tags.BorderColor == Nocturne.Accent, "the clicked tab is not lit under the pointer");

            FullRebuild(fx.App);
            s.PumpFrames(3);
            Same(tabs, "a full build");
            Assert.True(tags.IsHovered, "the hovered tab lost its hover in a full build");

            s.Window.SetClientSize(1200, 900);
            Settle(fx);
            s.Window.SetClientSize(1440, 900);
            Settle(fx);
            Same(tabs, "the compact chrome and back");
        });
    }

    private static readonly string[] TabLabels = ["Overview", "History", "Commit", "Changes", "Branches", "Tags", "Files"];

    private static readonly KeyCode[] TabKeys =
        [KeyCode.Digit1, KeyCode.Digit2, KeyCode.Digit3, KeyCode.Digit4, KeyCode.Digit5, KeyCode.Digit6, KeyCode.Digit7];

    /// <summary>The active repository: its name in the title bar, its row lit in the sidebar.</summary>
    [Fact]
    public void TheRepositoryOnScreen_FollowsASwitch()
    {
        Hosted(fx =>
        {
            Assert.True(HasText(Part(fx, "titlebar"), Name(fx.A)));
            fx.Session.Window.PressKey(KeyCode.Down, KeyModifiers.Alt);
            fx.Session.PumpUntil(() => HasText(Part(fx, "titlebar"), Name(fx.B)), Wait);
            Assert.False(HasText(Part(fx, "titlebar"), Name(fx.A)));
            Assert.Equal(Nocturne.Accent900, RepoRow(fx, fx.B.Path).BackgroundColor);
            Assert.NotEqual(Nocturne.Accent900, RepoRow(fx, fx.A.Path).BackgroundColor);
            Settle(fx);
            KeyViewOnly(fx);
            Assert.True(HasText(Part(fx, "titlebar"), Name(fx.B)));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>The active workspace: its name in the title bar, its row lit in the sidebar.</summary>
    [Fact]
    public void TheWorkspaceOnScreen_FollowsASwitch()
    {
        Hosted(fx =>
        {
            Assert.True(HasText(Part(fx, "titlebar"), "First"));
            fx.Session.Window.PressKey(KeyCode.Digit2, KeyModifiers.Ctrl);
            fx.Session.PumpUntil(() => HasText(Part(fx, "titlebar"), "Second"), Wait);
            Assert.False(HasText(Part(fx, "titlebar"), "First"));
            Settle(fx);
            KeyViewOnly(fx);
            Assert.True(HasText(Part(fx, "titlebar"), "Second"));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>The repository's summary — its branch in the title bar, its dirty count on the
    /// Changes tab, the dot on its sidebar row — follows the repository on disk, through the
    /// watcher's rebuild and the summary's own loader, with view-only keys in between.</summary>
    [Fact]
    public void TheBranchAndTheDirtyCount_FollowTheRepositoryOnDisk()
    {
        Hosted(fx =>
        {
            Assert.True(HasText(Part(fx, "titlebar"), "main"));
            Assert.False(HasTooltip(Part(fx, "sidebar-expanded"), "Uncommitted changes"));

            fx.A.Write("dirty.txt", "x\n");
            KeyViewOnly(fx);
            fx.Session.PumpUntil(() => ChangesBadge(fx) == "1", Wait);
            fx.Session.PumpUntil(() => HasTooltip(Part(fx, "sidebar-expanded"), "Uncommitted changes"), Wait);

            fx.A.Git("checkout", "-q", "alpha");
            KeyViewOnly(fx);
            fx.Session.PumpUntil(() => HasText(Part(fx, "titlebar"), "alpha"), Wait);
            Settle(fx);
            KeyViewOnly(fx);
            Assert.True(HasText(Part(fx, "titlebar"), "alpha"));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>Another repository's summary is read by the sidebar alone: when it changes on
    /// disk its row's dot comes and goes with nothing on screen but the sidebar asking.</summary>
    [Fact]
    public void AnotherRepositorysRow_FollowsItsSummary()
    {
        Hosted(fx =>
        {
            Assert.False(HasTooltip(RepoRow(fx, fx.B.Path), "Uncommitted changes"));
            fx.B.Write("dirty.txt", "x\n");
            fx.Session.PumpUntil(() => HasTooltip(RepoRow(fx, fx.B.Path), "Uncommitted changes"), Wait);
            Settle(fx);
            KeyViewOnly(fx);
            Assert.True(HasTooltip(RepoRow(fx, fx.B.Path), "Uncommitted changes"));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>A watcher event over a repository that is as it was — an editor saving a file
    /// with nothing git reports changed, git's own index refresh — reloads the repository's data
    /// and builds no chrome: the summary and the worktrees land equal to what is on screen, so the
    /// parts reading them do not hear them. Each such event built the title bar, the sidebar and
    /// the toolbar seven times between them (plan 17 round 12: 578 KB and 10 builds an event on
    /// the UI thread, 274 KB and 2 builds then). A ref moving builds the view, whose loads key on
    /// the refs; an event in the working tree builds no History (round 13: 20.5 → 2.7 KB, 1 → 0
    /// builds and frames).</summary>
    [Fact]
    public void AWatcherEventOverAnUnchangedRepository_BuildsNoChrome_AndTheViewForARefMoving()
    {
        Hosted(fx =>
        {
            var path = fx.A.Path;
            Assert.Equal(JunctionView.History, fx.App.View);
            void Event(string name, Action fire, bool view)
            {
                int gen = DataGen(fx.App, path), builds = fx.App.Builds, chrome = fx.App.ChromeBuilds;
                fire();
                fx.Session.PumpUntil(() => DataGen(fx.App, path) > gen, Wait);
                // Both loads the chrome reads ran again, under the new generation, and landed.
                fx.Session.PumpUntil(() => LoadedKey(fx.App, "_summaryLoaders", path) == $"{path}#{DataGen(fx.App, path)}"
                    && LoadedKey(fx.App, "_worktreeLoaders", path) == $"{path}|{DataGen(fx.App, path)}", Wait);
                Settle(fx);
                if (view) Assert.True(fx.App.Builds > builds, $"{name} did not rebuild the view");
                else Assert.True(fx.App.Builds == builds, $"{name} built the view ({fx.App.Builds - builds} builds)");
                Assert.True(fx.App.ChromeBuilds == chrome, $"{name} built the chrome ({fx.App.ChromeBuilds - chrome} part builds)");
                AssertChromeIsAFullBuild(fx, "after " + name);
            }
            Event("the watcher's callback", () => Invoke(fx.App, "OnExternalChange", path), view: true);
            Event("README's write time touched", () => File.SetLastWriteTimeUtc(System.IO.Path.Combine(path, "README.md"), DateTime.UtcNow), view: false);
        });
    }

    /// <summary>A watcher event re-keys only what reads the generation it moves, so the view
    /// builds for it only when a load of its own reads that: another repository's event builds
    /// none (the sidebar follows that repository's summary on its own), nor does an event in the
    /// working tree over History, whose log, branches and tags key on the refs. Over Changes,
    /// which lists the working tree, it does. Each such event built the view for nothing (plan 17
    /// round 13: another repository's save 86.0 → 70.0 KB and 2 → 1 builds an event).</summary>
    [Fact]
    public void AWatcherEvent_BuildsTheViewOnlyWhenALoadOfItsOwnReadsWhatMoved()
    {
        Hosted(fx =>
        {
            string a = fx.A.Path, b = fx.B.Path;
            Assert.Equal(JunctionView.History, fx.App.View);
            void Event(string name, string path, string callback, bool view)
            {
                int gen = DataGen(fx.App, path), builds = fx.App.Builds;
                Invoke(fx.App, callback, path);
                Assert.True(DataGen(fx.App, path) > gen, $"{name} moved no generation");
                fx.Session.PumpUntil(() => LoadedKey(fx.App, "_summaryLoaders", path) == $"{path}#{DataGen(fx.App, path)}", Wait);
                Settle(fx);
                if (view) Assert.True(fx.App.Builds > builds, $"{name} did not rebuild the view");
                else Assert.True(fx.App.Builds == builds, $"{name} built the view ({fx.App.Builds - builds} builds)");
            }
            Event("another repository's save", b, "OnWorkingTreeChange", view: false);
            Event("another repository's ref moving", b, "OnExternalChange", view: false);
            Event("a save over History", a, "OnWorkingTreeChange", view: false);

            // What another repository's event does change still reaches its row.
            fx.B.Write("dirty.txt", "x\n");
            Invoke(fx.App, "OnWorkingTreeChange", b);
            fx.Session.PumpUntil(() => HasTooltip(RepoRow(fx, b), "Uncommitted changes"), Wait);
            Settle(fx);
            KeyViewOnly(fx);
            AssertChromeIsAFullBuild(fx, "after another repository's save");

            Switch(fx, KeyCode.Digit4);
            fx.Session.PumpUntil(() => LoadedKey(fx.App, "_changesLoaders", a) is not null, Wait);
            Settle(fx);
            Event("a save over Changes", a, "OnWorkingTreeChange", view: true);
        });
    }

    /// <summary>A save over Changes builds the view once, when its working tree lands, and draws
    /// one frame then. The watcher's handler starts the view's loads itself; it used to build the
    /// view at once as well, which patched the elements it keeps with what they already showed and
    /// drew the window again a quarter of a second before the frame with the new rows (plan 17
    /// round 14: 2 builds and 2 frames a save, the first one the pixels on screen; with a file the
    /// app colours 3 and 3, the first one the diff uncoloured).</summary>
    [Fact]
    public void ASaveOverChanges_BuildsAndDrawsOnce_WhenItsWorkingTreeLands()
    {
        Hosted(fx =>
        {
            string a = fx.A.Path;
            fx.A.Write("src/one.txt", "one, edited\n");
            Switch(fx, KeyCode.Digit4);
            fx.Session.PumpUntil(() => LoadedKey(fx.App, "_changesLoaders", a) is { } k && k.StartsWith($"{a}|{DataGen(fx.App, a)}|", StringComparison.Ordinal), Wait);
            Settle(fx);
            // The callback below is the one event: the watchers stay quiet (disposed, still listed,
            // so a build does not start them again).
            foreach (var w in ((System.Collections.IDictionary)typeof(JunctionApp)
                         .GetField("_watchers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)!).Values)
                ((IDisposable)w!).Dispose();
            Settle(fx);
            Assert.Equal(JunctionView.Changes, fx.App.View);

            for (int save = 0; save < 2; save++)
            {
                int gen = DataGen(fx.App, a), builds = fx.App.Builds;
                bool Landed() => DataGen(fx.App, a) > gen
                    && LoadedKey(fx.App, "_changesLoaders", a) is { } k && k.StartsWith($"{a}|{DataGen(fx.App, a)}|", StringComparison.Ordinal);
                // Posted to the UI thread, as the watcher posts its callback.
                HultUI.Application.InvokeOnMainThread(() => Invoke(fx.App, "OnWorkingTreeChange", a));
                int before = 0, after = 0;
                for (int i = 0; i < 16; i++)
                {
                    bool drew = fx.Session.PumpFrame(TimeSpan.FromMilliseconds(16));
                    if (drew) { if (Landed()) after++; else before++; }
                }
                Assert.True(Landed(), $"save {save}: the working tree never landed");
                Assert.True(before == 0, $"save {save}: {before} frames drew before the working tree landed");
                Assert.Equal(1, after);
                Assert.Equal(builds + 1, fx.App.Builds);
            }
        });
    }

    /// <summary>With no build at the event, the diff's colours at the new generation are asked for
    /// by the handler, for the diff on screen, as that build asked: git's quarter of a second is
    /// the tokenize's time. Asked by the build that shows the new rows instead, the rows drew
    /// uncoloured and the colours a frame later (plan 17 round 14, a save over Changes of a C#
    /// file with the loads on the thread pool: 2 frames, the last 25 ms later, against 1).</summary>
    [Fact]
    public void ASaveOverChanges_AsksForTheDiffsColoursBeforeItsRowsLand()
    {
        Hosted(fx =>
        {
            string a = fx.A.Path;
            fx.A.Write("code.cs", "class A\n{\n    int x = 1;\n}\n");
            fx.A.Git("add", "-A");
            fx.A.Git("commit", "-q", "-m", "code");
            fx.A.Write("code.cs", "class A\n{\n    int x = 2;\n}\n");
            Switch(fx, KeyCode.Digit4);
            fx.Session.PumpUntil(() => fx.App.HighlightsPending == 0 && fx.App.HighlightLinesTokenized > 0, Wait);
            Settle(fx);
            foreach (var w in ((System.Collections.IDictionary)typeof(JunctionApp)
                         .GetField("_watchers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)!).Values)
                ((IDisposable)w!).Dispose();
            Settle(fx);
            Assert.Equal(0, fx.App.HighlightsPending);
            int builds = fx.App.Builds;

            Invoke(fx.App, "OnWorkingTreeChange", a);

            Assert.Equal(builds, fx.App.Builds);
            Assert.Equal(1, fx.App.HighlightsPending);
            fx.Session.PumpUntil(() => fx.App.HighlightsPending == 0, Wait);
            Settle(fx);
        });
    }

    /// <summary>A save over Changes runs seven git commands, and every view reads what it did: the
    /// working tree's lists and counts, the summary's dirty count, HEAD's message and the worktrees
    /// are what loads that share nothing and run every command make of the same disk. It ran
    /// eleven (plan 17 round 15): each list's letters and counts as two diffs, a status for the
    /// summary and another for the working tree, and HEAD's message, which a save cannot change.</summary>
    [Fact]
    public void ASaveOverChanges_RunsSevenGitCommands_AndEveryViewReadsWhatAFreshLoadDoes()
    {
        Hosted(fx =>
        {
            string a = fx.A.Path;
            fx.A.Write("src/one.txt", "one, edited\n");
            fx.A.Write("three.txt", "three\nand more\n");
            fx.A.Git("add", "three.txt");
            fx.A.Write("new.txt", "untracked\n");
            Switch(fx, KeyCode.Digit4);
            fx.Session.PumpUntil(() => LoadedKey(fx.App, "_changesLoaders", a) is { } k && k.StartsWith($"{a}|{DataGen(fx.App, a)}|", StringComparison.Ordinal), Wait);
            Settle(fx);
            foreach (var w in ((System.Collections.IDictionary)typeof(JunctionApp)
                         .GetField("_watchers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)!).Values)
                ((IDisposable)w!).Dispose();
            Settle(fx);
            var runs = Junction.Git.GitProcess.CountRuns(a);

            for (int save = 0; save < 2; save++)
            {
                fx.A.Write("src/one.txt", $"one, edited {save}\nand a line\n");
                int before = runs.Value, gen = DataGen(fx.App, a);
                HultUI.Application.InvokeOnMainThread(() => Invoke(fx.App, "OnWorkingTreeChange", a));
                fx.Session.PumpUntil(() => DataGen(fx.App, a) > gen
                    && LoadedKey(fx.App, "_changesLoaders", a) is { } k && k.StartsWith($"{a}|{DataGen(fx.App, a)}|", StringComparison.Ordinal)
                    && LoadedKey(fx.App, "_summaryLoaders", a) == $"{a}#{DataGen(fx.App, a)}"
                    && LoadedKey(fx.App, "_worktreeLoaders", a) == $"{a}|{DataGen(fx.App, a)}", Wait);
                Settle(fx);
                Assert.True(runs.Value - before == 7, $"save {save}: {runs.Value - before} git commands");

                // What a load that shares nothing and reads everything makes of the same disk.
                var shown = Get<object>(fx.App, "ChangesView");
                var fresh = typeof(JunctionApp).GetMethod("LoadChanges", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(fx.App, [a, false, null, null, null])!;
                foreach (var list in new[] { "Staged", "Unstaged", "Conflicted", "AssumeUnchanged" })
                    Assert.Equal(((System.Collections.IEnumerable)Get<object>(fresh, list)).Cast<object>(),
                        ((System.Collections.IEnumerable)Get<object>(shown, list)).Cast<object>());
                foreach (var diffs in new[] { "StagedDiffs", "UnstagedDiffs" })
                    Assert.Equal(Get<System.Collections.IDictionary>(fresh, diffs).Keys.Cast<string>().Order(),
                        Get<System.Collections.IDictionary>(shown, diffs).Keys.Cast<string>().Order());
                Assert.Equal(Get<string?>(fresh, "HeadMessage"), Get<string?>(shown, "HeadMessage"));
                Assert.Equal("three files", Get<string?>(shown, "HeadMessage"));
                Assert.Contains(Get<IEnumerable<Junction.Git.GitFileChange>>(shown, "Unstaged"), f => f.Path == "src/one.txt" && f.Additions == 2 && f.Deletions == 1);
                var summary = typeof(JunctionApp).GetMethod("SummaryFor", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(fx.App, [a])!;
                Assert.Equal(3, Get<int>(summary, "Dirty"));
                AssertChromeIsAFullBuild(fx, $"after save {save}");
            }
        });
    }

    /// <summary>A save that adds lines inside the hunk on screen, or moves a hunk below the one it
    /// edits, still tokenizes the file once and builds the view once: the colours the handler asks
    /// for reach a few lines past the diff on screen, and so cover the rows that land. Asked for the
    /// lines of the diff on screen alone, they did not cover the lines the save added: the build
    /// that showed the new rows asked again, and the second tokenize's colours built the view again
    /// (plan 17 round 15: a save that adds a line, 2 tokenizes and 2 builds, against 1 and 1 for one
    /// that keeps the diff's lines).</summary>
    [Fact]
    public void ASaveThatAddsLinesInsideAHunk_TokenizesAndBuildsOnce()
    {
        Hosted(fx =>
        {
            string a = fx.A.Path;
            var body = Enumerable.Range(1, 40).Select(i => $"    int f{i} = {i};").ToList();
            void Save() => fx.A.Write("code.cs", "class A\n{\n" + string.Join("\n", body) + "\n}\n");
            Save();
            fx.A.Git("add", "-A");
            fx.A.Git("commit", "-q", "-m", "code");
            body[5] = "    int f6 = 60;";
            body[30] = "    int f31 = 310;";
            Save();
            Switch(fx, KeyCode.Digit4);
            fx.Session.PumpUntil(() => fx.App.HighlightsPending == 0 && fx.App.HighlightLinesTokenized > 0, Wait);
            Settle(fx);
            foreach (var w in ((System.Collections.IDictionary)typeof(JunctionApp)
                         .GetField("_watchers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)!).Values)
                ((IDisposable)w!).Dispose();
            Settle(fx);

            foreach (var (name, edit) in new (string, Action)[]
                     {
                         ("a line inside the second hunk", () => body.Insert(31, "    int added = 1;")),
                         ("three lines inside the second hunk", () => body.InsertRange(32, ["    int b = 2;", "    int c = 3;", "    int d = 4;"])),
                         ("a line inside the first hunk, which moves the second", () => body.Insert(6, "    int top = 0;")),
                     })
            {
                edit();
                Save();
                int builds = fx.App.Builds, read = fx.App.HighlightsRead, posted = fx.App.HighlightsPosted, gen = DataGen(fx.App, a);
                Invoke(fx.App, "OnWorkingTreeChange", a);
                // The colours are on their way before git is: let them land first, as they do beside
                // git's quarter of a second.
                Assert.True(SpinWait.SpinUntil(() => fx.App.HighlightsPosted > posted, Wait), $"{name}: no tokenize ended");
                fx.Session.PumpUntil(() => LoadedKey(fx.App, "_changesLoaders", a) is { } k
                    && k.StartsWith($"{a}|{DataGen(fx.App, a)}|", StringComparison.Ordinal) && DataGen(fx.App, a) > gen
                    && fx.App.HighlightsPending == 0, Wait);
                Settle(fx);
                Assert.True(read + 1 == fx.App.HighlightsRead, $"{name}: {fx.App.HighlightsRead - read} tokenizes");
                Assert.True(builds + 1 == fx.App.Builds, $"{name}: {fx.App.Builds - builds} builds");
            }
        });
    }

    /// <summary>A build asks for the summary of the repository on screen in many places; under a
    /// key that has not moved, none of them makes the load's key and callbacks again (plan 17
    /// round 13: 0.5 KB a build on History). A generation moving asks once.</summary>
    [Fact]
    public void ABuildUnderTheSameSummaryKey_AsksForNoSummaryLoad()
    {
        Hosted(fx =>
        {
            var path = fx.A.Path;
            int asked = fx.App.SummaryLoadsAsked, builds = fx.App.Builds;
            KeyViewOnly(fx);
            KeyViewOnly(fx);
            Assert.True(fx.App.Builds > builds, "the keys built no view");
            Assert.Equal(asked, fx.App.SummaryLoadsAsked);

            Invoke(fx.App, "OnWorkingTreeChange", path);
            fx.Session.PumpUntil(() => LoadedKey(fx.App, "_summaryLoaders", path) == $"{path}#{DataGen(fx.App, path)}", Wait);
            Settle(fx);
            int after = fx.App.SummaryLoadsAsked;
            Assert.True(after > asked, "the generation moving asked for no load");
            KeyViewOnly(fx);
            Assert.Equal(after, fx.App.SummaryLoadsAsked);
        });
    }

    /// <summary>What a watcher event does change still reaches the chrome and the view, as a full
    /// build shows it: a branch made (the summary carries the list the Branches view shows), a
    /// remote added (the GitLab mark by the name) and a commit ahead of its upstream (the count on
    /// Push and on the sidebar row).</summary>
    [Fact]
    public void RealChangesOnDisk_ReachTheChromeAndTheView()
    {
        Hosted(fx =>
        {
            var a = fx.A;
            a.Git("branch", "delta");
            Switch(fx, KeyCode.Digit5);
            fx.Session.PumpUntil(() => HasText(Root(fx.Session), "delta"), Wait);
            Settle(fx);
            KeyViewOnly(fx);
            AssertChromeIsAFullBuild(fx, "after a branch made");

            // Git writes a new remote to its config alone, renaming a lock file over it, which the
            // watcher reports as a ref moving: the remotes are read again.
            a.Git("remote", "add", "origin", "https://gitlab.com/acme/core-api.git");
            fx.Session.PumpUntil(() => ByIdIn(Part(fx, "titlebar"), "gitlab-mark") is not null, Wait);
            Settle(fx);
            KeyViewOnly(fx);
            AssertChromeIsAFullBuild(fx, "after a remote added");

            a.Git("update-ref", "refs/remotes/origin/main", "HEAD");
            a.Git("branch", "-q", "--set-upstream-to=origin/main");
            a.Write("ahead.txt", "1\n");
            a.Git("add", "-A");
            a.Git("commit", "-q", "-m", "ahead");
            fx.Session.PumpUntil(() => HasText(PushButton(fx), "1") && HasText(RepoRow(fx, a.Path), "1"), Wait);
            Settle(fx);
            KeyViewOnly(fx);
            AssertChromeIsAFullBuild(fx, "after a commit");
        });
    }

    /// <summary>The compact breakpoint: the title bar drops the branch and the search label,
    /// the toolbar its labels; and back.</summary>
    [Fact]
    public void TheChromeGoesCompact_AndBack()
    {
        Hosted(fx =>
        {
            Assert.True(HasText(Part(fx, "titlebar"), "Search & commands"));
            Assert.True(HasText(Part(fx, "toolbar"), "Fetch"));

            fx.Session.Window.SetClientSize(1000, 900);
            fx.Session.PumpFrames(4);
            Assert.False(HasText(Part(fx, "titlebar"), "Search & commands"));
            Assert.False(HasText(Part(fx, "toolbar"), "Fetch"));
            KeyViewOnly(fx);
            Assert.False(HasText(Part(fx, "toolbar"), "Fetch"));
            AssertChromeIsAFullBuild(fx);

            fx.Session.Window.SetClientSize(1440, 900);
            fx.Session.PumpFrames(4);
            Assert.True(HasText(Part(fx, "titlebar"), "Search & commands"));
            Assert.True(HasText(Part(fx, "toolbar"), "Fetch"));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>The sidebar's shape: a toggle replaces the expanded list with the rail and back,
    /// each a part of its own.</summary>
    [Fact]
    public void TheSidebarCollapsesToTheRail_AndComesBack()
    {
        Hosted(fx =>
        {
            Assert.NotNull(TryPart(fx, "sidebar-expanded"));
            fx.Session.Window.PressKey(KeyCode.Backtick);
            fx.Session.PumpFrames(3);
            Assert.Null(TryPart(fx, "sidebar-expanded"));
            var rail = Part(fx, "sidebar-rail");
            Assert.Contains(Descendants(rail), e => e.Key == "rail:" + fx.A.Path + "#a");
            KeyViewOnly(fx);
            AssertChromeIsAFullBuild(fx);

            fx.Session.Window.PressKey(KeyCode.Backtick);
            fx.Session.PumpFrames(3);
            Assert.Null(TryPart(fx, "sidebar-rail"));
            Assert.Equal(Nocturne.Accent900, RepoRow(fx, fx.A.Path).BackgroundColor);
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>The remote command running: the toolbar's busy button, kept through view-only
    /// keys, with its icon turning on screen through the Ref — the live icon in the kept
    /// toolbar, not one a discarded build made.</summary>
    [Fact]
    public void TheRunningCommand_ShowsOnItsButton_AndItsIconTurnsOnScreen()
    {
        Hosted(fx =>
        {
            Invoke(fx.App, "BeginRemoteOp", RemoteOp("Fetch"));
            fx.Session.PumpFrames(2);
            Assert.True(HasText(Part(fx, "toolbar"), "Fetching…"));
            KeyViewOnly(fx);
            Assert.True(HasText(Part(fx, "toolbar"), "Fetching…"));

            var icon = typeof(JunctionApp).GetField("_remoteOpIcon", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(fx.App) is HultUI.Core.Reactivity.Ref<Element> r ? r.Current : null;
            Assert.NotNull(icon);
            Assert.False(icon!.IsDetached);
            Assert.Contains(icon, Descendants(Part(fx, "toolbar")));
            AnimationManager.Tick(0.4f);
            fx.Session.PumpFrame();
            Assert.True(icon.Transform is { RotationDegrees: > 1f }, "the icon on screen did not turn");

            Invoke(fx.App, "EndRemoteOp");
            fx.Session.PumpFrames(2);
            Assert.False(HasText(Part(fx, "toolbar"), "Fetching…"));
            Assert.True(HasText(Part(fx, "toolbar"), "Fetch"));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>Dragging a sidebar row: the dimmed row and the gap marker while it moves, the
    /// new order once it lands.</summary>
    [Fact]
    public void ARowDraggedInTheSidebar_DimsMovesAndLands()
    {
        Hosted(fx =>
        {
            var s = fx.Session;
            var a = RepoRow(fx, fx.A.Path).Layout.AbsoluteBorderBox;
            var b = RepoRow(fx, fx.B.Path).Layout.AbsoluteBorderBox;
            float x = b.X + b.Width / 2f;
            s.Window.MouseDown(x, b.Y + b.Height / 2f);
            s.Window.MoveMouse(x, b.Y + b.Height / 2f - 20f);
            s.PumpFrame();
            s.Window.MoveMouse(x, a.Y + a.Height * 0.25f);
            s.PumpFrame();
            Assert.Contains(Descendants(Part(fx, "sidebar-expanded")), e => e.Key == "repo:" + fx.B.Path + "#drag" && e.Opacity < 0.5f);

            var settled = RepoRow(fx, fx.A.Path).Layout.AbsoluteBorderBox;
            s.Window.MouseUp(x, settled.Y + settled.Height * 0.25f);
            s.PumpFrames(3);
            var keys = Descendants(Part(fx, "sidebar-expanded")).Select(e => e.Key).Where(k => k?.StartsWith("repo:") == true).ToList();
            Assert.Equal(["repo:" + fx.B.Path, "repo:" + fx.A.Path], keys);
            Settle(fx);
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>The settings the sidebar and title bar read, edited the way the app edits them:
    /// a workspace renamed, a repository's badge colour, a repository taken out of the
    /// workspace.</summary>
    [Fact]
    public void EditedSettings_ReachTheChrome()
    {
        Hosted(fx =>
        {
            // Rename the active workspace through its edit form.
            Invoke(fx.App, "OpenEditWorkspace", "w1");
            fx.Session.PumpFrames(2);
            var form = typeof(JunctionApp).GetField("_modal", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)!;
            form.GetType().GetField("Name")!.SetValue(form, "Renamed");
            Invoke(fx.App, "SubmitModal");
            fx.Session.PumpUntil(() => HasText(Part(fx, "titlebar"), "Renamed"), Wait);
            Assert.True(HasText(Part(fx, "sidebar-expanded"), "Renamed"));
            Settle(fx);
            AssertChromeIsAFullBuild(fx);

            // Another badge colour for the second repository.
            var tileBefore = Sig(RepoRow(fx, fx.B.Path));
            Invoke(fx.App, "OpenEditRepo", fx.B.Path);
            fx.Session.PumpFrames(2);
            form = typeof(JunctionApp).GetField("_modal", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)!;
            var color = (string)form.GetType().GetField("Color")!.GetValue(form)!;
            form.GetType().GetField("Color")!.SetValue(form, color == "rose" ? "teal" : "rose");
            Invoke(fx.App, "SubmitModal");
            fx.Session.PumpFrames(3);
            Assert.NotEqual(tileBefore, Sig(RepoRow(fx, fx.B.Path)));
            Settle(fx);
            AssertChromeIsAFullBuild(fx);

            // Out of the workspace: the row goes.
            Invoke(fx.App, "ToggleRepoInWorkspace", fx.B.Path, "w1");
            fx.Session.PumpFrames(3);
            Assert.Null(TryRepoRow(fx, fx.B.Path));
            Settle(fx);
            KeyViewOnly(fx);
            Assert.Null(TryRepoRow(fx, fx.B.Path));
            AssertChromeIsAFullBuild(fx);
        });
    }

    /// <summary>A colour scheme switch repaints the chrome in the new scheme.</summary>
    [Fact]
    public void ASchemeSwitch_RepaintsTheChrome()
    {
        Hosted(fx =>
        {
            try
            {
                var before = ChromeSigs(fx);
                Invoke(fx.App, "UseTheme", "solarized-light");
                fx.Session.PumpFrames(3);
                Assert.NotEqual(before, ChromeSigs(fx));
                KeyViewOnly(fx);
                AssertChromeIsAFullBuild(fx);
            }
            finally
            {
                Nocturne.Use("nocturne");
                Ui.InvalidateIconCache();
            }
        });
    }

    /// <summary>A display scale change retires the icon rasters cut for the old scale, so the
    /// chrome has to be built again at the new one (see 7ade82f).</summary>
    [Fact]
    public void ADisplayScaleChange_BuildsTheChromeAgain()
    {
        Hosted(fx =>
        {
            try
            {
                int chrome = fx.App.ChromeBuilds;
                fx.Session.Window.SetScale(1.5f);
                fx.Session.PumpFrames(3);
                Assert.True(fx.App.ChromeBuilds >= chrome + 3, $"{fx.App.ChromeBuilds - chrome} part builds after the scale change");
                AssertChromeIsAFullBuild(fx);
                chrome = fx.App.ChromeBuilds;
                fx.Session.Window.SetScale(1f);
                fx.Session.PumpFrames(3);
                Assert.True(fx.App.ChromeBuilds >= chrome + 3);
            }
            finally { Ui.DisplayScale = 1f; }
        });
    }

    /// <summary>What GitLab says about the repository: the mark by its name, the to-do bell and
    /// the head pipeline. Each arrives by its own loader, which the part reads, and changes
    /// with a refresh (F5), which rebuilds everything.</summary>
    [Fact]
    public void WhatGitLabSays_ReachesTheChrome()
    {
        var gl = new HostedAnswers();
        HostedOnGitLab(gl, (repo, session, app) =>
        {
            Assert.NotNull(ByIdIn(Part(session, "titlebar"), "gitlab-mark"));
            Assert.NotNull(ByIdIn(Part(session, "sidebar-expanded"), "gitlab-mark"));
            session.PumpUntil(() => ByIdIn(Part(session, "titlebar"), "todo-bell") is not null, Wait);
            Assert.Null(HeadPipeline(session));

            gl.Todos = "[]";
            gl.Pipelines = true;
            session.Window.PressKey(KeyCode.F5);
            session.PumpUntil(() => HeadPipeline(session) is not null, Wait);
            session.PumpUntil(() => ByIdIn(Part(session, "titlebar"), "todo-bell") is null, Wait);
            session.PumpFrames(30);
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(3);
            Assert.NotNull(HeadPipeline(session));
            var before = (Sig(Part(session, "titlebar")), Sig(Part(session, "toolbar")), Sig(Part(session, "sidebar-expanded")));
            FullRebuild(app);
            session.PumpFrames(3);
            Assert.Equal(before, (Sig(Part(session, "titlebar")), Sig(Part(session, "toolbar")), Sig(Part(session, "sidebar-expanded"))));
        });
    }

    /// <summary>A part's host takes its root's place in the layout: the title bar 40 high and
    /// the toolbar 52 across the window, the sidebar 266 wide (58 as the rail) down the whole
    /// body — also in a window too narrow for its content, where a host left to shrink gave
    /// the sidebar's width to the view.</summary>
    [Theory]
    [InlineData(1440)]
    [InlineData(700)]
    public void ThePartsLieWhereTheChromeDid(int width)
    {
        Hosted(fx =>
        {
            fx.Session.Window.SetClientSize(width, 900);
            fx.Session.PumpFrames(4);
            var title = Part(fx, "titlebar").Layout.AbsoluteBorderBox;
            var side = Part(fx, "sidebar-expanded").Layout.AbsoluteBorderBox;
            var tools = Part(fx, "toolbar").Layout.AbsoluteBorderBox;
            Assert.Equal((0f, 0f, (float)width, 40f), (title.X, title.Y, title.Width, title.Height));
            Assert.Equal((0f, 40f, 266f, 860f), (side.X, side.Y, side.Width, side.Height));
            Assert.Equal((266f, 40f, 52f), (tools.X, tools.Y, tools.Height));
            Assert.Equal(width - 266f, tools.Width);

            fx.Session.Window.PressKey(KeyCode.Backtick);
            fx.Session.PumpFrames(3);
            var rail = Part(fx, "sidebar-rail").Layout.AbsoluteBorderBox;
            Assert.Equal((0f, 40f, 58f, 860f), (rail.X, rail.Y, rail.Width, rail.Height));
        });
    }

    // ── The oracle ───────────────────────────────────────────────────────

    /// <summary>The chrome on screen equals the chrome a forced build of every part makes.</summary>
    private static void AssertChromeIsAFullBuild(Fixture fx, string? when = null)
    {
        var kept = ChromeSigs(fx);
        int chrome = fx.App.ChromeBuilds;
        FullRebuild(fx.App);
        fx.Session.PumpFrames(2);
        Assert.True(fx.App.ChromeBuilds >= chrome + 3, $"the forced rebuild built {fx.App.ChromeBuilds - chrome} parts");
        var full = ChromeSigs(fx);
        if (kept != full)
            throw new Xunit.Sdk.XunitException($"the kept chrome is not what a full build makes{(when is null ? "" : " (" + when + ")")}:\n"
                + FirstDifference(kept, full));
    }

    /// <summary>The window on screen draws what a full build of the app, chrome and view, draws; with
    /// <paramref name="remakeRows"/>, a virtual list whose rows that build makes again from its template.</summary>
    private static void AssertFrameIsAFullBuild(Fixture fx, string when, Element? remakeRows = null)
    {
        var kept = Pixels(fx.Session);
        remakeRows?.GetType().GetMethod("InvalidateRows")!.Invoke(remakeRows, null);
        FullRebuild(fx.App);
        fx.Session.PumpFrames(3);
        var full = Pixels(fx.Session);
        if (!kept.AsSpan().SequenceEqual(full))
        {
            int differ = 0;
            for (int i = 0; i < Math.Min(kept.Length, full.Length); i++) if (kept[i] != full[i]) differ++;
            throw new Xunit.Sdk.XunitException($"the window {when} draws other pixels than a full build ({differ} bytes differ)");
        }
    }

    private static byte[] Pixels(HeadlessSession session)
    {
        session.PumpFrame(session.DefaultFrameDelta, forceRender: true);
        using var image = session.Window.CapturePixels();
        using var pixmap = image.PeekPixels();
        return pixmap.GetPixelSpan().ToArray();
    }

    private static string FirstDifference((string, string, string) a, (string, string, string) b)
    {
        foreach (var (x, y, name) in new[] { (a.Item1, b.Item1, "title bar"), (a.Item2, b.Item2, "toolbar"), (a.Item3, b.Item3, "sidebar") })
        {
            if (x == y) continue;
            var xl = x.Split('\n'); var yl = y.Split('\n');
            for (int i = 0; i < Math.Max(xl.Length, yl.Length); i++)
                if (i >= xl.Length || i >= yl.Length || xl[i] != yl[i])
                    return $"{name}, line {i}:\n  kept: {(i < xl.Length ? xl[i] : "<none>")}\n  full: {(i < yl.Length ? yl[i] : "<none>")}";
        }
        return "";
    }

    private static (string, string, string) ChromeSigs(Fixture fx) =>
        (Sig(Part(fx, "titlebar")), Sig(Part(fx, "toolbar")),
         Sig(TryPart(fx, "sidebar-expanded") ?? Part(fx, "sidebar-rail")));

    /// <summary>What a subtree shows: element kinds, keys, text, colours, tooltips, names,
    /// opacity and enabled state, in tree order.</summary>
    private static string Sig(Element e)
    {
        var sb = new StringBuilder();
        void Walk(Element el, int depth)
        {
            sb.Append(' ', depth).Append(el.GetType().Name);
            if (el is not ComponentHost && el.Key is { } k) sb.Append(" key=").Append(k);
            if (el is TextElement t) sb.Append(" text=").Append(t.Content);
            if (el is BoxElement b) sb.Append(" bg=").Append(b.BackgroundColor).Append(" border=").Append(b.BorderColor);
            if (el.TooltipText is { } tip) sb.Append(" tip=").Append(tip);
            if (el.AccessibleName is { } n) sb.Append(" name=").Append(n);
            if (el.AutomationId is { } id) sb.Append(" id=").Append(id);
            if (el.Inherited.TextColor is { } c) sb.Append(" fg=").Append(c);
            if (el is ButtonElement btn) sb.Append(" enabled=").Append(btn.IsEnabled);
            sb.Append(" op=").Append(el.Opacity.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append('\n');
            foreach (var child in el.Children) Walk(child, depth + 1);
        }
        Walk(e, 0);
        return sb.ToString();
    }

    private static void FullRebuild(JunctionApp app) =>
        typeof(JunctionApp).GetMethod("MarkDirty", BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!
            .Invoke(app, null);

    // ── Harness ──────────────────────────────────────────────────────────

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private sealed record Fixture(TempRepo A, TempRepo B, HeadlessSession Session, JunctionApp App);

    /// <summary>Two repositories in workspace "First" (the first on screen, with commits,
    /// branches, tags and a last commit of three files), the second alone in "Second".</summary>
    private static void Hosted(Action<Fixture> body)
    {
        using var a = TempRepo.CreateWithInitialCommit();
        using var b = TempRepo.CreateWithInitialCommit();
        for (int i = 0; i < 4; i++)
        {
            a.Write($"f{i}.txt", $"{i}\n");
            a.Git("add", "-A");
            a.Git("commit", "-q", "-m", $"change {i}");
        }
        foreach (var br in new[] { "alpha", "beta", "gamma" }) a.Git("branch", br);
        foreach (var t in new[] { "v1", "v2", "v3" }) a.Git("tag", t);
        a.Write("src/one.txt", "one\n");
        a.Write("src/two.txt", "two\n");
        a.Write("three.txt", "three\n");
        a.Git("add", "-A");
        a.Git("commit", "-q", "-m", "three files");

        using var session = HeadlessSession.Create(1440, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [a.Path, b.Path],
                ActiveRepoPath = a.Path,
                Workspaces =
                [
                    new WorkspaceData { Id = "w1", Name = "First", RepoPaths = [a.Path, b.Path] },
                    new WorkspaceData { Id = "w2", Name = "Second", RepoPaths = [b.Path] },
                ],
                ActiveWorkspaceId = "w1",
            });
            session.Application.SetRoot(app.Mount());
            var fx = new Fixture(a, b, session, app);
            session.PumpUntil(() => HasText(Part(fx, "titlebar"), "main") && TryRepoRow(fx, b.Path) is not null, Wait);
            Settle(fx);
            body(fx);
        }
        finally { app?.Dispose(); }
    }

    /// <summary>Pumps until the window has rebuilt nothing for a while: the loads the start, a
    /// switch or a disk change set off have landed (and the watcher's echoes of git's own lock
    /// files have passed), so what a test compares is not still moving.</summary>
    private static void Settle(Fixture fx) => Settle(fx.Session, fx.App);

    private static void Settle(HeadlessSession s, JunctionApp app)
    {
        int quiet = 0, last = app.Builds + app.ChromeBuilds;
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (quiet < 30 && DateTime.UtcNow < until)
        {
            s.PumpFrame();
            Thread.Sleep(5);
            int now = app.Builds + app.ChromeBuilds;
            quiet = now == last ? quiet + 1 : 0;
            last = now;
        }
    }

    /// <summary>How often the app has reloaded a repository's data: its watcher's reports and
    /// its own git actions each bump it.</summary>
    private static int DataGen(JunctionApp app, string path) =>
        ((Dictionary<string, int>)typeof(JunctionApp).GetField("_dataGen", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(app)!).GetValueOrDefault(path);

    /// <summary>The key a repository's loader in <paramref name="field"/> holds its value for.</summary>
    private static string? LoadedKey(JunctionApp app, string field, string path)
    {
        var keyed = typeof(JunctionApp).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
        var loader = keyed.GetType().GetMethod("For")!.Invoke(keyed, [path])!;
        return loader.GetType().GetField("_loadedKey", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(loader) as string;
    }

    private static Element PushButton(Fixture fx) =>
        Descendants(Part(fx, "toolbar")).First(e => e.TooltipText == "Push");

    private static void Switch(Fixture fx, KeyCode view)
    {
        Unfocus(fx);
        fx.Session.Window.PressKey(view);
        fx.Session.PumpFrames(3);
        Settle(fx);
    }

    /// <summary>View-only keys, each a build of the view: the caret moved down and back in the list
    /// on screen (History, where the fixture opens, when the view is not History or Branches).</summary>
    private static void KeyViewOnly(Fixture fx)
    {
        // Ctrl moves the caret alone, off the selection and back: the rows' tint under it changes,
        // so each builds the view. A plain step moves only what the list draws and builds nothing.
        if (fx.App.View is not (JunctionView.History or JunctionView.Branches))
            Switch(fx, KeyCode.Digit2);
        fx.Session.Window.PressKey(KeyCode.Down, KeyModifiers.Ctrl);
        fx.Session.PumpFrames(3);
        fx.Session.Window.PressKey(KeyCode.Up, KeyModifiers.Ctrl);
        fx.Session.PumpFrames(3);
    }

    private static void Focus(Fixture fx, string key)
    {
        var field = key == "history-search"
            ? (typeof(JunctionApp).GetField("_historySearchRef", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx.App)
                as HultUI.Core.Reactivity.Ref<TextInputElement>)?.Current
            : Descendants(Root(fx.Session)).FirstOrDefault(e => e.Key == key);
        if (field is null) throw new Xunit.Sdk.XunitException($"no field \"{key}\" on screen");
        field.Focus();
        fx.Session.PumpFrames(2);
    }

    private static void Unfocus(Fixture fx)
    {
        fx.Session.Window.Window.ClearFocus();
        fx.Session.PumpFrames(2);
    }

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(session.Window.Window)!;

    private static Element? TryPart(Fixture fx, string key) => TryPart(fx.Session, key);

    private static Element? TryPart(HeadlessSession session, string key) =>
        Descendants(Root(session)).FirstOrDefault(e => e.Key == key && e.Parent is ComponentHost);

    private static Element Part(Fixture fx, string key) => Part(fx.Session, key);

    private static Element Part(HeadlessSession session, string key) =>
        TryPart(session, key) ?? throw new Xunit.Sdk.XunitException($"no chrome part \"{key}\" on screen");

    private static BoxElement? TryRepoRow(Fixture fx, string path) =>
        TryPart(fx, "sidebar-expanded") is { } side
            ? Descendants(side).OfType<BoxElement>().FirstOrDefault(e => e.Key == "repo:" + path || e.Key == "repo:" + path + "#drag")
            : null;

    private static BoxElement RepoRow(Fixture fx, string path) =>
        TryRepoRow(fx, path) ?? throw new Xunit.Sdk.XunitException($"no sidebar row for {path}");

    private static BoxElement Tab(Fixture fx, string label) =>
        Descendants(Part(fx, "toolbar")).OfType<BoxElement>()
            .First(e => e.TooltipText?.StartsWith(label + " (") == true);

    private static string? ChangesBadge(Fixture fx)
    {
        var tab = Tab(fx, "Changes");
        // The badge is the tab's last child when there is one: a filled box holding the count
        // (the shortcut number before it is an outlined one).
        return tab.Children[^1] is BoxElement { BackgroundColor.A: > 0 } badge && badge.Children.Count == 1
            && badge.Children[0] is TextElement t ? t.Content : null;
    }

    private static string Name(TempRepo repo) => System.IO.Path.GetFileName(repo.Path.TrimEnd('/', '\\'));

    /// <summary>The realized diff row with a code text starting with <paramref name="text"/> ("@@" for
    /// the hunk's header), or null while the diff is not on screen.</summary>
    private static Element? DiffRow(Fixture fx, string text) =>
        Get<HultUI.Core.Reactivity.Ref<Element>>(fx.App, "_diffBodyRef").Current is { IsHosted: true } list
            ? list.Children.Skip(1).FirstOrDefault(r => Descendants(r).OfType<TextElement>().Any(t => t.Content.StartsWith(text, StringComparison.Ordinal)))
            : null;

    private static ButtonElement ButtonWith(Fixture fx, string text) =>
        Descendants(Root(fx.Session)).OfType<ButtonElement>().First(b => Descendants(b).OfType<TextElement>().Any(t => t.Content == text));

    /// <summary>A folder's row in the Files tree or the Commit tab's file list.</summary>
    private static Element Folder(Fixture fx, string path) =>
        TryFolder(fx, path) ?? throw new Xunit.Sdk.XunitException($"no folder row \"{path}\" in {fx.App.View}; rows: "
            + string.Join(", ", Descendants(Root(fx.Session)).Select(e => e.Key).OfType<string>().Where(k => k.StartsWith("d:") || k.StartsWith("f:")).Take(12)));

    private static Element? TryFolder(Fixture fx, string path) =>
        Descendants(Root(fx.Session)).FirstOrDefault(e => e.Key is string k && (k == "d:" + path || k.StartsWith("d:" + path + "#", StringComparison.Ordinal)));

    private static bool HasText(Element root, string text) =>
        Descendants(root).OfType<TextElement>().Any(t => t.Content == text);

    private static bool HasTooltip(Element root, string tip) =>
        Descendants(root).Any(e => e.TooltipText == tip);

    private static Element? ByIdIn(Element root, string id) => Descendants(root).FirstOrDefault(e => e.AutomationId == id);

    /// <summary>The toolbar's head pipeline button, named for the pipeline it shows.</summary>
    private static Element? HeadPipeline(HeadlessSession session) =>
        Descendants(Part(session, "toolbar")).FirstOrDefault(e => e.AccessibleName?.StartsWith("Pipeline #4021") == true);

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    private static object RemoteOp(string name) =>
        Enum.Parse(typeof(JunctionApp).GetNestedType("RemoteOp", BindingFlags.NonPublic)!, name);

    private static void Invoke(JunctionApp app, string method, params object[] args) =>
        typeof(JunctionApp).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, args);

    /// <summary>A field or property of anything, public or not.</summary>
    private static T Get<T>(object target, string name)
    {
        const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var type = target.GetType();
        return (T)(type.GetField(name, any)?.GetValue(target) ?? type.GetProperty(name, any)?.GetValue(target))!;
    }

    // ── On GitLab ────────────────────────────────────────────────────────

    private const string Api = "/api/v4";

    private sealed class HostedAnswers
    {
        public volatile string Todos = FakeGitLabHandler.Recording("todos");
        public volatile bool Pipelines;
    }

    private static void HostedOnGitLab(HostedAnswers gl, Action<TempRepo, HeadlessSession, JunctionApp> body)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Git("remote", "add", "origin", "https://gitlab.com/acme/core-api.git");
        var head = repo.Head;
        var handler = new FakeGitLabHandler()
            .Map($"GET {Api}/projects/acme%2Fcore-api", "project")
            .Map($"GET {Api}/projects/7781/protected_branches?per_page=100&page=1", "protected_branches")
            .MapJson($"GET {Api}/projects/7781/merge_requests?state=opened&order_by=updated_at&sort=desc&with_merge_status_recheck=true&per_page=100&page=1", "[]")
            .Map($"GET {Api}/todos?state=pending&per_page=100&page=1", _ => FakeGitLabHandler.Json(gl.Todos))
            .Map($"GET {Api}/projects/7781/pipelines?order_by=updated_at&sort=desc&per_page=100&page=1", _ => FakeGitLabHandler.Json(
                gl.Pipelines
                    ? $"[{{\"id\":4021,\"iid\":118,\"project_id\":7781,\"sha\":\"{head}\",\"ref\":\"main\",\"status\":\"running\",\"web_url\":\"https://gitlab.com/acme/core-api/-/pipelines/4021\",\"created_at\":\"2026-09-12T09:44:00.000Z\"}}]"
                    : "[]"));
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
            session.PumpUntil(() => ByIdIn(Root(session), "gitlab-mark") is not null, Wait);
            // The mark is the project's load; the to-dos, the pipelines and the summary may still
            // be landing, each building the chrome. The body counts builds from here.
            Settle(session, app);
            body(repo, session, app);
        }
        finally { app?.Dispose(); }
    }
}
