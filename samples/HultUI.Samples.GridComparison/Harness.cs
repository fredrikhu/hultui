using System.Diagnostics;
using System.Text.Json.Serialization;
using HultUI.Core.Styling;
using HultUI.Headless;

namespace GridComparison;

/// <summary>One benchmark's state: what runs before each iteration (when it has an iteration
/// setup) and one invocation of its body.</summary>
sealed class Instance(Action? iterationSetup, Func<int> invoke)
{
    public Action? IterationSetup { get; } = iterationSetup;
    public Func<int> Invoke { get; } = invoke;
}

/// <summary>A benchmark: a scenario on a target, named as FerroUI's comparison names its own.</summary>
sealed record Benchmark(string Target, string Scenario, string Parameters, int Operations, bool HasIterationSetup,
    Func<HeadlessSession, int, Instance> Create)
{
    public string FullName => $"comparison::{Target}.{Scenario}[{Parameters}]";
}

sealed record Measurement(
    string Target, string Scenario, string Parameters, long Invocations, int Operations,
    double MeanNs, double MedianNs, double MinNs, double StdDevNs,
    double AllocatedBytesPerOp, int Gen0, int Gen1, int Gen2, long Frames = 0, long EmptyFrames = 0,
    // The web run's time an operation took from start to end, waits for the next frame included
    // (its MeanNs is the work of the page and of the browser's frames only); 0 for HultUI's.
    double WallMeanNs = 0);

[JsonSerializable(typeof(List<Measurement>))]
[JsonSerializable(typeof(Measurement))]
[JsonSerializable(typeof(string))]
[JsonSourceGenerationOptions(WriteIndented = true)]
partial class MeasurementJson : JsonSerializerContext;

/// <summary>The variables of FerroUI's harness (<c>tests/FerroUI.Benchmarks/harness.rs</c>), read
/// from the same environment variables so that one command line shapes both runs; the command
/// line overrides them.</summary>
sealed record Options
{
    public string[] Filter { get; init; } = [];
    public bool List { get; init; }
    public int Iterations { get; init; } = 15;
    public int Warmup { get; init; } = 3;
    public TimeSpan MinIterationTime { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>The least pre-warm of the whole run, for .NET's tiered JIT (see <see cref="Runner.PreWarm"/>).</summary>
    public TimeSpan MinWarm { get; init; } = TimeSpan.FromSeconds(5);

    public bool Matches(Benchmark b) => Filter.Length == 0 || Filter.Any(f => b.FullName.Contains(f, StringComparison.Ordinal));

    public static Options FromEnvironment()
    {
        static int? Number(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) ? v : null;
        var o = new Options();
        if (Environment.GetEnvironmentVariable("FERROUI_BENCH_FILTER") is { Length: > 0 } filter)
            o = o with { Filter = filter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) };
        if (Environment.GetEnvironmentVariable("FERROUI_BENCH_LIST") is not null) o = o with { List = true };
        if (Number("FERROUI_BENCH_ITERATIONS") is { } it) o = o with { Iterations = it };
        if (Number("FERROUI_BENCH_WARMUP") is { } w) o = o with { Warmup = w };
        if (Number("FERROUI_BENCH_MIN_ITERATION_MS") is { } ms) o = o with { MinIterationTime = TimeSpan.FromMilliseconds(ms) };
        return o;
    }
}

static class Runner
{
    /// <summary>
    /// A session for a benchmark: frames painted into a recording, a primary window that stays
    /// empty (each grid opens a window of its own, as FerroUI's and GPUI's do), and the table
    /// header 24 px high, as GPUI's tables have it.
    /// </summary>
    public static HeadlessSession Session()
    {
        var session = HeadlessSession.Create(64, 64, title: "comparison", options: new HeadlessOptions { RecordOnly = true });
        var app = session.Application;
        app.Theme = app.Theme.With(new TableTheme { HeaderHeight = Viewport.RowHeight });
        return session;
    }

    /// <summary>
    /// Warms .NET for a length of time, not a count: tiered compilation with dynamic PGO
    /// reaches its steady state after seconds of work (the perf suite measured ~2.5 s; a
    /// filtered run without this read several times slow). Every selected benchmark runs its
    /// setup and one shortened invocation, in passes, until two are done and
    /// <see cref="Options.MinWarm"/> has passed, then a pause lets the last compiles land.
    /// FerroUI's and GPUI's Rust needs none of this; their harness's warm-up iterations remain.
    /// </summary>
    public static void PreWarm(IReadOnlyList<Benchmark> benchmarks, Options o, Action<string> log)
    {
        log($"pre-warm: {benchmarks.Count} benchmarks, at least {o.MinWarm.TotalSeconds:0} s");
        var clock = Stopwatch.StartNew();
        int passes = 0;
        do
        {
            foreach (var b in benchmarks)
            {
                using var session = Session();
                var instance = b.Create(session, Math.Min(b.Operations, 200));
                instance.IterationSetup?.Invoke();
                instance.Invoke();
            }
            passes++;
            Thread.Sleep(passes == 1 ? 250 : 20);
        }
        while (passes < 2 || clock.Elapsed < o.MinWarm);
        Thread.Sleep(500);
        log($"pre-warm: {passes} passes in {clock.Elapsed.TotalSeconds:0.0} s");
    }

    private readonly record struct Iteration(TimeSpan Elapsed, long Allocated, int Gen0, int Gen1, int Gen2, long Frames, long Empty);

    private static int s_sink;

    /// <summary>Times <paramref name="invocations"/> invocations, after a full collection outside
    /// the time (Rust has none to leave behind; .NET's garbage of the setup would land on the
    /// measured iteration).</summary>
    private static Iteration TimeIteration(Instance instance, long invocations, bool single)
    {
        if (single) instance.IterationSetup!();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long frames = Frames.Asked, empty = Frames.Empty;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        int sink = 0;
        for (long i = 0; i < invocations; i++) sink += instance.Invoke();
        var elapsed = Stopwatch.GetElapsedTime(start);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        s_sink += sink;
        return new(elapsed, allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2,
            Frames.Asked - frames, Frames.Empty - empty);
    }

    /// <summary>
    /// FerroUI's <c>measure</c>, line for line: a pilot that finds the invocations that fill the
    /// least time of an iteration (one, for a benchmark with an iteration setup), warm-up
    /// iterations, then measured iterations, each giving the time of one operation; the mean of
    /// those is the number of the table.
    /// </summary>
    public static Measurement Measure(Benchmark b, Options o)
    {
        using var session = Session();
        var instance = b.Create(session, b.Operations);
        bool single = b.HasIterationSetup;

        long invocations = 1;
        if (!single)
        {
            while (true)
            {
                var elapsed = TimeIteration(instance, invocations, false).Elapsed;
                if (elapsed >= o.MinIterationTime || invocations >= 1L << 40) break;
                long needed = elapsed == TimeSpan.Zero
                    ? invocations * 16
                    : Math.Min((long)Math.Ceiling(invocations * (o.MinIterationTime / elapsed) * 1.1), invocations * 16);
                invocations = Math.Max(needed, invocations + 1);
            }
        }

        for (int i = 0; i < o.Warmup; i++) TimeIteration(instance, invocations, single);

        double operations = (double)invocations * b.Operations;
        var ns = new List<double>(o.Iterations);
        long allocated = 0;
        int g0 = 0, g1 = 0, g2 = 0;
        long asked = 0, emptyFrames = 0;
        for (int i = 0; i < o.Iterations; i++)
        {
            var it = TimeIteration(instance, invocations, single);
            ns.Add(it.Elapsed.TotalNanoseconds / operations);
            allocated += it.Allocated;
            g0 += it.Gen0; g1 += it.Gen1; g2 += it.Gen2;
            asked += it.Frames; emptyFrames += it.Empty;
        }

        double mean = ns.Average();
        var sorted = ns.Order().ToList();
        double median = sorted.Count % 2 == 0
            ? (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2
            : sorted[sorted.Count / 2];
        double sd = Math.Sqrt(ns.Sum(v => (v - mean) * (v - mean)) / Math.Max(1, ns.Count - 1));
        return new(b.Target, b.Scenario, b.Parameters, invocations, b.Operations, mean, median, sorted[0], sd,
            allocated / (operations * o.Iterations), g0, g1, g2, asked, emptyFrames);
    }

    /// <summary>FerroUI's <c>format_time</c>: three decimals in the largest unit under 1,000.</summary>
    public static string FormatTime(double ns) => ns switch
    {
        < 1e3 => $"{ns:0.000} ns",
        < 1e6 => $"{ns / 1e3:0.000} us",
        < 1e9 => $"{ns / 1e6:0.000} ms",
        _ => $"{ns / 1e9:0.000} s",
    };

    public static string FormatBytes(double bytes) => bytes switch
    {
        < 1024 => $"{bytes:0} B",
        < 1024 * 1024 => $"{bytes / 1024:0.0} KB",
        _ => $"{bytes / (1024 * 1024):0.0} MB",
    };
}
