using HultUI.Core.Events;
using HultUI.Core.Layout;

namespace HultUI.Core.Elements;

// Scrolling from the keyboard (docs/FOCUS.md, "Scrolling with the keys").
public partial class ScrollViewElement
{
    /// <summary>
    /// Whether Tab stops at the view itself, which is how its content is scrolled when nothing in it
    /// takes the focus: it has more than it shows, <paramref name="holdsStop"/> says that no Tab stop is
    /// inside, and no one else has its keys (<see cref="AppHasKeys"/>). Worked out as Tab collects its
    /// stops, which has just walked the content, so it costs no walk of its own. A view that has the
    /// focus stays a stop when a rebuild puts a button in it, or Tab would start over from the top. A
    /// negative <see cref="Element.TabIndex"/> keeps a view out; one the app made focusable is a stop as
    /// any element is.
    /// </summary>
    internal bool IsScrollStop(bool holdsStop) =>
        !IsFocusable && TabIndex >= 0 && (IsFocused || (!holdsStop && CanAutoScroll && !AppHasKeys));

    /// <summary>A Tab stop takes the focus from code too: a menu bar or a toast gives it back to the text
    /// that was being read.</summary>
    private protected override bool TakesFocus => base.TakesFocus || FocusTraversal.Stops(this).Contains(this);

    /// <summary>Whether the app moves something in this view by the keys that would scroll it, so that
    /// they are not taken for a scroll: a list with a cursor (<see cref="VirtualListElement{T}"/>).</summary>
    internal virtual bool AppHasKeys => false;

    /// <summary>A key that scrolls, with no modifier that makes it someone's shortcut.</summary>
    internal static bool IsScrollKey(KeyDownEvent e) =>
        e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right
            or KeyCode.PageUp or KeyCode.PageDown or KeyCode.Home or KeyCode.End
        && (e.Modifiers & ChordModifiers) == 0;

    /// <summary>The modifiers that make a key a chord belonging to someone else.
    /// Excludes the lock states, which say nothing about what is being held.</summary>
    private protected const KeyModifiers ChordModifiers =
        KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super;

    /// <summary>
    /// The keys of a view that has the focus as a Tab stop (<see cref="IsScrollStop"/>): they are its own,
    /// before a handler of the app's above it, as the user put the focus here to scroll. One that moves
    /// nothing is spent too, or the app's list would start to move when a held key reaches the end. On a
    /// D-pad it is left, and moves the focus on: it is the only way out there.
    /// </summary>
    private protected virtual void OnKeyDown(KeyDownEvent e)
    {
        if (!IsFocused || IsFocusable || !ReferenceEquals(e.Target, this) || e.Handled || !IsScrollKey(e)) return;
        if (ScrollFrom(this, e.Key) || FocusManager is not { ArrowKeysMoveFocus: true }) e.StopPropagation = true;
    }

    /// <summary>
    /// Scrolls the nearest scroll view, from <paramref name="from"/> outwards, that <paramref name="key"/>
    /// can move: at the end of an inner one the page goes on. False when none moved. It ends at a view
    /// whose keys are the app's.
    /// </summary>
    internal static bool ScrollFrom(Element from, KeyCode key)
    {
        for (Element? e = from; e is not null; e = e.Parent)
        {
            if (e is not ScrollViewElement view) continue;
            if (view.AppHasKeys) return false;
            if (view.ScrollByKey(key)) return true;
        }
        return false;
    }

    /// <summary>
    /// Scrolls the view as <paramref name="key"/> says, as the user's scroll: a wheel notch
    /// (<see cref="ScrollSpeed"/>) an arrow, the viewport less a notch a page, and to either end. The page
    /// keys, Home and End go across in a view that scrolls only sideways. False when nothing moved.
    /// </summary>
    private protected virtual bool ScrollByKey(KeyCode key)
    {
        const float ToTheEnd = 1e9f;   // clamped
        var view = Layout.AbsoluteContentBox;
        bool across = BoxRead.OverflowX == Overflow.Scroll && BoxRead.OverflowY != Overflow.Scroll;
        float page = Math.Max(ScrollSpeed, (across ? view.Width : view.Height) - ScrollSpeed);
        return AlongLine(key) switch
        {
            KeyCode.Up => ScrollByUser(0, -ScrollSpeed),
            KeyCode.Down => ScrollByUser(0, ScrollSpeed),
            KeyCode.Left => ScrollByUser(-SidewaysWheelStep, 0),
            KeyCode.Right => ScrollByUser(SidewaysWheelStep, 0),
            KeyCode.PageUp => Along(-page),
            KeyCode.PageDown => Along(page),
            KeyCode.Home => Along(-ToTheEnd),
            KeyCode.End => Along(ToTheEnd),
            _ => false,
        };

        bool Along(float distance) => across ? ScrollByUser(distance, 0) : ScrollByUser(0, distance);
    }
}
