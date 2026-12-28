namespace Tempo.Core.Comparing;

/// <summary>What happened to a benchmark between two runs.</summary>
public enum Verdict
{
    /// <summary>Within the rule: what moved could be noise.</summary>
    Unchanged,
    Faster,
    Slower,

    /// <summary>Only in the current run.</summary>
    Added,

    /// <summary>Only in the base run.</summary>
    Removed,

    /// <summary>In both, but one has no time: the benchmark failed there.</summary>
    Failed,
}

/// <summary>How a verdict was reached: what both runs had to go on.</summary>
public enum CompareRule
{
    /// <summary>BenchmarkDotNet's: the mean moved past the threshold, and the confidence intervals do not overlap.</summary>
    ConfidenceIntervals,

    /// <summary>The perf suite's <c>--compare</c>: the minimum and the median both moved past the
    /// threshold, the same way. The minimum is the cost when nothing interfered, the median says it
    /// was not one lucky step.</summary>
    MinimumAndMedian,

    /// <summary>Neither pair is in both runs: the headline time alone, past the threshold.</summary>
    Headline,

    /// <summary>No verdict was needed: added, removed or failed.</summary>
    None,
}

/// <summary>Whether a benchmark allocated more or less, past the threshold.</summary>
public enum AllocationChange { Unknown, Same, More, Less }

/// <summary>One benchmark of two runs, and the verdict.</summary>
public sealed record BenchmarkComparison
{
    public required string Key { get; init; }
    public Benchmark? Base { get; init; }
    public Benchmark? Current { get; init; }
    public Verdict Verdict { get; init; }
    public CompareRule Rule { get; init; }

    /// <summary>Current time over base time (the headline statistic): 0.8 is 20 % less time.</summary>
    public double? Ratio { get; init; }

    public double? MinimumRatio { get; init; }
    public double? MedianRatio { get; init; }

    /// <summary>Current allocations over base; null where either is not known or the base allocated nothing.</summary>
    public double? AllocationRatio { get; init; }

    public AllocationChange Allocation { get; init; }

    /// <summary>Why, in words: what moved, by how much, and what the rule needed.</summary>
    public string Reason { get; init; } = "";

    /// <summary>The benchmark as the current run has it, else as the base had it.</summary>
    public Benchmark Benchmark => Current ?? Base!;
}

/// <summary>Two runs, benchmark by benchmark: the current run's order, then what it no longer has.</summary>
public sealed record RunComparison
{
    public required BenchmarkRun Base { get; init; }
    public required BenchmarkRun Current { get; init; }
    public double Threshold { get; init; }
    public required IReadOnlyList<BenchmarkComparison> Rows { get; init; }

    /// <summary>Why the numbers may not mean much: other machines, a debug build, nothing in common.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public int Count(Verdict verdict) => Rows.Count(r => r.Verdict == verdict);
}

/// <summary>
/// Compares two runs (plan 23 §10.5). A change is marked only when it is real by the strictest
/// rule both runs allow: past the threshold (10 % by default, the suite's), and either outside
/// both confidence intervals or in the minimum and the median alike. Both numbers go in the row,
/// so a view can show what moved under the threshold too.
/// </summary>
public static class RunComparer
{
    public const double DefaultThreshold = 0.10;

    public static RunComparison Compare(BenchmarkRun baseRun, BenchmarkRun current, double threshold = DefaultThreshold)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threshold);
        var rows = new List<BenchmarkComparison>(current.Benchmarks.Count);
        var baseByKey = new Dictionary<string, Benchmark>();
        foreach (var b in baseRun.Benchmarks) baseByKey.TryAdd(b.Key, b);
        var currentKeys = new HashSet<string>();
        foreach (var c in current.Benchmarks)
        {
            currentKeys.Add(c.Key);
            rows.Add(baseByKey.TryGetValue(c.Key, out var b)
                ? Pair(b, c, threshold)
                : new BenchmarkComparison { Key = c.Key, Current = c, Verdict = Verdict.Added, Rule = CompareRule.None, Reason = "Only in the current run." });
        }
        foreach (var b in baseRun.Benchmarks)
            if (!currentKeys.Contains(b.Key))
                rows.Add(new BenchmarkComparison { Key = b.Key, Base = b, Verdict = Verdict.Removed, Rule = CompareRule.None, Reason = "Only in the base run." });

        return new RunComparison
        {
            Base = baseRun,
            Current = current,
            Threshold = threshold,
            Rows = rows,
            Warnings = Warnings(baseRun, current, rows),
        };
    }

    /// <summary>The verdict on one benchmark both runs have.</summary>
    public static BenchmarkComparison Pair(Benchmark b, Benchmark c, double threshold)
    {
        var (allocRatio, alloc) = Allocations(b.AllocatedBytes, c.AllocatedBytes, threshold);
        var row = new BenchmarkComparison
        {
            Key = c.Key,
            Base = b,
            Current = c,
            Ratio = Ratio(b.Time, c.Time),
            MinimumRatio = Ratio(b.Statistics?.Min, c.Statistics?.Min),
            MedianRatio = Ratio(b.Statistics?.Median, c.Statistics?.Median),
            AllocationRatio = allocRatio,
            Allocation = alloc,
        };
        if (b.Time is not { } bt || c.Time is not { } ct)
            return row with
            {
                Verdict = Verdict.Failed,
                Rule = CompareRule.None,
                Reason = b.Time is null && c.Time is null ? "Failed in both runs." : b.Time is null ? "Failed in the base run." : "Failed in the current run.",
            };

        string pct = Percent(Delta(bt, ct));
        if (b.Statistics!.ConfidenceInterval is { } bi && c.Statistics!.ConfidenceInterval is { } ci && b.Statistics.Mean is not null && c.Statistics.Mean is not null)
        {
            double d = Delta(bt, ct);
            var verdict = d > threshold && ci.Lower > bi.Upper ? Verdict.Slower
                : d < -threshold && ci.Upper < bi.Lower ? Verdict.Faster
                : Verdict.Unchanged;
            string why = verdict != Verdict.Unchanged ? $"The mean moved {pct}, and the {Level(ci)} intervals do not overlap."
                : Math.Abs(d) <= threshold ? $"The mean moved {pct}, within ±{Percent(threshold, signed: false)}."
                : $"The mean moved {pct}, but the {Level(ci)} intervals overlap.";
            return row with { Verdict = verdict, Rule = CompareRule.ConfidenceIntervals, Reason = why };
        }
        if (b.Statistics.Min is { } bmin && c.Statistics!.Min is { } cmin && b.Statistics.Median is { } bmed && c.Statistics.Median is { } cmed)
        {
            double dMin = Delta(bmin, cmin), dMed = Delta(bmed, cmed);
            var verdict = dMin > threshold && dMed > threshold ? Verdict.Slower
                : dMin < -threshold && dMed < -threshold ? Verdict.Faster
                : Verdict.Unchanged;
            string moved = $"The minimum moved {Percent(dMin)} and the median {Percent(dMed)}";
            string why = verdict != Verdict.Unchanged ? $"{moved}, both past ±{Percent(threshold, signed: false)}."
                : $"{moved}; a change needs both past ±{Percent(threshold, signed: false)}, the same way.";
            return row with { Verdict = verdict, Rule = CompareRule.MinimumAndMedian, Reason = why };
        }
        {
            double d = Delta(bt, ct);
            var verdict = d > threshold ? Verdict.Slower : d < -threshold ? Verdict.Faster : Verdict.Unchanged;
            return row with
            {
                Verdict = verdict,
                Rule = CompareRule.Headline,
                Reason = $"The time moved {pct}; the runs have no intervals or minimums in common to check it against.",
            };
        }
    }

    /// <summary>As the suite has it: <c>to / from − 1</c>, and no change from nothing.</summary>
    private static double Delta(double from, double to) => from == 0 ? 0 : to / from - 1;

    private static double? Ratio(double? from, double? to) => from is { } f && to is { } t && f != 0 ? t / f : null;

    private static (double? Ratio, AllocationChange Change) Allocations(double? from, double? to, double threshold)
    {
        if (from is not { } f || to is not { } t) return (null, AllocationChange.Unknown);
        if (f == 0) return (t == 0 ? 1 : null, t == 0 ? AllocationChange.Same : AllocationChange.More);
        double d = t / f - 1;
        return (t / f, d > threshold ? AllocationChange.More : d < -threshold ? AllocationChange.Less : AllocationChange.Same);
    }

    private static string Percent(double d, bool signed = true)
    {
        double p = Math.Round(d * 100, Math.Abs(d) < 0.1 ? 1 : 0);
        string n = Math.Abs(p).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return !signed ? $"{n} %" : p > 0 ? $"+{n} %" : p < 0 ? $"−{n} %" : "0 %";
    }

    private static string Level(Interval i) => $"{i.Level.ToString(System.Globalization.CultureInfo.InvariantCulture)} %";

    private static List<string> Warnings(BenchmarkRun a, BenchmarkRun b, List<BenchmarkComparison> rows)
    {
        var warnings = new List<string>();
        if (a.Format != b.Format)
            warnings.Add("One run is a BenchmarkDotNet report and the other a perf-suite capture.");
        if (rows.Count > 0 && rows.All(r => r.Verdict is Verdict.Added or Verdict.Removed))
            warnings.Add("The runs have no benchmark in common.");
        if (Differs(a.Machine.Name, b.Machine.Name) || Differs(a.Machine.Cpu, b.Machine.Cpu))
            warnings.Add($"They ran on different machines: {Machine(a.Machine)} and {Machine(b.Machine)}.");
        if (Differs(a.Machine.Runtime, b.Machine.Runtime))
            warnings.Add($"They ran on different runtimes: {a.Machine.Runtime} and {b.Machine.Runtime}.");
        if (Differs(a.Machine.Configuration, b.Machine.Configuration))
            warnings.Add($"They were built differently: {a.Machine.Configuration} and {b.Machine.Configuration}.");
        foreach (var (run, which) in new[] { (a, "base"), (b, "current") })
            if (run.Machine.IsDebug) warnings.Add($"The {which} run is a Debug build: its times say little.");
        return warnings;
    }

    /// <summary>Two values both runs gave that are not the same; a value only one gave is not a difference.</summary>
    private static bool Differs(string? x, string? y) =>
        !string.IsNullOrEmpty(x) && !string.IsNullOrEmpty(y) && !string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

    private static string Machine(MachineInfo m) => m.Name is { } n && m.Cpu is { } c ? $"{n} ({c})" : m.Name ?? m.Cpu ?? "unknown";
}
