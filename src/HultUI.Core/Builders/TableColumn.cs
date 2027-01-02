using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI.Core.Builders;

/// <summary>Which way a <see cref="TableView{T}"/> is sorted.</summary>
public enum SortDirection : byte
{
    Ascending,
    Descending,
}

/// <summary>Who puts a <see cref="TableView{T}"/>'s rows in order.</summary>
public enum TableSortMode : byte
{
    /// <summary>The table, in <see cref="TableView{T}.Sort"/> (and so in <see cref="TableView{T}.Body"/>),
    /// by the columns' <see cref="TableColumn{T}.Compare"/>: one key, on the UI thread, remembered
    /// until the list or the sort changes. The default.</summary>
    Internal,
    /// <summary>The app, wherever and however it likes. The table never sorts: the header shows
    /// the keys the app sets with <see cref="TableView{T}.SetSortKeys"/> and reports a press as a
    /// <see cref="TableView{T}.SortRequested"/>, changing nothing itself.</summary>
    External,
}

/// <summary>One level of a sort: a column and which way.</summary>
/// <param name="ColumnId">The column's <see cref="TableColumn{T}.Id"/>.</param>
/// <param name="Direction">Which way.</param>
public readonly record struct TableSortKey(string ColumnId, SortDirection Direction);

/// <summary>A sort the user asked for from the header: the column pressed, the modifiers held,
/// and the keys the table would sort by itself (a press sorts by the column, again the other way;
/// Shift adds it as the next key, or turns it round where it already is one).</summary>
/// <param name="ColumnId">The column pressed.</param>
/// <param name="Modifiers">The modifiers held with the press.</param>
/// <param name="Suggested">The keys the table would sort by, first key first.</param>
public readonly record struct TableSortRequest(string ColumnId, KeyModifiers Modifiers,
    IReadOnlyList<TableSortKey> Suggested);

/// <summary>Where a column's cells and header sit across the column: numbers and sizes go to
/// the end, so their digits line up.</summary>
public enum ColumnAlign : byte
{
    Start,
    Center,
    End,
}

/// <summary>
/// One column of a <see cref="TableView{T}"/>: its header, what a cell shows, how wide it is,
/// and how it sorts. Immutable; the table holds what changes (widths, sort, hidden columns).
/// </summary>
public sealed class TableColumn<T>
{
    /// <summary>Names the column in remembered state (<see cref="TableState"/>), so it must not
    /// change between versions of the app — the header text may.</summary>
    public required string Id { get; init; }

    /// <summary>The header's text, and the column's name to assistive technology.</summary>
    public required string Header { get; init; }

    /// <summary>A plain cell: one line of text, cut with an ellipsis. Ignored when
    /// <see cref="Cell"/> is set.</summary>
    public Func<T, string>? Text { get; init; }

    /// <summary>A cell of any content — an icon and a name, a badge, a progress bar.</summary>
    public Func<T, Element>? Cell { get; init; }

    /// <summary>
    /// Writes what the user typed into the row, and makes the column's cells ones that are edited in place
    /// (<see cref="TableView{T}.BeginEdit"/>; a double click or F2, <see cref="TableView{T}.EditTrigger"/>).
    /// Runs once, when the edit ends and the text is another than it began with, after
    /// <see cref="Validate"/> had nothing against it; the table is built again after it. Rows that do not
    /// change are replaced in the app's list: <c>(row, text) =&gt; rows[rows.IndexOf(row)] = row with { Name = text }</c>.
    /// Null, the default, for a column that is only read. A cell that is a control already (a check box in a
    /// <see cref="Cell"/>) needs none.
    /// </summary>
    public Action<T, string>? SetText { get; init; }

    /// <summary>What the editor starts with, where that is not what the cell says: the bytes behind "1.5 MB".
    /// Null for <see cref="Text"/>.</summary>
    public Func<T, string>? EditText { get; init; }

    /// <summary>What is wrong with a text for this cell, in words for its user ("Enter a number."); null when
    /// it will do. Asked when the user leaves the cell with another text, and then after each change until it
    /// will. Until then the cell stays open with that under it.</summary>
    public Func<T, string, string?>? Validate { get; init; }

    /// <summary>Whether this row's cell can be edited; null for every row's. Asked off the UI thread too, as
    /// <see cref="Text"/> is, when a screen reader looks at the cell.</summary>
    public Func<T, bool>? CanEdit { get; init; }

    /// <summary>
    /// An editor of the app's own in place of a text field: a dropdown, a date picker, or the field set up
    /// (<see cref="TableCellEdit{T}.TextField"/>). Made once, when the edit starts, and the same element stays in
    /// the cell to its end; it writes <see cref="TableCellEdit{T}.Text"/>, and calls
    /// <see cref="TableCellEdit{T}.Commit"/> when a choice is the answer.
    /// </summary>
    public Func<TableCellEdit<T>, Element>? Editor { get; init; }

    /// <summary>The starting width, in layout units. A column with <see cref="Fill"/> set
    /// takes its share of what is left instead, and cannot be resized.</summary>
    public float Width { get; init; } = 120f;

    /// <summary>A share of the width the fixed columns leave, as a grid's fr unit: the name
    /// column of a file list, the subject of a commit list. Null for a fixed column.</summary>
    public float? Fill { get; init; }

    /// <summary>The least a resize may make it.</summary>
    public float MinWidth { get; init; } = 32f;

    /// <summary>The most a resize may make it.</summary>
    public float MaxWidth { get; init; } = 2000f;

    public ColumnAlign Align { get; init; } = ColumnAlign.Start;

    /// <summary>Orders two rows by this column, ascending; null makes the column unsortable.
    /// Ties keep the order the rows came in.</summary>
    public Comparison<T>? Compare { get; init; }

    /// <summary>The direction the first click on the header sorts in: ascending for names,
    /// descending for sizes and dates, where the large and the recent are what is wanted.</summary>
    public SortDirection FirstSort { get; init; } = SortDirection.Ascending;

    /// <summary>Whether the header offers to sort by it when the app sorts the rows
    /// (<see cref="TableSortMode.External"/>) and gives no <see cref="Compare"/>. Ignored by the
    /// table's own sort, which needs <see cref="Compare"/>.</summary>
    public bool CanSort { get; init; }

    /// <summary>Whether dragging the divider at its end resizes it. Always false for a
    /// <see cref="Fill"/> column, which takes what is left.</summary>
    public bool Resizable { get; init; } = true;

    /// <summary>Whether the user may hide it. The column that names the row should not.</summary>
    public bool CanHide { get; init; } = true;

    /// <summary>Whether the user may move it among the others, by dragging its header or from the header's
    /// menu. One that may not stays where it is, and the others do not move past it: a first column
    /// that names the row stays first. Frozen columns (<see cref="Frozen"/>) move among
    /// themselves.</summary>
    public bool CanMove { get; init; } = true;

    /// <summary>Starts hidden, until the user shows it.</summary>
    public bool HiddenByDefault { get; init; }

    /// <summary>
    /// Whether it stays at the table's start while the other columns scroll sideways under it: a
    /// file list's name, a ledger's date. It moves in a table that scrolls sideways
    /// (<see cref="TableView{T}.List"/> narrower than its columns), in the header and in every row.
    /// Frozen columns come first, before any that is not, and have a fixed width (no
    /// <see cref="Fill"/>); the table refuses others. Their cells take
    /// <see cref="Styling.TableTheme.FrozenBackground"/>, and the last one ends in a rule.
    /// </summary>
    public bool Frozen { get; init; }

    /// <summary>Whether the table's own sort can sort by it (it has a <see cref="Compare"/>). See
    /// <see cref="TableView{T}.CanSortBy"/> for whether the header sorts by it.</summary>
    public bool IsSortable => Compare is not null;
    public bool IsFill => Fill is not null;
}

/// <summary>
/// What a <see cref="TableView{T}"/> remembers between runs: the sort, the widths the user
/// dragged, the columns they hid, the order they put them in. Plain data, for a settings file.
/// </summary>
public sealed record TableState
{
    public string? SortColumn { get; init; }
    public SortDirection SortDirection { get; init; }
    public Dictionary<string, float> Widths { get; init; } = [];
    public List<string> Hidden { get; init; } = [];
    /// <summary>Hidden-by-default columns the user chose to show.</summary>
    public List<string> Shown { get; init; } = [];
    /// <summary>Every column, hidden ones too, in the order the user put them in; empty while that is the
    /// app's own.</summary>
    public List<string> Order { get; init; } = [];
}
