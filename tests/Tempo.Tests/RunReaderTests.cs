using Tempo.Core;
using Tempo.Core.Reading;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// Opening files and folders: a file is told by its top-level names, not its name; an artifacts
/// folder is one run; any other folder is a run per file; what is not a run is a problem beside
/// the runs, never in place of them.
/// </summary>
public sealed class RunReaderTests : IDisposable
{
    private readonly Scratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    private static string Spike(string type) =>
        Path.Combine(AppContext.BaseDirectory, "Data", "TraceRead", "results", $"TraceRead.Bench.{type}-report-full.json");

    [Fact]
    public void EachFormat_IsKnownByWhatIsInIt_WhateverTheFileIsCalled()
    {
        string dir = _scratch.Folder();
        string bdn = Path.Combine(dir, "renamed.txt");
        File.Copy(Spike("HotBench"), bdn);
        string suite = Path.Combine(dir, "capture.data");
        File.Copy(PerfSuiteReaderTests.Capture("2026-12-18-f6fce114-a11y-reader-fixes-before"), suite);
        Assert.Equal(RunFormat.BenchmarkDotNet, RunReader.ReadFile(bdn).Format);
        Assert.Equal(RunFormat.PerfSuite, RunReader.ReadFile(suite).Format);
    }

    [Theory]
    [InlineData("profile.speedscope.json", """{ "$schema": "https://www.speedscope.app/file-format-schema.json", "shared": { "frames": [] }, "profiles": [] }""", "is a Speedscope profile; Tempo reads profiles from plan 23 step 5.")]
    [InlineData("Ns.Type.Hot-20261218-101500.nettrace", "Nettrace", "is a trace; Tempo reads traces from plan 23 step 5.")]
    [InlineData("list.json", "[1, 2, 3]", "is not a JSON object: Tempo reads BenchmarkDotNet reports and perf-suite captures.")]
    [InlineData("settings.json", """{ "theme": "dark" }""", "is neither a BenchmarkDotNet report nor a perf-suite capture.")]
    [InlineData("notes.json", "these are notes", "is not a JSON object: Tempo reads BenchmarkDotNet reports and perf-suite captures.")]
    public void WhatIsNotARun_SaysWhatItIs(string name, string content, string message)
    {
        string path = Path.Combine(_scratch.Folder(), name);
        File.WriteAllText(path, content);
        var e = Assert.Throws<RunReadException>(() => RunReader.ReadFile(path));
        Assert.Equal($"{name} {message}", e.Message);
    }

    [Fact]
    public void AFolderOfFiles_IsARunPerFile_OldestFirst_WithTheRestAsProblems()
    {
        string dir = _scratch.Folder();
        foreach (var name in new[] { "2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps-after", "2026-10-05-0091c80-bidi-before" })
            File.Copy(PerfSuiteReaderTests.Capture(name), Path.Combine(dir, name + ".json"));
        string report = Path.Combine(dir, "params.json");
        File.Copy(Spike("ParamsBench"), report);
        File.SetLastWriteTime(report, DateTime.Now);   // a copy keeps the source's time
        File.WriteAllText(Path.Combine(dir, "broken.json"), "{ \"results\": [ { \"name\": ");
        File.WriteAllText(Path.Combine(dir, "readme.md"), "not looked at");

        var result = RunReader.Read(dir);
        // Captures by their own dates; the BenchmarkDotNet report has none, so its file's time: now.
        Assert.Equal(["2026-10-05-0091c80-bidi-before.json", "2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps-after.json", "params.json"],
            result.Runs.Select(r => Path.GetFileName(r.Source)));
        Assert.Equal([RunFormat.PerfSuite, RunFormat.PerfSuite, RunFormat.BenchmarkDotNet], result.Runs.Select(r => r.Format));
        var problem = Assert.Single(result.Problems);
        Assert.EndsWith("broken.json", problem.Path);
        Assert.StartsWith("broken.json is not valid JSON:", problem.Message);
    }

    [Fact]
    public void FilesAndFolders_OpenTogether()
    {
        string artifacts = _scratch.Folder();
        Directory.CreateDirectory(Path.Combine(artifacts, "results"));
        File.Copy(Spike("HotBench"), Path.Combine(artifacts, "results", "TraceRead.Bench.HotBench-report-full.json"));
        var result = RunReader.Read([artifacts, PerfSuiteReaderTests.Capture("2026-12-18-f6fce114-a11y-reader-fixes-before"), Path.Combine(artifacts, "gone.json")]);
        Assert.Equal(2, result.Runs.Count);
        Assert.Contains(result.Runs, r => r.Source == artifacts && r.Format == RunFormat.BenchmarkDotNet);
        Assert.Equal("gone.json does not exist.", Assert.Single(result.Problems).Message);
    }
}
