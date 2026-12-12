using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using Meridian.Core;
using Meridian.Theme;

namespace Meridian;

public partial class MeridianApp
{
    // ── Runner state ─────────────────────────────────────────────────────

    private enum RunState { Idle, Running, Done }

    private RunState _runState = RunState.Idle;
    private readonly List<RunRequestResult> _runResults = [];
    private RunSummary? _runSummary;
    private CancellationTokenSource? _runCts;
    /// <summary>Selected scope: null = whole collection, else a folder path.</summary>
    private string? _runScopePath;
    private bool _runBail;
    private int _runExpanded = -1;
    private IReadOnlyList<CollectionRunner.Request> _lastScope = [];

    internal bool RunnerRunning => _runState == RunState.Running;
    internal RunSummary? LastRunSummaryForTests => _runSummary;
    internal string LastScopeNameForTests => ScopeName();

    // ── Actions ──────────────────────────────────────────────────────────

    /// <summary>The requests the current scope selection covers, editor-truthful:
    /// an open tab contributes its in-memory document.</summary>
    private List<CollectionRunner.Request> ScopeRequests()
    {
        var list = new List<CollectionRunner.Request>();
        void Walk(CollectionFolder folder)
        {
            foreach (var sub in folder.Folders) Walk(sub);
            foreach (var request in folder.Requests)
            {
                var open = _tabs.FirstOrDefault(t => t.Path.Equals(request.Path, StringComparison.OrdinalIgnoreCase));
                var doc = open?.Doc ?? (TryReadFile(request.Path) is { } text ? ReqDocument.Parse(text) : null);
                if (doc != null)
                    list.Add(new CollectionRunner.Request(request.Path, request.DisplayName, doc,
                        EffectiveAuth(request.Path, doc).Spec, InheritedHeaders(request.Path, doc)));
            }
        }
        if (_tree is { } tree)
            Walk(ScopeFolder(tree.Root, _runScopePath));
        return list;
    }

    /// <summary>The folder a scope covers: the collection's root for null, or for a folder no
    /// longer in the tree.</summary>
    private static CollectionFolder ScopeFolder(CollectionFolder root, string? path)
    {
        CollectionFolder? Scoped(CollectionFolder folder) =>
            folder.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ? folder
            : folder.Folders.Select(Scoped).FirstOrDefault(f => f != null);
        return path == null ? root : Scoped(root) ?? root;
    }

    internal void StartRun() => StartRun(ScopeRequests(), keepExisting: false);

    private async void StartRun(IReadOnlyList<CollectionRunner.Request> scope, bool keepExisting)
    {
        if (_runState == RunState.Running || scope.Count == 0) return;
        _runState = RunState.Running;
        if (!keepExisting)
        {
            _runResults.Clear();
            _runRows.Clear();
        }
        _runSummary = null;
        _runExpanded = -1;
        _lastScope = scope;
        var cts = _runCts = new CancellationTokenSource();
        MarkDirty();
        EnvironmentValues();   // starts the reads of the secrets not asked for yet
        await KeyringAnswered(cts.Token, "run");   // cancelled meanwhile: the run below ends at once

        var runner = new CollectionRunner(Engine, _oauth);
        // Awaits resume on the UI thread, so the stream callback mutates state
        // exactly where Build reads it.
        var summary = await runner.RunAsync(scope, EnvironmentValues(), _runBail,
            result => { _runResults.Add(result); RunResultsDirty(); }, cts.Token);

        _runSummary = keepExisting
            ? new RunSummary(_runResults.ToList(), summary.Wall, summary.Aborted)
            : summary;
        _runState = RunState.Done;
        _runCts = null;
        WriteRunLog(_runSummary);
        MarkDirty();
    }

    private void AbortRun() => _runCts?.Cancel();

    /// <summary>Resume after an abort: keep everything that ran, execute what
    /// was skipped — chain order within the remainder still holds.</summary>
    private void ResumeRun()
    {
        var skippedPaths = _runResults.Where(r => r.Verdict == RunVerdict.Skipped)
            .Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _runResults.RemoveAll(r => r.Verdict == RunVerdict.Skipped);
        StartRun(_lastScope.Where(r => skippedPaths.Contains(r.Path)).ToList(), keepExisting: true);
    }

    private void RerunProblemsOnly()
    {
        var problemPaths = _runResults.Where(r => r.Verdict is RunVerdict.Fail or RunVerdict.Infra)
            .Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        StartRun(_lastScope.Where(r => problemPaths.Contains(r.Path)).ToList(), keepExisting: false);
    }

    private void WriteRunLog(RunSummary summary)
    {
        if (_workspace is not { } ws) return;
        try
        {
            var dir = Path.Combine(ws.Root, "runs");
            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyy-MM-ddTHH-mm-ss");
            File.AppendAllText(Path.Combine(dir, $"{stamp}-{_envName ?? "no-env"}.run.log"),
                RunReports.Text(summary, ScopeName(), _envName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Flash($"Could not write the run log: {e.Message}");
        }
    }

    private string ScopeName() =>
        _runScopePath == null
            ? (_workspace?.Name ?? "collection") + "/"
            : Path.GetFileName(_runScopePath) + "/";

    // ── The Runner view (2) ──────────────────────────────────────────────

    private Element BuildRunnerRealView()
    {
        if (_workspace == null)
            return EmptyView("Runner", "nothing to run yet",
                "Open a collection in Requests (1); runs stream in here, exactly as CI sees them.");

        var row = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        var rail = BuildRunnerRail(); rail.Key = "runner-rail";
        row.AddChild(rail);
        row.AddChild(RunResultsPart.Mount().FlexGrow(1));
        return row;
    }

    // ── The results: a part of their own ─────────────────────────────────
    //
    // A result changes the progress line and the list beside the rail, and nothing else: the rail
    // moves when a run starts or ends (its Run turns to Abort and back), and neither the title bar
    // nor the rail of views shows a run. A result built the whole window for it, the rail with its
    // counts and those two parts too, about 90 KB a result at 200 requests with the rows kept. The
    // progress line, the list and the summary are now a part (see Part) with a revision of its own:
    // a result writes it (RunResultsDirty), so they build alone, and every full rebuild builds them
    // too (_partRevision, safe by default). Shown in another view, a result builds nothing; the
    // Runner builds them when it is shown again.

    private readonly PartGroup _runnerParts = new();
    private readonly Signal<int> _runResultsRevision = new(0);
    private Part? _runResultsPart;
    private int _runResultsBuilds;

    /// <summary>Builds of the Runner's results so far, for tests: a result builds them alone.</summary>
    internal int RunResultsBuilds => _runnerParts.Builds;

    private Part RunResultsPart => _runResultsPart ??= new(_runnerParts, () =>
    {
        _ = _runResultsRevision.Value;
        var main = BuildRunnerMain();
        main.Key = "runner-main";
        return main;
    }, own: _partRevision);

    /// <summary>A result landed: the Runner's results build alone.</summary>
    private void RunResultsDirty() => _runResultsRevision.Value++;

    private Element BuildRunnerRail()
    {
        bool locked = _runState == RunState.Running;
        var panel = Flex.Column(gap: Azimuth.S2).FlexShrink(0)
            .Width(Azimuth.TreeWidth)
            .Padding(new Thickness(Azimuth.S3, Azimuth.S3, Azimuth.S3, Azimuth.S3))
            .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 0, 1));

        panel.AddChild(Text.New("Run").FontSize(15f).FontWeight(FontWeight.SemiBold).TextColor(Azimuth.TextDim));

        panel.AddChild(Ui.Mono("SCOPE", 10f, Azimuth.TextMuted));
        int total = ScopeRequestsCountFor(null);
        panel.AddChild(ScopeRow(null, $"{_workspace!.Name}/", total, locked));
        if (_tree is { } tree)
            foreach (var folder in tree.Root.Folders)
                panel.AddChild(ScopeRow(folder.Path, folder.Name + "/", ScopeRequestsCountFor(folder.Path), locked));

        panel.AddChild(Box.New().Height(Azimuth.S2));
        panel.AddChild(Ui.Mono("OPTIONS", 10f, Azimuth.TextMuted));
        var bail = Flex.Row(gap: Azimuth.S2).AlignItems(AlignItems.Center)
            .Cursor(locked ? CursorType.Default : CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Checkbox)
            .AccessibleName($"stop on failure{(_runBail ? ", on" : ", off")}")
            .AutomationId("run-bail");
        bail.AddChild(Ui.Mono(_runBail ? "☑" : "☐", 12f, _runBail ? Azimuth.Accent300 : Azimuth.TextMuted));
        bail.AddChild(Text.New("stop on failure").FontSize(12f).TextColor(Azimuth.TextDim));
        if (!locked) bail.OnClick(_ => { _runBail = !_runBail; MarkDirty(); });
        panel.AddChild(bail);
        // The designed disabled slot — the perf-mode feature is post-v1.
        panel.AddChild(Flex.Row(gap: Azimuth.S2).AlignItems(AlignItems.Center).Opacity(0.45f)
            .Children(
                Text.New("iterations / delay").FontSize(12f).TextColor(Azimuth.TextMuted),
                Ui.Mono("later", 10f, Azimuth.TextFaint)));

        panel.AddChild(Box.New().Height(Azimuth.S3));

        int scopeCount = ScopeRequestsCountFor(_runScopePath);
        // Keyed by state so Run, its disabled twin and Abort swap as fresh elements rather
        // than patching into one another.
        if (_runState == RunState.Running)
        {
            var abort = Ui.Button(ButtonVariant.Secondary, "Abort", AbortRun, "run-abort", kbd: Shortcuts.Keys("cancel"), style: Ui.Warn)
                .AccessibleName("Abort run");
            abort.Key = "run-abort";
            panel.AddChild(abort);
        }
        else if (scopeCount == 0)
        {
            var off = Ui.Button(ButtonVariant.Secondary, "Run", StartRun, "run-disabled").Enabled(false)
                .Tooltip("0 requests in scope");
            off.Key = "run-disabled";
            panel.AddChild(off);
            panel.AddChild(Text.New("0 requests in scope — Run is disabled until the scope is non-empty.")
                .FontSize(11f).TextColor(Azimuth.TextMuted).AutomationId("run-zero-scope"));
        }
        else
        {
            var run = Ui.Button(ButtonVariant.Primary, $"Run · {scopeCount} req", StartRun, "run-start", kbd: Shortcuts.Keys("run"))
                .AccessibleName($"Run {scopeCount} requests");
            run.Key = "run-start";
            panel.AddChild(run);
        }

        panel.AddChild(Box.New().FlexGrow(1));
        panel.AddChild(Ui.Mono("same run in CI:", 10f, Azimuth.TextFaint));
        panel.AddChild(Ui.Mono($"meridian run {ScopeName()} \\\n  --env {_envName ?? "<name>"} --report junit", 10f, Azimuth.TextMuted)
            .AutomationId("ci-hint"));
        return panel;
    }

    private Element ScopeRow(string? path, string label, int count, bool locked)
    {
        bool active = string.Equals(path, _runScopePath, StringComparison.OrdinalIgnoreCase);
        var row = Flex.Row(gap: Azimuth.S2).Height(Azimuth.RowList).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S2))
            .CornerRadius(Azimuth.Radius1)
            .Cursor(locked ? CursorType.Default : CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.RadioButton)
            .AccessibleName($"scope {label}{(active ? ", selected" : "")}")
            .AutomationId("scope-" + (path == null ? "all" : Path.GetFileName(path)));
        if (active) row.Background(Azimuth.Tint(Azimuth.Accent));
        row.AddChild(Ui.Mono(label, 11.5f, active ? Azimuth.Accent300 : Azimuth.TextDim).FlexGrow(1));
        row.AddChild(Ui.Mono($"{count} req", 10f, Azimuth.TextFaint));
        if (!locked) row.OnClick(_ => { _runScopePath = path; MarkDirty(); });
        if (!active && !locked) row.HoverBg(Azimuth.Raised, Color.Transparent);
        return row;
    }

    /// <summary>The requests in a scope, as the rail counts them: from the collection as it was
    /// scanned, with no file read. The rail builds with every build of the app in this view, a
    /// run's results included, and counts the collection, each folder and the scope; read and
    /// parsed for the count, as <see cref="ScopeRequests"/> does for a run, they were 7,926 KB a
    /// build at 200 requests. A file that cannot be read is counted, and left out of the run as
    /// before: the progress line counts the requests the run has.</summary>
    private int ScopeRequestsCountFor(string? path)
    {
        static int Count(CollectionFolder folder)
        {
            int n = folder.Requests.Count;
            foreach (var sub in folder.Folders) n += Count(sub);
            return n;
        }
        return _tree is { } tree ? Count(ScopeFolder(tree.Root, path)) : 0;
    }

    private Element BuildRunnerMain()
    {
        var col = Flex.Column(gap: 0).FlexGrow(1);

        // Progress line while running / after.
        if (_runState != RunState.Idle)
        {
            int done = _runResults.Count;
            var progress = Flex.Row(gap: Azimuth.S3).Height(32).FlexShrink(0).AlignItems(AlignItems.Center)
                .Padding(new Thickness(0, Azimuth.S3, 0, Azimuth.S3))
                .BorderColor(Azimuth.Border).BorderWidth(new Thickness(0, 0, 1, 0));
            int planned = _runState == RunState.Running
                ? _runResults.Count(r => !_lastScope.Any(s => s.Path.Equals(r.Path, StringComparison.OrdinalIgnoreCase))) + _lastScope.Count
                : done;
            progress.AddChild(Ui.Mono($"{done} / {planned}{(_runState == RunState.Running ? " · running…" : "")}",
                11.5f, Azimuth.TextDim).AutomationId("run-progress"));
            var counts = new RunSummary(_runResults.ToList(), TimeSpan.Zero, false);
            progress.AddChild(Ui.Mono(
                $"{RunReports.PassGlyph} {counts.Passed}  {RunReports.FailGlyph} {counts.Failed}  {RunReports.InfraGlyph} {counts.Infra}",
                11f, Azimuth.TextMuted));
            col.AddChild(progress);
        }

        var scroll = ScrollView.New();
        var list = Flex.Column(gap: 1).Padding(new Thickness(Azimuth.S1, Azimuth.S2, Azimuth.S2, Azimuth.S2));
        // Every child of the list is keyed, the rows by their requests' paths (KeptElements keys them).
        if (_runState == RunState.Idle)
        {
            var idle = Flex.Column(gap: Azimuth.S2).Padding(new Thickness(Azimuth.S4))
                .Children(
                    Text.New("nothing has run yet").FontSize(12f).TextColor(Azimuth.TextMuted),
                    Text.New("Pick a scope and Run — results stream in here, exactly as CI sees them.")
                        .FontSize(11.5f).TextColor(Azimuth.TextFaint));
            idle.Key = "run-idle";
            list.AddChild(idle);
        }
        _runRows.Begin(++_runResultsBuilds);
        float scale = Ui.DisplayScale;
        for (int i = 0; i < _runResults.Count; i++)
            AddRunRow(list, i, scale);
        scroll.AddChild(list);
        var scrollBox = Box.New().FlexGrow(1).FlexBasis(Dimension.Px(0));
        scrollBox.AddChild(scroll);
        col.AddChild(scrollBox);

        if (_runSummary is { } summary)
        {
            var card = BuildRunSummary(summary);
            card.Key = "run-summary";
            col.AddChild(card);
        }
        return col;
    }

    // ── The result rows, kept ────────────────────────────────────────────
    //
    // A row comes back from the build before when nothing it shows or does moved (KeptElements;
    // REACTIVITY.md, "Hand back the elements a key does not change"). A run builds the results once
    // a result, and made every row again: at 200 requests the list was 1,467 KB of a build, 7.3 KB a
    // row, so a run made n²/2 rows. A row is keyed by its request's path, which a run runs once,
    // and a run that starts over lets every row go. Its state is its result, a record nothing
    // changes; its place, which its id names and its click expands; and the scale. The builds it
    // counts are the results part's own: a row made before the Runner was left
    // for another view is out of the window, and is never handed back.
    private readonly record struct RunRowState(RunRequestResult Result, int Index, float Scale);
    private readonly KeptElements<RunRowState> _runRows = new();

    /// <summary>Result rows the Runner has made so far, for tests: a result makes one.</summary>
    internal int RunRowsMade { get; private set; }

    /// <summary>Lets every kept result row go, so the next build makes them all: for tests, whose
    /// oracle is a build that keeps nothing.</summary>
    internal void ForgetRunRows() => _runRows.Clear();

    private void AddRunRow(BoxElement list, int index, float scale)
    {
        var result = _runResults[index];
        var state = new RunRowState(result, index, scale);
        list.AddChild(_runRows.TryKeep(result.Path, state, out var kept)
            ? kept
            : _runRows.Made(result.Path, state, RunRow(state)));

        if (_runExpanded == index)
        {
            var detail = BuildRunRowDetail(result);
            detail.Key = "run-detail";
            list.AddChild(detail);
        }
    }

    private Element RunRow(RunRowState state)
    {
        RunRowsMade++;
        var (result, index) = (state.Result, state.Index);
        var (glyphColor, codeText) = result.Verdict switch
        {
            RunVerdict.Pass => (Azimuth.StatusPass, StatusOf(result)),
            RunVerdict.Fail => (Azimuth.StatusFail, StatusOf(result)),
            RunVerdict.Infra => (Azimuth.StatusWarn, "unreachable"),
            _ => (Azimuth.StatusSkip, "skipped"),
        };

        var row = Flex.Row(gap: Azimuth.S2).Height(Azimuth.RowRun).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Azimuth.S2, 0, Azimuth.S2))
            .CornerRadius(Azimuth.Radius1)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName($"{RunReports.Glyph(result.Verdict)} {result.DisplayName}, {codeText}")
            .AutomationId($"run-row-{index}");
        row.AddChild(Ui.Mono(RunReports.Glyph(result.Verdict), 12f, glyphColor).Width(16).FlexShrink(0));
        row.AddChild(MethodChip(result.Method, treeScale: true));
        row.AddChild(Text.New(result.DisplayName).FontSize(12f).TextColor(Azimuth.TextDim)
            .TextOverflow(TextOverflow.Ellipsis).MaxLines(1).FlexGrow(1));
        row.AddChild(Ui.Mono(codeText, 11f, glyphColor).FlexShrink(0));
        if (result.Send?.Response is { } response)
            row.AddChild(Ui.Mono($"{response.Timings.Total.TotalMilliseconds:0} ms", 10.5f, Azimuth.TextMuted).FlexShrink(0));
        if (result.Assertions.Count > 0)
            row.AddChild(Ui.Mono($"{result.AssertionsPassed}/{result.Assertions.Count} {RunReports.PassGlyph}",
                10.5f, result.AssertionsPassed == result.Assertions.Count ? Azimuth.StatusPass : Azimuth.StatusFail).FlexShrink(0));
        int rowIndex = index;
        row.OnClick(_ => { _runExpanded = _runExpanded == rowIndex ? -1 : rowIndex; MarkDirty(); });
        row.HoverBg(Azimuth.Raised, Color.Transparent);
        return row;
    }

    private static string StatusOf(RunRequestResult result) =>
        result.Send?.Response?.StatusCode.ToString() ?? "—";

    private Element BuildRunRowDetail(RunRequestResult result)
    {
        var inset = Flex.Column(gap: Azimuth.S1).FlexShrink(0)
            .Padding(new Thickness(Azimuth.S2, Azimuth.S3, Azimuth.S2, 40))
            .Background(Azimuth.Bg)
            .BorderColor(Azimuth.Border).BorderWidth(1f)
            .CornerRadius(Azimuth.Radius1);
        // A role, or the container never lands in the accessibility tree and
        // FindByAutomationId can't see it (the response-panel lesson).
        inset.AccessibleRole(AccessibilityRole.TabPanel).AccessibleName("Result detail");
        inset.AutomationId("run-detail");

        foreach (var (spec, outcome) in result.Assertions)
        {
            var line = Flex.Row(gap: Azimuth.S2).AlignItems(AlignItems.Center);
            line.AddChild(Ui.Mono(outcome.Passed ? RunReports.PassGlyph : RunReports.FailGlyph, 11f,
                outcome.Passed ? Azimuth.StatusPass : Azimuth.StatusFail));
            line.AddChild(Ui.Mono(Directives.FormatAssert(spec), 11f, Azimuth.TextDim));
            if (!outcome.Passed)
                line.AddChild(Ui.Mono($"expected \"{spec.Expected}\" · actual \"{outcome.Actual}\"", 10.5f, Azimuth.StatusFail));
            inset.AddChild(line);
        }
        if (result.Detail.Length > 0)
            inset.AddChild(Ui.Mono(result.Detail, 11f,
                result.Verdict == RunVerdict.Infra ? Azimuth.StatusWarn : Azimuth.StatusFail));

        if (result.Send != null)
        {
            var open = BarAction("open response", "open-response", () =>
            {
                OpenRequest(result.Path);
                if (ActiveTab is { } tab)
                {
                    tab.Result = result.Send;
                    ForgetReplacedBodies(tab);
                }
                SetView(MeridianView.Requests);
            });
            inset.AddChild(open);
        }
        return inset;
    }

    /// <summary>The summary card — worded by <see cref="RunReports.TextLines"/>,
    /// character for character, so the CI log and this card are the same text.</summary>
    private Element BuildRunSummary(RunSummary summary)
    {
        var card = Flex.Column(gap: Azimuth.S1).FlexShrink(0)
            .Padding(new Thickness(Azimuth.S3, Azimuth.S3, Azimuth.S3, Azimuth.S3))
            .Background(Azimuth.Surface)
            .BorderColor(summary.Failed > 0 ? Azimuth.StatusFail : Azimuth.Border).BorderWidth(1f);
        card.AccessibleRole(AccessibilityRole.TabPanel).AccessibleName("Run summary");
        card.AutomationId("run-summary");

        foreach (var line in RunReports.TextLines(summary, ScopeName(), _envName))
            card.AddChild(Ui.Mono(line, 11.5f, LineColor(line)).FlexShrink(0));

        var actions = Flex.Row(gap: Azimuth.S2).AlignItems(AlignItems.Center)
            .Padding(new Thickness(Azimuth.S2, 0, 0, 0));
        if (summary.Aborted && summary.Skipped > 0)
            actions.AddChild(BarAction($"Resume from #{summary.Results.Count(r => r.Verdict != RunVerdict.Skipped) + 1}",
                "run-resume", ResumeRun));
        if (summary.Failed > 0 || summary.Infra > 0)
            actions.AddChild(BarAction("Re-run failures only", "run-rerun-failures", RerunProblemsOnly));
        actions.AddChild(BarAction("Re-run all", "run-rerun-all", StartRun));
        actions.AddChild(BarAction("export report", "run-export", () => ExportReport(summary)));
        card.AddChild(actions);
        return card;
    }

    private Color LineColor(string line) =>
        line.StartsWith(RunReports.FailGlyph) ? Azimuth.StatusFail
        : line.StartsWith(RunReports.InfraGlyph) ? Azimuth.StatusWarn
        : Azimuth.TextDim;

    private async void ExportReport(RunSummary summary)
    {
        var dest = await _fileDialogs.SaveFileAsync("run-report.txt", _workspace?.Root);
        if (dest == null) return;
        try
        {
            await File.WriteAllTextAsync(dest, RunReports.Text(summary, ScopeName(), _envName));
            Flash($"Saved {Path.GetFileName(dest)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Flash($"Could not save: {e.Message}");
        }
    }
}
