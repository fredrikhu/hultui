using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// What the window's touch selection needs of a text control (docs/design/SOFT-KEYBOARD.md §4):
/// where the selection's ends are, a word chosen by a long press, the ends moved by their handles,
/// and the edit items for the bar. <see cref="TextInputElement"/>, <see cref="TextAreaElement"/>
/// and <see cref="RichTextEditorElement"/> implement it; the window draws the handles and the bar
/// once for the three. Points and boxes are in the space the control is laid out in
/// (<c>Layout.Absolute*</c>); the window maps a finger there through the control's
/// <see cref="Element.WindowBorderBox"/>, so scrolled pages and overlays are taken out.
/// </summary>
internal interface ITouchTextEditing
{
    /// <summary>Whether text is selected, so the window shows two handles rather than one.</summary>
    bool HasTouchSelection { get; }

    /// <summary>The caret's box at the selection's start and at its end, as the control lays them
    /// out (the control's own scroll applied, its ancestors' not); both are the caret's when
    /// nothing is selected. Null while the control cannot measure, before its first frame.</summary>
    (Rect Start, Rect End)? TouchCaretBoxes();

    /// <summary>Where a menu opened from the keyboard goes in a text control: against its caret, or what is
    /// selected, as far as the control shows it. In window coordinates (<see cref="Element.ContextMenuAnchor"/>).</summary>
    static Rect MenuAnchor<T>(T control) where T : Element, ITouchTextEditing
    {
        var box = control.WindowBorderBox;
        if (control.TouchCaretBoxes() is not var (start, end)) return box;
        var laidOut = control.Layout.AbsoluteBorderBox;
        // The side a line starts on, which the menu goes on from.
        float x = Math.Clamp((control.IsRightToLeft ? Math.Max(start.Right, end.Right) : Math.Min(start.X, end.X)) - laidOut.X + box.X, box.X, box.Right);
        float top = Math.Clamp(start.Y - laidOut.Y + box.Y, box.Y, box.Bottom);
        float bottom = Math.Clamp(end.Bottom - laidOut.Y + box.Y, box.Y, box.Bottom);
        return new Rect(x, top, 0, bottom - top);
    }

    /// <summary>Selects the word at <paramref name="position"/>: a long press. Past the text's end
    /// the caret goes there and nothing is selected.</summary>
    void TouchSelectWordAt(Point position);

    /// <summary>The finger that selected a word by its long press moved on, still down: the
    /// selection grows from that word, a whole word at a time, to the word at
    /// <paramref name="position"/>, either way, as Android's does.</summary>
    void TouchExtendSelectionTo(Point position);

    /// <summary>A handle's drag begins: <paramref name="movesEnd"/> says which end of the selection
    /// moves, and the other stays. With nothing selected the caret moves alone.</summary>
    void TouchBeginHandleDrag(bool movesEnd);

    /// <summary>The caret alone follows a finger from here (a sideways drag on the focused field, or
    /// a long press past its text), through <see cref="TouchDragHandleTo"/>: a selection gives way
    /// to the caret at its moving end. A finger's press leaves the selection as it is, as it may be
    /// a scroll starting (docs/design/SOFT-KEYBOARD.md §15), so the drag drops it.</summary>
    void TouchBeginCaretDrag();

    /// <summary>The moving end, or the caret, to the text at <paramref name="position"/>. An end
    /// never reaches the one that stays: the selection never collapses under a handle.</summary>
    void TouchDragHandleTo(Point position);

    /// <summary>The handle was let go.</summary>
    void TouchEndHandleDrag();

    /// <summary>The control's context menu, whose Cut, Copy, Paste and Select All the edit bar
    /// shows (<see cref="TouchEdit.BarItems"/>), and the rest behind its "more" item.</summary>
    IReadOnlyList<ContextMenuItem> TouchEditItems();
}

/// <summary>The edit bar's share of a text control's context menu.</summary>
internal static class TouchEdit
{
    /// <summary>The menu's enabled clipboard items, in the menu's order.</summary>
    public static List<ContextMenuItem> BarItems(IReadOnlyList<ContextMenuItem> menu)
    {
        var items = new List<ContextMenuItem>();
        foreach (var item in menu)
            if (IsBarItem(item) && !item.IsDisabled && item.Action is not null) items.Add(item);
        return items;
    }

    /// <summary>Whether the menu holds something enabled beyond the editing commands (a link's items, a
    /// table's), which the bar's "more" item opens the menu for.</summary>
    public static bool HasMore(IReadOnlyList<ContextMenuItem> menu)
    {
        foreach (var item in menu)
            if (!item.IsSeparator && !item.IsDisabled && item.Command is null) return true;
        return false;
    }

    /// <summary>What a phone's edit bar offers. Undo and Redo, a link's items and a table's stay in the menu.</summary>
    private static bool IsBarItem(ContextMenuItem item) =>
        item.Command is EditCommand.Cut or EditCommand.Copy or EditCommand.Paste or EditCommand.SelectAll;
}
