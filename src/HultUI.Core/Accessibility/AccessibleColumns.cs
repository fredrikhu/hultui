using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Accessibility;

/// <summary>
/// The columns of a table's rows, for assistive technology: what makes a list whose items stand for its
/// rows a <see cref="AccessibilityRole.Table"/> of <see cref="AccessibilityRole.Row"/>s, whose cells a
/// reader finds. On the list's <see cref="AccessibleSemantics"/>, and so on its node.
/// </summary>
/// <remarks>
/// <para>A row's cells are in no tree. A bridge makes one when a reader asks for it, from the row's item and
/// the column, so a table costs a tree what a list costs, whatever its columns: with a node for every cell
/// 200 rows of six columns were 1,200 nodes more to build and to compare on every change.
/// Only the row that holds the keyboard focus has nodes for its cells, since what holds the focus is in one
/// (<see cref="AccessibilityTreeBuilder.BuildOpenRow"/>).</para>
/// <para>One object for as long as the same columns are shown in the same order, so another one is a change
/// (<see cref="AccessibilityProperties.Columns"/>). A bridge reads it on its own threads. What it gives of
/// the columns never changes, but for their widths, which the UI thread writes in place: a column's
/// resize is no change of the tree.</para>
/// </remarks>
internal abstract class AccessibleColumns
{
    private AccessibleSemantics? _semantics;

    /// <summary>How many columns the table shows.</summary>
    public abstract int Count { get; }

    /// <summary>The header's words of a shown column, without its sort.</summary>
    public abstract string HeaderOf(int column);

    /// <summary>A shown column's own number, which it keeps as others are shown and hidden: what the id of
    /// a cell is made with.</summary>
    public abstract int KeyOf(int column);

    /// <summary>The node of a shown column's header cell, now; the default when none is shown.</summary>
    public abstract ElementId HeaderCellOf(int column);

    /// <summary>Whether the column stays at the table's start as the others scroll sideways under
    /// it.</summary>
    public abstract bool IsFrozen(int column);

    /// <summary>How wide a shown column is in a row <paramref name="rowWidth"/> wide, and how far from the
    /// row's start.</summary>
    public abstract (float Left, float Width) SpanOf(int column, float rowWidth);

    /// <summary>Where the column whose number is <paramref name="key"/> is among those shown, or -1.</summary>
    public int IndexOf(int key)
    {
        for (int i = 0; i < Count; i++)
            if (KeyOf(i) == key) return i;
        return -1;
    }

    /// <summary>The semantics of a list that says nothing else of itself.</summary>
    public AccessibleSemantics Semantics => _semantics ??= new() { Columns = this };

    /// <summary>
    /// Where a cell of the row at <paramref name="row"/> is, both on screen, and whether it is out of view
    /// sideways, by itself: scrolled out, or under the frozen columns.
    /// </summary>
    /// <param name="viewport">The table's viewport, on screen.</param>
    /// <param name="scrolled">How far the table is scrolled sideways.</param>
    public (Rect Box, bool Offscreen) Place(int column, Rect row, Rect viewport, float scrolled)
    {
        var (left, width) = SpanOf(column, row.Width);
        bool frozen = IsFrozen(column);
        if (frozen) left += Math.Max(0f, scrolled);
        var box = new Rect(row.X + left, row.Y, width, row.Height);
        float from = viewport.X;
        if (!frozen)
            for (int i = 0; i < Count && IsFrozen(i); i++) from += SpanOf(i, row.Width).Width;
        return (box, box.Right <= from || box.X >= viewport.Right);
    }

    /// <summary>The column of the row at <paramref name="row"/> that is drawn at <paramref name="x"/>, both
    /// on screen: a frozen one over what scrolls under it. -1 for none.</summary>
    public int ColumnAt(float x, Rect row, Rect viewport, float scrolled)
    {
        for (int i = 0; i < Count; i++)
        {
            var (box, _) = Place(i, row, viewport, scrolled);
            if (x >= box.X && x < box.Right) return i;
        }
        return -1;
    }

    /// <summary>How far the table is to be scrolled sideways for a column to be in view, clear of the frozen
    /// ones: as far as it is when it is there already.</summary>
    /// <param name="rowWidth">How wide a row is.</param>
    /// <param name="viewWidth">How much of it the table shows.</param>
    /// <param name="scrolled">How far the table is scrolled now.</param>
    public float RevealOffset(int column, float rowWidth, float viewWidth, float scrolled)
    {
        if (IsFrozen(column)) return scrolled;
        var (left, width) = SpanOf(column, rowWidth);
        float covered = 0f;
        for (int i = 0; i < Count && IsFrozen(i); i++) covered += SpanOf(i, rowWidth).Width;
        // Its start wins in a table too narrow for all of it.
        return Math.Min(Math.Max(scrolled, left + width - viewWidth), left - covered);
    }

    // One for each place among the columns, for the cells of every row of every table.
    private static AccessibleSemantics[] s_cells = [];

    /// <summary>What the cell of a row's <paramref name="column"/>th column says of itself
    /// (<see cref="AccessibleSemantics.Column"/>): one object for the cells of every row.</summary>
    public static AccessibleSemantics CellAt(int column)
    {
        var cells = s_cells;
        if (column < cells.Length) return cells[column];
        var more = new AccessibleSemantics[Math.Max(column + 1, Math.Max(8, cells.Length * 2))];
        for (int i = 0; i < more.Length; i++) more[i] = i < cells.Length ? cells[i] : new() { Column = i + 1 };
        s_cells = more;
        return more[column];
    }
}

/// <summary>The columns of a table whose rows are items of <typeparamref name="T"/>.</summary>
internal abstract class AccessibleColumns<T> : AccessibleColumns
{
    /// <summary>What a row's cell says in a shown column, from the item; null for a column that gives its
    /// cells no text.</summary>
    public abstract string? TextOf(T item, int column);

    /// <summary>Whether a row's cell in a shown column can be edited in place, as the item is now. Asked on a
    /// bridge's thread.</summary>
    public virtual bool CanEdit(T item, int column) => false;

    /// <summary>Begins that, as the user does from the keyboard: the editor takes the focus. On the UI
    /// thread.</summary>
    public virtual void Edit(T item, int column) { }
}
