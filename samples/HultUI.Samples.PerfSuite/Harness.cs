using System.Diagnostics;
using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Headless;

namespace PerfSuite;

/// <summary>
/// One scenario: <see cref="Setup"/> builds a UI in a fresh headless session, brings it to
/// a steady state, and hands back the operation to time. The name is "group/what", and the
/// group is what <c>--filter</c> and the report sort on.
/// </summary>
sealed record Scenario(string Name, string Description, Func<Ctx, Op> Setup)
{
    public int Width { get; init; } = 1040;
    public int Height { get; init; } = 760;
    public string Group => Name[..Name.IndexOf('/')];
}

/// <summary>What a scenario's setup hands back: the timed step, and what to undo between steps.</summary>
sealed class Op
{
    /// <summary>
    /// The timed mutation. The harness pumps <see cref="Frames"/> frames straight after it,
    /// inside the timing, so a sample is "mutation → frame rendered", the same span the
    /// js-framework-benchmark sample times. Gets the step index, for ops that alternate.
    /// </summary>
    public required Action<int> Run { get; init; }

    /// <summary>
    /// Untimed work before each <see cref="Run"/> — a clear before a create — followed by
    /// an untimed frame so its own layout and paint are paid before the clock starts.
    /// </summary>
    public Action<int>? Reset { get; init; }

    /// <summary>
    /// The window whose pass timers the step's style, layout and render columns read, asked
    /// for after <see cref="Run"/>; default the session's first window. For a step whose
    /// frame is another window's — one it just opened.
    /// </summary>
    public Func<HultUI.Window>? TimedWindow { get; init; }

    /// <summary>Frames pumped after <see cref="Run"/>, inside the timing. More than one for
    /// animations; 0 for a step that renders its own, by running the application's loop
    /// (<c>HeadlessSession.RunLoop</c>): its whole time then shows under build.</summary>
    public int Frames { get; init; } = 1;

    /// <summary>
    /// A count the step reports beside its time, read after each timed step and averaged over
    /// them — what the loop did, for a row whose point is how often something happens (rebuilds
    /// per rendered frame). <see cref="FigureUnit"/> names it in the table and the capture.
    /// </summary>
    public Func<double>? Figure { get; init; }

    /// <summary>What <see cref="Figure"/> counts, e.g. "rebuilds/frame".</summary>
    public string? FigureUnit { get; init; }

    /// <summary>More of what the loop did, in words, read after each timed step; the last step's is
    /// printed beside the figure and kept in the capture ("12 frames, longest 21 ms"). For a row
    /// whose point needs more than one count.</summary>
    public Func<string>? Detail { get; init; }

    /// <summary>Virtual time each of those frames advances; default one 60 Hz frame. Longer for a tooltip's delay.</summary>
    public TimeSpan? FrameDelta { get; init; }

    /// <summary>
    /// Proof the step did what the scenario says — the dialog opened, the text was typed —
    /// run after every untimed step (and by <c>--verify</c>). Returns null when it did, or
    /// what went wrong. A scenario whose input missed its target still renders a frame and
    /// times something; only a check tells that it timed the wrong thing.
    /// </summary>
    public Func<int, string?>? Check { get; init; }
}

/// <summary>A scenario's handle on its session.</summary>
sealed class Ctx(HeadlessSession session, bool hasPixels = true)
{
    public HeadlessSession Session { get; } = session;

    /// <summary>Whether frames are rasterized. The counted ones are only recorded, so a check has no
    /// pixels to look at there.</summary>
    public bool HasPixels { get; } = hasPixels;

    public HeadlessWindow Window => Session.Window;

    /// <summary>Fixed seed, so every run of a scenario does the same work.</summary>
    public Random Rng { get; } = new(20261005);

    public Element? Root { get; private set; }

    /// <summary>Sets the root and pumps until the first layout and paint have happened.</summary>
    public void Mount(Element root)
    {
        Root = root;
        Window.SetRoot(root);
        Session.PumpFrames(2);
    }

    public void Pump(int frames = 1) => Session.PumpFrames(frames);
}

/// <summary>Every sample of one scenario, across rounds.</summary>
sealed class Samples
{
    public readonly List<double> Total = [], Build = [], Style = [], Layout = [], Render = [], Other = [];
    public readonly List<int> Gcs = [];
    public readonly List<double> Figures = [];
    public string? FigureUnit;
    public string? Detail;
    /// <summary>What each timed step allocated on the UI thread, in the order they ran.</summary>
    public readonly List<long> Allocated = [];
    public long ShaperCalls;
    /// <summary>Component builds the steps ran, elements they made, and frames the harness drew for them.</summary>
    public long Builds, ElementsMade, Frames;
    public int Count;
    public int Elements;
    public int UnrenderedSteps;
}

sealed record Result(
    string Name, string Description, int Elements, int N,
    double MinMs, double MedianMs, double BuildMs, double StyleMs, double LayoutMs,
    double RenderMs, double OtherMs, double AllocKB, int UnrenderedSteps,
    double? Figure = null, string? FigureUnit = null, string? Detail = null, double? Shaped = null);

sealed record Options
{
    public int Rounds { get; init; } = 5;
    public int PerRound { get; init; } = 5;
    public int Warmup { get; init; } = 2;
}

static partial class Runner
{
    /// <summary>Print every timed step as it happens (<c>--verbose</c>).</summary>
    public static bool Verbose { get; set; }

    /// <summary>The shortest pre-warm, however few scenarios run (see <see cref="Run"/>).</summary>
    public static TimeSpan MinWarm { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Checks that failed during the untimed steps, as "scenario, step n: what".</summary>
    public static List<string> Failures { get; } = [];

    /// <summary>
    /// Runs every scenario's setup and a few untimed steps with its check after each — the
    /// suite's own test, cheap enough for CI. Returns the failures.
    /// </summary>
    public static List<string> Verify(IReadOnlyList<Scenario> scenarios)
    {
        Failures.Clear();
        foreach (var s in scenarios)
        {
            try { RunScenario(s, warmup: 4, measured: 0, into: null); }
            catch (Exception e) { Failures.Add($"{s.Name}: threw {e.GetType().Name}: {e.Message}"); }
        }
        return Failures;
    }

    /// <summary>
    /// The sampling discipline TextBench learned the hard way, at scenario granularity:
    /// <list type="bullet">
    /// <item>a global pre-warm of every scenario before anything is timed, so shared
    /// framework code is tier-1 and PGO'd before the first sample — otherwise whichever
    /// scenario runs first absorbs the JIT and reads up to 2× high;</item>
    /// <item>round-robin rounds: round n of every scenario before round n+1 of any, so
    /// drift over the run lands on every scenario alike instead of the first ones.</item>
    /// </list>
    /// Each (round, scenario) gets a fresh session — a session owns process-wide state, so
    /// only one can be live at a time — and a forced GC before its timed steps.
    /// </summary>
    public static List<Result> Run(IReadOnlyList<Scenario> scenarios, Options o, Action<string>? log = null)
    {
        // Warm for a length of TIME, not a number of passes. Tiered compilation with dynamic
        // PGO takes a method through tier 0, an instrumented tier and tier 1, each step
        // waiting on call counts and on the background compiler; the steady state arrives
        // after seconds of work, not after N calls. One pass and a sleep left a --filter run
        // of one scenario at 30 ms where the full suite (whose own passes take seconds) reads
        // 5 ms — measured converging over ~2.5 s of repeated rounds. So: passes until two
        // are done and MinWarm has elapsed, then a pause for the last compiles to land.
        log?.Invoke($"pre-warm: {scenarios.Count} scenarios, at least {MinWarm.TotalSeconds:0} s");
        var warm = Stopwatch.StartNew();
        int passes = 0;
        do
        {
            foreach (var s in scenarios)
                RunScenario(s, warmup: o.Warmup + 1, measured: 0, into: null);
            passes++;
            Thread.Sleep(passes == 1 ? 250 : 20);   // the first pause lets call counting start
        }
        while (passes < 2 || warm.Elapsed < MinWarm);
        Thread.Sleep(500);

        var samples = scenarios.Select(_ => new Samples()).ToArray();
        for (int round = 0; round < o.Rounds; round++)
        {
            log?.Invoke($"round {round + 1}/{o.Rounds}");
            for (int i = 0; i < scenarios.Count; i++)
                RunScenario(scenarios[i], o.Warmup, o.PerRound, samples[i]);
        }

        return scenarios.Select((s, i) => Summarize(s, samples[i])).ToList();
    }

    private static void RunScenario(Scenario s, int warmup, int measured, Samples? into, bool counting = false)
    {
        using var session = HeadlessSession.Create(s.Width, s.Height, title: s.Name,
            options: new HeadlessOptions { PinnedText = counting, RecordOnly = counting });
        var ctx = new Ctx(session, hasPixels: !counting);
        var op = s.Setup(ctx);

        int step = 0;
        for (; step < warmup; step++)
        {
            Step(ctx, op, step, null);
            if (into is null || counting) Check(step);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        for (int k = 0; k < measured; k++, step++)
        {
            Step(ctx, op, step, into);
            if (counting) Check(step);
        }

        // After the steps, so a create scenario reports the tree it built, not the empty one.
        if (into is not null && ctx.Root is not null)
            into.Elements = PerformanceCounters.CountElements(ctx.Root);

        void Check(int at)
        {
            if (op.Check?.Invoke(at) is { } failure) Failures.Add($"{s.Name}, step {at}: {failure}");
        }
    }

    private static void Step(Ctx ctx, Op op, int step, Samples? into)
    {
        if (op.Reset is not null)
        {
            op.Reset(step);
            ctx.Session.PumpFrame();
        }

        long builds0 = Element.BuildsBegun;
        ulong id0 = ElementId.New().Value;   // ids are handed out in order: the next element gets the next one
        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        long shaped0 = ctx.Window.TextShaperCalls;
        int gc0 = GC.CollectionCount(0);
        long t0 = Stopwatch.GetTimestamp();
        op.Run(step);
        long t1 = Stopwatch.GetTimestamp();
        var perf = (op.TimedWindow?.Invoke() ?? ctx.Window.Window).Performance;

        double style = 0, layout = 0, render = 0;
        int rendered = 0;
        for (int f = 0; f < op.Frames; f++)
        {
            // The counters hold the LAST rendered frame, so read them only for a frame
            // that rendered — an idle pump would otherwise count the previous one again.
            if (!ctx.Session.PumpFrame(op.FrameDelta ?? ctx.Session.DefaultFrameDelta)) continue;
            rendered++;
            style += perf.StyleTimeMs;
            layout += perf.LayoutTimeMs;
            render += perf.RenderTimeMs;
        }
        long t2 = Stopwatch.GetTimestamp();
        long alloc1 = GC.GetAllocatedBytesForCurrentThread();
        long shaped1 = ctx.Window.TextShaperCalls;
        long builds1 = Element.BuildsBegun;
        ulong id1 = ElementId.New().Value;

        if (into is null) return;
        double build = Ms(t1 - t0), total = Ms(t2 - t0);
        into.Total.Add(total);
        into.Build.Add(build);
        into.Style.Add(style);
        into.Layout.Add(layout);
        into.Render.Add(render);
        into.Other.Add(Math.Max(0, total - build - style - layout - render));
        into.Allocated.Add(alloc1 - alloc0);
        into.Builds += builds1 - builds0;
        into.ElementsMade += (long)(id1 - id0) - 1;
        into.Frames += rendered;
        into.ShaperCalls += shaped1 - shaped0;
        into.Gcs.Add(GC.CollectionCount(0) - gc0);
        if (op.Figure is not null)
        {
            into.Figures.Add(op.Figure());
            into.FigureUnit = op.FigureUnit;
        }
        if (op.Detail is not null) into.Detail = op.Detail();
        into.Count++;
        if (Verbose)
            Console.WriteLine($"    {ctx.Window.Window.Title,-36} step {step,2}  total {total,8:0.000}  build {build,7:0.000}  style {style,6:0.00}  layout {layout,7:0.00}  render {render,7:0.00}  gc {GC.CollectionCount(0) - gc0}");
        // A step that rendered nothing timed nothing but the mutation: the scenario is
        // broken (its change never dirtied anything), and the report says so. One that
        // renders its own frames (Frames 0) pumps none here.
        if (rendered == 0 && op.Frames > 0) into.UnrenderedSteps++;
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static Result Summarize(Scenario s, Samples x)
    {
        static double Median(List<double> xs)
        {
            if (xs.Count == 0) return 0;
            var sorted = xs.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        return new Result(s.Name, s.Description, x.Elements, x.Count,
            x.Total.Count == 0 ? 0 : x.Total.Min(), Median(x.Total),
            Median(x.Build), Median(x.Style), Median(x.Layout), Median(x.Render), Median(x.Other),
            x.Count == 0 ? 0 : x.Allocated.Sum() / 1024.0 / x.Count, x.UnrenderedSteps,
            x.Figures.Count == 0 ? null : x.Figures.Average(), x.FigureUnit, x.Detail,
            x.Count == 0 ? 0 : (double)x.ShaperCalls / x.Count);
    }
}
