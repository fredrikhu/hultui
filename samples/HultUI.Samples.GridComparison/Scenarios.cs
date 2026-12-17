namespace GridComparison;

/// <summary>
/// A table of one target: a grid of rows and columns in a window of the viewport. The same
/// interface as FerroUI's comparison (<c>scenarios.rs</c>), so every scenario body below is a
/// line-for-line port and every target performs the same sequence of offsets and edits.
/// </summary>
interface IGridTarget
{
    /// <summary>Creates the grid of <paramref name="spec"/> in a window of the viewport and brings
    /// it to its first frame.</summary>
    void Create(GridSpec spec);

    /// <summary>Closes the window of the grid and drops it.</summary>
    void Destroy();

    /// <summary>Scrolls the rows to <paramref name="x"/>, <paramref name="y"/>, without a frame.</summary>
    void SetOffset(double x, double y);

    /// <summary>What <c>VerticalRowScrolls</c> and <c>ForcedStationaryVerticalLayouts</c> do before
    /// each layout: tell the rows they changed.</summary>
    void InvalidateRows();

    /// <summary>Brings the window up to date: one frame.</summary>
    void Frame();

    void InsertRow(int index, RowData row);
    void RemoveRow(int index);
    void MoveRow(int from, int to);

    /// <summary>Takes the grid out of its window (the window stays open).</summary>
    void Detach();

    /// <summary>Puts the grid back into its window.</summary>
    void Attach();

    /// <summary>Sorts the rows by the id, the other way from the last sort (the first is descending).</summary>
    void SortNext();

    /// <summary>A value read after an operation, which keeps the work observable: the rows on screen.</summary>
    int Checksum();
}

/// <summary>How a scenario uses its grid (as in FerroUI's comparison).</summary>
enum Lifetime
{
    /// <summary>The body creates and destroys the grid itself.</summary>
    PerInvocation,
    /// <summary>The iteration setup creates a new grid, and the body runs once an iteration.</summary>
    PerIteration,
    /// <summary>One grid for the whole benchmark; the body runs as many times as fill an iteration.</summary>
    Shared,
}

sealed record GridScenario(string Name, GridSpec Spec, int Operations, Lifetime Lifetime,
    Func<IGridTarget, GridSpec, int, int> Body);

static class Scenarios
{
    // The operation counts of VirtualizationBenchmarks, as FerroUI's comparison uses them.
    public const int VerticalScrollOperations = 10_000;
    public const int StationaryLayoutOperations = 25_000;
    public const int HorizontalScrollOperations = 6_000;
    public const int HorizontalColumnOperations = 1_000;
    public const int CollectionEditOperations = 1_500;
    public const int CollectionMoveOperations = 6_000;
    public const int DetachReattachOperations = 200;

    /// <summary>Creates the grid and moves it to its initial offset, outside the measurement.</summary>
    public static void Prepare(IGridTarget target, GridSpec spec)
    {
        target.Create(spec);
        if (spec.InitialX != 0 || spec.InitialY != 0)
        {
            target.SetOffset(spec.InitialX, spec.InitialY);
            target.Frame();
        }
    }

    public static int CreateAndLayout(IGridTarget t, GridSpec spec, int _)
    {
        Prepare(t, spec);
        int checksum = t.Checksum();
        t.Destroy();
        return checksum;
    }

    public static int VerticalSmallScrolls(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 1; i <= operations; i++)
        {
            t.SetOffset(0, i);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int VerticalRowScrolls(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 1; i <= operations; i++)
        {
            t.SetOffset(0, i * 24);
            t.InvalidateRows();
            t.Frame();
        }
        return t.Checksum();
    }

    public static int VerticalJitterScrolls(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.SetOffset(0, (i & 1) == 0 ? 100 : 0);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int StationaryFrames(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.InvalidateRows();
            t.Frame();
        }
        return t.Checksum();
    }

    public static int HorizontalSmallScrolls(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 1; i <= operations; i++)
        {
            t.SetOffset(i, 0);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int HorizontalColumnScrolls(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.SetOffset((i & 1) == 0 ? 100 : 200, 0);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int HorizontalFarColumnScrolls(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.SetOffset((i & 1) == 0 ? 90_100 : 90_000, 0);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int CollectionInsertRemoveBurst(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.InsertRow(2, RowData.Inserted(i));
            t.Frame();
            t.RemoveRow(2);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int CollectionMoveBurst(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.MoveRow(2, 12);
            t.Frame();
            t.MoveRow(12, 2);
            t.Frame();
        }
        return t.Checksum();
    }

    public static int DetachReattach(IGridTarget t, GridSpec _, int operations)
    {
        for (int i = 0; i < operations; i++)
        {
            t.Detach();
            t.Frame();
            t.Attach();
            t.Frame();
        }
        return t.Checksum();
    }

    public static int SortWithFrame(IGridTarget t, GridSpec _, int __)
    {
        t.SortNext();
        t.Frame();
        return t.Checksum();
    }

    /// <summary>Every grid scenario, in the order of FerroUI's table.</summary>
    public static List<GridScenario> Grid()
    {
        var list = new List<GridScenario>
        {
            new("create_and_layout_grid", new(RowSet.Items, 1_000, ColumnSet.Virtualization(12)), 1,
                Lifetime.PerInvocation, CreateAndLayout),
        };
        foreach (var layout in new[] { ColumnLayout.Fixed, ColumnLayout.Auto, ColumnLayout.Star })
            list.Add(new("create_and_first_layout", new(RowSet.PaddedItems, 1_000, ColumnSet.FirstLayout(layout)), 1,
                Lifetime.PerInvocation, CreateAndLayout));

        foreach (int rows in new[] { 10_000, 100_000 })
            list.Add(new("vertical_small_scrolls", new(RowSet.Items, rows, ColumnSet.Virtualization(12)),
                VerticalScrollOperations, Lifetime.PerIteration, VerticalSmallScrolls));
        foreach (int rows in new[] { 10_000, 100_000 })
            list.Add(new("vertical_row_scrolls", new(RowSet.Items, rows, ColumnSet.Virtualization(12)),
                VerticalScrollOperations, Lifetime.PerIteration, VerticalRowScrolls));
        foreach (int rows in new[] { 10_000, 100_000 })
            list.Add(new("vertical_jitter_scrolls", new(RowSet.Items, rows, ColumnSet.Virtualization(12)),
                VerticalScrollOperations, Lifetime.PerIteration, VerticalJitterScrolls));
        list.Add(new("forced_stationary_vertical_layouts", new(RowSet.Items, 10_000, ColumnSet.Virtualization(12)),
            StationaryLayoutOperations, Lifetime.PerIteration, StationaryFrames));

        list.Add(new("horizontal_small_scrolls", new(RowSet.Items, 1_000, ColumnSet.Virtualization(200)),
            HorizontalScrollOperations, Lifetime.PerIteration, HorizontalSmallScrolls));
        list.Add(new("horizontal_column_scrolls", new(RowSet.Items, 1_000, ColumnSet.Virtualization(200)),
            HorizontalColumnOperations, Lifetime.PerIteration, HorizontalColumnScrolls));
        list.Add(new("horizontal_far_column_scrolls",
            new(RowSet.Items, 1_000, ColumnSet.Virtualization(1_000), InitialX: 90_000),
            HorizontalColumnOperations, Lifetime.PerIteration, HorizontalFarColumnScrolls));

        list.Add(new("sort_thousand_rows_with_frame", new(RowSet.Descending, 1_000, ColumnSet.IdTitle), 1,
            Lifetime.Shared, SortWithFrame));

        foreach (int rows in new[] { 10_000, 100_000 })
            list.Add(new("collection_insert_remove_burst", new(RowSet.Items, rows, ColumnSet.Virtualization(12)),
                CollectionEditOperations, Lifetime.PerIteration, CollectionInsertRemoveBurst));
        foreach (int rows in new[] { 10_000, 100_000 })
            list.Add(new("collection_move_burst", new(RowSet.Items, rows, ColumnSet.Virtualization(12)),
                CollectionMoveOperations, Lifetime.PerIteration, CollectionMoveBurst));
        list.Add(new("detach_reattach", new(RowSet.Items, 10_000, ColumnSet.Virtualization(50)),
            DetachReattachOperations, Lifetime.PerIteration, DetachReattach));
        return list;
    }
}
