// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using HultUI.Testing;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A move of the caret or the selection in the rich text editor builds no accessibility tree
/// (plan 17, round 4). The editor asked the window to rebuild for every caret move while a reader
/// listened: each arrow key built and diffed the whole tree, 79 KB a key beside 300 rows, and the
/// AT-SPI bridge made the whole document's text to read the caret from it (475 KB a key at 5,000
/// blocks). The window now takes the editor's new version of its text, puts it on the applied
/// tree's node in place and hands the bridges the move as a patch, as it does a list's selection
/// move; AT-SPI reads the caret from the version.
/// </summary>
public sealed class A11yTextCaretPatchTests : IDisposable
{
    // The editor tells a reader its caret only while one listens.
    public A11yTextCaretPatchTests() => AccessibilityClients.Force = true;

    public void Dispose() => AccessibilityClients.Force = null;

    /// <summary>A real bridge, reported active whether or not a client listens. Done with a diff when
    /// the call returns, as the bridge is, so the window lends it its diff for patches as it lends the
    /// bridge in an app (<see cref="ITreeDiffBorrower"/>).</summary>
    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge, IEagerItemsLimit, ITreeDiffBorrower
    {
        // The real bridge's number of items past which a list's are served on demand (UIA 200, AT-SPI 2,000).
        public int MaxEagerVirtualItems => AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(inner);
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    private static RichBlock P(string text) => RichBlock.Paragraph(text);

    private static RichDocument ShortDocument() => new([
        P("first paragraph of the text"),
        P("second paragraph, a little longer than the first one is"),
        P("third"),
    ]);

    /// <summary>A label and an editor (and <paramref name="before"/> above it), the editor focused
    /// with the caret at its start, the layout refresh the mount left pending come and gone.</summary>
    private static (RichTextEditorElement Editor, TextElement Label) Mount(HeadlessSession session,
        RichDocument? doc = null, Element? before = null)
    {
        var editor = RichTextEditor.New(doc ?? ShortDocument()).Width(300f).Height(150f);
        var label = TextB.New("status");
        var root = Flex.Column(gap: 8).Padding(8).Children(label);
        if (before is not null) root.AddChild(before);
        root.AddChild(editor);
        session.Window.SetRoot(root);
        session.PumpFrames(2);
        session.Window.Click(editor);
        session.PumpFrame();
        editor.State.Select(RichSelection.Caret(0, 0));
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        return (editor, label);
    }

    private static AccessibilityNode NodeOf(AccessibilityNode tree, Element element) =>
        Find(tree, element.Id) ?? throw new InvalidOperationException("no node for the element");

    private static AccessibilityNode? Find(AccessibilityNode node, ElementId id)
    {
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    [Fact]
    public void ACaretMove_BuildsNoTree_IsMarkedOnTheAppliedTree_AndIsToldOnce()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (editor, label) = Mount(session);
        var tree = bridge.CurrentTree!;
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Same(tree, bridge.CurrentTree);
        var patch = Assert.Single(bridge.Diffs);
        Assert.Empty(patch.Added);
        Assert.Empty(patch.Removed);
        Assert.Empty(patch.Reordered);
        var change = Assert.Single(patch.PropertyChanged);
        Assert.Equal(AccessibilityProperties.TextSelection, change.PropertyName);
        Assert.Same(NodeOf(tree, editor), change.Node);
        // The applied node carries the moved caret; the change's previous node the caret before.
        Assert.Equal(1, change.Node.Text!.Caret);
        Assert.Equal(0, change.Previous!.Text!.Caret);
        Assert.Equal(editor.Id, change.Previous.ElementId);

        // The next refresh compares against the marked tree: it does not tell the move again. (The
        // label's layout refresh brings it, in place.)
        bridge.ClearDiffs();
        int refreshes = session.Window.Window.AccessibilityLayoutRefreshesInPlace;
        label.Content += "!";
        session.PumpFrame();
        Assert.Equal(trees + 1, session.Window.AccessibilityTreesBuilt + session.Window.Window.AccessibilityLayoutRefreshesInPlace - refreshes);
        Assert.DoesNotContain(bridge.Diffs.SelectMany(d => d.PropertyChanged),
            c => c.PropertyName == AccessibilityProperties.TextSelection);
        Assert.Equal(1, NodeOf(bridge.CurrentTree!, editor).Text!.Caret);
    }

    [Fact]
    public void ASelection_TwoMovesInAFrame_AndAMoveThereAndBack_AreToldAsARebuildWouldTellThem()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (editor, _) = Mount(session);
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        var change = Assert.Single(Assert.Single(bridge.Diffs).PropertyChanged);
        Assert.Equal(AccessibilityProperties.TextSelection, change.PropertyName);
        var text = change.Node.Text!;
        Assert.Equal((2, 0, 2), (text.Caret, text.SelectionStart, text.SelectionEnd));

        // There and back in one frame: nothing moved, nothing to tell.
        bridge.ClearDiffs();
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.Window.PressKey(KeyCode.Left, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Empty(bridge.Diffs);

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    /// <summary>A character built and diffed the whole tree (86 KB a key beside 300 rows). It is
    /// told from the versions now, the text first and then the caret, as a diff lists them.</summary>
    [Fact]
    public void AnEditWithItsCaret_BuildsNoTree_AndIsToldAsADiffWouldTellIt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (editor, label) = Mount(session);
        var tree = bridge.CurrentTree!;
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.TypeText("x");
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Same(tree, bridge.CurrentTree);
        var patch = Assert.Single(bridge.Diffs);
        Assert.Equal([AccessibilityProperties.Text, AccessibilityProperties.TextSelection],
            patch.PropertyChanged.Select(c => c.PropertyName));
        var change = patch.PropertyChanged[0];
        Assert.Same(NodeOf(tree, editor), change.Node);
        Assert.StartsWith("xfirst paragraph", change.Node.Text!.Text, StringComparison.Ordinal);
        Assert.StartsWith("first paragraph", change.Previous!.Text!.Text, StringComparison.Ordinal);
        Assert.Equal(0, change.Previous.Text!.Caret);
        Assert.Equal(1, change.Node.Text!.Caret);

        // The next refresh compares against the marked tree: it does not tell the edit again.
        bridge.ClearDiffs();
        label.Content += "!";
        session.PumpFrame();
        Assert.DoesNotContain(bridge.Diffs.SelectMany(d => d.PropertyChanged),
            c => c.PropertyName is AccessibilityProperties.Text or AccessibilityProperties.TextSelection);
        Assert.True(AccessibilityTreeDiffer.Diff(bridge.CurrentTree, session.Window.Window.BuildAccessibilityTree()).IsEmpty);
    }

    /// <summary>A frame whose elements' children changed is refreshed by a walk of the tree in place
    /// (plan 17, round 7, step 7), which tells the edit with the node added, once, as a build's diff
    /// does; and every refresh building the tree tells it the same.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEditInAFrameThatRefreshesTheTree_IsToldOnce_ByTheDiff(bool build)
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.Window.Window.AccessibilityBuildsEveryRefresh = build;
        var (editor, label) = Mount(session);
        int trees = session.Window.AccessibilityTreesBuilt;
        int structural = session.Window.Window.AccessibilityStructureRefreshesInPlace;
        bridge.ClearDiffs();

        session.Window.TypeText("x");
        ((Element)label.Parent!).AddChild(TextB.New("new"));
        session.PumpFrame();

        Assert.Equal(build ? trees + 1 : trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal(build ? structural : structural + 1, session.Window.Window.AccessibilityStructureRefreshesInPlace);
        var diff = Assert.Single(bridge.Diffs);
        Assert.Equal("new", Assert.Single(diff.Added).Node.Name);
        Assert.Equal([AccessibilityProperties.Text, AccessibilityProperties.TextSelection],
            diff.PropertyChanged.Where(c => c.Node.ElementId == editor.Id).Select(c => c.PropertyName));
        Assert.True(AccessibilityTreeDiffer.Diff(bridge.CurrentTree, session.Window.Window.BuildAccessibilityTree()).IsEmpty);
    }

    [Fact]
    public void AnEditInATextArea_BuildsNoTree_AndIsToldAsADiffWouldTellIt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var area = TextArea.New("one\ntwo").Width(300f).Height(150f);
        session.Window.SetRoot(Flex.Column().Padding(8).Children(area));
        session.PumpFrames(2);
        session.Window.Click(area);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.TypeText("x");
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal([AccessibilityProperties.Text, AccessibilityProperties.TextSelection],
            bridge.Diffs.SelectMany(d => d.PropertyChanged).Select(c => c.PropertyName));
        Assert.Contains("x", NodeOf(bridge.CurrentTree!, area).Text!.Text, StringComparison.Ordinal);
        Assert.True(AccessibilityTreeDiffer.Diff(bridge.CurrentTree, session.Window.Window.BuildAccessibilityTree()).IsEmpty);
    }

    // ── A text input's value as text (plan 20 phase 6, TALKBACK.md §10) ──

    private static TextInputElement MountInput(HeadlessSession session, TextInputElement input)
    {
        session.Window.SetRoot(Flex.Column().Padding(8).Children(input.Width(300f)));
        session.PumpFrames(2);
        session.Window.Click(input);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        return input;
    }

    [Fact]
    public void ATextInput_OffersItsValueAsText_WithItsCaret()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = MountInput(session, TextInput.New("hello"));
        input.CursorPosition = 2;
        session.PumpFrame();

        var text = NodeOf(bridge.CurrentTree!, input).CurrentText!;
        Assert.Equal("hello", text.Text);
        Assert.Equal(2, text.Caret);
        Assert.False(text.IsReadOnly);
        Assert.Equal("hello", NodeOf(bridge.CurrentTree!, input).Value);
    }

    [Fact]
    public void AMaskedTextInput_OffersOnlyItsBullets()
    {
        // As its text too since plan 17 round 21, so a reader learns where its caret is
        // (TextInputCaretGeometryTests); never the value.
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = MountInput(session, TextInput.New("hunter2").Password());

        var node = NodeOf(bridge.CurrentTree!, input);
        string bullets = new(TextInputElement.MaskGlyph, 7);
        Assert.True(node.OffersText);
        Assert.Equal(bullets, node.CurrentText!.Text);
        Assert.Equal(bullets, node.Value);
    }

    [Fact]
    public void ACaretMoveInATextInput_BuildsNoTree_AndIsTold()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = MountInput(session, TextInput.New("hello"));
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        var change = Assert.Single(Assert.Single(bridge.Diffs).PropertyChanged);
        Assert.Equal(AccessibilityProperties.TextSelection, change.PropertyName);
        Assert.Equal(4, change.Node.Text!.Caret);
        Assert.Equal(5, change.Previous!.Text!.Caret);
    }

    [Fact]
    public void AnEditInATextInput_BuildsNoTree_AndIsToldAsItsValue_ThenItsText()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = MountInput(session, TextInput.New("hell"));
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        session.Window.TypeText("o");
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        // A one-line field's value is told as a browser's <input>'s is, beside its text.
        Assert.Equal([AccessibilityProperties.Value, AccessibilityProperties.Text, AccessibilityProperties.TextSelection],
            bridge.Diffs.SelectMany(d => d.PropertyChanged).Select(c => c.PropertyName));
        var node = NodeOf(bridge.CurrentTree!, input);
        Assert.Equal(("hello", "hello", 5), (node.Value, node.Text!.Text, node.Text.Caret));
        Assert.True(AccessibilityTreeDiffer.Diff(bridge.CurrentTree, session.Window.Window.BuildAccessibilityTree()).IsEmpty);
    }

    // ── A field named by its placeholder (plan 17 round 20 step 10) ──
    //
    // A new placeholder is a new name (4a73919d), and a field that offers text (ac61ace7) had its name
    // change built the whole tree: the window patched only the leaves that offer none. Its node is made
    // again now, with its text as a build takes it, and put in its place.

    /// <summary>A field named "Search" by its placeholder above <paramref name="rows"/> labels, focused,
    /// the layout refresh the mount left pending come and gone.</summary>
    private static TextInputElement MountNamedInput(HeadlessSession session, int rows)
    {
        var input = TextInput.New("").Width(300f);
        input.Placeholder = "Search";
        var labels = new Element[rows];
        for (int i = 0; i < rows; i++) labels[i] = TextB.New($"row {i}").FontSize(12f);
        session.Window.SetRoot(Flex.Column().Padding(8).Children(input,
            ScrollView.New().Height(300f).Children(Flex.Column().FlexShrink(0).Children(labels))));
        session.PumpFrames(2);
        session.Window.Click(input);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        return input;
    }

    /// <summary>Every node of <paramref name="tree"/> but <paramref name="except"/>'s, in tree order.</summary>
    private static List<AccessibilityNode> NodesBut(AccessibilityNode tree, ElementId except)
    {
        var nodes = new List<AccessibilityNode>();
        Walk(tree);
        return nodes;

        void Walk(AccessibilityNode node)
        {
            if (node.ElementId != except) nodes.Add(node);
            foreach (var child in node.Children) Walk(child);
        }
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_APlaceholderChange_MakesItsNodeAgain_RaisesOneName_AndTheFieldsTextStillReachesTheReader()
    {
        using var session = HeadlessSession.Create(600, 400);
        using var reader = HeadlessUiaReader.Install(session.Window);
        var input = MountNamedInput(session, rows: 200);
        var tree = reader.Tree!;
        var applied = reader.Node(input.Id)!;
        var others = NodesBut(tree, input.Id);
        int trees = session.Window.AccessibilityTreesBuilt;
        reader.Clear();

        input.Placeholder = "Filter";
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal([new HeadlessUiaEvent(HeadlessUiaEventKind.Property, HeadlessUiaReader.NameProperty, input.Id)], reader.Raised);
        Assert.Equal("Filter", reader.Name(input.Id));
        // One node made again, in its place; every other node of the window's tree is the one it was.
        Assert.Same(tree, reader.Tree);
        Assert.NotSame(applied, reader.Node(input.Id));
        Assert.True(others.SequenceEqual(NodesBut(tree, input.Id), ReferenceEqualityComparer.Instance));

        // The field's value, its text and its caret reach the reader after it, patched as before.
        reader.Clear();
        session.Window.TypeText("ab");
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal(
        [
            (HeadlessUiaEventKind.Property, UiaInterop.UIA_ValueValuePropertyId),
            (HeadlessUiaEventKind.Event, UiaInterop.UIA_Text_TextChangedEventId),
            (HeadlessUiaEventKind.Event, UiaInterop.UIA_Text_TextSelectionChangedEventId),
            (HeadlessUiaEventKind.Event, UiaInterop.UIA_Text_TextSelectionChangedEventId),
        ], reader.Raised.Select(e => (e.Kind, e.Id)));
        Assert.All(reader.Raised, e => Assert.Equal(input.Id, e.Element));
        var node = reader.Node(input.Id)!;
        Assert.Equal(("ab", "ab", 1), (node.Value, node.CurrentText!.Text, node.CurrentText.Caret));
        Assert.Equal("Filter", reader.Name(input.Id));
        Assert.True(AccessibilityTreeDiffer.Diff(reader.Tree, session.Window.Window.BuildAccessibilityTree()).IsEmpty);
    }

    [Fact]
    public void ATSPI_APlaceholderChange_IsOneNameChange_SentInPlace_AndTheFieldsTextStillReachesTheReader()
    {
        using var session = HeadlessSession.Create(600, 400);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var input = MountNamedInput(session, rows: 200);
        var published = ObjectOf(bridge, input);
        int trees = session.Window.AccessibilityTreesBuilt, applies = bridge.DebugApplyChangesCalls;
        signals.Lines.Clear();

        input.Placeholder = "Filter";
        session.PumpFrame();

        ulong id = input.Id.Value;
        Assert.Equal([$"property-change:accessible-name {id}"], signals.Lines);
        // No tree built, and none walked by the bridge: its object took the name in place.
        Assert.Equal((trees, applies), (session.Window.AccessibilityTreesBuilt, bridge.DebugApplyChangesCalls));
        Assert.Same(published, ObjectOf(bridge, input));
        Assert.Equal("Filter", published.Name);

        signals.Lines.Clear();
        session.Window.TypeText("ab");
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();

        Assert.Equal(
        [
            $"property-change:accessible-value {id}",
            $"text-changed:insert {id} 0 ab",
            $"text-caret-moved {id} 2",
            $"text-caret-moved {id} 1",
        ], signals.Lines);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal("ab", published.Value);
        Assert.Equal(1, OtherThread.Run(() => published.CurrentText!.Caret));
    }

    [Fact]
    public void ANamedEditorsPlaceholder_ChangedWithReadOnly_PutsTheNewVersionOnItsNode_AndTellsOnlyThat()
    {
        // Its name is its own, so the placeholder names nothing: the node made again tells only that it
        // is read-only, and the version of its text the frame took (read-only now) goes on the applied node in place, as
        // a read-only switch's patch puts it. Left behind, a reader's text said "editable".
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (editor, _) = Mount(session);
        editor.AccessibleName = "Body";
        session.PumpFrame();
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        editor.ReadOnly = true;
        editor.Placeholder = "Write here";
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal([AccessibilityProperties.IsReadOnly], bridge.Diffs.SelectMany(d => d.PropertyChanged).Select(c => c.PropertyName));
        Assert.True(NodeOf(bridge.CurrentTree!, editor).Text!.IsReadOnly);
    }

    /// <summary>An app's text, replaced whole.</summary>
    private sealed class Snapshot : IAccessibleTextSource
    {
        public volatile AccessibleText? Current;
        public AccessibleText? AccessibleText => Current;
    }

    [Fact]
    public void ATSPI_ACanvasGivenAnotherSourceAsItIsRenamed_ReadsTheNewSource()
    {
        // A canvas told no change of its source: a node made again for its name would carry the new
        // source, and the bridge's object, which takes a name in place, would read the old one.
        using var session = HeadlessSession.Create(600, 400);
        using var bridge = new LinuxAccessibilityBridge(new Signals());
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var canvas = Canvas.New().Width(200f).Height(40f).AccessibleRole(AccessibilityRole.Document).AccessibleName("Viewer");
        canvas.TextSource = new Snapshot { Current = new AccessibleText("first") };
        session.Window.SetRoot(Flex.Column().Padding(8).Children(TextB.New("Viewer"), canvas));
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromMilliseconds(300));

        canvas.TextSource = new Snapshot { Current = new AccessibleText("second") };
        canvas.AccessibleName = "Viewer 2";
        session.PumpFrame();

        var acc = ObjectOf(bridge, canvas);
        Assert.Equal(("Viewer 2", "second"), (acc.Name, OtherThread.Run(() => acc.CurrentText!.Text)));
    }

    /// <summary>The editor mounted in the same handler is new to the tree: the frame's walk builds its
    /// node, as a build would, with the caret where it is now.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACaretMoveInAnEditorMountedInTheSameHandler_IsInTheNodeTheRefreshBuilds(bool build)
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.Window.Window.AccessibilityBuildsEveryRefresh = build;
        var (editor, _) = Mount(session);
        int trees = session.Window.AccessibilityTreesBuilt;

        var second = RichTextEditor.New(ShortDocument()).Width(300f).Height(100f);
        ((Element)editor.Parent!).AddChild(second);
        second.State.Select(RichSelection.Caret(1, 4));
        session.PumpFrame();

        Assert.Equal(build ? trees + 1 : trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal("first paragraph of the text\n".Length + 4, NodeOf(bridge.CurrentTree!, second).Text!.Caret);
    }

    [Fact]
    public void AReadOnlySwitch_ReachesTheTextAReaderReads_AndIsTold_WithNoTreeBuilt()
    {
        // ReadOnly marked paint only: the applied tree kept the version taken before it, and a
        // reader's thread was answered "editable" until something else rebuilt the tree.
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var (editor, _) = Mount(session);
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        editor.ReadOnly = true;
        session.PumpFrame();
        Assert.True(OtherThread.Run(() => editor.AccessibleTextSource!.AccessibleText!.IsReadOnly));
        Assert.True(NodeOf(bridge.CurrentTree!, editor).Text!.IsReadOnly);

        editor.ReadOnly = false;
        session.PumpFrame();
        Assert.False(OtherThread.Run(() => editor.AccessibleTextSource!.AccessibleText!.IsReadOnly));

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        Assert.Equal([AccessibilityProperties.IsReadOnly, AccessibilityProperties.IsReadOnly],
            bridge.Diffs.SelectMany(d => d.PropertyChanged).Select(c => c.PropertyName));
    }

    [Fact]
    public void AListAndACaretMovedInOneFrame_AreToldInTreeOrder_InOnePatch()
    {
        using var session = HeadlessSession.Create(600, 600);
        var bridge = session.Window.InstallAccessibilityBridge();
        var list = VirtualListElement<string>.New().ItemHeight(24)
            .RenderWith(t => Flex.Row().Padding(new Thickness(2, 8)).Children(TextB.New(t).FontSize(12f)))
            .Items(Enumerable.Range(0, 5).Select(i => $"item {i}").ToList()).Height(150f);
        var (editor, label) = Mount(session, before: list);
        list.SelectedIndex = 1;
        label.Content += "!";
        session.PumpFrame();
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        // The caret first: a diff would still list the list's items first, above the editor.
        session.Window.PressKey(KeyCode.Right);
        list.SelectedIndex = 2;
        session.PumpFrame();

        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        var patch = Assert.Single(bridge.Diffs);
        Assert.Equal(
        [
            (VirtualItemId.For(list.Id, 1), AccessibilityProperties.IsSelected),
            (VirtualItemId.For(list.Id, 2), AccessibilityProperties.IsSelected),
            (editor.Id, AccessibilityProperties.TextSelection),
        ], patch.PropertyChanged.Select(c => (c.Node.ElementId, c.PropertyName)));
    }

    // ── UIA ──

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ACaretMove_RaisesTextSelectionChanged_WithNoTreeBuilt()
    {
        using var hwnd = TestHwnd.Create();
        using var session = HeadlessSession.Create(600, 400);
        var window = session.Window.Window;
        var router = new AccessibilityActionRouter(window);
        var host = new UiaHostBridge(window, router);
        window.SetUiaHostBridge(host);
        window.SetActionRouter(router);
        using var bridge = new WindowsAccessibilityBridge(hwnd.Handle, host);
        var raised = new List<UiaRaised>();
        bridge.Raised = raised.Add;
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var (editor, _) = Mount(session);
        int trees = session.Window.AccessibilityTreesBuilt;
        raised.Clear();

        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();

        var selectionChanged = new UiaRaised(UiaRaisedKind.Event, UiaInterop.UIA_Text_TextSelectionChangedEventId, editor.Id);
        Assert.Equal([selectionChanged, selectionChanged], raised);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        // A client's thread reads the moved caret and selection.
        var text = OtherThread.Run(() => bridge.GetText(editor.Id))!;
        Assert.Equal((2, 1, 2), (text.Caret, text.SelectionStart, text.SelectionEnd));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_AKeystroke_RaisesTextChangedAndTextSelectionChanged_WithNoTreeBuilt()
    {
        using var hwnd = TestHwnd.Create();
        using var session = HeadlessSession.Create(600, 400);
        var window = session.Window.Window;
        var router = new AccessibilityActionRouter(window);
        var host = new UiaHostBridge(window, router);
        window.SetUiaHostBridge(host);
        window.SetActionRouter(router);
        using var bridge = new WindowsAccessibilityBridge(hwnd.Handle, host);
        var raised = new List<UiaRaised>();
        bridge.Raised = raised.Add;
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var (editor, _) = Mount(session);
        int trees = session.Window.AccessibilityTreesBuilt;
        raised.Clear();

        session.Window.TypeText("x");
        session.PumpFrame();

        Assert.Equal(
        [
            new UiaRaised(UiaRaisedKind.Event, UiaInterop.UIA_Text_TextChangedEventId, editor.Id),
            new UiaRaised(UiaRaisedKind.Event, UiaInterop.UIA_Text_TextSelectionChangedEventId, editor.Id),
        ], raised);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        // A client's thread reads the new text and the moved caret.
        var text = OtherThread.Run(() => bridge.GetText(editor.Id))!;
        Assert.StartsWith("xfirst paragraph", text.Text, StringComparison.Ordinal);
        Assert.Equal(1, text.Caret);
    }

    // ── AT-SPI ──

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

    private static AtSpiAccessible ObjectOf(LinuxAccessibilityBridge bridge, Element element) =>
        ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + element.Id.Value)
        ?? throw new InvalidOperationException($"no object for {element.Id.Value}");

    [Fact]
    public void ATSPI_ACaretMove_SendsCaretMoved_FromThePublishedSnapshot_WithNoTreeBuilt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var (editor, _) = Mount(session);
        var published = ObjectOf(bridge, editor);
        int trees = session.Window.AccessibilityTreesBuilt;
        signals.Lines.Clear();

        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();

        ulong id = editor.Id.Value;
        Assert.Equal(
        [
            $"text-caret-moved {id} 1",
            $"text-caret-moved {id} 2",
            $"text-selection-changed {id}",
            $"text-caret-moved {id} 1",
            $"text-selection-changed {id}",
        ], signals.Lines);
        Assert.Same(published, ObjectOf(bridge, editor));
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    [Fact]
    public void ATSPI_AKeystroke_SendsTextChanged_FromThePublishedSnapshot_WithNoTreeBuilt()
    {
        using var session = HeadlessSession.Create(600, 400);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var (editor, _) = Mount(session);
        var published = ObjectOf(bridge, editor);
        int trees = session.Window.AccessibilityTreesBuilt;
        signals.Lines.Clear();

        session.Window.TypeText("x");
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Backspace);
        session.PumpFrame();

        ulong id = editor.Id.Value;
        Assert.Equal(
        [
            $"text-changed:insert {id} 0 x",
            $"text-caret-moved {id} 1",
            $"text-changed:delete {id} 0 x",
            $"text-caret-moved {id} 0",
        ], signals.Lines);
        Assert.Same(published, ObjectOf(bridge, editor));
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    [Fact]
    public void ATSPI_ACaretMoveInALongDocument_DoesNotMakeItsText()
    {
        // The caret's offset is in the text's version: the bridge made the whole document's text,
        // its lines and its boxes to read it (475 KB a key at 5,000 blocks).
        var blocks = Enumerable.Range(0, 5_000).Select(i => P($"paragraph {i} of a long document, with a few words in it")).ToList();
        using var session = HeadlessSession.Create(600, 400);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var (editor, _) = Mount(session, new RichDocument(blocks));
        editor.State.Select(RichSelection.Caret(2_500, 3));
        session.PumpFrame();
        int step = 0;
        void Move()
        {
            session.Window.PressKey(step++ % 2 == 0 ? KeyCode.Right : KeyCode.Left);
            session.PumpFrame();
        }
        for (int i = 0; i < 6; i++) Move();
        signals.Lines.Clear();

        long textBytes = editor.Document.Length * 2L;
        long bytes = Allocations.Least(Move, goal: textBytes / 16);

        Assert.True(bytes < textBytes / 8, $"a caret move allocated {bytes:N0} B; the text is {textBytes:N0} B");
        Assert.Contains(signals.Lines, l => l.StartsWith("text-caret-moved", StringComparison.Ordinal));
    }
}
