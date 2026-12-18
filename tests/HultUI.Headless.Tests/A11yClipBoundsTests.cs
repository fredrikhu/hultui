// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using HultUI.Testing;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A node's rectangle is what is drawn of its element: its box cut to every box above it, in the same
/// scroll view's content, that hides its overflow, as drawing and the pointer's hit test cut it. A
/// panned line's box is its cell's width plus what there is to pan (plan 17 round 22), so its
/// rectangle ran past the cell's left edge by the offset and past its right edge by what was left:
/// a reader's highlight ran over the line numbers, the next column and off the window, a click at the
/// rectangle's centre missed the line, and a point on the line numbers found the line.
/// </summary>
public sealed class A11yClipBoundsTests : IDisposable
{
    public A11yClipBoundsTests() => AccessibilityClients.Force = true;

    public void Dispose() => AccessibilityClients.Force = null;

    private const float Width = 400f, Gutter = 30f, RowHeight = 20f, LineWidth = 2000f;
    private const int Count = 6;

    /// <summary>Rows of two panes, as a split diff has them: a line number, then a panned line, twice.</summary>
    private sealed class Lines : Component
    {
        public readonly HorizontalPan Pan;
        public readonly bool Selectable;

        public Lines(bool selectable = false)
        {
            Selectable = selectable;
            // Each pane's cell is half of what the two numbers leave.
            Pan = new HorizontalPan(MarkDirty) { ContentWidth = LineWidth, ViewportWidth = (Width - 2 * Gutter) / 2 };
        }

        public override Element Build() => Flex.Column(gap: 0).Width(Width).Children(
            Enumerable.Range(0, Count).Select(Row).ToArray());

        public Element Row(int i) => Flex.Row().Height(RowHeight).Width(Width).Children(
            Number($"{i + 1}"), Pan.Cell(Line($"old {i} ")),
            Number($"{i + 1}'"), Pan.Cell(Line($"new {i} ")));

        private static Element Number(string text) => TextB.New(text).Width(Gutter).MaxLines(1);

        private TextElement Line(string head)
        {
            var line = TextB.New(head + string.Join(" ", Enumerable.Range(0, 300).Select(w => $"w{w % 37}"))).MaxLines(1)
                .Width(Dimension.Px(LineWidth));
            if (!Selectable) return line;
            line.Selectable();
            line.TabIndex = -1;   // as a diff's code labels are: a click focuses one
            return line;
        }
    }

    private static void Settle(HeadlessSession session)
    {
        session.PumpFrames(3);
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
    }

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    private static List<TextElement> PannedLines(Element root) =>
        Descendants(root).OfType<TextElement>().Where(t => t.Content.StartsWith("old ", StringComparison.Ordinal)
            || t.Content.StartsWith("new ", StringComparison.Ordinal)).ToList();

    private static List<TextElement> Numbers(Element root) =>
        Descendants(root).OfType<TextElement>().Where(t => t.Content.Length <= 3).ToList();

    private static AccessibilityNode? Find(AccessibilityNode? node, ElementId id)
    {
        if (node is null) return null;
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    private static AccessibilityNode NodeOf(AccessibilityNode tree, Element element) =>
        Find(tree, element.Id) ?? throw new Xunit.Sdk.XunitException($"no node for '{element}'");

    private static void AssertBox(Rect expected, Rect actual, string what)
    {
        bool near = MathF.Abs(expected.X - actual.X) < 0.01f && MathF.Abs(expected.Y - actual.Y) < 0.01f
            && MathF.Abs(expected.Width - actual.Width) < 0.01f && MathF.Abs(expected.Height - actual.Height) < 0.01f;
        Assert.True(near, $"{what}: expected {expected}, got {actual}");
    }

    /// <summary>A label's box cut across to its parent's.</summary>
    private static Rect Across(Element label)
    {
        Rect box = label.WindowBorderBox, parent = label.Parent!.WindowBorderBox;
        return new Rect(parent.X, box.Y, parent.Width, box.Height);
    }

    private static void AssertFresh(HeadlessSession session, AccessibilityNode tree, string what)
    {
        var diff = AccessibilityTreeDiffer.Diff(tree, session.Window.Window.BuildAccessibilityTree());
        Assert.True(diff.IsEmpty,
            $"{what}: the applied tree is not what a build makes: {string.Join(", ", diff.PropertyChanged.Select(c => c.PropertyName))}; {diff.Added.Count} added, {diff.Removed.Count} removed");
    }

    private static float[] Offsets(HorizontalPan pan) => [0f, MathF.Round(pan.MaxOffset / 2), pan.MaxOffset];

    // ── The full build and the refresh in place ──

    [Fact]
    public void APannedLine_IsItsCell_AtEveryOffset_InABuildAndInTheRefreshAfterAStep()
    {
        using var session = HeadlessSession.Create((int)Width, 300);
        var bridge = session.Window.InstallAccessibilityBridge();
        var lines = new Lines();
        var host = lines.Mount();
        session.Window.SetRoot(host);
        Settle(session);
        Assert.True(lines.Pan.MaxOffset > 1000f);

        foreach (float offset in Offsets(lines.Pan))
        {
            lines.Pan.PanTo(offset);
            Settle(session);
            var built = session.Window.Window.BuildAccessibilityTree()!;
            var applied = bridge.CurrentTree!;
            foreach (var line in PannedLines(host))
            {
                var cell = line.Parent!.WindowBorderBox;
                Assert.True(line.WindowBorderBox.Width > cell.Width + 1000f, "the line runs on past its cell");
                AssertBox(cell, NodeOf(built, line).BoundingRect, $"a build at {offset}, '{line.Content[..6]}'");
                AssertBox(cell, NodeOf(applied, line).BoundingRect, $"the applied tree at {offset}, '{line.Content[..6]}'");
                Assert.False(NodeOf(applied, line).IsOffscreen);
            }
            AssertFresh(session, applied, $"at {offset}");
        }
    }

    [Fact]
    public void ABoxThatHidesItsOverflow_CutsWhatItHolds_AndWhatItHidesIsEmptyAndOffscreen_ABoxThatDoesNotCutsNothing()
    {
        using var session = HeadlessSession.Create(400, 300);
        Element Column(string name) => Flex.Column(gap: 0).Children(
            Enumerable.Range(0, 3).Select(i => TextB.New($"{name} {i}").Height(24f).FlexShrink(0)).ToArray());
        var hides = Box.New().Width(150f).Height(40f).Overflow(Overflow.Hidden).Children(Column("hidden"));
        var shows = Box.New().Width(150f).Height(40f).Children(Column("shown"));
        var root = Flex.Row(gap: 20).Children(hides, shows);
        session.Window.SetRoot(root);
        Settle(session);
        var tree = session.Window.Window.BuildAccessibilityTree()!;
        var labels = Descendants(root).OfType<TextElement>().ToDictionary(t => t.Content);

        // Inside the box that hides its overflow: the first whole, the second down to its edge, the
        // third, wholly below it, of no size at the edge, and offscreen.
        var box = hides.WindowBorderBox;
        AssertBox(labels["hidden 0"].WindowBorderBox, NodeOf(tree, labels["hidden 0"]).BoundingRect, "a label inside the box");
        var cut = labels["hidden 1"].WindowBorderBox;
        AssertBox(new Rect(cut.X, cut.Y, cut.Width, box.Bottom - cut.Y), NodeOf(tree, labels["hidden 1"]).BoundingRect, "a label across its edge");
        var gone = NodeOf(tree, labels["hidden 2"]);
        Assert.Equal(0f, gone.BoundingRect.Width * gone.BoundingRect.Height);
        AssertBox(new Rect(box.X, box.Bottom, 0f, 0f), gone.BoundingRect, "a label it hides");
        Assert.True(gone.IsOffscreen);
        Assert.False(NodeOf(tree, labels["hidden 1"]).IsOffscreen);

        // Beside it, the same in a box that does not: every label whole, and on screen.
        foreach (var name in new[] { "shown 0", "shown 1", "shown 2" })
        {
            AssertBox(labels[name].WindowBorderBox, NodeOf(tree, labels[name]).BoundingRect, name);
            Assert.False(NodeOf(tree, labels[name]).IsOffscreen, name);
        }
    }

    /// <summary>A scroll view's content scrolls under the boxes above it: they cut nothing in it, and a
    /// row scrolled out keeps its box and is offscreen, as before. A box in the content that hides its
    /// overflow cuts what it holds there, and the cut scrolls with it.</summary>
    [Fact]
    public void InAScrollView_WhatHidesOverflowAboveCutsNothing_AndABoxInTheContentCutsWhatItHolds()
    {
        using var session = HeadlessSession.Create(400, 300);
        var bridge = session.Window.InstallAccessibilityBridge();
        var rows = Enumerable.Range(0, 12).Select(i => i == 7
            ? Box.New().Height(24f).Width(100f).FlexShrink(0).Overflow(Overflow.Hidden)
                .Children(TextB.New("a long row " + string.Join(" ", Enumerable.Range(0, 40).Select(w => $"w{w}"))).Width(1000f).MaxLines(1))
            : (Element)TextB.New($"row {i}").Height(24f).FlexShrink(0)).ToArray();
        var view = ScrollView.New().Width(300f).Height(100f).Children(Flex.Column(gap: 0).Children(rows));
        session.Window.SetRoot(Box.New().Width(300f).Height(100f).Overflow(Overflow.Hidden).Children(view));
        Settle(session);
        view.ScrollOffsetY = 120f;
        Settle(session);

        var tree = bridge.CurrentTree!;
        var labels = Descendants(view).OfType<TextElement>().ToList();
        var first = labels[0];
        Assert.True(first.WindowBorderBox.Bottom < 0f, "the first row is scrolled out");
        AssertBox(first.WindowBorderBox, NodeOf(tree, first).BoundingRect, "a row scrolled out");
        Assert.True(NodeOf(tree, first).IsOffscreen);
        var shown = labels[6];
        AssertBox(shown.WindowBorderBox, NodeOf(tree, shown).BoundingRect, "a row on screen");
        Assert.False(NodeOf(tree, shown).IsOffscreen);

        var longRow = labels.Single(t => t.Content.StartsWith("a long row", StringComparison.Ordinal));
        AssertBox(Across(longRow), NodeOf(tree, longRow).BoundingRect, "a long row, in its box");
        view.ScrollOffsetY = 90f;
        Settle(session);
        AssertBox(Across(longRow), NodeOf(bridge.CurrentTree!, longRow).BoundingRect, "a long row scrolled, in its box");
        AssertFresh(session, bridge.CurrentTree!, "after the scroll");
    }

    // ── UI Automation ──

    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge, IEagerItemsLimit
    {
        public int MaxEagerVirtualItems => AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(inner);
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    private sealed class UiaRig : IDisposable
    {
        private readonly TestHwnd _hwnd = TestHwnd.Create();
        public HeadlessSession Session { get; } = HeadlessSession.Create((int)Width, 300);
        public WindowsAccessibilityBridge Bridge { get; }

        public UiaRig()
        {
            var window = Session.Window.Window;
            var router = new AccessibilityActionRouter(window);
            var host = new UiaHostBridge(window, router);
            window.SetUiaHostBridge(host);
            window.SetActionRouter(router);
            Bridge = new WindowsAccessibilityBridge(_hwnd.Handle, host);
            Session.Window.InstallAccessibilityBridge(new Active(Bridge));
        }

        /// <summary>The rectangle UIA answers for <paramref name="element"/>, in the window.</summary>
        public Rect Rect(Element element)
        {
            var native = Bridge.NativeFragment(element.Id);
            Assert.NotEqual(IntPtr.Zero, native);
            try
            {
                Assert.Equal(0, Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)).GetBoundingRectangle(out var r));
                return new Rect((float)r.Left, (float)r.Top, (float)r.Width, (float)r.Height);
            }
            finally { Marshal.Release(native); }
        }

        public bool IsOffscreen(Element element)
        {
            var native = Bridge.NativeFragment(element.Id);
            Assert.NotEqual(IntPtr.Zero, native);
            try
            {
                var fragment = Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native));
                Assert.Equal(0, fragment.GetPropertyValue(UiaInterop.UIA_IsOffscreenPropertyId, out var v));
                try { return v.Vt == UiaVariant.VT_BOOL && v.ShortValue != 0; }
                finally { v.Free(); }
            }
            finally { Marshal.Release(native); }
        }

        /// <summary>The element UIA finds at a point in the window; a list's item as its list's id.</summary>
        public ElementId? At(float x, float y)
        {
            var root = Bridge.NativeRootFragmentRoot();
            try
            {
                Assert.Equal(0, Assert.IsType<UiaFragmentRoot>(NativeProvider.LogicOf(root)).ElementProviderFromPoint(x, y, out var hit));
                if (hit == IntPtr.Zero) return null;
                try
                {
                    return NativeProvider.LogicOf(hit) switch
                    {
                        UiaFragment f => f.ElementId,
                        UiaVirtualItem item => VirtualItemId.For(item.ListId, item.Index),
                        _ => null,
                    };
                }
                finally { Marshal.Release(hit); }
            }
            finally { Marshal.Release(root); }
        }

        public void Dispose()
        {
            Bridge.Dispose();
            Session.Dispose();
            _hwnd.Dispose();
        }
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_APannedLinesRectangle_IsItsCell_ItsCentreFindsIt_AndALineNumberFindsTheNumber()
    {
        using var rig = new UiaRig();
        var lines = new Lines();
        var host = lines.Mount();
        rig.Session.Window.SetRoot(host);
        Settle(rig.Session);

        foreach (float offset in Offsets(lines.Pan))
        {
            lines.Pan.PanTo(offset);
            Settle(rig.Session);
            foreach (var line in PannedLines(host))
            {
                var cell = line.Parent!.WindowBorderBox;
                var rect = rig.Rect(line);
                AssertBox(cell, rect, $"UIA's rectangle at {offset}, '{line.Content[..6]}'");
                Assert.False(rig.IsOffscreen(line));
                Assert.Equal(line.Id, rig.At(rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            }
            // A point on a line number, either side of a line, finds the number drawn there.
            foreach (var number in Numbers(host))
            {
                var box = number.WindowBorderBox;
                Assert.Equal(number.Id, rig.At(box.X + box.Width / 2, box.Y + box.Height / 2));
            }
        }
    }

    /// <summary>A line of a list whose items stand for its rows has a node while its row holds the focus.
    /// A focus move from one line to another patches the rows it touches (plan 17 round 22, step 17), and
    /// the patch cuts the line's rectangle to its cell as a build does.</summary>
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_TheOpenRowsPatch_CutsALineToItsCell_AsABuildDoes()
    {
        using var rig = new UiaRig();
        var lines = new Lines(selectable: true);
        var list = VirtualListElement<int>.New()
            .ItemHeight(RowHeight)
            .Items(Enumerable.Range(0, 40).ToList())
            .RenderWith((i, _) => lines.Row(i))
            .AccessibleItemLabel(i => $"Line {i + 1}")
            .Width(Width).Height(160f);
        var host = lines.Mount();
        rig.Session.Window.SetRoot(Flex.Column().Children(host, list));
        Settle(rig.Session);
        lines.Pan.PanTo(MathF.Round(lines.Pan.MaxOffset / 2));
        Settle(rig.Session);

        TextElement LineOfRow(int row) => PannedLines(list)
            .First(t => t.Content.StartsWith($"new {row} ", StringComparison.Ordinal));
        var first = LineOfRow(2);
        var cell = first.Parent!.WindowBorderBox;
        rig.Session.Window.Click(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
        Settle(rig.Session);
        Assert.Same(first, rig.Session.Window.Window.FocusedElement);
        AssertBox(cell, NodeOf(rig.Bridge.RootNode!, first).BoundingRect, "the line its click opened");

        var second = LineOfRow(5);
        cell = second.Parent!.WindowBorderBox;
        int trees = rig.Session.Window.AccessibilityTreesBuilt;
        rig.Session.Window.Click(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
        rig.Session.PumpFrames(2);
        Assert.Same(second, rig.Session.Window.Window.FocusedElement);
        Assert.Equal(trees, rig.Session.Window.AccessibilityTreesBuilt);
        var rect = rig.Rect(second);
        AssertBox(cell, rect, "the line the patch opened");
        Assert.Equal(second.Id, rig.At(rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        AssertFresh(rig.Session, rig.Bridge.RootNode!, "after the patch");
    }

    // ── AT-SPI ──

    private sealed class NoSignals : IAtSpiSignals
    {
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) { }
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) { }
        public void EmitValueChanged(string path, double value) { }
        public void EmitRoleChange(string path, uint role) { }
        public void EmitStateChanged(string path, string state, bool active) { }
        public void EmitTextChanged(string path, bool insert, int offset, string text) { }
        public void EmitTextCaretMoved(string path, int offset) { }
        public void EmitTextSelectionChanged(string path) { }
        public void EmitAnnouncement(string path, string text, int politeness) { }
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) { }
        public void EmitCacheRemove(string path) { }
    }

    [Fact]
    public void ATSPI_APannedLinesExtents_AreItsCell()
    {
        using var session = HeadlessSession.Create((int)Width, 300);
        using var bridge = new LinuxAccessibilityBridge(new NoSignals());
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var lines = new Lines();
        var host = lines.Mount();
        session.Window.SetRoot(host);
        Settle(session);

        foreach (float offset in Offsets(lines.Pan))
        {
            lines.Pan.PanTo(offset);
            Settle(session);
            foreach (var line in PannedLines(host))
            {
                var cell = line.Parent!.WindowBorderBox;
                var published = ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + line.Id.Value)
                    ?? throw new Xunit.Sdk.XunitException("no object for the line");
                Assert.Equal(((int)MathF.Round(cell.X), (int)MathF.Round(cell.Y), (int)MathF.Round(cell.Width), (int)MathF.Round(cell.Height)),
                    published.Box);
            }
        }
    }
}
