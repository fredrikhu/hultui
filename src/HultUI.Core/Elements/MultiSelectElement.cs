using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A dropdown with several choices: a field that shows what is chosen, and a list of check boxes that stays
/// open while they are ticked. It opens, moves and looks as a <see cref="DropdownElement"/> does
/// (<see cref="DropdownFieldElement"/>).
/// </summary>
/// <remarks>
/// <para><b>What it shows.</b> The chosen items by name, in the list's order, and "3 selected" where they do not
/// fit. <see cref="Summary"/> puts the app's words there: "All authors". A screen reader hears the names
/// either way.</para>
/// <para><b>Keyboard.</b> In the open list Space and Enter tick the item and leave it open, and Ctrl+A ticks all
/// or none. Escape and Alt+Up close it, and so does leaving the field. Each tick counts at once: there
/// is nothing to confirm, and closing takes nothing back.</para>
/// <para>For a few choices there is room for, a column of <see cref="CheckboxElement"/>s shows them all without a
/// press.</para>
/// </remarks>
public sealed class MultiSelectElement : DropdownFieldElement
{
    private int[] _selected = [];
    private string? _choice;   // the names, joined when asked for; null again when something changed
    private Func<IReadOnlyList<int>, string>? _summary;

    public static MultiSelectElement New(IReadOnlyList<string> items, IReadOnlyList<int>? selectedIndices = null,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var element = new MultiSelectElement { Items = items };
        if (selectedIndices is not null) element.SelectedIndices = selectedIndices;
        return element.WithOrigin(file, line);
    }

    /// <summary>Indices into <see cref="DropdownFieldElement.Items"/> of those chosen, ascending. Given in any
    /// order; one given twice counts once, and one past the items is left out. Setting it does not raise
    /// <see cref="OnSelectionChanged"/>.</summary>
    public IReadOnlyList<int> SelectedIndices
    {
        get => _selected;
        set
        {
            var next = Within(value ?? [], Items.Count);
            if (next.AsSpan().SequenceEqual(_selected)) return;
            _selected = next;
            SelectionChanged();
        }
    }

    /// <summary>The chosen items' texts, in the list's order.</summary>
    public IReadOnlyList<string> SelectedItems => Array.ConvertAll(_selected, i => Items[i]);

    /// <summary>Runs each time the user ticks an item or takes its tick away, with all that are chosen
    /// now. The list it is handed is not changed later.</summary>
    public Action<IReadOnlyList<int>>? OnSelectionChanged { get; set; }

    /// <summary>Fluent registration of <see cref="OnSelectionChanged"/>.</summary>
    public MultiSelectElement Changed(Action<IReadOnlyList<int>> handler)
    {
        OnSelectionChanged = handler;
        return this;
    }

    /// <summary>
    /// What the closed field shows for what is chosen, in place of the names: given the chosen indices, never
    /// none, for which <see cref="DropdownFieldElement.Placeholder"/> shows. Null, the default: the names, or how
    /// many there are where they do not fit.
    /// </summary>
    public Func<IReadOnlyList<int>, string>? Summary
    {
        get => _summary;
        set
        {
            if (_summary == value) return;
            _summary = value;
            MarkPaintDirty();
        }
    }

    private static int[] Within(IReadOnlyList<int> indices, int count)
    {
        var kept = new List<int>(indices.Count);
        bool ascending = true;
        for (int i = 0; i < indices.Count; i++)
        {
            int index = indices[i];
            if (index < 0 || index >= count) continue;
            ascending &= kept.Count == 0 || index > kept[^1];
            kept.Add(index);
        }
        return ascending ? [.. kept] : [.. kept.Distinct().Order()];
    }

    private bool IsChosen(int index) => Array.BinarySearch(_selected, index) >= 0;

    private void SelectionChanged()
    {
        _choice = null;
        ChoiceChanged();
        if (OpenList is not { } list) return;
        list.MarkPaintDirty();
        list.NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
    }

    /// <summary>What the user chose.</summary>
    private void Choose(IReadOnlyList<int> indices)
    {
        var before = _selected;
        SelectedIndices = indices;
        if (!ReferenceEquals(before, _selected)) OnSelectionChanged?.Invoke(_selected);
    }

    private void Toggle(int index) =>
        Choose(IsChosen(index) ? Array.FindAll(_selected, i => i != index) : [.. _selected, index]);

    // ──── The closed field ────

    internal override string? Choice => _selected.Length == 0 ? null : _choice ??= string.Join(", ", SelectedItems);

    private protected override string? ChoiceIn(float width, in ResolvedInheritedStyle style, IRenderContext ctx)
    {
        if (Choice is not { } names) return null;
        if (_summary is { } summary) return summary(_selected);
        // One that does not fit is cut short: its beginning says more than "1 selected".
        return _selected.Length == 1 || ctx.MeasureText(names, style).Width <= width
            ? names : HultUIStrings.Current.DropdownChosen(_selected.Length);
    }

    private protected override string? WidestChoice => HultUIStrings.Current.DropdownChosen(Items.Count);

    // ──── The list ────

    private protected override void OnItemsChanged(IReadOnlyList<string> was)
    {
        // A build makes its list of the same items again, and the one the user is ticking in stays open.
        if (Items.SequenceEqual(was)) return;
        _choice = null;
        SelectedIndices = _selected;
        ClosePopup();
    }

    private protected override ContextMenuElement MakeList(ContextMenuTheme theme, Theme? palette, out int current)
    {
        var rows = new ContextMenuItem[Items.Count];
        for (int i = 0; i < rows.Length; i++) rows[i] = new ContextMenuItem { Label = Items[i] };
        // The first tick, where there is one: what is chosen is what one comes to change.
        current = _selected.Length > 0 ? _selected[0] : -1;
        return new List(this, rows, theme, palette ?? Theme.Light);
    }

    private protected override bool OnListKey(ContextMenuElement list, KeyDownEvent evt)
    {
        long now = Environment.TickCount64;
        switch (evt.Key)
        {
            case KeyCode.Space when list.TypeAheadGoesOn(' ', now):
                list.HandleTypedKey(' ', alt: false, now);
                return true;
            case KeyCode.Space or KeyCode.Enter or KeyCode.NumpadEnter:
                list.ActivateSelected();
                return true;
            case KeyCode.Up when evt.Modifiers == KeyModifiers.Alt:
                ClosePopup();
                return true;
            case KeyCode.A when evt.Modifiers == KeyModifiers.Ctrl:
                Choose(_selected.Length == Items.Count ? [] : [.. Enumerable.Range(0, Items.Count)]);
                return true;
            default:
                return false;
        }
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not MultiSelectElement s || ReferenceEquals(s, this)) return;
        Summary = s._summary;
        OnSelectionChanged = s.OnSelectionChanged;
        SelectedIndices = s._selected;
    }

    /// <summary>
    /// The open list: a check box in every row, which choosing the row ticks. To a screen reader a list of
    /// which several items can be selected, the ticked ones being selected and the keyboard's its current one.
    /// </summary>
    private sealed class List : ContextMenuElement, IAccessibleItemSource
    {
        private readonly MultiSelectElement _field;
        private readonly CornerRadius _corners;
        private readonly Color _box, _checked, _mark;

        public List(MultiSelectElement field, IReadOnlyList<ContextMenuItem> items, ContextMenuTheme theme, Theme palette)
            : base(items, theme, static () => { }, palette, marked: true)
        {
            _field = field;
            var t = palette.Checkbox;
            _corners = t.CornerRadius;
            _box = t.BorderColor ?? palette.ControlBorder;
            _checked = t.CheckedBackground ?? palette.Primary;
            _mark = t.CheckMarkColor ?? palette.PrimaryText;
        }

        private protected override void Run(int index) => _field.Toggle(index);

        private protected override void DrawMark(IRenderContext ctx, int index, Rect area)
        {
            float side = Math.Min(area.Width, area.Height);
            var square = new Rect(area.X, area.Y + (area.Height - side) / 2, side, side);
            if (_field.IsChosen(index)) CheckboxElement.DrawChecked(ctx, square, _corners, _checked, _mark, 1.5f);
            else ctx.DrawRoundedRect(square, _corners, Color.Transparent, _box, new Thickness(1.5f));
        }

        // The rows are the items, one for one: there are no separators.
        bool IAccessibleItemSource.CanSelectMultiple => true;
        int IAccessibleItemSource.SelectedIndex => _field._selected is [var first, ..] ? first : -1;
        IReadOnlyList<int> IAccessibleItemSource.SelectedIndices => _field._selected;
        bool IAccessibleItemSource.IsItemSelected(int index) => _field.IsChosen(index);
        int IAccessibleItemSource.CurrentIndex => HoveredIndex;

        void IAccessibleItemSource.SelectOnly(int index)
        {
            if (index >= 0 && index < _field.Items.Count) _field.Choose([index]);
        }

        void IAccessibleItemSource.SetItemSelected(int index, bool selected)
        {
            if (index >= 0 && index < _field.Items.Count && _field.IsChosen(index) != selected) _field.Toggle(index);
        }
    }
}
