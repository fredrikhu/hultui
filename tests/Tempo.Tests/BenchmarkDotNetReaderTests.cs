using System.Text;
using Tempo.Core;
using Tempo.Core.Reading;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// BenchmarkDotNet's JSON reports (plan 23 §4.2): the TraceRead spike's real ones (0.16.0-preview.2,
/// trimmed to their first benchmark), and hand-made ones for what the spike's could not show:
/// several jobs, a failed case, NaN written both ways, 0.15's overhead stages, a byte-order mark.
/// </summary>
public sealed class BenchmarkDotNetReaderTests : IDisposable
{
    private readonly Scratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    internal static string Data(params string[] parts) => Path.Combine([AppContext.BaseDirectory, "Data", .. parts]);

    private static BenchmarkRun Spike(string type) =>
        BenchmarkDotNetReader.ReadFile(Data("TraceRead", "results", $"TraceRead.Bench.{type}-report-full.json"));

    [Fact]
    public void ARealReport_GivesItsCase_WithTheStatisticsInNanosecondsPerOperation()
    {
        var run = Spike("HotBench");
        Assert.Equal(RunFormat.BenchmarkDotNet, run.Format);
        Assert.Equal(TimeStatistic.Mean, run.TimeStatistic);
        Assert.Equal("TraceRead.Bench.HotBench", run.Title);
        Assert.Equal("Intel Core i7-14700K", run.Machine.Cpu);
        Assert.Equal(28, run.Machine.Cores);
        Assert.Equal(".NET 11.0.1 (11.0.1, 11.0.126.57004)", run.Machine.Runtime);
        Assert.Equal("Release", run.Machine.Configuration);
        Assert.Equal("BenchmarkDotNet 0.16.0-preview.2", run.Machine.Tool);
        Assert.Empty(run.Notes);

        var b = Assert.Single(run.Benchmarks);
        Assert.Equal("TraceRead.Bench.HotBench.Hot", b.Key);
        Assert.Equal("HotBench", b.Group);
        Assert.Equal("Hot", b.Name);
        Assert.Equal("Hot", b.Label);
        Assert.Equal("TraceRead.Bench", b.Namespace);
        Assert.Empty(b.Parameters);
        Assert.Equal("ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3)", b.Job);
        var s = b.Statistics!;
        Assert.Equal(63923.388671875, s.Mean);
        Assert.Equal(63923.388671875, b.Time);
        Assert.Equal(64055.94482421875, s.Median);
        Assert.Equal(63658.04443359375, s.Min);
        Assert.Equal(3, s.N);
        Assert.Equal(3, s.Samples.Count);
        var ci = s.ConfidenceInterval!;
        Assert.Equal(59731.074621503794, ci.Lower);
        Assert.Equal(68115.7027222462, ci.Upper);
        Assert.Equal(4192.314050371209, ci.Margin);
        Assert.Equal(99.9, ci.Level);   // Level 12 is L999
        // No [MemoryDiagnoser] on HotBench: Memory and Metrics are missing, not zero.
        Assert.Null(b.AllocatedBytes);
        Assert.Empty(b.Metrics);
    }

    [Fact]
    public void WithTheMemoryDiagnoser_AllocationsAndGcCountsComeAlong()
    {
        var b = Assert.Single(Spike("AllocBench").Benchmarks);
        Assert.Equal(568, b.AllocatedBytes);
        Assert.Equal(["Gen0Collects", "Gen1Collects", "Gen2Collects", "Allocated Memory"], b.Metrics.Select(m => m.Id));
        Assert.Equal("Gen0", b.Metrics[0].Name);
        Assert.Equal(0.032901763916015625, b.Metrics[0].Value);
        Assert.Equal("B", b.Metrics[3].Unit);
    }

    [Fact]
    public void Parameters_AreReadFromTheFullName_AndTheJobFromTheDisplayInfo()
    {
        var b = Assert.Single(Spike("ParamsBench").Benchmarks);
        Assert.Equal("TraceRead.Bench.ParamsBench.Sum(N: 100, Label: \"a\")", b.Key);
        Assert.Equal([new Parameter("N", "100"), new Parameter("Label", "a")], b.Parameters);
        Assert.Equal("Sum(N=100, Label=a)", b.Label);
        Assert.Equal("ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3)", b.Job);
    }

    [Fact]
    public void TheArtifactsFolder_IsOneRun_TimedByItsRunLog()
    {
        string root = _scratch.Folder();
        string results = Directory.CreateDirectory(Path.Combine(root, "results")).FullName;
        foreach (var f in Directory.EnumerateFiles(Data("TraceRead", "results")))
            File.Copy(f, Path.Combine(results, Path.GetFileName(f)));
        // The brief report of a class with a full one is passed over; other files are not reports.
        File.WriteAllText(Path.Combine(results, "TraceRead.Bench.HotBench-report-brief.json"), "{ not read }");
        File.WriteAllText(Path.Combine(results, "TraceRead.Bench.HotBench-report.csv"), "Method,Mean");
        File.WriteAllText(Path.Combine(root, "BenchmarkRun-20261218-101500.log"), "");
        File.WriteAllText(Path.Combine(root, "BenchmarkRun-20261217-090000.log"), "");

        foreach (var opened in new[] { root, results })
        {
            var run = BenchmarkDotNetReader.ReadFolder(opened);
            Assert.Equal(opened, run.Source);
            Assert.Equal("3 benchmark classes", run.Title);
            Assert.Equal(["AllocBench", "HotBench", "ParamsBench"], run.Benchmarks.Select(b => b.Group));
            Assert.Equal(new DateTime(2026, 12, 18, 10, 15, 0), run.Time!.Value.DateTime);
        }
    }

    [Fact]
    public void AFolderWithoutReports_SaysWhatItLookedFor()
    {
        var e = Assert.Throws<RunReadException>(() => BenchmarkDotNetReader.ReadFolder(_scratch.Folder()));
        Assert.Contains("has no BenchmarkDotNet reports (results/*-report-full.json)", e.Message);
    }

    // ── Hand-made reports ──

    private static string Case(string displayInfo, string method, string fullName, string parameters, string statistics, string extra = "") => $$"""
        {
          "DisplayInfo": "{{displayInfo}}",
          "Namespace": "Edge", "Type": "Jobs", "Method": "{{method}}", "MethodTitle": "{{method}}",
          "Parameters": "{{parameters}}", "FullName": "{{fullName}}",
          "Statistics": {{statistics}}{{extra}}
        }
        """;

    private const string Stats = """
        { "OriginalValues": [10, 12, 11], "N": 3, "Min": 10, "Median": 11, "Mean": 11, "Max": 12,
          "StandardError": 0.5, "StandardDeviation": 1,
          "ConfidenceInterval": { "Margin": 2, "Lower": 9, "Upper": 13, "Level": "L99" } }
        """;

    private static string Report(params string[] cases) => $$"""
        {
          "Title": "Edge.Jobs",
          "HostEnvironmentInfo": { "BenchmarkDotNetVersion": "0.15.8", "ProcessorName": "Test CPU", "Configuration": "DEBUG", "HasAttachedDebugger": true },
          "Benchmarks": [ {{string.Join(",\n", cases)}} ]
        }
        """;

    private static BenchmarkRun Read(string json) => BenchmarkDotNetReader.Read(Encoding.UTF8.GetBytes(json), "Edge.Jobs-report-full.json");

    [Fact]
    public void OneCaseUnderTwoJobs_GetsTheJobInItsKey()
    {
        var run = Read(Report(
            Case("Jobs.Parse: Job-AAAAAA(Runtime=.NET 10.0)", "Parse", "Edge.Jobs.Parse", "", Stats),
            Case("Jobs.Parse: Job-BBBBBB(Runtime=.NET 11.0)", "Parse", "Edge.Jobs.Parse", "", Stats),
            Case("Jobs.Write: DefaultJob", "Write", "Edge.Jobs.Write", "", Stats)));
        Assert.Equal(["Edge.Jobs.Parse [Job-AAAAAA(Runtime=.NET 10.0)]", "Edge.Jobs.Parse [Job-BBBBBB(Runtime=.NET 11.0)]", "Edge.Jobs.Write"],
            run.Benchmarks.Select(b => b.Key));
        Assert.Equal("DefaultJob", run.Benchmarks[2].Job);
        Assert.Equal(99, run.Benchmarks[0].Statistics!.ConfidenceInterval!.Level);
    }

    [Fact]
    public void ADebugRunWithADebuggerAttached_SaysSo()
    {
        var run = Read(Report(Case("Jobs.Write: DefaultJob", "Write", "Edge.Jobs.Write", "", Stats)));
        Assert.Equal("Debug", run.Machine.Configuration);
        Assert.True(run.Machine.IsDebug);
        Assert.Equal(["A debugger was attached while it ran."], run.Notes);
    }

    [Fact]
    public void AFailedCase_HasNoStatistics_WhetherNullOrAllNaN()
    {
        var run = Read(Report(
            Case("Jobs.Throws: DefaultJob", "Throws", "Edge.Jobs.Throws", "", "null"),
            Case("Jobs.Nan: DefaultJob", "Nan", "Edge.Jobs.Nan", "", """{ "N": 0, "Mean": "NaN", "Median": "NaN", "Min": "NaN" }"""),
            Case("Jobs.Ok: DefaultJob", "Ok", "Edge.Jobs.Ok", "", Stats)));
        Assert.True(run.Benchmarks[0].Failed);
        Assert.True(run.Benchmarks[1].Failed);
        Assert.Null(run.Benchmarks[1].Time);
        Assert.False(run.Benchmarks[2].Failed);
    }

    [Fact]
    public void BareNaNAndInfinity_AreReadAsNotMeasured_AndStringsKeepTheirWords()
    {
        var run = Read(Report(Case("Jobs.Odd: DefaultJob", "Odd", "Edge.Jobs.Odd(Text: \\\"NaN\\\")", "Text=NaN",
            """{ "N": 3, "Mean": 11, "Median": 11, "Min": 10, "Max": Infinity, "StandardError": NaN, "StandardDeviation": -Infinity }""")));
        var b = Assert.Single(run.Benchmarks);
        Assert.Equal(11, b.Time);
        Assert.Null(b.Statistics!.Max);
        Assert.Null(b.Statistics.StandardError);
        Assert.Null(b.Statistics.StandardDeviation);
        Assert.Equal([new Parameter("Text", "NaN")], b.Parameters);
    }

    [Fact]
    public void WithoutOriginalValues_TheSamplesAreTheMeasuredIterations_PerOperation()
    {
        // 0.15 also records the overhead stages; only Workload/Actual is the benchmark's own.
        const string measurements = """
            , "Measurements": [
              { "IterationMode": "Overhead", "IterationStage": "Actual", "Operations": 1000, "Nanoseconds": 500 },
              { "IterationMode": "Workload", "IterationStage": "Warmup", "Operations": 1000, "Nanoseconds": 99000 },
              { "IterationMode": "Workload", "IterationStage": "Actual", "Operations": 1000, "Nanoseconds": 11000 },
              { "IterationMode": "Workload", "IterationStage": "Actual", "Operations": 1000, "Nanoseconds": 12500 },
              { "IterationMode": "Workload", "IterationStage": "Result", "Operations": 1000, "Nanoseconds": 10500 }
            ]
            """;
        var run = Read(Report(Case("Jobs.Old: DefaultJob", "Old", "Edge.Jobs.Old", "",
            """{ "N": 2, "Mean": 11.75, "Median": 11.75, "Min": 11 }""", measurements)));
        Assert.Equal([11.0, 12.5], run.Benchmarks[0].Statistics!.Samples);
    }

    [Fact]
    public void AByteOrderMark_IsNoObstacle()
    {
        byte[] json = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Report(Case("Jobs.Write: DefaultJob", "Write", "Edge.Jobs.Write", "", Stats)))];
        Assert.Single(BenchmarkDotNetReader.Read(json, "bom.json").Benchmarks);
    }

    [Fact]
    public void BrokenJson_IsAProblemNamingTheFile()
    {
        var e = Assert.Throws<RunReadException>(() => BenchmarkDotNetReader.Read("{ \"Benchmarks\": [ "u8, "Broken-report-full.json"));
        Assert.StartsWith("Broken-report-full.json is not valid JSON:", e.Message);
        e = Assert.Throws<RunReadException>(() => BenchmarkDotNetReader.Read("{ \"Title\": \"x\" }"u8, "Empty-report-full.json"));
        Assert.Equal("Empty-report-full.json is not a BenchmarkDotNet report: it has no benchmarks.", e.Message);
    }

    [Fact]
    public void ClassesOfOneNameInTwoNamespaces_AreGroupedByTheirFullNames()
    {
        string json = """
            { "Title": "two", "Benchmarks": [
              { "Namespace": "A", "Type": "Parse", "Method": "Run", "FullName": "A.Parse.Run", "Statistics": { "Mean": 1, "Median": 1 } },
              { "Namespace": "B", "Type": "Parse", "Method": "Run", "FullName": "B.Parse.Run", "Statistics": { "Mean": 2, "Median": 2 } },
              { "Namespace": "B", "Type": "Write", "Method": "Run", "FullName": "B.Write.Run", "Statistics": { "Mean": 3, "Median": 3 } }
            ] }
            """;
        var run = BenchmarkDotNetReader.Read(Encoding.UTF8.GetBytes(json), "two.json");
        Assert.Equal(["A.Parse", "B.Parse", "Write"], run.Benchmarks.Select(b => b.Group));
    }
}
