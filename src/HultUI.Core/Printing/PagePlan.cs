using System.Runtime.InteropServices;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Printing;

/// <summary>
/// Splits a laid out tree over pages, and draws it a page at a time.
/// </summary>
/// <remarks>
/// <para><b>How.</b> The tree is laid out once, as tall as it comes out. Then everything that would lie across the end
/// of a page is moved down to the next, with what comes after it: the pages are one long column, and each element gets
/// the distance it is moved down it, its shift. Side by side, columns are moved each on their own, and what follows them
/// by the most any was moved. A box whose content moved apart is made taller by as much. Text, whose lines are no elements
/// of their own, has a slice for each page instead: which of its lines are there, and their shift.</para>
/// <para><b>Why not in layout.</b> The flex and grid passes know nothing of pages, measure each element many times and
/// cache by size alone. Here one pass over finished boxes does for every kind of container, custom ones too.</para>
/// <para>The elements are moved in place (<see cref="Element.MoveForPages"/>) from the constructor to
/// <see cref="Dispose"/>, which puts them back: what a window shows is drawn and put back in one frame.</para>
/// </remarks>
internal sealed class PagePlan : IDisposable
{
    /// <summary>What lengths may be off by, in layout units. A float has steps of 1/16 a million units down.</summary>
    private const float Slack = 0.1f;

    /// <summary>The part of a page that a row, or a box with a fill or a border, may take and not be split.</summary>
    private const float SmallPart = 0.25f;

    /// <summary>Where the walk down the tree has come to.</summary>
    private struct Flow
    {
        /// <summary>How far what comes next is moved down.</summary>
        public float Shift;
        /// <summary>The page the last thing ended on.</summary>
        public int Page;
        /// <summary>Nothing is on that page yet.</summary>
        public bool Fresh;

        public static Flow Later(in Flow a, in Flow b) => new()
        {
            Shift = Math.Max(a.Shift, b.Shift), Page = Math.Max(a.Page, b.Page), Fresh = a.Fresh && b.Fresh,
        };
    }

    private readonly record struct Move(Element Element, float Top, float Bottom, bool Whole);

    /// <summary>The part of an element that is on one page: from Top to Bottom, before it is moved by Shift.</summary>
    internal readonly record struct Slice(int Page, float Shift, float Top, float Bottom);

    /// <summary>A header that is drawn again, while the walk is in its parent.</summary>
    private readonly record struct Header(Element Element, float Height, int From);

    private readonly record struct Repeat(Element Element, int Page, float Top);

    private readonly Element _root;
    private readonly IRenderContext _ctx;
    private readonly Func<int, float> _heightOf;
    // Where each page starts in the column of pages, and where the last one there ends.
    private readonly List<float> _tops = [0f];
    private readonly List<Move> _moves = [];
    private readonly Dictionary<Element, List<Slice>> _slices = new(ReferenceEqualityComparer.Instance);
    private readonly List<Header> _headers = [];
    private readonly List<Repeat> _repeats = [];
    private readonly Dictionary<Element, PageParts> _parts = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Element Element, LayoutResult Layout)> _moved = [];
    private int _lastPage;

    /// <param name="root">The tree, laid out.</param>
    /// <param name="ctx">What it will be drawn with.</param>
    /// <param name="heightOf">The height of page <c>n</c>, from 0, in the tree's units.</param>
    public PagePlan(Element root, IRenderContext ctx, Func<int, float> heightOf)
    {
        (_root, _ctx, _heightOf) = (root, ctx, heightOf);
        var flow = new Flow { Shift = -root.Layout.AbsoluteY, Fresh = true };
        Place(root, ref flow, 0f, 0f);
        PageCount = _lastPage + 1;
        Apply();
    }

    public int PageCount { get; }

    // ──── Pages ────

    // A page's height is asked for when something is on it or after it, never of a page there will not be: its header is
    // the app's to make.
    private float Top(int page)
    {
        while (_tops.Count <= page)
        {
            float height = _heightOf(_tops.Count - 1);
            if (!(height > 1f)) throw new InvalidOperationException($"Page {_tops.Count} has no room for content: its margins, header and footer leave {height} units.");
            _tops.Add(_tops[^1] + height);
        }
        return _tops[page];
    }

    private float End(int page) => Top(page + 1);

    /// <summary>The page a place in the column is on. One at the end of a page is on the next.</summary>
    private int PageAt(float y)
    {
        int page = _tops.BinarySearch(y + Slack);
        page = page >= 0 ? page : ~page - 1;
        while (y + Slack >= End(page)) page++;
        return Math.Max(0, page);
    }

    /// <summary>Where content starts on a page: under the headers drawn again on it.</summary>
    private float ContentTop(int page)
    {
        float top = Top(page);
        foreach (var header in _headers)
            if (header.From < page) top += header.Height;
        return top;
    }

    private bool IsSmall(float height, int page) => height <= SmallPart * (End(page) - Top(page));

    // ──── The walk ────

    /// <summary>Comes to something at <paramref name="top"/>. The first thing on a page starts at its top: a gap that
    /// lay across the page's end is not carried over.</summary>
    private void Reach(ref Flow flow, float top)
    {
        int page = PageAt(top + flow.Shift);
        if (page > flow.Page)
        {
            flow.Page = page;
            flow.Fresh = true;
            flow.Shift = ContentTop(page) - top;
        }
    }

    private void StartPage(ref Flow flow, float top)
    {
        if (flow.Fresh) return;
        flow.Page++;
        flow.Fresh = true;
        flow.Shift = ContentTop(flow.Page) - top;
    }

    /// <summary>Puts what is from <paramref name="top"/> to <paramref name="bottom"/> on one page: this one, or the next
    /// when it does not fit. What is taller than a page is cut where pages end.</summary>
    private void Put(ref Flow flow, float top, float bottom)
    {
        if (bottom - top <= 0f) return;
        Reach(ref flow, top);
        int page = flow.Page;
        if (bottom + flow.Shift > End(page) + Slack)
        {
            if (!flow.Fresh && FitsOn(page + 1, bottom - top)) StartPage(ref flow, top);
            else if (flow.Fresh && FitsOn(page, bottom - top)) flow.Shift = ContentTop(page) - top;   // the first thing there, without the gap over it
        }
        flow.Page = Math.Max(flow.Page, PageAt(bottom + flow.Shift - 2 * Slack));
        flow.Fresh = false;
        _lastPage = Math.Max(_lastPage, flow.Page);
    }

    /// <summary>Whether a page that has nothing yet has room for <paramref name="height"/>. One that nothing has come to is
    /// taken to be as tall as the one before.</summary>
    private bool FitsOn(int page, float height)
    {
        int known = page + 1 < _tops.Count ? page : Math.Max(0, _tops.Count - 2);
        return height <= End(known) - Top(known) - (ContentTop(page) - Top(page)) + Slack;
    }

    /// <summary>Places an element and what is in it, and answers how far its top was moved.</summary>
    /// <param name="lead">What of the boxes around it is over it, and has to be on its page: a card's padding.</param>
    /// <param name="trail">The same under it.</param>
    private float Place(Element e, ref Flow flow, float lead, float trail)
    {
        var box = e.Layout.AbsoluteBorderBox;
        if (!IsWhole(e, flow.Page))
        {
            if (e.Children.Count > 0) return PlaceChildren(e, ref flow, lead, trail);
            Reach(ref flow, box.Y - lead);
            bool fits = box.Bottom + trail + flow.Shift <= End(flow.Page) + Slack;
            if (!fits && PartsOf(e) is { Count: > 1 } parts) return PlaceParts(e, parts, ref flow, lead, trail);
        }
        return PlaceWhole(e, ref flow, lead, trail);
    }

    private float PlaceWhole(Element e, ref Flow flow, float lead, float trail)
    {
        var box = e.Layout.AbsoluteBorderBox;
        Put(ref flow, box.Y - lead, box.Bottom + trail);
        _moves.Add(new Move(e, flow.Shift, flow.Shift, Whole: true));
        return flow.Shift;
    }

    private bool IsWhole(Element e, int page)
    {
        float height = e.Layout.Height;
        // What is turned, or cut off by its own edges, is not where its box says, or not all of it is seen.
        if (e.HasTransform || HidesSomeOfIt(e)) return true;
        return e.KeepTogether switch
        {
            true => FitsOn(page + 1, height),
            false => false,
            null => e.Children.Count > 0 && ShowsItsBox(e) && IsSmall(height, page),
        };
    }

    private static bool HidesSomeOfIt(Element e)
    {
        bool scrolls = e is ScrollViewElement;
        if (!scrolls && e.BoxRead.OverflowX != Overflow.Hidden && e.BoxRead.OverflowY != Overflow.Hidden) return false;
        var inside = e.Layout.AbsoluteContentBox;
        foreach (var child in e.Children)
            if (child.Layout.AbsoluteBorderBox.Bottom > inside.Bottom + Slack || child.Layout.AbsoluteBorderBox.Y < inside.Y - Slack) return true;
        return scrolls && e.ManagesOwnChildren;
    }

    /// <summary>Whether its edges can be seen, so that a page's end through its padding would be.</summary>
    private static bool ShowsItsBox(Element e) => e switch
    {
        Components.ComponentHost or Components.ErrorBoundary => false,
        BoxElement box when e.GetType() == typeof(BoxElement) || e is ScrollViewElement =>
            box.BackgroundColor.A > 0 || box.BackgroundGradient is not null || box.HasBorder || box.BoxShadows is { Count: > 0 },
        _ => true,   // it may draw a box of its own
    };

    /// <summary>A gap: nothing of it can be seen.</summary>
    private static bool IsSpacer(Element e) => e.Children.Count == 0 && e.GetType() == typeof(BoxElement) && !ShowsItsBox(e);

    private List<PageParts.Part> PartsOf(Element e)
    {
        if (!_parts.TryGetValue(e, out var parts)) e.AddPageParts(_parts[e] = parts = new PageParts(), _ctx);
        return parts.Items;
    }

    private float PlaceParts(Element e, List<PageParts.Part> parts, ref Flow flow, float lead, float trail)
    {
        var box = e.Layout.AbsoluteBorderBox;
        var slices = new List<Slice>();
        bool first = true;
        for (int i = 0; i < parts.Count;)
        {
            int last = UnitEnd(parts, i);
            float top = i == 0 ? box.Y : box.Y + parts[i].Top;
            float bottom = last == parts.Count - 1 ? box.Bottom : box.Y + parts[last].Bottom;
            i = last + 1;
            if (bottom <= top) continue;
            Put(ref flow, first ? top - lead : top, i == parts.Count ? bottom + trail : bottom);
            first = false;
            // A part taller than a page is on each of the pages it lies across.
            for (int page = PageAt(top + flow.Shift); page <= flow.Page; page++)
            {
                if (slices is [.., var open] && open.Page == page && open.Shift == flow.Shift) slices[^1] = open with { Bottom = bottom };
                else slices.Add(new Slice(page, flow.Shift, top, bottom));
            }
        }
        if (slices.Count == 0) return flow.Shift;
        float moved = slices[0].Shift;
        if (slices.Count == 1) _moves.Add(new Move(e, moved, moved, Whole: true));
        else _slices[e] = slices;
        return moved;
    }

    /// <summary>The last of the parts that stay together from part <paramref name="from"/> on. More of them than half a page
    /// are not kept so.</summary>
    private int UnitEnd(List<PageParts.Part> parts, int from)
    {
        int last = from;
        while (last < parts.Count - 1 && parts[last].WithNext) last++;
        return parts[last].Bottom - parts[from].Top <= 0.5f * (End(0) - Top(0)) ? last : from;
    }

    private float PlaceChildren(Element e, ref Flow flow, float lead, float trail)
    {
        var box = e.Layout.AbsoluteBorderBox;
        var children = new List<Element>(e.Children.Count);
        bool positioned = false, sorted = true;
        foreach (var child in e.Children)
        {
            if (child.PositionRead.Type == PositionType.Absolute) { positioned = true; continue; }
            if (IsSpacer(child)) continue;
            sorted &= children.Count == 0 || children[^1].Layout.AbsoluteY <= child.Layout.AbsoluteY;
            children.Add(child);
        }
        if (!sorted)
        {
            var ordered = children.OrderBy(static c => c.Layout.AbsoluteY).ToList();   // stable
            children = ordered;
        }

        bool shows = ShowsItsBox(e);
        // Nothing in it is laid out below something else: a picture made of positioned parts, or an empty box.
        if (children.Count == 0) return shows || positioned ? PlaceWhole(e, ref flow, lead, trail) : flow.Shift;

        int mine = _moves.Count, headers = _headers.Count;
        var start = flow;
        float first = flow.Shift;
        _moves.Add(default);

        // A positioned child goes along with what it stands beside.
        var beside = positioned ? new List<(float Top, Flow At)>() : null;
        for (int i = 0; i < children.Count;)
        {
            int end = BandEnd(children, i, out float top, out float bottom);
            float over = i == 0 && (shows || lead > 0f) ? lead + top - box.Y : 0f;
            float under = end == children.Count && (shows || trail > 0f) ? trail + box.Bottom - bottom : 0f;
            if (!IsSmall(over, flow.Page)) over = 0f;
            if (!IsSmall(under, flow.Page)) under = 0f;

            bool starts = false, heads = false;
            for (int k = i; k < end; k++)
            {
                starts |= BeginsPage(children[k]);
                heads |= StaysWithNext(children[k]);
            }
            if (starts) StartPage(ref flow, top - over);
            else Reach(ref flow, top - over);
            if (heads && end < children.Count)
            {
                float needed = FirstBottom(children, i, flow.Page) - (top - over);
                if (top - over + flow.Shift + needed > End(flow.Page) + Slack && FitsOn(flow.Page + 1, needed)) StartPage(ref flow, top - over);
            }

            float moved;
            if (end == i + 1) moved = Place(children[i], ref flow, over, under);
            else if (e.KeepTogether != false && IsSmall(bottom - top, flow.Page))
            {
                Put(ref flow, top - over, bottom + under);
                moved = flow.Shift;
                for (int k = i; k < end; k++) _moves.Add(new Move(children[k], moved, moved, Whole: true));
            }
            else moved = PlaceSideBySide(CollectionsMarshal.AsSpan(children)[i..end], ref flow, over, under, bottom);
            if (i == 0 && (over > 0f || top - box.Y <= Slack)) first = moved;
            beside?.Add((top, flow with { Shift = moved }));

            if (end == i + 1 && children[i].RepeatOnPages && bottom - top <= 0.5f * (End(flow.Page) - Top(flow.Page)))
            {
                float next = end < children.Count ? children[end].Layout.AbsoluteY : bottom;
                _headers.Add(new Header(children[i], next - top, flow.Page));
            }
            i = end;
        }
        // The box goes on to where what follows it starts, and to another page when its edge can be seen there.
        if (shows)
        {
            flow.Page = Math.Max(flow.Page, PageAt(box.Bottom + flow.Shift - 2 * Slack));
            _lastPage = Math.Max(_lastPage, flow.Page);
        }
        for (int h = headers; h < _headers.Count; h++)
        {
            float top = 0f;
            for (int page = _headers[h].From + 1; page <= flow.Page; page++)
            {
                top = Top(page);
                for (int k = 0; k < h; k++)
                    if (_headers[k].From < page) top += _headers[k].Height;
                _repeats.Add(new Repeat(_headers[h].Element, page, top));
            }
        }
        _headers.RemoveRange(headers, _headers.Count - headers);

        if (positioned) PlacePositioned(e, start, first, flow, beside!);
        _moves[mine] = new Move(e, first, flow.Shift, Whole: false);
        return first;
    }

    /// <summary>Children whose boxes overlap from top to bottom stand side by side, and so do those beside them.</summary>
    private static int BandEnd(List<Element> children, int from, out float top, out float bottom)
    {
        var box = children[from].Layout.AbsoluteBorderBox;
        (top, bottom) = (box.Y, box.Bottom);
        int end = from + 1;
        for (; end < children.Count && children[end].Layout.AbsoluteY < bottom - Slack; end++)
            bottom = Math.Max(bottom, children[end].Layout.AbsoluteBorderBox.Bottom);
        return end;
    }

    private float PlaceSideBySide(ReadOnlySpan<Element> band, ref Flow flow, float over, float under, float bandBottom)
    {
        var start = flow;
        float bandTop = band[0].Layout.AbsoluteY, first = float.PositiveInfinity;
        var stretched = new List<int>();
        foreach (var child in band)
        {
            var box = child.Layout.AbsoluteBorderBox;
            bool starts = box.Y <= bandTop + Slack, ends = box.Bottom >= bandBottom - Slack;
            var own = start;
            int move = _moves.Count;
            float moved = Place(child, ref own, starts ? over : 0f, ends ? under : 0f);
            if (starts) first = Math.Min(first, moved);
            if (ends && move < _moves.Count && ReferenceEquals(_moves[move].Element, child) && child.Children.Count > 0) stretched.Add(move);
            flow = Flow.Later(flow, own);
        }
        // Boxes that ended together still do: two cards side by side.
        foreach (int move in stretched) _moves[move] = _moves[move] with { Bottom = Math.Max(_moves[move].Bottom, flow.Shift) };
        return first;
    }

    private void PlacePositioned(Element e, Flow start, float first, in Flow end, List<(float Top, Flow At)> beside)
    {
        foreach (var child in e.Children)
        {
            if (child.PositionRead is not { Type: PositionType.Absolute } position) continue;
            bool fromTop = !position.Top.IsNone, fromBottom = !position.Bottom.IsNone;
            if (fromTop && fromBottom)
            {
                // Behind or over all of its parent: as tall as that has become.
                var inside = start with { Shift = first };
                int mine = _moves.Count;
                if (child.Children.Count > 0) PlaceChildren(child, ref inside, 0f, 0f);
                else _moves.Add(default);
                _moves[mine] = new Move(child, first, end.Shift, Whole: false);
                continue;
            }
            float top = child.Layout.AbsoluteY;
            var flow = start with { Shift = first };
            if (fromBottom) flow = end;
            else foreach (var (y, at) in beside)
                if (y <= top + Slack) flow = at;
            flow.Page = PageAt(top + flow.Shift);
            flow.Fresh = false;
            Place(child, ref flow, 0f, 0f);
        }
    }

    // ──── What an element asks for, or the first thing in it ────

    private static bool BeginsPage(Element e)
    {
        for (; ; e = e.Children[0])
        {
            if (e.StartsPage) return true;
            if (e.Children.Count == 0) return false;
        }
    }

    private static bool StaysWithNext(Element e)
    {
        for (; ; e = e.Children[0])
        {
            if (e.KeepWithNext || e.HeadingLevel > 0 || e.RepeatOnPages) return true;
            if (e.Children.Count != 1) return false;
        }
    }

    /// <summary>The bottom of the first thing after the headings that start at child <paramref name="from"/>: what has to be on
    /// their page.</summary>
    private float FirstBottom(List<Element> children, int from, int page)
    {
        for (int i = from; ;)
        {
            int end = BandEnd(children, i, out float top, out float bottom);
            bool heads = false;
            for (int k = i; k < end; k++) heads |= StaysWithNext(children[k]);
            if (heads && end < children.Count) { i = end; continue; }
            if (IsSmall(bottom - top, page) && end > i + 1) return bottom;
            float first = top;
            for (int k = i; k < end; k++)
                if (children[k].Layout.AbsoluteY <= top + Slack) first = Math.Max(first, FirstBottom(children[k], page));
            return first;
        }
    }

    private float FirstBottom(Element e, int page)
    {
        var box = e.Layout.AbsoluteBorderBox;
        if (IsWhole(e, page)) return box.Bottom;
        if (e.Children.Count == 0)
        {
            var parts = PartsOf(e);
            if (parts.Count == 0) return box.Bottom;
            int last = UnitEnd(parts, 0);
            return last == parts.Count - 1 ? box.Bottom : box.Y + parts[last].Bottom;
        }
        var children = e.Children.Where(static c => c.PositionRead.Type != PositionType.Absolute && !IsSpacer(c))
            .OrderBy(static c => c.Layout.AbsoluteY).ToList();
        return children.Count == 0 ? box.Bottom : FirstBottom(children, 0, page);
    }

    // ──── Moving, and putting back ────

    private void Apply()
    {
        foreach (var move in _moves)
        {
            if (move.Element is null) continue;
            if (move.Whole) MoveAll(move.Element, move.Top);
            else MoveOne(move.Element, move.Top, move.Bottom - move.Top);
        }
    }

    private void MoveAll(Element e, float by)
    {
        MoveOne(e, by, 0f);
        foreach (var child in e.Children) MoveAll(child, by);
    }

    private void MoveOne(Element e, float by, float taller)
    {
        if (by == 0f && taller == 0f) return;
        var layout = e.Layout;
        _moved.Add((e, layout));
        e.MoveForPages(layout with { AbsoluteY = layout.AbsoluteY + by, Height = Math.Max(0f, layout.Height + taller) });
    }

    public void Dispose()
    {
        for (int i = _moved.Count - 1; i >= 0; i--) _moved[i].Element.MoveForPages(_moved[i].Layout);
        _moved.Clear();
    }

    // ──── Drawing ────

    /// <summary>The plan whose page is being drawn, which <see cref="ElementRenderer"/> asks where each element is. Null
    /// while a window is. UI thread only.</summary>
    internal static PagePlan? Drawing { get; private set; }

    private int _drawn;

    /// <summary>Draws page <paramref name="page"/>, from 0, with its content's top left corner at 0, 0.</summary>
    /// <param name="ctx">What to draw with.</param>
    /// <param name="page">The page.</param>
    /// <param name="beside">How far past the content's left and right edges may be drawn: a shadow in the margin.</param>
    public void Draw(IRenderContext ctx, int page, float beside)
    {
        var box = _root.Layout.AbsoluteBorderBox;
        float top = Top(page), height = End(page) - top;
        var seen = new Rect(box.X - beside, top, box.Width + 2 * beside, height);
        ctx.PushTranslate(-box.X, -top);
        ctx.PushClip(seen);
        (Drawing, _drawn) = (this, page);
        try
        {
            ElementRenderer.RenderTree(_root, ctx, seen);
            foreach (var repeat in _repeats)
            {
                if (repeat.Page != page) continue;
                float by = repeat.Top - repeat.Element.Layout.AbsoluteY;
                ctx.PushTranslate(0f, by);
                ElementRenderer.RenderTree(repeat.Element, ctx, seen.Translate(0f, -by));
                ctx.Pop();
            }
        }
        finally
        {
            Drawing = null;
        }
        ctx.Pop();
        ctx.Pop();
    }

    /// <summary>Whether <paramref name="element"/> is split, and then what of it is on the page being drawn: nothing when
    /// <paramref name="slice"/> is null.</summary>
    internal bool IsSplit(Element element, out Slice? slice)
    {
        slice = null;
        if (!_slices.TryGetValue(element, out var slices)) return false;
        foreach (var part in slices)
            if (part.Page == _drawn) { slice = part; break; }
        return true;
    }
}
