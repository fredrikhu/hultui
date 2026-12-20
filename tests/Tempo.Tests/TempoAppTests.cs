using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Headless;
using Tempo.Core;
using Tempo.Core.Comparing;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// Tempo's window, hosted headlessly: opening files and folders, the runs list, the overview, the
/// compare view and the details pane, on the spike's BenchmarkDotNet reports and the repository's
/// perf-suite captures.
/// </summary>
[Collection(Headless)]
public sealed class TempoAppTests : IDisposable
{
    internal const string Headless = "Tempo headless";

    private const string Before = "2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps-before";
    private const string After = "2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps-after";

    private readonly Scratch _scratch = new();
    private readonly string _folder;

    public TempoAppTests() => _folder = _scratch.Folder();

    public void Dispose() => _scratch.Dispose();

    private static string Spike(string type) =>
        Path.Combine(AppContext.BaseDirectory, "Data", "TraceRead", "results", $"TraceRead.Bench.{type}-report-full.json");

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    private (HeadlessSession Session, TempoApp App) Host(int width = 1280, int height = 800)
    {
        var session = HeadlessSession.Create(width, height);
        var app = new TempoApp(session.Application, session.Window.Window, new TempoSettings(SettingsPath));
        session.Application.Theme = TempoApp.ThemeFor(new TempoSettingsData());
        session.Application.SetRoot(app.Mount());
        session.PumpFrame();
        return (session, app);
    }

    /// <summary>Opens and waits for the read: it runs on the pool, and its runs arrive by a post
    /// the next pump runs.</summary>
    private static void OpenAndWait(HeadlessSession session, TempoApp app, params string[] paths)
    {
        app.Open(paths);
        FinishRead(session, app);
    }

    private static void FinishRead(HeadlessSession session, TempoApp app)
    {
        Assert.True(app.LastRead.Wait(TimeSpan.FromSeconds(30)), "the read did not finish");
        session.PumpFrame();
        Assert.False(app.IsReading);
    }

    [Fact]
    public void WithNothingOpen_ItSaysWhatItReads_AndOffersTheOpenButtons()
    {
        var (session, _) = Host();
        using var _s = session;
        Assert.NotNull(session.Window.FindByText("No results open"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Open files"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Open folder"));
        Assert.Equal("Tempo", session.Window.Window.Title);
    }

    [Fact]
    public void AReport_IsShownWithABarPerBenchmark_AndItsTitleInTheWindow()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("HotBench"));

        var run = Assert.Single(app.Runs);
        Assert.Same(run, app.Shown);
        Assert.Equal($"{run.Title} — Tempo", session.Window.Window.Title);
        Assert.NotNull(session.Window.FindByAutomationId("tempo-time-chart"));
        Assert.Null(session.Window.FindByText("No results open"));
        Assert.Equal(run.Benchmarks.Count(b => !b.Failed), app.OverviewRows(run).Count);
    }

    [Fact]
    public void AnArtifactsFolder_IsOneRun()
    {
        string artifacts = Path.Combine(_folder, "BenchmarkDotNet.Artifacts");
        string results = Directory.CreateDirectory(Path.Combine(artifacts, "results")).FullName;
        foreach (var type in new[] { "AllocBench", "HotBench", "ParamsBench" })
            File.Copy(Spike(type), Path.Combine(results, Path.GetFileName(Spike(type))));

        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, artifacts);

        var run = Assert.Single(app.Runs);
        Assert.Equal(3, run.Benchmarks.Select(b => b.Group).Distinct().Count());
        Assert.Empty(app.Problems);
    }

    [Fact]
    public void FilesThatCannotBeRead_AreListedWithWhy_BesideTheRunsThatCould()
    {
        string broken = Path.Combine(_folder, "broken.json");
        File.WriteAllText(broken, "{ \"Title\": ");
        string missing = Path.Combine(_folder, "missing.json");

        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("HotBench"), broken, missing);

        Assert.Single(app.Runs);
        Assert.Equal(2, app.Problems.Count);
        Assert.Contains(app.Problems, p => p.Path == broken && p.Message.Contains("not valid JSON", StringComparison.Ordinal));
        Assert.NotNull(session.Window.FindByText("broken.json"));
        Assert.NotNull(session.Window.FindByText("missing.json"));

        session.Window.FindByRole(AccessibilityRole.Button, "Clear the files not read")!.Click();
        session.PumpFrame();
        Assert.Empty(app.Problems);
        Assert.Null(session.Window.FindByText("broken.json"));
    }

    [Fact]
    public void AProfileOrFrameTimes_IsReadButNotShownYet_AndSaysSo()
    {
        // Step 5b reads them; the views that show them are step 5c. Until then, each is a line
        // in the list of files not shown, saying what it is, beside the runs that are.
        var (session, app) = Host();
        using var _s = session;
        string profile = Path.Combine(AppContext.BaseDirectory, "Data", "Profiles", "fixture.speedscope.json");
        string frames = Path.Combine(AppContext.BaseDirectory, "Data", "FrameTimes", "tempo-frames.csv");
        OpenAndWait(session, app, Spike("HotBench"), profile, frames);

        Assert.Single(app.Runs);
        Assert.Equal(["fixture.speedscope.json is a profile; Tempo shows profiles from plan 23 step 5c.",
            "tempo-frames.csv is a frame-times file; Tempo shows frame times from plan 23 step 5c."], app.Problems.Select(p => p.Message));
        Assert.NotNull(session.Window.FindByText("fixture.speedscope.json"));
    }

    [Fact]
    public void OpeningAFileAgain_ReplacesItsRun_AndReadingItFixedClearsItsProblem()
    {
        string file = Path.Combine(_folder, "TraceRead.Bench.HotBench-report-full.json");
        File.WriteAllText(file, "not json");

        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, file);
        Assert.Empty(app.Runs);
        Assert.Single(app.Problems);
        Assert.NotNull(session.Window.FindByText("Nothing could be read"));

        File.Copy(Spike("HotBench"), file, overwrite: true);
        OpenAndWait(session, app, file);
        Assert.Single(app.Runs);
        Assert.Empty(app.Problems);

        var first = app.Runs[0];
        OpenAndWait(session, app, file);
        Assert.Single(app.Runs);
        Assert.NotSame(first, app.Runs[0]);
        Assert.Same(app.Runs[0], app.Shown);
    }

    [Fact]
    public void TwoCaptures_AreCompared_TheNewestAsTheCurrentRun_AsTheSuiteComparesThem()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, PerfSuiteReaderTests.Capture(After), PerfSuiteReaderTests.Capture(Before));

        Assert.Equal(2, app.Runs.Count);
        Assert.EndsWith(Before + ".json", app.Base!.Source, StringComparison.Ordinal);
        Assert.EndsWith(After + ".json", app.Current!.Source, StringComparison.Ordinal);

        // The tab's badge counts the changes: 2 slower and 36 faster (RunComparerTests).
        var compareTab = session.Window.Find(n => n.Role == AccessibilityRole.Tab && n.Name?.StartsWith("Compare", StringComparison.Ordinal) == true);
        Assert.NotNull(compareTab);
        Assert.Equal("Compare 38", compareTab!.Name);

        compareTab.Click();
        session.PumpFrame();
        Assert.Equal(TempoApp.View.Compare, app.CurrentView);
        Assert.NotNull(session.Window.FindByAutomationId("tempo-ratio-chart"));
        Assert.NotNull(session.Window.FindByText("2 slower"));
        Assert.NotNull(session.Window.FindByText("36 faster"));
        Assert.Equal(261, app.CompareRows(app.Comparison!).Count);
    }

    [Fact]
    public void ChangesOnly_LeavesTheRowsThatMoved_AndTheThresholdChangesWhichDid()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, PerfSuiteReaderTests.Capture(Before), PerfSuiteReaderTests.Capture(After));
        app.Show(TempoApp.View.Compare);
        session.PumpFrame();

        session.Window.FindByRole(AccessibilityRole.Checkbox, "Changes only")!.Click();
        session.PumpFrame();
        var rows = app.CompareRows(app.Comparison!);
        Assert.Equal(38, rows.Count);
        Assert.All(rows, r => Assert.NotEqual(Verdict.Unchanged, r.Verdict));

        // A higher threshold calls fewer changes; the setting is kept for the next start.
        app.SetThreshold(30);
        session.PumpFrame();
        Assert.True(app.CompareRows(app.Comparison!).Count < 38);
        Assert.Equal(0.30, app.Comparison!.Threshold, 9);
        Assert.Equal(30, new TempoSettings(SettingsPath).Data.ThresholdPercent);
    }

    [Fact]
    public void InTheCompareView_PickingARunMakesItCurrent_AndPickingTheBaseSwapsThem()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("AllocBench"), Spike("HotBench"), Spike("ParamsBench"));
        Assert.Equal(3, app.Runs.Count);
        var (base0, current0) = (app.Base!, app.Current!);

        app.Show(TempoApp.View.Compare);
        var other = app.Runs.First(r => !ReferenceEquals(r, base0) && !ReferenceEquals(r, current0));
        app.Pick(other);
        Assert.Same(other, app.Current);
        Assert.Same(base0, app.Base);

        app.Pick(base0);
        Assert.Same(base0, app.Current);
        Assert.Same(other, app.Base);

        app.Swap();
        Assert.Same(other, app.Current);
        Assert.Same(base0, app.Base);
        session.PumpFrame();
    }

    [Fact]
    public void TheRunsList_WalksWithTheArrowKeys_AndCtrlWClosesTheShownRun()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("AllocBench"), Spike("HotBench"), Spike("ParamsBench"));
        var newest = app.Shown!;
        Assert.Same(app.Runs[^1], newest);

        var list = session.Window.FindByAutomationId("tempo-runs");
        Assert.NotNull(list);
        list!.Focus();
        session.Window.PressKey(KeyCode.Up);
        session.PumpFrame();
        Assert.Same(app.Runs[^2], app.Shown);
        session.Window.PressKey(KeyCode.Home);
        session.PumpFrame();
        Assert.Same(app.Runs[0], app.Shown);

        var shown = app.Shown!;
        session.Window.PressKey(KeyCode.W, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.Equal(2, app.Runs.Count);
        Assert.DoesNotContain(shown, app.Runs);
        Assert.Same(app.Runs[0], app.Shown);
    }

    [Fact]
    public void RunsWithTheSameTime_ShowTheLastOpened()
    {
        // A fresh checkout gives every file one time, and a BenchmarkDotNet report without its
        // own date takes the file's: CI saw the first run read shown, not the last listed.
        var stamp = new DateTime(2026, 12, 20, 2, 36, 57, DateTimeKind.Local);
        var paths = new List<string>();
        foreach (var type in new[] { "AllocBench", "HotBench", "ParamsBench" })
        {
            string copy = Path.Combine(_folder, Path.GetFileName(Spike(type)));
            File.Copy(Spike(type), copy);
            File.SetLastWriteTime(copy, stamp);
            paths.Add(copy);
        }
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, [.. paths]);

        Assert.Equal(3, app.Runs.Count);
        Assert.Same(app.Runs[^1], app.Shown);
        Assert.Same(app.Runs[^1], app.Current);
        Assert.Same(app.Runs[^2], app.Base);
    }

    [Fact]
    public void ClosingARunOfThePair_KeepsTwoRunsCompared()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("AllocBench"), Spike("HotBench"), Spike("ParamsBench"));
        var current = app.Current!;
        app.Close(current);
        Assert.NotNull(app.Base);
        Assert.NotNull(app.Current);
        Assert.NotSame(app.Base, app.Current);
        Assert.DoesNotContain(current, app.Runs);

        app.Close(app.Base!);
        Assert.Null(app.Base);
        Assert.Same(app.Runs[0], app.Current);
        session.PumpFrame();
        Assert.NotNull(session.Window.FindByAutomationId("tempo-runs"));
    }

    [Fact]
    public void TheFilter_NarrowsTheBars_AndSaysHowManyOfHowMany()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, PerfSuiteReaderTests.Capture(After));
        var run = app.Shown!;
        Assert.Equal(261, app.OverviewRows(run).Count);

        var filter = session.Window.FindByAutomationId("tempo-filter");
        Assert.NotNull(filter);
        filter!.Click();
        session.Window.TypeText("RowHeights");
        session.PumpFrame();

        var rows = app.OverviewRows(run);
        Assert.InRange(rows.Count, 1, 260);
        Assert.All(rows, b => Assert.Contains("RowHeights", b.Label, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(session.Window.FindByText($"{rows.Count} of 261 benchmarks"));

        // The compare view filters with the same words.
        OpenAndWait(session, app, PerfSuiteReaderTests.Capture(Before));
        app.Show(TempoApp.View.Compare);
        session.PumpFrame();
        Assert.Equal(rows.Count, app.CompareRows(app.Comparison!).Count);
    }

    [Fact]
    public void GroupingAndSorting_OrderTheBars()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, PerfSuiteReaderTests.Capture(After));
        var run = app.Shown!;

        var rows = app.OverviewRows(run);
        // Grouped by type, a group stays together, in the order it first comes in the file.
        var groups = rows.Select(b => b.Group).ToList();
        var order = groups.Distinct().ToList();
        Assert.Equal(order, run.Benchmarks.Where(b => !b.Failed).Select(b => b.Group).Distinct().ToList());
        for (int i = 1; i < groups.Count; i++)
            Assert.True(order.IndexOf(groups[i - 1]) <= order.IndexOf(groups[i]));

        session.Window.FindByAutomationId("tempo-sort")!.Focus();
        var sort = session.GetByTestId("tempo-sort");
        sort.SelectOption("Slowest first");
        session.PumpFrame();
        rows = app.OverviewRows(run);
        foreach (var group in rows.GroupBy(b => b.Group))
        {
            var times = group.Select(b => b.Time ?? 0).ToList();
            Assert.Equal(times.OrderByDescending(t => t).ToList(), times);
        }
    }

    [Fact]
    public void ASelectedBenchmark_HasItsNumbersInTheDetails_AndInCompareTheRulesReason()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, PerfSuiteReaderTests.Capture(Before), PerfSuiteReaderTests.Capture(After));
        Assert.NotNull(session.Window.FindByText("Select a bar to see its numbers."));

        const string key = "virtual/rebuild beside a 20,000-row RowHeights list";
        app.Select(key);
        session.PumpFrame();
        var title = session.Window.FindByAutomationId("tempo-details-title");
        Assert.NotNull(title);
        Assert.NotNull(session.Window.FindByText("Median"));
        Assert.NotNull(session.Window.FindByText("Phases"));

        app.Show(TempoApp.View.Compare);
        session.PumpFrame();
        Assert.NotNull(session.Window.FindByText("The minimum moved +36 % and the median +43 %, both past ±10 %."));
        Assert.NotNull(session.Window.FindByText("Base"));
        Assert.NotNull(session.Window.FindByText("Current"));
    }

    [Fact]
    public void TheChart_SelectsABarWithTheKeyboard()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("HotBench"));
        var chart = session.Window.FindByAutomationId("tempo-time-chart");
        Assert.NotNull(chart);
        chart!.Focus();
        session.Window.PressKey(KeyCode.Down);
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();
        Assert.NotNull(app.SelectedKey);
        Assert.Contains(app.Shown!.Benchmarks, b => b.Key == app.SelectedKey);
        Assert.NotNull(session.Window.FindByAutomationId("tempo-details-title"));
    }

    [Fact]
    public void FilesDroppedOnTheWindow_AreOpened()
    {
        var (session, app) = Host();
        using var _s = session;
        session.Window.DropFiles(new Point(400, 300), [Spike("HotBench"), Spike("AllocBench")]);
        FinishRead(session, app);
        Assert.Equal(2, app.Runs.Count);
    }

    [Fact]
    public void TheThemeButton_SwitchesTheme_AndRemembersIt()
    {
        var (session, app) = Host();
        using var _s = session;
        Assert.Same(Theme.Dark, session.Application.Theme);
        session.Window.FindByRole(AccessibilityRole.Button, "Use the light theme")!.Click();
        session.PumpFrame();
        Assert.Same(Theme.Light, session.Application.Theme);
        Assert.True(new TempoSettings(SettingsPath).Data.Light);
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Use the dark theme"));
    }

    [Fact]
    public void ADebugRun_SaysSo()
    {
        string file = Path.Combine(_folder, "debug-capture.json");
        string json = File.ReadAllText(PerfSuiteReaderTests.Capture(After));
        json = System.Text.RegularExpressions.Regex.Replace(json, "\"configuration\"\\s*:\\s*\"[^\"]*\"", "\"configuration\": \"Debug\"");
        File.WriteAllText(file, json);

        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, file);
        Assert.True(app.Shown!.Machine.IsDebug);
        Assert.NotNull(session.Window.FindByText("Built in Debug: its times say little about a Release build."));
    }

    [Fact]
    public void SettingsOutOfRange_AreBroughtBack()
    {
        File.WriteAllText(SettingsPath, "{ \"SidebarWidth\": 5000, \"DetailsWidth\": -3, \"ThresholdPercent\": 900 }");
        var settings = new TempoSettings(SettingsPath);
        Assert.Equal(TempoApp.SidebarMax, settings.Data.SidebarWidth);
        Assert.Equal(TempoApp.DetailsMin, settings.Data.DetailsWidth);
        Assert.Equal(10, settings.Data.ThresholdPercent);
    }
}
