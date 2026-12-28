using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Junction.Git;
using Junction.Theme;

namespace Junction;

public partial class JunctionApp
{
    private Element BuildCommitView()
    {
        _commitTabOpened = true;   // from here on History warms the colours too (PrefetchHighlight)
        if (!HasActiveRepo)
            return BuildStubView("Commit", "Open a repository first.");

        // A review on its way in: its refs are being fetched, or did not come.
        if (_review is { Ready: false } pendingReview)
            return BuildReviewPendingView(pendingReview);

        // Two or more commits selected in History → Fork-style compare between
        // the oldest and newest of the selection. A review is one too: base to head.
        if (SelectedRange() is { } range)
            return BuildRangeCompareView(range);
        _detailRange = null;

        var hash = _selectedCommitHash ?? _history.Value.Commits.FirstOrDefault()?.Hash;
        if (hash == null)
            return BuildStubView("Commit", "Select a commit in History to inspect it.");

        _detailHash = hash;
        SyncCommitFileTree(hash);
        PrefetchCommitDetail(hash);   // usually already loaded from the History selection
        var detail = _commitDetail.Value;

        // While a newer commit's detail is still loading, _commitDetail.Value (and
        // _selectedFilePath) still describe the PREVIOUS commit. Rendering that would
        // flash the wrong commit's files/diff for a frame, so only show the loaded
        // body once its hash matches; until then keep the header (sourced from the
        // history list) correct and show a neutral loading pane. The commit an amend or a
        // rebase replaced with this one is no other commit (EarlierSelections): its body stays.
        var ready = StandsFor(detail.Commit?.Hash, hash) && detail.RangeBaseHash == null;
        var commit = ready && detail.Commit!.Hash == hash
            ? detail.Commit
            : _history.Value.Commits.FirstOrDefault(c => c.Hash == hash);

        var col = Flex.Column(gap: 0).FlexGrow(1);
        col.AddChild(BuildCommitHeader(commit, hash));
        col.AddChild(ready ? BuildCommitBody(detail) : BuildCommitBodyLoading());
        return col;
    }

    // ── Multi-select compare (oldest…newest of the History selection) ────

    private Element BuildRangeCompareView((string BaseHash, string HeadHash) range)
    {
        _detailHash = null;
        _detailRange = range;
        SyncCommitFileTree(range.HeadHash, range.BaseHash);

        var col = Flex.Column(gap: 0).FlexGrow(1);
        col.AddChild(_review is { Ready: true } review ? BuildReviewHeader(review) : BuildRangeHeader(range));

        // Two branches on the same commit: nothing to diff.
        if (range.BaseHash == range.HeadHash)
        {
            col.AddChild(BuildNoDiffPane(range.BaseHash));
            return col;
        }

        PrefetchRangeDetail(range);
        var detail = _commitDetail.Value;
        var ready = StandsFor(detail.Commit?.Hash, range.HeadHash)
            && detail.RangeBaseHash is { } from && StandsFor(from, range.BaseHash);
        col.AddChild(ready ? BuildCommitBody(detail) : BuildCommitBodyLoading());
        return col;
    }

    private Element BuildNoDiffPane(string hash)
    {
        var col = Flex.Column(gap: 6).FlexGrow(1)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center);
        col.AddChild(Ui.Icon(Icons.Check, 26f, Nocturne.On(0.35)));
        col.AddChild(Text.New("No differences").FontSize(14f).FontWeight(FontWeight.Medium)
            .TextColor(Nocturne.On(0.7)));
        col.AddChild(Text.New($"Both branches point to the same commit ({Short7(hash)}).")
            .FontSize(12f).TextColor(Nocturne.On(0.45)));
        return col;
    }

    // The ignore-whitespace flag is part of the key so toggling it reloads the diff.
    private string RangeDetailKey((string BaseHash, string HeadHash) range) =>
        $"{_activeRepoPath}|{range.BaseHash}..{range.HeadHash}|{RefsGen(_activeRepoPath)}|w{_settings.Git.IgnoreWhitespace}";

    private void PrefetchRangeDetail((string BaseHash, string HeadHash) range)
    {
        if (!HasActiveRepo) return;
        var r = range;
        var path = _activeRepoPath;
        var key = RangeDetailKey(r);
        SelectionMovedTo(key);
        _commitDetail.Load(key, () => LoadOrRetry(path, () => LoadRangeDetail(r)),
            onLoaded: detail => PickInitialFile(detail, key));
    }

    // Runs off the UI thread.
    private CommitDetail LoadRangeDetail((string BaseHash, string HeadHash) range)
    {
        Interlocked.Increment(ref _detailLoads);
        var repo = RepoFor(_activeRepoPath);
        var commit = repo.GetCommit(range.HeadHash);
        var files = repo.GetRangeFiles(range.BaseHash, range.HeadHash);
        var diffs = repo.GetRangeDiff(range.BaseHash, range.HeadHash, _settings.Git.IgnoreWhitespace);
        var byPath = diffs
            .GroupBy(d => d.Path)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return new CommitDetail(commit, files, byPath, range.BaseHash);
    }

    private Element BuildRangeHeader((string BaseHash, string HeadHash) range)
    {
        var commits = _history.Value.Commits;
        var baseCommit = commits.FirstOrDefault(c => c.Hash == range.BaseHash);
        var headCommit = commits.FirstOrDefault(c => c.Hash == range.HeadHash);

        var box = Flex.Column(gap: 8).FlexShrink(0)
            .Padding(new Thickness(12, 16, 12, 16))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));

        // A branch-tab compare shows branch names and returns to Branches; a
        // History multi-select compare shows commit subjects and returns to History.
        var branchCmp = BranchCompareActive()
            && _branchCompare!.Value.BaseHash == range.BaseHash
            && _branchCompare!.Value.HeadHash == range.HeadHash
            ? _branchCompare : null;

        var row1 = Flex.Row(gap: 10).AlignItems(AlignItems.Center);
        row1.AddChild(branchCmp != null
            ? Ui.GhostButton("Branches", Icons.ArrowLeft, () => SetView(JunctionView.Branches))
            : Ui.GhostButton("History", Icons.ArrowLeft, () => SetView(JunctionView.History)));
        row1.AddChild(Text.New(branchCmp != null
                ? "Comparing 2 branches"
                : $"Comparing {_selectedCommitHashes.Count} selected commits")
            .FontSize(15f).FontWeight(FontWeight.Medium)
            .FlexGrow(1).FlexShrink(1).OverflowMode(TextOverflow.Ellipsis).MaxLines(1));
        box.AddChild(row1);

        var row2 = Flex.Row(gap: 10).AlignItems(AlignItems.Center);
        row2.AddChild(Ui.Mono($"{Short7(range.BaseHash)} → {Short7(range.HeadHash)}", 11.5f, Nocturne.On(0.55))
            .FlexShrink(0));
        if (branchCmp is { } bc)
            row2.AddChild(Text.New($"{bc.BaseLabel}  →  {bc.HeadLabel}")
                .FontSize(11.5f).TextColor(Nocturne.On(0.55))
                .FlexShrink(1).OverflowMode(TextOverflow.Ellipsis).MaxLines(1));
        else if (baseCommit != null && headCommit != null)
            row2.AddChild(Text.New($"{baseCommit.Subject}  →  {headCommit.Subject}")
                .FontSize(11.5f).TextColor(Nocturne.On(0.55))
                .FlexShrink(1).OverflowMode(TextOverflow.Ellipsis).MaxLines(1));
        box.AddChild(row2);

        return box;
    }

    /// <summary>The commit message split into lines, with the trailing blank ones dropped.
    /// Falls back to the subject while the full message is still loading — the History list
    /// has that much, and a header that says "Loading…" where the title goes reads as a
    /// stall even when everything else on screen is right.</summary>
    private static List<string> MessageLines(GitCommit? commit)
    {
        if (commit is null) return [];
        var text = commit.Message.Length > 0 ? commit.Message : commit.Subject;
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        while (lines.Count > 1 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>One line of the message: selectable, and with any issue references the
    /// repository's <c>.issuetracker</c> recognises turned into links.</summary>
    private TextElement MessageLine(string text, int index, float size, Color color, FontWeight weight) =>
        // A blank line is drawn as a space, the way the diff draws its empty rows: empty
        // text measures to no height at all, which silently closes up the paragraph breaks
        // the author put in. The copy is unaffected — it comes from the group's model, not
        // from what the label happens to be showing.
        IssueLinked(Text.New(text.Length == 0 ? " " : text)
            .FontSize(size).FontWeight(weight).TextColor(color)
            .Selectable().SelectionGroup(_commitMsgGroup, index), text);

    private readonly TextSelectionGroup _commitMsgGroup = new();

    private static string Short7(string hash) => hash.Length >= 7 ? hash[..7] : hash;

    /// <summary>Placeholder body shown while a newly selected commit's detail loads,
    /// so the previous commit's files/diff never flash. Keeps the two-column shell so
    /// the layout doesn't jump when the real content lands.</summary>
    private Element BuildCommitBodyLoading()
    {
        var row = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        // The same width the loaded pane will use, so the layout does not jump when it lands.
        row.AddChild(ScrollView.New().Width(_commitSplit.Size).FlexShrink(0)
            .Padding(new Thickness(8, 6, 8, 6))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 1, 0, 0)));
        row.AddChild(Flex.Column(gap: 0).FlexGrow(1)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Children(Text.New("Loading…").FontSize(12f).TextColor(Nocturne.On(0.40))));
        return row;
    }

    private string CommitDetailKey(string hash) =>
        $"{_activeRepoPath}|{hash}|{RefsGen(_activeRepoPath)}|w{_settings.Git.IgnoreWhitespace}";

    /// <summary>Eagerly loads a commit's files+diff into <see cref="_commitDetail"/>.
    /// Called both when a commit is selected in History (prefetch) and when the
    /// Commit view builds; the shared key makes the second call a cache hit.</summary>
    private void PrefetchCommitDetail(string? hash)
    {
        if (string.IsNullOrEmpty(hash) || !HasActiveRepo) return;
        var h = hash;
        var path = _activeRepoPath;   // captured: the producer runs off-thread, after any switch
        var open = _selectedFilePath; // the file PickInitialFile keeps open when the commit has it
        var key = CommitDetailKey(h);
        SelectionMovedTo(key);
        _commitDetail.Load(key, () => LoadOrRetry(path, () => LoadDetail(path, h, open)),
            onLoaded: detail => PickInitialFile(detail, key));
    }

    // The detail last asked for. The Commit view asks on every build.
    private string? _detailAskedFor;

    private void SelectionMovedTo(string detailKey)
    {
        if (detailKey == _detailAskedFor) return;
        _detailAskedFor = detailKey;
        DropHighlightPrefetch();
    }

    /// <summary>
    /// How long History's selection stays on a commit before its detail is loaded for the Commit
    /// tab, as the highlight prefetch waits (<see cref="HighlightRest"/>). Loaded on every move, a
    /// held arrow started four git processes a key and read each commit's whole patch: 1,644 KB a
    /// key on all threads (33 KB on the UI thread) and four gen-2 collections in a hundred keys,
    /// for a tab nobody had opened. The Commit tab's own build still asks at once.
    /// </summary>
    internal TimeSpan DetailRest { get; set; } = TimeSpan.FromMilliseconds(120);

    /// <summary>Details loaded so far (the producers that ran), for tests.</summary>
    internal int DetailLoads => _detailLoads;

    private int _detailLoads;

    // Started again on each move; when it runs out, the selection may have rested: a move can come
    // between the timer running out and the UI thread hearing it, so the move's time decides.
    private ITimer? _detailRest;
    private SynchronizationContext? _detailRestContext;
    private long _detailMovedAt;

    /// <summary>
    /// History's prefetch: the detail the selection would open in the Commit tab (a multi-select's
    /// compare, or the one commit), loaded once the selection has stayed for
    /// <see cref="DetailRest"/>. The move itself drops the highlight prefetch of the commit it
    /// left, as an ask does.
    /// </summary>
    private void PrefetchSelectionOnRest()
    {
        if (!HasActiveRepo) return;
        var key = SelectedRange() is { } range ? RangeDetailKey(range)
            : _selectedCommitHash is { Length: > 0 } hash ? CommitDetailKey(hash) : null;
        if (key is null || key == _detailAskedFor) return;
        SelectionMovedTo(key);
        _detailMovedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_detailRest is null)
        {
            _detailRestContext = SynchronizationContext.Current;
            _detailRest = TimeProvider.System.CreateTimer(static state =>
            {
                var app = (JunctionApp)state!;
                if (app._detailRestContext is { } ui) ui.Post(static s => ((JunctionApp)s!).DetailRested(), app);
                else app._app.Post(app.DetailRested);
            }, this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        _detailRest.Change(DetailRest, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The rest's timer ran out. After a move since then, the rest is waited out from it.</summary>
    private void DetailRested()
    {
        var left = DetailRest - System.Diagnostics.Stopwatch.GetElapsedTime(_detailMovedAt);
        if (left > TimeSpan.Zero) { _detailRest?.Change(left, Timeout.InfiniteTimeSpan); return; }
        if (SelectedRange() is { } range) PrefetchRangeDetail(range);
        else PrefetchCommitDetail(_selectedCommitHash);
    }

    /// <summary>
    /// The longest patch a commit's detail reads whole, in characters. A longer one is read a file at a
    /// time: the file the Commit tab opens on with the detail, each other file when it is first opened.
    ///
    /// <para>Only the open file's diff is ever shown, and the whole patch was read and parsed into
    /// objects for it anyway — for every commit History's selection rested on, the Commit tab open or
    /// not. On this repository's own last 300 commits that was 628.7 MB allocated, 8 gen-2 collections,
    /// up to 87.4 MB for one load and up to 32 MB kept while a commit was selected (a plan merge, 8.0
    /// million characters). 253 of those 300 are below this and load as they did. 262,144 characters
    /// are 512 KB as a string, the apps' large-object threshold.</para>
    /// </summary>
    internal int WholePatchChars { get; set; } = 262_144;

    /// <summary>Files read on their own for a commit read a file at a time, for tests.</summary>
    internal int FilePatchLoads => _filePatchLoads;

    private int _filePatchLoads;

    // Runs off the UI thread.
    private CommitDetail LoadDetail(string path, string hash, string? open)
    {
        Interlocked.Increment(ref _detailLoads);
        var repo = RepoFor(path);
        var commit = repo.GetCommit(hash);
        var files = repo.GetCommitFiles(hash);
        bool ignoreWhitespace = _settings.Git.IgnoreWhitespace;
        // The file PickInitialFile opens: the one open now when this commit has it, else the first.
        var opening = files.Find(f => f.Path == open) ?? (files.Count > 0 ? files[0] : null);
        var (diffs, whole) = repo.GetCommitDiff(hash, ignoreWhitespace, WholePatchChars, opening);
        var byPath = new Dictionary<string, GitFileDiff>(diffs.Count, StringComparer.Ordinal);
        foreach (var d in diffs) byPath.TryAdd(d.Path, d);   // the first of a path, as before
        return new CommitDetail(commit, files, byPath,
            Patches: whole ? null : new FilePatches(path, hash, ignoreWhitespace));
    }

    /// <summary>
    /// Where the rest of a commit read a file at a time (<see cref="WholePatchChars"/>) comes from: the
    /// repository, commit and whitespace setting its detail was loaded with. One per detail, compared
    /// by reference, so a file read for one load of a commit is never taken for another's.
    /// </summary>
    private sealed class FilePatches(string repoPath, string hash, bool ignoreWhitespace)
    {
        public string RepoPath { get; } = repoPath;
        public string Hash { get; } = hash;
        public bool IgnoreWhitespace { get; } = ignoreWhitespace;

        /// <summary>Files git gave no patch for when asked, so they are not asked for again.</summary>
        public HashSet<string> NoPatch { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// One file's patch of a commit read a file at a time, read for the Commit tab: the open file's when
    /// it is opened, and the files beside it ahead of the keys (<see cref="ReadAhead"/>). One read at a
    /// time; a newer ask drops the one before it. No build reads this loader's state, so a patch read
    /// ahead lands without drawing a frame; the open file's asks for one when it lands.
    /// </summary>
    private readonly HultUI.AsyncLoader<List<GitFileDiff>> _commitFilePatch = new([]);
    private (FilePatches? Source, string? Path) _commitFilePatchAsked;
    private Func<bool>? _commitFilePatchBusy;

    /// <summary>Files read ahead of the keys, for tests (FilePatchLoads counts them too).</summary>
    internal int FileReadAheads => _fileReadAheads;

    private int _fileReadAheads;

    /// <summary>The last diff the pane drew with its own patch, and the detail it belongs to. Dropped when a
    /// new detail lands (<see cref="PickInitialFile"/>): the owner is the detail's whole <c>DiffByPath</c>, and
    /// kept until the Commit tab's next build it held a plan merge's parsed diffs in History, 6–12 MB, for as
    /// long as the tab stayed closed.</summary>
    private (object? Owner, string? Path, GitFileDiff? Diff) _commitPaneShown;

    /// <summary>
    /// The diff the Commit tab has for <paramref name="path"/>. For a commit read a file at a time, a
    /// file not read yet is asked for now, when it is opened, and is null until it lands
    /// (<see cref="FilePatchPending"/>); its patch then joins the detail's, so a second visit reads
    /// nothing.
    /// </summary>
    private GitFileDiff? CommitDiffFor(CommitDetail detail, string? path)
    {
        if (path is null) return null;
        if (detail.DiffByPath.TryGetValue(path, out var diff)) return diff;
        AskFilePatch(detail, path, ahead: false);
        return null;
    }

    /// <summary>
    /// What the diff pane shows: the open file's diff, or, while the open file's patch is on its way,
    /// the diff it showed last. A key or a click on a file not read yet draws the list's new
    /// selection at once and keeps the old diff until the new one lands, rather than a "Loading…" frame
    /// between two diffs. Once the open file's diff is here, the files beside it are read ahead.
    /// </summary>
    private (string Path, GitFileDiff? Diff) CommitPane(CommitDetail detail)
    {
        var open = _selectedFilePath;
        var diff = CommitDiffFor(detail, open);
        if (diff is not null)
        {
            _commitPaneShown = (detail.DiffByPath, open, diff);
            ReadAhead(detail);
            return (open!, diff);
        }
        if (FilePatchPending(detail, open)
            && ReferenceEquals(_commitPaneShown.Owner, detail.DiffByPath) && _commitPaneShown.Diff is { } kept)
            return (_commitPaneShown.Path!, kept);
        return (open ?? "", null);
    }

    /// <summary>Whether <paramref name="path"/>'s patch is on its way: a file of a commit read a file
    /// at a time, asked for and not landed. Read untracked: a landing that matters asks for its frame.</summary>
    private bool FilePatchPending(CommitDetail detail, string? path) =>
        path is not null && detail.Patches is { } source && !detail.DiffByPath.ContainsKey(path)
        && !source.NoPatch.Contains(path)
        && ReferenceEquals(_commitFilePatchAsked.Source, source) && _commitFilePatchAsked.Path == path
        && ReactiveScope.Untracked(_commitFilePatchBusy ??= () => _commitFilePatch.IsLoading);

    /// <summary>True while the Commit tab waits for <paramref name="path"/>'s patch with no diff of
    /// this commit to keep on screen meanwhile.</summary>
    private bool CommitPatchLoading(string path) =>
        View == JunctionView.Commit && FilePatchPending(_commitDetail.Value, path);

    /// <summary>Asks for <paramref name="path"/>'s patch unless it is read, has none, or is the one on
    /// its way (the loader takes the same key as a no-op).</summary>
    private void AskFilePatch(CommitDetail detail, string path, bool ahead)
    {
        if (detail.Patches is not { } source || source.NoPatch.Contains(path) || detail.DiffByPath.ContainsKey(path))
            return;
        int index = IndexOfPath(detail.Files, path);
        if (index < 0) return;

        var oldPath = detail.Files[index].OldPath;
        var byPath = detail.DiffByPath;
        _commitFilePatchAsked = (source, path);
        _commitFilePatch.Load((source, path), () => LoadOrRetry(source.RepoPath, () =>
            {
                Interlocked.Increment(ref _filePatchLoads);
                if (ahead) Interlocked.Increment(ref _fileReadAheads);
                return RepoFor(source.RepoPath).GetCommitFileDiff(source.Hash, path, oldPath, source.IgnoreWhitespace);
            }),
            onLoaded: diffs =>
            {
                foreach (var d in diffs) byPath.TryAdd(d.Path, d);
                if (!byPath.ContainsKey(path)) source.NoPatch.Add(path);
                // A Ctrl+D that waited for this file's patch; any landing ends the wait.
                bool editor = ReferenceEquals(_editorDiffOnLanding.Source, source) && _editorDiffOnLanding.Path == path;
                _editorDiffOnLanding = default;
                if (!ReferenceEquals(_commitDetail.Value.Patches, source)) return;
                // The pane was keeping the previous diff for this one: draw it. A file read ahead
                // draws nothing; the next one ahead is asked for instead.
                if (path == _selectedFilePath)
                {
                    if (_diffFull) Rerender(); else RerenderView();
                    if (editor && View == JunctionView.Commit) OpenSelectedDiffExternally();
                }
                else ReadAhead(_commitDetail.Value);
            });
    }

    /// <summary>
    /// Reads the files beside the open one in the list ahead, the next first, then the previous, one at
    /// a time, once the open file's own patch is here: a walk through the files with the arrow keys then
    /// finds each one read and draws it on the key's own frame. A read for a file that is no longer
    /// beside the open one is dropped by the next ask.
    /// </summary>
    private void ReadAhead(CommitDetail detail)
    {
        if (detail.Patches is not { } source || _selectedFilePath is not { } open || !detail.DiffByPath.ContainsKey(open))
            return;
        int i = CommitRowIndex(open);
        if (i < 0) return;
        var next = NeighbourFile(i, 1);
        var previous = NeighbourFile(i, -1);
        // The one on its way is one of them: let it land.
        if (ReferenceEquals(_commitFilePatchAsked.Source, source)
            && (_commitFilePatchAsked.Path == next || _commitFilePatchAsked.Path == previous)
            && ReactiveScope.Untracked(_commitFilePatchBusy ??= () => _commitFilePatch.IsLoading))
            return;
        foreach (var path in (ReadOnlySpan<string?>)[next, previous])
            if (path is not null && !detail.DiffByPath.ContainsKey(path) && !source.NoPatch.Contains(path))
            {
                AskFilePatch(detail, path, ahead: true);
                return;
            }
    }

    /// <summary>The first file row after (or before) row <paramref name="i"/> of the Commit tab's list,
    /// past folder rows: where the next arrow key that opens a file lands.</summary>
    private string? NeighbourFile(int i, int step)
    {
        for (int j = i + step; j >= 0 && j < _commitFileRows.Count; j += step)
            if (!_commitFileRows[j].IsFolder) return _commitFileRows[j].Path;
        return null;
    }

    /// <param name="key">The detail key the load was asked with.</param>
    private void PickInitialFile(CommitDetail detail, string key)
    {
        // A new detail: the diff the pane kept for the last one is never shown again (CommitPane keeps only its
        // own detail's), and through its owner it held all of that detail's diffs read so far.
        if (!ReferenceEquals(_commitPaneShown.Owner, detail.DiffByPath)) _commitPaneShown = default;
        if (detail.Files.Count == 0) { _selectedFilePath = null; _commitCursorPath = null; return; }
        if (_selectedFilePath == null || detail.Files.All(f => f.Path != _selectedFilePath))
        {
            _selectedFilePath = detail.Files[0].Path;
            // The cursor starts on the open file; the build re-checks that its row is
            // actually visible before drawing the highlight. A reload that keeps the open
            // file leaves the cursor where it was parked — the build moves it only if its
            // row is gone.
            _commitCursorPath = _selectedFilePath;
        }
        // A detail History's rest asked for that lands after the selection moved on: the colours would be for a
        // commit the reader has left. The move dropped the prefetch of the commit before; this one never starts.
        if (key != _detailAskedFor) return;
        PrefetchHighlight(detail);
    }

    /// <summary>
    /// Whether the Commit tab has been shown in this session. Until it has, a detail that lands while another view
    /// is on screen starts no tokenize (<see cref="PrefetchHighlight"/>): reading History a key every 400 ms, the
    /// colours of a tab that may never be opened were 3.7–4.3 MB of a key's 4.1–4.7 MB on all threads, and 1.5 of
    /// its 5.5 git runs (plan 17 round 15, NativeAOT). The first switch to the tab then colours the diff itself, once a
    /// session: a C# file of 900 lines drew plain for ~90 ms.
    /// </summary>
    private bool _commitTabOpened;

    /// <summary>
    /// Starts tokenizing the file the diff will open on, as soon as the commit's detail
    /// lands — which, when the detail was prefetched from History, is while the reader is
    /// still looking at the log.
    ///
    /// <para>The detail was already prefetched on selection, so switching to the Commit tab
    /// had its files and diffs ready; the colours were not, because
    /// <see cref="HighlightForCurrent"/> only asks once the Commit view is the one
    /// building. Measured on this repository: the detail was warm with 0 ms to wait, and
    /// then the tab switch was followed by ~350 ms of uncoloured diff. Nothing here is new
    /// work — it is the same content-addressed tokenize the pane would ask for, started one
    /// view earlier, so the pane's own request is a cache hit.</para>
    ///
    /// <para>Only the opening file. A commit of sixteen files would otherwise tokenize
    /// sixteen of them to show one, and moving between files inside the Commit view is a
    /// different (and much shorter) wait.</para>
    ///
    /// <para>And from another view only once the Commit tab has been opened in this session
    /// (<see cref="_commitTabOpened"/>): someone who only reads the log never pays for it.</para>
    /// </summary>
    private void PrefetchHighlight(CommitDetail detail)
    {
        if (View != JunctionView.Commit && !_commitTabOpened) return;
        if (_selectedFilePath is not { Length: > 0 } path) return;
        if (detail.Commit?.Hash is not { } hash) return;

        // The same gate BuildDiffBody applies. An image or any other binary never reaches
        // the text pane, so tokenizing one is waste that would be invisible on screen —
        // and prefetching it early is exactly how a rule enforced at the point of use gets
        // quietly broken from somewhere else. A file with no diff entry (a mode-only
        // change) has no text to colour either.
        if (IsImagePath(path)) return;
        if (!detail.DiffByPath.TryGetValue(path, out var diff) || diff.IsBinary) return;

        // Same arguments HighlightForCurrent will pass, so the keys agree: for a range
        // compare the base is explicit, and for a single commit it is null → "<hash>^". In
        // the log nothing is waiting for these yet, and the reader may be passing through.
        HighlightFor(diff, ExternalDiffMode.Commit, hash, detail.RangeBaseHash, rest: View != JunctionView.Commit);
    }

    // ── Header ───────────────────────────────────────────────────────────

    private Element BuildCommitHeader(GitCommit? commit, string hash)
    {
        var box = Flex.Column(gap: 8).FlexShrink(0)
            .Padding(new Thickness(12, 16, 12, 16))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));

        // Subject and body are one selection: they are one message, and a reader who drags
        // from the title into the body expects to get what they dragged over. The group is
        // bound to the message's lines, so the subject is line 0 of the same model.
        var lines = MessageLines(commit);
        _commitMsgGroup.Bind(commit?.Hash ?? hash, lines.Count, i => i >= 0 && i < lines.Count ? lines[i] : null);

        var row1 = Flex.Row(gap: 10).AlignItems(AlignItems.Center);
        row1.AddChild(Ui.GhostButton("History", Icons.ArrowLeft, () => SetView(JunctionView.History)));
        row1.AddChild(MessageLine(lines.Count > 0 ? lines[0] : commit?.Subject ?? "Loading…", 0, 15f,
                Nocturne.Text, FontWeight.Medium)
            .FlexGrow(1).FlexShrink(1).OverflowMode(TextOverflow.Ellipsis).MaxLines(1));
        row1.AddChild(Ui.IconButton(Icons.CaretUp, () => MoveCommitSelection(-1), "Previous commit (Ctrl ↑)", 30f));
        row1.AddChild(Ui.IconButton(Icons.CaretDown, () => MoveCommitSelection(1), "Next commit (Ctrl ↓)", 30f));
        box.AddChild(row1);

        var author = commit?.AuthorName ?? "";
        var row2 = Flex.Row(gap: 10).AlignItems(AlignItems.Center);
        row2.AddChild(Flex.Row(gap: 5).AlignItems(AlignItems.Center).Children(
            Box.New().Width(18).Height(18).CornerRadius(9f).Background(Nocturne.Accent800)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Children(Text.New(Initials(author)).FontSize(9f).TextColor(Nocturne.Accent100)),
            Text.New(author).FontSize(11.5f).TextColor(Nocturne.On(0.55))));
        row2.AddChild(CommitShaChip(commit?.Hash ?? hash, commit?.ShortHash));
        if (commit != null)
            row2.AddChild(Text.New(commit.AuthorDate.ToString("g")).FontSize(11.5f).TextColor(Nocturne.On(0.55)));
        row2.AddChild(Flex.Row(gap: 5).AlignItems(AlignItems.Center).Children(
            Ui.Icon(Icons.GitBranch, 12f, Nocturne.On(0.55)),
            Text.New(CommitBranchTitle(commit)).FontSize(11.5f).TextColor(Nocturne.On(0.55))));
        // What GitLab ran on this commit, and the merge request it heads, when the
        // repository is hosted there.
        if (BuildCommitHostedLine(commit?.Hash ?? hash) is { } hostedLine)
            row2.AddChild(hostedLine);

        // The toggle rides at the end of the metadata row, not beside the subject: row 1
        // already ends in two carets for stepping between commits, and a third would read
        // as one of them. It only exists when there is a body to hide.
        if (lines.Count > 1)
        {
            row2.AddChild(Box.New().FlexGrow(1));
            // Lines with something on them, not lines: git puts a blank one between subject
            // and body, and counting it tells the reader there is a third line of prose
            // waiting for them when there are two.
            int bodyLines = lines.Skip(1).Count(l => l.Trim().Length > 0);
            row2.AddChild((_commitMsgExpanded
                    ? Ui.GhostButton("Hide message", Icons.CaretUp, ToggleCommitMessage, 11.5f)
                    // Collapsed, the button is also the only sign there is anything there,
                    // so it says how much rather than just which way it opens.
                    : Ui.GhostButton(bodyLines > 0 ? $"{bodyLines} more line{(bodyLines == 1 ? "" : "s")}" : "Show message",
                        Icons.CaretDown, ToggleCommitMessage, 11.5f))
                .FlexShrink(0)
                .Tooltip($"{(_commitMsgExpanded ? "Hide" : "Show")} the message body ({Shortcuts.Keys("commit.message")})"));
        }
        box.AddChild(row2);

        // The body, when there is one and it is wanted. Bounded and scrollable: a long
        // release note of a commit message is not a reason for the diff to lose half its
        // height.
        if (lines.Count > 1 && _commitMsgExpanded)
        {
            // Skip the blank line git puts between subject and body. The header already
            // sets the subject apart — its own row, its own weight, the metadata beneath —
            // so drawing the separator as well leaves a gap that reads as a mistake.
            // Interior blank lines stay: those are the author's paragraphs.
            int first = 1;
            while (first < lines.Count && lines[first].Trim().Length == 0) first++;

            // Skipped for drawing only. The line stays in the model the selection group is
            // bound to, so a copy still yields the message as git stores it — the group
            // reads its text from there and tolerates a line with no label on screen.
            if (first < lines.Count)
            {
                var body = ScrollView.New().MaxHeight(132f).FlexShrink(0);
                for (int i = first; i < lines.Count; i++)
                    body.AddChild(MessageLine(lines[i], i, 12f, Nocturne.On(0.72), FontWeight.Regular));
                box.AddChild(body);
            }
        }

        return box;
    }

    /// <summary>
    /// The commit's hash, as something you can take away with you.
    ///
    /// <para>The hash was already on screen and was already the thing people came to this
    /// header for — to paste into a message, a ticket, or another terminal — but the only
    /// way to get it was to right-click the row back in History. A click copies the full
    /// forty characters (what every other tool wants); the context menu offers the
    /// abbreviated form for the places a person is going to read it.</para>
    /// </summary>
    private Element CommitShaChip(string hash, string? shortHash)
    {
        var abbreviated = shortHash ?? hash[..Math.Min(7, hash.Length)];
        var chip = Flex.Row(gap: 5).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(1, 5, 1, 5)).CornerRadius(Nocturne.RadiusSm)
            .Cursor(CursorType.Pointer)
            .Tooltip($"{hash}\nClick to copy");
        chip.AddChild(Ui.Mono($"commit {abbreviated}", 11.5f, Nocturne.On(0.55)));
        chip.AddChild(Ui.Icon(Icons.Copy, 11f, Nocturne.On(0.4)));
        chip.OnClick(e =>
        {
            e.StopPropagation = true;
            CopyToClipboard(hash);
            Flash($"Copied {abbreviated}");
        });
        chip.ContextMenu(() =>
        [
            Item(Icons.Copy, "Copy commit SHA", () => CopyToClipboard(hash)),
            Item(Icons.Copy, $"Copy short SHA ({abbreviated})", () => CopyToClipboard(abbreviated)),
        ]);
        chip.HoverBg(Nocturne.Neutral900, Color.Transparent);
        return chip;
    }

    /// <summary>Whether the Commit tab shows the message body under the subject.</summary>
    private bool _commitMsgExpanded;

    private void ToggleCommitMessage()
    {
        _commitMsgExpanded = !_commitMsgExpanded;
        Persist();
        MarkDirty();
    }

    /// <summary>True when the Commit tab is showing a commit whose message has a body —
    /// what gates the <c>m</c> key, so the letter stays free everywhere it would do
    /// nothing.</summary>
    private bool CommitMessageHasBody =>
        View == JunctionView.Commit && _detailRange == null
        && MessageLines(_commitDetail.Value.Commit
            ?? _history.Value.Commits.FirstOrDefault(c => c.Hash == _detailHash)).Count > 1;

    private string CommitBranchTitle(GitCommit? commit)
    {
        // Prefer a local branch decoration on the commit; fall back to the repo's branch.
        if (commit != null)
        {
            foreach (var raw in commit.Refs)
            {
                var d = raw.Trim();
                if (d.StartsWith("HEAD -> ", StringComparison.Ordinal))
                    return BranchName.Parse(d["HEAD -> ".Length..]).Title;
                if (d is "HEAD" || d.StartsWith("tag: ", StringComparison.Ordinal) || d.Contains('/'))
                    continue;
                return BranchName.Parse(d).Title;
            }
        }
        return BranchName.Parse(SummaryFor(_activeRepoPath).Branch).Title;
    }

    // ── Body: file tree + diff ───────────────────────────────────────────

    private Element BuildCommitBody(CommitDetail detail)
    {
        var row = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        // Narrow windows hide the diff pane; the file tree fills instead (open the
        // diff in VS Code with Ctrl+D — see OpenSelectedDiffExternally).
        row.AddChild(BuildFileTree(detail.Files, fill: _hideDiff));

        // Asked for with the pane hidden too: Ctrl+D still opens the file elsewhere, and refuses a
        // binary one by its patch.
        var (panePath, paneDiff) = CommitPane(detail);
        if (!_hideDiff)
        {
            row.AddChild(_commitSplit.Handle(Nocturne.Alpha(Nocturne.Accent, 0.18), Nocturne.Alpha(Nocturne.Accent, 0.40)));
            row.AddChild(BuildDiffPane(panePath, paneDiff));
        }
        return row;
    }

    // ── The file list: a virtual list of item rows ───────────────────────
    //
    // It was a scroll view holding a row for every file and folder, so every key — each step of
    // the cursor through it — built all of them again: 1.9 MB a key on a commit of 300 files in
    // 81 folders, every one of them in the accessibility tree. It is the Files tab's shape now: a
    // virtual list of item rows, the header its first, so only the rows on screen are elements
    // and a key makes the two rows the cursor left and reached: the cursor is the list's current
    // item, and a key that only moves it builds nothing (MoveCommitCursor). The rows keep the
    // heights they had (CommitRowHeights), so it looks and scrolls as it did.

    private Element BuildFileTree(IReadOnlyList<GitFileChange> files, bool fill = false)
    {
        // The rows are the visible part of the tree — folders and files in one flat list,
        // which is what the keyboard steps through.
        _commitFilesTree.Bind(files, f => f.Path, sort: ChangeTreeSort);
        SyncCommitFileRows();
        // A collapse (or a reload) can take the cursor's row away; fall back to the open
        // file, then to the top of the list.
        if (_commitCursorPath == null || CommitRowIndex(_commitCursorPath) < 0)
            _commitCursorPath = CommitRowIndex(_selectedFilePath) >= 0
                ? _selectedFilePath
                : _commitFileRows.FirstOrDefault()?.Path;

        // Everything else a row shows is the colour scheme and the scale its glyphs are cut at.
        var shape = new CommitTreeRowShape(Nocturne.Theme, Ui.DisplayScale);
        if (shape != _commitRowShape)
        {
            _commitRowShape = shape;
            (_fileScrollRef.Current as VirtualListElement<CommitTreeRowItem>)?.InvalidateRows();
        }

        var list = VirtualListElement<CommitTreeRowItem>.New()
            .Items(new CommitTreeRowItems(this, _commitFileRows, files.Count))
            .RenderWithState((item, s) => CommitTreeRow(item, cursor: s.IsCurrent))
            .RowHeights(_commitRowHeight ??= (item, _) => CommitRowHeight(item));
        list.Padding(new Thickness(8, 6, 8, 6))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 1, 0, 0));
        // The rows are what a reader walks — tree items for the folders, as before — in a tree,
        // as the Files tab's are (a scroll view, as it was, Narrator read as a pane). A row off
        // screen is not an element, so a reader no longer finds it there (the Files tab's trade).
        list.RowsAreComposite = true;
        list.Role = AccessibilityRole.Tree;
        // A build hands the list the cursor's row, wherever the cursor path was set.
        list.CurrentIndex = CommitListIndex(_commitCursorPath);
        // It holds the focus while nothing else does (OnAfterBuild), a Tab stop with no ring, as
        // History's list does. Its rows have no menu, so the Menu key and Shift+F10 open nothing,
        // as a right-click there opens nothing. It takes no key itself.
        list.IsFocusable = true;
        list.ShowsFocusVisual = false;
        list.AccessibleName = "Files changed";
        list.WithRef(_fileScrollRef);
        // When the diff pane is hidden the list fills the view; otherwise it's a fixed-width
        // sidebar next to the diff.
        if (fill) list.FlexGrow(1);
        else list.Width(_commitSplit.Size).FlexShrink(0);
        return list;
    }

    private readonly record struct CommitTreeRowShape(object Theme, float Scale);

    private CommitTreeRowShape _commitRowShape;
    private Func<CommitTreeRowItem, int, float>? _commitRowHeight;

    /// <summary>
    /// One row of the Commit view's file list as its list sees it: the header (no node), which
    /// carries the count; or a node, and what its look takes from the rest of the view — whether
    /// it is the open file, an open folder, and a reviewed file's threads. The cursor is the
    /// list's current item, not the item's: a key that moves it changes no item, and the list
    /// makes the row it left and the row it reached again. Opening a folder moves the rows below
    /// it, which are other nodes at those places now.
    /// </summary>
    internal readonly record struct CommitTreeRowItem(TreeNode<GitFileChange>? Node, int Files, bool Open,
        bool Expanded, (int Threads, int Unresolved) Threads);

    /// <summary>The header and the visible rows as the list's items, each made when the list
    /// asks for it — a key compares the rows on screen, not every row.</summary>
    private sealed class CommitTreeRowItems(JunctionApp app, List<TreeNode<GitFileChange>> rows, int files)
        : IReadOnlyList<CommitTreeRowItem>
    {
        public int Count => rows.Count + 1;

        public CommitTreeRowItem this[int index]
        {
            get
            {
                if (index == 0) return new CommitTreeRowItem(null, files, false, false, default);
                var node = rows[index - 1];
                return node.IsFolder
                    ? new CommitTreeRowItem(node, 0, false, app._commitFilesTree.IsExpanded(node), default)
                    : new CommitTreeRowItem(node, 0, node.Path == app._selectedFilePath, false,
                        app.ReviewThreadCounts(node.Path));
            }
        }

        public IEnumerator<CommitTreeRowItem> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Rows the Commit view's file list has made, for tests.</summary>
    internal int CommitTreeRowsMade { get; private set; }

    private Element CommitTreeRow(CommitTreeRowItem item, bool cursor)
    {
        CommitTreeRowsMade++;
        if (item.Node is not { } node)
            return Text.New($"{item.Files} FILES CHANGED").FontSize(10f)
                .TextColor(Nocturne.On(0.40)).Padding(new Thickness(6, 8, 6, 8));
        return node.IsFolder
            ? CommitFolderRow(node, cursor, item.Expanded)
            : FileTreeRow(node, item.Open, cursor, item.Threads);
    }

    // The heights the rows had in the scroll view, which a virtual list has to be told: each is
    // its padding (6 above, 6 below) and its tallest child — the name, 12 px text in a file row
    // and 11.5 px medium in a folder row — and the header is one 10 px line. Measured from the
    // faces as layout measures a line, once per display scale.
    private (float Scale, float Header, float Folder, float File) _commitRowHeights;

    private float CommitRowHeight(CommitTreeRowItem item)
    {
        var h = CommitRowHeights();
        return item.Node is null ? h.Header : item.Node.IsFolder ? h.Folder : h.File;
    }

    private (float Scale, float Header, float Folder, float File) CommitRowHeights()
    {
        float scale = Ui.DisplayScale;
        if (_commitRowHeights.File > 0 && _commitRowHeights.Scale == scale) return _commitRowHeights;
        float file = Math.Max(LineHeight(12f), LineHeight(11f, Fonts.Mono, FontWeight.Bold));
        float folder = Math.Max(LineHeight(11.5f, weight: FontWeight.Medium), Math.Max(LineHeight(10f), Ui.IconBox(12f)));
        float header = LineHeight(10f);
        // No measure context yet (nothing has been drawn): what the default face gives, until a
        // later build measures.
        if (file <= 0) return (scale, 25.3f, 27.3f, 28f);
        return _commitRowHeights = (scale, 12f + header, 12f + folder, 12f + file);
    }

    // The visible rows, kept while the tree and its open folders are what they were: flattened
    // again on every key, they were a list of every row and a walk of the tree a key. Indexed by
    // path for the cursor's lookups. The tree is another object for another commit's files.
    private (object? Roots, int Gen) _commitRowsKey;
    private Dictionary<string, int>? _commitRowIndex;

    private void SyncCommitFileRows()
    {
        var key = ((object?)_commitFilesTree.Roots, _commitTreeGen);
        if (key == _commitRowsKey) return;
        _commitRowsKey = key;
        _commitFileRows = _commitFilesTree.Rows();
        _commitRowIndex = null;
    }

    /// <summary>Where a path is among the visible rows, or -1.</summary>
    private int CommitRowIndex(string? path)
    {
        if (path is null) return -1;
        if (_commitRowIndex is null)
        {
            _commitRowIndex = new Dictionary<string, int>(_commitFileRows.Count, StringComparer.Ordinal);
            for (var i = 0; i < _commitFileRows.Count; i++) _commitRowIndex[_commitFileRows[i].Path] = i;
        }
        return _commitRowIndex.TryGetValue(path, out var index) ? index : -1;
    }

    /// <summary>The list's index of a path's row (the header is the list's first), or -1.</summary>
    private int CommitListIndex(string? path) => CommitRowIndex(path) is var i and >= 0 ? i + 1 : -1;

    /// <summary>Brings the cursor's row on screen. The list may not have realized it, so its band
    /// comes from the row heights, summed in the order the list sums them (the header first).</summary>
    private void ScrollCommitCursorIntoView()
    {
        if (_fileScrollRef.Current is not VirtualListElement<CommitTreeRowItem> list) return;
        int index = CommitRowIndex(_commitCursorPath ?? _selectedFilePath);
        if (index < 0) return;
        var h = CommitRowHeights();
        float top = 0f + h.Header;
        for (int i = 0; i < index; i++) top += _commitFileRows[i].IsFolder ? h.Folder : h.File;
        list.ScrollRangeIntoView(top, _commitFileRows[index].IsFolder ? h.Folder : h.File);
    }

    /// <summary>Resets the tree when the Commit view moves to another commit (or range).
    /// Folders someone collapsed belong to the list they were collapsed in; carrying the
    /// state to the next commit would fold away files they never chose to hide. An amended or
    /// rebased copy of the commit is not another one.</summary>
    private void SyncCommitFileTree(string head, string? @base = null)
    {
        var was = _commitTreeOf;
        if (was == (head, @base)) return;
        _commitTreeOf = (head, @base);
        if (StandsFor(was.Head, head) && (@base is null ? was.Base is null : StandsFor(was.Base, @base))) return;
        _commitFilesTree.ClearOverrides();
        _commitTreeGen++;
        _commitCursorPath = null;
    }

    private bool MoveFileByKey(KeyDownEvent e)
    {
        if (_commitFileRows.Count == 0) return false;
        var i = CommitCursorIndex();
        switch (e.Key)
        {
            case KeyCode.Down: return MoveCommitCursor(i + 1);
            case KeyCode.Up: return MoveCommitCursor(i - 1);
            case KeyCode.PageDown: return MoveCommitCursor(i + 8);
            case KeyCode.PageUp: return MoveCommitCursor(i - 8);
            case KeyCode.Home: return MoveCommitCursor(0);
            case KeyCode.End: return MoveCommitCursor(_commitFileRows.Count - 1);
            // The conventional folder keys, via the tree model: right opens a closed
            // folder and otherwise descends, left closes an open one and otherwise
            // steps out to the parent.
            case KeyCode.Right: return CommitTreeStep(i, right: true);
            case KeyCode.Left: return CommitTreeStep(i, right: false);
            case KeyCode.Enter or KeyCode.Space when _commitFileRows[i].IsFolder:
                _commitFilesTree.Toggle(_commitFileRows[i]);   // MarkDirty via onChanged
                return true;
            default: return false;
        }
    }

    private int CommitCursorIndex() => Math.Max(0, CommitRowIndex(_commitCursorPath ?? _selectedFilePath));

    /// <summary>Moves the cursor to a visible row. A file row opens too, so arrowing
    /// through the list still previews each diff; a folder row only moves the highlight
    /// and leaves the open file on screen — the same as the Files tab, and better than
    /// blanking the pane every time the cursor crosses a folder. A move onto a folder, or back
    /// onto the open file, is the live list's current item, with no build: the list makes the row
    /// the cursor left and the one it reached, and a key past the end does nothing. A build for
    /// it made the whole view, 64 elements and 73 KB a folder key (plan 17 round 19).</summary>
    private bool MoveCommitCursor(int index)
    {
        if (_commitFileRows.Count == 0) return true;
        index = Math.Clamp(index, 0, _commitFileRows.Count - 1);
        var node = _commitFileRows[index];
        _commitCursorPath = node.Path;
        if (node.IsFolder || node.Path == _selectedFilePath)
        {
            if (_fileScrollRef.Current is VirtualListElement<CommitTreeRowItem> live && _window.IsInTree(live))
            {
                // What the build's after-hook did for a move (OnAfterBuild), now, before the
                // frame's layout: the least scroll that shows the row.
                _pendingScrollToSelected = false;
                live.CurrentIndex = index + 1;   // the header is the list's first row
                ScrollCommitCursorIntoView();
            }
            else
            {
                _pendingScrollToSelected = true;
                MarkViewDirty();
            }
            return true;
        }
        _pendingScrollToSelected = true;
        _selectedFilePath = node.Path;
        // Tracked: selecting an image file activates a new per-file image-diff loader.
        RerenderView();
        return true;
    }

    private bool CommitTreeStep(int index, bool right)
    {
        var landed = _commitFilesTree.Step(_commitFileRows, index, right);
        if (landed != index) MoveCommitCursor(landed);
        else _pendingScrollToSelected = true;   // the step expanded or collapsed instead
        return true;
    }

    private static int IndexOfPath(IReadOnlyList<GitFileChange> files, string path)
    {
        for (var i = 0; i < files.Count; i++)
            if (files[i].Path == path) return i;
        return -1;
    }

    private Element CommitFolderRow(TreeNode<GitFileChange> node, bool cursor, bool expanded)
    {
        var row = ChangeFolderRow(node, expanded);
        // Cursor and open state both change how the row looks, and a collapse moves
        // every row below it — without them in the key a patched row would keep the
        // previous occupant's handler and clicking one folder would toggle another.
        row.Key = "d:" + node.Path + (cursor ? "#c" : "") + (expanded ? "#o" : "");
        if (cursor) row.Background(Nocturne.Neutral800);
        row.OnClick(_ =>
        {
            _commitCursorPath = node.Path;
            _commitFilesTree.Toggle(node);   // MarkDirty via the model's onChanged
        });
        if (!cursor) row.HoverBg(Nocturne.Neutral900, Color.Transparent);
        return row;
    }

    private Element FileTreeRow(TreeNode<GitFileChange> node, bool selected, bool cursor,
        (int Threads, int Unresolved) threads)
    {
        var f = node.Item;
        var (letter, color) = StatusLetter(f.Kind);

        var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center)
            .Padding(ChangeRowPadding(node.Depth)).CornerRadius(Nocturne.RadiusRow)
            .Cursor(CursorType.Pointer).Tooltip(f.Path);
        // Include selection in the key so a selection change replaces the row outright:
        // the hover baseline differs per state, and a fresh element can't be left
        // showing the other state's hover tint.
        row.Key = f.Path + (selected ? "#s" : "") + (cursor ? "#c" : "");
        if (selected) row.Background(Nocturne.Accent900);
        else if (cursor) row.Background(Nocturne.Neutral800);

        row.AddChild(Box.New().Width(16).FlexShrink(0)
            .Children(Ui.Mono(letter, 11f, color).FontWeight(FontWeight.Bold)));
        // Only the file name: the folder above it is the row that carries the directory,
        // which is the whole point of grouping them.
        row.AddChild(Text.New(node.Segment).FontSize(12f).FlexGrow(1).FlexShrink(1)
            .OverflowMode(TextOverflow.Ellipsis).MaxLines(1));
        // Reviewing: how many threads the file has, and whether any is still open.
        if (ReviewFilePill(threads) is { } pill) row.AddChild(pill);

        row.OnClick(_ => { _commitCursorPath = f.Path; _selectedFilePath = f.Path; Rerender(); });
        if (!selected && !cursor) row.HoverBg(Nocturne.Neutral900, Color.Transparent);
        return row;
    }

    private static (string Letter, Color Color) StatusLetter(FileChangeKind kind) => kind switch
    {
        FileChangeKind.Added => ("A", Nocturne.StatusLetter('A')),
        FileChangeKind.Modified => ("M", Nocturne.StatusLetter('M')),
        FileChangeKind.Deleted => ("D", Nocturne.StatusLetter('D')),
        FileChangeKind.Renamed => ("R", Nocturne.StatusLetter('R')),
        FileChangeKind.Copied => ("C", Nocturne.StatusLetter('R')),
        FileChangeKind.Untracked => ("U", Nocturne.StatusLetter('U')),
        FileChangeKind.Conflicted => ("!", Nocturne.DangerText),
        _ => ("?", Nocturne.Neutral400),
    };

    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        var s = parts[0][..1];
        if (parts.Length > 1) s += parts[^1][..1];
        return s.ToUpperInvariant();
    }
}
