using HultUI.Core.Elements;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;

namespace HultUI.Core.Events;

/// <summary>
/// The press on an edge the pointer moves, a splitter's or a column's: a drag, or a click that picks the
/// edge up, after which it follows the pointer with no button held until the next click places it
/// (WCAG 2.5.7). The owner keeps where the edge is; this keeps which of the two it is, holds the pointer
/// while the edge is picked up, and tells a reader.
/// </summary>
/// <remarks>
/// A press is a click when it never went further than <see cref="ClickTravel"/> from where it landed,
/// the distance a drag needs elsewhere, however long it was held: a hand that shakes moves a few pixels
/// in any click. The press that places the edge places it at its release, so it can still be moved, or
/// put back with Escape, while the button is down.
/// </remarks>
internal sealed class EdgeDrag
{
    /// <summary>How far a press goes before it is a drag: the window's own threshold for one.</summary>
    private const float ClickTravel = 5f;

    private enum Phase : byte { None, Dragged, PickedUp, Placing }

    private Phase _phase;
    private Element? _edge;
    private Point _pressedAt;
    private bool _travelled;
    private Func<bool>? _holding;

    /// <summary>Whether the edge follows the pointer: dragged, or picked up.</summary>
    public bool IsActive => _phase != Phase.None;

    /// <summary>Whether a click picked it up, and none has placed it yet.</summary>
    public bool IsPickedUp => _phase >= Phase.PickedUp;

    /// <summary>A press on <paramref name="edge"/>, the live element. True when it takes hold of it; false
    /// when the edge is picked up already, and this is the press that places it.</summary>
    public bool Press(Element edge, PointerDownEvent e)
    {
        if (IsPickedUp)
        {
            _phase = Phase.Placing;
            return false;
        }
        _phase = Phase.Dragged;
        _edge = edge;
        _pressedAt = e.Position;
        _travelled = false;
        return true;
    }

    /// <summary>The pointer went to <paramref name="at"/>.</summary>
    public void Move(Point at)
    {
        float dx = at.X - _pressedAt.X, dy = at.Y - _pressedAt.Y;
        _travelled |= dx * dx + dy * dy >= ClickTravel * ClickTravel;
    }

    /// <summary>A button came up. True when that leaves the edge where it is; false when it goes on
    /// following the pointer: the press was a click, which picked it up.</summary>
    public bool Release(PointerUpEvent e)
    {
        Move(e.Position);
        if (_phase == Phase.Dragged && !_travelled && _edge is { IsHosted: true } edge)
        {
            _phase = Phase.PickedUp;
            e.HoldPointer(edge, _holding ??= () => IsPickedUp);
            edge.Announce(HultUIStrings.Current.EdgePickedUp);
            return false;
        }
        // The release of another button, held since before the edge was picked up.
        if (_phase == Phase.PickedUp) return false;
        if (_phase == Phase.Placing) _edge?.Announce(HultUIStrings.Current.EdgePlaced);
        End();
        return true;
    }

    /// <summary>The press was taken away, or Escape was pressed. True when the edge was picked up, and goes
    /// back to where it was; false when it was dragged, and stays.</summary>
    public bool Cancel()
    {
        bool back = IsPickedUp;
        if (back) _edge?.Announce(HultUIStrings.Current.EdgePutBack);
        End();
        return back;
    }

    /// <summary>Lets go of the edge where it is, saying nothing: something else moves it now.</summary>
    public void End()
    {
        _phase = Phase.None;
        _edge = null;
    }

    /// <summary>Whether <paramref name="edge"/>, which has left the window, is the one picked up.</summary>
    public bool HasPickedUp(Element edge) => IsPickedUp && ReferenceEquals(edge, _edge);
}
