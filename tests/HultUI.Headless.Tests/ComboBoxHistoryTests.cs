using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The combo box's history list: the open keys, the keys an open list takes and the ones it lets
/// through, the filter, the drop button and the rows under the pointer, what a reader is told,
/// and a list that closes when the field loses the focus or the window the foreground. Focus
/// stays in the field throughout.
/// </summary>
public sealed class ComboBoxHistoryTests
{
    private static readonly string[] Entries =
    [
        "/home/ada", "/usr/local/bin", "/opt/tools", "/root/books",
        "/srv/FOO", "/tmp", "/var/log", "/Users/zoo",
    ];

    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(500, 400);
        public readonly ComboBoxElement Combo;
        public readonly ButtonElement Next = Button.New("Next");
        public readonly List<KeyCode> AncestorKeys = [];
        public int Changed;

        public Rig(string text = "", IReadOnlyList<string>? history = null)
        {
            Combo = ComboBox.New(text).History(history ?? Entries).OnTextChanged(_ => Changed++).Width(Dimension.Px(300));
            Session.Window.SetRoot(Flex.Column().Padding(new Thickness(20)).OnKeyDown(e => AncestorKeys.Add(e.Key))
                .Children(Combo, Next));
            Session.PumpFrame();
            Combo.Focus();
            Session.PumpFrame();
        }

        public HeadlessWindow Window => Session.Window;

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrame();
        }

        public ComboListElement List => Assert.IsType<ComboListElement>(Assert.Single(Window.OverlayContents));

        public IReadOnlyList<string> Rows =>
            List.List.Items.Select(r => r.Label).ToList();

        public (float X, float Y) RowPoint(int index)
        {
            var box = List.List.WindowBorderBox;
            var row = List.List.ItemRect(index);
            return (box.X + 20, box.Y + row.Y + row.Height / 2);
        }

        public (float X, float Y) DropButton
        {
            get
            {
                var box = Combo.Layout.AbsoluteContentBox;
                return (box.Right - Combo.ResolvedInherited.FontSize / 2, box.Y + box.Height / 2);
            }
        }

        public void Dispose() => Session.Dispose();
    }

    [Fact]
    public void AltDown_Opens_WithTheFirstEntryHighlighted_AndF4Closes()
    {
        using var rig = new Rig();

        rig.Press(KeyCode.Down, KeyModifiers.Alt);

        Assert.Equal(ComboListKind.History, rig.Combo.OpenList);
        Assert.Equal(0, rig.Combo.HighlightedIndex);
        Assert.Equal(Entries[0], rig.Combo.HighlightedText);
        Assert.True(rig.Combo.AccessibleExpanded);
        var node = rig.Window.FindByRole(AccessibilityRole.ComboBox);
        Assert.NotNull(node);
        Assert.True(node.Node.Expanded);
        Assert.Equal(Entries, rig.Rows);

        rig.Press(KeyCode.F4);

        Assert.False(rig.Combo.IsOpen);
        Assert.False(rig.Combo.AccessibleExpanded);
        Assert.Empty(rig.Window.OverlayContents);
        Assert.Empty(rig.AncestorKeys);
    }

    [Fact]
    public void DownDownEnter_TakesTheEntry_AndTheEnterStopsAtTheField()
    {
        using var rig = new Rig();
        rig.Press(KeyCode.Down, KeyModifiers.Alt);

        rig.Press(KeyCode.Down);
        rig.Press(KeyCode.Down);
        rig.Press(KeyCode.Enter);

        Assert.Equal(Entries[2], rig.Combo.Text);
        Assert.Equal(Entries[2].Length, rig.Combo.CursorPosition);
        Assert.False(rig.Combo.HasSelection);
        Assert.False(rig.Combo.IsOpen);
        Assert.Equal(1, rig.Changed);
        Assert.Empty(rig.AncestorKeys);
        Assert.True(rig.Combo.IsFocused);

        rig.Combo.Undo();
        Assert.Equal("", rig.Combo.Text);
    }

    [Fact]
    public void UpAndDown_WrapAround_AndPageDownStopsAtTheEnd()
    {
        using var rig = new Rig();
        rig.Combo.MaxVisibleRows = 4;
        rig.Press(KeyCode.Down, KeyModifiers.Alt);

        rig.Press(KeyCode.Up);
        Assert.Equal(7, rig.Combo.HighlightedIndex);
        rig.Press(KeyCode.Down);
        Assert.Equal(0, rig.Combo.HighlightedIndex);
        rig.Press(KeyCode.PageDown);
        Assert.Equal(3, rig.Combo.HighlightedIndex);
        rig.Press(KeyCode.PageDown);
        rig.Press(KeyCode.PageDown);
        Assert.Equal(7, rig.Combo.HighlightedIndex);
        rig.Press(KeyCode.PageUp);
        Assert.Equal(4, rig.Combo.HighlightedIndex);
        Assert.Equal(4, rig.List.List.SelectedIndex);
        Assert.Empty(rig.AncestorKeys);
    }

    [Fact]
    public void ANewButEqualHistory_KeepsTheHighlightedEntry_AndAShorterOneKeepsItWhereListed()
    {
        using var rig = new Rig();
        rig.Press(KeyCode.Down, KeyModifiers.Alt);
        rig.Press(KeyCode.Down);
        rig.Press(KeyCode.Down);

        rig.Combo.History = Entries.ToArray();
        Assert.Equal(2, rig.Combo.HighlightedIndex);

        rig.Combo.History = Entries[1..];
        Assert.Equal(Entries[2], rig.Combo.HighlightedText);
        Assert.Equal(1, rig.Combo.HighlightedIndex);

        rig.Combo.History = Entries[3..];
        Assert.Equal(0, rig.Combo.HighlightedIndex);
    }

    [Fact]
    public void Escape_ClosesTheList_AndASecondEscapeReachesTheAncestor()
    {
        using var rig = new Rig();
        rig.Press(KeyCode.Down, KeyModifiers.Alt);

        rig.Press(KeyCode.Escape);
        Assert.False(rig.Combo.IsOpen);
        Assert.Empty(rig.AncestorKeys);

        rig.Press(KeyCode.Escape);
        Assert.Equal([KeyCode.Escape], rig.AncestorKeys);
    }

    [Fact]
    public void UpAndDown_WithTheListClosed_ReachTheAncestor_AndOpenNothing()
    {
        using var rig = new Rig();

        rig.Press(KeyCode.Up);
        rig.Press(KeyCode.Down);

        Assert.False(rig.Combo.IsOpen);
        Assert.Empty(rig.Window.OverlayContents);
        Assert.Equal([KeyCode.Up, KeyCode.Down], rig.AncestorKeys);
    }

    [Fact]
    public void TheList_IsFilteredByWhatIsTyped()
    {
        using var rig = new Rig();
        rig.Window.TypeText("oo");
        rig.Session.PumpFrame();

        rig.Press(KeyCode.Down, KeyModifiers.Alt);
        Assert.Equal(["/opt/tools", "/root/books", "/srv/FOO", "/Users/zoo"], rig.Rows);

        // Typing while it is open filters it again.
        rig.Window.TypeText("k");
        rig.Session.PumpFrame();
        Assert.Equal(["/root/books"], rig.Rows);

        // A value that matches nothing closes it, and opens nothing.
        rig.Window.TypeText("x");
        rig.Session.PumpFrame();
        Assert.False(rig.Combo.IsOpen);
        Assert.False(rig.Combo.OpenHistory());
        Assert.Empty(rig.Window.OverlayContents);
    }

    [Fact]
    public void StartsWith_MatchesTheStart_IgnoringCase()
    {
        using var rig = new Rig("/u");
        rig.Combo.HistoryFilter = ComboFilter.StartsWith;

        Assert.True(rig.Combo.OpenHistory());
        rig.Session.PumpFrame();

        Assert.Equal(["/usr/local/bin", "/Users/zoo"], rig.Rows);
    }

    [Fact]
    public void AWhollySelectedValue_ShowsEveryEntry()
    {
        using var rig = new Rig("oo");
        rig.Combo.SelectAll();

        rig.Press(KeyCode.Down, KeyModifiers.Alt);

        Assert.Equal(Entries, rig.Rows);
    }

    [Fact]
    public void TheDropButton_TogglesTheList_WithoutMovingTheCaret()
    {
        using var rig = new Rig("/srv");
        rig.Combo.CursorPosition = 2;
        var (x, y) = rig.DropButton;

        rig.Window.Click(x, y);
        rig.Session.PumpFrame();
        Assert.True(rig.Combo.IsOpen);
        Assert.Equal(2, rig.Combo.CursorPosition);
        Assert.False(rig.Combo.HasSelection);

        rig.Window.Click(x, y);
        rig.Session.PumpFrame();
        Assert.False(rig.Combo.IsOpen);
        Assert.Equal(2, rig.Combo.CursorPosition);
        Assert.True(rig.Combo.IsFocused);
    }

    [Fact]
    public void AClickOnARow_TakesIt_AndAClickElsewhereClosesTheList()
    {
        using var rig = new Rig();
        rig.Press(KeyCode.Down, KeyModifiers.Alt);
        var (x, y) = rig.RowPoint(3);

        rig.Window.MoveMouse(x, y);
        rig.Session.PumpFrame();
        Assert.Equal(3, rig.Combo.HighlightedIndex);
        rig.Window.Click(x, y);
        rig.Session.PumpFrame();

        Assert.Equal(Entries[3], rig.Combo.Text);
        Assert.False(rig.Combo.IsOpen);
        Assert.True(rig.Combo.IsFocused);

        rig.Press(KeyCode.Down, KeyModifiers.Alt);
        Assert.True(rig.Combo.IsOpen);
        rig.Window.Click(rig.Next);
        rig.Session.PumpFrame();
        Assert.False(rig.Combo.IsOpen);
        Assert.Empty(rig.Window.OverlayContents);
    }

    [Fact]
    public void EachHighlight_IsAnnouncedToAReader()
    {
        AccessibilityClients.Force = true;
        try
        {
            using var rig = new Rig();
            var bridge = rig.Window.InstallAccessibilityBridge();
            rig.Session.PumpFrame();

            rig.Press(KeyCode.Down, KeyModifiers.Alt);
            rig.Press(KeyCode.Down);

            Assert.Equal([Entries[0], Entries[1]], bridge.Announcements.Select(a => a.Text));
            Assert.All(bridge.Announcements, a => Assert.Equal(AnnouncementPoliteness.Polite, a.Politeness));
        }
        finally
        {
            AccessibilityClients.Force = null;
        }
    }

    [Fact]
    public void AnEntryWithAnUndecodableByte_IsShownThroughTheFieldsRuns()
    {
        using var session = HeadlessSession.Create(500, 400, options: HeadlessOptions.DeterministicRecording());
        var combo = ComboBox.New().History(["caf\uDCE9"]).FindAtomicRuns(Escapes).Width(Dimension.Px(300));
        session.Window.SetRoot(Flex.Column().Padding(new Thickness(20)).Children(combo));
        session.PumpFrame();
        combo.Focus();
        Assert.True(combo.OpenHistory());
        session.PumpFrames(2);

        var list = Assert.IsType<ComboListElement>(Assert.Single(session.Window.OverlayContents));
        Assert.Equal(@"caf\xE9", list.LabelAt(0));
        Assert.Contains(session.Window.RenderLog.Named("DrawText"), o => o.Args.Contains(@"""caf\\xE9"""));
        Assert.DoesNotContain(session.Window.RenderLog.Named("DrawText"), o => o.Args.Contains("\uDCE9"));
    }

    [Fact]
    public void WhileComposing_TheListKeysDoNothing_AndEnterReachesTheAncestor()
    {
        using var rig = new Rig();
        rig.Window.Compose("ni");
        rig.Session.PumpFrame();
        Assert.True(rig.Combo.IsComposing);

        rig.Press(KeyCode.Down, KeyModifiers.Alt);
        Assert.False(rig.Combo.IsOpen);
        rig.Press(KeyCode.Enter);
        rig.Press(KeyCode.Escape);

        Assert.False(rig.Combo.IsOpen);
        Assert.Contains(KeyCode.Enter, rig.AncestorKeys);
    }

    [Fact]
    public void LosingTheForeground_ClosesTheList_AndKeepsTheText()
    {
        using var rig = new Rig("/tmp");
        rig.Combo.CursorPosition = 2;
        rig.Combo.SelectAll();
        rig.Combo.CursorPosition = 3;
        rig.Press(KeyCode.F4);
        Assert.True(rig.Combo.IsOpen);

        rig.Window.Deactivate();
        rig.Session.PumpFrame();

        Assert.False(rig.Combo.IsOpen);
        Assert.False(rig.Combo.AccessibleExpanded);
        Assert.Empty(rig.Window.OverlayContents);
        Assert.Equal("/tmp", rig.Combo.Text);
        Assert.Equal(3, rig.Combo.CursorPosition);
    }

    [Fact]
    public void AReadersExpand_OpensTheHistory_AndCollapseClosesIt()
    {
        using var rig = new Rig();
        var router = new AccessibilityActionRouter(rig.Window.Window);

        router.ExpandCollapseElement(rig.Combo.Id, expand: true);
        router.DrainPendingActions();
        rig.Session.PumpFrame();
        Assert.Equal(ComboListKind.History, rig.Combo.OpenList);
        Assert.True(rig.Combo.AccessibleExpanded);
        Assert.True(rig.Combo.IsFocused);   // a click would have moved the caret; Expand opens the list

        router.ExpandCollapseElement(rig.Combo.Id, expand: false);
        router.DrainPendingActions();
        rig.Session.PumpFrame();
        Assert.False(rig.Combo.IsOpen);
        Assert.False(rig.Combo.AccessibleExpanded);
    }

    [Fact]
    public void AReadersExpand_WithNoHistory_OpensNothing()
    {
        using var rig = new Rig(history: []);
        var router = new AccessibilityActionRouter(rig.Window.Window);

        router.ExpandCollapseElement(rig.Combo.Id, expand: true);
        router.DrainPendingActions();
        rig.Session.PumpFrame();

        Assert.False(rig.Combo.IsOpen);
        Assert.False(rig.Combo.AccessibleExpanded);
        Assert.Empty(rig.Window.OverlayContents);
    }

    [Fact]
    public void TheOpenList_IsAListOfItems_InTheAccessibilityTree()
    {
        using var rig = new Rig();
        rig.Window.InstallAccessibilityBridge();
        rig.Press(KeyCode.Down, KeyModifiers.Alt);
        rig.Session.PumpFrame();

        var list = rig.Window.FindByRole(AccessibilityRole.List);
        Assert.NotNull(list);
        Assert.Equal(Entries.Length, list.Node.Children.Count(c => c.Role == AccessibilityRole.ListItem));
        Assert.Equal(Entries[0], list.Node.Children.First(c => c.IsSelected == true).Name);
    }

    [Fact]
    public void TheDropButton_IsReservedOnlyWhileThereIsHistory()
    {
        using var rig = new Rig(history: []);
        float without = rig.Combo.Layout.AbsoluteContentBox.Width;
        Assert.Equal(0f, rig.Combo.TrailingReserve);

        rig.Combo.History = Entries;
        Assert.Equal(rig.Combo.ResolvedInherited.FontSize, rig.Combo.TrailingReserve);
        rig.Combo.ShowsDropButton = false;
        Assert.Equal(0f, rig.Combo.TrailingReserve);
        Assert.Equal(without, rig.Combo.Layout.AbsoluteContentBox.Width);
    }

    private static readonly Color EscapeColor = new(204, 51, 26);

    private static IReadOnlyList<AtomicRun>? Escapes(string value)
    {
        List<AtomicRun>? runs = null;
        for (int i = 0; i < value.Length; i++)
            if (value[i] is >= '\uDC80' and <= '\uDCFF')
                (runs ??= []).Add(new AtomicRun(i, 1, $"\\x{value[i] - 0xDC00:X2}", EscapeColor, TextDecoration.DottedUnderline));
        return runs;
    }
}
