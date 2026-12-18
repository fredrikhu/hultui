using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The patterns UI Automation is offered by a container of rows and by its rows (plan 17 round 22 step 11).
/// </summary>
[SupportedOSPlatform("windows")]
public class ItemPatternsUiaTests
{
    private const int ControlType = 30003;

    /// <summary>A list of rows that says it is a tree (Junction's Files, Commit and Changes lists) scrolls as
    /// a Win32 tree view does: the Scroll pattern on it, ScrollItem on its rows. They were a scroll view's,
    /// which a reader read as a pane; a tree that does not scroll offers neither, as before.</summary>
    [WindowsFact]
    public void ATreeThatScrolls_OffersScroll_AndItsRowsScrollItem()
    {
        Apply((root, bridge) =>
        {
            var scrolling = Node(AccessibilityRole.Tree, "Files", new Rect(0, 0, 200, 100));
            scrolling.SetScrollView(new Point(0, 40), new Rect(0, 0, 200, 100), new Size(200, 400));
            var row = Node(AccessibilityRole.TreeItem, "README.md", new Rect(0, 0, 200, 20));
            scrolling.AddChild(row);
            var still = Node(AccessibilityRole.Tree, "Outline", new Rect(0, 100, 200, 100));
            var stillRow = Node(AccessibilityRole.TreeItem, "Intro", new Rect(0, 100, 200, 20));
            still.AddChild(stillRow);
            root.AddChild(scrolling);
            root.AddChild(still);
            return () =>
            {
                var tree = Fragment(bridge, scrolling);
                Assert.Equal(0, tree.GetPropertyValue(ControlType, out var type));
                Assert.Equal(UiaInterop.UIA_TreeControlTypeId, type.IntValue);
                Assert.True(Offers(tree, UiaInterop.UIA_ScrollPatternId));
                Assert.True(Offers(Fragment(bridge, row), UiaInterop.UIA_ScrollItemPatternId));

                Assert.False(Offers(Fragment(bridge, still), UiaInterop.UIA_ScrollPatternId));
                Assert.False(Offers(Fragment(bridge, stillRow), UiaInterop.UIA_ScrollItemPatternId));
            };
        });
    }

    /// <summary>A list item that carries no selected state (one of a set the keys move the focus through,
    /// Junction's sidebar) offers no SelectionItem, as anything else with no state does: offered, it
    /// answered "not selected", and NVDA said so on every row. One with a state offers it, selected or not.</summary>
    [WindowsFact]
    public void AListItemWithNoSelectedState_OffersNoSelectionItem()
    {
        Apply((root, bridge) =>
        {
            var list = Node(AccessibilityRole.List, "Workspaces and repositories", new Rect(0, 0, 200, 100));
            var none = Node(AccessibilityRole.ListItem, "Junction, active", new Rect(0, 0, 200, 20));
            var off = Node(AccessibilityRole.ListItem, "Vesper", new Rect(0, 20, 200, 20), selected: false);
            var on = Node(AccessibilityRole.ListItem, "Meridian", new Rect(0, 40, 200, 20), selected: true);
            list.AddChild(none);
            list.AddChild(off);
            list.AddChild(on);
            root.AddChild(list);
            return () =>
            {
                var plain = Fragment(bridge, none);
                Assert.False(Offers(plain, UiaInterop.UIA_SelectionItemPatternId));
                Assert.Equal(0, plain.GetPropertyValue(UiaInterop.UIA_SelectionItemIsSelectedPropertyId, out var told));
                Assert.Equal(0, told.Vt);   // VT_EMPTY: UI Automation asks the pattern, which it is not offered
                Assert.True(Offers(plain, UiaInterop.UIA_InvokePatternId));

                Assert.True(Offers(Fragment(bridge, off), UiaInterop.UIA_SelectionItemPatternId));
                Assert.True(Offers(Fragment(bridge, on), UiaInterop.UIA_SelectionItemPatternId));
            };
        });
    }

    private static AccessibilityNode Node(AccessibilityRole role, string name, Rect box, bool? selected = null) =>
        new(ElementId.New(), role, name, null, box, isSelected: selected);

    /// <summary>Builds a tree under an application node, applies it to a real bridge and runs the checks
    /// <paramref name="build"/> returns.</summary>
    private static void Apply(Func<AccessibilityNode, WindowsAccessibilityBridge, Action> build)
    {
        using var hwnd = TestHwnd.Create();
        using var host = HandleWindowHost.Create(hwnd.Handle);
        var bridge = Assert.IsType<WindowsAccessibilityBridge>(AccessibilityBridgeFactory.Create(host.Application.PrimaryWindow));
        try
        {
            var root = new AccessibilityNode(ElementId.New(), AccessibilityRole.Application, null, null, new Rect(0, 0, 400, 300));
            var check = build(root, bridge);
            bridge.ApplyChanges(AccessibilityTreeDiffer.Diff(null, root), root);
            check();
        }
        finally { bridge.Dispose(); }
    }

    private static UiaFragment Fragment(WindowsAccessibilityBridge bridge, AccessibilityNode node)
    {
        var native = bridge.NativeFragment(node.ElementId);
        try { return Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)); }
        finally { Marshal.Release(native); }
    }

    private static bool Offers(UiaFragment fragment, int pattern)
    {
        Assert.Equal(0, fragment.GetPatternProvider(pattern, out var provider));
        if (provider == IntPtr.Zero) return false;
        Marshal.Release(provider);
        return true;
    }
}
