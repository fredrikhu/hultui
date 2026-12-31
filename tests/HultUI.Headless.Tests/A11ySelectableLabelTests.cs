// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using HultUI.Testing;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A selectable label is a text to a screen reader: read by character, word and line, with what is selected
/// in it. It was its name and nothing more, so a reader read it whole or not at all, and could not tell what
/// the mouse, Shift with the arrows or Ctrl+A selected in it. A label that is not selectable is as it was.
/// </summary>
[Collection("KeyboardPlatform")]
public sealed class A11ySelectableLabelTests : IDisposable
{
    public A11ySelectableLabelTests() => AccessibilityClients.Force = true;

    public void Dispose() => AccessibilityClients.Force = null;

    private const float Exact = 0.01f;

    /// <summary>Words that wrap onto several lines in a box 160 wide.</summary>
    private const string Wrapping = "The quick brown fox jumps over the lazy dog and runs back into the dark wood";

    /// <summary>A real bridge, reported active whether or not a client listens.</summary>
    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge, IEagerItemsLimit, ITreeDiffBorrower
    {
        public int MaxEagerVirtualItems => AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(inner);
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    /// <summary>The labels in a column under a field, mounted, the refresh a mount leaves pending come and
    /// gone.</summary>
    private static void Mount(HeadlessSession session, params Element[] labels)
    {
        session.Window.SetRoot(Flex.Column(gap: 8).Padding(8).AlignItems(Core.Layout.AlignItems.FlexStart)
            .Children([TextInput.New("a field").AutomationId("field").Width(100f), .. labels]));
        Settle(session);
    }

    private static void Settle(HeadlessSession session)
    {
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
    }

    private static AccessibilityNode? Find(AccessibilityNode node, ElementId id)
    {
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    private static AccessibilityNode NodeOf(HeadlessAccessibilityBridge bridge, Element element) =>
        Find(bridge.CurrentTree!, element.Id) ?? throw new InvalidOperationException("no node for the element");

    /// <summary>What a reader on its own thread reads: the text, as the bridges read it.</summary>
    private static T Read<T>(HeadlessAccessibilityBridge bridge, Element element, Func<AccessibleText, T> read) =>
        OtherThread.Run(() => read(NodeOf(bridge, element).CurrentText!));

    private static (int Caret, int Start, int End) Told(HeadlessAccessibilityBridge bridge, Element label) =>
        Read(bridge, label, t => (t.Caret, t.SelectionStart, t.SelectionEnd));

    private static void AssertAsABuildWouldTell(HeadlessSession session, HeadlessAccessibilityBridge bridge) =>
        Assert.True(AccessibilityTreeDiffer.Diff(bridge.CurrentTree, session.Window.Window.BuildAccessibilityTree()).IsEmpty);

    /// <summary>The one change told since the diffs were cleared, that <paramref name="label"/>'s selection
    /// moved, with no tree built since <paramref name="trees"/>.</summary>
    private static void AssertOneSelectionTold(HeadlessSession session, HeadlessAccessibilityBridge bridge, Element label, int trees)
    {
        var change = Assert.Single(Assert.Single(bridge.Diffs).PropertyChanged);
        Assert.Equal((AccessibilityProperties.TextSelection, label.Id), (change.PropertyName, change.Node.ElementId));
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        bridge.ClearDiffs();
    }

    // ── The text ──

    [Fact]
    public void ASelectableLabel_IsReadByWordAndByTheLinesDrawn()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New(Wrapping).Selectable().Width(160f);
        Mount(session, label);

        var drawn = label.DrawnParagraph!.Lines;
        Assert.True(drawn.Count >= 3, $"{drawn.Count} lines");
        Assert.Equal((AccessibilityRole.Label, Wrapping), (NodeOf(bridge, label).Role, NodeOf(bridge, label).Name));
        Read(bridge, label, text =>
        {
            Assert.Equal(Wrapping, text.Text);
            Assert.True(text.IsReadOnly);
            Assert.False(text.HasSelection);
            // The second word, and the lines where the label breaks them.
            var (start, end) = text.WordRange(5);
            Assert.Equal("quick", text.Text[start..end].TrimEnd());
            Assert.Equal(drawn.Select(l => l.Start), Enumerable.Range(0, text.LineCount).Select(text.LineStart));
            return 0;
        });
        AssertAsABuildWouldTell(session, bridge);
    }

    [Fact]
    public void ALabelThatIsNotSelectable_IsItsNameAlone()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("plain words");
        Mount(session, label);

        var node = NodeOf(bridge, label);
        Assert.Equal("plain words", node.Name);
        Assert.False(node.OffersText);
        Assert.False(node.TakesSelection);
        Assert.Null(node.CurrentText);
    }

    [Fact]
    public void ALabelMadeSelectable_AndPlainAgain_OffersItsTextAndTakesItBack()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("some words");
        Mount(session, label);
        Assert.False(NodeOf(bridge, label).OffersText);

        label.Selectable = true;
        Settle(session);
        Assert.Equal("some words", Read(bridge, label, t => t.Text));
        Assert.True(NodeOf(bridge, label).TakesSelection);
        AssertAsABuildWouldTell(session, bridge);

        label.Selectable = false;
        Settle(session);
        Assert.False(NodeOf(bridge, label).OffersText);
        AssertAsABuildWouldTell(session, bridge);
    }

    [Fact]
    public void NewWords_AreToldAsTheNameAndTheText()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("first words").Selectable();
        Mount(session, label);
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        label.Content = "other words, and more";
        Settle(session);

        var told = bridge.Diffs.SelectMany(d => d.PropertyChanged).Where(c => c.Node.ElementId == label.Id)
            .Select(c => c.PropertyName).Where(p => p is AccessibilityProperties.Name or AccessibilityProperties.Text).ToList();
        Assert.Equal([AccessibilityProperties.Name, AccessibilityProperties.Text], told);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal("other words, and more", Read(bridge, label, t => t.Text));
        Assert.Equal("other words, and more", NodeOf(bridge, label).Name);
        AssertAsABuildWouldTell(session, bridge);
    }

    [Fact]
    public void ALabelRebuilt_KeepsWhatIsSelectedInIt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("some words").Selectable();
        Mount(session, label);
        session.Window.Click(label);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        Settle(session);
        Assert.Equal((10, 0, 10), Told(bridge, label));

        label.PatchFrom(TextB.New("some words").Selectable());
        Settle(session);
        Assert.Equal((10, 0, 10), Told(bridge, label));
        AssertAsABuildWouldTell(session, bridge);
    }

    [Fact]
    public void ASelectableLabelsLinks_AreItsChildrenAsBefore()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("Read the guide first").Selectable().Links([new TextLink(9, 5, "guide")], _ => { });
        Mount(session, label);

        var node = NodeOf(bridge, label);
        Assert.Equal("guide", Assert.Single(node.Children).Name);
        Assert.Equal("Read the guide first", Read(bridge, label, t => t.Text));
    }

    // ── What is selected ──

    [Fact]
    public void TheMousesSelection_IsTold_WithNoTreeBuilt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("some words to select").Selectable();
        Mount(session, label);
        session.Window.Click(label);
        Settle(session);
        var box = label.Layout.AbsoluteContentBox;
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.MouseDown(box.X + 0.5f, box.Y + box.Height / 2);
        session.Window.MoveMouse(box.Right - 0.5f, box.Y + box.Height / 2);
        session.PumpFrame();
        AssertOneSelectionTold(session, bridge, label, trees);
        Assert.Equal((20, 0, 20), Told(bridge, label));

        // Held, and back to the start: the selection is gone, and the caret is where the drag ended.
        session.Window.MoveMouse(box.X + 0.5f, box.Y + box.Height / 2);
        session.PumpFrame();
        AssertOneSelectionTold(session, bridge, label, trees);
        Assert.Equal((0, 0, 0), Told(bridge, label));
        session.Window.MouseUp(box.X + 0.5f, box.Y + box.Height / 2);
        session.PumpFrame();
        Assert.Empty(bridge.Diffs);
        AssertAsABuildWouldTell(session, bridge);
    }

    [Fact]
    public void TheKeyboardsSelection_IsTold_AndThatItIsGoneWithTheFocus()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("some words").Selectable();
        Mount(session, label);
        label.Focus();
        Settle(session);
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        AssertOneSelectionTold(session, bridge, label, trees);
        Assert.Equal((1, 0, 1), Told(bridge, label));

        session.Window.PressKey(KeyCode.End, KeyModifiers.Shift);
        session.PumpFrame();
        AssertOneSelectionTold(session, bridge, label, trees);
        Assert.Equal((10, 0, 10), Told(bridge, label));

        // Already all of it: nothing to tell.
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.Empty(bridge.Diffs);

        ((Element)session.Window.FindByAutomationId("field")!.Element).Focus();
        session.PumpFrame();
        Assert.Contains(bridge.Diffs.SelectMany(d => d.PropertyChanged),
            c => c.PropertyName == AccessibilityProperties.TextSelection && c.Node.ElementId == label.Id);
        Assert.False(Read(bridge, label, t => t.HasSelection));
        AssertAsABuildWouldTell(session, bridge);
    }

    [Fact]
    public void WithNoReader_NothingIsMadeForOne()
    {
        AccessibilityClients.Force = false;
        using var session = HeadlessSession.Create(600, 400);
        var label = TextB.New("some words").Selectable();
        Mount(session, label);
        int trees = session.Window.AccessibilityTreesBuilt;
        session.Window.Click(label);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        Settle(session);
        Assert.Equal("some words", label.SelectedText);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal(0, label.ReaderLinesMeasured);
    }

    // ── A group's labels ──

    private static (TextElement[] Lines, TextSelectionGroup Group) Lines(params string[] words)
    {
        var group = new TextSelectionGroup();
        group.Bind("lines", words.Length, i => words[i]);
        return ([.. words.Select((w, i) => (TextElement)TextB.New(w).Selectable().SelectionGroup(group, i))], group);
    }

    [Fact]
    public void AGroupsLabels_EachTellTheirShare_AndTheCaretWhereItIs()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (lines, group) = Lines("line one", "line two", "line three");
        Mount(session, lines);
        lines[0].Focus();
        Settle(session);
        int trees = session.Window.AccessibilityTreesBuilt;

        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.Window.PressKey(KeyCode.Down, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal((1, 1), (group.FocusIndex, group.FocusOffset));
        Assert.Equal((-1, 0, 8), Told(bridge, lines[0]));
        Assert.Equal((1, 0, 1), Told(bridge, lines[1]));
        Assert.Equal((-1, 0, 0), Told(bridge, lines[2]));

        session.Window.PressKey(KeyCode.Up, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal((1, 0, 1), Told(bridge, lines[0]));
        Assert.Equal((-1, 0, 0), Told(bridge, lines[1]));
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        AssertAsABuildWouldTell(session, bridge);

        // The app clears it: told by the frame that paints them without it.
        group.Clear();
        foreach (var line in lines) line.MarkPaintDirty();
        session.PumpFrames(2);
        Assert.False(Read(bridge, lines[0], t => t.HasSelection));
        AssertAsABuildWouldTell(session, bridge);
    }

    /// <summary>The window copies a group's selection, and knew a group only from a press in it: one reached
    /// by Tab was selected in, and Ctrl+C copied nothing.</summary>
    [Fact]
    public void AGroupReachedByTab_IsSelectedInAndCopied()
    {
        using var session = HeadlessSession.Create(600, 400);
        var (lines, _) = Lines("line one", "line two");
        Mount(session, lines);
        session.Window.Click((Element)session.Window.FindByAutomationId("field")!.Element);
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.Same(lines[0], session.Window.Window.FocusedElement);

        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.C, KeyModifiers.Ctrl);
        Assert.Equal("line one\nline two", session.Window.Clipboard.Text);
    }

    /// <summary>One selection at a time: the group last selected in is the one that is copied. Shift alone
    /// selects nothing, so it takes nothing from the other.</summary>
    [Fact]
    public void ASelectionInAnotherGroup_TakesTheFirstOnesAway_AndShiftAloneDoesNot()
    {
        using var session = HeadlessSession.Create(600, 400);
        var (first, one) = Lines("line one", "line two");
        var (second, two) = Lines("other one", "other two");
        Mount(session, [.. first, .. second]);
        first[0].Focus();
        session.PumpFrame();
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.PumpFrame();
        second[0].Focus();
        session.PumpFrame();

        session.Window.PressKey(KeyCode.ShiftLeft, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.True(one.HasSelection);
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.False(one.HasSelection);
        Assert.True(two.HasSelection);
        session.Window.PressKey(KeyCode.C, KeyModifiers.Ctrl);
        Assert.Equal("o", session.Window.Clipboard.Text);
    }

    // ── A reader's selection ──

    [Fact]
    public void AReadersSelection_IsTheLabels_AndCtrlCCopiesIt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("some words").Selectable();
        Mount(session, label);
        var router = (IAccessibilityEditActions)session.Window.InstallActionRouter();

        router.SetSelection(label.Id, 5, 10);
        Settle(session);
        Assert.Equal("words", label.SelectedText);
        Assert.Equal((10, 5, 10), Told(bridge, label));
        Assert.Same(label, session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.C, KeyModifiers.Ctrl);
        Assert.Equal("words", session.Window.Clipboard.Text);

        // The caret alone, past the end: held to it.
        router.SetSelection(label.Id, 99, 99);
        Settle(session);
        Assert.Equal((10, 0, 0), Told(bridge, label));
    }

    [Fact]
    public void AReadersCaret_TakesNoFocus()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("some words").Selectable();
        Mount(session, label);
        var field = (Element)session.Window.FindByAutomationId("field")!.Element;
        field.Focus();
        Settle(session);

        ((IAccessibilityEditActions)session.Window.InstallActionRouter()).SetSelection(label.Id, 5, 5);
        Settle(session);
        Assert.Equal((5, 0, 0), Told(bridge, label));
        Assert.Same(field, session.Window.Window.FocusedElement);
    }

    [Fact]
    public void AReadersSelection_InOneOfAGroupsLabels_IsTheGroups()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (lines, group) = Lines("line one", "line two");
        Mount(session, lines);

        ((IAccessibilityEditActions)session.Window.InstallActionRouter()).SetSelection(lines[1].Id, 5, 8);
        Settle(session);
        Assert.Equal("two", group.SelectedText);
        Assert.Equal((8, 5, 8), Told(bridge, lines[1]));
        Assert.Equal((-1, 0, 0), Told(bridge, lines[0]));
        session.Window.PressKey(KeyCode.C, KeyModifiers.Ctrl);
        Assert.Equal("two", session.Window.Clipboard.Text);
    }

    [Fact]
    public void AReadersSelection_StaysOffTheMiddleOfAPair_AndAPlainLabelTakesNone()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var pair = TextB.New("a\U0001F600b").Selectable();
        var plain = TextB.New("plain");
        Mount(session, pair, plain);
        var router = (IAccessibilityEditActions)session.Window.InstallActionRouter();

        router.SetSelection(pair.Id, 2, 4);
        router.SetSelection(plain.Id, 0, 3);
        Settle(session);
        Assert.Equal("\U0001F600b", pair.SelectedText);
        Assert.False(plain.HasSelection);
    }

    // ── Where the characters are ──

    private static void AssertNear(Rect expected, Rect actual)
    {
        Assert.Equal(expected.X, actual.X, Exact);
        Assert.Equal(expected.Y, actual.Y, Exact);
        Assert.Equal(expected.Width, actual.Width, Exact);
        Assert.Equal(expected.Height, actual.Height, Exact);
    }

    /// <summary>The box a line a character on screen is in: what the label draws and hit-tests with.</summary>
    private static Rect Drawn(TextElement label, int offset)
    {
        var paragraph = label.DrawnParagraph!;
        int line = paragraph.LineOf(offset);
        var box = paragraph.Lines[line];
        var content = label.WindowContentBox;
        float x0 = paragraph.CaretX(line, offset), x1 = paragraph.CaretX(line, offset + 1);
        return new Rect(content.X + x0, content.Y + box.OffsetY, x1 - x0, box.Height);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void ACharactersBox_IsWhereItIsDrawn_OnceItsLineIsMeasured(float scale)
    {
        using var session = HeadlessSession.Create(600, 400, scale: scale);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New(Wrapping).Selectable().Width(160f);
        Mount(session, label);
        Assert.Equal(0, label.ReaderLinesMeasured);   // no reader has asked where anything is

        // The first ask, on the reader's thread, is answered from the line's own box, which is right for the
        // line and near for the character.
        int second = label.DrawnParagraph!.Lines[1].Start;
        var first = Read(bridge, label, t => t.Geometry!.CharacterBounds(t, second + 2));
        Assert.Equal(Drawn(label, second + 2).Y, first.Y, Exact);
        Assert.InRange(first.X, label.WindowContentBox.X, label.WindowContentBox.Right);
        session.PumpFrame();
        Assert.Equal(1, label.ReaderLinesMeasured);
        AssertNear(Drawn(label, second + 2), Read(bridge, label, t => t.Geometry!.CharacterBounds(t, second + 2)));

        // And back from the point to the character.
        var box = Drawn(label, second + 2);
        Assert.Equal(second + 2, Read(bridge, label, t => t.OffsetAt(new Point(box.X + box.Width / 2, box.Y + box.Height / 2))));
        Assert.Equal(1, label.ReaderLinesMeasured);
    }

    [Fact]
    public void ARangeOverLines_IsABoxALine_FromTheFirstAsk()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New(Wrapping).Selectable().Width(160f);
        Mount(session, label);

        var lines = label.DrawnParagraph!.Lines;
        var content = label.WindowContentBox;
        // A whole line's ends are its box's, measured or not.
        var boxes = Read(bridge, label, t => t.RangeBounds(0, lines[1].Start + lines[1].Length));
        Assert.Equal(2, boxes.Count);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(content.Y + lines[i].OffsetY, boxes[i].Y, Exact);
            Assert.Equal(lines[i].Height, boxes[i].Height, Exact);
        }
        // Ending at the second line's start, it does not reach into it.
        Assert.Single(Read(bridge, label, t => t.RangeBounds(2, lines[1].Start)));
    }

    [Fact]
    public void AScrolledLabel_IsWhereItIsSeen()
    {
        using var session = HeadlessSession.Create(400, 200);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New(string.Concat(Enumerable.Repeat(Wrapping + " ", 12))).Selectable().Width(160f).FlexShrink(0);
        var scroll = ScrollView.New().Width(200f).Height(100f).Children(Flex.Column().FlexShrink(0).Children(label));
        session.Window.SetRoot(scroll);
        Settle(session);
        Read(bridge, label, t => t.Geometry!.CharacterBounds(t, 0));
        session.PumpFrame();
        var before = Read(bridge, label, t => t.Geometry!.CharacterBounds(t, 0));
        AssertNear(Drawn(label, 0), before);

        scroll.ScrollOffsetY = 60f;
        Settle(session);
        var after = Read(bridge, label, t => t.Geometry!.CharacterBounds(t, 0));
        Assert.Equal(before.Y - 60f, after.Y, Exact);
        AssertNear(Drawn(label, 0), after);
    }

    [Fact]
    public void ALabelNeverDrawn_IsReadByItsLines_OnceAsked()
    {
        using var session = HeadlessSession.Create(400, 200);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New(Wrapping).Selectable().Width(160f).FlexShrink(0);
        session.Window.SetRoot(ScrollView.New().Width(200f).Height(100f).Children(
            Flex.Column().FlexShrink(0).Children(Box.New().Height(600f).FlexShrink(0), label)));
        Settle(session);
        Assert.Null(label.DrawnParagraph);   // far below the view: not painted

        Assert.Equal(Wrapping, Read(bridge, label, t => t.Text));
        session.PumpFrame();
        Assert.True(Read(bridge, label, t => t.LineCount) >= 3);
    }

    [Fact]
    public void ALabelCutToItsLines_OffersAllItsWords_AndTellsWhereTheDrawnOnesEnd()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New(Wrapping).Selectable().Width(160f).MaxLines(2);
        Mount(session, label);

        Assert.Equal(2, label.DrawnParagraph!.Lines.Count);
        Read(bridge, label, text =>
        {
            Assert.Equal(Wrapping, text.Text);
            Assert.Equal(2, text.LineCount);
            Assert.InRange(text.VisibleEnd, 1, Wrapping.Length);
            // The last character has no place of its own; its box is on the last line drawn.
            var last = text.Geometry!.CharacterBounds(text, Wrapping.Length - 1);
            Assert.InRange(last.Y, label.WindowContentBox.Y, label.WindowContentBox.Bottom);
            return 0;
        });
    }

    [Fact]
    public void AnEmptyLabel_IsReadWithoutAPlace()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var label = TextB.New("").Selectable().AccessibleName("Result");
        Mount(session, label);
        if (Find(bridge.CurrentTree!, label.Id) is null) return;   // nothing to read: not in the tree at all
        Read(bridge, label, text =>
        {
            Assert.Equal(0, text.Length);
            text.RangeBounds(0, 0);
            text.OffsetAt(new Point(20, 50));
            return 0;
        });
        session.PumpFrame();
    }

    // ── The bridges ──

    private sealed class Signals : IAtSpiSignals
    {
        public readonly List<string> Lines = [];
        private static string Short(string path) =>
            path.StartsWith(AtSpiConstants.AccessiblePathPrefix, StringComparison.Ordinal)
                ? path[AtSpiConstants.AccessiblePathPrefix.Length..] : "root";
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) => Lines.Add($"children-changed {Short(parentPath)}");
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) => Lines.Add($"property-change:{atSpiProperty} {Short(path)}");
        public void EmitValueChanged(string path, double value) => Lines.Add($"property-change:accessible-value {Short(path)}");
        public void EmitRoleChange(string path, uint role) => Lines.Add($"property-change:accessible-role {Short(path)}");
        public void EmitStateChanged(string path, string state, bool active) => Lines.Add($"state-changed:{state} {Short(path)} {(active ? 1 : 0)}");
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"text-changed:{(insert ? "insert" : "delete")} {Short(path)} {offset} {text}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"text-caret-moved {Short(path)} {offset}");
        public void EmitTextSelectionChanged(string path) => Lines.Add($"text-selection-changed {Short(path)}");
        public void EmitAnnouncement(string path, string text, int politeness) => Lines.Add($"announcement {Short(path)}");
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) => Lines.Add($"cache-add {Short(node.Path)}");
        public void EmitCacheRemove(string path) => Lines.Add($"cache-remove {Short(path)}");
    }

    [Fact]
    public void ATSPI_AKeysSelection_SendsTheCaretAndTheSelection_AndTheLabelHasAText()
    {
        using var session = HeadlessSession.Create(600, 400);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var label = TextB.New("some words").Selectable();
        var plain = TextB.New("plain");
        Mount(session, label, plain);
        IAtSpiTree tree = bridge;
        var published = tree.Find(AtSpiAccessible.PathFor(label.Id))!;
        Assert.Contains(AtSpiConstants.TextInterface, published.Interfaces);
        label.Focus();
        Settle(session);
        signals.Lines.Clear();

        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        ulong id = label.Id.Value;
        Assert.Equal([$"text-caret-moved {id} 1", $"text-selection-changed {id}"], signals.Lines);
        Assert.Equal((1, 0, 1), OtherThread.Run(() => (published.CurrentText!.Caret, published.CurrentText.SelectionStart, published.CurrentText.SelectionEnd)));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_AKeysSelection_RaisesOneSelectionChange_AndTheLabelHasATextPattern()
    {
        using var session = HeadlessSession.Create(600, 400);
        using var reader = HeadlessUiaReader.Install(session.Window);
        var label = TextB.New("some words").Selectable();
        Mount(session, label);
        label.Focus();
        Settle(session);
        reader.Clear();

        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal([new HeadlessUiaEvent(HeadlessUiaEventKind.Event, UiaInterop.UIA_Text_TextSelectionChangedEventId, label.Id)], reader.Raised);
        Assert.Equal((0, 1), OtherThread.Run(() => (reader.Node(label.Id)!.CurrentText!.SelectionStart, reader.Node(label.Id)!.CurrentText!.SelectionEnd)));

        reader.Clear();
        label.Content = "new words";
        Settle(session);
        Assert.Equal([UiaInterop.UIA_NamePropertyId, UiaInterop.UIA_Text_TextChangedEventId],
            reader.Raised.Where(e => e.Element == label.Id).Select(e => e.Id).Take(2));
    }
}
