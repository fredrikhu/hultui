using System.IO;
using System.Reflection;
using System.Text;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Headless;
using VesperCommander.Theme;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// Tab, or the focus moved into the other pane by a click, changes which pane is active on the live
/// elements and builds nothing where nothing else shows the change (CommanderApp.ShowActivePaneLive):
/// each pane's ring, each list's selection, the trails, the window's title. A Tab built the window
/// and both panes' views (16 KB a Tab, 300 files a pane, plan 17 round 22). Each test holds the
/// window to what a full build makes — the elements (kinds, texts and their ink, colours, rings,
/// places, selections, scroll, focus), the reader's tree and focus, the title and the pixels — and
/// the states that still build to building.
/// </summary>
public class TabNoBuildTests
{
    private const int Files = 300;

    private static string Name(int i) => $"f{i:000}.txt";
    private static string OtherName(int i) => $"other{i:000}.txt";

    /// <summary>Two folders of 300 files, the right one's named apart from the left one's, with the
    /// settings that decide the path pinned to their defaults.</summary>
    private static DiffViewTests.Fixture Open(out HeadlessAccessibilityBridge bridge)
    {
        var t = new DiffViewTests.Fixture();
        for (int i = 0; i < Files; i++)
        {
            t.WriteLeft(Name(i), $"left {i}\n");
            t.WriteRight(OtherName(i), $"right {i}\n");
        }
        t.Open();
        var settings = t.Field<Settings>("_settings");
        (settings.PreviewPane, settings.Glow, settings.Zebra) = (false, false, false);
        bridge = t.Session.Window.InstallAccessibilityBridge();
        t.MarkDirty();
        t.Session.PumpFrames(3);
        return t;
    }

    private static int Builds(DiffViewTests.Fixture t) => t.Field<int>("_builds");
    private static char Active(DiffViewTests.Fixture t) => t.Field<char>("_active");

    private static readonly FieldInfo NextId = typeof(ElementId).GetField("_next", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static ulong Made() => (ulong)NextId.GetValue(null)!;

    private static BoxElement Pane(DiffViewTests.Fixture t, char side) =>
        t.Field<Ref<BoxElement>>(side == 'L' ? "_paneRefL" : "_paneRefR").Current!;

    private static VirtualListElement<CommanderApp.PaneRowItem> List(DiffViewTests.Fixture t, char side) =>
        t.Field<Ref<VirtualListElement<CommanderApp.PaneRowItem>>>(side == 'L' ? "_vlistL" : "_vlistR").Current!;

    /// <summary>A change of the active pane that builds nothing, makes no element and builds no part:
    /// the active pane is the other one, holds the keyboard, is ringed and shows the cursor, the
    /// other neither.</summary>
    private static void AssertLive(DiffViewTests.Fixture t, string when, Action act)
    {
        char was = Active(t);
        int builds = Builds(t), parts = t.App.PartBuilds;
        ulong made = Made();
        act();
        t.Session.PumpFrames(1);
        Assert.True((Builds(t) - builds, t.App.PartBuilds - parts, Made() - made) == (0, 0, 0UL),
            $"{when}: {Builds(t) - builds} builds, {t.App.PartBuilds - parts} part builds, {Made() - made} elements made");
        char now = Active(t), other = now == 'L' ? 'R' : 'L';
        Assert.NotEqual(was, now);
        Assert.Same(Pane(t, now), t.Focused);
        Assert.Equal(Nocturne.Accent800, Pane(t, now).BorderColor);
        Assert.Equal(Color.Transparent, Pane(t, other).BorderColor);
        Assert.Equal(t.Cursor(now), List(t, now).SelectedIndex);
        Assert.Equal(-1, List(t, other).SelectedIndex);
    }

    /// <summary>Tab between the panes with both cursors on "..", then with the cursor on a file that
    /// pairs with nothing over there (F3's partner names no row), then a cursor key in the pane Tab
    /// reached: no build, no part, no element made, and each time the window a full build makes.</summary>
    [Fact]
    public void ATab_BuildsNothing_MakesNoElement_AndLeavesWhatAFullBuildMakes()
    {
        using var t = Open(out var bridge);
        for (int i = 0; i < 4; i++)
        {
            AssertLive(t, $"Tab {i + 1}", () => t.Session.Window.PressKey(KeyCode.Tab));
            AssertIsAFullBuild(t, $"after Tab {i + 1}", bridge);
        }

        t.PutCursorOn('L', Name(5));   // the right pane's cursor stays on "..": F3 pairs nothing
        Assert.Equal('L', Active(t));
        AssertLive(t, "Tab from a file", () => t.Session.Window.PressKey(KeyCode.Tab));
        AssertIsAFullBuild(t, "after Tab from a file", bridge);
        AssertLive(t, "Tab back onto it", () => t.Session.Window.PressKey(KeyCode.Tab));
        AssertIsAFullBuild(t, "after Tab back onto a file", bridge);

        // The cursor key after it moves the cursor in the pane Tab reached, with no build either
        // (the left cursor back on "..", so the right one's file has no partner to ring).
        t.Session.Window.PressKey(KeyCode.Home);
        AssertLive(t, "Tab after Home", () => t.Session.Window.PressKey(KeyCode.Tab));
        int builds = Builds(t);
        t.Session.Window.PressKey(KeyCode.Down);
        t.Session.PumpFrames(1);
        Assert.Equal(0, Builds(t) - builds);
        Assert.Equal(1, List(t, 'R').SelectedIndex);
        AssertIsAFullBuild(t, "after a Down in the pane Tab reached", bridge);
    }

    /// <summary>A click into the other pane moves the focus there, which shows the change: on its
    /// footer, no build and no element made. On one of its rows the press moves the cursor too and
    /// builds for it once; the focus's repaint built the window a second time.</summary>
    [Fact]
    public void AClickIntoTheOtherPane_BuildsNothing_OrOnceOnARow()
    {
        using var t = Open(out var bridge);
        char Other() => Active(t) == 'L' ? 'R' : 'L';
        void ClickFoot(char side)
        {
            var foot = Pane(t, side).Children[^1].Layout.AbsoluteBorderBox;
            t.Session.Window.Click(foot.X + foot.Width * 0.8f, foot.Y + foot.Height / 2);
        }

        AssertLive(t, "a click on the right footer", () => ClickFoot(Other()));
        AssertIsAFullBuild(t, "after a click on the right footer", bridge);
        AssertLive(t, "a click on the left footer", () => ClickFoot(Other()));
        AssertIsAFullBuild(t, "after a click on the left footer", bridge);

        var row = List(t, 'R').Children[4].Layout.AbsoluteBorderBox;
        int builds = Builds(t);
        t.Session.Window.Click(row.X + 40, row.Y + row.Height / 2 - List(t, 'R').ScrollOffsetY);
        t.Session.PumpFrames(2);
        Assert.Equal('R', Active(t));
        Assert.Equal(1, Builds(t) - builds);
        AssertIsAFullBuild(t, "after a click on a row in the other pane", bridge);
    }

    /// <summary>With the command line open its prompt names the active pane's folder: the focus moved
    /// into the other pane builds the command line alone, with no build of the window.</summary>
    [Fact]
    public void AFocusMoveWithTheCommandLineOpen_BuildsTheCommandLineAlone()
    {
        using var t = Open(out var bridge);
        t.Invoke("OpenCommandLine", 'L');
        t.Session.PumpFrames(2);
        Assert.Contains(Texts(t.Root), s => s == "left ›");
        int builds = Builds(t), parts = t.App.PartBuilds;
        Pane(t, 'R').Focus();
        t.Session.PumpFrames(2);
        Assert.Equal('R', Active(t));
        Assert.Equal(0, Builds(t) - builds);
        Assert.Equal(1, t.App.PartBuilds - parts);
        Assert.Contains(Texts(t.Root), s => s == "right ›");
        AssertIsAFullBuild(t, "after a focus move with the command line open", bridge);
    }

    private static IEnumerable<string> Texts(Element el) =>
        (el is TextElement { Content: { } c } ? new[] { c } : Enumerable.Empty<string>()).Concat(el.Children.SelectMany(Texts));

    /// <summary>With both cursors on files that pair, the inactive pane rings the active cursor's F3
    /// partner: a Tab takes the ring off it and puts one on the other pane's row, which builds.</summary>
    [Fact]
    public void ATabThatMovesTheF3Partner_Builds()
    {
        using var t = Open(out var bridge);
        t.PutCursorOn('R', OtherName(2));
        t.PutCursorOn('L', Name(2));
        Assert.Equal(Nocturne.Accent700, Ringed(t, 'R', OtherName(2)));
        int builds = Builds(t);
        t.Session.Window.PressKey(KeyCode.Tab);
        t.Session.PumpFrames(1);
        Assert.Equal('R', Active(t));
        Assert.Equal(1, Builds(t) - builds);
        Assert.Equal(Nocturne.Accent700, Ringed(t, 'L', Name(2)));
        Assert.Equal(Color.Transparent, Ringed(t, 'R', OtherName(2)));
        AssertIsAFullBuild(t, "after a Tab that moved the partner", bridge);
    }

    private static Color Ringed(DiffViewTests.Fixture t, char side, string name)
    {
        foreach (var row in List(t, side).Children.Skip(1))
            if (row.Children.Count > 1 && row.Children[1] is TextElement { Content: var c } && c == name) return ((BoxElement)row).BorderColor;
        throw new Xunit.Sdk.XunitException($"{name} is not realized in the {side} pane");
    }

    /// <summary>The states where something else shows which pane is active, or the rows change: a Tab
    /// builds, and leaves what a full build makes. The preview stands in for the pane you are not
    /// browsing, the glow is round the active pane, the zebra tint has the rows draw the cursor, a
    /// grid rings its cursor's cell, and a filter Tab clears changes the rows.</summary>
    [Theory]
    [InlineData("preview")]
    [InlineData("glow")]
    [InlineData("zebra")]
    [InlineData("brief")]
    [InlineData("thumbnails")]
    [InlineData("filter")]
    public void ATab_Builds_WhereSomethingElseShowsTheChange(string state)
    {
        using var t = Open(out var bridge);
        var settings = t.Field<Settings>("_settings");
        try
        {
            switch (state)
            {
                case "preview": settings.PreviewPane = true; t.MarkDirty(); break;
                case "glow": settings.Glow = true; t.MarkDirty(); break;
                case "zebra": settings.Zebra = true; t.MarkDirty(); break;
                case "brief": t.Press(KeyCode.F2, KeyModifiers.Ctrl); break;
                case "thumbnails": t.Press(KeyCode.F3, KeyModifiers.Ctrl); break;
                case "filter": t.Press(KeyCode.Digit1); break;
            }
            t.Session.PumpFrames(3);
            int builds = Builds(t);
            t.Session.Window.PressKey(KeyCode.Tab);
            t.Session.PumpFrames(2);
            Assert.Equal('R', Active(t));
            Assert.True(Builds(t) > builds, $"a Tab with the {state} did not build");
            // The preview reads its file off the UI thread: one landing between the two frames
            // compared would tell them apart for a reason of its own.
            if (state != "preview") AssertIsAFullBuild(t, $"after a Tab with the {state}", bridge);
        }
        finally { (settings.PreviewPane, settings.Glow, settings.Zebra) = (false, false, false); }
    }

    /// <summary>With an overlay up the overlay keeps the keys, Tab included; the focus moved into the
    /// other pane still makes it the active one, and that builds.</summary>
    [Fact]
    public void AFocusMoveIntoTheOtherPaneWithAnOverlayUp_Builds()
    {
        using var t = Open(out var bridge);
        t.Press(KeyCode.F2, KeyModifiers.Alt);   // the drive picker, for the right pane
        t.Session.PumpFrames(2);
        Assert.NotNull(t.Field<char?>("_drivePicker"));
        int builds = Builds(t);
        Pane(t, 'R').Focus();
        t.Session.PumpFrames(2);
        Assert.Equal('R', Active(t));
        Assert.True(Builds(t) > builds, "a focus move with the drive picker up did not build");
        AssertIsAFullBuild(t, "after a focus move with the drive picker up", bridge);
    }

    // ── what the window shows ────────────────────────────────────────────

    /// <summary>What the window shows now, then after a build of the window and every part, which
    /// must match: the elements, the reader's tree and focus as the bridge holds them and as a fresh
    /// tree has them, the window's title, and the pixels.</summary>
    private static void AssertIsAFullBuild(DiffViewTests.Fixture t, string when, HeadlessAccessibilityBridge bridge)
    {
        string kept = Sig(t.Root), keptTitle = t.Session.Window.Window.Title;
        string keptTree = Tree(t.Session.Window.AccessibilityTree);
        string keptReader = Tree(bridge.CurrentTree!) + "focus=" + bridge.FocusedNode?.Name;
        byte[] keptPx = Pixels(t);
        typeof(CommanderApp).GetMethod("MarkDirty", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, Type.EmptyTypes)!
            .Invoke(t.App, null);
        t.Session.PumpFrames(2);
        Same(kept, Sig(t.Root), $"the window {when}");
        Same(keptTree, Tree(t.Session.Window.AccessibilityTree), $"the accessibility tree {when}");
        Same(keptReader, Tree(bridge.CurrentTree!) + "focus=" + bridge.FocusedNode?.Name, $"the reader's tree {when}");
        Assert.Equal(t.Session.Window.Window.Title, keptTitle);
        Assert.True(keptPx.AsSpan().SequenceEqual(Pixels(t)), $"the pixels {when} are not what a full build draws");
    }

    private static void Same(string kept, string full, string what)
    {
        if (kept == full) return;
        var xl = kept.Split('\n'); var yl = full.Split('\n');
        for (int l = 0; l < Math.Max(xl.Length, yl.Length); l++)
            if (l >= xl.Length || l >= yl.Length || xl[l] != yl[l])
                throw new Xunit.Sdk.XunitException($"{what} is not what a full build makes, line {l}:\n"
                    + $"  live: {(l < xl.Length ? xl[l] : "<none>")}\n  full: {(l < yl.Length ? yl[l] : "<none>")}");
    }

    private static byte[] Pixels(DiffViewTests.Fixture t)
    {
        using var image = t.Session.Window.CapturePixels();
        using var pixmap = image.PeekPixels();
        return pixmap.GetPixelSpan().ToArray();
    }

    /// <summary><see cref="CursorNoBuildTests.Sig"/>'s walk, with each text's ink, each box's shadows
    /// and each element's selected state.</summary>
    private static string Sig(Element root)
    {
        var sb = new StringBuilder();
        void Walk(Element el, int depth)
        {
            if (el.Parent is ScrollViewElement { } owner && owner.GetType().Name.StartsWith("VirtualListElement", StringComparison.Ordinal)
                && owner.Children.Count > 0 && ReferenceEquals(owner.Children[0], el))
            {
                sb.Append(' ', depth).Append("spacer\n");
                return;
            }
            sb.Append(' ', depth).Append(el.GetType().Name);
            if (el is TextElement text) sb.Append(" text=").Append(text.Content).Append(" ink=").Append(text.ResolvedInherited.TextColor);
            if (el is BoxElement b) sb.Append(" bg=").Append(b.BackgroundColor).Append(" border=").Append(b.BorderColor)
                .Append(" shadows=").Append(b.BoxShadows?.Count ?? 0);
            if (el.IsFocused) sb.Append(" focused");
            if (el.AccessibleSelected is { } sel) sb.Append(" selected=").Append(sel);
            if (el is VirtualListElement<CommanderApp.PaneRowItem> list)
                sb.Append(" selection=").Append(list.SelectedIndex).Append(" highlight=").Append(list.SelectionHighlight.HasValue);
            if (el is ScrollViewElement sv) sb.Append(FormattableString.Invariant($" scroll={sv.ScrollOffsetX:0.##},{sv.ScrollOffsetY:0.##}"));
            sb.Append(" op=").Append(el.Opacity.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            var box = el.Layout.AbsoluteBorderBox;
            sb.Append(FormattableString.Invariant($" @{box.X:0.##},{box.Y:0.##} {box.Width:0.##}x{box.Height:0.##}"));
            sb.Append('\n');
            foreach (var child in el.Children) Walk(child, depth + 1);
        }
        Walk(root, 0);
        return sb.ToString();
    }

    private static string Tree(AccessibilityNode root)
    {
        var sb = new StringBuilder();
        void Walk(AccessibilityNode n, int depth)
        {
            sb.Append(' ', depth).Append(n.Role).Append(" name=").Append(n.Name).Append(" selected=").Append(n.IsSelected)
                .Append(" focused=").Append(n.IsFocused).Append(" current=").Append(n.CurrentItem)
                .Append(FormattableString.Invariant($" @{n.BoundingRect.X:0.##},{n.BoundingRect.Y:0.##} {n.BoundingRect.Width:0.##}x{n.BoundingRect.Height:0.##}"))
                .Append('\n');
            foreach (var c in n.Children) Walk(c, depth + 1);
        }
        Walk(root, 0);
        return sb.ToString();
    }
}
