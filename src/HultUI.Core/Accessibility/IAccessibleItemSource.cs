using System.Linq;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Accessibility;

/// <summary>Which item property an <see cref="AccessibleItemQuery"/> matches on.</summary>
public enum AccessibleItemProperty
{
    /// <summary>Match any item (used to enumerate from a starting point).</summary>
    Any,
    /// <summary>Match an item whose accessible label equals <see cref="AccessibleItemQuery.Name"/>.</summary>
    Name,
    /// <summary>Match a selected item.</summary>
    Selected,
}

/// <summary>
/// A property-based item lookup, passed to <see cref="IAccessibleItemSource.FindItem"/>.
/// The platform-neutral form of UIA's <c>ItemContainer.FindItemByProperty</c>, so a
/// source backed by an index can answer without a linear scan.
/// </summary>
public readonly record struct AccessibleItemQuery(AccessibleItemProperty Property, string? Name = null);

/// <summary>
/// Implemented by virtualized containers (e.g. <c>VirtualListElement</c>) so the
/// accessibility layer can expose <em>every</em> item — not just the on-screen
/// rows the container materializes — without forcing it to realize elements.
/// </summary>
/// <remarks>
/// Items are accessed lazily by index. Today the tree builder reads all of them
/// to emit one <see cref="AccessibilityRole.ListItem"/> node per item (a
/// <see cref="AccessibilityRole.MenuItem"/> when the container's role is
/// <see cref="AccessibilityRole.Menu"/>, a <see cref="AccessibilityRole.Row"/> when it is
/// <see cref="AccessibilityRole.Table"/>); the same
/// index-based contract lets a future on-demand provider serve items without
/// materializing them all, so this scales toward very large lists.
/// </remarks>
public interface IAccessibleItemSource
{
    /// <summary>Total number of items — the virtual count, not the realized count.</summary>
    int ItemCount { get; }

    /// <summary>
    /// Whether each item should be published as one <see cref="AccessibilityRole.ListItem"/>
    /// node named by <see cref="GetItemLabel"/>. True for an ordinary list, where a row is
    /// one thing with one name and one action.
    ///
    /// <para>False when a row is <i>composite</i> — a grid row holding several cards, each
    /// its own button. Publishing one node per row would then hide every control inside it
    /// from assistive tech and from automation, so the builder walks the realized rows
    /// instead and the container's own children answer for themselves. The cost is that
    /// off-screen items are not in the tree: a container that turns this off is saying its
    /// rows are made of real controls, and unrealized controls cannot be offered.</para>
    /// </summary>
    bool PublishesItemNodes => true;

    /// <summary>
    /// The item whose realized row is <paramref name="row"/>, a child of this container, or -1 when
    /// it is no item's. For the row that holds the keyboard focus, which is read through its
    /// elements under its item's node: a container with no rows of elements has none to find.
    /// </summary>
    internal int ItemOfRow(Element row) => -1;

    /// <summary>The item whose realized row's element is <paramref name="row"/>, or -1, as
    /// <see cref="ItemOfRow(Element)"/> finds it: for the tree's node of a row, which has its id.</summary>
    internal int ItemOfRowId(ElementId row) => -1;

    /// <summary>
    /// The realized row of item <paramref name="index"/>, a child of this container, or null when it has
    /// none now. For a container whose rows are read as they are (<see cref="PublishesItemNodes"/> false):
    /// the row of its <see cref="CurrentIndex"/> is what a reader's focus is on while the container holds
    /// the keyboard focus. A lookup, made only by the tree's walks and the frame that tells a cursor move.
    /// </summary>
    internal Element? RowOfItem(int index) => null;

    /// <summary>Fixed height of each item in layout units, used to compute item positions.</summary>
    float ItemHeight { get; }

    /// <summary>
    /// Where item <paramref name="index"/> sits inside the container's content box, for a
    /// container whose items are not all the same height — a menu with separators, a list
    /// with per-row heights. Null (the default) means the items stack at
    /// <see cref="ItemHeight"/>, which is what a uniform list wants and what the bounds
    /// are computed from when this returns nothing.
    /// </summary>
    (float Top, float Height)? ItemBounds(int index) => null;

    /// <summary>
    /// Where item <paramref name="index"/> sits in the container's content space, both axes: for
    /// a container that lays its items out in columns as well as rows. Wins over
    /// <see cref="ItemBounds"/>; null (the default) falls back to it. Must be cheap, and must not
    /// realize the item: it may be asked for every item, and off the UI thread.
    /// </summary>
    Rect? ItemRect(int index) => null;

    /// <summary>The band at the top of the viewport that the items scroll under, such as a list's
    /// header (<see cref="VirtualListElement{T}.Header"/>): an item wholly in it is out of view.
    /// Item positions (<see cref="ItemBounds"/>, <see cref="ItemRect"/>) already start below it.</summary>
    internal float ItemsCoveredAtTop => 0f;

    /// <summary>
    /// Whether the item at <paramref name="index"/> is a choice that is on or off, or
    /// <c>null</c> (the default) when the item has no such state. A menu of choices
    /// answers here rather than marking the chosen one inside its label, where the mark
    /// would be read out as punctuation.
    /// </summary>
    bool? ItemIsToggled(int index) => null;

    /// <summary>
    /// Whether the item at <paramref name="index"/> can be used now: false for one shown dimmed
    /// that does nothing when activated, as a menu's entry with nothing to act on. True (the
    /// default) for a source whose items have no such state. What UIA's IsEnabled and AT-SPI's
    /// enabled and sensitive states report for the item, so a reader says "unavailable" or "dimmed".
    /// </summary>
    bool ItemIsEnabled(int index) => true;

    /// <summary>
    /// Whether the item at <paramref name="index"/> opens something that is open now (a menu
    /// item's submenu), or <c>null</c> (the default) when the item opens nothing. What UIA's
    /// ExpandCollapse pattern reports for the item.
    /// </summary>
    bool? ItemIsExpanded(int index) => null;

    /// <summary>
    /// Opens or closes what the item at <paramref name="index"/> opens (UIA
    /// <c>ExpandCollapse.Expand</c>/<c>Collapse</c>), the way the keyboard or the pointer would.
    /// The default expands by activating the item and cannot collapse.
    /// </summary>
    void SetItemExpanded(int index, bool expanded)
    {
        if (expanded) ActivateItem(index);
    }

    /// <summary>
    /// Index of the currently selected item, or -1 if none. Exposed so assistive
    /// tech can report and move to the selection (UIA SelectionItem). Single-select.
    /// </summary>
    int SelectedIndex { get; }

    /// <summary>
    /// Index of the item the keyboard is on, or -1 for none: while the container holds the keyboard
    /// focus, the item a reader is told has it (UIA's focus event and HasKeyboardFocus, AT-SPI's
    /// focused state), as a WPF list box's item has the keyboard focus. The default is
    /// <see cref="SelectedIndex"/>: a single-select list's selection, a menu's highlighted entry. A
    /// multi-select source answers its cursor, which may be on an item that is not selected.
    /// </summary>
    int CurrentIndex => SelectedIndex;

    /// <summary>
    /// Whether the container's current item (<see cref="CurrentIndex"/>) is what a reader is told has
    /// the focus while the nearest focusable element above the container holds it: a pane that takes
    /// the keys and walks a list inside it (Vesper Commander's pane and its file list). False (the
    /// default): only a focus on the container itself is read as on its current item.
    /// </summary>
    internal bool TakesAncestorFocus => false;

    /// <summary>
    /// Accessible label for the item at <paramref name="index"/>, or <c>null</c>.
    /// Must be cheap: read from item data, never materialize the item's template
    /// element (that would defeat virtualization).
    /// </summary>
    string? GetItemLabel(int index);

    /// <summary>
    /// The label <see cref="GetItemLabel"/> gives item <paramref name="index"/>, read on the UI thread
    /// without keeping it: a kept one when there is one, else made for the call. For the UI
    /// Automation bridge's read of the reader's focus at the end of each accessibility phase that
    /// applied something, an item served on demand whose rename no diff tells. A list that keeps its
    /// labels (<see cref="Elements.VirtualListElement{T}"/> on item rows) sizes what it keeps to the
    /// items' number at the first label kept: an array as long as the list, 24 KB for Junction's
    /// History of 1,000 commits, made again with every new list, for a list served on demand that
    /// no walk asks the labels of. By default <see cref="GetItemLabel"/>.
    /// </summary>
    internal string? PeekItemLabel(int index) => GetItemLabel(index);

    /// <summary>
    /// What the item at <paramref name="index"/> says in a table's column, by the column's place among those
    /// shown (<see cref="AccessibleSemantics.Columns"/>); null for nothing, or for a container that is no
    /// table. Asked when a reader asks for the cell, off the UI thread too.
    /// </summary>
    internal string? GetCellText(int index, int column) => null;

    /// <summary>Whether the item's cell in a table's column, by the column's place, can be edited in place
    /// (<see cref="AccessibleColumns{T}.CanEdit"/>). Asked when a reader asks for the cell, off the UI thread too.</summary>
    internal bool CellIsEditable(int index, int column) => false;

    /// <summary>Begins editing the item's cell in the table's column whose own number is
    /// <paramref name="key"/> (<see cref="AccessibleColumns.KeyOf"/>); nothing for one that cannot be.</summary>
    internal void EditCell(int index, int key) { }

    /// <summary>
    /// Performs the item's primary action (as a click would) when assistive tech
    /// invokes it — the container routes this to the item at <paramref name="index"/>,
    /// so even off-screen, unrealized items can be activated. A no-op if the
    /// container has no activation wired.
    /// </summary>
    void ActivateItem(int index);

    // ── Selection (single-select by default; a multi-select source overrides) ──

    /// <summary>Whether more than one item can be selected at once. Default: false.</summary>
    bool CanSelectMultiple => false;

    /// <summary>
    /// Indices of all selected items, ascending. The default derives from
    /// <see cref="SelectedIndex"/> (0 or 1 items), so single-select sources need
    /// not implement it.
    /// </summary>
    IReadOnlyList<int> SelectedIndices =>
        SelectedIndex >= 0 ? new[] { SelectedIndex } : [];

    /// <summary>Whether the item at <paramref name="index"/> is selected.</summary>
    bool IsItemSelected(int index) =>
        CanSelectMultiple ? SelectedIndices.Contains(index) : index == SelectedIndex;

    /// <summary>
    /// Makes <paramref name="index"/> the sole selection (UIA <c>SelectionItem.Select</c>).
    /// The default routes to <see cref="ActivateItem"/> — single-select lists set
    /// their selection through activation; multi-select sources override to replace
    /// the selection set.
    /// </summary>
    void SelectOnly(int index) => ActivateItem(index);

    /// <summary>
    /// Adds or removes <paramref name="index"/> from the selection (UIA
    /// <c>SelectionItem.AddToSelection</c>/<c>RemoveFromSelection</c>). No-op by
    /// default; only meaningful for multi-select sources.
    /// </summary>
    void SetItemSelected(int index, bool selected) { }

    /// <summary>
    /// Finds the first item after <paramref name="startAfter"/> (exclusive; pass
    /// -1 to search from the start) matching <paramref name="query"/>, or -1 if
    /// none. The default scans linearly; a source backed by an index can override
    /// to answer in better than O(n) — the point of UIA's ItemContainer pattern.
    /// </summary>
    int FindItem(int startAfter, AccessibleItemQuery query)
    {
        for (int i = System.Math.Max(startAfter + 1, 0); i < ItemCount; i++)
        {
            bool match = query.Property switch
            {
                AccessibleItemProperty.Any => true,
                AccessibleItemProperty.Name => query.Name is not null && GetItemLabel(i) == query.Name,
                AccessibleItemProperty.Selected => IsItemSelected(i),
                _ => false,
            };
            if (match) return i;
        }
        return -1;
    }
}
