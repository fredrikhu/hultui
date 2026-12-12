using System.Globalization;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Styling;

namespace GridComparison;

/// <summary>
/// <c>--window</c>: the grid in a real window, the GPU renderer and the display's pacing, scrolled
/// every frame, for the end-to-end comparison (<c>realwindow/</c>). Each framework's app follows
/// the same contract, and the orchestrator measures them all from outside:
/// <code>--target table|list --width W --height H --columns C --rows R --step S --warmup M --frames N [--x X --y Y]</code>
/// After every presented frame the rows move down <c>S</c> px (back to the top at the end); after
/// <c>M</c> frames it prints <c>START &lt;unix ms&gt;</c>, after <c>N</c> more <c>END &lt;unix ms&gt; &lt;N&gt;</c>, and exits.
/// The application's defaults stand otherwise: its renderer, its frame pacing (the display's),
/// and no accessibility bridge (<c>HULTUI_A11Y=0</c>, set before anything starts).
/// </summary>
static class RealWindow
{
    public static int Run(string[] args)
    {
        string Arg(string name, string fallback)
        {
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : fallback;
        }
        int Int(string name, int fallback) => int.Parse(Arg(name, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

        string target = Arg("--target", "table");
        int width = Int("--width", Viewport.Width), height = Int("--height", Viewport.Height);
        int columns = Int("--columns", 12), rows = Int("--rows", 10_000);
        int step = Int("--step", 1), warmup = Int("--warmup", 600), frames = Int("--frames", 3000);
        if (target is not ("table" or "list"))
        {
            Console.Error.WriteLine("--target is table or list");
            return 2;
        }

        // Open without taking the keyboard from whatever has it (SDL reads the hint at window creation).
        Environment.SetEnvironmentVariable("SDL_WINDOW_ACTIVATE_WHEN_SHOWN", "0");

        var spec = new GridSpec(RowSet.Items, rows, ColumnSet.Virtualization(columns));
        var items = spec.Rows.Make(rows);
        Func<VirtualListElement<RowData>?> list;
        Component grid;
        if (target == "table")
        {
            var table = new TableViewTarget.Grid(spec, items);
            list = () => table.List.Current;
            grid = table;
        }
        else
        {
            var bare = new VirtualListTarget.Grid(spec, items, width);
            list = () => bare.List.Current;
            grid = bare;
        }

        using var app = new Application($"realwindow-hultui-{target}", width, height);
        app.Theme = app.Theme.With(new TableTheme { HeaderHeight = Viewport.RowHeight });
        var window = app.PrimaryWindow;
        // Placed before its first frame (a window is shown with it), so it opens on the monitor
        // it is measured on and never changes scale. Windows' placement is the outer rectangle in
        // physical pixels; the orchestrator sets the client rectangle exactly during the warm-up.
        if (args.Contains("--x") && args.Contains("--y"))
            window.Placement = new HultUI.Core.Platform.WindowPlacement(Int("--x", 0), Int("--y", 0), width, height, false);
        app.SetRoot(Flex.Column().FlexGrow(1)
            .FontFamily(Viewport.FontFamily).FontSize(Viewport.FontSize)
            .Children(grid.Mount()));

        // The end of the rows: the list's content less what one screen shows.
        float end = Math.Max(0, rows * Viewport.RowHeight - height);
        int frame = 0;
        float y = 0;
        void Presented()
        {
            frame++;
            if (frame == warmup) Console.WriteLine($"START {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
            if (frame == warmup + frames)
            {
                Console.WriteLine($"END {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {frames}");
                Console.Out.Flush();
                Environment.Exit(0);
            }
            if (list() is { } l)
            {
                y += step;
                if (y > end) y = 0;
                l.ScrollOffsetY = y;
            }
            window.RequestPostFrameCallback(Presented);
        }
        window.RequestPostFrameCallback(Presented);
        app.Run();
        return 0;
    }
}
