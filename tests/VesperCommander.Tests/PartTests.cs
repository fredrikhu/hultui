using System.IO.Compression;
using System.Reflection;
using System.Text;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using SkiaSharp;
using VesperCommander.Theme;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// The title bar, the rail, the command line and each pane's tab strip, path trail, column header
/// and footer are parts — child components the app keeps while it rebuilds around them
/// (CommanderApp.Parts.cs). A cursor key builds none of them, and leaves the other pane as it was.
/// The risk is a value a part shows changing while it is kept: a trail still lit for the pane you
/// left, a mark count or a filter's counts that did not follow, a tab strip without its new tab.
///
/// <para>The oracle is a full build. Every check here compares the parts on screen with the parts
/// a forced rebuild of all of them makes, after the keys and clicks that keep them (and says
/// which parts each may build) and after each value they show changes the way the app changes
/// it.</para>
/// </summary>
public class PartTests
{
    private const int Files = 100;

    private static string Name(int i) => $"f{i:00}.txt";

    private static DiffViewTests.Fixture Open(bool images = false)
    {
        var t = new DiffViewTests.Fixture();
        Directory.CreateDirectory(Path.Combine(t.Left, "docs"));
        for (int i = 0; i < 5; i++) File.WriteAllText(Path.Combine(t.Left, "docs", $"note{i}.md"), $"note {i}\n");
        for (int i = 0; i < Files; i++)
        {
            t.WriteLeft(Name(i), new string('x', 10 + i));
            t.WriteRight($"other{i:00}.txt", $"right {i}\n");
        }
        using (var zip = ZipFile.Open(Path.Combine(t.Left, "pack.zip"), ZipArchiveMode.Create))
            for (int i = 0; i < 3; i++)
            {
                using var w = new StreamWriter(zip.CreateEntry($"member{i}.txt").Open());
                w.Write(string.Concat(Enumerable.Repeat("member text ", 40 + i * 20)));
            }
        if (images)
            for (int i = 0; i < 6; i++)
            {
                using var bmp = new SKBitmap(40 + 8 * i, 30);
                using (var canvas = new SKCanvas(bmp)) canvas.Clear(new SKColor((byte)(30 * i), 120, 200));
                using var image = SKImage.FromBitmap(bmp);
                using var data = image.Encode(SKEncodedImageFormat.Png, 90);
                File.WriteAllBytes(Path.Combine(t.Left, $"a-img{i}.png"), data.ToArray());
            }
        t.Open();
        t.Session.PumpFrames(2);
        return t;
    }

    // ── What a cursor key builds ─────────────────────────────────────────

    /// <summary>A cursor key in Detail, Brief or Thumbnails builds no part, at most the window once,
    /// and the other pane — its parts, its list, every element in it — is the one it was. In Detail
    /// it builds nothing (CursorNoBuildTests).</summary>
    [Theory]
    [InlineData(KeyCode.F1, KeyCode.Down, KeyCode.Up)]
    [InlineData(KeyCode.F2, KeyCode.Down, KeyCode.Right)]
    [InlineData(KeyCode.F3, KeyCode.Right, KeyCode.Down)]
    public void ACursorKey_BuildsNoPart_AndLeavesTheOtherPaneAsItWas(KeyCode view, KeyCode key, KeyCode other)
    {
        using var t = Open();
        t.Press(view, KeyModifiers.Ctrl);
        t.Session.PumpFrames(2);
        var right = Descendants(Pane(t, 'R')).ToList();
        int builds = Builds(t), parts = t.App.PartBuilds;

        var keys = new[] { key, key, key, other, key, KeyCode.End, KeyCode.Home, KeyCode.PageDown, other, key };
        foreach (var k in keys) t.Press(k);
        t.Session.PumpFrames(2);

        Assert.True(Builds(t) - builds <= keys.Length, $"{Builds(t) - builds} builds for {keys.Length} keys");
        if (view == KeyCode.F1) Assert.Equal(0, Builds(t) - builds);
        Assert.Equal(0, t.App.PartBuilds - parts);
        Assert.Equal(right, Descendants(Pane(t, 'R')).ToList());
        AssertPartsAreAFullBuild(t);
    }

    // ── The view-only paths ──────────────────────────────────────────────

    /// <summary>Every path that rebuilds the view and keeps the parts, and the parts each one may
    /// build because it changes what they show: a sweep or a mark the footer's count, the filter
    /// the footer's counts and the command line. Tab and a click in the other pane build none: the
    /// trails take the change in place (the active pane's root crumb is lit; see
    /// <see cref="AChangeOfTheActivePane_RecoloursTheTrails_AndBuildsNone"/>), and where nothing
    /// else shows the change a Tab builds no window either (TabNoBuildTests). Each rebuilds the
    /// window, builds exactly those parts, and leaves every part as a full build would make it.</summary>
    [Fact]
    public void ViewOnlyPaths_BuildOnlyThePartsThatShowWhatChanged_AsAFullBuildWould()
    {
        using var t = Open();
        var s = t.Session;
        void ViewOnly(string name, Action act, params string[] built) => Step(t, name, act, window: true, built);
        // A key that moves only the cursor builds nothing (CursorNoBuildTests, GridCursorNoBuildTests).
        void NoBuild(string name, Action act) => Step(t, name, act, window: false);

        NoBuild("Down", () => t.Press(KeyCode.Down));
        NoBuild("PageDown", () => t.Press(KeyCode.PageDown));
        NoBuild("Home", () => t.Press(KeyCode.Home));
        t.PutCursorOn('L', Name(4));
        ViewOnly("Insert", () => t.Press(KeyCode.Insert), "left footer");
        ViewOnly("Space on a file", () => t.Press(KeyCode.Space), "left footer");
        ViewOnly("Space again", () => t.Press(KeyCode.Space), "left footer");
        ViewOnly("Shift+Down", () => t.Press(KeyCode.Down, KeyModifiers.Shift), "left footer");
        ViewOnly("Shift+Down again", () => t.Press(KeyCode.Down, KeyModifiers.Shift), "left footer");
        NoBuild("Up after a sweep", () => t.Press(KeyCode.Up));
        ViewOnly("Ctrl+A", () => t.Press(KeyCode.A, KeyModifiers.Ctrl), "left footer");
        ViewOnly("Ctrl+A again", () => t.Press(KeyCode.A, KeyModifiers.Ctrl), "left footer");
        ViewOnly("a row clicked", () => ClickRow(t, 'L', Name(9)));
        // Nothing but the panes' rings, the lists' selections and the trails show it: no build
        // (TabNoBuildTests).
        NoBuild("Tab", () => t.Press(KeyCode.Tab));
        // From ".." onto a file: F3 pairs it with the left pane's cursor, which takes the partner's
        // ring; the next file pairs with it too.
        ViewOnly("Down in the right pane", () => t.Press(KeyCode.Down));
        NoBuild("Down again in the right pane", () => t.Press(KeyCode.Down));
        ViewOnly("a row clicked in the other pane", () => ClickRow(t, 'L', Name(2)));
        ViewOnly("a filter typed", () => t.Press(KeyCode.Digit1), "left footer", "command line");
        ViewOnly("the filter extended", () => t.Press(KeyCode.Digit2), "left footer", "command line");
        NoBuild("Down in the filter", () => t.Press(KeyCode.Down));
        ViewOnly("Backspace in the filter", () => t.Press(KeyCode.Backspace), "left footer", "command line");
        ViewOnly("Escape clears the filter", () => t.Press(KeyCode.Escape), "left footer", "command line");
        ViewOnly("Tab with a filter", () => { t.Press(KeyCode.Digit3); t.Press(KeyCode.Tab); },
            "left footer", "command line");

        // The grids: a key, and Brief scrolled sideways. Its columns are made for the scroll, and a
        // scroll builds only when it brings a column not made into view (round 10 step 15,
        // BriefScrollColumnsTests); this folder's four columns are all made, so it builds nothing.
        t.Press(KeyCode.Tab);
        t.Press(KeyCode.F2, KeyModifiers.Ctrl);
        s.PumpFrames(2);
        NoBuild("Brief Right", () => t.Press(KeyCode.Right));
        NoBuild("Brief scrolled", () =>
        {
            var scroll = t.Field<Ref<ScrollViewElement>>("_briefScrollL").Current!;
            var b = scroll.Layout.AbsoluteBorderBox;
            s.Window.Wheel(b.X + b.Width / 2, b.Y + b.Height / 2, 0, -3);
        });
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);
        s.PumpFrames(2);
        NoBuild("Thumbnails Down", () => t.Press(KeyCode.Down));
        ViewOnly("Thumbnails Insert", () => t.Press(KeyCode.Insert), "left footer");
    }

    /// <summary>Of the parts, only the trails show which pane is active: the drive crumb's label is
    /// lit in the active pane, a result set's pill is brighter. Tab and a click into the other pane
    /// recolour that one element on screen and build no trail (they built both trails, about 80 KB
    /// a change). After each, and after the paths that build the trails again (a pane swap,
    /// another folder, a theme, a narrow window), the trails are what a full build makes, the lit
    /// one is the active pane's, and the frame is the one a full build draws, byte for byte.</summary>
    [Fact]
    public void AChangeOfTheActivePane_RecoloursTheTrails_AndBuildsNone()
    {
        using var t = Open();
        var s = t.Session;
        var settings = t.Field<Settings>("_settings");
        var (theme, accent, preview) = (settings.Theme, settings.Accent, settings.PreviewPane);
        // The preview reads the active pane's file off the UI thread: one landing between the two
        // frames compared would tell them apart for a reason of its own.
        settings.PreviewPane = false;
        FullRebuild(t);
        s.PumpFrames(2);
        var teal = Color.FromHex("#6bc0d9");   // ResultsTeal
        char Active() => t.Field<char>("_active");
        char Other() => Active() == 'L' ? 'R' : 'L';
        void Off() { s.Window.MoveMouse(5, 400); s.PumpFrames(1); }
        // What a pane's ref names: its trail's drive label or results pill.
        T? Live<T>(char side, string field) where T : Element
        {
            var p = t.Field<Array>("_paneParts").GetValue(side == 'L' ? 0 : 1)!;
            return ((Ref<T>)p.GetType().GetField(field)!.GetValue(p)!).Current;
        }

        // The lit element of each trail on screen, and only the active pane's lit.
        void Lit(string when)
        {
            foreach (char side in "LR")
            {
                bool on = side == Active();
                var trail = Descendants(Part(t, (side == 'L' ? "left" : "right") + " trail")).ToList();
                if (t.Invoke("ResultsOf", side) is null)
                {
                    var label = Live<TextElement>(side, "DriveLabel");
                    Assert.True(label is not null && trail.Contains(label), $"the {side} drive label is not in its trail ({when})");
                    Assert.True(label!.ResolvedInherited.TextColor == (on ? Nocturne.Accent300 : Nocturne.On(0.55)),
                        $"the {side} drive label is {(on ? "not lit" : "lit")} ({when})");
                }
                else
                {
                    var pill = Live<BoxElement>(side, "ResultsPill");
                    Assert.True(pill is not null && trail.Contains(pill), $"the {side} results pill is not in its trail ({when})");
                    Assert.True(pill!.BackgroundColor == Nocturne.Alpha(teal, on ? 0.16 : 0.10),
                        $"the {side} results pill is {(on ? "not lit" : "lit")} ({when})");
                }
            }
        }
        // A change of the active pane: no part builds (but the ones named); the window builds only
        // where something else shows the change (TabNoBuildTests).
        void Change(string name, Action act, params string[] built)
        {
            char was = Active();
            Step(t, name, act, window: null, frames: true, built);
            Assert.NotEqual(was, Active());
            Lit(name);
        }
        // A path that builds the trails again.
        void Built(string name, Action act)
        {
            act();
            s.PumpFrames(3);
            AssertPartsAreAFullBuild(t, name, frames: true);
            Lit(name);
        }
        void ClickOther()
        {
            char side = Other();
            ClickRow(t, side, t.Rows(side).Where(e => !e.IsParent).ElementAt(3).Name);
            Off();
        }

        try
        {
            Lit("open");
            Change("Tab", () => t.Press(KeyCode.Tab));
            Change("Tab back", () => t.Press(KeyCode.Tab));
            Change("a row clicked in the other pane", ClickOther);
            Change("and back in the first", ClickOther);

            // The pill of a result set, and the pointer across it after the change: a hover gives
            // back the look the pill rests in, which the change must have moved too.
            Assert.Equal('L', Active());
            Built("a result set fed in", () =>
            {
                t.Press(KeyCode.F7, KeyModifiers.Alt);
                t.SetField("_findRecursive", true);
                t.SetField("_findPattern", ".md");
                t.Invoke("RunFind");
                s.PumpUntil(() => !t.Field<bool>("_findSearching"), TimeSpan.FromSeconds(30));
                s.PumpFrames(2);
                t.Press(KeyCode.L, KeyModifiers.Ctrl);
            });
            Assert.NotNull(t.Invoke("ResultsOf", 'L'));
            void TabAndHover()
            {
                t.Press(KeyCode.Tab);
                Hover(t, Live<BoxElement>('L', "ResultsPill")!);
                Off();
            }
            // The key takes off the notice the set was fed in with.
            Change("Tab beside the result set, the pill hovered", TabAndHover, "command line");
            Change("Tab back to the result set, the pill hovered", TabAndHover);
            Built("the results left", () =>
            {
                t.Press(KeyCode.Backspace);
                s.PumpUntil(() => t.Rows('L').Count > Files);
            });

            Built("the panes swapped", () => t.Press(KeyCode.U, KeyModifiers.Ctrl));
            Change("Tab after the swap", () => t.Press(KeyCode.Tab));
            Built("the other pane in another folder", () =>
            {
                char side = Other();
                t.Invoke("NavigateTo", side, Path.Combine(t.Left, "docs"));
                s.PumpUntil(() => t.Rows(side).Count == 6);
            });
            Change("Tab after it", () => t.Press(KeyCode.Tab));
            Built("another theme", () =>
            {
                Nocturne.Use("gruvbox-light", 0);
                s.Application.Theme = Nocturne.ToHultTheme();
                FullRebuild(t);
            });
            Change("Tab in it", () => t.Press(KeyCode.Tab));
            Built("a narrow window", () => s.Window.SetClientSize(760, 700));
            Change("Tab in it", () => t.Press(KeyCode.Tab));
        }
        finally
        {
            Nocturne.Use(theme, accent);
            s.Application.Theme = Nocturne.ToHultTheme();
            settings.PreviewPane = preview;
        }
    }

    /// <summary>The pointer over a sort column lights it in its pane's column header alone: no
    /// build of the window, no other part.</summary>
    [Fact]
    public void TheSortColumnUnderThePointer_BuildsTheColumnHeaderAlone()
    {
        using var t = Open();
        var size = Text(Part(t, "left column header"), "SIZE")!;
        var date = Text(Part(t, "right column header"), "MODIFIED")!;
        Step(t, "the pointer onto a sort column", () => Hover(t, size), window: false, "left column header");
        Step(t, "the pointer onto the other pane's", () => Hover(t, date), window: false, "left column header", "right column header");
        Step(t, "the pointer off it", () => { t.Session.Window.MoveMouse(5, 400); t.Session.PumpFrames(1); }, window: false, "right column header");
    }

    /// <summary>An edit in Multi-rename — a key in a mask, the counter, find or replace, a toggle, a
    /// case, a token, Reset — and in Options — a key in the search field, Esc clearing it, a page,
    /// a toggle, a choice — changes the dialog and nothing a part shows: each builds the window and
    /// no part (each built all eleven), and the frame after it is the one a full build draws, the
    /// preview's rows and the Options page included. An edit that changes no new name keeps the
    /// preview's rows.</summary>
    [Fact]
    public void AnEditInTheRenameOrOptionsDialog_BuildsTheViewAndNoPart()
    {
        using var t = Open();
        var s = t.Session;
        // Settled before the frames are compared: a switch the edit patched to another value slides
        // there, and a full build draws it where it ends.
        void Edit(string name, Action act) => Step(t, name, () => { act(); s.PumpFrames(30); }, window: true, frames: true);
        void Type(string text) => s.Window.TypeText(text);

        t.PutCursorOn('L', Name(2));
        for (int i = 0; i < 3; i++) t.Press(KeyCode.Insert);
        t.Press(KeyCode.M, KeyModifiers.Ctrl);
        s.PumpFrames(2);
        Assert.True(t.Field<bool>("_renameOpen"), "Ctrl+M did not open Multi-rename");
        VirtualListElement<RenameEngine.Row> Preview() =>
            Descendants(t.Root).OfType<VirtualListElement<RenameEngine.Row>>().Single();
        string NewNames() => string.Join(" ", Preview().Items!.Select(r => r.NewName));
        var names = NewNames();
        Edit("a key in the name mask", () => Type("x"));
        Assert.NotEqual(names, names = NewNames());
        Edit("a key in the extension mask", () => { FieldBeside(t, "Extension mask").Focus(); Type("y"); });
        Assert.NotEqual(names, names = NewNames());
        // With nothing to find, a replacement changes no name: the preview keeps its rows.
        var rows = Preview().Children.ToList();
        Edit("a key in the replace field", () => { FieldBeside(t, "Replace").Focus(); Type("9"); });
        Assert.Equal(names, NewNames());
        Assert.Equal(rows, Preview().Children.ToList());
        Edit("a key in the find field", () => { FieldBeside(t, "Find").Focus(); Type("0"); });
        Assert.NotEqual(names, names = NewNames());
        Edit("the counter stepped", () =>
        {
            Descendants(t.Root).OfType<NumericUpDownElement>().First(n => n.AccessibleName == "Counter start").Focus();
            t.Press(KeyCode.Up);
        });
        Edit("Aa toggled", () => ClickOn(t, Text(t.Root, "Aa")!));
        Edit("a case picked", () => ClickOn(t, Text(t.Root, "UPPER")!));
        Edit("trim ticked", () => ClickOn(t, Text(t.Root, "Trim leading/trailing spaces")!));
        Edit("a token inserted", () => ClickOn(t, Text(t.Root, "[C]")!));
        Edit("Reset", () => ClickOn(t, Text(t.Root, "Reset")!));
        Assert.Equal(string.Join(" ", Enumerable.Range(2, 3).Select(Name)), NewNames());
        t.Press(KeyCode.Escape);
        s.PumpFrames(2);
        Assert.False(t.Field<bool>("_renameOpen"));

        t.Press(KeyCode.Comma, KeyModifiers.Ctrl);
        s.PumpFrames(2);
        Assert.True(t.Field<bool>("_optionsOpen"), "Ctrl+, did not open Options");
        var settings = t.Field<Settings>("_settings");
        bool dirsFirst = settings.DirsFirst;
        Edit("a key in the Options search", () => { t.Field<Ref<TextInputElement>>("_optSearchRef").Current!.Focus(); Type("h"); });
        Edit("another", () => Type("i"));
        Edit("Backspace in it", () => t.Press(KeyCode.Backspace));
        Edit("Esc clears the search", () => t.Press(KeyCode.Escape));
        Assert.True(t.Field<bool>("_optionsOpen"), "Esc with a search closed Options");
        Edit("a page picked", () => ClickOn(t, Text(t.Root, "Panes")!));
        Edit("a toggle flipped", () => ClickOn(t, Text(t.Root, "Directories first")!));
        Edit("a choice made", () => ClickOn(t, Text(t.Root, "Ext")!));
        Assert.Equal(dirsFirst, settings.DirsFirst);   // the draft's, until Save
        t.Press(KeyCode.Escape);
        s.PumpFrames(2);
        Assert.False(t.Field<bool>("_optionsOpen"));
        AssertPartsAreAFullBuild(t, "closed");
    }

    /// <summary>The text field after a label in its row, in the dialog on screen.</summary>
    private static TextInputElement FieldBeside(DiffViewTests.Fixture t, string label)
    {
        foreach (var e in Descendants(t.Root))
        {
            int at = e.Children.ToList().FindIndex(c => c is TextElement { Content: var x } && x == label);
            if (at >= 0 && e.Children.Skip(at + 1).OfType<TextInputElement>().FirstOrDefault() is { } field) return field;
        }
        throw new Xunit.Sdk.XunitException($"no field beside \"{label}\"");
    }

    // ── Paths that build some parts ──────────────────────────────────────

    /// <summary>Another folder is that pane's tab strip, trail, column header and footer (and the
    /// footer again when the listing lands), and nothing else's.</summary>
    [Fact]
    public void APaneInAnotherFolder_BuildsItsOwnPartsAndNoOthers()
    {
        using var t = Open();
        t.PutCursorOn('L', "docs");
        Step(t, "into docs", () =>
        {
            t.Press(KeyCode.Enter);
            t.Session.PumpUntil(() => t.Dir('L').EndsWith("docs") && t.Rows('L').Count == 6);
        }, window: true, "left tab strip", "left trail", "left column header", "left footer");
        Step(t, "back out", () =>
        {
            t.Press(KeyCode.Backspace);
            t.Session.PumpUntil(() => !t.Dir('L').EndsWith("docs") && t.Rows('L').Count > Files);
        }, window: true, "left tab strip", "left trail", "left column header", "left footer");
        Step(t, "Alt+Left (back)", () =>
        {
            t.Press(KeyCode.Left, KeyModifiers.Alt);
            t.Session.PumpUntil(() => t.Dir('L').EndsWith("docs") && t.Rows('L').Count == 6);
        }, window: true, "left tab strip", "left trail", "left column header", "left footer");
    }

    /// <summary>A tab opened, switched to, closed, locked, or kept alone (Close others) is that
    /// pane's tab strip, trail, column header and footer, with the window, and no other part: not
    /// the rail, the title bar, the command line or the other pane's (each built all eleven, plan 17
    /// round 21). A switch in the pane that is not active makes it the active one: the other trail
    /// is recoloured in place. The frame after each is the one a full build draws.</summary>
    [Fact]
    public void ATabAction_BuildsThatPanesParts_AndNoOther()
    {
        using var t = Open();
        var s = t.Session;
        // The preview reads the active pane's file off the UI thread: one landing between the two
        // frames compared would tell them apart for a reason of its own.
        t.Field<Settings>("_settings").PreviewPane = false;
        FullRebuild(t);
        s.PumpFrames(2);
        int Tabs(char side) => ((System.Collections.IList)t.Invoke("Tabs", side)!).Count;
        void Tab(string name, char side, Action act)
        {
            string p = side == 'L' ? "left" : "right";
            // Until the tab's listing has landed (the footer builds again for it): one landing
            // between the frames compared would tell them apart.
            var loader = t.Field<HultUI.AsyncLoader<DirListing>>(side == 'L' ? "_listL" : "_listR");
            Step(t, name, () =>
            {
                act();
                s.PumpFrames(1);
                s.PumpUntil(() => !loader.IsLoading);
                s.PumpFrames(3);
            }, window: true, frames: true, $"{p} tab strip", $"{p} trail", $"{p} column header", $"{p} footer");
        }

        Tab("Ctrl+T", 'L', () => t.Press(KeyCode.T, KeyModifiers.Ctrl));
        Assert.Equal(2, Tabs('L'));
        t.Invoke("NavigateTo", 'L', Path.Combine(t.Left, "docs"));
        s.PumpUntil(() => t.Rows('L').Count == 6);
        s.PumpFrames(2);
        Tab("Ctrl+Tab", 'L', () => t.Press(KeyCode.Tab, KeyModifiers.Ctrl));
        Assert.False(t.Dir('L').EndsWith("docs"));
        Tab("Ctrl+Tab back", 'L', () => t.Press(KeyCode.Tab, KeyModifiers.Ctrl));
        Assert.EndsWith("docs", t.Dir('L'));
        Tab("the tab locked", 'L', () => t.Invoke("ToggleTabLock", 'L', 1));
        Tab("the tab unlocked", 'L', () => t.Invoke("ToggleTabLock", 'L', 1));
        Tab("Ctrl+W", 'L', () => t.Press(KeyCode.W, KeyModifiers.Ctrl));
        Assert.Equal(1, Tabs('L'));

        // The right pane: Ctrl+T and Ctrl+Tab there; back in the left pane, a right tab chosen (as a
        // click on its chip does: the right pane becomes the active one); Close others.
        t.Press(KeyCode.Tab);
        s.PumpFrames(2);
        Assert.Equal('R', t.Field<char>("_active"));
        Tab("Ctrl+T in the right pane", 'R', () => t.Press(KeyCode.T, KeyModifiers.Ctrl));
        Assert.Equal(2, Tabs('R'));
        Tab("Ctrl+Tab in the right pane", 'R', () => t.Press(KeyCode.Tab, KeyModifiers.Ctrl));
        t.Press(KeyCode.Tab);
        s.PumpFrames(2);
        Assert.Equal('L', t.Field<char>("_active"));
        Tab("a right tab chosen from the left pane", 'R', () => t.Invoke("SwitchTab", 'R', 1));
        Assert.Equal('R', t.Field<char>("_active"));
        Tab("Close others", 'R', () => t.Invoke("CloseOtherTabs", 'R', 0));
        Assert.Equal(1, Tabs('R'));
    }

    /// <summary>A resize builds what the window's size decides and nothing else. Of the parts only
    /// the path trails read it: a trail whose crumbs change builds once, alone, and the other parts
    /// stay. In Detail nothing else is sized from the window, so no build of the window; in Brief
    /// a change of the grid's rows or columns builds the view as well. A resize that changes
    /// neither builds nothing.</summary>
    [Fact]
    public void AResize_BuildsTheTrailsWhoseCrumbsChange_AndNoOtherPart()
    {
        using var t = Open();
        var deep = Path.Combine(t.Left, "first-long-name", "second-long-name", "third-long-name",
            "fourth-long-name", "fifth-long-name", "sixth-long-name");
        Directory.CreateDirectory(deep);
        for (int i = 0; i < 40; i++) File.WriteAllText(Path.Combine(deep, Name(i)), "x");
        t.Invoke("NavigateTo", 'L', deep);
        t.Session.PumpUntil(() => t.Rows('L').Count > 40);
        t.Press(KeyCode.F1, KeyModifiers.Ctrl);   // Detail
        t.Session.PumpFrames(2);
        int changed = 0;
        foreach (int width in new[] { 760, 1240, 1000, 640, 1240 }) changed += Resize(width, view: false);
        Assert.True(changed > 0, "no resize in Detail changed a trail");

        t.Press(KeyCode.F2, KeyModifiers.Ctrl);   // Brief
        t.Session.PumpFrames(2);
        changed = 0;
        foreach (int width in new[] { 760, 1240, 640, 1240 }) changed += Resize(width, view: true);
        Assert.True(changed > 0, "no resize in Brief changed a trail");
        // 4 px wider panes: the same crumbs and the same columns.
        Assert.Equal(0, Resize(1248, view: false));

        // The trails that changed, each built once and alone, and the window (the view) at most
        // once — not at all when <paramref name="view"/> is false; then the parts and the frame
        // are what a full build at that size makes.
        int Resize(int width, bool view)
        {
            string name = $"the resize to {width}";
            AssertPartsAreAFullBuild(t, "before " + name);
            var trails = new[] { "left trail", "right trail" }.ToDictionary(n => n, TrailText);
            int builds = Builds(t);
            var before = PartBuildCounts(t);
            t.Session.Window.SetClientSize(width, 820);
            t.Session.PumpFrames(2);
            if (view) Assert.True(Builds(t) - builds <= 1, $"{name} built the window {Builds(t) - builds} times");
            else Assert.True(Builds(t) == builds, $"{name} built the window");
            int trailsChanged = 0;
            foreach (var (part, n) in PartBuildCounts(t))
            {
                bool trail = trails.TryGetValue(part, out var was) && TrailText(part) != was;
                if (trail) trailsChanged++;
                int built = n - before.GetValueOrDefault(part);
                Assert.True(built == (trail ? 1 : 0), $"{name} built the {part} {built} times"
                    + (trail ? ", its crumbs changed" : ", which did not change"));
            }
            AssertPartsAreAFullBuild(t, "after " + name, frames: true);
            return trailsChanged;
        }

        string TrailText(string part) =>
            string.Concat(Descendants(Part(t, part)).OfType<TextElement>().Select(x => x.Content + "|"));
    }

    /// <summary>The command line's field takes the keyboard as it opens — the app focuses it after
    /// its build, which places the part as it is now — and the line shows what it should while
    /// open, closed, and with a notice.</summary>
    [Fact]
    public void TheCommandLine_TakesTheKeyboard_AndShowsWhatItShould()
    {
        using var t = Open();
        t.Press(KeyCode.Left);
        var input = t.Field<Ref<TextInputElement>>("_cmdRef").Current;
        Assert.NotNull(input);
        Assert.False(input!.IsDetached);
        Assert.Same(input, t.Focused);
        t.Session.Window.TypeText("dir /b");
        t.Session.PumpFrames(2);
        Assert.Equal("dir /b", input.Text);
        AssertPartsAreAFullBuild(t, "open");
        // The prompt names the active pane's folder: a crumb clicked while it is open moves it.
        Step(t, "the pane moved under the open prompt", () =>
        {
            t.Invoke("NavigateTo", 'L', Path.Combine(t.Left, "docs"));
            t.Session.PumpUntil(() => t.Rows('L').Count == 6);
        }, window: true, "left tab strip", "left trail", "left column header", "left footer", "command line");
        Assert.NotNull(Text(Part(t, "command line"), "docs ›"));
        t.Press(KeyCode.Escape);
        Assert.Null(Text(Part(t, "command line"), "Enter", required: false));
        AssertPartsAreAFullBuild(t, "closed");

        // A notice set the way the archive paths set one, with a view-only build after it.
        Step(t, "a notice", () =>
        {
            t.SetField("_notice", "A notice for the command line");
            t.Invoke("MarkViewDirty");
        }, window: true, "command line");
        Assert.NotNull(Text(Part(t, "command line"), "A notice for the command line"));
        // Any key clears it, one that does nothing else too (Pause is bound to nothing).
        Step(t, "the next key clears it", () => t.Press(KeyCode.Pause), window: true, "command line");
        Assert.Null(Text(Part(t, "command line"), "A notice for the command line", required: false));
    }

    // ── What the parts show ──────────────────────────────────────────────

    /// <summary>Each value a part shows, changed the way the app changes it: the parts on screen are
    /// what a full build makes.</summary>
    [Fact]
    public void EveryValueAPartShows_ReachesIt()
    {
        using var t = Open();
        var s = t.Session;
        void After(string name, Action act)
        {
            act();
            s.PumpFrames(3);
            AssertPartsAreAFullBuild(t, name);
        }

        // Tabs: a new one, locked, a duplicate of a Brief tab sorted by size, cycled, closed.
        After("a new tab", () => t.Press(KeyCode.T, KeyModifiers.Ctrl));
        After("the tab locked", () => t.Invoke("ToggleTabLock", 'L', 1));
        After("Brief", () => t.Press(KeyCode.F2, KeyModifiers.Ctrl));
        After("sorted by size", () => t.Invoke("SetSort", 'L', SortMode.Size));
        After("the tab duplicated", () => t.Invoke("DuplicateTab", 'L', 1));
        Assert.Equal(ViewMode.Brief, (ViewMode)t.Invoke("ViewOf", 'L')!);
        After("the next tab", () => t.Press(KeyCode.Tab, KeyModifiers.Ctrl));
        After("a tab closed", () => t.Press(KeyCode.W, KeyModifiers.Ctrl));
        After("another closed", () => t.Press(KeyCode.W, KeyModifiers.Ctrl));
        After("Detail", () => t.Press(KeyCode.F1, KeyModifiers.Ctrl));
        After("sorted by date", () => ClickOn(t, Text(Part(t, "left column header"), "MODIFIED")!));
        After("sorted by name", () => t.Invoke("SetSort", 'L', SortMode.Name));
        After("Thumbnails", () => t.Press(KeyCode.F3, KeyModifiers.Ctrl));
        After("Detail again", () => t.Press(KeyCode.F1, KeyModifiers.Ctrl));

        // An archive (its ratio column and amber footer), a result set (its pill), and back.
        t.PutCursorOn('L', "pack.zip");
        After("into the archive", () =>
        {
            t.Press(KeyCode.Enter);
            s.PumpUntil(() => t.Dir('L').EndsWith("pack.zip") && t.Rows('L').Count == 4);
        });
        After("out of it", () =>
        {
            t.Press(KeyCode.Backspace);
            s.PumpUntil(() => !t.Dir('L').EndsWith("pack.zip") && t.Rows('L').Count > Files);
        });
        After("a result set fed in", () =>
        {
            t.Press(KeyCode.F7, KeyModifiers.Alt);
            t.SetField("_findRecursive", true);
            t.SetField("_findPattern", ".md");
            t.Invoke("RunFind");
            s.PumpUntil(() => !t.Field<bool>("_findSearching"), TimeSpan.FromSeconds(30));
            s.PumpFrames(2);
            t.Press(KeyCode.L, KeyModifiers.Ctrl);
        });
        Assert.NotNull(t.Invoke("ResultsOf", 'L'));
        After("Down in the results", () => t.Press(KeyCode.Down));
        After("the results left", () =>
        {
            t.Press(KeyCode.Backspace);
            s.PumpUntil(() => t.Rows('L').Count > Files);
        });

        // The footers: files cut for a move (set and taken back by hand, then a view-only build:
        // Ctrl+X and Esc go through the system clipboard; a cursor key builds nothing now), a
        // folder measured, a file added and the pane refreshed.
        After("a file cut", () =>
        {
            t.Field<HashSet<string>>("_cutPending").Add(Path.Combine(t.Left, Name(3)));
            t.Invoke("MarkViewDirty");
        });
        After("the cut taken back", () =>
        {
            t.Field<HashSet<string>>("_cutPending").Clear();
            t.Invoke("MarkViewDirty");
        });
        t.PutCursorOn('L', "docs");
        After("a folder measured", () =>
        {
            t.Press(KeyCode.Space);
            // Until the walk is done, not only started: it ends on a worker and posts its build,
            // so a full build made before that build runs would read a total the parts don't show.
            s.PumpUntil(() => t.Field<System.Collections.IDictionary>("_dirSizes").Values.Cast<object>()
                .Any(d => (bool)d.GetType().GetField("Done")!.GetValue(d)!));
            s.PumpFrames(30);
        });
        After("a file added and refreshed", () =>
        {
            t.WriteLeft("zz-new.txt", "new");
            t.Press(KeyCode.R, KeyModifiers.Ctrl);
            s.PumpUntil(() => t.Rows('L').Any(e => e.Name == "zz-new.txt"));
        });

        // The rail, the trails' fit, the scale.
        // A bookmark (persisted: taken out again, so the next test's rail is the usual one).
        int bookmarks = t.Field<System.Collections.IList>("_bookmarks").Count;
        After("a bookmark added", () => t.Invoke("AddBookmark"));
        After("the bookmark removed", () => t.Invoke("RemoveBookmark", bookmarks));
        After("a narrow window", () => s.Window.SetClientSize(760, 700));
        After("a wide one", () => s.Window.SetClientSize(1240, 820));
        After("the display scale", () => s.Window.SetScale(1.5f));
    }

    /// <summary>Thumbnails landing count the footer's "decoding" down to the free space: the
    /// footer follows them, and no other part builds for them.</summary>
    [Fact]
    public void ThumbnailsLanding_BuildTheFooterAlone()
    {
        using var t = Open(images: true);
        t.Session.Window.PressKey(KeyCode.F3, KeyModifiers.Ctrl);
        var before = PartBuildCounts(t);
        var cache = () => t.Field<ThumbnailCache?>("_thumbsCache");
        t.Session.PumpUntil(() => cache() is { PendingCount: 0, Landed: > 0 }, TimeSpan.FromSeconds(20));
        t.Session.PumpFrames(3);
        foreach (var (part, n) in PartBuildCounts(t))
            if (part != "left footer")
                Assert.True(n == before.GetValueOrDefault(part), $"a thumbnail landing built the {part}");
        AssertPartsAreAFullBuild(t, "decoded");
        Assert.Null(Text(Part(t, "left footer"), "decoding", required: false, within: true));

        // A decode still running when the view builds shows in the footer, and its landing takes it
        // off. The grid realizes its tiles (and starts their decodes) after the build that made the
        // footer, and the decodes race the frames, so one is put in flight by hand. (A cursor key,
        // which this used, builds nothing now.)
        var inFlight = (HashSet<string>)typeof(ThumbnailCache)
            .GetField("_inFlight", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cache())!;
        Step(t, "a decode in flight", () => { inFlight.Add("held"); t.Invoke("MarkViewDirty"); }, window: true, "left footer");
        Assert.NotNull(Text(Part(t, "left footer"), "decoding 1", within: true));
        Step(t, "and landed", () => { inFlight.Remove("held"); t.Invoke("MarkViewDirty"); }, window: true, "left footer");
        Assert.Null(Text(Part(t, "left footer"), "decoding", required: false, within: true));
    }

    /// <summary>A copy's worker asks for a repaint about every 40 ms, on the application's clock.
    /// Each tick rebuilds the window — the progress dialog is the view's — and no part, but the
    /// command line while the copy runs in the background (it shows the percent and the count),
    /// and the footers for a folder-size walk's tick (they show the measured size). A tick used
    /// to build all eleven parts: 211 KB a tick in the background (29 KB now), about 25 ticks a
    /// second for the whole copy.</summary>
    [Fact]
    public void AWorkersTick_BuildsTheViewAndOnlyThePartsThatShowIt()
    {
        using var t = Open();
        var opType = typeof(CommanderApp).GetNestedType("TransferOp", BindingFlags.NonPublic)!;
        var op = Activator.CreateInstance(opType, t.Rows('L').Where(e => !e.IsParent).Take(5).ToList())!;
        opType.GetField("TotalBytes")!.SetValue(op, 1000L);
        opType.GetField("DestDir")!.SetValue(op, t.Right);
        t.SetField("_op", op);
        t.SetField("_progressOpen", true);
        FullRebuild(t);
        t.Session.PumpFrames(2);
        void Tick(long done)
        {
            opType.GetField("TotalBytesDone")!.SetValue(op, done);
            t.Invoke("Repaint", false);
        }

        Step(t, "a tick with the dialog open", () => Tick(250), window: true);
        Assert.NotNull(Text(t.Root, "25%"));
        t.Invoke("BackgroundTransfer");
        t.Session.PumpFrames(2);
        Step(t, "a tick in the background", () => Tick(500), window: true, "command line");
        Assert.NotNull(Text(Part(t, "command line"), "▶ copying 50% · 0/5"));
        Step(t, "a tick the line does not show", () => Tick(505), window: true);
        Step(t, "a folder-size walk's tick", () => t.Invoke("Repaint", true), window: true, "left footer", "right footer");

        // Ticks come at most every 40 ms of the application's clock: two in one frame build once,
        // and one 16 ms later none.
        int builds = Builds(t);
        Tick(600); Tick(700);
        t.Session.PumpFrame();
        Assert.Equal(1, Builds(t) - builds);
        Tick(800);
        t.Session.PumpFrame();
        Assert.Equal(1, Builds(t) - builds);
        t.Session.PumpFrames(3);
        Tick(900);
        t.Session.PumpFrame();
        Assert.Equal(2, Builds(t) - builds);
        Assert.NotNull(Text(Part(t, "command line"), "▶ copying 90% · 0/5"));

        t.SetField("_op", null);
        FullRebuild(t);
    }

    /// <summary>Walking an overlay's list — the drive picker, the bookmark manager — rebuilds the
    /// overlay and no part.</summary>
    [Fact]
    public void AnOverlaysWalk_BuildsNoPart()
    {
        using var t = Open();
        t.Press(KeyCode.F1, KeyModifiers.Alt);
        Step(t, "the drive picker's Down", () => t.Press(KeyCode.Down), window: true);
        Step(t, "the drive picker's Home", () => t.Press(KeyCode.Home), window: true);
        t.Press(KeyCode.Escape);
        // Two bookmarks at least, so the walk moves (persisted: taken out again after).
        int bookmarks = t.Field<System.Collections.IList>("_bookmarks").Count;
        t.Invoke("AddBookmark");
        t.Invoke("NavigateTo", 'L', Path.Combine(t.Left, "docs"));
        t.Session.PumpUntil(() => t.Rows('L').Count == 6);
        t.Invoke("AddBookmark");
        t.Press(KeyCode.D, KeyModifiers.Ctrl);
        Step(t, "the bookmark manager's Down", () => t.Press(KeyCode.Down), window: true);
        Step(t, "the bookmark manager's Up", () => t.Press(KeyCode.Up), window: true);
        t.Press(KeyCode.Escape);
        while (t.Field<System.Collections.IList>("_bookmarks").Count > bookmarks) t.Invoke("RemoveBookmark", bookmarks);
    }

    /// <summary>The Find card's corner grip, dragged: each pointer move resizes the card, which the
    /// view builds, and no part shows. A move builds the window and no part (each built all eleven,
    /// plan 17 round 21), and the frame after it is the one a full build draws.</summary>
    [Fact]
    public void TheFindGripDragged_BuildsTheViewAndNoPart()
    {
        using var t = Open();
        var s = t.Session;
        t.Field<Settings>("_settings").PreviewPane = false;
        t.Invoke("OpenFind", 'L');
        s.PumpFrames(2);
        var grip = Descendants(t.Root).Single(e => e.TooltipText == "Drag to resize");
        var box = grip.Layout.AbsoluteBorderBox;
        float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
        float width = t.Field<float>("_findW");
        s.Window.MoveMouse(x, y);
        s.PumpFrame();
        s.Window.MouseDown(x, y);
        s.PumpFrame();
        Assert.True(t.Field<bool>("_findResizing"), "the press did not take the grip");
        for (int i = 1; i <= 3; i++)
        {
            int step = i;
            Step(t, $"grip move {i}", () => { s.Window.MoveMouse(x + 10 * step, y + 6 * step); s.PumpFrame(); },
                window: true, frames: true);
        }
        Assert.Equal(width + 60, t.Field<float>("_findW"), 1);
        s.Window.MouseUp(x + 30, y + 18);
        s.PumpFrame();
        Assert.False(t.Field<bool>("_findResizing"));
    }

    // ── Where the parts lie ──────────────────────────────────────────────

    /// <summary>A part's host takes its root's place in the layout: the rail fills the body's
    /// height, and in a window too short for the lists the tab strips, trails, column headers and
    /// footers keep their heights while the lists give way.</summary>
    [Fact]
    public void ThePartsLieWhereTheirRootsDid()
    {
        using var t = Open();
        var rail = Part(t, "rail");
        Assert.Equal(rail.Parent!.Layout.AbsoluteContentBox.Height, rail.Layout.AbsoluteBorderBox.Height, 1);
        Assert.Equal(rail.Layout.AbsoluteBorderBox.Height, rail.Children[0].Layout.AbsoluteBorderBox.Height, 1);

        string[] bars = ["left tab strip", "left trail", "left column header", "left footer", "right tab strip",
            "right trail", "right column header", "right footer", "title bar", "command line"];
        var tall = bars.ToDictionary(n => n, n => Part(t, n).Layout.AbsoluteBorderBox.Height);
        t.Session.Window.SetClientSize(1240, 260);
        t.Session.PumpFrames(3);
        foreach (var n in bars)
            Assert.True(Math.Abs(tall[n] - Part(t, n).Layout.AbsoluteBorderBox.Height) < 0.5f,
                $"the {n} gave way in a short window: {tall[n]} → {Part(t, n).Layout.AbsoluteBorderBox.Height}");
        Assert.Equal(rail.Parent!.Layout.AbsoluteContentBox.Height, rail.Layout.AbsoluteBorderBox.Height, 1);
        AssertPartsAreAFullBuild(t, "short");
    }

    // ── Harness ──────────────────────────────────────────────────────────

    /// <summary>Runs <paramref name="act"/> and checks it built the window (or not) and exactly the
    /// named parts on screen (at least once each), and that every part is what a full build makes,
    /// before and after.</summary>
    private static void Step(DiffViewTests.Fixture t, string name, Action act, bool window, params string[] built) =>
        Step(t, name, act, window, frames: false, built);

    /// <param name="window">Whether it builds the window; null for either (a change of the active
    /// pane builds it only where something else shows the change: TabNoBuildTests).</param>
    /// <param name="frames">Whether the frame after it is checked too: the bytes a full build
    /// draws.</param>
    private static void Step(DiffViewTests.Fixture t, string name, Action act, bool? window, bool frames,
        params string[] built)
    {
        AssertPartsAreAFullBuild(t, "before " + name);
        int builds = Builds(t);
        var before = PartBuildCounts(t);
        act();
        t.Session.PumpFrames(2);
        if (window == true) Assert.True(Builds(t) > builds, $"{name} did not rebuild the window");
        else if (window == false) Assert.True(Builds(t) == builds, $"{name} rebuilt the window");
        var after = PartBuildCounts(t);
        foreach (var (part, n) in after)
        {
            int was = before.GetValueOrDefault(part);
            bool expected = built.Contains(part);
            if (expected) Assert.True(n > was, $"{name} did not build the {part}");
            else Assert.True(n == was, $"{name} built the {part} ({n - was} builds)");
        }
        foreach (var part in built) Assert.True(after.ContainsKey(part), $"the {part} is not on screen");
        AssertPartsAreAFullBuild(t, "after " + name, frames);
    }

    /// <param name="frames">Whether the frame drawn now must also be the bytes the full build
    /// draws.</param>
    private static void AssertPartsAreAFullBuild(DiffViewTests.Fixture t, string? when = null, bool frames = false)
    {
        var kept = PartSigs(t);
        byte[]? keptFrame = frames ? Pixels(t) : null;
        int parts = t.App.PartBuilds;
        FullRebuild(t);
        t.Session.PumpFrames(2);
        Assert.True(t.App.PartBuilds - parts >= kept.Count,
            $"the forced rebuild built {t.App.PartBuilds - parts} of {kept.Count} parts");
        var full = PartSigs(t);
        Assert.Equal(full.Keys, kept.Keys);
        foreach (var (part, sig) in kept)
        {
            if (sig == full[part]) continue;
            var xl = sig.Split('\n'); var yl = full[part].Split('\n');
            for (int l = 0; l < Math.Max(xl.Length, yl.Length); l++)
                if (l >= xl.Length || l >= yl.Length || xl[l] != yl[l])
                    throw new Xunit.Sdk.XunitException(
                        $"the kept {part} is not what a full build makes{(when is null ? "" : " (" + when + ")")}, line {l}:\n"
                        + $"  kept: {(l < xl.Length ? xl[l] : "<none>")}\n  full: {(l < yl.Length ? yl[l] : "<none>")}");
        }
        if (keptFrame is not null && !keptFrame.AsSpan().SequenceEqual(Pixels(t)))
            throw new Xunit.Sdk.XunitException($"the frame is not what a full build draws ({when})");
    }

    /// <summary>The window's last frame, as drawn.</summary>
    private static byte[] Pixels(DiffViewTests.Fixture t)
    {
        using var image = t.Session.Window.CapturePixels();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.Bytes;
    }

    /// <summary>The parts on screen by name, each with what it shows.</summary>
    private static SortedDictionary<string, string> PartSigs(DiffViewTests.Fixture t)
    {
        var sigs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, host) in Parts(t)) sigs[name] = Sig(host);
        return sigs;
    }

    private static Dictionary<string, int> PartBuildCounts(DiffViewTests.Fixture t) =>
        Parts(t).ToDictionary(p => p.Name, p => (int)p.Host.Component.GetType().GetProperty("Builds")!.GetValue(p.Host.Component)!);

    /// <summary>The parts' hosts in the tree, named.</summary>
    private static List<(string Name, ComponentHost Host)> Parts(DiffViewTests.Fixture t)
    {
        var names = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        void Add(object? part, string name) { if (part is not null) names[part] = name; }
        Add(t.Field<object?>("_chromePart"), "title bar");
        Add(t.Field<object?>("_railPart"), "rail");
        Add(t.Field<object?>("_cmdPart"), "command line");
        var panes = t.Field<Array>("_paneParts");
        for (int i = 0; i < 2; i++)
        {
            var p = panes.GetValue(i)!;
            string side = i == 0 ? "left" : "right";
            foreach (var (field, what) in new[] { ("Strip", "tab strip"), ("Trail", "trail"), ("ResultsTrail", "trail"),
                         ("Columns", "column header"), ("Foot", "footer") })
                Add(p.GetType().GetField(field)!.GetValue(p), $"{side} {what}");
        }
        var found = new List<(string, ComponentHost)>();
        void Walk(Element e)
        {
            if (e is ComponentHost h && names.TryGetValue(h.Component, out var n)) { found.Add((n, h)); return; }
            foreach (var c in e.Children) Walk(c);
        }
        Walk(t.Root);
        return found;
    }

    private static ComponentHost Part(DiffViewTests.Fixture t, string name) =>
        Parts(t).FirstOrDefault(p => p.Name == name).Host ?? throw new Xunit.Sdk.XunitException($"the {name} is not on screen");

    /// <summary>What a subtree shows: element kinds, keys, text, colours, tooltips, names, opacity
    /// and where each element lies, in tree order.</summary>
    private static string Sig(Element e)
    {
        var sb = new StringBuilder();
        void Walk(Element el, int depth)
        {
            sb.Append(' ', depth).Append(el.GetType().Name);
            if (el is not ComponentHost && el.Key is { } k) sb.Append(" key=").Append(k);
            if (el is TextElement t) sb.Append(" text=").Append(t.Content);
            if (el is TextInputElement input) sb.Append(" input=").Append(input.Text);
            if (el is BoxElement b) sb.Append(" bg=").Append(b.BackgroundColor).Append(" border=").Append(b.BorderColor);
            if (el.TooltipText is { } tip) sb.Append(" tip=").Append(tip);
            if (el.AccessibleName is { } n) sb.Append(" name=").Append(n);
            if (el.AutomationId is { } id) sb.Append(" id=").Append(id);
            sb.Append(" fg=").Append(el.ResolvedInherited.TextColor).Append(" w=").Append(el.ResolvedInherited.FontWeight);
            sb.Append(" op=").Append(el.Opacity.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            var box = el.Layout.AbsoluteBorderBox;
            sb.Append(System.FormattableString.Invariant($" @{box.X:0.##},{box.Y:0.##} {box.Width:0.##}x{box.Height:0.##}"));
            sb.Append('\n');
            foreach (var child in el.Children) Walk(child, depth + 1);
        }
        Walk(e, 0);
        return sb.ToString();
    }

    private static void FullRebuild(DiffViewTests.Fixture t) =>
        typeof(CommanderApp).GetMethod("MarkDirty",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, Type.EmptyTypes)!
            .Invoke(t.App, null);

    private static int Builds(DiffViewTests.Fixture t) => t.Field<int>("_builds");

    private static Element Pane(DiffViewTests.Fixture t, char side) =>
        t.Field<Ref<BoxElement>>(side == 'L' ? "_paneRefL" : "_paneRefR").Current
        ?? throw new Xunit.Sdk.XunitException($"the {side} pane is not mounted");

    private static IEnumerable<Element> Descendants(Element e)
    {
        yield return e;
        foreach (var c in e.Children)
            foreach (var d in Descendants(c)) yield return d;
    }

    private static Element? Text(Element root, string text, bool required = true, bool within = false)
    {
        var found = Descendants(root).FirstOrDefault(e => e is TextElement tx
            && (within ? tx.Content.Contains(text, StringComparison.Ordinal) : tx.Content == text));
        if (found is null && required) throw new Xunit.Sdk.XunitException($"no \"{text}\" under {root.GetType().Name}");
        return found;
    }

    /// <summary>Presses on the realized row showing <paramref name="name"/>.</summary>
    private static void ClickRow(DiffViewTests.Fixture t, char side, string name)
    {
        var list = t.Field<Ref<VirtualListElement<CommanderApp.PaneRowItem>>>(side == 'L' ? "_vlistL" : "_vlistR").Current!;
        var row = list.Children.Skip(1).First(r => Descendants(r).Any(e => e is TextElement { Content: var c } && c == name));
        ClickOn(t, row);
    }

    private static void ClickOn(DiffViewTests.Fixture t, Element e)
    {
        var b = e.Layout.AbsoluteBorderBox;
        t.Session.Window.Click(b.X + b.Width / 2, b.Y + b.Height / 2);
        t.Session.PumpFrames(1);
    }

    private static void Hover(DiffViewTests.Fixture t, Element e)
    {
        var b = e.Layout.AbsoluteBorderBox;
        t.Session.Window.MoveMouse(b.X + b.Width / 2, b.Y + b.Height / 2);
        t.Session.PumpFrames(1);
    }
}
