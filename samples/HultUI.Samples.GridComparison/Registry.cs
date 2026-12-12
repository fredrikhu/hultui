using HultUI.Headless;

namespace GridComparison;

/// <summary>Every benchmark: each grid scenario on both HultUI targets, the trees, and the
/// source-only scenarios on the models.</summary>
static class Registry
{
    /// <summary>The column of HultUI's <c>TableView</c> (and <c>TreeView</c>, and the models).</summary>
    public const string TableView = "HultUiTableView";
    /// <summary>The column of the least table, a bare <c>VirtualList</c>.</summary>
    public const string VirtualList = "HultUiVirtualList";

    public static List<Benchmark> All()
    {
        var list = new List<Benchmark>();
        foreach (var s in Scenarios.Grid())
        {
            // Neither table has an automatic width (gpui-component's DataTable and the
            // uniform_list table have none either): n/a.
            if (s.Spec.Columns.LayoutName == nameof(ColumnLayout.Auto)) continue;
            list.Add(Grid(TableView, s, static session => new TableViewTarget(session)));
            list.Add(Grid(VirtualList, s, static session => new VirtualListTarget(session)));
        }

        const string tree = "Rows=1000, Columns=2, Text=Platform";
        list.Add(new(TableView, "sort_thousand_rows", tree, 1, false, static (_, _) =>
        {
            var sort = new Models.Sort();
            return new Instance(null, sort.Next);
        }));
        list.Add(new(TableView, "expand_collapse_thousand_rows", tree, 1, false, static (_, _) =>
        {
            var model = new Models.Tree();
            return new Instance(null, model.ExpandCollapse);
        }));
        list.Add(new(TableView, "expand_collapse_thousand_rows_with_frames", tree, 1, false, static (session, _) =>
        {
            var target = new TreeViewTarget(session);
            return new Instance(null, () => target.ExpandCollapse(frames: true));
        }));
        list.Add(new(VirtualList, "expand_collapse_thousand_rows_with_frames", tree, 1, false, static (session, _) =>
        {
            var target = new ListTreeTarget(session);
            return new Instance(null, () => target.ExpandCollapse(frames: true));
        }));
        return list;
    }

    private static Benchmark Grid(string target, GridScenario s, Func<HeadlessSession, HultTarget> make) =>
        new(target, s.Name, s.Spec.Parameters, s.Operations, s.Lifetime == Lifetime.PerIteration, (session, operations) =>
        {
            var t = make(session);
            switch (s.Lifetime)
            {
                case Lifetime.PerInvocation:
                    return new Instance(null, () => s.Body(t, s.Spec, operations));
                case Lifetime.PerIteration:
                    bool created = false;
                    return new Instance(() =>
                    {
                        if (created) t.Destroy();
                        Scenarios.Prepare(t, s.Spec);
                        created = true;
                    }, () => s.Body(t, s.Spec, operations));
                default:
                    Scenarios.Prepare(t, s.Spec);
                    return new Instance(null, () => s.Body(t, s.Spec, operations));
            }
        });
}
