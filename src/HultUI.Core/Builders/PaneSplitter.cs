using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI.Core.Builders;

/// <summary>
/// The draggable border between a fixed-size pane and whatever fills the rest of the row
/// (or column). Holds the pane's size as app state and reports it as it moves, the way
/// <see cref="HorizontalPan"/> holds its offset — a size pushed straight onto an element
/// would be overwritten by the next build. Build the pane at <see cref="Size"/>, put
/// <see cref="Handle()"/> beside it, and call <see cref="AttachDrag"/> once on an ancestor.
/// </summary>
/// <remarks>
/// <para>A click on the handle without a drag picks the border up: it follows the pointer with no
/// button held until the next click, wherever that lands, places it. Escape puts it back, and so does
/// the window losing the foreground or the handle leaving it (<see cref="IsPickedUp"/>).</para>
/// The grab is remembered as the pointer's position at the press plus the size it
/// started from, rather than as "pointer minus the pane's edge". Those are the same
/// figure only while the pane's edge stays put, and it does not: a splitter dragged past
/// its own minimum stops moving while the pointer carries on, and a size derived from
/// the live edge would then jump the moment the pointer came back.
/// </remarks>
public sealed class PaneSplitter
{
    private readonly Action _onChanged;
    private readonly Action? _onCommitted;
    private readonly float _min;
    private float _max;
    private float _size;
    private float _grabAt;
    private float _grabSize;
    // The handle grabbed is in a row that starts on the right, where a pane grows to the left.
    private bool _grabRtl;
    // The size asked for when it was grabbed, for putting it back: Size may be cut short (SetMax).
    private float _askedSize;
    private bool _dragMoved;
    private readonly EdgeDrag _edge = new();
    // Made once, not per AttachDrag (owners call it on every build).
    private Func<bool>? _listening;
    // Where the pointer is along the axis, applied once per frame while dragging.
    private float _pointer;
    private PointerFollow? _follow;

    /// <param name="onChanged">Runs whenever the size moves — normally the owner's
    /// <c>MarkDirty</c>, since the pane is rebuilt at the new size. A drag runs it at most
    /// once per frame that may be drawn, at the pointer's latest position, however many
    /// moves came in between (a 1,000 Hz mouse sends about sixteen a frame), and the release
    /// applies the last position before the drag ends.</param>
    /// <param name="onCommitted">Runs once when a drag is let go or a key is released,
    /// rather than on every move: where the owner remembers the size.</param>
    /// <param name="min">Smallest the pane may be.</param>
    /// <param name="max">Largest the pane may be.</param>
    /// <param name="initial">Starting size, clamped.</param>
    /// <param name="axis">Side by side (the pane's width) or stacked (its height).</param>
    /// <param name="trailing">The sized pane comes after the handle (right of it, or below; left of it
    /// where a line starts on the right): a drag or an arrow key toward it shrinks it, and End takes it
    /// to its smallest.</param>
    public PaneSplitter(Action onChanged, Action? onCommitted, float min, float max, float initial,
        SplitterAxis axis = SplitterAxis.Horizontal, bool trailing = false)
    {
        _onChanged = onChanged;
        _onCommitted = onCommitted;
        _min = min;
        _max = max;
        _size = Math.Clamp(initial, min, max);
        Axis = axis;
        Trailing = trailing;
    }

    public SplitterAxis Axis { get; }

    /// <summary>The sized pane is after the handle rather than before it.</summary>
    public bool Trailing { get; }

    /// <summary>How a move along the axis changes the size: with it before the handle, against
    /// it after.</summary>
    private float Sign => Trailing ? -1f : 1f;

    /// <summary>Current size of the sized pane — before the splitter, or after it when
    /// <see cref="Trailing"/> (its width side by side, its height stacked), always within range.</summary>
    public float Size => Math.Clamp(_size, _min, _max);

    /// <summary>The smallest and largest size, for the handle's value.</summary>
    internal (float Min, float Max) Range => (_min, _max);

    /// <summary>A key or a screen reader set the size: moved and remembered. A border that was picked
    /// up is placed by it.</summary>
    internal void MoveTo(float size)
    {
        _follow?.Flush();
        if (IsPickedUp) LetGo();
        if (Resize(size)) _onCommitted?.Invoke();
    }

    /// <summary>True while the border follows the pointer, dragged or picked up — the handle paints
    /// itself lit.</summary>
    public bool IsDragging => _edge.IsActive;

    /// <summary>True from the click that picks the border up to the one that places it, or until it is
    /// put back; <see cref="IsDragging"/> is true meanwhile. The handle draws a line along itself, and a
    /// screen reader is told.</summary>
    public bool IsPickedUp => _edge.IsPickedUp;

    /// <summary>Sets the size directly (restoring a remembered one). No callback: this is
    /// the owner telling the splitter, not the splitter telling the owner.</summary>
    public void Restore(float size) => _size = Math.Clamp(size, _min, _max);

    /// <summary>
    /// Moves the largest size, for a pane whose room depends on the window: the owner sets it at
    /// each build, from what its neighbour's floor leaves. <see cref="Size"/> reads clamped to
    /// it and a drag stops at it, so the handle never runs on past the pane, and dragging back
    /// moves the pane at once. The size asked for is kept: a pane a smaller window cut short
    /// comes back when the window grows. Never below the smallest size.
    /// </summary>
    public void SetMax(float max) => _max = Math.Max(max, _min);

    /// <summary>The handle, themed. Place it between the pane and its neighbour.</summary>
    public SplitterHandleElement Handle() => Wire(new SplitterHandleElement(Axis));

    /// <summary>The handle with explicit tints, for a palette the theme does not describe.</summary>
    public SplitterHandleElement Handle(Color hover, Color grabbed)
    {
        var handle = Handle();
        handle.HoverColor = hover;
        handle.GrabbedColor = grabbed;
        return handle;
    }

    private SplitterHandleElement Wire(SplitterHandleElement handle)
    {
        handle.Splitter = this;
        handle.IsGrabbed = IsDragging;
        handle.IsPickedUp = IsPickedUp;
        handle.OnOwn<PointerDownEvent>(e =>
        {
            if ((e.Button != 0 && !IsPickedUp) || !e.IsPrimary) return;
            _follow?.Flush();
            if (!_edge.Press(e.CurrentTarget, e))
            {
                // Picked up: the press that places it brings it along, which a finger's needs.
                DragTo(Along(e.Position));
                return;
            }
            _grabAt = Along(e.Position);
            _grabSize = Size;
            _grabRtl = Axis == SplitterAxis.Horizontal && e.CurrentTarget.IsRightToLeft;
            _askedSize = _size;
            handle.IsGrabbed = true;
            _onChanged();
        });
        // Escape while picked up, the window losing the foreground, or the system taking the press.
        handle.OnOwn<PointerCancelEvent>(e =>
        {
            if (!IsDragging || !e.IsPrimary) return;
            _follow?.Flush();
            if (_edge.Cancel()) _size = _askedSize;
            else if (_dragMoved) _onCommitted?.Invoke();
            _dragMoved = false;
            _onChanged();
        });
        // A key acts after the moves before it, in order.
        handle.OnKeyStep = delta =>
        {
            _follow?.Flush();
            MoveTo(Size + Sign * delta);
        };
        handle.OnKeyEnd = toEnd => MoveTo(toEnd != Trailing ? _max : _min);
        return handle;
    }

    private float Along(Point p) => Axis == SplitterAxis.Horizontal ? p.X : p.Y;

    /// <summary>The live handle left the window. Picked up, the border goes back: nothing is left on
    /// screen that shows it, or that the next click could place.</summary>
    internal void HandleLeft(SplitterHandleElement handle)
    {
        if (!_edge.HasPickedUp(handle)) return;
        _follow?.Cancel();
        _edge.End();
        _size = _askedSize;
        _dragMoved = false;
        // Not from here, inside the build that took it away, where the owner's own is dropped.
        if (handle.OverlayHost is { } host) host.RequestPostFrameCallback(_onChanged);
    }

    /// <summary>Leaves the border where it is, and remembers the size if it moved.</summary>
    private void LetGo()
    {
        _edge.End();
        _onChanged();
        if (_dragMoved) _onCommitted?.Invoke();
        _dragMoved = false;
    }

    /// <summary>
    /// Hears the move and release on an ancestor, because a drag routinely ends with the
    /// pointer well off the handle — often outside the window's client area entirely.
    /// Passive so an idle window does not re-render on every pointer move over it, and heard
    /// only while dragging, so a move over the window makes no move event for it.
    /// </summary>
    public void AttachDrag(Element root)
    {
        root.OnPassive<PointerMoveEvent>(e =>
        {
            if (!IsDragging || !e.IsPrimary) return;
            _edge.Move(e.Position);
            // Recorded, and applied once per frame that may be drawn: onChanged rebuilds the
            // owner, and a 1,000 Hz mouse rebuilt it about sixteen times for every frame drawn.
            _pointer = Along(e.Position);
            (_follow ??= new PointerFollow(() => DragTo(_pointer))).Request(e.CurrentTarget);
        }, _listening ??= () => IsDragging);
        root.OnPassive<PointerUpEvent>(e =>
        {
            if (!IsDragging || !e.IsPrimary) return;
            // The drag ends exactly where the pointer did, whether or not a frame came between.
            _follow?.Flush();
            // Remembered when the grab is let go rather than on every move, so one drag
            // writes the settings file once instead of sixty times a second — and not at
            // all for a press that moved nothing.
            if (_edge.Release(e)) LetGo();
            else _onChanged();   // a click picked it up: a build shows it so
        });
    }

    /// <summary>Maps a pointer position along the axis, in the window, onto the pane size. True when the
    /// size actually moved.</summary>
    public bool DragTo(float pointer)
    {
        bool moved = Resize(_grabSize + (_grabRtl ? -Sign : Sign) * (pointer - _grabAt));
        _dragMoved |= moved;
        return moved;
    }

    private bool Resize(float next)
    {
        next = Math.Clamp(next, _min, _max);
        if (Math.Abs(next - _size) < 0.5f) return false;
        _size = next;
        _onChanged();
        return true;
    }
}
