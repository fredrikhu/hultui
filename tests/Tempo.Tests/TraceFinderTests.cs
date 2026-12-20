using Tempo.Core;
using Tempo.Core.Reading;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// A benchmark and its profiles (plan 23 §4.2): BenchmarkDotNet names them by the benchmark's
/// escaped full name and the time its profiled run started, beside the reports; nothing in the
/// report points at them. The file names here are the spike's (spikes/TraceRead §1).
/// </summary>
public sealed class TraceFinderTests : IDisposable
{
    private readonly Scratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    [Theory]
    [InlineData("TraceRead.Bench.ParamsBench.Sum(N: 100, Label: \"b c\")", "TraceRead.Bench.ParamsBench.Sum(N_ 100, Label_ _b c_)")]
    [InlineData("A.B.M(Path: \"C:\\x/y\", Q: a|b<c>*?)", "A.B.M(Path_ _C__x_y_, Q_ a_b_c___)")]
    [InlineData("A.B.M(S: \"tab\tnew\nline\")", "A.B.M(S_ _tab_new_line_)")]
    [InlineData("TraceRead.Bench.HotBench.Hot", "TraceRead.Bench.HotBench.Hot")]
    public void Escape_IsBenchmarkDotNets_WithTheWindowsSet(string fullName, string stem) =>
        Assert.Equal(stem, TraceFinder.Escape(fullName));

    /// <summary>An artifacts folder as BenchmarkDotNet leaves it: the spike's reports in
    /// <c>results/</c> (trimmed to one case a class, so the parameter cases are written here), its
    /// profiles' names beside them (their contents are not read here).</summary>
    private string Artifacts(params string[] traces)
    {
        string root = _scratch.Folder();
        string results = Directory.CreateDirectory(Path.Combine(root, "results")).FullName;
        foreach (var type in new[] { "HotBench", "AllocBench" })
            File.Copy(BenchmarkDotNetReaderTests.Data("TraceRead", "results", $"TraceRead.Bench.{type}-report-full.json"),
                Path.Combine(results, $"TraceRead.Bench.{type}-report-full.json"));
        static string Case(int n, string label) => $$"""
            { "Namespace": "TraceRead.Bench", "Type": "ParamsBench", "Method": "Sum", "Parameters": "N={{n}}&Label={{label}}",
              "FullName": "TraceRead.Bench.ParamsBench.Sum(N: {{n}}, Label: \"{{label}}\")", "Statistics": { "N": 1, "Mean": 10, "Median": 10 } }
            """;
        File.WriteAllText(Path.Combine(results, "TraceRead.Bench.ParamsBench-report-full.json"),
            $$"""{ "Title": "TraceRead.Bench.ParamsBench", "Benchmarks": [ {{Case(100, "a")}}, {{Case(100, "b c")}}, {{Case(10000, "a")}} ] }""");
        foreach (var t in traces) File.WriteAllText(Path.Combine(root, t), "{}");
        File.WriteAllText(Path.Combine(root, "BenchmarkRun-20261218-225137.log"), "");
        return root;
    }

    [Fact]
    public void AnArtifactsFolder_LinksEachBenchmarkToItsProfiles_NewestFirst()
    {
        string root = Artifacts(
            "TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json",
            "TraceRead.Bench.HotBench.Hot-20261218-225220.nettrace",
            "TraceRead.Bench.HotBench.Hot-20261217-101500.nettrace",
            "TraceRead.Bench.ParamsBench.Sum(N_ 100, Label_ _b c_)-20261218-225248.speedscope.json",
            "TraceRead.Bench.ParamsBench.Sum(N_ 100, Label_ _a_)-20261218-225233.speedscope.json",
            "TraceRead.Bench.HotBench.Hot.speedscope.json",
            "unrelated-20261218-225220.txt");
        var run = BenchmarkDotNetReader.ReadFolder(root);

        var hot = run.Find("TraceRead.Bench.HotBench.Hot")!;
        Assert.Equal("TraceRead.Bench.HotBench.Hot", hot.FullName);
        Assert.Equal(2, hot.Traces.Count);
        var newest = hot.Traces[0];
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 12, 18, 22, 52, 20, DateTimeKind.Local)), newest.Time);
        Assert.Equal(Path.Combine(root, "TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json"), newest.Speedscope);
        Assert.Equal(Path.Combine(root, "TraceRead.Bench.HotBench.Hot-20261218-225220.nettrace"), newest.NetTrace);
        Assert.Equal(newest.Speedscope, newest.Path);
        Assert.Null(newest.Variant);
        Assert.Null(hot.Traces[1].Speedscope);
        Assert.Equal(hot.Traces[1].NetTrace, hot.Traces[1].Path);

        // Parameters with quotes, a space and colons, each to its own case.
        var bc = run.Benchmarks.Single(b => b.Label == "Sum(N=100, Label=b c)");
        Assert.EndsWith("Sum(N_ 100, Label_ _b c_)-20261218-225248.speedscope.json", Assert.Single(bc.Traces).Path);
        var a = run.Benchmarks.Single(b => b.Label == "Sum(N=100, Label=a)");
        Assert.EndsWith("Sum(N_ 100, Label_ _a_)-20261218-225233.speedscope.json", Assert.Single(a.Traces).Path);

        Assert.Empty(run.Benchmarks.Single(b => b.Label == "Sum(N=10000, Label=a)").Traces);
        Assert.All(run.Benchmarks.Where(b => b.Group == "AllocBench"), b => Assert.Empty(b.Traces));
    }

    [Fact]
    public void AReportOpenedByItself_FindsTheProfilesAboveItsResultsFolder()
    {
        string root = Artifacts("TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json");
        var run = BenchmarkDotNetReader.ReadFile(Path.Combine(root, "results", "TraceRead.Bench.HotBench-report-full.json"));
        Assert.Single(run.Find("TraceRead.Bench.HotBench.Hot")!.Traces);

        // And a report with no profiles anywhere near it has none.
        Assert.All(BenchmarkDotNetReader.ReadFile(BenchmarkDotNetReaderTests.Data("TraceRead", "results", "TraceRead.Bench.HotBench-report-full.json")).Benchmarks,
            b => Assert.Empty(b.Traces));
    }

    [Fact]
    public void SeveralJobs_GiveEachProfileItsVariant()
    {
        var traces = new[]
        {
            new TraceFile("A.B.M-net8.0", DateTimeOffset.Now, "x.speedscope.json", null),
            new TraceFile("A.B.M", DateTimeOffset.Now.AddHours(-1), "y.speedscope.json", null),
            new TraceFile("A.B.M2", DateTimeOffset.Now, "z.speedscope.json", null),
            new TraceFile("A.B.M-net8.0-extra", DateTimeOffset.Now, "w.speedscope.json", null),
            new TraceFile("A.B.M(N_ 1)", DateTimeOffset.Now, "v.speedscope.json", null),
        };
        var found = TraceFinder.For(traces, "A.B.M");
        Assert.Equal([("A.B.M-net8.0", "net8.0"), ("A.B.M", null)], found.Select(t => (t.Stem, t.Variant)));
    }

    [Theory]
    [InlineData("TraceRead.Bench.HotBench.Hot-20261218-225220.nettrace", "TraceRead.Bench.HotBench.Hot", false)]
    [InlineData("A-B-20261218-225220.SPEEDSCOPE.JSON", "A-B", true)]
    [InlineData("Hot-20261318-225220.nettrace", null, false)]
    [InlineData("Hot-20261218225220.nettrace", null, false)]
    [InlineData("Hot.nettrace", null, false)]
    [InlineData("Hot-20261218-225220.json", null, false)]
    public void ProfileNames_ReadAsStemAndTime(string fileName, string? stem, bool speedscope)
    {
        var name = TraceFinder.Parse(fileName);
        Assert.Equal(stem, name?.Stem);
        if (name is { } n) Assert.Equal(speedscope, n.Speedscope);
    }
}
