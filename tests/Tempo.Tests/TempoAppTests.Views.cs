using System.Globalization;
using HultUI.Charts;
using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using Tempo.Core;
using Tempo.Core.Profiles;
using Xunit;

namespace Tempo.Tests;

// The views of plan 23 step 5c: hot paths, frame times, a benchmark's distribution and its link to
// its profile. The numbers are the ones the readers' tests check (Data/Profiles/README.md).
public sealed partial class TempoAppTests
{
    private static string ProfileData(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "Profiles", name);

    private static string FrameData => Path.Combine(AppContext.BaseDirectory, "Data", "FrameTimes", "tempo-frames.csv");

    private const string HotProfile = "TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json";

    [Fact]
    public void AProfile_OpensInTheHotPathsView_OnItsMeasuredPart()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, ProfileData(HotProfile));

        Assert.Empty(app.Runs);
        Assert.Empty(app.Problems);
        Assert.Equal(TempoApp.View.HotPaths, app.CurrentView);
        Assert.Same(app.Profiles.Single(), app.ShownProfile);
        Assert.NotNull(session.Window.FindByText("Profiles (1)"));
        Assert.NotNull(session.Window.FindByAutomationId("tempo-flame"));

        // BenchmarkDotNet's measured stage, and the spike's heaviest function in it.
        var root = app.HotRoot!;
        Assert.Equal("WorkloadActual", root.Name);
        Assert.Equal(1581.0, Math.Round(root.Total, 1));
        Assert.Equal("Hasher<Int32>.Mix", app.Functions[0].Frame.ShortName);
        Assert.NotNull(session.Window.FindByText("Hasher<Int32>.Mix"));
        Assert.Equal("TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json — Tempo", session.Window.Window.Title);

        // The whole thread: warm-up, pilot and jitting too.
        session.Window.FindByRole(AccessibilityRole.Checkbox, "Measured part only")!.Click();
        session.PumpFrame();
        Assert.False(app.MeasuredOnly);
        Assert.Equal("Thread (44964)", app.HotRoot!.Name);
        Assert.True(app.HotRoot.Total > 4000);
        Assert.Equal(3225.4, Math.Round(app.Functions[0].Self, 1));

        // All nine threads, merged.
        app.SetThread(app.ShownProfile!.Threads.Count);
        session.PumpFrame();
        Assert.Equal("All threads", app.HotRoot!.Name);
        Assert.Equal(app.ShownProfile.Threads.Sum(t => t.Total), app.HotRoot.Total, 6);
    }

    [Fact]
    public void AFramePicked_IsTheSameFrameInTheFlameGraphTheFunctionsAndTheCallTree()
    {
        // Tall enough for the details pane's whole list of callers.
        var (session, app) = Host(1280, 1600);
        using var _s = session;
        OpenAndWait(session, app, ProfileData(HotProfile));

        // From the functions table: its heaviest frame, which the flame graph zooms to.
        var canon = app.Functions.Single(f => f.Frame.ShortName == "Hasher<__Canon>.Mix");
        app.SelectFunction(canon);
        session.PumpFrames(30);
        var frame = app.SelectedFrame!;
        Assert.Equal(canon.Name, frame.Name);
        var flame = (FlameGraphElement<CallNode>)session.Window.FindByAutomationId("tempo-flame")!.Element;
        Assert.Same(frame, flame.ZoomedFrame);
        Assert.NotNull(session.Window.FindByText("Called from"));
        Assert.Equal("Hasher<__Canon>.Mix", session.Window.FindByAutomationId("tempo-details-title")!.Node.Name);

        // The call tree opens its callers and shows it; Left goes to the caller.
        session.Window.FindByRole(AccessibilityRole.Tab, "Call tree")!.Click();
        session.PumpFrame();
        Assert.Equal(TempoApp.HotList.CallTree, app.CurrentHotList);
        var tree = session.Window.FindByAutomationId("tempo-call-tree")!;
        Assert.Contains(app.TreeRows(app.HotRoot!), n => ReferenceEquals(n, frame));
        tree.Focus();
        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();
        Assert.Same(frame.Parent, app.SelectedFrame);
        Assert.Equal("HotPath.Cold", app.SelectedFrame!.Frame.ShortName);

        // Right opens it again... it is open, so Right goes to its heaviest callee.
        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Same(frame.Parent!.Children[0], app.SelectedFrame);

        // A click on a caller in the details pane picks it.
        session.Window.FindByRole(AccessibilityRole.Button, $"HotBench.Hot, {Format(app.HotRoot!.Total)}")!.Click();
        session.PumpFrame();
        Assert.Equal("HotBench.Hot", app.SelectedFrame!.Frame.ShortName);

        static string Format(double ms) => HultUI.Charts.NumberAxis.Duration().Culture(CultureInfo.InvariantCulture).FormatValue(ms * 1e6);
    }

    [Fact]
    public void ATrace_IsReadByTraceEvent_AndShownLikeASpeedscopeFile()
    {
        string trace = Path.Combine(_folder, "fixture.nettrace");
        File.Copy(ProfileData("fixture.nettrace"), trace);
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, trace);

        Assert.Empty(app.Problems);
        var profile = Assert.Single(app.Profiles);
        Assert.Equal(ProfileFormat.NetTrace, profile.Format);
        Assert.Equal(TempoApp.View.HotPaths, app.CurrentView);
        // No BenchmarkDotNet stages: no "measured only", the main thread whole.
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Checkbox, "Measured part only"));
        Assert.Equal("Thread (14576)", app.HotRoot!.Name);
        Assert.Equal("Work.Hot", app.Functions[0].Frame.ShortName);
        Assert.NotNull(session.Window.Find(n => n.Name?.Contains("trace", StringComparison.Ordinal) == true));
    }

    [Fact]
    public void ABenchmarksProfile_OpensFromItsDetails_AndOnlyOnce()
    {
        string root = Path.Combine(_folder, "artifacts");
        Directory.CreateDirectory(Path.Combine(root, "results"));
        File.Copy(Spike("HotBench"), Path.Combine(root, "results", "TraceRead.Bench.HotBench-report-full.json"));
        File.Copy(ProfileData(HotProfile), Path.Combine(root, HotProfile));

        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, root);
        // The profile beside the reports is the benchmark's, not a file opened of its own.
        Assert.Empty(app.Profiles);
        app.Select("TraceRead.Bench.HotBench.Hot");
        session.PumpFrame();
        Assert.NotNull(session.Window.FindByText("99.9 % interval"));

        var button = session.Window.FindByRole(AccessibilityRole.Button, "Show the hot paths of Hot, profiled 2026-12-18 22:52");
        Assert.NotNull(button);
        button!.Click();
        FinishRead(session, app);
        Assert.Equal(TempoApp.View.HotPaths, app.CurrentView);
        var profile = Assert.Single(app.Profiles);
        Assert.NotNull(session.Window.Find(n => n.Name?.Contains("profile of Hot", StringComparison.Ordinal) == true));

        // Again: the profile open is shown, not read a second time.
        app.Show(TempoApp.View.Overview);
        session.PumpFrame();
        session.Window.FindByRole(AccessibilityRole.Button, "Show the hot paths of Hot, profiled 2026-12-18 22:52")!.Click();
        session.PumpFrame();
        Assert.False(app.IsReading);
        Assert.Same(profile, Assert.Single(app.Profiles));
        Assert.Equal(TempoApp.View.HotPaths, app.CurrentView);
    }

    [Fact]
    public void ABenchmarksMeasurements_AreAHistogram_WithItsMeanAndMedian()
    {
        string report = Path.Combine(_folder, "Spread-report-full.json");
        double[] values = [100, 102, 101, 99, 140, 103, 98, 100, 101, 145];
        File.WriteAllText(report, $$"""
            { "Title": "Spread", "Benchmarks": [ { "Namespace": "N", "Type": "Spread", "Method": "Run", "FullName": "N.Spread.Run",
              "Statistics": { "N": 10, "Mean": {{values.Average().ToString(CultureInfo.InvariantCulture)}}, "Median": 101,
                "OriginalValues": [ {{string.Join(", ", values.Select(v => v.ToString(CultureInfo.InvariantCulture)))}} ] } } ] }
            """);
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, report);
        app.Select("N.Spread.Run");
        session.PumpFrame();

        var histogram = (HistogramElement)session.Window.FindByAutomationId("tempo-distribution")!.Element;
        Assert.Equal(10, histogram.BinList.Sum(b => b.Count));
        Assert.Equal(["mean", "median"], histogram.Rules.Select(r => r.Label));
        Assert.Equal(values.Average(), histogram.Rules[0].Value, 9);
    }

    [Fact]
    public void FrameTimes_OpenInTheirView_WithPercentiles_AndAStepNarrowsThem()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, FrameData);

        Assert.Equal(TempoApp.View.FrameTimes, app.CurrentView);
        var log = Assert.Single(app.FrameLogs);
        Assert.Same(log, app.ShownFrameLog);
        Assert.NotNull(session.Window.FindByText("Frame times (1)"));
        var chart = (ScatterChartElement<FrameRow>)session.Window.FindByAutomationId("tempo-frame-chart")!.Element;
        Assert.Contains(chart.Rules, r => r.Label == "median" && r.Value == log.FramePercentile(50) * 1e6);
        Assert.Contains(chart.Rules, r => r.Label == "60 Hz");
        Assert.NotNull(session.Window.FindByText("Steps (5)"));
        Assert.NotNull(session.Window.Find(n => n.Name == $"Median: {Ms(log.FramePercentile(50)!.Value)}"));

        // A step: only its frames. The first step has both frames; the wheel step has none.
        var steps = log.Steps;
        app.SelectStep(steps[0]);
        session.PumpFrame();
        Assert.Equal(2, app.RowsInView(log, FrameRowKind.Frame).Count);
        Assert.Equal(6, app.RowsInView(log, FrameRowKind.Input).Count);
        app.SelectStep(steps[1]);
        session.PumpFrame();
        Assert.Empty(app.RowsInView(log, FrameRowKind.Frame));
        Assert.NotNull(session.Window.FindByText("No frames ran during this step."));
        session.Window.FindByRole(AccessibilityRole.Button, "Show all steps")!.Click();
        session.PumpFrame();
        Assert.Null(app.SelectedStep);

        // A frame: where its time went, pass by pass.
        app.SelectFrameRow(log.Frames[0]);
        session.PumpFrame();
        Assert.Equal($"Frame at {Ms(log.Frames[0].At)}", session.Window.FindByAutomationId("tempo-details-title")!.Node.Name);
        Assert.NotNull(session.Window.FindByText("Passes"));
        Assert.NotNull(session.Window.Find(n => n.Name?.StartsWith("layout: ", StringComparison.Ordinal) == true));

        static string Ms(double ms) => HultUI.Charts.NumberAxis.Duration().Culture(CultureInfo.InvariantCulture).FormatValue(ms * 1e6);
    }

    [Fact]
    public void CtrlW_ClosesWhatTheViewShows_AndTheSideListsWhatIsOpen()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Spike("HotBench"), ProfileData(HotProfile), ProfileData("fixture.speedscope.json"), FrameData);

        Assert.Single(app.Runs);
        Assert.Equal(2, app.Profiles.Count);
        Assert.Single(app.FrameLogs);
        // With a run in the read, the overview stays; the last profile read waits in its view.
        Assert.Equal(TempoApp.View.Overview, app.CurrentView);
        Assert.Equal("fixture.speedscope.json", Path.GetFileName(app.ShownProfile!.Source));
        Assert.NotNull(session.Window.FindByText("Runs (1)"));
        Assert.NotNull(session.Window.FindByText("Profiles (2)"));

        session.Window.PressKey(KeyCode.Digit3, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.Equal(TempoApp.View.HotPaths, app.CurrentView);
        session.Window.PressKey(KeyCode.W, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.Single(app.Profiles);
        Assert.Equal(HotProfile, Path.GetFileName(app.ShownProfile!.Source));
        Assert.Single(app.Runs);

        session.Window.PressKey(KeyCode.Digit4, KeyModifiers.Ctrl);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.W, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.Empty(app.FrameLogs);
        Assert.Null(app.ShownFrameLog);
        Assert.NotNull(session.Window.Find(n => n.Name?.Contains("Open a HULTUI_FRAME_TIMES file", StringComparison.Ordinal) == true));
    }
}
