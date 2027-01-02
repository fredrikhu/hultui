using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Builders;

/// <summary>
/// Moves content sideways within a box too narrow for it, for surfaces that cannot use a
/// horizontal <see cref="ScrollViewElement"/>.
///
/// <para>Two situations rule the ScrollView out. Inside a
/// <see cref="VirtualListElement{T}"/> its content width is pinned to the viewport, so its
/// own <c>ScrollOffsetX</c> can never leave zero. And nesting one inside a vertical
/// ScrollView costs that outer view its wheel, because <c>OnScroll</c> stops propagation
/// whether or not it could act on the event.</para>
///
/// <para>So the offset lives here instead, and is applied as margins on content inside a cell
/// that clips: left −offset, right offset − <see cref="MaxOffset"/> (left being the side a line starts
/// on, so cells laid out from right to left pan the other way by themselves). The cross-axis stretch that
/// sizes the content subtracts the horizontal margin, so the content is as wide as the cell plus
/// <see cref="MaxOffset"/> at every offset (the widest line, when the owner's widths are the
/// cell's and the line's), and the left margin moves it: what arrives from the right is laid
/// out already rather than leaving a hole, and a step changes no width, so no text is laid out
/// again. Two things fall out of that which a real scroll view would not give you: columns
/// beside the panned cell (line numbers, gutters, checkboxes) stay put, and several cells can
/// share one offset so they move in step.</para>
///
/// <para>Whatever moves <see cref="Offset"/> or <see cref="MaxOffset"/> moves the cells too,
/// with no build: a pan step (<see cref="PanBy"/>, <see cref="PanTo"/>, the keys, the wheel, the
/// scrollbar, the autoscroll), <see cref="Reset"/>, and a <see cref="ViewportWidth"/> or
/// <see cref="ContentWidth"/>. The pan gives the content of each cell <see cref="Cell"/> made,
/// while it is in the tree, the new margins and lays it out again, and the scrollbar on screen
/// takes its new thumb. So nothing an owner keeps from build to build may hold the offset: a
/// list's rows made again whenever it moves would undo the point (made again they are right,
/// but a step costs a build of every row on screen instead of a layout).</para>
///
/// <para>The <c>onChanged</c> callback runs only for a pan with no cell to move: an owner that
/// places its content from <see cref="Offset"/> itself, in its build, hears of each step there.
/// Until plan 17 round 21 every step ran it, and the owner built every row on screen again to
/// show the new offset: about 250 KB and 240 elements a step in Junction's diff, 315 KB and 317
/// in Vesper Commander's reader, where moving the cells costs 5–6 KB and none (headless).</para>
///
/// <para>Hand it to the list it pans with <c>ScrollSidewaysWith</c>, and the wheel's sideways
/// motion and the middle-click autoscroll move it too: both otherwise drive the list's own
/// horizontal offset, which under a virtualized list has nowhere to go.</para>
/// </summary>
public sealed class HorizontalPan : ISidewaysScroller
{
    private readonly Action _onChanged;
    private readonly Ref<BoxElement> _trackRef = new();
    private float _offset;
    private float _grab;
    // Made once, not per AttachDrag (owners call it on every build).
    private Func<bool>? _listening;
    // Where the pointer is during a scrollbar drag, applied once per frame.
    private float _pointerX;
    private PointerFollow? _follow;
    // The content of each cell Cell made that may still be in a tree, and the offset and
    // MaxOffset they all show. Let go of when replaced by a patch or removed from the tree
    // (Prune), so a list scrolled through a thousand rows holds about what is on screen.
    private readonly List<Element> _cells = [];
    private int _pruneAt = 64;
    private float _shown, _shownMax;

    /// <param name="onChanged">Runs when the offset moves and the pan has no cell to move: no
    /// content made by <see cref="Cell"/> is in a tree. Then the owner places the content
    /// itself, from <see cref="Offset"/>, and this is normally its <c>MarkDirty</c>. With cells,
    /// a step moves them and runs nothing. A scrollbar drag moves at most once per frame that
    /// may be drawn, at the pointer's latest position, and the release applies the last
    /// position before the drag ends.</param>
    public HorizontalPan(Action onChanged) => _onChanged = onChanged;

    /// <summary>Width of the widest content to be panned. The owner measures and assigns
    /// this; <see cref="MeasureWidest"/> covers the monospace case. Assigned after the
    /// scrollbar is on screen, it moves the thumb there, and when it moves
    /// <see cref="MaxOffset"/> it moves the cells: their content takes the new width, and an
    /// offset it clamps, as <see cref="ViewportWidth"/> does.</summary>
    public float ContentWidth
    {
        get => _contentWidth;
        set { if (value != _contentWidth) { _contentWidth = value; FollowWidth(); } }
    }

    /// <summary>Width of the box the content shows through — the panned cell, not the whole
    /// surface. The owner assigns it, because only the owner knows which of its columns are
    /// fixed and whether the space is split between several cells.
    ///
    /// <para>The width is the layout's, and a build runs before the layout of its frame, so an
    /// owner that reads it from the laid-out box after the frame (a window resize, or a pane
    /// beside it dragged, lays out again without building) assigns it then: the thumb of the
    /// scrollbar on screen takes its new size and place at once, with no build. The offset is
    /// read clamped to the new <see cref="MaxOffset"/>. When <see cref="MaxOffset"/> moves, the
    /// cells move with it, with no build and no <c>onChanged</c>: their content takes the cell's
    /// width plus the new <see cref="MaxOffset"/>, and the offset it clamps (a wider viewport at
    /// the far right, or a narrower one giving back what a wider one clamped). Only the scrollbar
    /// coming or going (<see cref="CanPan"/>) is the owner's to build.</para></summary>
    public float ViewportWidth
    {
        get => _viewportWidth;
        set { if (value != _viewportWidth) { _viewportWidth = value; FollowWidth(); } }
    }

    private float _contentWidth;
    private float _viewportWidth;

    /// <summary>How far along a line the content can go before its end reaches the viewport's.</summary>
    public float MaxOffset => Math.Max(0, ContentWidth - ViewportWidth);

    /// <summary>Whether there is anything to pan — what to gate a scrollbar on.</summary>
    public bool CanPan => MaxOffset > 0;

    /// <summary>Current offset, always within <c>[0, MaxOffset]</c>.</summary>
    public float Offset => Math.Min(_offset, MaxOffset);

    /// <summary>Height the scrollbar occupies, for owners that need to budget the space.</summary>
    public const float ScrollbarHeight = 10f;

    private const float ThumbMinWidth = 30f;

    /// <summary>One press of a left/right key. About four monospace characters — enough to
    /// line something up, coarse enough to cross a long line without wearing the key out.</summary>
    public const float KeyStep = 28f;

    /// <summary>Moves by <paramref name="delta"/>, clamped. True when the offset changed.</summary>
    public bool PanBy(float delta) => PanTo(_offset + delta);

    /// <summary>Moves to <paramref name="offset"/>, clamped. Pass <see cref="float.MaxValue"/>
    /// for "as far along a line as it goes". True when the offset changed.
    ///
    /// <para>The cells <see cref="Cell"/> made move to it and are laid out again at the width they
    /// had, and the thumb of the scrollbar on screen follows, with no build. Only a pan with no
    /// cell in a tree runs <c>onChanged</c> (see the constructor).</para></summary>
    public bool PanTo(float offset)
    {
        // A drag's position the next frame was to apply comes first: this acts after it.
        _follow?.Flush();
        float next = Math.Clamp(offset, 0, MaxOffset);
        if (next == _offset) return false;
        _offset = next;
        FollowOnScrollbar();
        if (!MoveCells()) _onChanged();
        return true;
    }

    /// <summary>Back to the left margin — call when the content changes underneath. The cells
    /// and the thumb on screen move with it, as a step's do; nothing else runs.</summary>
    public void Reset()
    {
        _offset = 0;
        FollowWidth();
    }

    /// <summary>What a width or a reset changed: the thumb on screen, and the cells when the
    /// offset they show is no longer <see cref="Offset"/>, or the width they keep is no longer
    /// the cell's plus <see cref="MaxOffset"/>.</summary>
    private void FollowWidth()
    {
        FollowOnScrollbar();
        if (Offset != _shown || MaxOffset != _shownMax) MoveCells();
    }

    /// <summary>
    /// Gives the content of every cell in a tree the margins of <see cref="Offset"/> and
    /// <see cref="MaxOffset"/> (see <see cref="Shift"/>) and lays it out again. False when there is
    /// none, so a step tells the owner instead.
    /// </summary>
    /// <remarks>A cell kept from build to build is moved in place, and the reconciler gives one
    /// made again the margins <see cref="Cell"/> built it with: either way what is drawn is what a
    /// build of every cell at this offset draws. Plan 17 round 21: a step that built every row on
    /// screen again (Junction's diff about 250 KB and 240 elements, Vesper Commander's reader about
    /// 300 KB) lays the cells out and makes nothing (6–8 KB in real windows). Round 22: the content
    /// keeps its width, so that layout finds every text measured and drawn already (0.11 KB).</remarks>
    private bool MoveCells()
    {
        Prune();
        float offset = Offset, max = MaxOffset;
        _shown = offset;
        _shownMax = max;
        foreach (var content in _cells)
            if (Shift(content, offset, max)) content.MarkLayoutDirty();
        return _cells.Count > 0;
    }

    /// <summary>Sets the margins that show <paramref name="offset"/>: left −offset, right
    /// offset − <paramref name="maxOffset"/>. The stretch subtracts both, so the content is as wide as
    /// the cell plus <paramref name="maxOffset"/> at every offset, and a step moves it without
    /// changing its width: its text is not laid out again. The top and bottom are the content's.
    /// True when it moved.</summary>
    private static bool Shift(Element content, float offset, float maxOffset)
    {
        var margin = content.BoxRead.Margin;
        float left = -offset, right = offset - maxOffset;
        if (margin.Left == left && margin.Right == right) return false;
        content.Box.Margin = margin with { Left = left, Right = right };
        return true;
    }

    /// <summary>Lets go of the cells no build or step will see again: those a patch replaced (the
    /// twin a build made, now detached) and those removed from the tree (a list's rows scrolled
    /// out of view). Never one the build in progress made: it has a parent, the cell, from the
    /// moment it is made.</summary>
    private void Prune() => _cells.RemoveAll(static content => content.IsDetached || !content.IsMounted);

    // ISidewaysScroller: the wheel's and the autoscroll's sideways half, by way of the list
    // this pans under.
    bool ISidewaysScroller.CanScrollSideways => CanPan;
    bool ISidewaysScroller.ScrollSidewaysBy(float dx) => PanBy(dx);

    /// <summary>Whether the lines it pans start on the right: as the cells are laid out, or the scrollbar
    /// for a pan without one.</summary>
    private bool FromTheRight
    {
        get
        {
            foreach (var content in _cells)
                if (!content.IsDetached && content.IsMounted) return content.Parent!.IsRightToLeft;
            return _trackRef.Current is { IsHosted: true } track && track.IsRightToLeft;
        }
    }

    /// <summary>
    /// Wraps <paramref name="content"/> in a cell that clips, shifted by the current offset.
    /// The cell grows to fill the space its parent gives it.
    ///
    /// <para>The pan remembers the content and moves it on every later change of the offset or
    /// of <see cref="MaxOffset"/>, for as long as it is in a tree, so a cell made once can be kept
    /// from build to build: don't make it again for the offset. The content's left and right
    /// margins are the pan's (−offset and offset − <see cref="MaxOffset"/>, both zero with nothing
    /// to pan), so it is as wide as the cell plus <see cref="MaxOffset"/> whatever the offset; its
    /// top and bottom are the content's own.</para>
    /// </summary>
    public Element Cell(Element content)
    {
        Shift(content, Offset, MaxOffset);
        if (_cells.Count >= _pruneAt)
        {
            Prune();
            _pruneAt = Math.Max(64, _cells.Count * 2);
        }
        _cells.Add(content);
        return Box.New().FlexGrow(1).FlexShrink(1).OverflowX(Overflow.Hidden).Children(content);
    }

    /// <summary>
    /// A track and thumb reflecting the current position, draggable and clickable. Press the
    /// thumb to grab it; press the track and it jumps under the pointer.
    ///
    /// <para>Build it only when <see cref="CanPan"/>, and call <see cref="AttachDrag"/> once
    /// on an ancestor — a drag routinely ends with the pointer off the thumb, so the move and
    /// release have to be heard higher up.</para>
    /// </summary>
    public Element Scrollbar(Color track, Color thumb, Color border)
    {
        // Sized and positioned in percentages of the track, so the layout engine resolves
        // both against its real width. Working in pixels would mean knowing that width while
        // building, which is a frame too early — the bar would be wrong until something
        // rebuilt it.
        float visible = Visible, travelled = Travelled;

        var bar = Flex.Row(gap: 0).Height(ScrollbarHeight).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Background(track)
            .BorderColor(border).BorderWidth(new Thickness(1, 0, 0, 0))
            .WithRef(_trackRef);

        // The thumb takes its share of the track; two growing spacers split what is left in
        // the ratio of how far along it is. Flex-grow rather than a second percentage
        // because the thumb has a minimum width — once that bites, the leftover is no longer
        // the percentage arithmetic says it is, and only the layout knows the real figure.
        bar.AddChild(Box.New().FlexGrow(travelled).FlexBasis(Dimension.Px(0)));
        bar.AddChild(Box.New()
            .Height(ScrollbarHeight - 4)
            .Width(Dimension.Percent(visible * 100)).MinWidth(ThumbMinWidth).FlexShrink(0)
            .CornerRadius(3f).Background(thumb).Cursor(CursorType.Pointer));
        bar.AddChild(Box.New().FlexGrow(1 - travelled).FlexBasis(Dimension.Px(0)));

        bar.On<PointerDownEvent>(ev =>
        {
            var (_, w, th) = Geometry();
            float local = AlongTrack(ev.Position.X);
            float thumbAt = MaxOffset > 0 ? (w - th) * (Offset / MaxOffset) : 0;
            _grab = local >= thumbAt && local <= thumbAt + th ? local - thumbAt : th / 2;
            IsDragging = true;
            DragTo(ev.Position.X);
            ev.StopPropagation = true;
        });
        return bar;
    }

    /// <summary>The thumb's share of the track.</summary>
    private float Visible => ContentWidth > 0 ? Math.Min(1f, ViewportWidth / ContentWidth) : 1f;

    /// <summary>How far along the track the thumb is, 0 to 1.</summary>
    private float Travelled => MaxOffset > 0 ? Offset / MaxOffset : 0;

    /// <summary>
    /// Gives the thumb of the scrollbar on screen the size and place <see cref="Scrollbar"/>
    /// would build it with now: after a step, and for a width assigned after the build, read
    /// from a layout that came after it. Nothing when no scrollbar is on screen: the next one is
    /// built from the widths.
    /// </summary>
    private void FollowOnScrollbar()
    {
        if (_trackRef.Current is not { IsHosted: true } track || track.Children.Count != 3) return;
        float visible = Visible, travelled = Travelled;
        Element before = track.Children[0], thumb = track.Children[1], after = track.Children[2];
        var width = Dimension.Percent(visible * 100);
        if (thumb.Box.Width != width)
        {
            thumb.Box.Width = width;
            thumb.MarkLayoutDirty();
        }
        if (before.Flex.FlexGrow != travelled)
        {
            before.Flex.FlexGrow = travelled;
            after.Flex.FlexGrow = 1 - travelled;
            before.MarkLayoutDirty();
            after.MarkLayoutDirty();
        }
    }

    /// <summary>True while a scrollbar drag is in progress.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>The scrollbar from the most recent <see cref="Scrollbar"/>, once
    /// reconciliation has pointed at the live one. Null when none has been built, and
    /// detached (<c>Parent</c> null) when the last build left it out.</summary>
    public Element? ScrollbarElement => _trackRef.Current;

    /// <summary>Wires the pointer move and release a scrollbar drag needs onto an ancestor —
    /// the root of the surface is the usual choice. Safe to call on every build.</summary>
    public void AttachDrag(Element root)
    {
        // Passive: these run on every pointer move over the whole surface and do
        // nothing outside a drag; when they do act, DragTo moves the cells and the
        // thumb, which marks layout. Registered as ordinary app handlers they would force a frame
        // per move over an idle window (the input safety net counts handlers that
        // ran), which is exactly the idle-rerender bug this wording exists to stop.
        // And heard only while dragging, so a move over the surface makes no move event
        // for it (the window makes one only when something wants it).
        root.OnPassive<PointerMoveEvent>(ev =>
        {
            if (!IsDragging) return;
            // Recorded, and applied once per frame that may be drawn: a step lays the cells out
            // again (and, with none, onChanged builds the owner), and a 1,000 Hz mouse did that
            // about sixteen times a frame drawn.
            _pointerX = ev.Position.X;
            (_follow ??= new PointerFollow(() => DragTo(_pointerX))).Request(ev.CurrentTarget);
        }, _listening ??= () => IsDragging);
        root.OnPassive<PointerUpEvent>(_ =>
        {
            // The drag ends exactly where the pointer did, whether or not a frame came between.
            _follow?.Flush();
            IsDragging = false;
        });
    }

    /// <summary>Maps a pointer x onto the offset, for a scrollbar drag.</summary>
    public void DragTo(float pointerX)
    {
        var (_, width, thumb) = Geometry();
        float travel = width - thumb;
        if (travel <= 0) return;
        PanTo(Math.Clamp(AlongTrack(pointerX) - _grab, 0, travel) / travel * MaxOffset);
    }

    /// <summary>How far a pointer's x is from the end of the track the thumb starts at: its left, or its right
    /// one where the scrollbar is laid out from right to left.</summary>
    private float AlongTrack(float pointerX)
    {
        var (x, width, _) = Geometry();
        return _trackRef.Current is { IsRightToLeft: true } ? x + width - pointerX : pointerX - x;
    }

    /// <summary>
    /// Routes a wheel event's sideways motion (<see cref="ScrollEvent.ScrollDeltaX"/>: a
    /// trackpad's swipe, or a mouse wheel with Shift) into the pan. True when it moved.
    ///
    /// <para>A scroll view told about the pan with <c>ScrollSidewaysWith</c> already sends the
    /// wheel here, and the middle-click autoscroll with it — prefer that. This is for a pan
    /// whose content is not a scroll view's. Attach it to the element that shows the content;
    /// it takes only motion nothing nearer the pointer has used, and reports what it uses, so
    /// a pan at its margin hands the wheel on like any scroll view (see
    /// <see cref="ScrollEvent.Consume"/>).</para>
    /// </summary>
    public bool HandleScroll(ScrollEvent e)
    {
        var owner = e.CurrentTarget;
        float dx = e.RemainingAlong(FromTheRight);
        if (dx == 0 || !e.IsFor(owner)) return false;
        bool moved = PanBy(-dx * KeyStep);
        e.Consume(owner, movedX: moved, movedY: false);
        return moved;
    }

    /// <summary>
    /// Handles ← and → by <see cref="KeyStep"/>, and Ctrl (⌘ on a Mac) with either to jump to a
    /// margin: the content goes the way the arrow points, whichever side its lines start on. True when the key was one of those, whether or not the view could move — the
    /// caller should stop propagation either way, or the key means two things at once. Super
    /// with an arrow, off the Mac, is not its key.
    /// </summary>
    public bool HandleKey(KeyDownEvent e)
    {
        bool primary = KeyChord.IsPrimaryHeld(e.Modifiers);
        bool chorded = (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Super)) != 0;
        var key = e.Key switch
        {
            KeyCode.Left when FromTheRight => KeyCode.Right,
            KeyCode.Right when FromTheRight => KeyCode.Left,
            _ => e.Key,
        };
        switch (key)
        {
            case KeyCode.Left when primary: PanTo(0); return true;
            case KeyCode.Right when primary: PanTo(float.MaxValue); return true;
            case KeyCode.Left when !chorded: PanBy(-KeyStep); return true;
            case KeyCode.Right when !chorded: PanBy(KeyStep); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Width of the widest of <paramref name="lines"/> in a <b>monospace</b> font, for
    /// <see cref="ContentWidth"/>.
    ///
    /// <para>Monospace is what makes this cheap and is a real precondition: the line with the
    /// most characters is the widest one (a tab counting as the <see cref="TextMeasure.TabSpaces"/>
    /// it is drawn as), so a single measurement settles it where measuring every line of a large
    /// file would not. In a proportional font the answer is an estimate, and the cost of being
    /// wrong is panning slightly too far or not quite far enough.</para>
    ///
    /// <para>Call from <c>Build</c>, where <see cref="TextMeasure"/> is available. Returns
    /// zero before a measure context exists, which reads as "nothing to pan".</para>
    /// </summary>
    public static float MeasureWidest(IEnumerable<string?> lines, float fontSize, string fontFamily)
    {
        return TextMeasure.MeasureWidth(Widest(lines), fontSize, fontFamily);
    }

    /// <summary>The line with the most characters, a tab counting as the spaces it is drawn as.</summary>
    internal static string Widest(IEnumerable<string?> lines)
    {
        var widest = "";
        int most = 0;
        foreach (var line in lines)
        {
            // A line too short to be the widest even if it were all tabs is not looked through.
            if (line is null || line.Length * TextMeasure.TabSpaces <= most) continue;
            int spaces = line.Length + line.AsSpan().Count('\t') * (TextMeasure.TabSpaces - 1);
            if (spaces > most) (widest, most) = (line, spaces);
        }
        return widest;
    }

    /// <summary>Track geometry, for pointer work only — a drag happens long after the frame
    /// it started in has been laid out, so the real boxes are available. Building the bar
    /// deliberately needs none of this.</summary>
    private (float x, float width, float thumb) Geometry()
    {
        if (_trackRef.Current is not { } track) return (0, 0, 0);
        var box = track.Layout.AbsoluteContentBox;
        // Children: [before spacer, thumb, after spacer].
        float thumb = track.Children.Count > 1 ? track.Children[1].Layout.AbsoluteBorderBox.Width : 0;
        return (box.X, box.Width, thumb);
    }
}
