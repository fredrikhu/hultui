using System.Diagnostics;
using System.Text.Json;
using Tempo.Core;
using Tempo.Core.Reading;
using Xunit;
using Xunit.Abstractions;

namespace Tempo.Tests;

/// <summary>
/// The perf suite's captures, read from where the repository keeps them
/// (<c>samples/HultUI.Samples.PerfSuite/captures</c>): every one of them, and one row in detail.
/// </summary>
public sealed class PerfSuiteReaderTests(ITestOutputHelper output)
{
    internal static string Captures => Path.Combine(RepoRoot(), "samples", "HultUI.Samples.PerfSuite", "captures");

    internal static string Capture(string name) => Path.Combine(Captures, name + ".json");

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HultUI.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The tests run outside the repository: HultUI.slnx not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void ACapture_GivesItsScenarios_InNanosecondsPerStep()
    {
        var run = PerfSuiteReader.ReadFile(Capture("2026-12-18-f6fce114-a11y-reader-fixes-before"));
        Assert.Equal(RunFormat.PerfSuite, run.Format);
        Assert.Equal(TimeStatistic.Median, run.TimeStatistic);
        Assert.Equal("step-ab before (e8de4a57), Jit, pair 2", run.Title);
        Assert.Null(run.Commit);   // written as ""
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 5, 1, 0, TimeSpan.FromHours(1)), run.Time);
        Assert.Equal("SPELDATOR", run.Machine.Name);
        Assert.Equal(28, run.Machine.Cores);
        Assert.Equal(".NET 11.0.1", run.Machine.Runtime);
        Assert.Equal("Release", run.Machine.Configuration);
        Assert.Equal("5 rounds of 5 steps", run.Notes[0]);
        Assert.StartsWith("pinned to the 16 fastest", run.Notes[1]);

        var b = run.Benchmarks[0];
        Assert.Equal("layout/resize 2,000-row list", b.Key);
        Assert.Equal("layout", b.Group);
        Assert.Equal("resize 2,000-row list", b.Name);
        Assert.StartsWith("Window resize drag over a scrolled column", b.Description);
        Assert.Equal(1_692_300, b.Statistics!.Min!.Value, 3);
        Assert.Equal(1_888_000, b.Statistics.Median!.Value, 3);
        Assert.Null(b.Statistics.Mean);
        Assert.Null(b.Statistics.ConfidenceInterval);
        Assert.Equal(b.Statistics.Median, b.Time);
        Assert.Equal(25, b.Statistics.N);
        Assert.Equal(2.3 * 1024, b.AllocatedBytes!.Value, 6);
        Assert.Equal(["Build", "Style", "Layout", "Render", "Other"], b.Phases.Select(p => p.Name));
        Assert.Equal(1_157_600, b.Phases[2].Nanoseconds, 3);
        Assert.Equal(12002, b.Metrics.Single(m => m.Id == "elements").Value);
        Assert.Equal(0, b.Metrics.Single(m => m.Id == "shaped").Value);
    }

    [Fact]
    public void AScenariosFigureAndDetail_ComeAlong_AndOldCapturesWithoutShapedStillRead()
    {
        var old = PerfSuiteReader.ReadFile(Capture("2026-10-05-0091c80-bidi-before"));
        Assert.All(old.Benchmarks, b => Assert.DoesNotContain(b.Metrics, m => m.Id == "shaped"));
        Assert.Equal("4e2abe0", old.Commit);

        var withFigures = new DirectoryInfo(Captures).EnumerateFiles("*.json").OrderByDescending(f => f.Name)
            .Select(f => File.ReadAllText(f.FullName)).First(t => t.Contains("\"detail\"") && t.Contains("\"figureUnit\""));
        var run = PerfSuiteReader.Read(System.Text.Encoding.UTF8.GetBytes(withFigures), "figures.json");
        Assert.Contains(run.Benchmarks, b => b.Detail is not null);
        Assert.Contains(run.Benchmarks, b => b.Metrics.Any(m => m.Id == "figure" && m.Unit is { Length: > 0 }));
    }

    [Fact]
    public void EveryCaptureInTheRepository_Reads_AndOnlyProbeCapturesAreRefused()
    {
        var files = Directory.GetFiles(Captures, "*.json");
        Assert.True(files.Length > 1000, $"{files.Length} captures");
        var clock = Stopwatch.StartNew();
        var result = RunReader.Read(Captures);
        clock.Stop();
        output.WriteLine($"{result.Runs.Count} runs, {result.Problems.Count} refused, {clock.ElapsedMilliseconds} ms");

        var probes = files.Where(f =>
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(f));
            return doc.RootElement.GetProperty("results").ValueKind != JsonValueKind.Array;
        }).ToHashSet();
        Assert.NotEmpty(probes);
        Assert.Equal(probes.Order(), result.Problems.Select(p => p.Path).Order());
        Assert.All(result.Problems, p => Assert.Contains(" is not perf-suite results: its results are named measurements, not scenarios. It says it is: ", p.Message));
        Assert.Equal(files.Length - probes.Count, result.Runs.Count);
        Assert.All(result.Runs, r =>
        {
            Assert.NotEmpty(r.Benchmarks);
            Assert.NotNull(r.Time);
            Assert.All(r.Benchmarks, b => Assert.True(b.Time > 0 || b.Statistics?.Min == 0, $"{r.Source}: {b.Key}"));
        });
        // Oldest first.
        Assert.True(result.Runs.Zip(result.Runs.Skip(1)).All(p => p.First.Time <= p.Second.Time));
    }

    [Fact]
    public void AProbeCapture_SaysWhatItIs()
    {
        string probe = Directory.GetFiles(Captures, "*.json").First(f => File.ReadAllText(f).Contains("\"kind\""));
        var e = Assert.Throws<RunReadException>(() => PerfSuiteReader.ReadFile(probe));
        Assert.Matches(@"^\S+\.json is not perf-suite results: its results are named measurements, not scenarios\. It says it is: real-window .*probe", e.Message);
    }
}
