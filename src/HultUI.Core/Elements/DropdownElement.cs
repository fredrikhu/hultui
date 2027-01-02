using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A single-select dropdown: a focusable control showing the current choice, opening a
/// list in an overlay anchored beneath itself (<see cref="DropdownFieldElement"/> says how it
/// opens, moves and is sized). Enter or Space in the open list commits; Escape closes it
/// without changing the selection. For several choices at once, see <see cref="MultiSelectElement"/>.
/// </summary>
public class DropdownElement : DropdownFieldElement
{
    private const string CheckMark = "✓"; // ✓

    private int _selectedIndex = -1;

    /// <summary>Index into <see cref="DropdownFieldElement.Items"/>, or -1 for no selection (the control
    /// shows <see cref="DropdownFieldElement.Placeholder"/>). Setting it does not raise
    /// <see cref="OnSelectionChanged"/> — that is reserved for the user's choice.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = Math.Max(-1, Math.Min(value, Items.Count - 1));
            if (_selectedIndex == clamped) return;
            _selectedIndex = clamped;
            ChoiceChanged();
        }
    }

    /// <summary>The selected option's text, or null when nothing is selected.</summary>
    public string? SelectedItem =>
        _selectedIndex >= 0 && _selectedIndex < Items.Count ? Items[_selectedIndex] : null;

    internal override string? Choice => SelectedItem;

    /// <summary>Runs when the user commits a different option — not when
    /// <see cref="SelectedIndex"/> is set from code, and not when the same option is
    /// picked again.</summary>
    public Action<int>? OnSelectionChanged { get; set; }

    public static DropdownElement New(IReadOnlyList<string> items, int selectedIndex = -1,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var dd = new DropdownElement { Items = items };
        dd.SelectedIndex = selectedIndex;
        return (DropdownElement)dd.WithOrigin(file, line);
    }

    /// <summary>Fluent registration of <see cref="OnSelectionChanged"/>.</summary>
    public DropdownElement Changed(Action<int> handler)
    {
        OnSelectionChanged = handler;
        return this;
    }

    private protected override void OnItemsChanged(IReadOnlyList<string> was)
    {
        if (_selectedIndex >= Items.Count) SelectedIndex = Items.Count - 1;
        ClosePopup();
    }

    private protected override ContextMenuElement MakeList(ContextMenuTheme theme, Theme? palette, out int current)
    {
        var rows = new ContextMenuItem[Items.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            int index = i;
            rows[i] = new ContextMenuItem
            {
                Label = Items[i],
                Glyph = i == _selectedIndex ? CheckMark : null,
                Action = () => Commit(index),
            };
        }
        current = _selectedIndex;
        return new ContextMenuElement(rows, theme, ClosePopup, palette);
    }

    // The list has closed by now (ContextMenuElement.Run).
    private void Commit(int index)
    {
        if (index == _selectedIndex) return;
        SelectedIndex = index;
        OnSelectionChanged?.Invoke(index);
    }

    private protected override bool OnListKey(ContextMenuElement list, KeyDownEvent evt)
    {
        switch (evt.Key)
        {
            case KeyCode.Space when list.IsTypingAhead(Environment.TickCount64):
                // Part of the text typed ahead (an item named in two words), as in a menu.
                list.HandleTypedKey(' ', alt: false, Environment.TickCount64);
                return true;
            case KeyCode.Enter:
            case KeyCode.Space:
                // Commit the hovered row; with nothing hovered there is nothing to
                // commit, so the list just closes.
                if (!list.ActivateSelected())
                    ClosePopup();
                return true;
            default:
                return false;
        }
    }

    internal override void PatchFrom(Element source)
    {
        // Before the items, as ever: a list of them that closes the popup runs nothing of the last build's.
        if (source is DropdownElement next) OnSelectionChanged = next.OnSelectionChanged;
        base.PatchFrom(source);
        if (source is DropdownElement dd) SelectedIndex = dd._selectedIndex;
    }
}
