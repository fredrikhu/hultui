using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Terminal.Emulation;

namespace HultUI.Terminal;

/// <summary>
/// The selection mode, which selects text, opens links and leaves the terminal by keyboard, as Windows
/// Terminal's mark mode does; and the context menu, whose items do the same.
/// </summary>
/// <remarks>
/// <para><b>The place</b> is between two characters of the buffer, scrollback included, and starts at the
/// program's cursor. It moves in the text: not past a line's last character, nor past the last line with
/// text. A bar shows it, the program's cursor is hollow meanwhile, and a note in a corner says which keys
/// there are. For a reader it is the caret.</para>
/// <para><b>Keys.</b> The arrows, Home and End (of the row), PageUp and PageDown move it, Ctrl with Left
/// and Right by a word, Ctrl with Home and End to the ends of the buffer; with Shift each extends the
/// selection. Ctrl+A selects everything, Ctrl+C copies and goes on. Enter opens the link the place is on
/// or copies the selection, and ends the mode; Escape ends it. Tab goes to the next link on the screen,
/// and past the last one out of the terminal. Typing ends the mode and goes to the program; no other key
/// reaches it.</para>
/// <para><b>Staying put.</b> The program runs on. The viewport stays on its text
/// (<see cref="TerminalController.HoldsViewport"/>), and a resize moves the place and the selection with
/// theirs (<see cref="ITerminalEmulator.Resize"/>).</para>
/// </remarks>
public sealed partial class TerminalElement
{
    /// <summary>The mode while it is on: what is selected goes from <paramref name="Anchor"/> to
    /// <paramref name="Place"/>, which Up and Down try to put in column <paramref name="Goal"/>;
    /// <paramref name="OnLink"/> when Tab took it to the link there. <paramref name="Follows"/> when the
    /// screen showed the newest output as the mode started, and does again after. Replaced, never changed,
    /// so a bridge thread reads it whole.</summary>
    private sealed record Marking(TerminalPosition Anchor, TerminalPosition Place, bool Follows, int? Goal = null, bool OnLink = false);

    private volatile Marking? _marking;

    /// <summary>
    /// The keyboard moves through the text on the screen and in the scrollback, selects it, and opens its
    /// links, instead of typing to the program. Ctrl+Shift+M turns it on and off (<see cref="Shortcuts"/>),
    /// and so does the context menu; for a menu or a command of the app's own. Setting it takes the focus,
    /// and it ends when the focus leaves. False still when there is nothing to show or the terminal is
    /// disabled.
    /// </summary>
    public bool SelectionMode
    {
        get => _marking is not null;
        set
        {
            if (!value) EndMarking();
            else if (_marking is null) StartMarking();
        }
    }

    private void StartMarking()
    {
        if (!IsHosted || !IsEffectivelyEnabled) return;
        Focus();
        // Where the user looks: the program's cursor, or the top of what they scrolled up to.
        var s = _snapshot;
        bool atCursor = s.CursorRow >= 0 && s.CursorRow < s.Rows;
        if (PlaceIn(PositionOf(atCursor ? s.CursorColumn : 0, atCursor ? s.CursorRow : 0)) is not { } place) return;
        _selecting = false;
        _controller!.HoldsViewport = true;
        Mark(new Marking(place, place, s.AtBottom));
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Content);   // its links are stops now
        Announce(HultUIStrings.Current.SelectionModeKeys);
    }

    private void EndMarking(bool keepSelection = false)
    {
        if (_marking is not { } m) return;
        _marking = null;
        _screenLinks?.Leave();
        if (!keepSelection) _selection = null;
        _controller!.HoldsViewport = false;
        if (m.Follows && _selection is null) _controller.ScrollToBottom();
        if (!IsHosted) return;
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Content);
        if (IsFocused) Announce(HultUIStrings.Current.SelectionModeOff);
    }

    /// <summary>The place, and the selection with it, are at <paramref name="m"/> now.</summary>
    private void Mark(Marking m)
    {
        _marking = m;
        _selection = m.Anchor == m.Place ? null : new Selection(m.Anchor, m.Place, SelectionUnit.Character, Places: true);
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);   // at once: a reader waits for the caret
    }

    private void MoveTo(TerminalPosition? to, bool extend, int? goal = null)
    {
        if (to is not { } place || _marking is not { } m) return;
        _screenLinks?.Leave();
        Mark(new Marking(extend ? m.Anchor : place, place, m.Follows, goal));
        _controller!.Reveal(place.Line);
    }

    /// <summary>Selects all of the text, the scrollback's too.</summary>
    public void SelectAll()
    {
        if (_controller?.ReadLine(0) is not { } first || _controller.ReadLine(long.MaxValue) is not { } last) return;
        var (start, end) = (first.Cells[0], last.Cells[^1]);
        if (_marking is { } m)
        {
            _screenLinks?.Leave();
            Mark(new Marking(start, end, m.Follows));
            return;
        }
        _selection = start == end ? null : new Selection(start, end, SelectionUnit.Character, Places: true);
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
    }

    // ──── Keys ────

    /// <summary>A key while the mode is on; true when it is the mode's.</summary>
    private bool HandleMarkingKey(KeyDownEvent e, KeyModifiers mods)
    {
        if (_marking is not { } m) return false;
        bool extend = (mods & KeyModifiers.Shift) != 0, ctrl = (mods & KeyModifiers.Ctrl) != 0;
        if ((mods & ~(KeyModifiers.Shift | KeyModifiers.Ctrl)) != 0) return false;
        int page = Math.Max(1, _snapshot.Rows - 1);
        switch (e.Key)
        {
            case KeyCode.Left or KeyCode.Right:
                MoveTo(ctrl ? WordFrom(m.Place, e.Key == KeyCode.Right) : CharacterFrom(m.Place, e.Key == KeyCode.Right), extend);
                return true;
            case KeyCode.Up or KeyCode.Down when !ctrl:
                MoveRows(m, e.Key == KeyCode.Down ? 1 : -1, extend);
                return true;
            case KeyCode.PageUp or KeyCode.PageDown when !ctrl:
                MoveRows(m, e.Key == KeyCode.PageDown ? page : -page, extend);
                return true;
            case KeyCode.Home:
                MoveTo(ctrl ? _controller!.ReadLine(0)?.Cells[0] : m.Place with { Column = 0 }, extend);
                return true;
            case KeyCode.End:
                MoveTo(ctrl ? _controller!.ReadLine(long.MaxValue)?.Cells[^1] : PlaceIn(m.Place with { Column = int.MaxValue }), extend);
                return true;
            case KeyCode.Escape when mods == 0:
                EndMarking();
                return true;
            case KeyCode.Enter or KeyCode.NumpadEnter when mods == 0:
                if (!e.IsRepeat) Accept(m);
                return true;
        }
        if (!ctrl || extend) return false;
        switch (e.ShortcutLetter)
        {
            case 'a': SelectAll(); return true;
            case 'c': Copy(); return true;
            default: return false;
        }
    }

    /// <summary>Enter: opens the link the keyboard is on, else copies the selection, else opens the link at the
    /// place; and the mode is done.</summary>
    private void Accept(Marking m)
    {
        var links = LinksNow();
        int link = links is null ? -1 : _selection is null || links.Current >= 0 ? links.LinkAt(m.Place) : -1;
        if (links?.Follow(link) == true || Copy()) EndMarking();
    }

    // ──── Moving in the text ────

    /// <summary>The place nearest to <paramref name="at"/> on its row: at a character, or after the last.
    /// Null once the controller is disposed.</summary>
    private TerminalPosition? PlaceIn(TerminalPosition at)
    {
        if (_controller!.ReadLine(at.Line) is not { } line) return null;
        long row = Math.Clamp(at.Line, line.FirstRow, line.LastRow);
        var place = line.Cells[line.OffsetOf(at with { Line = row })];
        if (place.Line == row) return place;
        // Past the end of a row that wraps, or on an empty row under the line's text.
        return new TerminalPosition(row, place.Line > row ? _controller.GridSize.Columns : 0);
    }

    private void MoveRows(Marking m, int rows, bool extend)
    {
        int goal = m.Goal ?? m.Place.Column;
        MoveTo(PlaceIn(new TerminalPosition(m.Place.Line + rows, goal)), extend, goal);
    }

    private TerminalPosition? CharacterFrom(TerminalPosition place, bool forward)
    {
        if (_controller!.ReadLine(place.Line) is not { } line) return null;
        int at = line.OffsetOf(place);
        if (forward)
        {
            // A cluster's characters are in one cell.
            for (int i = at + 1; i <= line.Text.Length; i++)
                if (line.Cells[i] != line.Cells[at]) return line.Cells[i];
            return NextLine(line)?.Cells[0] ?? line.Cells[^1];
        }
        return at > 0 ? line.Cells[at - 1] : PreviousLine(line)?.Cells[^1] ?? line.Cells[0];
    }

    // As in a text field (WordBoundary): a line's end is a blank like any other, so an empty line is passed.
    private TerminalPosition? WordFrom(TerminalPosition place, bool forward)
    {
        if (_controller!.ReadLine(place.Line) is not { } line) return null;
        int at = line.OffsetOf(place);
        if (forward)
        {
            at = WordBoundary.WordRight(line.Text, at);
            while (at == line.Text.Length && NextLine(line) is { } next)
            {
                line = next;
                at = 0;
                while (at < line.Text.Length && WordBoundary.IsBlank(line.Text[at])) at++;
            }
            return line.Cells[at];
        }
        while (line.Text.AsSpan(0, at).IsWhiteSpace() && PreviousLine(line) is { } previous)
        {
            line = previous;
            at = line.Text.Length;
        }
        return line.Cells[WordBoundary.WordLeft(line.Text, at)];
    }

    private TextLine? NextLine(TextLine line) =>
        _controller!.ReadLine(line.LastRow + 1) is { } next && next.FirstRow > line.FirstRow ? next : null;

    private TextLine? PreviousLine(TextLine line) =>
        _controller!.ReadLine(line.FirstRow - 1) is { } previous && previous.FirstRow < line.FirstRow ? previous : null;

    // ──── A resize ────

    /// <summary>Gives the controller its new grid. What is selected, by the keyboard or the pointer, and the
    /// mode's place stay on their text, which a new width wraps elsewhere; a block has other text in it then,
    /// and is dropped.</summary>
    private void ResizeGrid(int columns, int rows)
    {
        var controller = _controller!;
        if (_marking is { } m)
        {
            TerminalPosition[] places = [m.Anchor, m.Place];
            controller.Resize(columns, rows, places);
            if (_marking != m) return;   // the resize brought news of another screen
            Mark(m with { Anchor = places[0], Place = places[1], Goal = null });
            controller.Reveal(places[1].Line);
        }
        else if (_selection is { } s)
        {
            bool rewraps = columns != controller.GridSize.Columns;
            TerminalPosition[] cells = [s.Anchor, s.Active];
            controller.Resize(columns, rows, cells);
            if (_selection != s) return;
            _selection = (s.Block && rewraps) || (cells[0] == cells[1] && s.Anchor != s.Active)   // or its text is gone
                ? null : s with { Anchor = cells[0], Active = cells[1] };
            _selecting = false;
        }
        else controller.Resize(columns, rows);
    }

    // ──── Drawing ────

    /// <summary>The place's row on the screen, or one outside it. One whose line fell out of the scrollback is at the
    /// oldest there is.</summary>
    private static long RowOf(TerminalSnapshot s, Marking m) =>
        Math.Max(m.Place.Line, s.LinesDropped) - s.LinesDropped - s.ViewportTop;

    /// <summary>The bar at the place, in the text's colour with an edge in the background's, so it shows on any
    /// cell; and what the keys do, at the top, or at the bottom while the place is up there.</summary>
    private void DrawMarking(IRenderContext ctx, TerminalSnapshot s, Marking m, Rect box, ResolvedInheritedStyle style, float scale)
    {
        Color ink = Rgb(s.DefaultForeground), paper = Rgb(s.DefaultBackground);
        float px = 1f / scale;
        long row = RowOf(s, m);
        if (row >= 0 && row < s.Rows)
        {
            float width = MathF.Max(2, MathF.Round(_cellWidth * scale / 5)) * px;
            float x = Snap(box.X + m.Place.Column * _cellWidth, scale), y = box.Y + row * _cellHeight;
            x = MathF.Min(x, Snap(box.X + s.Columns * _cellWidth, scale) - width);
            ctx.DrawRect(new Rect(x - px, y, width + 2 * px, _cellHeight), paper);
            ctx.DrawRect(new Rect(x, y, width, _cellHeight), ink);
        }

        var words = HultUIStrings.Current;
        float room = box.Width - 4 * _cellWidth;
        string note = words.SelectionModeKeys;
        float length = ctx.MeasureText(note, style).Width;
        if (length > room) length = ctx.MeasureText(note = words.SelectionMode, style).Width;
        if (length > room) return;
        float height = _cellHeight * 1.5f, margin = _cellWidth;
        var badge = new Rect(box.X + box.Width - length - 3 * margin, box.Y + margin, length + 2 * margin, height);
        if (row * _cellHeight < 2 * margin + height) badge = badge with { Y = box.Y + box.Height - margin - height };
        ctx.DrawRoundedRect(badge, new CornerRadius(4), ink, paper, new Thickness(px));
        ctx.DrawText(note, new Rect(badge.X + margin, badge.Y + (height - _cellHeight) / 2, length + _cellWidth, _cellHeight),
            style with { TextColor = paper }, TextOverflow.Clip, 1);
    }

    // ──── The context menu ────

    /// <summary>The cell last pressed, until a key is: the menu's link is there, not where the keyboard is.</summary>
    private (int Column, int Row)? _pressedCell;

    /// <summary>The most links the menu lists.</summary>
    private const int MenuLinks = 20;

    /// <summary>Whether a key is left to the window, which opens the context menu for it: always while the
    /// selection mode is on, and otherwise when the program has no use for it. A full-screen program, or
    /// one that asked for every key, gets those there are bytes for (Shift+F10; Menu has none).</summary>
    private bool OpensMenu(KeyDownEvent e)
    {
        if (OverlayHost is not Window window || ContextMenuItems is null) return false;
        bool menu = false;
        foreach (var chord in window.ContextMenuKeys) menu |= chord.Matches(e);
        return menu && (_marking is not null || (_snapshot.Modes & (TerminalModes.AlternateScreen | TerminalModes.AllKeys)) == 0
            || _controller!.EncodeKey(KeyOf(e)) is null);
    }

    private protected override Func<IReadOnlyList<ContextMenuItem>>? OwnContextMenuItems() => _controller is null ? null : BuildMenu;

    private IReadOnlyList<ContextMenuItem> BuildMenu()
    {
        var s = HultUIStrings.Current;
        var controller = _controller!;
        var items = new List<ContextMenuItem>();

        if (controller.OpensLinks && LinksNow() is { } links)
        {
            int link = _pressedCell is { } cell ? links.LinkAt(PositionOf(cell.Column, cell.Row))
                : _marking is { } m ? links.LinkAt(m.Place) : -1;
            if (link >= 0) items.Add(new() { Label = s.OpenLink, Action = links.Opener(link) });
            // By the keyboard, which is on none: all of them.
            else if (_pressedCell is null) items.Add(new() { Label = s.OpenLink, Children = links.MenuItems(MenuLinks) });
            if (items.Count > 0) items.Add(ContextMenuItem.Separator());
        }

        items.Add(Item("copy", () => Copy(), EditCommand.Copy, disabled: _selection is null));
        items.Add(Item("paste", PasteFromClipboard, EditCommand.Paste, disabled: controller.State == TerminalState.Exited
            || (OverlayHost as Window)?.Clipboard.GetText() is not { Length: > 0 }));
        items.Add(new() { Command = EditCommand.SelectAll, Label = s.SelectAll, Action = SelectAll });
        items.Add(Item("select", () => SelectionMode = !SelectionMode, isChecked: SelectionMode));
        if (FindRequested is { } find) items.Add(Item("find", find));
        items.Add(ContextMenuItem.Separator());
        items.Add(new()
        {
            Label = s.Blinking,
            IsChecked = Blinks,
            IsDisabled = Animate.ReducedMotion,
            Action = () => controller.Blinking = !controller.Blinking,
        });
        items.Add(Item("leave", Leave));
        return items;

        static ContextMenuItem Item(string id, Action action, EditCommand? command = null, bool disabled = false, bool? isChecked = null)
        {
            var shortcut = Shortcuts[id];
            return new()
            {
                Label = shortcut.Title,
                Chord = shortcut.Keys.Count > 0 ? shortcut.Keys[0] : null,
                Command = command,
                IsDisabled = disabled,
                IsChecked = isChecked,
                Action = action,
            };
        }
    }

    /// <summary>From the keyboard the menu opens at the selection mode's place, else at the program's
    /// cursor.</summary>
    public override Rect ContextMenuAnchor
    {
        get
        {
            var s = _snapshot;
            if (s.Rows == 0) return base.ContextMenuAnchor;
            var at = _marking?.Place ?? PositionOf(s.CursorColumn, s.CursorRow);
            long row = Math.Clamp(at.Line - s.LinesDropped - s.ViewportTop, 0, s.Rows - 1);
            var box = ScreenContentBox;
            return new Rect(box.X + at.Column * _cellWidth, box.Y + row * _cellHeight, _cellWidth, _cellHeight);
        }
    }
}
