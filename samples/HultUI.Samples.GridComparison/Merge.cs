using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GridComparison;

/// <summary>
/// Joins the table FerroUI's comparison prints (<c>cargo test … run_comparison</c>, saved to a
/// file) with this sample's <c>--json</c> capture into one table, a row per scenario and
/// parameters. FerroUI's columns take its <c>Text=Platform</c> rows (the fonts of the system,
/// as HultUI's); GPUI's take whichever text its row has — on Windows only <c>Text=Synthetic</c>,
/// the no-op text system of GPUI's test platform, which shapes nothing.
/// </summary>
static class Merge
{
    private sealed record Rust(double? Layout, double? Render, double? Component, double? UniformList);

    /// <param name="ferrouiWithText">Optional: a second FerroUI run with the text cells given the
    /// TreeDataGrid theme's template (<c>FERROUI_TEXT_CELL_TEMPLATE=1</c>, see the README). The crate's
    /// grid has none, so its cells draw no text; with this file the ratios use the run with text, and
    /// the run as published stays as a column beside it.</param>
    public static int Run(string ferrouiTable, string hultuiJson, string? outPath, string? ferrouiWithText = null)
    {
        var order = new List<(string, string)>();
        var rust = Parse(ferrouiTable, order);
        var withText = ferrouiWithText is null ? null : Parse(ferrouiWithText, order);

        var hultui = JsonSerializer.Deserialize(File.ReadAllText(hultuiJson), MeasurementJson.Default.ListMeasurement) ?? [];
        var hult = new Dictionary<(string, string), (double? Table, double? List)>();
        foreach (var m in hultui)
        {
            var (key, _) = Key(m.Scenario, m.Parameters);
            if (!order.Contains(key)) order.Add(key);
            hult.TryGetValue(key, out var h);
            hult[key] = m.Target == Registry.TableView ? (m.MeanNs, h.List) : (h.Table, m.MeanNs);
        }

        var header = new List<string> { "Scenario", "Parameters" };
        header.Add(withText is null ? "FerroUI TDG layout+render (Platform)" : "FerroUI as published (cells draw no text)");
        if (withText is not null) header.Add("FerroUI with cell text");
        header.AddRange(["gpui-component (Synthetic)", "gpui uniform_list (Synthetic)",
            "HultUI TableView (Platform)", "HultUI VirtualList (Platform)",
            "FerroUI / TableView", "FerroUI / VirtualList", "gpui-component / TableView", "uniform_list / VirtualList"]);
        var lines = new List<string[]>();
        foreach (var key in order)
        {
            rust.TryGetValue(key, out var r);
            hult.TryGetValue(key, out var h);
            double? published = Ferro(r);
            double? text = null;
            if (withText is not null && withText.TryGetValue(key, out var t)) text = Ferro(t);
            // The ratios to FerroUI use the run with text where there is one.
            double? ferro = withText is null ? published : text;
            double? component = r.Synthetic?.Component ?? r.Platform?.Component;
            double? uniform = r.Synthetic?.UniformList ?? r.Platform?.UniformList;
            var line = new List<string> { key.Item1, key.Item2, Cell(published) };
            if (withText is not null) line.Add(Cell(text));
            line.AddRange([Cell(component), Cell(uniform), Cell(h.Table), Cell(h.List),
                Ratio(ferro, h.Table), Ratio(ferro, h.List), Ratio(component, h.Table), Ratio(uniform, h.List)]);
            lines.Add([.. line]);
        }

        var table = Format([.. header], lines);
        Console.Write(table);
        if (outPath is not null) File.WriteAllText(outPath, table);
        return 0;
    }

    /// <summary>
    /// <c>--merge-web &lt;hultui.json&gt; &lt;web.json&gt;</c>: HultUI's targets against the web grids in Edge
    /// (<c>--browser</c>), a row per scenario and parameters. The web's time is the work of the page
    /// and of the browser's frames; its time with the waits for the next frame is in the last columns.
    /// </summary>
    public static int RunWeb(string hultuiJson, string webJson, string? outPath)
    {
        var hultui = JsonSerializer.Deserialize(File.ReadAllText(hultuiJson), MeasurementJson.Default.ListMeasurement) ?? [];
        var web = JsonSerializer.Deserialize(File.ReadAllText(webJson), MeasurementJson.Default.ListMeasurement) ?? [];
        var order = new List<(string, string)>();
        var cells = new Dictionary<(string, string, string), Measurement>();
        foreach (var m in hultui.Concat(web))
        {
            var (key, _) = Key(m.Scenario, m.Parameters);
            if (!order.Contains(key)) order.Add(key);
            cells[(key.Item1, key.Item2, m.Target)] = m;
        }
        double? Of((string, string) key, string target) => cells.TryGetValue((key.Item1, key.Item2, target), out var m) ? m.MeanNs : null;
        double? WallOf((string, string) key, string target) => cells.TryGetValue((key.Item1, key.Item2, target), out var m) ? m.WallMeanNs : null;

        string[] header = ["Scenario", "Parameters", "HultUI TableView", "HultUI VirtualList", "Edge table", "Edge list",
            "Edge table / TableView", "Edge list / VirtualList", "Edge table, with waits", "Edge list, with waits"];
        var lines = new List<string[]>();
        foreach (var key in order)
        {
            double? table = Of(key, Registry.TableView), list = Of(key, Registry.VirtualList);
            double? webTable = Of(key, "WebTable"), webList = Of(key, "WebList");
            lines.Add([key.Item1, key.Item2, Cell(table), Cell(list), Cell(webTable), Cell(webList),
                Ratio(webTable, table), Ratio(webList, list), Cell(WallOf(key, "WebTable")), Cell(WallOf(key, "WebList"))]);
        }
        var text = Format(header, lines);
        Console.Write(text);
        if (outPath is not null) File.WriteAllText(outPath, text);
        return 0;
    }

    /// <summary>FerroUI's layout+render where it ran, its layout otherwise (the source-only rows):
    /// the Platform row's, else the Synthetic one's.</summary>
    private static double? Ferro((Rust? Platform, Rust? Synthetic) r) =>
        r.Platform?.Render ?? r.Platform?.Layout ?? r.Synthetic?.Render ?? r.Synthetic?.Layout;

    /// <summary>A table FerroUI's comparison printed, by scenario and parameters (text aside).</summary>
    private static Dictionary<(string, string), (Rust? Platform, Rust? Synthetic)> Parse(string path, List<(string, string)> order)
    {
        var rust = new Dictionary<(string, string), (Rust? Platform, Rust? Synthetic)>();
        foreach (var line in File.ReadLines(path))
        {
            if (!line.StartsWith("| ", StringComparison.Ordinal)) continue;
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length < 6 || cells[0] == "Scenario" || cells[0].StartsWith('-')) continue;
            var (key, text) = Key(cells[0], cells[1]);
            var row = new Rust(Time(cells[2]), Time(cells[3]), Time(cells[4]), Time(cells[5]));
            if (!order.Contains(key)) order.Add(key);
            rust.TryGetValue(key, out var both);
            rust[key] = text == "Synthetic" ? (both.Platform, row) : (row, both.Synthetic);
        }
        return rust;
    }

    /// <summary>The scenario and its parameters without the text part, and the text.</summary>
    private static ((string, string), string) Key(string scenario, string parameters)
    {
        var parts = parameters.Split(", ").ToList();
        string text = parts.FirstOrDefault(p => p.StartsWith("Text=", StringComparison.Ordinal))?[5..] ?? "";
        parts.RemoveAll(p => p.StartsWith("Text=", StringComparison.Ordinal));
        return ((scenario, string.Join(", ", parts)), text);
    }

    /// <summary>A time as FerroUI's harness prints it ("14.885 us", "2.976 ms"), in nanoseconds;
    /// null for "n/a" and "FAILED". An allocation count after it is ignored.</summary>
    private static double? Time(string cell)
    {
        var parts = cell.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            return null;
        return parts[1] switch
        {
            "ns" => v,
            "us" or "µs" => v * 1e3,
            "ms" => v * 1e6,
            "s" => v * 1e9,
            _ => null,
        };
    }

    private static string Cell(double? ns) => ns is { } v ? Runner.FormatTime(v) : "n/a";

    /// <summary>The other target's time over HultUI's: above 1, HultUI took less time.</summary>
    private static string Ratio(double? other, double? hultui) =>
        other is { } o && hultui is { } h && h > 0 ? (o / h).ToString("0.00", CultureInfo.InvariantCulture) : "n/a";

    public static string Format(string[] header, List<string[]> lines)
    {
        var widths = header.Select((h, c) => Math.Max(h.Length, lines.Count == 0 ? 0 : lines.Max(l => l[c].Length))).ToArray();
        var sb = new StringBuilder();
        void Line(string[] cells)
        {
            for (int c = 0; c < cells.Length; c++)
                sb.Append("| ").Append(c < 2 ? cells[c].PadRight(widths[c]) : cells[c].PadLeft(widths[c])).Append(' ');
            sb.Append("|\n");
        }
        Line(header);
        Line(widths.Select((w, c) => c < 2 ? new string('-', w) : new string('-', w - 1) + ":").ToArray());
        foreach (var l in lines) Line(l);
        return sb.ToString();
    }
}
