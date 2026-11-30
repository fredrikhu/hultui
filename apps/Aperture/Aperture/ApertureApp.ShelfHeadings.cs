using Aperture.Theme;
using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace Aperture;

/// <summary>
/// A shelf's heading on a D-pad (<see cref="Window.ArrowKeysMoveFocus"/>): its page arrows, "See all" and
/// menu sit between its shelf and the one above, a stop of their own on the way down the page.
///
/// <para>By the window's rule alone (docs/design/DPAD-FOCUS.md §2) a heading was reached only from the
/// top shelf's Up and from a shelf's last card's Right, Left from it went down to the next shelf's
/// heading, and Down from it to the card under it rather than the one left. Up and Down are now the only
/// ways in and out, and Left and Right walk the heading's buttons and stop at its ends
/// (DPAD-FOCUS.md §5).</para>
/// </summary>
public sealed partial class ApertureApp
{
    /// <summary>
    /// A key on a shelf's heading, <paramref name="rowId"/> naming the shelf. Left and Right to the
    /// heading's next button that way, and nowhere past its ends; Down onto the shelf (the cursor's card
    /// when it is on it, else the card under the cursor's); Up onto the shelf above, the same way. A row the
    /// cursor does not walk (a cast), and Up from the top shelf's heading, are the window's rule's.
    /// </summary>
    private void OnShelfHeadingKey(KeyDownEvent e, string rowId)
    {
        if (e.Handled || !_window.ArrowKeysMoveFocus || e.CurrentTarget is not { } heading
            || (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
            return;
        if (e.Key is KeyCode.Left or KeyCode.Right)
        {
            var stops = HeadingStops(heading);
            var target = e.Target;
            int at = stops.FindIndex(s => IsOrEncloses(s, target));
            if (at < 0) return;
            int to = at + (e.Key == KeyCode.Right ? 1 : -1);
            if (to >= 0 && to < stops.Count) stops[to].Focus();
            e.Handled = true;
            return;
        }
        if (e.Key is not (KeyCode.Up or KeyCode.Down)) return;
        int shelf = -1;
        for (int i = 0; i < _cursorShelves.Count; i++)
            if (_cursorShelves[i].RowId == rowId) { shelf = i; break; }
        if (shelf < 0 || (e.Key == KeyCode.Up && shelf == 0)) return;
        if (MoveCursorOntoShelf(e.Key == KeyCode.Down ? shelf : shelf - 1)) e.Handled = true;
    }

    /// <summary>From a heading onto the shelf <paramref name="to"/>: <see cref="CardUnderCursor"/>, which is
    /// the cursor's own card when it is on that shelf's shown page; the shown page's first card when the
    /// cursor is on no shelf.</summary>
    private bool MoveCursorOntoShelf(int to)
    {
        int from = ShelfOfCursor();
        return MoveCursorTo(from < 0 ? ShownCard(_cursorShelves[to], 0) : CardUnderCursor(from, to));
    }

    /// <summary>The keyboard to the first button of the heading of the shelf <paramref name="shelf"/>, the
    /// shelf brought into view with it. False when the heading has none (one page, no "See all", no menu)
    /// or is not on screen: the cursor moves on to the shelf itself.</summary>
    private bool FocusShelfHeading(int shelf)
    {
        if (ShelfColumn(_cursorShelves[shelf].RowId) is not { Children.Count: > 0 } column) return false;
        var stops = HeadingStops(column.Children[0]);
        if (stops.Count == 0) return false;
        stops[0].Focus();
        RevealShelf(column);
        return true;
    }

    /// <summary>The shelf <paramref name="rowId"/> names (CardRow's column, its heading first), on the page
    /// the cursor's card is on: the card's own, or found from the page's scroll view.</summary>
    private Element? ShelfColumn(string rowId)
    {
        if (_cursorCard.Current is not { IsHosted: true } card || !_window.IsInTree(card)) return null;
        Element top = card;
        for (Element? e = card; e is not null; e = e.Parent)
        {
            if (e.AutomationId == rowId) return e;
            top = e;
            if (e is ScrollViewElement) break;
        }
        return Find(top, rowId);

        static Element? Find(Element e, string id)
        {
            if (e.AutomationId == id) return e;
            foreach (var child in e.Children)
                if (Find(child, id) is { } found) return found;
            return null;
        }
    }

    /// <summary>A heading's buttons, in order: what Tab would stop on (a disabled page arrow is none).</summary>
    private static List<Element> HeadingStops(Element heading)
    {
        var stops = new List<Element>();
        Collect(heading);
        return stops;

        void Collect(Element e)
        {
            foreach (var child in e.Children)
            {
                if (child.IsFocusable && child.TabIndex >= 0) stops.Add(child);   // a button's insides are its own
                else Collect(child);
            }
        }
    }

    /// <summary>The button the key came from, or one inside it (both live: read at dispatch).</summary>
    private static bool IsOrEncloses(Element outer, Element? inner)
    {
        for (var e = inner; e is not null; e = e.Parent)
            if (ReferenceEquals(e, outer)) return true;
        return false;
    }

    /// <summary>Scrolls the page by the least that shows the whole shelf, its heading and its cards, as
    /// <see cref="RevealCursorCardNow"/> does for a card. Layout positions are unscrolled.</summary>
    private static void RevealShelf(Element column)
    {
        for (var e = column.Parent; e is not null; e = e.Parent)
        {
            if (e is not ScrollViewElement scroll) continue;
            var box = column.Layout.AbsoluteBorderBox;
            float top = box.Y - scroll.Layout.AbsoluteContentBox.Y;
            float from = top - Halide.S3 < Halide.S3 ? 0f : top - Halide.S3;
            scroll.ScrollRangeIntoView(from, top - from + box.Height + Halide.S3);
            return;
        }
    }
}
