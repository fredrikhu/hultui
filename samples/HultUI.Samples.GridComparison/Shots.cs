using HultUI.Headless;
using SkiaSharp;

namespace GridComparison;

/// <summary>
/// <c>--shots &lt;dir&gt;</c>: each scenario's grid on each target, drawn with pixels (a raster
/// session, not the recording the timed runs use) after one operation of the scenario, saved as
/// a PNG, with the rows on screen. The proof that a target shows what the scenario says (the
/// rows scrolled, the far columns there, the row inserted) before any of it is timed.
/// </summary>
static class Shots
{
    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var seen = new HashSet<string>();
        foreach (var s in Scenarios.Grid())
        {
            if (s.Spec.Columns.LayoutName == nameof(ColumnLayout.Auto)) continue;
            string name = s.Spec.Columns.LayoutName is { } layout ? $"{s.Name}-{layout}" : s.Name;
            if (!seen.Add(name)) continue;
            foreach (var (target, make) in new (string, Func<HeadlessSession, HultTarget>)[]
            {
                (Registry.TableView, static session => new TableViewTarget(session)),
                (Registry.VirtualList, static session => new VirtualListTarget(session)),
            })
            {
                using var session = Session();
                var t = make(session);
                Scenarios.Prepare(t, s.Spec);
                string did = OneOperation(t, s.Name);
                t.Frame();
                Save(t.Window!, Path.Combine(directory, $"{target}-{name}.png"));
                Console.WriteLine($"{target,-18} {name,-36} {did,-28} rows on screen {t.Checksum()}");
            }
        }

        foreach (var (target, make) in new (string, Func<HeadlessSession, HultTree>)[]
        {
            (Registry.TableView, static session => new TreeViewTarget(session)),
            (Registry.VirtualList, static session => new ListTreeTarget(session)),
        })
        {
            using var session = Session();
            var tree = make(session);
            tree.Show(expanded: true);
            Save(tree.Window, Path.Combine(directory, $"{target}-tree-expanded.png"));
            tree.Show(expanded: false);
            int shown = tree.ExpandCollapse(frames: true);
            Console.WriteLine($"{target,-18} {"tree",-36} {"expand, collapse",-28} rows when expanded {shown}");
        }
        return 0;
    }

    private static HeadlessSession Session()
    {
        var session = HeadlessSession.Create(64, 64, title: "shots");
        var app = session.Application;
        app.Theme = app.Theme.With(new HultUI.Core.Styling.TableTheme { HeaderHeight = Viewport.RowHeight });
        return session;
    }

    /// <summary>The scenario's operation, once, at a place where its effect shows.</summary>
    private static string OneOperation(HultTarget t, string scenario)
    {
        switch (scenario)
        {
            case "vertical_small_scrolls": t.SetOffset(0, 37); return "scrolled to y 37";
            case "vertical_row_scrolls": t.SetOffset(0, 240); t.InvalidateRows(); return "scrolled to y 240, told";
            case "vertical_jitter_scrolls": t.SetOffset(0, 100); return "scrolled to y 100";
            case "forced_stationary_vertical_layouts": t.InvalidateRows(); return "told";
            case "horizontal_small_scrolls": t.SetOffset(37, 0); return "scrolled to x 37";
            case "horizontal_column_scrolls": t.SetOffset(200, 0); return "scrolled to x 200";
            case "horizontal_far_column_scrolls": t.SetOffset(90_100, 0); return "scrolled to x 90,100";
            case "collection_insert_remove_burst": t.InsertRow(2, RowData.Inserted(7)); return "inserted at 2";
            case "collection_move_burst": t.MoveRow(2, 12); return "moved 2 to 12";
            case "detach_reattach": t.Detach(); t.Frame(); t.Attach(); return "detached, attached";
            case "sort_thousand_rows_with_frame": t.SortNext(); return "sorted descending";
            default: return "first frame";
        }
    }

    private static void Save(HeadlessWindow window, string path)
    {
        using var image = window.CapturePixels();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
