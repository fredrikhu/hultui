using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;

namespace HultUI;

// The applied accessibility tree brought up to date in place, in a frame that need not build it again: the
// nodes of what changed patched, an overlay's part built on its own, the elements walked against the tree.
// What a frame has to patch, and its scratch lists, are fields in Window.Accessibility.cs.
public sealed partial class Window
{
    /// <summary>
    /// Changes of a few nodes' own properties, told without a rebuild: a move of a list's selection
    /// (the selected state of the item nodes it changed is marked; a list whose items are served on
    /// demand has none, and its node takes the selection, and its items' number), of a text, its caret or its selection (its
    /// new version goes on its node), and a change of a leaf's own properties — a name, a description,
    /// an expanded state, a value, a toggle, a range — for which the leaf's node is made again and put
    /// in its place, all on the applied tree in place; then the bridge is handed those changes, which
    /// are what the next rebuild's diff would have reported, in its order (fd1655e made every list move
    /// force that rebuild; the rich text editor asked for one on every caret move; a keystroke in a
    /// text input, a check box's click and a range's refresh each built and diffed the whole tree for
    /// one node). The next diff compares against the patched tree, so it does not report them again.
    /// Whatever else changed is told on its own schedule: a scroll, or a label that moved others, by
    /// the coalesced layout refresh, as it always was. With <paramref name="withRanges"/>, the ranges
    /// waiting for their refresh are patched too. With <paramref name="deferred"/>, an overlay came or
    /// went in the frame: the changes are kept for its part's diff (<see cref="_a11yPatchedFirst"/>),
    /// which tells them first, as a build's diff would, instead of being handed over now.
    /// <para>False when something cannot be patched, and the tree must be rebuilt: no applied tree, an
    /// element with no node in it (mounted since, or a node only a rebuild would make), a list whose
    /// items are not its node's (<see cref="AccessibilityTreeBuilder.ItemSelectionChanges"/>), a node
    /// with no version of the text (<see cref="AccessibilityTreeBuilder.TextChanges"/>), an
    /// element that is not a leaf or changed in another way (<see cref="AccessibilityTreeBuilder.RemakeLeaf"/>),
    /// or a leaf's change while a focus move waits for its node. Nothing is marked then.</para>
    /// </summary>
    private bool TryPatchA11y(bool withRanges, bool deferred = false)
    {
        if (_previousA11yTree is not { } tree) return false;
        var targets = _a11yPatchTargets;
        var changes = _a11ySelectionChanges;
        var versions = _a11yTextVersions;
        var remade = _a11yRemade;
        var served = _a11yServed;
        var currents = _a11yCurrents;
        try
        {
            if (!AddPatchTargets(tree, _a11ySelectionMoved, A11yPatchKind.List)
                || !AddPatchTargets(tree, _a11yTextChanged, A11yPatchKind.Text)
                || !AddPatchTargets(tree, _a11yLeafChanged, A11yPatchKind.Leaf)
                || !AddPatchTargets(tree, _a11yOwnSelection, A11yPatchKind.Selected)
                || (withRanges && !AddPatchTargets(tree, _a11yRangeChanged, A11yPatchKind.Leaf)))
                return false;
            // A leaf's node would be the rebuild's to mark focused, and to tell the bridge of.
            if (_a11yPendingFocusId is not null && (_a11yLeafChanged.Count > 0 || withRanges)) return false;
            // In tree order, as a diff lists them.
            if (targets.Count > 1) SortByTreeOrder(targets);
            foreach (var target in targets)
            {
                var (node, element) = (target.Node, target.Element);
                switch (target.Kind)
                {
                    case A11yPatchKind.List:
                        if (!AccessibilityTreeBuilder.ItemSelectionChanges(node, (IAccessibleItemSource)element, changes, served, currents,
                                _a11yMaxEager))
                            return false;
                        break;
                    case A11yPatchKind.Selected when element is MenuBarElement || LinkNodes.Of(element) is not null:
                        // The title the keyboard is on (← →, no menu open): the bar's current item. Or the
                        // link it is on in a text.
                        if (!node.TracksCurrentItem) return false;
                        if (AccessibilityTreeBuilder.CurrentItemOf(element) is var title && title != node.CurrentItem)
                            currents.Add((node, title));
                        break;
                    case A11yPatchKind.Text:
                        if (element.AccessibleTextSource is not IVersionedAccessibleTextSource source
                            || !AccessibilityTreeBuilder.TextChanges(node, source, changes, out var next))
                            return false;
                        if (next is not null) versions.Add((node, next));
                        break;
                    case A11yPatchKind.Selected:
                        if (AccessibilityTreeBuilder.ResolveIsSelected(element) is not { } selected || node.IsSelected is null)
                            return false;
                        if (selected != node.IsSelected) changes.Add(new PropertyChange(node, AccessibilityProperties.IsSelected));
                        break;
                    default:
                        if (!AccessibilityTreeBuilder.RemakeLeaf(element, node, _focusManager, changes, out var made, out var version))
                            return false;
                        if (made is not null) remade.Add((target, made));
                        else if (version is not null) versions.Add((node, version));
                        break;
                }
            }
            foreach (var (node, version) in versions) node.ReplaceTextVersion(version);
            foreach (var (target, node) in remade)
                target.Node.Parent!.ReplaceChild(_a11yPaths[target.PathStart + target.PathLength - 1], node);
            foreach (var (node, count, selected) in served) node.ReplaceServedItems(count, selected);
            // No diff tells a current item: the bridge reads it again at the phase's end
            // (NotifyChangesApplied), after the patch below.
            foreach (var (node, current) in currents) node.ReplaceCurrentItem(current);
            if (currents.Count > 0) _a11yCurrentMoved = true;
            if (changes.Count == 0) return true;   // moved back: nothing to tell
            // With an overlay come or gone, told first in the diff of its part (TryRebuildOverlays).
            var patch = deferred ? null : A11yPatchDiff();
            foreach (var change in changes)
            {
                if (change.PropertyName == AccessibilityProperties.IsSelected)
                    change.Node.IsSelected = change.Node.IsSelected != true;
                if (patch is null) _a11yPatchedFirst.Add(change);
                else patch.PropertyChanged.Add(change);
            }
            if (patch is not null) _accessibilityBridge.ApplyPatchedProperties(patch, tree);
            return true;
        }
        finally
        {
            targets.Clear();
            _a11yPaths.Clear();
            changes.Clear();
            versions.Clear();
            remade.Clear();
            served.Clear();
            currents.Clear();
            _a11yLentDiff?.Clear();
        }
    }

    /// <summary>
    /// The cursor of each list of composite rows that moved (<see cref="_a11yCurrentRows"/>), on the applied
    /// tree's node of the list: the node of the row it is on, among the list node's children, written in
    /// place (<see cref="AccessibilityNode.ReplaceCurrentRow"/>), as a plain list's cursor move is, and read
    /// by the bridge once the frame's changes are told. Run last in the accessibility phase, so a row made
    /// again or scrolled in that the frame's walk or build put in the tree is found there. A row that is
    /// realized but not in the tree yet, or not realized yet (a move that scrolled to it, whose rows come
    /// with the layout refresh), leaves the reader's focus where it is: the refresh that brings the row in
    /// moves it (<see cref="AccessibilityTreeBuilder.TryRefreshInPlace"/>), so the focus event goes out on
    /// a node the reader can read. A list with no node in the tree is left to the tree that has one. A
    /// lookup down the list's ancestors and a scan of its rows a list moved; no tree is built.
    /// </summary>
    private void PatchA11yCurrentRows(AccessibilityNode tree)
    {
        try
        {
            foreach (var element in _a11yCurrentRows)
            {
                if (element is not IAccessibleItemSource rows || FindNodeDown(tree, element) is not { TracksCurrentRow: true } node)
                    continue;
                int row = AccessibilityTreeBuilder.CurrentRowOf(rows, node.Children);
                if (row == node.CurrentRow) continue;
                // Not found: the cursor's row is on its way into the tree (made again, or scrolled in and not
                // realized yet), unless the cursor is on nothing or its row has no node of its own.
                if (row < 0 && (uint)rows.CurrentIndex < (uint)rows.ItemCount
                    && (rows.RowOfItem(rows.CurrentIndex) is not { } realized || AccessibilityTreeBuilder.IsSemantic(realized)))
                    continue;
                node.ReplaceCurrentRow(row);
                _a11yCurrentMoved = true;
            }
        }
        finally
        {
            _a11yPaths.Clear();
        }
    }

    /// <summary>
    /// The rows a focus move opened and closed (<see cref="_a11yRowLists"/>), patched in the applied tree: in
    /// each list's node, found down its ancestors, the item whose row holds the focus now gets the row's nodes,
    /// built as a build builds them (<see cref="AccessibilityTreeBuilder.BuildOpenRow"/>), and every other item
    /// that had a row's nodes has none; the bridge is handed the nodes added and removed, as a build's diff
    /// lists them, and is told the focus on the node it waited for (<see cref="NotifyPendingA11yFocus"/>). A
    /// lookup down the list's ancestors, a scan of its items' nodes and the row's own nodes; no tree is built.
    /// Every such move built and diffed the whole window's tree with a reader: a click on a line of Vesper's
    /// reader, on a code line of Junction's Commit diff, a focus move from such a line back to the list.
    /// <para>False, writing nothing, when the tree must be built: a list that is the window's root or in an
    /// overlay (whose part is built on its own), has no node in the tree, or whose node's items are not its
    /// items now (in number, or served on demand: a row opening or closing crosses that, items made or
    /// taken away).</para>
    /// </summary>
    private bool TryPatchA11yOpenRows(AccessibilityNode tree)
    {
        var (added, removed, made) = (_a11yRowsAdded, _a11yRowsRemoved, _a11yRowsMade);
        try
        {
            foreach (var list in _a11yRowLists)
            {
                if (list is not IAccessibleItemSource { PublishesItemNodes: true } source || !IsUnderRoot(list)
                    || FindNodeDown(tree, list) is not { } node || !ReferenceEquals(node.ItemSource, source)
                    || node.IsVirtualItemContainer)
                    return false;
                var items = node.Children;
                int count = source.ItemCount;
                if (items.Count != count || count > _a11yMaxEager) return false;
                int open = AccessibilityTreeBuilder.OpenItemOf(list, source, _focusManager);
                for (int i = 0; i < count; i++)
                {
                    var item = items[i];
                    if (i == open || item.Children.Count == 0) continue;
                    // As a diff lists them: each subtree deepest first, its parent the item as it was.
                    var was = item.ChildrenStandIn();
                    var rows = item.Children;
                    for (int c = 0; c < rows.Count; c++) AccessibilityTreeBuilder.RemoveRecursive(removed, rows[c], was);
                    made.Add((item, []));
                }
                if (open < 0 || items[open].Children.Count != 0) continue;
                if (AccessibilityTreeBuilder.BuildOpenRow(_root!, list, source, _focusManager, _a11yMaxEager) is not { } nodes)
                    return false;
                if (nodes.Length == 0) continue;
                foreach (var row in nodes) AccessibilityTreeBuilder.AddRecursive(added, row, items[open]);
                made.Add((items[open], nodes));
            }
            foreach (var (item, children) in made) item.ReplaceChildren(children);
            if (added.Count > 0 || removed.Count > 0)
            {
                var diff = A11yPatchDiff();
                diff.Added.AddRange(added);
                diff.Removed.AddRange(removed);
                _accessibilityBridge.ApplyChanges(diff, tree);
            }
            NotifyPendingA11yFocus(tree);
            return true;
        }
        finally
        {
            added.Clear();
            removed.Clear();
            made.Clear();
            _a11yPaths.Clear();
            _a11yLentDiff?.Clear();
        }

        bool IsUnderRoot(Element element)
        {
            var top = element;
            while (top.Parent is { } parent) top = parent;
            return !ReferenceEquals(element, _root) && ReferenceEquals(top, _root);
        }
    }

    /// <summary>
    /// The diff a patch or a layout refresh made in place hands the bridge. For a bridge that is done
    /// with it when the call returns (<see cref="ITreeDiffBorrower"/>: the UIA and AT-SPI bridges),
    /// the window's own, empty, which the caller empties again after the call: a new one was four
    /// lists and the changes' array, about 280 bytes a keystroke, a check box's click or a list
    /// cursor's key. For any other bridge, a new one, which it may keep (the headless bridge records
    /// every diff it is handed).
    /// </summary>
    private TreeDiff A11yPatchDiff() =>
        _accessibilityBridge is ITreeDiffBorrower ? _a11yLentDiff ??= new TreeDiff() : new TreeDiff();

    /// <summary>Adds each element's node in the applied tree to <see cref="_a11yPatchTargets"/>, with
    /// its place in the tree. A leaf told twice (a number field's value and its range) is added once.
    /// A text whose leaf is made again in the frame (a field's placeholder changed with a keystroke) is
    /// left to the leaf, which tells its text with the rest, in a diff's order
    /// (<see cref="AccessibilityTreeBuilder.RemakeLeaf"/>). False when an element has no node there.</summary>
    private bool AddPatchTargets(AccessibilityNode tree, List<Element> elements, A11yPatchKind kind)
    {
        var targets = _a11yPatchTargets;
        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if (kind == A11yPatchKind.Leaf && IsLeafTarget(element)) continue;
            if (kind == A11yPatchKind.Text && _a11yLeafChanged.Contains(element)) continue;
            int start = _a11yPaths.Count;
            if (FindNodeDown(tree, element) is not { } node) return false;
            targets.Add(new A11yPatchTarget(node, element, kind, start, _a11yPaths.Count - start));
        }
        return true;

        bool IsLeafTarget(Element element)
        {
            foreach (var target in targets)
                if (target.Kind == A11yPatchKind.Leaf && ReferenceEquals(target.Element, element)) return true;
            return false;
        }
    }

    /// <summary>
    /// The node of <paramref name="element"/> in the applied tree, found down the element's ancestors
    /// from the root, and its place there, the child index at each step, added to
    /// <see cref="_a11yPaths"/>: each ancestor that has a node of its own (a semantic one) has it among
    /// the children of the node above, and the rest pass theirs up. So it looks only at the children of
    /// the nodes on the way, not at the whole tree. An element in an open overlay is found down from the
    /// overlay's node, a child of the root node after the root's own children (the overlay's content
    /// always has a node), and so is one in an overlay closed since the last frame, whose part that frame
    /// takes out (the focus leaving a closing palette's field). Null when the element has no node there:
    /// it is in neither tree (an overlay's closed before), or the tree was built otherwise than its
    /// ancestors say now (one that became semantic
    /// since, a row of a list whose items stand for its rows that does not hold the focus any more, a
    /// button whose name is the text inside, an overlay opened since), and a rebuild makes what it makes.
    /// A row's elements have their nodes under their item's, a child of the list's node at the item's
    /// index.
    /// </summary>
    private AccessibilityNode? FindNodeDown(AccessibilityNode tree, Element element)
    {
        var chain = _a11yChain;
        try
        {
            var top = element;
            while (top.Parent is { } parent)
            {
                chain.Add(top);
                top = parent;
            }
            var node = tree;
            if (!ReferenceEquals(top, _root))
            {
                int at = OverlayNodeIndex(tree, top);
                if (at < 0) at = ClosedOverlayNodeIndex(tree, top);
                if (at < 0) return null;
                _a11yNodesScanned += tree.Children.Count - at;
                _a11yPaths.Add(at);
                node = tree.Children[at];
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var step = chain[i];
                if (step.Parent is IAccessibleItemSource { PublishesItemNodes: true } list)
                {
                    int item = list.ItemOfRow(step);
                    if ((uint)item >= (uint)node.Children.Count) return null;
                    _a11yNodesScanned++;
                    _a11yPaths.Add(item);
                    node = node.Children[item];
                }
                if (i > 0 && !AccessibilityTreeBuilder.IsSemantic(step)) continue;
                // By index: foreach over the interface boxes an enumerator.
                var children = node.Children;
                int found = -1;
                for (int c = 0; c < children.Count; c++)
                {
                    if (children[c].ElementId != step.Id) continue;
                    found = c;
                    break;
                }
                _a11yNodesScanned += found < 0 ? children.Count : found + 1;
                if (found < 0) return null;
                _a11yPaths.Add(found);
                node = children[found];
            }
            return node;
        }
        finally
        {
            chain.Clear();
        }
    }

    /// <summary>The open overlay a reader sees whose tree holds <paramref name="element"/>; null for
    /// the main tree, or an element in neither.</summary>
    private OverlayEntry? OverlayHolding(Element element)
    {
        var top = element;
        while (top.Parent is { } parent) top = parent;
        if (ReferenceEquals(top, _root)) return null;
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (_overlays[i].IsHitTestable && ReferenceEquals(_overlays[i].Content, top)) return _overlays[i];
        return null;
    }

    /// <summary>Whether <paramref name="element"/> is in an open overlay a reader sees that opened
    /// since the applied tree was built, so no node of that tree is its.</summary>
    private bool InOverlayOpenedSince(Element element) => OverlayHolding(element) is { A11yOpened: true };

    /// <summary>Where, among the root node's children, the part of an overlay closed since the last
    /// frame whose content is <paramref name="content"/> still is in <paramref name="tree"/>; -1 when
    /// there is none.</summary>
    private int ClosedOverlayNodeIndex(AccessibilityNode tree, Element content)
    {
        if (!_a11yOverlaysClosed.Contains(content)) return -1;
        var children = tree.Children;   // by index: foreach over the interface boxes an enumerator
        for (int c = children.Count - 1; c >= 0; c--)
            if (children[c].ElementId == content.Id) return c;
        return -1;
    }

    /// <summary>Takes out of the frame's patch lists the elements in an open overlay whose part of the
    /// tree is built in this frame (<see cref="TryRebuildOverlays"/>), again or for the first time as it
    /// opened: its diff tells their changes, and a node mounted since has nothing to patch. And the
    /// elements in neither tree: one
    /// that told a change and was then taken out (a palette's "no matches" line as the list came
    /// back) has no node, and whatever took it out marked the tree it left for structure.</summary>
    private void DropPatchTargetsInStaleOverlays()
    {
        Drop(_a11ySelectionMoved);
        Drop(_a11yTextChanged);
        Drop(_a11yLeafChanged);
        Drop(_a11yOwnSelection);
        Drop(_a11yRangeChanged);

        void Drop(List<Element> elements)
        {
            for (int i = elements.Count - 1; i >= 0; i--)
            {
                int at = OverlayIndexOf(elements[i]);
                if (at == -2 || (at >= 0 && _overlays[at] is { IsHitTestable: true } overlay
                        && (overlay.A11yStale || overlay.A11yOpened)))
                    elements.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Builds again the part of the applied tree of each open overlay that changed since it was built
    /// (<see cref="OverlayEntry.A11yStale"/>: its children, its layout, its place, a scroll inside), puts
    /// it in place of the old part among the root node's children (one reference write each, as a
    /// leaf's patch), and hands the bridge the parts' diffs as one, in the overlays' order. A command
    /// palette's keystroke, which changes the list under the field, built the whole window's tree, in
    /// an app of a few thousand nodes for the palette's few hundred. An overlay opened since
    /// (<see cref="OverlayEntry.A11yOpened"/>) has its part built and put after the others, and one
    /// closed since has its part taken out (<see cref="SwapOverlayParts"/>), as a build makes the root
    /// node's children; the diff lists them as a build's diff would: what the frame's patches found
    /// first (<see cref="_a11yPatchedFirst"/>), the open parts' changes in their order, the new parts'
    /// nodes added, the closed parts' nodes removed last. Each opening and each closing built the whole
    /// window's tree: over Junction's History (1,114 nodes) a context menu's 14 nodes 101.7 KB to open
    /// and 99.0 to close, the palette's 55 106.5 and 99.0. The rest of the tree is the one applied, with
    /// whatever was patched into it; a change of it waits for its own refresh, as it would between
    /// rebuilds. False, building nothing, when the tree must be built whole
    /// (<see cref="CanRebuildOverlays"/>).
    /// </summary>
    private bool TryRebuildOverlays()
    {
        if (_previousA11yTree is not { } tree || !CanRebuildOverlays(tree)) return false;
        TreeDiff? diff = null;
        var (come, gone) = (_a11yPartsCome, _a11yPartsGone);
        try
        {
            if (_a11yPatchedFirst.Count > 0) Merged().PropertyChanged.AddRange(_a11yPatchedFirst);
            SwapOverlayParts(tree, come, gone);
            for (int i = 0; i < _overlays.Count; i++)
            {
                var overlay = _overlays[i];
                if (!overlay.IsHitTestable) continue;
                if (overlay.A11yOpened)
                {
                    // Built and put in place by the swap: all of it is new.
                    overlay.A11yOpened = false;
                    overlay.A11yStale = false;
                    continue;
                }
                if (!overlay.A11yStale) continue;
                overlay.A11yStale = false;
                int at = OverlayNodeIndex(tree, overlay.Content);
                var part = AccessibilityTreeBuilder.Build(overlay.Content, _focusManager, overlay.X, overlay.Y, tree.ScrollOffset, _a11yMaxEager);
                AccessibilityOverlayPartsBuilt++;
                var partDiff = AccessibilityTreeDiffer.Diff(tree.Children[at], part);
                tree.ReplaceChild(at, part);
                if (partDiff.IsEmpty) continue;
                if (diff is null) diff = partDiff;
                else
                {
                    diff.Added.AddRange(partDiff.Added);
                    diff.Removed.AddRange(partDiff.Removed);
                    diff.Reordered.AddRange(partDiff.Reordered);
                    diff.PropertyChanged.AddRange(partDiff.PropertyChanged);
                }
            }
            // A build's diff lists the new parts after what changed in the parts there were, and the
            // parts gone after all of that.
            if (come.Count > 0) Merged().Added.AddRange(come);
            if (gone.Count > 0) Merged().Removed.AddRange(gone);
            if (diff is { IsEmpty: false }) _accessibilityBridge.ApplyChanges(diff, tree);
        }
        finally
        {
            _a11yPatchedFirst.Clear();
            come.Clear();
            gone.Clear();
            _a11yLentDiff?.Clear();
        }
        _a11yFocusElement = _focusManager.FocusedElement;
        NotifyPendingA11yFocus(tree);
        return true;

        TreeDiff Merged() => diff ??= A11yPatchDiff();
    }

    // The nodes of the parts put in the tree for the overlays opened since the last frame, and of those
    // taken out for the ones closed (SwapOverlayParts), kept for the diff and emptied after it.
    private readonly List<AddedNode> _a11yPartsCome = [];
    private readonly List<RemovedNode> _a11yPartsGone = [];

    /// <summary>
    /// Whether the open overlays' parts can be built on their own (<see cref="TryRebuildOverlays"/>):
    /// as <see cref="CanSwapOverlayParts"/> says, and a focus move onto an element with no node waits
    /// for the tree that has one, which a part built here has only when the element is in it.
    /// </summary>
    private bool CanRebuildOverlays(AccessibilityNode tree) =>
        CanSwapOverlayParts(tree) && (_a11yPendingFocusId is not { } pending || (_focusManager.FocusedElement is { } focused
            && focused.Id == pending && OverlayHolding(focused) is { A11yStale: true } or { A11yOpened: true }));

    /// <summary>
    /// Whether the parts of the overlays opened or closed since the last frame can be put in the applied
    /// tree or taken out of it on their own (<see cref="SwapOverlayParts"/>): each overlay a reader sees
    /// has a part there but one opened since, which has none, and no overlay closed since is open again
    /// (with the content it closed with: a build diffs its old part against its new).
    /// </summary>
    private bool CanSwapOverlayParts(AccessibilityNode tree)
    {
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i] is { IsHitTestable: true } overlay && (OverlayNodeIndex(tree, overlay.Content) < 0) != overlay.A11yOpened)
                return false;
        foreach (var content in _a11yOverlaysClosed)
            if (OverlayHolding(content) is not null) return false;
        return true;
    }

    /// <summary>
    /// Takes the parts of the overlays closed since the last frame out of the root node's children and
    /// puts the parts of those opened since, built now, after the rest, in their order: one new array,
    /// written once (a reader on another thread walks the old children or the new, each whole). As a
    /// diff lists them: each new part's nodes go to <paramref name="come"/>, the part's own first; the
    /// nodes taken out to <paramref name="gone"/> in the tree's order, each subtree deepest first, with a
    /// stand-in for the root node as it was as their parent. Returns the children the root node had, or
    /// null when nothing came or went.
    /// </summary>
    private AccessibilityNode[]? SwapOverlayParts(AccessibilityNode tree, List<AddedNode> come, List<RemovedNode> gone)
    {
        var children = tree.Children;
        int kept = 0, opened = 0;
        for (int c = 0; c < children.Count; c++)
            if (!IsClosedPart(children[c])) kept++;
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i] is { IsHitTestable: true, A11yOpened: true }) opened++;
        if (kept == children.Count && opened == 0) return null;
        var was = tree.ChildrenStandIn();
        var next = new AccessibilityNode[kept + opened];
        int n = 0;
        for (int c = 0; c < children.Count; c++)
        {
            var child = children[c];
            if (!IsClosedPart(child)) next[n++] = child;
            else AccessibilityTreeBuilder.RemoveRecursive(gone, child, was);
        }
        for (int i = 0; i < _overlays.Count; i++)
        {
            if (_overlays[i] is not { IsHitTestable: true, A11yOpened: true } overlay) continue;
            var part = AccessibilityTreeBuilder.Build(overlay.Content, _focusManager, overlay.X, overlay.Y, tree.ScrollOffset, _a11yMaxEager);
            AccessibilityOverlayPartsBuilt++;
            next[n++] = part;
            AccessibilityTreeBuilder.AddRecursive(come, part, tree);
        }
        tree.ReplaceChildren(next);
        return was.ChildArray;

        bool IsClosedPart(AccessibilityNode node)
        {
            foreach (var content in _a11yOverlaysClosed)
                if (node.ElementId == content.Id) return true;
            return false;
        }
    }

    /// <summary>
    /// A coalesced layout refresh, or a frame whose elements' children changed, without a tree: the
    /// elements are walked against the applied tree by the builder's rules
    /// (<see cref="AccessibilityTreeBuilder.TryRefreshInPlace"/>), and what a build would make otherwise
    /// is written in place — a box moved in its scroll views' content, a node gone out of view or come
    /// into it, a scroll view's offset and geometry, a node whose own properties changed (made again, as
    /// a leaf's patch makes it, with its children carried over when it has them), a node's children
    /// added, gone or in another order (only the new ones built) — and the bridge is handed the changes
    /// the build's diff would have reported, in its order: as patched properties, or, with nodes added
    /// or removed, as that diff. A pure scroll writes one offset and the offscreen states: each wheel
    /// turn over a 1,000-row list built and diffed 3,001 nodes, and a reader walking a list at its own
    /// pace one tree per key; a row a key made again in a composite list built and diffed the whole
    /// window's tree, and so did a pane renamed after its folder. Whatever a list's selection, a caret
    /// or a leaf told since is in that, as it is in a build's diff. False, writing nothing, when a build
    /// would make another tree than that (a described node or a list's item with children whose own
    /// properties changed, a list whose items cross the number served on demand, a change no diff
    /// tells), and the tree is built then, as it always was. An overlay opened or closed since the last
    /// frame has its part put in or taken out first (<see cref="SwapOverlayParts"/>), and the walk takes
    /// the tree with the parts there are now; its nodes go in the walk's diff after the walk's own, as in
    /// a build's. When the walk then cannot be made in place, the root node gets its children back.
    /// </summary>
    private bool TryRefreshA11yInPlace()
    {
        if (_previousA11yTree is not { } tree || AccessibilityBuildsEveryRefresh) return false;
        if (_a11yRefreshSkips > 0)
        {
            _a11yRefreshSkips--;
            AccessibilityLayoutRefreshesSkipped++;
            return false;
        }
        if (_a11yOverlaysCameOrWent && !CanSwapOverlayParts(tree)) return false;
        var refresh = _a11yRefresh;
        var parts = _a11yOverlayParts;
        var (come, gone) = (_a11yPartsCome, _a11yPartsGone);
        try
        {
            var before = _a11yOverlaysCameOrWent ? SwapOverlayParts(tree, come, gone) : null;
            for (int i = 0; i < _overlays.Count; i++)
                if (_overlays[i] is { IsHitTestable: true } overlay) parts.Add((overlay.Content, overlay.X, overlay.Y));
            // While the window's size moves (a structure walk during a live resize: rows coming into view, a
            // path trail dropping a segment), the kept nodes' moves wait for the layout refresh made once the
            // size rests (A11yLayoutRested), which tells each of them once (_a11yMovesHeld). Each walk of a
            // Vesper drag told every node it moved, 106–139 BoundingRectangle raises a walk in a real window.
            refresh.HoldMoves = A11yClockMs - _lastA11ySizeMs < A11yCoalesceMs;
            if (!AccessibilityTreeBuilder.TryRefreshInPlace(tree, _root!, parts, _focusManager, refresh, _a11yMaxEager))
            {
                if (before is not null) tree.ReplaceChildren(before);
                AccessibilityLayoutRefreshMismatch = refresh.Mismatch;
                _a11yRefreshSkips = (1 << Math.Min(++_a11yRefreshFailures, 4)) - 1;
                return false;
            }
            _a11yRefreshFailures = 0;
            refresh.Apply();
            if (refresh.MovesHeld) _a11yMovesHeld = true;
            if (refresh.Currents.Count > 0 || refresh.CurrentRows.Count > 0) _a11yCurrentMoved = true;
            AccessibilityLayoutRefreshesInPlace++;
            if (refresh.Structural || come.Count > 0 || gone.Count > 0)
            {
                // What a build's diff would be, of the tree that is that build now: the bridge takes
                // the nodes added and lets go of those removed, as it does for a build.
                AccessibilityStructureRefreshesInPlace++;
                var diff = A11yPatchDiff();
                diff.Added.AddRange(refresh.Added);
                diff.Added.AddRange(come);
                diff.Removed.AddRange(refresh.Removed);
                diff.Removed.AddRange(gone);
                diff.Reordered.AddRange(refresh.Reordered);
                diff.PropertyChanged.AddRange(refresh.Changes);
                _accessibilityBridge.ApplyChanges(diff, tree);
            }
            else if (refresh.Changes.Count > 0)
            {
                var patch = A11yPatchDiff();
                patch.PropertyChanged.AddRange(refresh.Changes);
                _accessibilityBridge.ApplyPatchedProperties(patch, tree);
            }
            _a11yFocusElement = _focusManager.FocusedElement; // what the walk compared against
            NotifyPendingA11yFocus(tree);
            return true;
        }
        finally
        {
            refresh.Clear();
            parts.Clear();
            come.Clear();
            gone.Clear();
            _a11yLentDiff?.Clear();
        }
    }

    /// <summary>A layout refresh came due and told everything, as of <paramref name="nowMs"/>: built
    /// a tree, or brought the applied one up to date in place. It tells a range's value as it is now,
    /// and the open overlays' parts, too.</summary>
    private void A11yRefreshed(long nowMs)
    {
        if (_a11yRangeRefreshPending)
        {
            _a11yRangeRefreshPending = false;
            _lastA11yRangeMs = nowMs;
        }
        _a11yRangeChanged.Clear();
        _a11yLayoutRefreshPending = false;
        _a11yOverlayRefreshPending = false;
        for (int i = 0; i < _overlays.Count; i++) _overlays[i].A11yStale = _overlays[i].A11yOpened = false;
        _lastA11yRebuildMs = nowMs;
        _lastA11yOverlayRebuildMs = nowMs;
    }

    /// <summary>Where, among the root node's children, the node of an open overlay a reader sees whose
    /// content is <paramref name="content"/> is in <paramref name="tree"/>; -1 when there is none.
    /// The overlays' nodes come last, in the order they opened, so the search starts at the end.</summary>
    private int OverlayNodeIndex(AccessibilityNode tree, Element content)
    {
        bool open = false;
        for (int i = _overlays.Count - 1; i >= 0 && !open; i--)
            open = _overlays[i].IsHitTestable && ReferenceEquals(_overlays[i].Content, content);
        if (!open) return -1;
        var children = tree.Children;   // by index: foreach over the interface boxes an enumerator
        for (int c = children.Count - 1; c >= 0; c--)
            if (children[c].ElementId == content.Id) return c;
        return -1;
    }

    /// <summary>Sorts the targets into the order of their nodes in the tree (an insertion sort: a
    /// frame has a few).</summary>
    private void SortByTreeOrder(List<A11yPatchTarget> targets)
    {
        for (int i = 1; i < targets.Count; i++)
        {
            var target = targets[i];
            int j = i - 1;
            for (; j >= 0 && ComparePlaces(targets[j], target) > 0; j--)
                targets[j + 1] = targets[j];
            targets[j + 1] = target;
        }
    }

    /// <summary>Which of two nodes comes first in the tree, from their child indices from the root: an
    /// ancestor before its descendants.</summary>
    private int ComparePlaces(in A11yPatchTarget a, in A11yPatchTarget b)
    {
        int common = Math.Min(a.PathLength, b.PathLength);
        for (int k = 0; k < common; k++)
        {
            int d = _a11yPaths[a.PathStart + k] - _a11yPaths[b.PathStart + k];
            if (d != 0) return d;
        }
        return a.PathLength - b.PathLength;
    }

    /// <summary>Finds the nodes of two elements in one walk of the whole tree, which stops once it
    /// has both. For what <see cref="FindA11yNodeDown"/> does not find.</summary>
    private bool FindNodes(AccessibilityNode node, ElementId? a, ElementId? b,
        ref AccessibilityNode? foundA, ref AccessibilityNode? foundB)
    {
        AccessibilityFocusNodesVisited++;
        if (a is { } ia && node.ElementId == ia) foundA = node;
        if (b is { } ib && node.ElementId == ib) foundB = node;
        if ((a is null || foundA is not null) && (b is null || foundB is not null)) return true;
        // By index: foreach over the interface boxes an enumerator per node.
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
            if (FindNodes(children[i], a, b, ref foundA, ref foundB)) return true;
        return false;
    }

    /// <summary>
    /// The node of <paramref name="element"/> in <paramref name="tree"/> (the applied tree, or the
    /// one just built): found down its ancestors, or, where that finds none, by a walk of the whole
    /// tree. Null when the element has none there (flattened out as a decorative container, not in
    /// the tree yet) or there is no tree.
    /// </summary>
    private AccessibilityNode? FindA11yNode(AccessibilityNode? tree, Element? element)
    {
        if (tree is null || element is null) return null;
        AccessibilityNode? node = FindA11yNodeDown(tree, element), none = null;
        if (node is null) FindNodes(tree, element.Id, null, ref node, ref none);
        return node;
    }

    /// <summary>
    /// The node of <paramref name="element"/> in <paramref name="tree"/>, found down its ancestors
    /// from the root as a patch finds its nodes (<see cref="FindNodeDown"/>): only the children of
    /// the nodes on the way are looked at, not the whole tree. Null when the element is null, or that
    /// way finds no node of it: it has none, or the tree was built otherwise than its ancestors say
    /// now (one taken out, moved, or semantic since, an overlay closed or opened since), which a walk
    /// of the whole tree is left to find. Leaves <see cref="_a11yPaths"/> as it found it.
    /// </summary>
    private AccessibilityNode? FindA11yNodeDown(AccessibilityNode tree, Element? element)
    {
        if (element is null) return null;
        int paths = _a11yPaths.Count;
        _a11yNodesScanned = 0;
        var node = FindNodeDown(tree, element);
        AccessibilityFocusNodesVisited += _a11yNodesScanned;
        _a11yPaths.RemoveRange(paths, _a11yPaths.Count - paths);
        // The root's own node is found without a look at it.
        return node is not null && node.ElementId == element.Id ? node : null;
    }
}
