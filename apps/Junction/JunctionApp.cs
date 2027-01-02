using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Core.Reactivity;
using System.Runtime.CompilerServices;
using Junction.Git;
using Junction.Theme;

namespace Junction;

public enum JunctionView { Overview, History, Commit, Changes, Branches, Tags, Files }

/// <summary>
/// Root of the Junction multi-repo git client: a workspace-oriented shell
/// (title bar · sidebar · seven segmented views) over the real <see cref="GitRepository"/>
/// backend. This is the Nocturne redesign of the Junction sample.
///
/// <para>The shell, sidebar (workspaces / repositories / co-usage), command palette and all
/// seven views — Overview, History, Commit, Changes, Branches, Tags, Files, on keys 1–7 —
/// render real repository data.</para>
/// </summary>
public partial class JunctionApp : Component, IDisposable
{
    // Work this app hands back to the UI thread (a worker landing, a timer, a watcher) goes to
    // _app.Post: it runs in this app's frames or nowhere. The static Application.InvokeOnMainThread
    // gives a disposed application's work to whichever is current: in a test run, to the next
    // test's session (Vesper's connecting nudge built disposed apps there, PR #42).
    private readonly Application _app;
    private readonly Window _window;
    private readonly JunctionSettingsData _settings;
    private readonly IFileDialogs _fileDialogs;

    // One GitRepository per path, plus a background summary loader per path so
    // the sidebar's branch / ahead-behind / dirty badges never block Build().
    private readonly Dictionary<string, GitRepository> _repos = new();
    private readonly KeyedAsyncLoader<string, RepoSummary> _summaryLoaders =
        new(RepoSummary.Pending, capacity: 32, comparer: PathComparer);

    // Per-repo data generation. Every cached loader keys on it, so a repo's
    // views/summary reload only when *that* repo's data actually changed (a git
    // action here, or an external change the watcher reports). Unrelated repos
    // keep their cached values, which is what makes switching between them fast.
    private readonly Dictionary<string, int> _dataGen = new();
    // The generation of what HEAD, the refs and the config say: moves with the data's, but
    // for a watcher event in the working tree or the index alone (see RefsGen).
    private readonly Dictionary<string, int> _refsGen = new();

    // One filesystem watcher per repo in the active workspace, so commits, pushes
    // and edits made by other git clients are noticed and the affected repo's
    // cache is invalidated.
    private readonly Dictionary<string, GitWatcher> _watchers = new(PathComparer);

    // The GitLab identities the app is signed in with, and the clients they yield. Owns the
    // token/identity split (see GitLab.GitLabAccounts); the pane that shows them is in
    // JunctionApp.GitLabAccounts.cs.
    private readonly GitLab.GitLabAccounts _gitlab;

    // Active pointers.
    private string _activeWorkspaceId;
    private string _activeRepoPath;

    // View + chrome state.
    [Reactive] public partial JunctionView View { get; set; }
    private bool _sidebarCollapsed;

    // Responsive breakpoints, measured against the *content* width (viewport minus
    // the sidebar) since the toolbar and the views live to the right of it — so
    // collapsing the sidebar frees room and re-evaluates the breakpoints too. Both
    // flags are flipped from the window's Resized event (and ToggleSidebar); the
    // reactive build doesn't re-run on resize on its own, so RecomputeResponsive
    // bumps _revision only when a breakpoint actually crosses.
    //
    // CompactChromeContentWidth: below it the title-bar breadcrumb + toolbar
    // collapse to icon-only and the commit-row ref chips hide. The full-label
    // toolbar needs ~1100 dip of content to lay out without clipping its trailing
    // buttons (the tabs are FlexShrink(0), so they no longer compress to fit); the
    // rest is headroom for the wider system fonts other platforms resolve.
    //
    // Measured, not estimated — and re-measured whenever the toolbar gains
    // something (see RepositoryToolsTests). The 910 this used to be was measured
    // against a five-tab toolbar; the two tabs added since pushed the real
    // requirement to ~1050, so every window between the two numbers had been
    // laying out a toolbar that ran off its own row and took the stash button
    // with it.
    private const float CompactChromeContentWidth = 1140f;
    // HideDiffContentWidth: below it the Commit/Changes views drop the diff pane
    // and let the file list fill (the 3-pane split gets unusable when narrow).
    private const float HideDiffContentWidth = 620f;
    // CompactTableContentWidth / NarrowTableContentWidth: below the first the Branches and
    // Tags tables narrow their fixed columns (Checkout goes icon-only), below the second they
    // drop LAST COMMIT / COMMIT too, so the name column keeps its room (derived beside the
    // columns, in JunctionApp.Branches.cs).
    private const float SidebarExpandedWidth = 266f;
    private const float SidebarRailWidth = 58f;
    private bool _compactChrome;
    private bool _hideDiff;
    private bool _compactTables;
    private bool _narrowTables;

    private float ContentWidth =>
        _window.LayoutWidth - (_sidebarCollapsed ? SidebarRailWidth : SidebarExpandedWidth);

    // Bumped to force a *reactive* rebuild (via the build Effect) rather than the
    // untracked MarkDirty/ForceRebuild path. Switching the active repo activates a
    // different per-repo loader, and only a tracked rebuild re-subscribes the
    // Effect to that loader's signals — otherwise its async load completes unseen
    // and the view stays on stale/empty data until the next tracked rebuild.
    private readonly Signal<int> _revision = new(0);

    // History state. Per-repo loaders (kept in a dictionary) retain each repo's
    // last-loaded value so returning to a repo is instant; see LoaderFor.
    private readonly KeyedAsyncLoader<string, HistoryData> _historyLoaders =
        new(HistoryData.Empty, capacity: 16, comparer: PathComparer);
    // The +/- counts per commit, by hash. The value only ever grows: a hash's numstat never
    // changes, so each chunk landing merges into what was there, and a reload after a fetch
    // or a commit computes only the commits it did not have (see EnsureHistoryStatsLoaded).
    private readonly KeyedAsyncLoader<string, Dictionary<string, (int Added, int Deleted)>> _historyStatLoaders =
        new(NoStats, capacity: 16, comparer: PathComparer);
    // Multi-selection à la Windows lists: _selectedCommitHash is the focused/lead
    // commit (keyboard nav, context menus), _selectedCommitHashes the full selection
    // (always contains the focused one), _selectionAnchorHash the Shift-range anchor.
    private string? _selectedCommitHash;
    private readonly HashSet<string> _selectedCommitHashes = new(StringComparer.Ordinal);
    private string? _selectionAnchorHash;

    // Branch-tab compare: the Branches list is a Windows-style multi-select (plain
    // click/nav single-selects, Ctrl toggles, Ctrl+arrows move the caret only,
    // Ctrl+Space toggles the focused row). Selection is tracked by branch identity
    // (full ref name) in _selectedBranches, so two branches at the SAME commit are
    // both representable (→ a "no differences" compare), which a tip-hash set could
    // not. When ≥2 are selected, _branchCompare caches the oldest→newest tip pair
    // (base = older, head = newer) plus labels; SelectedRange returns it directly, so
    // the diff resolves even when a tip is filtered out of the loaded History list.
    // A History selection edit clears it (see EndBranchCompare / SetCommitSelection).
    private readonly record struct BranchCompare(
        string BaseFull, string HeadFull,
        string BaseHash, string HeadHash,
        string BaseLabel, string HeadLabel);
    private BranchCompare? _branchCompare;
    private readonly HashSet<string> _selectedBranches = new(StringComparer.Ordinal);
    private string _historyQuery = "";
    private readonly Ref<TextInputElement> _historySearchRef = new();
    private bool _pendingHistorySearchFocus;
    // Content search (pickaxe): a server-side `git log -S/-G` re-run, distinct from
    // the client-side _historyQuery quick filter. Empty ⇒ inactive.
    private bool _contentSearchOpen;
    private string _contentQuery = "";
    private string _contentApplied = "";       // the query actually loaded (drives the key)
    private bool _contentRegex;                 // false = -S literal, true = -G regex
    private readonly Ref<TextInputElement> _contentSearchRef = new();
    private bool _pendingContentSearchFocus;
    // Per-repo "include in history" branch sets. Empty ⇒ all branches.
    private readonly Dictionary<string, HashSet<string>> _includeBranches = new();
    private readonly Ref<VirtualListElement<GitCommit>> _commitListRef = new();
    private bool _pendingScrollToSelected;
    /// <summary>A commit another view asked History to reveal (the blame gutter), held until
    /// the log it has to be found in is loaded. See <c>ResolvePendingReveal</c>.</summary>
    private string? _pendingRevealHash;

    // Commit-details state.
    // The file lists in Commit and Changes are as wide as the user last dragged them.
    // Bounded so a drag can neither hide the list nor squeeze the diff out of existence.
    private const float MinFileListWidth = 150f;
    private const float MaxFileListWidth = 720f;
    private readonly PaneSplitter _commitSplit;
    private readonly PaneSplitter _changesSplit;

    private readonly AsyncLoader<CommitDetail> _commitDetail = new(CommitDetail.Empty);
    private string? _detailHash;          // commit the loaded detail belongs to
    // Multi-select compare shown instead: diff between the oldest and newest
    // selected commits (Base = oldest, Head = newest). Null in single-commit mode.
    private (string BaseHash, string HeadHash)? _detailRange;
    private string? _selectedFilePath;    // file selected in the Commit view
    // The Commit view's file list is a folder tree (JunctionApp.ChangeTree.cs). The
    // cursor is the highlighted row and may sit on a folder; _selectedFilePath stays the
    // file the diff pane shows, so crossing a folder doesn't blank it. _commitFileRows is
    // the visible-row order the arrow keys step, kept while the tree and its open folders
    // are what they were (see SyncCommitFileRows).
    private readonly TreeView<GitFileChange> _commitFilesTree;
    private List<TreeNode<GitFileChange>> _commitFileRows = [];
    /// <summary>Bumped by every change to which of the Commit tree's folders are open.</summary>
    private int _commitTreeGen;
    private string? _commitCursorPath;
    private (string? Head, string? Base) _commitTreeOf;   // the commit (or range) the expansion belongs to

    // Changes (staging) state. Multi-selection à la Windows lists, the same model as
    // the History list above: the three _changeSel* fields are the FOCUS caret — the
    // one file the diff pane, Ctrl+D and the line-level staging selection follow —
    // while _changeSelection is the selection set and _changeAnchor anchors Shift
    // ranges. The selection may legitimately go empty, and the caret may sit outside
    // it after Ctrl+arrows / Ctrl+Space.
    //
    // One rule is specific to this list: a selection never spans two of the three
    // sections (Conflicts / Staged / Changes). "Stage these files" has no single
    // meaning for a set that is half staged and half not, so any range or toggle that
    // would cross a section boundary starts a fresh selection in the clicked row's
    // section instead — see OnChangeRowClick and MoveChangeSelection.
    private readonly KeyedAsyncLoader<string, ChangesData> _changesLoaders =
        new(ChangesData.Empty, capacity: 16, comparer: PathComparer);
    private string? _changeSelPath;
    private bool _changeSelStaged;
    // True when the selected file is a merge conflict; the right pane then shows the
    // ours/theirs resolution UI instead of a diff.
    private bool _changeSelConflicted;
    private readonly HashSet<ChangeRef> _changeSelection = new();
    private ChangeRef? _changeAnchor;
    // The focus caret. It may sit on a folder row, which the three _changeSel* fields
    // above deliberately do not follow: the right pane keeps showing the file it was
    // showing, rather than blanking every time the caret crosses a folder.
    private ChangeRef? _changeCaret;
    // One folder tree per section (JunctionApp.ChangeTree.cs). Separate trees because
    // they are separate lists: collapsing `src` among the staged files says nothing
    // about the same folder among the unstaged ones.
    private readonly Dictionary<ChangeSection, TreeView<GitFileChange>> _changeTrees = new();
    private string? _changeTreeRepo;   // the repository the expansion state belongs to
    // How many files the selection covers, counted once per build so every row that
    // offers an action can label itself with it without walking the list again.
    private int _changeSelFileCount;
    // Scroll the keyboard-focused file row into view (the list isn't focused, so it
    // won't follow the caret on its own).
    private readonly Ref<VirtualListElement<ChangeListItem>> _changeScrollRef = new();
    private string _commitSummary = "";
    private string _commitDescription = "";
    private readonly Ref<TextInputElement> _summaryRef = new();
    private readonly Ref<TextAreaElement> _descRef = new();
    /// <summary>Whether the composer rewrites HEAD instead of adding a commit. Not persisted
    /// and cleared after every commit: amending is a decision about one commit, and a checkbox
    /// that survived would quietly rewrite the next one too.</summary>
    private bool _amendCommit;
    /// <summary>HEAD's message as it was poured into the fields when amend was switched on, so
    /// switching it back off can take out exactly what it put in and leave anything typed
    /// since then alone.</summary>
    private string? _amendPrefill;

    // Branches (management) state. The list itself lives in the repo summary (see
    // RepoSummary); _sortedBranches memoizes its display order per loaded list.
    private (IReadOnlyList<GitBranch> Source, IReadOnlyList<GitBranch> Sorted) _sortedBranches = ([], []);
    private string _branchQuery = "";
    private int _branchSel;
    private readonly Ref<TextInputElement> _branchSearchRef = new();
    private readonly Ref<VirtualListElement<BranchRowItem>> _branchScrollRef = new();
    private bool _pendingBranchSearchFocus;

    // Tags state, shaped like the branches state above.
    private readonly KeyedAsyncLoader<string, TagsData> _tagsLoaders =
        new(TagsData.Empty, capacity: 16, comparer: PathComparer);
    private string _tagQuery = "";
    private int _tagSel;
    private readonly Ref<TextInputElement> _tagSearchRef = new();
    private readonly Ref<VirtualListElement<TreeNode<GitTag>>> _tagScrollRef = new();
    private bool _pendingTagSearchFocus;

    // Diff mode is a single app-level toggle shared by all diff panes.
    private bool _diffSplit;
    private bool _diffFull;

    // Commit-view file list: scroll the keyboard-selected file into view.
    private readonly Ref<ScrollViewElement> _fileScrollRef = new();

    // Command palette.

    // Modal text-input dialog (new branch / rename / set upstream…).
    private DialogSpec? _dialog;
    private string _dialogValue = "";
    private bool _dialogChecked;
    private readonly Ref<TextInputElement> _dialogRef = new();
    private bool _pendingDialogFocus;

    // Repository / workspace management modal + the Repositories "+" popover.
    private ModalForm? _modal;
    private readonly Ref<TextInputElement> _modalNameRef = new();
    private bool _pendingModalFocus;
    private IReadOnlyList<ContextMenuItem>? _popover;
    private float _popoverX, _popoverY;

    // Interactive rebase dialog (newest-first todo editor + reword sub-dialog).
    private RebaseState? _rebase;
    private int _rbSel;
    private int? _rbRewordIndex;          // row whose message the sub-dialog edits
    private string _rbRewordText = "";
    private readonly Ref<TextAreaElement> _rbRewordRef = new();
    private bool _pendingRewordFocus;

    // Toast.
    private readonly ToastHost _toasts;

    /// <summary>What the sidebar badge and the Overview card say about a repository — and,
    /// since the ahead/behind counts come from listing every ref anyway, the whole branch
    /// list. The Branches view reads it from here rather than asking git a second time,
    /// which also means every repository the sidebar shows has its Branches tab warm.</summary>
    private readonly record struct RepoSummary(string Branch, int Ahead, int Behind, int Dirty, string Version = "")
    {
        public static readonly RepoSummary Pending = new("…", 0, 0, 0);
        public IReadOnlyList<GitBranch> Branches { get; init; } = [];
        /// <summary>The configured remotes — what says where the repository is hosted (see
        /// GitLabRemoteFor). One <c>git remote -v</c>, read with the rest of the summary.</summary>
        public IReadOnlyList<GitRemote> Remotes { get; init; } = [];

        /// <summary>The half-finished merge / rebase / cherry-pick / revert the repository is
        /// sitting in, if any. Carried here rather than left to the Changes view: a pull that
        /// stops on conflicts is the one repository state a user must not be able to walk past,
        /// and the sidebar row and the Overview card are what they are looking at when it
        /// happens. Four <c>File.Exists</c> calls on top of a load that already runs git.</summary>
        public SequencerOp Op { get; init; } = SequencerOp.None;
        /// <summary>Unmerged files, counted from the same status the dirty count comes from.</summary>
        public int Conflicts { get; init; }
        public bool InSequencer => Op != SequencerOp.None;

        /// <summary>The same summary by content: the lists compared item by item, where the
        /// record's own equality compares them by reference.</summary>
        public bool SameAs(RepoSummary other) =>
            Branch == other.Branch && Ahead == other.Ahead && Behind == other.Behind && Dirty == other.Dirty
            && Version == other.Version && Op == other.Op && Conflicts == other.Conflicts
            && Branches.SequenceEqual(other.Branches) && Remotes.SequenceEqual(other.Remotes);
    }

    /// <summary>The commit list itself. The per-commit +/- counts are deliberately not
    /// here: they come from a second <c>git log --numstat</c> pass that costs many times
    /// what the log does (about a second against a hundred milliseconds on a repository of
    /// a few hundred commits), so they load behind the list in <see cref="_historyStatLoaders"/>
    /// and fill in once the rows are already on screen.</summary>
    /// <param name="Key">The log this window of commits belongs to — repository, include set,
    /// content search and refs generation. The next page is appended only onto data with the
    /// same key; anything else is reloaded from the top (see EnsureHistoryLoaded).</param>
    /// <param name="Depth">How many commits were asked for.</param>
    /// <param name="Exhausted">True when git had fewer commits than were asked for — there is
    /// no older page to load.</param>
    private readonly record struct HistoryData(
        IReadOnlyList<GitCommit> Commits,
        Dictionary<string, GitGraphRow> Graph,
        HashSet<string> Remotes,
        string Key = "",
        int Depth = 0,
        bool Exhausted = false)
    {
        public static readonly HistoryData Empty = new([], new(), new());
    }

    private static readonly Dictionary<string, (int Added, int Deleted)> NoStats = new();

    private readonly record struct CommitDetail(
        GitCommit? Commit,
        IReadOnlyList<GitFileChange> Files,
        Dictionary<string, GitFileDiff> DiffByPath,
        string? RangeBaseHash = null,   // non-null: a multi-select compare against this base
        // Non-null: the commit's patch was too long to read whole, and DiffByPath holds only the
        // files read so far; the others are read when they are opened (CommitDiffFor).
        FilePatches? Patches = null)
    {
        public static readonly CommitDetail Empty = new(null, [], new());
    }

    private readonly record struct ChangesData(
        IReadOnlyList<GitFileChange> Staged,
        IReadOnlyList<GitFileChange> Unstaged,
        Dictionary<string, GitFileDiff> StagedDiffs,
        Dictionary<string, GitFileDiff> UnstagedDiffs,
        IReadOnlyList<GitFileChange> Conflicted,
        ConflictSides? Sequencer,
        IReadOnlyList<string> AssumeUnchanged,
        // HEAD's full message, or null in a repository with no commits yet. Read here rather
        // than on the UI thread because that is the one place in this view already off it,
        // and it answers both of the amend checkbox's questions: whether there is anything to
        // amend, and what to put in the fields when you say so.
        string? HeadMessage = null,
        // Non-null: the working tree's diffs were too long to read whole, and the two dictionaries
        // hold only the files read so far; the others are read when they are shown (ChangesDiffFor).
        ChangePatches? Patches = null)
    {
        public static readonly ChangesData Empty = new([], [], new(), new(), [], null, []);

        /// <summary>Whether a merge, rebase, cherry-pick or revert is half-finished. The
        /// banner, the always-visible right pane and the "no changes" placeholder all key
        /// off this rather than off the conflict count: an operation with every conflict
        /// resolved is still an operation waiting to be continued or aborted.</summary>
        public bool InSequencer => Sequencer != null;
    }

    /// <summary>Which of the Changes view's three lists a file row lives in. Part of a
    /// row's identity rather than a property of the file: a partially-staged file has a
    /// row in <see cref="ChangeSection.Staged"/> AND one in <see cref="ChangeSection.Unstaged"/>,
    /// and they select independently.</summary>
    private enum ChangeSection { Conflicted, Staged, Unstaged }

    /// <summary>A row in the Changes list: a file, or — since the three lists group by
    /// folder — the folder gathering some of them. A folder row selects, stages and
    /// unstages as everything below it, so it needs an identity of its own; a file and
    /// the folder of the same name could never both exist in git, but the flag keeps the
    /// two kinds of row from ever comparing equal by accident.</summary>
    private readonly record struct ChangeRef(string Path, ChangeSection Section, bool IsFolder = false);

    /// <summary>The half-finished operation plus the two commits its conflicts are
    /// between, resolved once per load so the resolution pane can name them.</summary>
    /// <remarks>Which side is which comes from <see cref="SequencerState"/>, not from an
    /// assumption here — during a rebase "ours" is the branch being rebased onto and
    /// "theirs" is the user's own commit, the reverse of a merge.</remarks>
    private readonly record struct ConflictSides(
        SequencerState State, GitCommit? Ours, GitCommit? Theirs);

    private readonly record struct TagsData(IReadOnlyList<GitTag> All)
    {
        public static readonly TagsData Empty = new([]);
    }

    /// <param name="historyPageCommits">How many commits a page of the History log holds.
    /// A test shrinks it to page through a small repository; the first page loads in this
    /// constructor, so it cannot be set afterwards.</param>
    /// <param name="credentialStore">Where GitLab tokens are kept. Defaults to the OS store;
    /// tests hand in an in-memory one so nothing lands in the developer's Credential Manager.</param>
    /// <param name="gitLabHandler">Per host, the HTTP handler GitLab calls go through — null
    /// for the network. Tests hand in a recorded one.</param>
    public JunctionApp(Application app, Window window, JunctionSettingsData settings,
        IFileDialogs? fileDialogs = null, int historyPageCommits = DefaultHistoryPageCommits,
        ICredentialStore? credentialStore = null,
        Func<string, System.Net.Http.HttpMessageHandler?>? gitLabHandler = null)
    {
        _app = app;
        _window = window;
        _settings = settings;
        _historyPageCommits = historyPageCommits;
        _settings.Normalize();
        _gitlab = new GitLab.GitLabAccounts(_settings.GitLabAccounts,
            credentialStore ?? CredentialStore.Default, Persist, gitLabHandler);
        // The built-in widgets read the Application theme rather than the colours this app
        // paints with, and TextInputElement.ApplyTheme re-reads it on every style pass — so
        // an unthemed Application leaves the search boxes and commit fields flat white in an
        // otherwise Nocturne window. Program.cs sets this too, before the first frame; doing
        // it here as well means anything that hosts JunctionApp directly (tests, screenshot
        // harnesses) gets the same window the user sees. Mirrors CommanderApp.
        Nocturne.Use(_settings.Appearance.Theme);
        _app.Theme = Nocturne.ToHultTheme();
        _spellChecker = _app.SpellChecker;
        FollowSpellingSetting();
        // The window's dialogs are the real ones on a desktop and the scriptable
        // headless pair under test, so nothing needs substituting for either.
        _fileDialogs = fileDialogs ?? window.FileDialogs;
        // The diff's sideways offset: a step moves the code cells on screen and builds nothing
        // (plan 17 round 21). The pan builds the view only for a step with no code cell in the
        // tree (HorizontalPan's onChanged), and the chrome shows none of this.
        _diffPan = new HorizontalPan(MarkViewDirty);
        // A toast that comes builds everything, as the change it reports may be the chrome's; one
        // that goes builds the view, where the toast was and the chrome is not.
        _toasts = new ToastHost(() => { if (_toasts!.IsShowing) MarkDirty(); else MarkViewDirty(); });
        // The two file-list widths: the lists are built at them, and a drag's moves give the
        // list on screen the width and lay out again (FileListSplitMoved); the release, which
        // remembers the width, builds the view.
        _commitSplit = new PaneSplitter(() => FileListSplitMoved(_commitSplit, _fileScrollRef.Current),
            Persist, MinFileListWidth, MaxFileListWidth, settings.CommitFileListWidth);
        _changesSplit = new PaneSplitter(() => FileListSplitMoved(_changesSplit, _changesColumnRef.Current),
            Persist, MinFileListWidth, MaxFileListWidth, settings.ChangesFileListWidth);
        _diffFind = NewFindBar("Find in diff…", () => _diffBodyRef.Current, RevealDiffHit, DiffFindMoved);
        _diffFind.Selection = DiffFindSelection;
        _filesFind = NewFindBar("Find in file…", () => _fileBodyRef.Current, RevealFilesHit, FilesFindMoved);
        _filesFind.Selection = FilesFindSelection;
        // Blame replaces the file's text with a gutter view the search cannot bind to, and its
        // reveal would scroll a body no longer on screen: Ctrl+F comes back to the source.
        _filesFind.Opening = () => _filesBlame = false;
        // Every change to which folders are open comes through here: the kept rows go with it.
        // A folder opened or closed is the view's alone, as in the Changes lists' trees.
        _filesTree = new TreeView<string>(() => { _filesExpandGen++; MarkViewDirty(); });
        // As the Files tree: every change to which folders are open comes through here, and the
        // kept rows go with it.
        _commitFilesTree = NewChangeTree(() => { _commitTreeGen++; MarkViewDirty(); });
        _diffWrap = _settings.DiffWrap;
        _diffSplit = _settings.DiffSplit;
        _commitMsgExpanded = _settings.CommitMessageExpanded;
        _refTreeView = _settings.RefTreeView;

        _activeWorkspaceId = _settings.ActiveWorkspaceId ?? _settings.Workspaces.FirstOrDefault()?.Id ?? "";
        _activeRepoPath = _settings.ActiveRepoPath ?? ActiveWorkspace?.RepoPaths.FirstOrDefault() ?? "";

        View = JunctionView.History;
        // Startup opens on History; warm the other tabs behind it.
        RequestPreload(_activeRepoPath, full: true);

        // The user's zoom goes on before the first layout, so the window opens at the size
        // they left it at rather than snapping a frame later.
        _window.UserScale = _settings.Appearance.UiScale;
        _compactChrome = ContentWidth < CompactChromeContentWidth;
        _hideDiff = ContentWidth < HideDiffContentWidth;
        _compactTables = ContentWidth < CompactTableContentWidth;
        _narrowTables = ContentWidth < NarrowTableContentWidth;
        Ui.DisplayScale = _window.DisplayScale;
        _resizeLayoutWidth = _window.LayoutWidth;
        _window.Resized += OnWindowResize;
        _app.SessionEnding += OnSessionEnding;
        _window.InputActivity += NoteInput;   // an idle collection waits for the input to stop

        // Global keys land on the host when nothing is focused (see App.cs for
        // the same rationale). Materialise the host so the handler is wired.
        Mount().OnPassive<KeyDownEvent>(OnRootKeyDown);

        RestartAutoFetch();
        RestartGitLabRefresh();
    }

    // Toggle compact chrome as the window crosses the breakpoint. Only rerender on
    // an actual crossing so ordinary resizes above/below the threshold don't churn
    // the build every frame of a drag.
    private void OnWindowResize()
    {
        // Dragging to a monitor with different scaling arrives as a resize. The rasters
        // cached for the old scale are retired here, so a rebuild has to follow
        // unconditionally: without it the tree keeps holding retired sources and every
        // icon disappears until something else happens to rebuild — which is why the
        // icons only came back on crossing the responsive breakpoint.
        float scale = _window.DisplayScale;
        bool scaleChanged = MathF.Abs(Ui.DisplayScale - scale) >= 0.001f;
        Ui.DisplayScale = scale;
        bool widthMoved = _window.LayoutWidth != _resizeLayoutWidth;
        _resizeLayoutWidth = _window.LayoutWidth;
        // The chrome only for what it shows (a breakpoint, the scale). A wrapped diff's rows only
        // when the width moved, since a height alone leaves every row as tall as it was, and with
        // no build: they are measured at the width this frame lays the diff out at and fitted in
        // place (plan 17 round 16: the view was built for them, 156–164 KB a step).
        bool chrome = RecomputeResponsive() || scaleChanged;
        bool rows = !chrome && widthMoved && DiffWrapNeedsRemeasure();
        // A build reads the width of the frame before: it is handed the width this frame lays the
        // diff out at.
        if (chrome) { LeadWrappedDiffWidth(); Rerender(); }
        else if (rows) LeadWrappedDiffRows();
        // The diff takes the width the window gained or lost, which the pan takes now, for the
        // frame about to be laid out: a build reads the width of the frame before. The pan reads
        // the width again after the layout.
        LeadDiffWidth();
        FollowDiffWidthAfterFrame();
    }

    // The window's layout width at the last resize: a resize that leaves it alone measures no
    // wrapped diff's rows.
    private float _resizeLayoutWidth;

    /// <summary>
    /// Whether a wrapped diff is on screen, and so a resize that moves the width has to measure its
    /// rows again (<see cref="LeadWrappedDiffRows()"/>, with no build; a build that crosses a
    /// breakpoint is handed the width by <see cref="LeadWrappedDiffWidth"/>).
    ///
    /// <para>Every other row in this app is a fixed height, which is why an ordinary resize
    /// deliberately does not rebuild: layout alone repositions everything. A wrapped row is
    /// the exception — its height <i>is</i> a function of the width, measured at the code width
    /// and handed to the virtual list as a per-row number. Resize without measuring again and
    /// the list lays out at the new width using heights measured at the old one, so every line
    /// that now takes an extra visual line overflows onto the row beneath it.</para>
    ///
    /// <para>A review's cards are measured the same way, at the card's text width, wrapped or
    /// not (<see cref="ReviewRowsActive"/>, the Commit view only). Until plan 17 round 15 a
    /// resize with the cards on and wrap off never measured them again: each card kept the
    /// height of the width it was first measured at and laid its text out at the new one,
    /// clipped or with a gap under it, until something else built the view.</para>
    /// </summary>
    private bool DiffWrapNeedsRemeasure() =>
        (_diffWrap || ReviewRowsActive) && (_diffFull || View is JunctionView.Commit or JunctionView.Changes);

    // Recompute the responsive flags from the current content width; returns true
    // if any flipped. Called on resize and when the sidebar collapses/expands
    // (which changes the content width available to the toolbar and views).
    private bool RecomputeResponsive()
    {
        float content = ContentWidth;
        bool compact = content < CompactChromeContentWidth;
        bool hideDiff = content < HideDiffContentWidth;
        bool compactTables = content < CompactTableContentWidth;
        bool narrowTables = content < NarrowTableContentWidth;
        if (compact == _compactChrome && hideDiff == _hideDiff
            && compactTables == _compactTables && narrowTables == _narrowTables) return false;
        _compactChrome = compact;
        _hideDiff = hideDiff;
        _compactTables = compactTables;
        _narrowTables = narrowTables;
        return true;
    }

    // ── Model access ─────────────────────────────────────────────────────

    private WorkspaceData? ActiveWorkspace =>
        _settings.Workspaces.FirstOrDefault(w => w.Id == _activeWorkspaceId)
        ?? _settings.Workspaces.FirstOrDefault();

    private IReadOnlyList<string> ActiveWorkspaceRepos =>
        ActiveWorkspace?.RepoPaths ?? [];

    private bool HasActiveRepo => !string.IsNullOrEmpty(_activeRepoPath);
    /// <summary>The repository on screen, for tests that act across a workspace.</summary>
    internal string ActiveRepositoryPath => _activeRepoPath;

    // RepoFor is called from background load threads (LoadHistory/LoadChanges/…)
    // as well as the UI thread, so the cache dictionary must be guarded — a plain
    // Dictionary corrupts (and throws) under concurrent structural writes, which
    // AsyncLoader would then cache as a permanently-empty "loaded" result.
    private readonly object _reposLock = new();

    private GitRepository RepoFor(string path)
    {
        lock (_reposLock)
        {
            if (!_repos.TryGetValue(path, out var repo))
            {
                repo = new GitRepository(path);
                _repos[path] = repo;
            }
            return repo;
        }
    }

    private GitRepository? ActiveRepo => HasActiveRepo ? RepoFor(_activeRepoPath) : null;

    private RepoSummary SummaryFor(string path)
    {
        var loader = _summaryLoaders.For(path);
        // The load is asked for only when its key moved. A build asks for a summary in up to
        // two dozen places, and asking made the key, the two callbacks and what they capture
        // every time, to be told the key was the one it had (see LoadSummaryAt). The
        // generations are read apart from DataGen: Reload starts this load itself.
        int gen = _dataGen.GetValueOrDefault(path);
        var asked = _summaryAskedAt.GetValue(loader, static _ => new StrongBox<int>(int.MinValue));
        if (asked.Value != gen)
        {
            asked.Value = gen;
            LoadSummaryAt(path, loader, gen);
        }
        return loader.Value;
    }

    /// <summary>The data generation each summary loader was last asked to load at. Weak, so a
    /// loader the keyed set evicts takes its entry along; a slot made anew is asked again.</summary>
    private readonly ConditionalWeakTable<AsyncLoader<RepoSummary>, StrongBox<int>> _summaryAskedAt = new();

    /// <summary>How many times <see cref="SummaryFor"/> asked a loader for a summary, for tests.</summary>
    internal int SummaryLoadsAsked { get; private set; }

    private void LoadSummaryAt(string path, AsyncLoader<RepoSummary> loader, int gen)
    {
        SummaryLoadsAsked++;
        // A reload that finds the repository as it was hands back the summary on screen: a new
        // one with equal content would still notify every reader, since a record struct
        // compares its branch and remote lists by reference (and BranchesFor's sort is
        // memoized on that reference too).
        var shown = loader.Value;
        // The branch, the branches, the version and the remotes on screen were read at a refs
        // generation; while it stands, a reload reads only the status (see RefsGen). The list is
        // the check that the value on screen is the one read then, not a slot made anew.
        int refsGen = _refsGen.GetValueOrDefault(path);
        RepoSummary? refs = _summaryRefsRead.TryGetValue(path, out var read) && read.Gen == refsGen
            && ReferenceEquals(read.Branches, shown.Branches) ? shown : null;
        var status = SharedStatusAt(path, gen);
        loader.Load($"{path}#{gen}",
            () => LoadSummary(path, refs, status) is var loaded && loaded.SameAs(shown) ? shown : loaded,
            onLoaded: landed => _summaryRefsRead[path] = (refsGen, landed.Branches));
    }

    /// <summary>The refs generation each repository's summary on screen was read at, and its
    /// branch list (see SummaryFor).</summary>
    private readonly Dictionary<string, (int Gen, IReadOnlyList<GitBranch> Branches)> _summaryRefsRead = new(PathComparer);

    // ── Per-repo caching + change detection ──────────────────────────────

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private int DataGen(string path)
    {
        if (!_preloading) _viewKeysData.Add(path);
        return _dataGen.GetValueOrDefault(path);
    }

    /// <summary>The generation of what a repo's HEAD, refs and config say — the log, the
    /// branches, the tags, the remotes, a commit's files. Moves with <see cref="DataGen"/>,
    /// except on a watcher event that changed only the working tree or the index (an editor's
    /// save, a build's output), which cannot change any of them: the loaders keyed on it then
    /// keep what they have, rather than run git a dozen times to read it again.</summary>
    private int RefsGen(string path)
    {
        if (!_preloading) _viewKeysRefs.Add(path);
        return _refsGen.GetValueOrDefault(path);
    }

    // The repositories whose data generation, and whose refs generation, a load of the view on
    // screen was keyed on since its last build began: a watcher event that moves neither builds
    // no view (see Reload). The summary and the worktrees read theirs apart, since Reload starts
    // those loads itself and the parts hear them land; so does the preload, which warms views
    // that are not on screen. The Changes view's own loads are noted apart too
    // (_viewKeysChanges): Reload starts them as well, and the view hears its working tree land.
    private readonly HashSet<string> _viewKeysData = new(PathComparer);
    private readonly HashSet<string> _viewKeysRefs = new(PathComparer);
    private readonly HashSet<string> _viewKeysChanges = new(PathComparer);
    private bool _preloading;

    /// <summary><see cref="DataGen"/> for the Changes view's own loads, its working tree and the
    /// colours of the diff it shows, which <see cref="Reload"/> can start itself: noted apart.</summary>
    private int ChangesGen(string path)
    {
        if (!_preloading) _viewKeysChanges.Add(path);
        return _dataGen.GetValueOrDefault(path);
    }

    /// <summary>
    /// One <c>git status</c> a data generation, for the two loads that read it while the Changes
    /// view shows the repository: the summary (the dirty count) and the Changes view's working tree.
    /// Each ran its own, and with <c>-uall</c> git walks the whole working tree for one: a save over
    /// Changes walked it twice (plan 17 round 15). Made when such a repository's generation moves
    /// (<see cref="ShareStatus"/>), before either load is asked for; whichever runs first runs git,
    /// the other has its answer, and the Changes load, the one it is made for, lets it go once it
    /// has read it. A load asked for at another generation runs its own.
    /// </summary>
    private sealed class SharedStatus(GitRepository repo, int gen)
    {
        // The print first: the index the status reads is at least as new as it.
        private readonly Lazy<(ulong? Print, GitResult Result)> _read = new(() => (repo.IndexPrint(), repo.RunStatus()));

        public int Gen { get; } = gen;

        /// <summary>The status, run on the first read; off the UI thread only.</summary>
        public GitResult Result => _read.Value.Result;

        /// <summary>What the index held as the status began (<see cref="GitRepository.IndexPrint"/>):
        /// the Changes load uses the status only when its own read begins on the same index.</summary>
        public ulong? Print => _read.Value.Print;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SharedStatus> _sharedStatus = new(PathComparer);

    /// <summary>The data generation of <paramref name="path"/> moved: its two status readers share
    /// one when the Changes view's loads key on it (see <see cref="SharedStatus"/>).</summary>
    private void ShareStatus(string path)
    {
        if (_viewKeysChanges.Contains(path))
            _sharedStatus[path] = new SharedStatus(RepoFor(path), _dataGen.GetValueOrDefault(path));
        else
            _sharedStatus.TryRemove(path, out _);
    }

    private SharedStatus? SharedStatusAt(string path, int gen) =>
        _sharedStatus.TryGetValue(path, out var shared) && shared.Gen == gen ? shared : null;

    /// <summary>Invalidate a repo's cached data (views + summary) so it reloads
    /// on next display. Called by our own git actions and by the change watcher.</summary>
    private void BumpDataGen(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        Invalidate(path);
        // A change of the user's or the watcher's making: the retry budget starts over.
        _loadRetries.Remove(path);
    }

    private void Invalidate(string path)
    {
        _dataGen[path] = _dataGen.GetValueOrDefault(path) + 1;
        _refsGen[path] = _refsGen.GetValueOrDefault(path) + 1;
        ShareStatus(path);
    }

    // ── Refused loads ────────────────────────────────────────────────────
    //
    // The queries behind the History, Changes, Commit and Files views throw
    // GitCommandException when git refuses them, and a loader keeps its previous value
    // when the producer throws — so a refused query leaves the view as it was. It used
    // to land as an empty answer instead, and the selection callbacks read "no rows" as
    // "nothing to select": the next load then opened on its first row, which is how a
    // commit or a file stopped being selected while nobody was at the keyboard. Git does
    // refuse these in ordinary use — `git diff` dies with "cannot hash" on a file whose
    // writer still holds it open, which is exactly when the working-tree watcher asks.
    //
    // Keeping the old value is half of it. The watcher event that raced the writer may
    // have been the last one, so a refused load asks again shortly, a bounded number of
    // times per change; the writer finishing usually gets there first.

    private readonly Dictionary<string, int> _loadRetries = new(PathComparer);
    private readonly HashSet<string> _retryPending = new(PathComparer);
    private const int MaxLoadRetries = 3;

    /// <summary>Runs a view's load off the UI thread. A refused query schedules a retry
    /// and still throws, so the loader keeps what it had. A slow load, and every failed one,
    /// goes to <see cref="JunctionLog"/> under <paramref name="view"/>, the method that asked:
    /// the loader drops a failure without a word, and its retries wait seconds.</summary>
    private T LoadOrRetry<T>(string path, Func<T> load, [CallerMemberName] string view = "")
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var value = load();
            if (JunctionLog.Slow(started, out var ms)) JunctionLog.Write($"load {view} [{path}] {ms} ms");
            return value;
        }
        catch (GitCommandException ex)
        {
            JunctionLog.Write($"load {view} [{path}] refused after {JunctionLog.Ms(started)} ms, retrying: {ex.Message}");
            _app.Post(() => ScheduleLoadRetry(path));
            throw;
        }
        catch (Exception ex)
        {
            JunctionLog.Write($"load {view} [{path}] failed after {JunctionLog.Ms(started)} ms: {ex}");
            throw;
        }
    }

    private void ScheduleLoadRetry(string path)
    {
        // Several loaders share a generation; one retry covers them all.
        var attempt = _loadRetries.GetValueOrDefault(path);
        if (attempt >= MaxLoadRetries || !_retryPending.Add(path)) return;
        _loadRetries[path] = attempt + 1;
        _ = RetryLoadAfter(path, TimeSpan.FromMilliseconds(500 * Math.Pow(3, attempt)));   // 0.5 s, 1.5 s, 4.5 s
    }

    private async Task RetryLoadAfter(string path, TimeSpan delay)
    {
        await Task.Delay(delay);
        if (!_retryPending.Remove(path)) return;   // disposed meanwhile
        if (!HoldReload(path, HeldReload.Retry)) RetryLoads(path);
    }

    private void RetryLoads(string path)
    {
        Invalidate(path);
        // Rerender, not MarkDirty — the same reason as OnExternalChange.
        Rerender();
    }


    // The active repo's loaders. Each repo has its own, so its last-loaded value
    // survives while another repo is on screen — switching back is a cache hit.
    private AsyncLoader<HistoryData> _history => _historyLoaders.For(_activeRepoPath);
    private AsyncLoader<Dictionary<string, (int Added, int Deleted)>> _historyStats =>
        _historyStatLoaders.For(_activeRepoPath);
    private AsyncLoader<ChangesData> _changes => _changesLoaders.For(_activeRepoPath);
    private AsyncLoader<TagsData> _tags => _tagsLoaders.For(_activeRepoPath);

    // ── Preloading ───────────────────────────────────────────────────────
    //
    // A view only ever asked for its data when it was the one building, so the tab
    // you were NOT on was cold after every repository switch: land on Branches,
    // switch repos, click History, wait a second. The loaders are per repository and
    // keyed on the data generation already, so warming them early costs nothing on
    // the next tab switch — it is the same Load call, made sooner.
    //
    // The request is queued rather than issued on the spot: it runs at the end of
    // the next Build, after the visible view has scheduled its own load, so the one
    // the user is looking at is first in the thread pool's queue.

    /// <summary>The repository whose views the next Build should warm, and whether the
    /// expensive ones (the numstat pass, the working-tree diffs) are included.</summary>
    private (string Path, bool Full)? _preload;

    private void RequestPreload(string path, bool full)
    {
        if (string.IsNullOrEmpty(path)) return;
        // A full request outranks a cheap one already waiting for the same repo.
        if (_preload is { } p && PathEquals(p.Path, path) && p.Full) return;
        _preload = (path, full);
    }

    /// <summary>Warms the given repository's views. Branches comes free with the summary
    /// the sidebar keeps warm; History's list, Tags and (when <paramref name="full"/>) the
    /// stats and Changes are the loads that used to wait for their tab.</summary>
    private void PreloadViews(string path, bool full)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.Directory.Exists(path)) return;
        _ = SummaryFor(path);
        EnsureHistoryLoaded(path, stats: full);
        EnsureTagsLoaded(path);
        if (full) EnsureChangesLoaded(path);
    }

    private void RunPendingPreload()
    {
        if (_preload is not { } p) return;
        _preload = null;
        // Warming a view is not showing it: its keys say nothing of what is on screen.
        _preloading = true;
        try { PreloadViews(p.Path, p.Full); }
        finally { _preloading = false; }
    }

    /// <summary>Reconcile the watcher set with the repos in the active workspace
    /// (plus the active repo). Cheap to call every Build — it only diffs the sets.</summary>
    private void EnsureWatchers()
    {
        var desired = new HashSet<string>(ActiveWorkspaceRepos, PathComparer);
        if (HasActiveRepo) desired.Add(_activeRepoPath);

        foreach (var path in _watchers.Keys.ToList())
            if (!desired.Contains(path)) { _watchers[path].Dispose(); _watchers.Remove(path); }

        foreach (var path in desired)
        {
            if (_watchers.ContainsKey(path)) continue;
            try
            {
                _watchers[path] = new GitWatcher(path, refs =>
                {
                    if (refs) OnExternalChange(path);
                    else OnWorkingTreeChange(path);
                }, post: _app.Post);
            }
            catch { /* not a plain git dir (missing/submodule/worktree) — skip watching it */ }
        }
    }

    /// <summary>A watched repo changed on disk (another git client committed,
    /// pushed, switched branch, added a remote). Invalidate its cache; if it's the
    /// one on screen, the rebuild reloads it. Runs on the UI thread (GitWatcher
    /// marshals the callback).</summary>
    private void OnExternalChange(string path)
    {
        if (HoldReload(path, HeldReload.Refs)) return;   // runs when the reload under way ends
        BumpDataGen(path);
        Reload(path, refs: true);
    }

    /// <summary>Only the working tree or the index of a watched repo changed (an editor
    /// saved a file, a build wrote its output, something was staged): what reads them
    /// reloads — the status and the dirty count, the Changes view, the worktrees — and what
    /// HEAD, the refs and the config say stays (see <see cref="RefsGen"/>). Such an event ran
    /// fourteen git commands on History, twelve of them for a log, a commit's files, the
    /// branches, the tags and the remotes that it cannot have changed.</summary>
    private void OnWorkingTreeChange(string path)
    {
        if (string.IsNullOrEmpty(path) || HoldReload(path, HeldReload.WorkTree)) return;
        _dataGen[path] = _dataGen.GetValueOrDefault(path) + 1;
        ShareStatus(path);
        _loadRetries.Remove(path);
        Reload(path, refs: false);
    }

    private void Reload(string path, bool refs)
    {
        // Re-warm the cheap views of the repo on screen. Not the full set: the working
        // tree watcher fires on every editor save, and the numstat pass and the
        // working-tree diffs are the expensive loads — those wait for their tab.
        if (PathEquals(path, _activeRepoPath)) RequestPreload(path, full: false);
        // The chrome reads two of this repo's loaders, its summary and its worktrees, and
        // nothing else the watcher changes. Both are the same objects from one generation to
        // the next (one per repository), so the parts already hear them: starting their loads
        // here is all a chrome build would have done, and a part builds again only when a
        // value it shows lands changed (SummaryFor and WorktreesFor hand back the one on
        // screen when a reload finds the same). An editor's save used to build the title bar,
        // the sidebar and the toolbar two or three times each for nothing.
        _ = SummaryFor(path);
        _ = WorktreesFor(path);
        // The view builds again only for a load of its own that the event re-keys. Another
        // repository's event re-keys none (the overview reads only summaries, which land on
        // their own), and an event in the working tree re-keys only what reads it — Changes,
        // a working-tree diff, the submodules, the reflog — not History, Branches or Tags:
        // their build found what it had, and the sidebar's dirty count is a part's.
        if (ViewKeysOn(path, refs))
        {
            // RerenderView, not MarkViewDirty: the view's own loaders are re-keyed by the
            // generation, and a tracked rebuild is what subscribes to the new ones (see RefreshAll).
            RerenderView();
            return;
        }
        // The Changes view, when its own loads are all the event re-keys: they start here, and
        // the view builds when its working tree lands (its build read that loader), not now as
        // well. Built now, it patched the 30 elements it keeps with what they already showed and
        // drew the window again, the same pixels, a quarter of a second before the frame with
        // the new rows: an editor's save over Changes was two builds and two frames.
        if (_viewKeysChanges.Contains(path)) ReloadChangesView(path);
    }

    /// <summary>Starts the Changes view's own loads at the new generation, as a build of it would:
    /// the working tree, and the colours of the diff on screen. Those are asked for the diff the
    /// screen shows now, as that build asked, so a save's colours are on their way while git
    /// still runs: left to the build that shows the new rows, the rows drew uncoloured and the
    /// colours a frame later. Not as the screen's, since the screen is not waiting for them yet
    /// (a tokenize that landed before the rows would build the view for the diff it shows). A few
    /// lines wider than that diff (<see cref="SaveAskMargin"/>): the rows that land are the diff after
    /// the save, and a save that adds lines inside a hunk shows lines the diff before it did not.</summary>
    private void ReloadChangesView(string path)
    {
        EnsureChangesLoaded(path);
        if (!PathEquals(path, _activeRepoPath) || View != JunctionView.Changes) return;
        var data = ChangesView;
        if ((_hideDiff && !data.InSequencer) || _changeSelPath == null || _changeSelConflicted) return;
        if (ChangesDiffFor(data, _changeSelStaged, _changeSelPath, ask: false) is { Hunks.Count: > 0 } diff)
            _ = HighlightFor(diff, _changeSelStaged ? ExternalDiffMode.Staged : ExternalDiffMode.Unstaged, null,
                margin: SaveAskMargin);
    }

    /// <summary>Whether an event in <paramref name="path"/> re-keys a load of the view on
    /// screen: its last build read the repository's data generation, or the event moved a
    /// ref and the view reads the refs (the active repository's view always does: the
    /// preload Reload asks for runs at that build), or the issue-tracker file it shows
    /// changed.</summary>
    private bool ViewKeysOn(string path, bool refs) =>
        _viewKeysData.Contains(path)
        || (refs && (PathEquals(path, _activeRepoPath) || _viewKeysRefs.Contains(path)))
        || IssueRulesFileMoved(path);

    // Runs off the UI thread — no UI / reactive access. With <paramref name="refs"/>, a summary
    // whose HEAD, refs and config have not moved since it was read: only the status is read again.
    // With <paramref name="shared"/>, the status the Changes view's load of this generation reads.
    private RepoSummary LoadSummary(string path, RepoSummary? refs = null, SharedStatus? shared = null)
    {
        var repo = RepoFor(path);
        // One status, read twice: the dirty count and — when git is half way through a
        // sequencer operation — how many of those entries are unmerged. Counting conflicts
        // only inside an operation matches what the Changes view lists (LoadChanges). The
        // operation is four File.Exists calls, read every time: a cherry-pick or a revert
        // stopping writes no file the watcher reports as a ref moving.
        var status = GitRepository.ParseStatus(shared?.Result ?? repo.RunStatus());
        var op = repo.GetSequencerOp();
        var conflicts = op == SequencerOp.None
            ? 0
            : status.Count(f => f.Kind == FileChangeKind.Conflicted);
        if (refs is { } known)
            return known with { Dirty = status.Count, Op = op, Conflicts = conflicts };

        var branch = repo.GetCurrentBranch();
        var branches = repo.GetBranches();
        var info = branches.FirstOrDefault(b => b.IsCurrent || b.Name == branch);
        var version = repo.GetDescribeVersion();
        var remotes = repo.GetRemotesDetailed();
        return new RepoSummary(branch, info?.AheadCount ?? 0, info?.BehindCount ?? 0, status.Count, version)
            { Branches = branches, Remotes = remotes, Op = op, Conflicts = conflicts };
    }

    private HashSet<string> IncludeSet(string path)
    {
        if (!_includeBranches.TryGetValue(path, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            _includeBranches[path] = set;
        }
        return set;
    }

    /// <summary>Repositories most often opened with the active repo, derived
    /// from shared workspace membership (a real, deterministic co-usage signal).
    /// Excludes the active repo and repos already visible in the current
    /// workspace.</summary>
    private List<string> CoUsageSuggestions()
    {
        if (!HasActiveRepo) return [];
        var inWorkspace = new HashSet<string>(ActiveWorkspaceRepos, StringComparer.OrdinalIgnoreCase);

        var scores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var ws in _settings.Workspaces)
        {
            if (!ws.RepoPaths.Contains(_activeRepoPath)) continue;
            foreach (var p in ws.RepoPaths)
            {
                if (PathEquals(p, _activeRepoPath) || inWorkspace.Contains(p)) continue;
                scores[p] = scores.GetValueOrDefault(p) + 1;
            }
        }
        return scores.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(3).ToList();
    }

    private static bool PathEquals(string a, string b) =>
        string.Equals(a, b,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // ── Build ────────────────────────────────────────────────────────────

    /// <summary>Whole-window builds so far, for tests: each one makes every view element again,
    /// so a stray one (a background result nothing on screen reads) is a cost worth pinning.</summary>
    internal int Builds { get; private set; }

    /// <summary>Keep the OS window title on the repository in front of you. Junction draws
    /// its own chrome, so this is not the caption — it is what the task bar and Alt+Tab show,
    /// and two Junction windows over two repos are otherwise indistinguishable there.</summary>
    private void SyncWindowTitle()
    {
        var repo = HasActiveRepo ? System.IO.Path.GetFileName(
            _activeRepoPath.TrimEnd(System.IO.Path.DirectorySeparatorChar,
                                    System.IO.Path.AltDirectorySeparatorChar)) : null;
        // A no-op when unchanged, here and in SDL, so once a build needs no invalidation path.
        _window.Title = string.IsNullOrEmpty(repo) ? "Junction" : $"{repo} — Junction";
    }

    public override Element Build()
    {
        SyncWindowTitle();
        ResetSpinners();   // asked for again by any Spinner() built below
        _issueRulesLooked = false;   // the rules file is looked at again, once (see IssueRules)
        _highlightShown = null;   // set again by the diff pane built below (see HighlightForCurrent)
        _changesColumnRef.Current = null;   // set again by a Changes column built below at the split
                                            // (held, it kept the Changes view behind the next one)
        _viewKeysData.Clear();   // noted again by the loads the view below keys (see Reload)
        _viewKeysRefs.Clear();
        _viewKeysChanges.Clear();
        Builds++;

        // Track the revision signal so a Rerender() re-runs Build through the
        // Effect (re-subscribing to the active repo's loaders — see _revision).
        _ = _revision.Value;

        // Keep a filesystem watcher on every repo in the workspace so external
        // git activity (commits, pushes, staging, edits) invalidates the right
        // cache. Cheap: only diffs the desired vs. current watcher set.
        EnsureWatchers();

        // Key every child. The overlays below are added conditionally, so without
        // keys they reconcile by position — when one overlay disappears while another
        // appears at the same index, the framework would patch one subtree onto the
        // other, bleeding retained state (focus, caret, scroll) across kinds. Distinct
        // keys make each overlay reconcile only against its own kind. The title bar is a
        // part of its own (see JunctionApp.Chrome.cs), keyed by its host.
        var titleBar = TitleBarPart.Mount().FlexShrink(0);
        var body = BuildBody(); body.Key = "body";
        var root = Flex.Column(gap: 0)
            .FlexGrow(1)
            .Background(Nocturne.Bg)
            .TextColor(Nocturne.Text)
            .FontSize(13f)
            .Children(titleBar, body);

        // A scrollbar drag ends wherever the button comes up, which is routinely off the
        // thumb, so the move and release are heard at the root rather than on the track.
        _diffPan.AttachDrag(root);
        _commitSplit.AttachDrag(root);
        _changesSplit.AttachDrag(root);

        void Overlay(string key, Element el) { el.Key = key; root.AddChild(el); }

        if (_diffFull) Overlay("fullscreen-diff", BuildFullscreenDiff());
        if (_toasts.Build() is { } toast) Overlay("toast", toast);
        if (_worktreesOpen) Overlay("worktrees", BuildWorktreesPanel());
        if (_reflogOpen) Overlay("reflog", BuildReflogPanel());
        if (_submodulesOpen) Overlay("submodules", BuildSubmodulesPanel());
        if (_remotesOpen) Overlay("remotes", BuildRemotesPanel());
        if (_mrPanelOpen) Overlay("merge-requests", BuildMergeRequestsPanel());
        if (_todosOpen) Overlay("todos", BuildTodosPanel());
        if (_optionsOpen) Overlay("options", BuildOptions());
        if (_dialog != null) Overlay("dialog", BuildDialog(_dialog));
        if (_createMr != null) Overlay("create-mr", BuildCreateMrDialog(_createMr));
        if (_rebase != null) Overlay("rebase", BuildRebaseDialog(_rebase));
        if (_popover != null) Overlay("popover", BuildPopover(_popover));
        if (_modal != null) Overlay("modal", BuildModal(_modal));

        // A caret move, a comment's edit or a colours landing that no review list read in this
        // build (another view on screen) says nothing about the build after it, which weaves as
        // any other would.
        _reviewCaretMove = false;
        _reviewDraftEdited = null;
        _reviewColoursLanded = false;

        // Last, so the visible view's own load was scheduled first (see _preload).
        RunPendingPreload();

        return root;
    }

    private Element BuildBody()
    {
        var body = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch);
        // One part per shape of the sidebar, so toggling replaces the subtree instead of
        // patching the expanded layout into the rail — the two shapes share no meaningful
        // retained state. Each part's host has a key of its own; key the main column too so
        // the two body children reconcile by key, not position.
        var sidebar = SidebarPart.Mount().FlexShrink(0);
        var main = BuildMainColumn();
        main.Key = "main-column";
        body.AddChild(sidebar);
        body.AddChild(main);
        return body;
    }

    private Element BuildMainColumn()
    {
        // Key the toolbar and the view root so the two children reconcile by key.
        // Without keys they reconcile by position, which patches one view's
        // elements onto another's when switching views, bleeding retained state
        // (focus, scroll positions) across unrelated views.
        var toolbar = ToolbarPart.Mount().FlexShrink(0);
        var col = Flex.Column(gap: 0).FlexGrow(1).Children(toolbar);

        Element view = View switch
        {
            JunctionView.History => BuildHistoryView(),
            JunctionView.Overview => BuildOverviewView(),
            JunctionView.Commit => BuildCommitView(),
            JunctionView.Changes => BuildChangesView(),
            JunctionView.Branches => BuildBranchesView(),
            JunctionView.Tags => BuildTagsView(),
            JunctionView.Files => BuildFilesView(),
            _ => BuildHistoryView(),
        };
        view.Key = "view-" + View;
        col.AddChild(view);
        return col;
    }

    protected override void OnAfterBuild()
    {
        // A lead is for the build that asked for it, which is done: from here on the diff's
        // laid-out width is the one to read. The list's layout hook fits measured rows to it
        // before the frame is drawn (OnDiffListLaidOut); the pan follows it after the frame.
        _diffWrapLead = float.NaN;
        FollowDiffWidthAfterFrame();
        ServiceReviewAfterBuild();
        ServiceBranchFromIssue();
        ServiceSpinner();


        if (_pendingHistorySearchFocus)
        {
            _pendingHistorySearchFocus = false;
            _historySearchRef.Current?.Focus();
        }

        if (_pendingMrSearchFocus)
        {
            _pendingMrSearchFocus = false;
            _mrSearchRef.Current?.Focus();
        }

        if (_pendingContentSearchFocus)
        {
            _pendingContentSearchFocus = false;
            _contentSearchRef.Current?.Focus();
        }

        if (_pendingConflictEditFocus)
        {
            _pendingConflictEditFocus = false;
            _conflictEditRef.Current?.Focus();
        }

        if (_pendingBranchSearchFocus)
        {
            _pendingBranchSearchFocus = false;
            _branchSearchRef.Current?.Focus();
        }

        if (_pendingTagSearchFocus)
        {
            _pendingTagSearchFocus = false;
            _tagSearchRef.Current?.Focus();
        }

        if (_pendingFilesSearchFocus)
        {
            _pendingFilesSearchFocus = false;
            _filesSearchRef.Current?.Focus();
        }

        if (_pendingDialogFocus)
        {
            _pendingDialogFocus = false;
            _dialogRef.Current?.Focus();
        }

        if (_pendingRewordFocus)
        {
            _pendingRewordFocus = false;
            _rbRewordRef.Current?.Focus();
        }

        if (_pendingModalFocus)
        {
            _pendingModalFocus = false;
            _modalNameRef.Current?.Focus();
        }

        // A sidebar build that made the focused row again took the focus with it: the row in the
        // cursor's place takes it back, before the view's list would (JunctionApp.SidebarKeys.cs).
        SidebarAfterBuild();

        // The view's list holds the focus while nothing else does: a reader is told what the keys
        // walk, and the Menu key and Shift+F10 open the menu of the row they are on (the window asks
        // a focused list for that row). Never from what holds it (a field, the diff, another list),
        // and never under a panel or a dialog of the app's own: the keys are theirs there, and the
        // menu would open behind them. Only the shown view's: a warm-up loads data, not lists.
        if (_window.FocusedElement is null && !AppOverlayOpen
            && ViewList() is { } list && _window.IsInTree(list))
            list.Focus();

        _diffFind.Service();
        _filesFind.Service();

        if (_pendingFilesTreeScroll)
        {
            _pendingFilesTreeScroll = false;
            // Tree rows are a fixed height, so index math needs no per-row layout.
            _filesTreeScrollRef.Current?.ScrollRangeIntoView(
                FilesCursorIndex() * FileTreeRowHeight, FileTreeRowHeight);
        }

        if (_pendingScrollToSelected)
        {
            _pendingScrollToSelected = false;
            if (View == JunctionView.History)
            {
                // Fixed row height, so index math needs no per-row layout.
                EnsureSelectedCommitVisible();
            }
            else if (View == JunctionView.Commit)
            {
                // A virtual list of rows: the cursor's row may not be an element yet, so its
                // band comes from the row heights. Now, before the layout, so this frame draws the
                // row in view: the list keeps its viewport from the frame before, which a key does
                // not change. Done only after the frame, as it was, every key that moved the cursor
                // past the list's edge drew its frame with the row outside the list and then a
                // second frame to scroll it in. After the frame again as the check, for a list that
                // got new items or a new size in this build; it finds nothing to do otherwise.
                ScrollCommitCursorIntoView();
                _window.RequestPostFrameCallback(ScrollCommitCursorIntoView);
            }
            else if (View == JunctionView.Changes)
            {
                // The same list of tagged rows, the same two calls: its band comes from the row
                // heights, now so this frame shows it, and after the frame as the check.
                ScrollChangeCaretIntoView();
                _window.RequestPostFrameCallback(ScrollChangeCaretIntoView);
            }
        }
    }

    /// <summary>The shown view's list, the one that holds the focus while nothing else does
    /// (OnAfterBuild): History's commits, the Files and Commit trees, the Changes list, the Branches
    /// and Tags tables. Null for a view with none (Overview). A ref keeps the list it last had: the
    /// caller asks <c>IsInTree</c>. A stand-in with no rows to show is not focusable, and
    /// <c>Focus()</c> leaves it.</summary>
    private Element? ViewList() => View switch
    {
        JunctionView.History => _commitListRef.Current,
        JunctionView.Files => _filesTreeScrollRef.Current,
        JunctionView.Commit => _fileScrollRef.Current,
        JunctionView.Changes => _changeScrollRef.Current,
        JunctionView.Branches => _branchScrollRef.Current,
        JunctionView.Tags => _tagScrollRef.Current,
        _ => null,
    };

    /// <summary>Whether a panel, dialog or card of the app's own is over the view (the overlays
    /// Build adds to the root, the toast aside): the keys are its own then (HandleKeyDown).</summary>
    private bool AppOverlayOpen =>
        _diffFull || _worktreesOpen || _reflogOpen || _submodulesOpen || _remotesOpen || _mrPanelOpen
        || _todosOpen || _optionsOpen || _dialog is not null || _createMr is not null || _rebase is not null
        || _popover is not null || _modal is not null;

    // ── View / selection actions ─────────────────────────────────────────

    private void SetView(JunctionView v)
    {
        if (View == v) return;
        _diffFull = false;   // switching views exits fullscreen (matches the design)
        View = v;   // reactive → rebuild
    }

    /// <summary>Force a rebuild through the reactive Effect (not the untracked
    /// MarkDirty path), so a newly-activated per-repo loader gets subscribed. The chrome
    /// is built again too; <see cref="RerenderView"/> is the selection moves' way, which
    /// leaves it as it is.</summary>
    private void Rerender()
    {
        _chromeRevision.Value++;
        _revision.Value++;
    }

    /// <summary><see cref="Rerender"/> for a change the title bar, the sidebar and the toolbar
    /// do not show — a selection or a cursor moving in the view on screen. See JunctionApp.Chrome.cs.</summary>
    private void RerenderView() => _revision.Value++;

    /// <summary>The view's list on screen, for a key that moves only what the list draws itself (its
    /// selection, the tint under it): the key sets it there and builds nothing. Null when a build
    /// has to: the list is not on screen, or nothing holds the focus, which the build's after-hook
    /// gives the list (OnAfterBuild).</summary>
    private T? LiveListForMove<T>(T? list) where T : Element =>
        list is not null && _window.IsInTree(list) && _window.FocusedElement is not null ? list : null;

    /// <summary>Automation hook for scripted perf captures (JUNCTION_BENCH in
    /// Program.cs): a view name switches tabs, "row:N" selects the Nth branch row
    /// like a click on it would, and "tree"/"flat" picks the ref presentation so a
    /// capture can compare the two without editing settings.json. Main thread only.</summary>
    internal void BenchStep(string step)
    {
        if (step.StartsWith("row:", StringComparison.Ordinal))
        {
            var rows = BranchRows();
            if (rows.Count == 0) return;
            _branchSel = Math.Clamp(int.Parse(step[4..]), 0, rows.Count - 1);
            if (rows[_branchSel] is { IsFolder: false } leaf) BranchSelectSingle(leaf.Item);
            RerenderView();
        }
        else if (step is "tree" or "flat")
        {
            SetRefTreeView(step == "tree");
        }
        else if (step.StartsWith("expand:", StringComparison.Ordinal))
        {
            // Opens every branch folder, so a capture can measure the worst case the
            // tree can reach: as many rows as the flat list, plus the folders.
            var set = RefExpandedSet(RefKindBranch);
            foreach (var root in Tree.Build(ActiveBranches, b => b.Name))
                foreach (var folder in Tree.Folders(root))
                    set[folder.Path] = step[7..] == "all";
            _refExpandGen++;   // as ToggleFolder: the table's kept rows follow the open folders
            RerenderView();
        }
        else if (Enum.TryParse<JunctionView>(step, out var v))
        {
            SetView(v);
        }
    }

    /// <summary>Collapses the commit selection to a single commit (or none).</summary>
    private void SetCommitSelection(string? hash)
    {
        _selectedCommitHash = hash;
        _selectionAnchorHash = hash;
        _selectedCommitHashes.Clear();
        if (hash != null) _selectedCommitHashes.Add(hash);
        EndBranchCompare();   // any collapse (History click, repo switch) ends a branch compare
        // Start on the commit's files and diff at the selection (once it rests), not at the
        // Commit tab. History's build asks too, but the selection can land while another tab
        // is showing — a preloaded log picking its first commit — and this covers that.
        PrefetchSelectionOnRest();
    }

    /// <summary>Clears the Branches-tab compare selection. Called when a History
    /// selection edit takes over so the two range sources never both drive the diff.</summary>
    private void EndBranchCompare()
    {
        _selectedBranches.Clear();
        _branchCompare = null;
    }

    /// <summary>True while a two-(or-more-)branch compare is selected in the Branches tab.</summary>
    private bool BranchCompareActive() => _branchCompare is not null;

    // Selection and focus are separate, like a Windows list: _selectedCommitHash
    // is the focus caret and may sit outside (or alongside an empty) selection
    // after Ctrl+arrows / Ctrl+Space / Ctrl+click toggles.
    private bool SelectionContains(string hash) => _selectedCommitHashes.Contains(hash);

    /// <summary>Base (oldest) and head (newest) of the multi-selection compare, or
    /// null when fewer than two selected commits exist in the loaded history.</summary>
    private (string BaseHash, string HeadHash)? SelectedRange()
    {
        // A merge request under review is compared between its own base and head — the
        // refs GitLab computed its diff from, so every position sent back matches.
        if (_review is { Ready: true } review)
            return (review.BaseSha, review.HeadSha);

        // A branch-tab compare resolves its two tips directly, so the diff works
        // even when a tip isn't in the loaded (filtered) history list.
        if (BranchCompareActive())
            return (_branchCompare!.Value.BaseHash, _branchCompare!.Value.HeadHash);

        if (_selectedCommitHashes.Count < 2) return null;
        string? head = null, baseHash = null;
        foreach (var c in _history.Value.Commits)   // newest-first
        {
            if (!_selectedCommitHashes.Contains(c.Hash)) continue;
            head ??= c.Hash;
            baseHash = c.Hash;
        }
        return head != null && baseHash != null && head != baseHash ? (baseHash, head) : null;
    }

    private void SelectRepo(string path)
    {
        if (PathEquals(path, _activeRepoPath)) return;
        _activeRepoPath = path;
        _review = null;             // a review belongs to the repository it was opened in
        SetCommitSelection(null);   // reset selection; History reloads and picks first
        _settings.ActiveRepoPath = path;
        Persist();
        RequestPreload(path, full: true);
        // Hosted data is per repository too, and reloads on a switch only when it has
        // gone quiet for a while — flipping between two repos is not a poll.
        RefreshHostedIfStale(path, RefreshOnSwitchAfter);
        Rerender();
    }

    private void SelectWorkspace(string id)
    {
        var ws = _settings.Workspaces.FirstOrDefault(w => w.Id == id);
        if (ws == null || id == _activeWorkspaceId) return;
        _activeWorkspaceId = id;
        _settings.ActiveWorkspaceId = id;
        // If the active repo isn't in the new workspace, switch to its first.
        if (!ws.RepoPaths.Any(p => PathEquals(p, _activeRepoPath)))
        {
            _activeRepoPath = ws.RepoPaths.FirstOrDefault() ?? "";
            SetCommitSelection(null);
            _settings.ActiveRepoPath = _activeRepoPath;
            RequestPreload(_activeRepoPath, full: true);
        }
        Persist();
        Rerender();
    }

    // ── Keyboard navigation across repos / workspaces ────────────────────

    /// <summary>Step the active repo within the current workspace's ordered list.
    /// With no active repo, lands on the first (delta &gt; 0) or last entry.</summary>
    private void NavigateRepo(int delta)
    {
        // SidebarRepos, not the workspace's raw list: a repository's linked worktrees are
        // nested under it in the sidebar, and stepping through a list that included them
        // would stop on rows the eye reads as belonging to the row above. Standing on a
        // worktree, the step starts from the repository it hangs under.
        var repos = SidebarRepos;
        if (repos.Count == 0) return;
        var idx = IndexOfPath(repos, _activeRepoPath);
        if (idx < 0) idx = IndexOfPath(repos, SidebarRepoOf(_activeRepoPath));
        var next = idx < 0
            ? (delta > 0 ? 0 : repos.Count - 1)
            : Math.Clamp(idx + delta, 0, repos.Count - 1);
        SelectRepo(repos[next]);
    }

    private void SelectRepoByIndex(int index)
    {
        var repos = SidebarRepos;
        if (index < 0 || index >= repos.Count) return;
        SelectRepo(repos[index]);
    }

    /// <summary>The sidebar entry a path sits under — itself when it is one, otherwise the
    /// repository whose worktree it is. Empty when nothing in the sidebar claims it.</summary>
    private string SidebarRepoOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        foreach (var group in SidebarRepoGroups())
            if (PathEquals(group.Path, path) || group.Worktrees.Any(w => PathEquals(w.Path, path)))
                return group.Path;
        return "";
    }

    private void SelectWorkspaceByIndex(int index)
    {
        var list = _settings.Workspaces;
        if (index < 0 || index >= list.Count) return;
        SelectWorkspace(list[index].Id);
    }

    private static int IndexOfPath(IReadOnlyList<string> paths, string target)
    {
        if (string.IsNullOrEmpty(target)) return -1;
        for (var i = 0; i < paths.Count; i++)
            if (PathEquals(paths[i], target)) return i;
        return -1;
    }

    private void ToggleSidebar()
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        // Collapsing/expanding changes the content width, which may cross a
        // responsive breakpoint (e.g. reveal the full toolbar); recompute first.
        RecomputeResponsive();
        MarkDirty();
    }

    private void RefreshAll()
    {
        InvalidateActiveRepo();
        // Rerender (reactive) rather than MarkDirty: some callers (repo/workspace
        // mutations) have just changed the active repo, so the rebuild must
        // re-subscribe the Effect to the newly-active repo's loaders.
        Rerender();
    }

    /// <summary><see cref="RefreshAll"/> after a file staged or unstaged, whose result the chrome
    /// shows only through the two loaders it reads of this repository, the summary and the
    /// worktrees: the dirty count or the conflicts move at most. Their loads start here, as a build
    /// of the chrome would start them, and a part builds when what it reads lands changed (as on a
    /// watcher event, see Reload); the view builds alone. A stage built the 10 parts twice for
    /// nothing, once for the move and once for this reload.</summary>
    private void RefreshAfterStaging()
    {
        InvalidateActiveRepo();
        if (HasActiveRepo)
        {
            _ = SummaryFor(_activeRepoPath);
            _ = WorktreesFor(_activeRepoPath);
        }
        RerenderView();
    }

    /// <summary>The repository on screen reloads at its next build: what an action of the app's
    /// own changed in it.</summary>
    private void InvalidateActiveRepo()
    {
        BumpDataGen(_activeRepoPath);
        // Everything the watcher heard of this repository so far (the action's own writes, and
        // anyone else's made while it ran) was made before the loads this reload starts read it,
        // so its event 300 ms from now would read it all a second time. What it hears from here
        // on is told as before, and so with a change it told that waits for a reload to end. The
        // preload is the one that event's reload asked for.
        bool heard = DropHeldReload(_activeRepoPath);
        if (HasActiveRepo && _watchers.TryGetValue(_activeRepoPath, out var watcher)) heard |= watcher.Forget();
        if (heard) RequestPreload(_activeRepoPath, full: false);
    }

    private void Persist()
    {
        _settings.ActiveWorkspaceId = _activeWorkspaceId;
        _settings.ActiveRepoPath = _activeRepoPath;
        _settings.DiffWrap = _diffWrap;
        _settings.DiffSplit = _diffSplit;
        _settings.RefTreeView = _refTreeView;
        _settings.CommitMessageExpanded = _commitMsgExpanded;
        _settings.CommitFileListWidth = _commitSplit.Size;
        _settings.ChangesFileListWidth = _changesSplit.Size;
        JunctionSettings.Save(_settings);
    }

    // ── Toast ────────────────────────────────────────────────────────────

    /// <summary>A transient confirmation bottom-centre. With an <paramref name="action"/> it
    /// stays 4.5 s instead of 1.7 — it is asking for a decision rather than reporting one.</summary>
    private void Flash(string message, (string Label, Action Run)? action = null) =>
        _toasts.Flash(message, action: action);

    private void DismissToast() => _toasts.Dismiss();

    private void CopyToClipboard(string text)
    {
        _window.Clipboard.SetText(text);
        Flash($"Copied {text}");
    }

    // ── Keyboard ─────────────────────────────────────────────────────────

    /// <summary>The root hears every key passively and asks for the frame an ordinary handler's key
    /// gets (a handler may change something without marking it), except for a modifier key on its
    /// own (Shift, Ctrl, Alt) and its auto-repeats, which change nothing on screen: each drew a frame
    /// of the same pixels, a shortcut two frames, and a Shift held for a range about 30 a second
    /// (plan 17 round 15).</summary>
    private void OnRootKeyDown(KeyDownEvent e)
    {
        HandleKeyDown(e);
        if (!KeyChord.IsModifierKey(e.Key)) Mount().MarkPaintDirty();
    }

    private void HandleKeyDown(KeyDownEvent e)
    {
        var ctrl = KeyChord.IsPrimaryHeld(e.Modifiers);
        var alt = e.Modifiers.HasFlag(KeyModifiers.Alt);
        var typing = e.Target is TextInputElement or TextAreaElement or RichTextEditorElement;

        // The Menu key and Shift+F10 open the focused list's row menu (the window does, after this
        // handler). A panel or dialog of the app's own leaves the view's list the focus it had, and
        // the menu would open over the panel for a row behind it: the keys open nothing there.
        if (AppOverlayOpen && e.Target is { } target && ReferenceEquals(target, ViewList())
            && _window.ContextMenuKeys.Any(k => k.Matches(e)))
        {
            e.StopPropagation = true;
            return;
        }

        // The repo/workspace popover and modal are lightweight; Esc dismisses them,
        // and (for the modal) typing flows to the focused field.
        if (_popover != null)
        {
            // Closing changes nothing the chrome shows, even for a menu the toolbar opened.
            if (e.Key == KeyCode.Escape) { _popover = null; MarkViewDirty(); e.StopPropagation = true; }
            return;
        }
        if (_modal != null)
        {
            if (e.Key == KeyCode.Escape) { CloseModal(); e.StopPropagation = true; }
            return;
        }

        // The interactive-rebase modal owns the keyboard while open. Its reword
        // sub-dialog (a textarea) only reacts to Esc; everything else types.
        if (_rebase != null)
        {
            if (_rbRewordIndex != null)
            {
                if (e.Key == KeyCode.Escape) { CloseReword(); e.StopPropagation = true; }
                return;
            }
            if (HandleRebaseKey(e)) e.StopPropagation = true;
            return;
        }

        // The create-merge-request card: Esc cancels, Ctrl+Enter submits, typing flows to
        // its fields. Checked before the popover's own Esc so a picker closes first.
        if (_createMr != null && _popover == null)
        {
            if (e.Key == KeyCode.Escape) { CloseCreateMr(); e.StopPropagation = true; }
            else if (ctrl && e.Key == KeyCode.Enter) { SubmitCreateMr(); e.StopPropagation = true; }
            return;
        }

        // A modal dialog swallows every global shortcut; only Esc (cancel) acts,
        // and typing flows straight to the focused field.
        if (_dialog is { } dialog)
        {
            if (e.Key == KeyCode.Escape) { CloseDialog(); e.StopPropagation = true; }
            // A confirm-only prompt has no field to take the Enter (the field's own
            // handler is what confirms the others), so it is accepted here.
            else if (e.Key == KeyCode.Enter && dialog.Placeholder == null)
            { ConfirmDialog(); e.StopPropagation = true; }
            return;
        }

        // Options owns the keyboard while open — after the dialog, since a sign-out confirm
        // asks on top of it. Esc backs out one step: the add-host card first, then the
        // dialog. Typing flows to whichever field has focus.
        if (_optionsOpen)
        {
            if (e.Key == KeyCode.Escape) { OptionsEscape(); e.StopPropagation = true; }
            return;
        }

        // ⌘P / Ctrl+P toggles the palette from anywhere — the same key Vesper uses, so the
        // shortcut does not change meaning between the two apps. Ctrl+K, which Junction used
        // before, still works: it was the advertised key for ten releases. Every key from here
        // down is matched through Shortcuts, which is exact about modifiers: the per-view keys
        // used to switch on the bare key, so a Ctrl chord that reached them acted as the letter.
        if (Shortcuts.Pressed("palette", e))
        {
            TogglePalette();
            e.StopPropagation = true;
            return;
        }

        // Ctrl+, opens Options — the key every editor uses for its settings. There is no
        // gear in the chrome by design; this and the palette are the two ways in.
        if (Shortcuts.Pressed("options", e))
        {
            OpenOptions();
            e.StopPropagation = true;
            return;
        }

        // ⌘+ / ⌘- / ⌘0 — the zoom keys every browser and editor has, driving the same
        // interface scale the Appearance overlay offers in steps. Handled here, above the
        // typing guard, because zooming is not something to lose because a field has focus.
        // Matched as the symbols the layout types (see Shortcuts), so + zooms in on a Swedish
        // keyboard too, where it used to be read as the US minus key and zoomed out.
        int zoom = Shortcuts.Pressed("zoom.in", e) ? 1 : Shortcuts.Pressed("zoom.out", e) ? -1
            : Shortcuts.Pressed("zoom.reset", e) ? 0 : int.MinValue;
        if (zoom != int.MinValue)
        {
            NudgeUiScale(zoom);
            e.StopPropagation = true;
            return;
        }

        // F5 reloads what GitLab says now instead of waiting for the timer. Above the panels'
        // own handlers, which swallow what they do not take, so it works with the merge
        // requests or the to-do list open too — and above the typing guard: F5 types nothing.
        if (Shortcuts.Pressed("gitlab.refresh", e))
        {
            RefreshGitLabNow();
            e.StopPropagation = true;
            return;
        }

        // ⌘D / Ctrl+D opens the selected file's diff in VS Code (Commit/Changes
        // views) — the primary way to inspect a diff when the pane is hidden on
        // narrow windows, but available at any size.
        if (Shortcuts.Pressed("diff.editor", e) && View is JunctionView.Commit or JunctionView.Changes)
        {
            OpenSelectedDiffExternally();
            e.StopPropagation = true;
            return;
        }

        // ⌘O / Ctrl+O opens the selected file itself with the desktop's own handler — the
        // other half of Ctrl+D, for when the answer is "edit this" rather than "compare it".
        if (Shortcuts.Pressed("diff.open", e) && View is JunctionView.Commit or JunctionView.Changes)
        {
            OpenSelectedFile();
            e.StopPropagation = true;
            return;
        }


        // The worktrees panel is modal while open: Esc closes it, everything else
        // is swallowed (its own buttons/rows drive the actions).
        if (_worktreesOpen)
        {
            if (e.Key == KeyCode.Escape) { CloseWorktrees(); e.StopPropagation = true; }
            return;
        }

        if (_reflogOpen)
        {
            if (e.Key == KeyCode.Escape) { CloseReflog(); e.StopPropagation = true; }
            return;
        }

        if (_submodulesOpen)
        {
            if (e.Key == KeyCode.Escape) { CloseSubmodules(); e.StopPropagation = true; }
            return;
        }

        if (_remotesOpen)
        {
            if (e.Key == KeyCode.Escape) { CloseRemotes(); e.StopPropagation = true; }
            return;
        }

        // The todos list: arrows, Enter opens, d marks done, Esc closes.
        if (_todosOpen)
        {
            if (HandleTodosKey(e)) e.StopPropagation = true;
            return;
        }

        // The merge-request panel has keys of its own (list navigation, checkout, open in
        // browser); it decides what it took. Typing in its search box flows to the field.
        if (_mrPanelOpen)
        {
            if (HandleMergeRequestsKey(e, typing)) e.StopPropagation = true;
            return;
        }

        // Find-in-text, before the typing guard and before Esc leaves fullscreen: the bar's
        // own keys have to reach it while its field has the keyboard, and Esc backs out of
        // the search before it backs out of the view.
        if (ActiveFindBar() is { } findBar && findBar.HandleKey(e))
        {
            e.StopPropagation = true;
            return;
        }

        if (e.Key == KeyCode.Escape && _diffFull)
        {
            _diffFull = false;
            MarkDirty();
            e.StopPropagation = true;
            return;
        }

        // Global repo / workspace navigation. Alt = repositories, Ctrl/Cmd =
        // workspaces. Handled before the typing guard so they act like true
        // global shortcuts even while a field is focused (only modal overlays,
        // handled above, take precedence). Alt+↑/↓ steps through the repos;
        // Alt+N / Ctrl+N jump to the Nth entry (1-based). Ctrl+↑/↓ belongs to
        // the History list (focus caret) — workspaces switch via Ctrl+N only.
        if (Shortcuts.Pressed("repo", e))
        {
            if (e.Digit is { } nth) SelectRepoByIndex(nth - 1);
            else NavigateRepo(e.Key == KeyCode.Down ? 1 : -1);
            e.StopPropagation = true;
            return;
        }
        if (Shortcuts.Pressed("workspace", e) && e.Digit is { } workspace)
        {
            SelectWorkspaceByIndex(workspace - 1);
            e.StopPropagation = true;
            return;
        }

        if (typing) return;

        // How the diff is shown — unified/split, wrapped, whitespace, fullscreen — wherever
        // one is on screen: the docked pane in Commit and Changes, and the fullscreen
        // overlay. Ahead of the per-view keys below, so the diff answers for s / w / i / F11
        // whether or not its body holds the focus (the pane's own handler passes them up for
        // exactly this).
        if (HandleDiffViewKey(e)) { e.StopPropagation = true; return; }

        // m folds the commit message away. Behind the typing guard above, like f — an m
        // typed into a commit summary has to stay an m — and gated on the Commit tab
        // actually showing a message with a body, so the letter is free elsewhere.
        if (Shortcuts.Pressed("commit.message", e) && CommitMessageHasBody)
        {
            ToggleCommitMessage();
            e.StopPropagation = true;
            return;
        }

        // f opens the find bar over whatever text is on screen — the bare-letter twin of the
        // Ctrl+F handled further up, which has to run before the typing guard so it works
        // from inside a field. This one is deliberately after it: an f typed into the commit
        // message is an f. ActiveFindBar answers null where there is no text to search, so
        // the letter stays free in the views that have none.
        if (Shortcuts.Pressed("find", e) && ActiveFindBar() is { } findTarget)
        {
            findTarget.Open();
            e.StopPropagation = true;
            return;
        }

        // Backtick (the key left of 1) toggles the sidebar.
        if (Shortcuts.Pressed("sidebar", e))
        {
            ToggleSidebar();
            e.StopPropagation = true;
            return;
        }

        // Number keys switch views.
        var viewForKey = !Shortcuts.Pressed("view", e) ? null : e.Digit switch
        {
            1 => JunctionView.Overview,
            2 => JunctionView.History,
            3 => JunctionView.Commit,
            4 => JunctionView.Changes,
            5 => JunctionView.Branches,
            6 => JunctionView.Tags,
            7 => JunctionView.Files,
            _ => (JunctionView?)null,
        };
        if (viewForKey is { } v) { SetView(v); e.StopPropagation = true; return; }

        // Commit view: arrows/page/home/end move the file selection — unless the
        // diff pane is focused, which consumes those keys to scroll (StopPropagation).
        // Ctrl/Cmd+↑/↓ steps to the previous/next commit without going back to
        // History — from the Commit view (which re-renders for it) and the Files
        // view (which re-roots its tree at the new commit). The list is
        // newest-first, so Up = newer, Down = older. Same path as the ▲/▼ buttons
        // in both headers, so keyboard and mouse stay in step.
        if (Shortcuts.Pressed("commit.step", e) && View is JunctionView.Commit or JunctionView.Files)
        {
            MoveCommitSelection(e.Key == KeyCode.Up ? -1 : 1);
            e.StopPropagation = true;
            return;
        }

        // Reviewing a merge request: the arrows are the caret's, c n p e act on the threads,
        // and Esc backs out one layer at a time — ahead of the file-tree keys below.
        if (HandleReviewKey(e))
        {
            e.StopPropagation = true;
            return;
        }

        if (View == JunctionView.Commit)
        {
            if (MoveFileByKey(e))
                e.StopPropagation = true;
            return;
        }

        // Files view: arrows/page/home/end + left/right + Enter navigate the file tree.
        // Only fires when the content body isn't focused — a focused body consumes these
        // keys to scroll and stops propagation before they reach this global handler.
        if (View == JunctionView.Files)
        {
            // The same key History, Branches and Tags use to reach their search box. Here it
            // finds a file in the browsed tree; Ctrl+F still finds text inside the open one.
            if (Shortcuts.Pressed("files.search", e))
            {
                _pendingFilesSearchFocus = true;
                MarkViewDirty();
                e.StopPropagation = true;
                return;
            }
            if (HandleFilesTreeKey(e))
                e.StopPropagation = true;
            return;
        }

        if (View == JunctionView.History)
        {
            if (Shortcuts.Pressed("history.search", e))
            {
                _pendingHistorySearchFocus = true;
                MarkViewDirty();
                e.StopPropagation = true;
                return;
            }
            if (HandleHistoryNavKey(e))
                e.StopPropagation = true;
        }

        if (View == JunctionView.Tags)
        {
            if (Shortcuts.Pressed("tags.search", e))
            {
                _pendingTagSearchFocus = true;
                MarkViewDirty();
                e.StopPropagation = true;
                return;
            }
            if (HandleTagKey(e))
                e.StopPropagation = true;
        }

        if (View == JunctionView.Branches)
        {
            if (Shortcuts.Pressed("branches.search", e))
            {
                _pendingBranchSearchFocus = true;
                MarkViewDirty();
                e.StopPropagation = true;
                return;
            }
            if (HandleBranchKey(e))
                e.StopPropagation = true;
        }

        // The file list. Reached only when nothing is typing (the composer's fields sit
        // in this view) and the diff pane didn't consume the key to scroll itself.
        if (View == JunctionView.Changes)
        {
            if (HandleChangesNavKey(e))
                e.StopPropagation = true;
        }
    }

    /// <summary>Commit-list navigation shared by the global handler and the history
    /// search box (so arrows/PageUp-Down/Enter work while typing a query too).</summary>
    private bool HandleHistoryNavKey(KeyDownEvent e)
    {
        // Windows-list modifiers: Shift extends the selection from the anchor,
        // Ctrl moves only the focus caret (Ctrl+Shift adds the range instead of
        // replacing the selection), Ctrl+Space toggles the focused commit.
        var shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        var ctrl = e.Modifiers.HasFlag(KeyModifiers.Ctrl);
        var focusOnly = ctrl && !shift;
        switch (e.Key)
        {
            case KeyCode.Down: MoveCommitSelection(1, shift, focusOnly, ctrl); return true;
            case KeyCode.Up: MoveCommitSelection(-1, shift, focusOnly, ctrl); return true;
            case KeyCode.PageDown: MoveCommitSelection(HistoryPageSize(), shift, focusOnly, ctrl); return true;
            case KeyCode.PageUp: MoveCommitSelection(-HistoryPageSize(), shift, focusOnly, ctrl); return true;
            case KeyCode.Home: MoveCommitSelection(int.MinValue / 2, shift, focusOnly, ctrl); return true;
            case KeyCode.End: MoveCommitSelection(int.MaxValue / 2, shift, focusOnly, ctrl); return true;
            case KeyCode.Space when ctrl: ToggleFocusedCommitSelection(); return true;
            case KeyCode.Enter: SetView(JunctionView.Commit); return true;
            default: return false;
        }
    }

    private int HistoryPageSize()
    {
        var viewH = _commitListRef.Current?.Layout.AbsoluteContentBox.Height ?? (10 * RowHeight);
        return Math.Max(1, (int)(viewH / RowHeight) - 1);
    }

    /// <summary>True when a key event should stay with a focused single-line search
    /// field instead of driving its results list. Home/End (± Shift) move the caret
    /// or select within the query, so they always belong to the field. Plain
    /// PageUp/PageDown carry no single-line text meaning and page the list, but with
    /// Shift held they're kept out of the list too (no accidental range-extend while
    /// typing). ↑/↓, plain PageUp/PageDown, and Enter fall through to the list.</summary>
    private static bool IsFieldEditKey(KeyDownEvent e) =>
        e.Key is KeyCode.Home or KeyCode.End
        || (e.Key is KeyCode.PageUp or KeyCode.PageDown && e.Modifiers.HasFlag(KeyModifiers.Shift));

    public void Dispose()
    {
        _window.Resized -= OnWindowResize;
        _app.SessionEnding -= OnSessionEnding;
        _window.InputActivity -= NoteInput;
        _autoFetchCts?.Cancel();
        _autoFetchCts?.Dispose();
        // AnimationManager's tween list is process-global, and a looping tween holds a
        // callback into this app: leaving one running would tick a disposed window's
        // MarkDirty for the rest of the process.
        _remoteOpTween.Cancel();
        foreach (var w in _watchers.Values) w.Dispose();
        _watchers.Clear();
        _retryPending.Clear();   // a pending retry finds nothing to do
        foreach (var path in _heldReloads.Keys.ToList()) DropHeldReload(path);
        _highlightNext = null;
        _highlightCancel?.Cancel();
        _collectWhenIdle = false;   // an idle collection on its way finds nothing to do
        _detailRest?.Dispose();
        DisposeMarkdown();
    }
}
