using Tempo.Core;
using Tempo.Core.Comparing;
using Tempo.Core.Reading;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// The compare rule (plan 23 §10.5). On perf-suite captures it must say what the suite's own
/// <c>--compare</c> says: the expected rows below are its output on the same files (2026-12-20,
/// <c>HultUI.Samples.PerfSuite --compare BEFORE AFTER</c>, threshold 10 %). On BenchmarkDotNet's
/// statistics it needs the threshold and intervals that do not overlap.
/// </summary>
public sealed class RunComparerTests
{
    private static RunComparison Pair(string name, bool reversed = false)
    {
        var before = PerfSuiteReader.ReadFile(PerfSuiteReaderTests.Capture(name + "-before"));
        var after = PerfSuiteReader.ReadFile(PerfSuiteReaderTests.Capture(name + "-after"));
        return reversed ? RunComparer.Compare(after, before) : RunComparer.Compare(before, after);
    }

    private static string[] Keys(RunComparison c, Verdict v) => c.Rows.Where(r => r.Verdict == v).Select(r => r.Key).ToArray();

    [Fact]
    public void OnCaptures_ItAgreesWithTheSuitesCompare_RowForRow()
    {
        // "2 slower, 36 faster (both min and median past ±10 %)."
        var c = Pair("2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps");
        Assert.Equal(261, c.Rows.Count);
        Assert.Equal(["virtual/rebuild beside a 20,000-row RowHeights list", "virtual/rebuild beside a 20,000-row RowHeights list, rows told"],
            Keys(c, Verdict.Slower));
        Assert.Equal(36, c.Count(Verdict.Faster));
        Assert.All(c.Rows, r => Assert.Equal(CompareRule.MinimumAndMedian, r.Rule));
        Assert.Empty(c.Warnings);

        // "11 slower, 0 faster."
        c = Pair("2026-12-05-62536488-reactivity-r20b7-aot");
        Assert.Equal(
            ["layout/baseline rows resize", "layout/aspect-ratio tiles resize", "layout/shrink bounded columns resize", "grid/resize 300x6",
             "text/wrap 150 paragraphs resize", "text/bidi wrap 150 paragraphs resize", "text/rtl wrap 150 Hebrew paragraphs resize",
             "virtual/image grid across a change of columns, 600 cards, cards kept in their own row",
             "virtual/image grid across a change of columns, 600 cards, cards kept", "overlay/dialog open", "window/open a second window"],
            Keys(c, Verdict.Slower));
        Assert.Equal(0, c.Count(Verdict.Faster));
    }

    [Fact]
    public void ARowPastTheThresholdInOnlyOneOfMinimumAndMedian_IsNotAChange_AndSaysWhy()
    {
        var c = Pair("2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps");
        var slower = c.Rows.First(r => r.Verdict == Verdict.Slower);
        Assert.Equal(0.2787 / 0.2054, slower.MinimumRatio!.Value, 9);
        Assert.Equal(0.3326 / 0.2332, slower.MedianRatio!.Value, 9);
        Assert.Equal(slower.MedianRatio, slower.Ratio);   // the headline is the median
        Assert.Equal("The minimum moved +36 % and the median +43 %, both past ±10 %.", slower.Reason);

        var half = c.Rows.FirstOrDefault(r => r.Verdict == Verdict.Unchanged
            && (Math.Abs(r.MinimumRatio!.Value - 1) > 0.1) != (Math.Abs(r.MedianRatio!.Value - 1) > 0.1));
        if (half is not null)
            Assert.EndsWith("a change needs both past ±10 %, the same way.", half.Reason);
    }

    [Fact]
    public void NewScenarios_StandWhereTheCurrentRunHasThem_AndGoneOnesComeLast()
    {
        var c = Pair("2026-11-08-71f95ff1-aperture-grid-columns");
        Assert.Equal(15, c.Rows.Count);
        Assert.Equal([4, 5], c.Rows.Select((r, i) => (r, i)).Where(p => p.r.Verdict == Verdict.Added).Select(p => p.i));
        Assert.Equal(0, c.Count(Verdict.Slower) + c.Count(Verdict.Faster));

        c = Pair("2026-11-08-71f95ff1-aperture-grid-columns", reversed: true);
        Assert.Equal([13, 14], c.Rows.Select((r, i) => (r, i)).Where(p => p.r.Verdict == Verdict.Removed).Select(p => p.i));
        Assert.Null(c.Rows[13].Current);
        Assert.Same(c.Rows[13].Base, c.Rows[13].Benchmark);
    }

    // ── BenchmarkDotNet's statistics ──

    private static Benchmark Bdn(string key, double mean, double margin, double? allocated = null) => new()
    {
        Key = key,
        Group = "Bench",
        Name = key,
        Statistics = new Statistics
        {
            N = 15,
            Mean = mean,
            Median = mean,
            Min = mean - margin,
            ConfidenceInterval = new Interval(mean - margin, mean + margin, margin, 99.9),
        },
        AllocatedBytes = allocated,
    };

    private static BenchmarkRun Run(params Benchmark[] benchmarks) => new()
    {
        Source = "x.json",
        Format = RunFormat.BenchmarkDotNet,
        Machine = new MachineInfo(Cpu: "Test CPU", Runtime: ".NET 11.0.1", Configuration: "Release"),
        Benchmarks = benchmarks,
    };

    [Theory]
    // Past the threshold and the intervals apart: a change.
    [InlineData(100, 2, 130, 3, Verdict.Slower, "The mean moved +30 %, and the 99.9 % intervals do not overlap.")]
    [InlineData(100, 2, 70, 3, Verdict.Faster, "The mean moved −30 %, and the 99.9 % intervals do not overlap.")]
    // Past the threshold, but the intervals overlap: noise as far as the run can tell.
    [InlineData(100, 15, 125, 15, Verdict.Unchanged, "The mean moved +25 %, but the 99.9 % intervals overlap.")]
    // Intervals apart, but under the threshold: real, and too small to mark.
    [InlineData(100, 1, 105, 1, Verdict.Unchanged, "The mean moved +5 %, within ±10 %.")]
    public void TheMean_MustMovePastTheThreshold_AndOutOfBothIntervals(double baseMean, double baseMargin, double mean, double margin, Verdict verdict, string reason)
    {
        var row = RunComparer.Compare(Run(Bdn("A", baseMean, baseMargin)), Run(Bdn("A", mean, margin))).Rows.Single();
        Assert.Equal(verdict, row.Verdict);
        Assert.Equal(CompareRule.ConfidenceIntervals, row.Rule);
        Assert.Equal(mean / baseMean, row.Ratio!.Value, 9);
        Assert.Equal(reason, row.Reason);
    }

    [Fact]
    public void TheThreshold_CanBeSet()
    {
        var a = Run(Bdn("A", 100, 1));
        var b = Run(Bdn("A", 105, 1));
        Assert.Equal(Verdict.Unchanged, RunComparer.Compare(a, b).Rows[0].Verdict);
        Assert.Equal(Verdict.Slower, RunComparer.Compare(a, b, threshold: 0.03).Rows[0].Verdict);
    }

    [Fact]
    public void AFailedCase_IsFailed_NotFasterOrSlower()
    {
        var failed = new Benchmark { Key = "A", Group = "Bench", Name = "A" };
        var row = RunComparer.Compare(Run(Bdn("A", 100, 1)), Run(failed)).Rows.Single();
        Assert.Equal(Verdict.Failed, row.Verdict);
        Assert.Null(row.Ratio);
        Assert.Equal("Failed in the current run.", row.Reason);
    }

    [Fact]
    public void Allocations_AreComparedByTheSameThreshold_AndFromNothingIsMore()
    {
        var rows = RunComparer.Compare(
            Run(Bdn("Same", 100, 1, 1000), Bdn("More", 100, 1, 1000), Bdn("Less", 100, 1, 1000), Bdn("New", 100, 1, 0), Bdn("Unmeasured", 100, 1)),
            Run(Bdn("Same", 100, 1, 1050), Bdn("More", 100, 1, 2000), Bdn("Less", 100, 1, 0), Bdn("New", 100, 1, 64), Bdn("Unmeasured", 100, 1, 64))).Rows;
        Assert.Equal([AllocationChange.Same, AllocationChange.More, AllocationChange.Less, AllocationChange.More, AllocationChange.Unknown], rows.Select(r => r.Allocation));
        Assert.Equal(2.0, rows[1].AllocationRatio);
        Assert.Null(rows[3].AllocationRatio);
    }

    [Fact]
    public void WithoutIntervalsOrMinimumsInCommon_TheHeadlineAloneDecides_AndSaysSo()
    {
        var bare = new Benchmark { Key = "A", Group = "g", Name = "A", Statistics = new Statistics { Mean = 130 } };
        var row = RunComparer.Compare(Run(Bdn("A", 100, 1)), Run(bare)).Rows.Single();
        Assert.Equal(Verdict.Slower, row.Verdict);
        Assert.Equal(CompareRule.Headline, row.Rule);
        Assert.Equal("The time moved +30 %; the runs have no intervals or minimums in common to check it against.", row.Reason);
    }

    [Fact]
    public void RunsThatShouldNotBeCompared_SayWhy()
    {
        var suite = PerfSuiteReader.ReadFile(PerfSuiteReaderTests.Capture("2026-12-18-f6fce114-a11y-reader-fixes-before"));
        var debug = Run(Bdn("A", 100, 1)) with { Machine = new MachineInfo(Cpu: "Other CPU", Runtime: ".NET 10.0.12", Configuration: "Debug") };
        var c = RunComparer.Compare(Run(Bdn("A", 100, 1)), debug);
        Assert.Equal(
            ["They ran on different machines: Test CPU and Other CPU.",
             "They ran on different runtimes: .NET 11.0.1 and .NET 10.0.12.",
             "They were built differently: Release and Debug.",
             "The current run is a Debug build: its times say little."],
            c.Warnings);

        c = RunComparer.Compare(Run(Bdn("A", 100, 1)), suite);
        Assert.Contains("One run is a BenchmarkDotNet report and the other a perf-suite capture.", c.Warnings);
        Assert.Contains("The runs have no benchmark in common.", c.Warnings);
    }
}
