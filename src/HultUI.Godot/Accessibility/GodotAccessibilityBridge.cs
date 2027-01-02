using System.Runtime.InteropServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using G = global::Godot;
using Role = Godot.AccessibilityServer.AccessibilityRole;

namespace HultUI.Godot.Accessibility;

/// <summary>
/// Shows a control's HultUI tree to screen readers, as Godot's own accessibility elements under the control's.
///
/// <para>HultUI's frame says what changed. What each element is to say is worked out there (<see cref="Refresh"/>), and
/// told when Godot asks for it, later in the same frame (<see cref="Update"/>). Godot asks nobody before a reader is there,
/// and until it has asked once HultUI builds no tree.</para>
/// </summary>
/// <remarks>Everything on Godot's main thread, which is HultUI's. <c>startOver</c> has the window tell its whole tree when
/// somebody next listens.</remarks>
internal sealed class GodotAccessibilityBridge(IGodotElements godot, IAccessibilityActionHost host, Action startOver)
    : IAccessibilityBridge, ITreeDiffBorrower, IEagerItemsLimit
{
    /// <summary>Where a longer list has only the items in view told.</summary>
    internal const int MaxItems = 200;

    /// <summary>A longer text is told in pieces of this many lines: the one with the caret, and its neighbours.</summary>
    internal const int LinesAtATime = 100;

    /// <summary>How long an announcement stays in the tree. A reader has read it by then.</summary>
    internal const long AnnouncementMs = 5000;

    private const long ListeningEveryMs = 1000;

    private sealed class Element(ElementId id, G.Rid rid)
    {
        public readonly ElementId Id = id;
        public readonly G.Rid Rid = rid;
        /// <summary>On Linux, around a list: it has how many there are. AccessKit gives an element the number of what it is
        /// in, also the list itself, and Orca counts the list by that.</summary>
        public G.Rid Counts;
        public GodotNode Node = null!;
        public List<G.Rid> Children = [];
        public Action<GodotActions, GodotRequest> Asked = null!;
        /// <summary>Its name says what is drawn inside it.</summary>
        public bool Covers;
        /// <summary>It is inside something whose name says it.</summary>
        public bool Covered;
        public bool Scrolls;
        /// <summary>A reader may know it.</summary>
        public bool Told;
        public bool Changed;
        public bool Gone;
        public int Walk;
        public TextOf? Text;
        /// <summary>Those told of a list that has too many for a node each.</summary>
        public List<Element>? Items;
    }

    private struct Line
    {
        /// <summary>None until it is told.</summary>
        public G.Rid Rid;
        public float Width;
        public GodotTextLine Says;
        public bool Moved;
        /// <summary>Where it starts in the whole text.</summary>
        public int Start;
    }

    private sealed class TextOf
    {
        public AccessibleText Text = null!;
        public readonly List<Line> Lines = [];
    }

    private sealed record Announcement(G.Rid Rid, GodotNode Node)
    {
        public bool Told;
        public long GoesAt = long.MaxValue;
    }

    private readonly IAccessibilityEditActions? _edits = host as IAccessibilityEditActions;
    private readonly Dictionary<ElementId, Element> _elements = [];
    private readonly List<Element> _changed = [];
    private readonly List<Announcement> _announcements = [];

    // What the frame said, until Refresh.
    private readonly Dictionary<ElementId, AccessibilityNode> _nodes = [];
    private readonly List<AccessibilityNode> _scrolled = [];
    private bool _walkDue;
    private int _walk;

    private G.Rid _top;
    private G.Transform2D _place = G.Transform2D.Identity;
    private readonly List<G.Rid> _rootChildren = [];
    private readonly List<G.Rid> _topChildren = [];
    private bool _topChanged;

    private bool _asked, _listening, _askAgain;
    private long _listeningAt;
    private static int s_listeners;

    private bool _focusKnown, _hasHolder, _holderTracksItems, _holderHasFollower;
    private ElementId _holder, _target;
    private G.Rid _toldFocus;

    private readonly Stack<List<G.Rid>> _lists = new();
    private readonly Stack<List<int>> _places = new();

    // ──── is anybody there ────

    public bool IsActive => _listening;

    int IEagerItemsLimit.MaxEagerVirtualItems => MaxItems;

    private void Listen(bool listening)
    {
        if (_listening == listening) return;
        _listening = listening;
        s_listeners += listening ? 1 : -1;
        AccessibilityClients.Report(s_listeners > 0);
        host.ActiveChanged();
    }

    /// <summary>Once a frame, before HultUI's. Reads the time and little else while no reader is there.
    /// <paramref name="place"/> is where in the control HultUI's units are.</summary>
    public void Tick(long now, G.Transform2D place)
    {
        if (!_asked) return;
        // On Windows a reader that closes says nothing: Godot stops asking.
        if (now >= _listeningAt)
        {
            _listeningAt = now + ListeningEveryMs;
            Listen(godot.IsListening);
        }
        if (place != _place)
        {
            _place = place;
            TopChanged();
        }
        for (int i = _announcements.Count - 1; i >= 0; i--)
        {
            var said = _announcements[i];
            if (!said.Told) continue;
            if (said.GoesAt == long.MaxValue) said.GoesAt = now + AnnouncementMs;
            if (now < said.GoesAt) continue;
            _announcements.RemoveAt(i);
            godot.Free(said.Rid);
            TopChanged();
        }
        if (_askAgain) godot.QueueUpdate();
        _askAgain = false;
    }

    /// <summary>The control leaves the scene, or Godot lets go of all its elements: ours go too, until it asks again.</summary>
    public void Stop()
    {
        foreach (var element in _elements.Values)
        {
            godot.Free(element.Rid);
            if (element.Counts.IsValid) godot.Free(element.Counts);
        }
        foreach (var said in _announcements) godot.Free(said.Rid);
        if (_top.IsValid) godot.Free(_top);
        _top = default;
        _elements.Clear();
        _changed.Clear();
        _announcements.Clear();
        _nodes.Clear();
        _scrolled.Clear();
        _rootChildren.Clear();
        _toldFocus = default;
        _walkDue = _asked = _askAgain = _focusKnown = _hasHolder = false;
        _holder = _target = default;
        Listen(false);
        startOver();
    }

    // ──── what HultUI's frame says ────

    public void ApplyChanges(TreeDiff diff, AccessibilityNode root)
    {
        if (diff.Added.Count > 0 || diff.Removed.Count > 0 || diff.Reordered.Count > 0) _walkDue = true;
        foreach (var change in diff.PropertyChanged)
        {
            if (change.PropertyName == AccessibilityProperties.Role) _walkDue = true;
            if (change.PropertyName == AccessibilityProperties.ScrollPosition) _scrolled.Add(change.Node);
            _nodes[change.Node.ElementId] = change.Node;
            // Orca says the letters that are new in a field: "1" as a time goes from 30 minutes to 31.
            if (godot.ThroughAtSpi && change.PropertyName == AccessibilityProperties.Value && _hasHolder && change.Node.ElementId == _holder
                && GodotNodeMapper.IsFieldOfOneValue(change.Node))
                Announce(change.Node, change.Node.Value!, AnnouncementPoliteness.Assertive);
        }
    }

    public void NotifyChangesApplied(AccessibilityNode root)
    {
        Refresh(root);
        // The one that had the focus before anybody listened is in no change.
        if (!_focusKnown) NotifyFocusChanged(FindFocused(root));
        // A key that moves a list's selection moves the reader's focus with no focus change.
        if (_hasHolder && (_holderTracksItems || _holderHasFollower) && Find(root, _holder) is { } holder)
            TakeFocus(holder, _holderHasFollower ? FollowerIn(holder, _holder) : null);
    }

    public void NotifyFocusChanged(AccessibilityNode? focused)
    {
        _focusKnown = true;
        _hasHolder = focused is not null;
        _holder = focused?.ElementId ?? default;
        _holderTracksItems = focused is not null && AccessibilityFocus.HasItems(focused);
        var follower = focused is null ? null : FollowerIn(focused, _holder);
        _holderHasFollower = follower is not null;
        TakeFocus(focused, follower);
    }

    private void TakeFocus(AccessibilityNode? holder, AccessibilityNode? follower)
    {
        var target = holder is null ? default : AccessibilityFocus.TargetOf(holder, follower);
        if (target == _target) return;
        _target = target;
        if (_listening) godot.QueueUpdate();
    }

    /// <summary>The list in <paramref name="node"/> whose current item stands for the focus <paramref name="holder"/> has.</summary>
    private static AccessibilityNode? FollowerIn(AccessibilityNode node, ElementId holder)
    {
        foreach (var child in node.Children)
        {
            if (child.FocusHolder == holder) return child;
            if (FollowerIn(child, holder) is { } found) return found;
        }
        return null;
    }

    private static AccessibilityNode? Find(AccessibilityNode node, ElementId id)
    {
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    private static AccessibilityNode? FindFocused(AccessibilityNode node)
    {
        if (node.IsFocused) return node;
        foreach (var child in node.Children)
            if (FindFocused(child) is { } found) return found;
        return null;
    }

    /// <summary>An element of its own for each: one that is new and live is read as it appears, also when it says what the
    /// last one said.</summary>
    public void Announce(AccessibilityNode? source, string text, AnnouncementPoliteness politeness)
    {
        if (!_listening || string.IsNullOrEmpty(text)) return;
        _announcements.Add(new Announcement(godot.Create(Role.StaticText), new GodotNode
        {
            Role = Role.StaticText,
            Value = text,
            Language = source?.Language ?? "",
            Live = politeness == AnnouncementPoliteness.Assertive
                ? G.AccessibilityServer.AccessibilityLiveMode.Assertive : G.AccessibilityServer.AccessibilityLiveMode.Polite,
        }));
        TopChanged();
    }

    private void TopChanged()
    {
        _topChanged = true;
        godot.QueueUpdate();
    }

    // ──── what each element is to say ────

    /// <summary>Brings the elements up to date with what the frame said. Outside Godot's update, where elements can go.</summary>
    private void Refresh(AccessibilityNode root)
    {
        foreach (var node in _nodes.Values)
        {
            if (_walkDue) break;
            _walkDue = !TryChange(node);
        }
        if (_walkDue) WalkAll(root);
        else
        {
            foreach (var node in _scrolled) Place(node, scrolls: false);
            Serve(root);
        }
        _nodes.Clear();
        _scrolled.Clear();
        _walkDue = false;
        if (_changed.Count > 0 || _topChanged) godot.QueueUpdate();
    }

    /// <summary>A change in the node alone. False where it changes what else is told.</summary>
    private bool TryChange(AccessibilityNode node)
    {
        if (!_elements.TryGetValue(node.ElementId, out var element))
            // One that was not told, and still is not.
            return !GodotNodeMapper.IsTold(node, IsCovered(node));
        if (!GodotNodeMapper.IsTold(node, element.Covered) || GodotNodeMapper.Covers(node) != element.Covers) return false;
        Take(element, GodotNodeMapper.Map(node, element.Node.SetIndex, element.Node.SetSize, element.Scrolls, godot.ThroughAtSpi));
        TakeText(element, node);
        return true;
    }

    /// <summary>Takes the boxes in what has scrolled: nobody tells of one that moves while it is out of view.</summary>
    private void Place(AccessibilityNode node, bool scrolls)
    {
        if (scrolls && _elements.TryGetValue(node.ElementId, out var element) && GodotNodeMapper.BoundsOf(node) is var box
            && box != element.Node.Bounds)
        {
            element.Node = element.Node with { Bounds = box };
            Changed(element);
        }
        foreach (var child in node.Children) Place(child, scrolls: true);
    }

    /// <summary>Brings the items of long lists up to date. No change tells of what they say, nor of a list that had none.</summary>
    private void Serve(AccessibilityNode node)
    {
        if (node.ItemSource is not null && _elements.TryGetValue(node.ElementId, out var list)
            && (node.IsVirtualItemContainer || list.Items is not null))
        {
            var children = RentList();
            ServeItems(list, node, children);
            Take(list, GodotNodeMapper.Map(node, list.Node.SetIndex, node.IsVirtualItemContainer ? node.Served.Count : -1, list.Scrolls, godot.ThroughAtSpi), children);
            Return(children);
        }
        foreach (var child in node.Children) Serve(child);
    }

    private static bool IsCovered(AccessibilityNode node)
    {
        for (var above = node.Parent; above is not null; above = above.Parent)
            if (GodotNodeMapper.Covers(above)) return true;
        return false;
    }

    private void WalkAll(AccessibilityNode root)
    {
        _walk++;
        var children = RentList();
        Walk(root, covered: false, scrolls: false, place: -1, children);
        if (!Same(children, _rootChildren))
        {
            _rootChildren.Clear();
            _rootChildren.AddRange(children);
            _topChanged = true;
        }
        Return(children);
        foreach (var element in _elements.Values)
        {
            if (element.Walk != _walk) Remove(element);
        }
    }

    /// <summary>Brings the elements of the node and what is in it up to date, and adds those that are its own to
    /// <paramref name="into"/>, the elements of the nearest node above that is told.</summary>
    private void Walk(AccessibilityNode node, bool covered, bool scrolls, int place, List<G.Rid> into)
    {
        bool covers = GodotNodeMapper.Covers(node);
        Element? element = null;
        List<G.Rid>? children = null;
        if (GodotNodeMapper.IsTold(node, covered) && (element = Enter(node.ElementId)) is not null)
        {
            bool counts = godot.ThroughAtSpi && GodotNodeMapper.IsCounted(node);
            if (counts != element.Counts.IsValid)
            {
                if (counts) element.Counts = godot.Create(Role.Panel);
                else godot.Free(element.Counts);
                if (!counts) element.Counts = default;
                if (element.Told) Changed(element);
            }
            into.Add(counts ? element.Counts : element.Rid);
            children = RentList();
        }
        var places = _places.Count > 0 ? _places.Pop() : [];
        int size = GodotNodeMapper.Places(node, places);
        bool inside = scrolls || node.ScrollExtent is not null;
        for (int i = 0; i < node.Children.Count; i++)
            Walk(node.Children[i], covered || covers, inside, i < places.Count ? places[i] : -1, children ?? into);
        _places.Push(places);
        if (element is null) return;

        if (node.IsVirtualItemContainer || element.Items is not null) ServeItems(element, node, children!);
        (element.Covers, element.Covered, element.Scrolls) = (covers, covered, scrolls);
        Take(element, GodotNodeMapper.Map(node, place, size, scrolls, godot.ThroughAtSpi), children);
        TakeText(element, node);
        Return(children!);
    }

    /// <summary>The items in view of a list that has too many for a node each, with one more each way for a reader to go on
    /// to, and the current one. Those of AccessKit's readers can ask an item to scroll into view, and the next are told.</summary>
    private void ServeItems(Element element, AccessibilityNode list, List<G.Rid> children)
    {
        var (had, now) = (element.Items, new List<Element>());
        element.Items = list.IsVirtualItemContainer ? now : null;
        if (list.IsVirtualItemContainer && list.ItemSource is not null && list.ScrollExtent is { } extent)
            ServeItems(list, extent, now);
        foreach (var item in now) children.Add(item.Rid);
        // A walk takes those that went with the rest. One that has a node of its own now has the same id, and stays.
        if (had is null || _walkDue) return;
        foreach (var item in had)
            if (!now.Contains(item)) Remove(item);
    }

    private void ServeItems(AccessibilityNode list, AccessibleScrollExtent extent, List<Element> into)
    {
        int count = list.Served.Count, current = list.CurrentItem;
        // A list in columns goes on to the left where its content starts on the right.
        int first = FirstWhere(0, count, i => ItemBox(list, i) is not { } box
            || ((extent.RightToLeft ? box.X < extent.Viewport.Right : box.Right > extent.Viewport.X) && box.Bottom > extent.Viewport.Y));
        int last = FirstWhere(first, count, i => ItemBox(list, i) is not { } box
            || (extent.RightToLeft ? box.Right <= extent.Viewport.X : box.X >= extent.Viewport.Right) || box.Y >= extent.Viewport.Bottom);
        (first, last) = (Math.Max(first - 1, 0), Math.Min(Math.Min(last, first + MaxItems), count - 1));
        if (current >= 0 && current < first) Serve(current);
        for (int i = first; i <= last; i++) Serve(i);
        if (current > last && current < count) Serve(current);

        void Serve(int index)
        {
            if (ItemBox(list, index) is not { } box) return;
            GodotNode node;
            // The app's list, asked for what it has now.
            try { node = GodotNodeMapper.MapServed(list, index, InContent(list, box)); }
            catch { return; }
            var id = VirtualItemId.For(list.ElementId, index);
            if (!_elements.TryGetValue(id, out var item)) item = Add(id);
            item.Walk = _walk;
            into.Add(item);
            Take(item, node);
        }
    }

    private static Rect? ItemBox(AccessibilityNode list, int index) => list.TryGetServedItemBox(index, out var box, out _) ? box : null;

    /// <summary>The first for which <paramref name="holds"/>, which holds for all after it too.</summary>
    private static int FirstWhere(int from, int to, Func<int, bool> holds)
    {
        while (from < to)
        {
            int middle = from + (to - from) / 2;
            if (holds(middle)) to = middle;
            else from = middle + 1;
        }
        return from;
    }

    /// <summary>From the window to the content of what <paramref name="node"/> scrolls.</summary>
    private static Rect InContent(AccessibilityNode node, Rect box)
    {
        var above = node.ScrollAbove();
        var own = node.ScrollOffset;
        return box.Translate(above.X + own.X, above.Y + own.Y);
    }

    /// <summary>The node's element, new or as it was; null if this walk has been there: one element twice in the tree ends
    /// the game.</summary>
    private Element? Enter(ElementId id)
    {
        if (!_elements.TryGetValue(id, out var element)) element = Add(id);
        else if (element.Walk == _walk) return null;
        element.Walk = _walk;
        return element;
    }

    private Element Add(ElementId id)
    {
        var element = new Element(id, godot.Create(Role.Container));
        element.Asked = (action, request) => Asked(element, action, request);
        _elements.Add(id, element);
        return element;
    }

    /// <summary>Its lines go with it.</summary>
    private void Remove(Element element)
    {
        _elements.Remove(element.Id);
        element.Gone = true;
        godot.Free(element.Rid);
        if (element.Counts.IsValid) godot.Free(element.Counts);
    }

    private void Take(Element element, GodotNode node, List<G.Rid>? children = null)
    {
        bool moved = children is not null && !Same(children, element.Children);
        if (moved)
        {
            element.Children.Clear();
            element.Children.AddRange(children!);
        }
        if (!moved && element.Told && element.Node == node) return;
        element.Node = node;
        Changed(element);
    }

    private void Changed(Element element)
    {
        if (element.Changed) return;
        element.Changed = true;
        _changed.Add(element);
    }

    // ──── text ────

    private void TakeText(Element element, AccessibilityNode node)
    {
        var text = !GodotNodeMapper.TellsText(node, godot.ThroughAtSpi) ? null : node.OffersText ? node.CurrentText
            : element.Text is { } before && before.Text.Text == node.Value ? before.Text : new AccessibleText(node.Value!);
        if (text is null)
        {
            if (element.Text is null) return;
            foreach (var line in element.Text.Lines) Drop(line);
            element.Text = null;
            Changed(element);
            return;
        }
        var had = element.Text ??= new TextOf();
        if (ReferenceEquals(had.Text, text)) return;
        had.Text = text;
        // Told whole, for its selection too.
        Changed(element);

        // The piece with the caret, and one each way: moves within it change none of the lines.
        int middle = text.LineAt(text.Caret >= 0 ? text.Caret : text.VisibleStart) / LinesAtATime;
        int first = Math.Max(0, (middle - 1) * LinesAtATime), last = Math.Min(text.LineCount, (middle + 2) * LinesAtATime);
        var now = new List<Line>(last - first);
        for (int i = first; i < last; i++)
        {
            int start = text.LineStart(i), end = text.LineEnd(i);
            now.Add(new Line
            {
                Start = start,
                Says = new GodotTextLine(text.Text[start..end], i + 1 < text.LineCount && text.LineRange(i).End > end, LineBox(node, text, i)),
            });
        }
        // An edit is in one place: the lines before it and after it stay.
        var lines = CollectionsMarshal.AsSpan(now);
        var old = CollectionsMarshal.AsSpan(had.Lines);
        int same = 0, tail = 0, most = Math.Min(old.Length, lines.Length);
        while (same < most && Keep(old[same], ref lines[same])) same++;
        while (tail < most - same && Keep(old[^(tail + 1)], ref lines[^(tail + 1)])) tail++;
        for (int i = same; i < old.Length - tail; i++) Drop(old[i]);
        had.Lines.Clear();
        had.Lines.AddRange(now);

        static bool Keep(Line old, ref Line now)
        {
            if (old.Says.Text != now.Says.Text || old.Says.Breaks != now.Says.Breaks) return false;
            (now.Rid, now.Width) = (old.Rid, old.Width);
            now.Moved = old.Moved || old.Says.Box != now.Says.Box;
            return true;
        }
    }

    private void Drop(Line line)
    {
        if (line.Rid.IsValid) godot.Free(line.Rid);
    }

    private static Rect LineBox(AccessibilityNode node, AccessibleText text, int line)
    {
        if (text.Geometry is not { } geometry)
        {
            var box = InContent(node, node.BoundingRect);
            float height = box.Height / Math.Max(1, text.LineCount);
            return new Rect(box.X, box.Y + line * height, box.Width, height);
        }
        var from = geometry.CharacterBounds(text, text.LineStart(line));
        var to = geometry.CharacterBounds(text, text.LineEnd(line));
        // Where a line wraps its end is the next one's start.
        if (to.Y != from.Y) to = geometry.CharacterBounds(text, Math.Max(text.LineStart(line), text.LineEnd(line) - 1));
        float left = Math.Min(from.X, to.X);
        return InContent(node, new Rect(left, from.Y, Math.Max(from.Right, to.Right) - left, from.Height));
    }

    /// <summary>Tells the lines that are new or moved, and the selection. The field itself was told in this update.</summary>
    private void TellText(Element element, TextOf had)
    {
        var lines = CollectionsMarshal.AsSpan(had.Lines);
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].Rid.IsValid) (lines[i].Rid, lines[i].Width) = godot.AddLine(element.Rid, i, lines[i].Says);
            else if (lines[i].Moved) godot.MoveLine(lines[i].Rid, lines[i].Width, lines[i].Says);
            lines[i].Moved = false;
        }
        var text = had.Text;
        if (text.Caret < 0 && !text.HasSelection || lines.Length == 0) return;
        int caret = text.Caret >= 0 ? text.Caret : text.SelectionEnd;
        int anchor = !text.HasSelection ? caret : caret == text.SelectionStart ? text.SelectionEnd : text.SelectionStart;
        var (from, at) = Locate(lines, anchor);
        var (to, until) = Locate(lines, caret);
        godot.Select(element.Rid, from, at, to, until);
    }

    /// <summary>The line of an offset in the text, and the characters before it there, by Unicode's count. An offset in what
    /// is not told is at the nearest end of what is.</summary>
    private static (G.Rid Line, int At) Locate(Span<Line> lines, int offset)
    {
        int i = lines.Length - 1;
        while (i > 0 && lines[i].Start > offset) i--;
        string text = lines[i].Says.Text;
        return (lines[i].Rid, GodotInput.ToCodePoints(text, Math.Clamp(offset - lines[i].Start, 0, text.Length)));
    }

    private static int? OffsetOf(TextOf had, G.Rid line, int at)
    {
        foreach (var l in had.Lines)
            if (l.Rid == line) return l.Start + GodotInput.ToUtf16(l.Says.Text, at);
        return null;
    }

    // ──── when Godot asks ────

    /// <summary>In Godot's update: tells what changed since the last one. The first says that somebody is reading.</summary>
    public void Update()
    {
        if (!_asked)
        {
            _asked = true;
            _listeningAt = 0;
            Listen(true);
        }
        bool first = !_top.IsValid;
        if (first) _top = godot.Create(Role.Container);

        foreach (var element in _changed)
        {
            element.Changed = false;
            if (element.Gone) continue;
            godot.Tell(element.Rid, element.Node, element.Children, element.Asked);
            if (element.Counts.IsValid)
            {
                var around = new GodotNode { Role = Role.Panel, SetSize = Math.Max(element.Node.SetSize, 0), Bounds = element.Node.Bounds };
                godot.Tell(element.Counts, around, [element.Rid], static (_, _) => { });
            }
            element.Told = true;
            if (element.Text is { } text) TellText(element, text);
        }
        _changed.Clear();

        // A reader stops what it is saying when the focus moves, and an update tells the focus last. What is to be read is
        // told in the next.
        var focus = Focus;
        bool holds = focus != _toldFocus;
        _toldFocus = focus;
        foreach (var said in _announcements)
        {
            if (said.Told) continue;
            if (holds) { _askAgain = _topChanged = true; continue; }
            godot.Tell(said.Rid, said.Node, [], static (_, _) => { });
            said.Told = true;
            _topChanged = true;
        }
        _topChildren.Clear();
        _topChildren.AddRange(_rootChildren);
        foreach (var said in _announcements)
            if (said.Told) _topChildren.Add(said.Rid);
        // Always: Godot has just told the control's own element anew, with no child of ours.
        godot.TellTop(_top, _place, _topChildren, first || _topChanged);
        _topChanged = _askAgain;
    }

    /// <summary>The element a reader is on while the control has Godot's focus, or none.</summary>
    public G.Rid Focus =>
        _elements.TryGetValue(_target, out var target) && target.Told ? target.Rid
        : _elements.TryGetValue(_holder, out var holder) && holder.Told ? holder.Rid : default;

    // ──── what a reader asks for ────

    private void Asked(Element element, GodotActions action, GodotRequest request)
    {
        // It may have gone since.
        if (element.Gone || !_listening) return;
        godot.FollowFocus();
        var (id, node) = (element.Id, element.Node);
        switch (action)
        {
            case GodotActions.Click when node.States.HasFlag(GodotStates.OpensList):
                host.ExpandCollapseElement(id, node.Expanded != true);
                break;
            case GodotActions.Click when node.Role == Role.RadioButton:
                host.SelectElement(id);
                break;
            case GodotActions.Click when node.Checked is not null:
                host.ToggleElement(id);
                break;
            case GodotActions.Click:
                host.InvokeElement(id);
                break;
            case GodotActions.Focus:
                // An item has the focus while its list has it.
                host.FocusElement(VirtualItemId.TryDecode(id, out var list, out _) ? list : id);
                break;
            case GodotActions.Expand or GodotActions.Collapse:
                host.ExpandCollapseElement(id, action == GodotActions.Expand);
                break;
            case GodotActions.Increment or GodotActions.Decrement when node.Range is { } range:
                double to = range.Value + (action == GodotActions.Increment ? range.Step : -range.Step);
                host.SetRangeValue(id, Math.Clamp(to, range.Minimum, range.Maximum));
                break;
            case GodotActions.SetValue when request.Number is { } number:
                host.SetRangeValue(id, number);
                break;
            case GodotActions.SetValue when request.Text is { } text:
                if (node.Range is null) _edits?.SetValue(id, text);
                else if (double.TryParse(text, System.Globalization.CultureInfo.CurrentCulture, out double typed)) host.SetRangeValue(id, typed);
                break;
            case GodotActions.SelectText when request.Selection is { } s && element.Text is { } had:
                if (OffsetOf(had, s.Line, s.At) is { } anchor && OffsetOf(had, s.ToLine, s.To) is { } caret)
                    _edits?.SetSelection(id, anchor, caret);
                break;
            case GodotActions.ScrollIntoView:
                host.ScrollElementIntoView(id);
                break;
        }
    }

    // ──── lists used again ────

    private List<G.Rid> RentList() => _lists.Count > 0 ? _lists.Pop() : [];

    private void Return(List<G.Rid> list)
    {
        list.Clear();
        _lists.Push(list);
    }

    private static bool Same(List<G.Rid> a, List<G.Rid> b) => CollectionsMarshal.AsSpan(a).SequenceEqual(CollectionsMarshal.AsSpan(b));
}
