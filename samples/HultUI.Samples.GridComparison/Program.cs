using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using GridComparison;

// HultUI's TableView and a bare VirtualList table in the scenarios of FerroUI's comparison of its
// TreeDataGrid with GPUI's tables (wieslawsoltes/FerroUI, tests/FerroUI.TreeDataGrid.GpuiComparison).
// See README.md.

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
// No accessibility bridge, as GPUI's windows in the comparison have accessibility turned off and
// FerroUI makes no automation peers unless asked.
Environment.SetEnvironmentVariable("HULTUI_A11Y", "0");

if (args.Length > 0 && args[0] == "--merge")
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("usage: --merge <ferroui-output.txt> <hultui.json> [--out <file.md>] [--ferroui-with-text <file>]");
        return 2;
    }
    int outAt = Array.IndexOf(args, "--out"), textAt = Array.IndexOf(args, "--ferroui-with-text");
    return Merge.Run(args[1], args[2], outAt > 0 && outAt + 1 < args.Length ? args[outAt + 1] : null,
        textAt > 0 && textAt + 1 < args.Length ? args[textAt + 1] : null);
}

if (args.Length > 0 && args[0] == "--merge-web")
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("usage: --merge-web <hultui.json> <web.json> [--out <file.md>]");
        return 2;
    }
    int outAt = Array.IndexOf(args, "--out");
    return Merge.RunWeb(args[1], args[2], outAt > 0 && outAt + 1 < args.Length ? args[outAt + 1] : null);
}

if (args.Length > 0 && args[0] == "--window")
    return RealWindow.Run(args);

if (args.Length > 0 && args[0] == "--shots")
    return Shots.Run(args.Length > 1 ? args[1] : "shots");

if (args.Length > 0 && args[0] == "--browser")
    return Browser.Run(args);

if (args.Length > 0 && args[0] == "--browser-shots")
    return Browser.Shots(args.Length > 1 ? args[1] : "shots");

if (args.Length > 0 && args[0] == "--browser-trace")
    return Browser.Trace(args);

if (args.Length > 0 && args[0] == "--browser-window")
    return Browser.Window(args);

var o = Options.FromEnvironment();
string? jsonPath = null;
bool pin = true;
for (int i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
    switch (args[i])
    {
        case "--filter": o = o with { Filter = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }; break;
        case "--list": o = o with { List = true }; break;
        case "--iterations": o = o with { Iterations = int.Parse(Next(), CultureInfo.InvariantCulture) }; break;
        case "--warmup": o = o with { Warmup = int.Parse(Next(), CultureInfo.InvariantCulture) }; break;
        case "--min-iteration-ms": o = o with { MinIterationTime = TimeSpan.FromMilliseconds(int.Parse(Next(), CultureInfo.InvariantCulture)) }; break;
        case "--min-warm-s": o = o with { MinWarm = TimeSpan.FromSeconds(int.Parse(Next(), CultureInfo.InvariantCulture)) }; break;
        case "--json": jsonPath = Next(); break;
        case "--no-pin": pin = false; break;
        default:
            Console.Error.WriteLine($"unknown option {args[i]}");
            return 2;
    }
}

var all = Registry.All();
var selected = all.Where(o.Matches).ToList();
if (o.List)
{
    foreach (var b in selected) Console.WriteLine(b.FullName);
    Console.WriteLine($"{selected.Count} of {all.Count} benchmarks");
    return 0;
}

try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; }
catch { /* not allowed: run at normal priority */ }
string? pinning = pin ? PerfSuite.CorePinning.PinToFastestCores() : null;

Console.WriteLine($"{RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}, {Cpu()}");
if (pinning is not null) Console.WriteLine(pinning);
Console.WriteLine($"{selected.Count} of {all.Count} benchmarks, {o.Iterations} iterations after {o.Warmup} of warm-up, "
    + $"at least {o.MinIterationTime.TotalMilliseconds:0} ms an iteration"
#if DEBUG
    + " (a Debug build: the times mean nothing)"
#endif
);

Runner.PreWarm(selected, o, Console.WriteLine);

var results = new List<Measurement>();
var clock = Stopwatch.StartNew();
foreach (var b in selected)
{
    var m = Runner.Measure(b, o);
    results.Add(m);
    Console.WriteLine($"{b.FullName}: mean {Runner.FormatTime(m.MeanNs)}, median {Runner.FormatTime(m.MedianNs)}, "
        + $"min {Runner.FormatTime(m.MinNs)}, sd {Runner.FormatTime(m.StdDevNs)} ({m.Invocations} invocations an iteration), "
        + $"{Runner.FormatBytes(m.AllocatedBytesPerOp)}/op, GCs {m.Gen0}/{m.Gen1}/{m.Gen2}, frames {m.Frames}"
        + (m.EmptyFrames > 0 ? $", {m.EmptyFrames} DREW NOTHING" : ""));
}
Console.WriteLine($"measured in {clock.Elapsed.TotalMinutes:0.0} min");
Console.WriteLine();

// One row per scenario and parameters, a column per target.
var rows = new List<string[]>();
var keys = results.Select(r => (r.Scenario, r.Parameters)).Distinct();
foreach (var (scenario, parameters) in keys)
{
    string Of(string target) => results.FirstOrDefault(r => r.Target == target && r.Scenario == scenario && r.Parameters == parameters)
        is { } r ? $"{Runner.FormatTime(r.MeanNs)} ({Runner.FormatBytes(r.AllocatedBytesPerOp)})" + (r.EmptyFrames > 0 ? " !" : "") : "n/a";
    rows.Add([scenario, parameters, Of(Registry.TableView), Of(Registry.VirtualList)]);
}
Console.Write(Merge.Format(["Scenario", "Parameters", "HultUI TableView (alloc/op)", "HultUI VirtualList (alloc/op)"], rows));

if (jsonPath is not null)
{
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(results, MeasurementJson.Default.ListMeasurement));
    Console.WriteLine($"saved {jsonPath}");
}
return 0;

static string Cpu()
{
    if (OperatingSystem.IsWindows())
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        if (key?.GetValue("ProcessorNameString") is string name) return name.Trim();
    }
    return $"{Environment.ProcessorCount} logical processors";
}
