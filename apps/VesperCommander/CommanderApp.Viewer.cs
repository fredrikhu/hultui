using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Syntax;
using VesperCommander.Theme;

namespace VesperCommander;

public partial class CommanderApp
{
    // ── File viewer (Shift+F3) — full-shell builtin ──────────────────────
    //
    // The preview pane shows the leading 500 lines of a file, truncated to 200 characters
    // each, because it is a glance beside the file list rather than something to read. This
    // is the reader: the whole file, in one virtualized column, with the diff's syntax
    // colouring, selection and sideways pan.
    //
    // It shares almost everything with the diff on purpose — the same monospace metrics, the
    // same wrap preference, the same row shape — because the two views draw the same thing
    // and the traps that cost real bugs in the diff (measuring a wrapped row against the
    // wrong width, a label that doesn't fill its row) would cost them again here.

    private enum ViewerState { Loading, Ok, Binary, TooLarge, Missing, Unreadable }

    private bool _viewerOpen;
    private char _viewerSide;
    private string _viewerPath = "";
    // Set when the file being read is an archive member rather than something on disk. The
    // preview already reads members, so the reader that replaces it has to as well — the
    // alternative is a file you can glance at but not open. Null for an ordinary file.
    private FileEntry? _viewerMember;
    private string? _viewerPassword;
    private ViewerState _viewerState;
    private string[] _viewerLines = [];
    // The list's items: one entry per line, holding that line's index. Indices rather than
    // the strings themselves, because a row needs to know where it sits — for its line
    // number, for its selection slot, and for its height.
    private int[] _viewerItems = [];

    // Bumped per file opened, so a read or a tokenize that finishes after the user has moved
    // on can tell that it has.
    private int _viewerGen;

    private readonly Ref<ScrollViewElement> _viewerScrollRef = new();

    // Sideways position. Same reasoning as the diff's: a nested horizontal ScrollView would
    // swallow the wheel the vertical one needs, and scrolling the outer view would drag the
    // line-number gutter off screen.
    private readonly HorizontalPan _viewerPan;

    // Whether the last build of the reader put the pan's scrollbar in (FollowPan).
    private bool _viewerBarBuilt;

    // One selection scope for the file, holding line numbers rather than references to the
    // labels showing those lines — so a copy spans the whole selection whether or not all of
    // it has been realized.
    private readonly TextSelectionGroup _viewerGroup = new();

    // Row tops and the inputs they were measured under. Same index the diff keeps: _viewerTops[i]
    // is the Y of row i and _viewerTops[^1] the whole body's height.
    private float[] _viewerTops = [];
    private float _viewerHeightsWidth = -1f;
    private (bool Wrap, float Width) _viewerRowShape = (false, -1f);

    private IReadOnlyList<TextSpan>[]? _viewerHl;
    private string? _viewerHlKey;
    // The running colour walk's cancel (StopViewerHighlight).
    private CancellationTokenSource? _viewerHlCancel;

    // Pretty print. The file as read stays in _viewerRaw; `f` swaps the re-indented form in
    // and out of _viewerLines, so everything downstream — rows, search, selection — sees a
    // plain list of lines either way. The formatted lines are kept once made: the second
    // toggle is a swap, not another parse of a 4MB document.
    private string[] _viewerRaw = [];
    private string[]? _viewerPrettyLines;
    private bool _viewerPretty;
    private PrettyKind _viewerPrettyKind;    // what the footer offers; None hides the hint
    private string? _viewerPrettyError;      // why the last attempt was refused, in the footer

    /// <summary>Whether long lines wrap rather than scrolling sideways. Deliberately the
    /// <i>same</i> preference the diff uses: both views show code in the same font at the
    /// same size, and keeping two settings for it meant answering the same question twice.</summary>
    private bool ViewerWrap => _settings.DiffWrap;

    // The same size as the diff's code text, which is also what the shared monospace metrics
    // (_monoAdvance / _monoLineHeight, see CommanderApp.Diff.cs) were proven at — measuring
    // the viewer at a different size would make those cached figures wrong. Both now come
    // from the one text-font setting, so they cannot drift apart.
    private float ViewerFontSize => DiffFontSize;

    /// <summary>Shift+F3 — open the cursor file in <paramref name="side"/> for reading.</summary>
    private void OpenViewer(char side)
    {
        if (AnyOverlayOpen) return;
        var list = Rows(side);
        int cur = Cursor(side);
        if (cur < 0 || cur >= list.Count || list[cur].IsParent || list[cur].IsDir) return;
        var entry = list[cur];

        _viewerSide = side;
        _viewerPath = entry.FullPath;
        // Inside an archive the entry is read through the VFS rather than opened by path.
        // The password lookup happens here, on the UI thread, so the read does not race the
        // dictionary the password prompt writes into.
        _viewerMember = InArchive(side) ? entry : null;
        _viewerPassword = _viewerMember is null ? null : PasswordFor(entry.FullPath);
        LoadViewer();
        RememberPaneScroll();   // the panes are about to be replaced by the view
        _viewerOpen = true;
        MarkDirty();
    }

    private void CloseViewer()
    {
        _viewerOpen = false;
        _viewerLines = [];
        _viewerItems = [];
        _viewerTops = [];
        // Orphans a read or a tokenize still running, so a slow one cannot land on a view the
        // user has already left; and stops the tokenize, which would otherwise walk on to the
        // end of the file for colours nobody will see.
        _viewerGen++;
        StopViewerHighlight();
        _viewerHlKey = null;
        _viewerHl = null;
        // The panes don't exist yet — this build still shows the viewer. Ask for the focus
        // once they're back; PaneRef still holds the element from before the view opened.
        _pendingPaneFocus = _viewerSide;
        MarkDirty();
    }

    /// <summary>
    /// Reads the file off the UI thread and applies it when it lands.
    /// <para>
    /// A 4MB file is several tens of megabytes of string once decoded and split, and none of
    /// that should be spent with the window frozen — the view opens on "Loading…" and stays
    /// responsive, so Esc still closes it.
    /// </para>
    /// </summary>
    private void LoadViewer()
    {
        _viewerLines = [];
        _viewerItems = [];
        _viewerTops = [];
        StopViewerHighlight();   // the file being replaced
        _viewerHl = null;
        _viewerHlKey = null;
        _viewerPan.Reset();
        _viewerPan.ContentWidth = 0;
        _viewerRaw = [];
        _viewerPrettyLines = null;
        _viewerPretty = false;
        _viewerPrettyKind = PrettyKind.None;
        _viewerPrettyError = null;
        _viewerState = ViewerState.Loading;
        // The matches index into the file being replaced. The query itself is kept, so
        // opening the next file searches it for the same thing.
        _viewerFind.Search.Unbind();

        string path = _viewerPath;
        var member = _viewerMember;
        string? password = _viewerPassword;
        int generation = ++_viewerGen;
        var gate = ViewerLoadGate;

        Task.Run(async () =>
        {
            if (gate is not null) await gate().ConfigureAwait(false);
            var (state, lines) = member is null ? ReadViewerFile(path) : ReadViewerMember(member, password);
            _app.Post(() =>
            {
                if (_viewerGen != generation) return;   // superseded, or the view was closed
                ApplyViewer(state, lines);
                MarkDirty();
            });
        });
    }

    /// <summary>Awaited on the worker before it reads the file, so a test can hold the view on
    /// "Loading…" until that view has been drawn and then let the text land, as
    /// <see cref="DiffCompareGate"/> does for the compare view. Without it the read races the
    /// first frame: on Linux a small file can be read and posted before the frame after the key
    /// drains the queue, and its text is in the frame that would have drawn "Loading…". Null in
    /// every shipped path.</summary>
    internal Func<Task>? ViewerLoadGate;

    /// <summary>The diff's reader, unchanged: it keeps the 4MB ceiling and the NUL scan that
    /// tells text from binary, and it is the one that decided how the compared files were
    /// split — so the two views agree about what a line is.</summary>
    private static (ViewerState, string[]?) ReadViewerFile(string path)
    {
        if (!File.Exists(path)) return (ViewerState.Missing, null);
        var (lines, why) = LoadForDiff(path);
        return why switch
        {
            TextLoad.TooLarge => (ViewerState.TooLarge, null),
            TextLoad.Binary => (ViewerState.Binary, null),
            _ => lines is null ? (ViewerState.Binary, null) : (ViewerState.Ok, lines),
        };
    }

    /// <summary>
    /// The same, for an entry inside an archive. The three ways this can fail are kept apart
    /// on purpose: too large, unreadable and genuinely binary each get their own message,
    /// because "can't show this as text" sends someone looking at a file that is fine when
    /// what actually happened is that the archive wanted a password.
    /// </summary>
    private (ViewerState, string[]?) ReadViewerMember(FileEntry member, string? password)
    {
        if (member.Size > ViewMaxBytes) return (ViewerState.TooLarge, null);
        // A zero-length member reads as an empty file, not as one that could not be read —
        // ReadMemberBytes declines to open it, so there is nothing to ask it for.
        if (member.Size == 0) return (ViewerState.Ok, [""]);

        var bytes = ReadMemberBytes(member, ViewMaxBytes, password);
        if (bytes is null) return (ViewerState.Unreadable, null);
        var (lines, why) = LinesFromBytes(bytes);
        return why != TextLoad.Ok || lines is null ? (ViewerState.Binary, null) : (ViewerState.Ok, lines);
    }

    private void ApplyViewer(ViewerState state, string[]? lines)
    {
        _viewerState = state;
        if (state != ViewerState.Ok || lines is null) return;

        _viewerRaw = lines;
        _viewerPrettyKind = PrettyPrint.Detect(_viewerPath, lines);
        ShowViewerLines(lines);
    }

    /// <summary>Put <paramref name="lines"/> on screen as the file's text — on load, and
    /// again on each pretty-print toggle, which is why this is not part of ApplyViewer.</summary>
    private void ShowViewerLines(string[] lines)
    {
        _viewerLines = lines;
        _viewerItems = new int[lines.Length];
        for (int i = 0; i < lines.Length; i++) _viewerItems[i] = i;
        // Row heights belong to the old lines; the next Build measures the new ones.
        _viewerTops = [];
        _viewerPan.Reset();
        // Selection is bound to this text: rebinding a different key drops a selection whose
        // offsets mean nothing in the new one — a different file, or the same file re-indented.
        _viewerGroup.Bind((ViewerTextKey, _viewerGen), lines.Length,
            i => i >= 0 && i < _viewerLines.Length ? _viewerLines[i] : null);
        _viewerPan.ContentWidth = HorizontalPan.MeasureWidest(lines, ViewerFontSize, TextFont);
        StartViewerHighlight(lines);
        BindViewerSearch();
    }

    /// <summary>What the body is showing: the file, or the file re-indented. Keys the list,
    /// the selection and the highlight, so a toggle reconciles as a new text rather than
    /// patching rows whose lines have all moved.</summary>
    private string ViewerTextKey => _viewerPretty ? _viewerPath + "|pretty" : _viewerPath;

    /// <summary>`f` — swap between the file as stored and the file re-indented. The first
    /// press parses and formats off the UI thread (a 4MB JSON document is a real amount of
    /// work); after that the two forms are simply exchanged. A file that turns out not to be
    /// JSON or XML says so in the footer and stays as it was.</summary>
    private void ToggleViewerPretty()
    {
        if (_viewerState != ViewerState.Ok) return;
        _viewerPrettyError = null;

        if (_viewerPretty)
        {
            _viewerPretty = false;
            ShowViewerLines(_viewerRaw);
            MarkDirty();
            return;
        }
        if (_viewerPrettyLines is { } cached)
        {
            _viewerPretty = true;
            ShowViewerLines(cached);
            MarkDirty();
            return;
        }

        // The key works on any file, not only the ones the footer offered it for: the
        // extension said nothing, so the first character decides.
        var kind = _viewerPrettyKind != PrettyKind.None ? _viewerPrettyKind : PrettyPrint.Sniff(_viewerRaw);
        if (kind == PrettyKind.None)
        {
            _viewerPrettyError = "Not JSON or XML";
            MarkDirty();
            return;
        }

        var raw = _viewerRaw;
        int generation = _viewerGen;
        Task.Run(() =>
        {
            var formatted = PrettyPrint.Format(kind, raw, out var error);
            _app.Post(() =>
            {
                if (_viewerGen != generation) return;   // another file by now
                if (formatted is null) { _viewerPrettyError = error; MarkDirty(); return; }
                _viewerPrettyLines = formatted;
                _viewerPrettyKind = kind;               // it parsed, so the footer can say so
                _viewerPretty = true;
                ShowViewerLines(formatted);
                MarkDirty();
            });
        });
    }

    /// <summary>Tokenize the whole file off the UI thread, exactly as the diff does — a
    /// TextMate grammar carries state across lines, so a per-visible-line tokenize would
    /// mis-colour anything inside a block comment or a multi-line string.</summary>
    private void StartViewerHighlight(string[] lines)
    {
        StopViewerHighlight();   // a walk of the text this one replaces (re-indented, or as stored)
        _viewerHl = null;
        _viewerHlKey = null;
        if (!SyntaxHighlighter.CanHighlight(_viewerPath)) return;   // no grammar for this extension

        string path = _viewerPath;
        // Keyed by which text is up, not only which file: a tokenize of the raw lines that
        // lands after a pretty-print toggle would colour the wrong lines.
        var key = _viewerHlKey = $"{ViewerTextKey} {_viewerGen}";
        var cancel = _viewerHlCancel = new CancellationTokenSource();
        var token = cancel.Token;
        WalkStarted();
        Task.Run(() =>
        {
            var cost = new WalkCost();
            IReadOnlyList<TextSpan>[]? spans;
            try { spans = Tokenize(path, lines, token, ref cost); }
            catch (OperationCanceledException) { spans = null; cost.Cancelled = true; }
            _app.Post(() =>
            {
                if (ReferenceEquals(_viewerHlCancel, cancel)) _viewerHlCancel = null;
                WalkEnded(cancel, cost);
                if (_viewerHlKey != key) return;   // superseded
                _viewerHl = spans;
                MarkDirty();
            });
        });
    }

    /// <summary>Stops the viewer's colour walk, if one is running: the view closed, or moved on
    /// to another file or to the same file re-indented. The walk stops within a line instead of
    /// going on to the end of the file: an 8,000-line C# file closed 150 ms after it opened
    /// walked on for 31-36 MB and half a second of a core (plan 17 round 19).</summary>
    private void StopViewerHighlight()
    {
        _viewerHlCancel?.Cancel();
        _viewerHlCancel = null;   // the walk's landing disposes it
    }

    /// <summary>Syntax spans for a 0-based line, or null while the tokenize is still running
    /// (or when the file has no grammar).</summary>
    private IReadOnlyList<TextSpan>? ViewerSpansFor(int line) =>
        _viewerHl is { } hl && line >= 0 && line < hl.Length ? hl[line] : null;

    // ── Geometry ─────────────────────────────────────────────────────────

    // Memoized per digit count, and deliberately the one place the figure is decided: the
    // grid track and the wrap width are the same number seen from two sides, and if they ever
    // disagreed the rows would be measured against a width the text does not get.
    private int _viewerGutterW = (int)DiffGutterW;
    private int _viewerGutterDigits = -1;

    /// <summary>
    /// Width of the gutter, from how many digits the largest line number needs. A fixed width
    /// is fine for the diff, whose files are capped well below six figures; this view will
    /// happily open a 200,000-line log, and the numbers have to fit.
    /// <para>
    /// An <c>int</c>, because the row's grid track is built by interpolating this into a
    /// string and the grid parses its numbers as invariant. A fractional width picks up the
    /// thread's decimal separator instead — on a machine whose locale writes <c>43,5</c> the
    /// template becomes <c>"43,5px 1fr"</c>, which the parser rejects outright, so the view
    /// throws for anyone whose files run past four digits and no one else.
    /// </para>
    /// </summary>
    private int ViewerGutterW()
    {
        int digits = Math.Max(2, _viewerLines.Length.ToString().Length);
        if (digits == _viewerGutterDigits) return _viewerGutterW;

        // 12px covers the gutter's own right padding plus a little air before the code.
        float measured = TextMeasure.MeasureWidth(new string('0', digits), 10.5f, Fonts.Mono);
        if (measured <= 0) return (int)DiffGutterW;   // no measure context yet — don't cache a guess
        _viewerGutterDigits = digits;
        return _viewerGutterW = (int)MathF.Ceiling(Math.Max(DiffGutterW, measured + 12f));
    }

    /// <summary>Width of the code column. Measured from the laid-out body when there is one
    /// and from the window before that — the first Build after opening runs before any
    /// layout; wrapped, it leaves the rows to the body's layout to measure
    /// (<see cref="WaitsForTheBody"/>). A resize's build takes the width the resize leads the
    /// body to (<see cref="BodyWidth"/>).</summary>
    private float ViewerCodeWidth() => ViewerCodeWidthFor(BodyWidth(_viewerScrollRef.Current));

    /// <summary>The code column of a body <paramref name="body"/> wide: what the gutter leaves.</summary>
    private float ViewerCodeWidthFor(float body) => Math.Max(0, body - ViewerGutterW());

    /// <summary>
    /// The rows at the column width <paramref name="width"/>: called when the file, the wrap mode or
    /// the width changes, not per frame. Unwrapped every row is one line tall and the whole thing is
    /// arithmetic. Wrapped, each row is as tall as its line laid out into the column, and only the rows
    /// on or near the screen are measured: every other row's height is a guess from its line's length
    /// (<see cref="WrappedRowIndex"/>), replaced by the measured one when the row comes near the screen
    /// (<see cref="SettleViewerRows"/>). The line at the top of <paramref name="list"/> stays at the top.
    /// </summary>
    /// <remarks>Until plan 17 round 22 every line was measured at every width: a 1 MB markdown file of
    /// 6,021 lines cost 2.6 MB a resize step on the UI thread and the W toggle 13.5 MB, and the view kept
    /// its offset in pixels, so the line at the top moved as the lines above it wrapped again.</remarks>
    private void FitViewerHeights(float width, VirtualListElement<int>? list)
    {
        var rows = _viewerRowIndex ??= new WrappedRowIndex(ViewerMeasuredHeight, ViewerGuessedHeight);
        bool drawn = list is { IsHosted: true } && _viewerTops.Length == _viewerLines.Length + 1
            && ReferenceEquals(_viewerTops, rows.Tops);
        var anchor = drawn ? ViewerAnchorAt(list!.ScrollOffsetY) : (Row: 0, Share: 0f);
        _viewerHeightsWidth = width;
        rows.Refit(_viewerLines.Length);
        _viewerTops = rows.Tops;
        if (list is { IsHosted: true }) SettleViewerRows(list, anchor, ViewerViewport(list), moved: true);
        else rows.MeasureDown(0, _window.LayoutHeight, ViewerSlack + 2);   // the top of a body still to come
        rows.FixTops();
    }

    // How many rows past the ones the list makes are measured above and below them: a little room for a
    // scroll that tells no one (a reveal assistive technology asks for), which the late row fixes.
    private const int ViewerSlack = 4;

    private WrappedRowIndex? _viewerRowIndex;

    /// <summary>Rows of the reader measured through the text pipeline, for tests and probes.</summary>
    internal int ViewerRowMeasures => _viewerRowIndex?.Measures ?? 0;

    /// <summary>Rows the list made before they were measured (<see cref="ViewerRowLate"/>), for tests:
    /// every path that moves the reader's offset measures the rows it brings on screen first.</summary>
    internal int ViewerLateRows { get; private set; }

    private float ViewerMeasuredHeight(int index) => ViewerRowHeight(index, _viewerHeightsWidth);

    private float ViewerRowHeight(int index, float width)
    {
        if (!ViewerWrap) return DiffLineH;
        // The label fills its cell exactly — no padding — so the column width is the wrap
        // width. Measuring against anything wider gives a row too short for its own text,
        // and the list forces the height it is given, so the overflow is simply clipped.
        var style = TextMeasure.StyleFor(ViewerFontSize, TextFont);
        // Shared with the diff: the monospace fast path answers "certainly one line" with a
        // multiplication and falls back to real measurement for anything it cannot settle.
        float text = WrappedHeight(_viewerLines[index], style, width);
        return Math.Max(DiffLineH, text);   // a blank line still owns a row
    }

    /// <summary>
    /// A row's height from its line's length: certainly right (<paramref name="exact"/>) unwrapped, and
    /// wrapped for a line of printable ASCII that fits the column with a character to spare, which is
    /// what <see cref="WrappedHeight"/> answers with no measuring. Any other line is guessed as its
    /// length in monospace advances, broken into column widths.
    /// </summary>
    private float ViewerGuessedHeight(int index, out bool exact)
    {
        exact = true;
        if (!ViewerWrap) return DiffLineH;
        float width = _viewerHeightsWidth;
        int length = _viewerLines[index].Length;
        EnsureMonoMetrics();
        if (_monoAdvance > 0f && width > 0f && ViewerLinePlain(index) && (length + 1) * _monoAdvance <= width)
            return Math.Max(DiffLineH, _monoLineHeight);
        exact = false;
        float advance = _monoAdvance > 0f ? _monoAdvance : ViewerFontSize * 0.6f;
        float lineHeight = _monoLineHeight > 0f ? _monoLineHeight : DiffLineH;
        int lines = width > 0f ? Math.Max(1, (int)MathF.Ceiling(length * advance / width)) : 1;
        return Math.Max(DiffLineH, lines * lineHeight);
    }

    // Whether each line is all printable ASCII (FitsOnOneLine's test), worked out once per text: a
    // width step reads it instead of reading every character of the file again.
    private (string[]? Lines, bool[] Plain) _viewerPlain = (null, []);

    private bool ViewerLinePlain(int index)
    {
        if (!ReferenceEquals(_viewerPlain.Lines, _viewerLines))
        {
            var plain = new bool[_viewerLines.Length];
            for (int i = 0; i < plain.Length; i++)
            {
                bool all = true;
                foreach (var c in _viewerLines[i])
                    if (c < ' ' || c > '~') { all = false; break; }
                plain[i] = all;
            }
            _viewerPlain = (_viewerLines, plain);
        }
        return _viewerPlain.Plain[index];
    }

    /// <summary>The line at <paramref name="offset"/> and how far into it, as a share of its height:
    /// read from the tops the list was given, which are what it draws.</summary>
    private (int Row, float Share) ViewerAnchorAt(float offset)
    {
        var tops = _viewerTops;
        if (_viewerRowIndex is not { Count: > 0 } rows || tops.Length != rows.Count + 1) return (0, 0f);
        int row = rows.RowAt(offset);
        float height = tops[row + 1] - tops[row];
        return (row, height > 0f ? Math.Clamp((offset - tops[row]) / height, 0f, 1f) : 0f);
    }

    /// <summary>
    /// Measures the rows <paramref name="list"/> makes with <paramref name="anchor"/>'s line at the top
    /// of a body <paramref name="viewport"/> high, the row above them, and a few more each way; near the
    /// end, the body's last screenful as well, which a clamped offset shows whatever it asked for. When
    /// a height moved (or <paramref name="moved"/>), the list takes the heights and its offset puts the
    /// anchor's line back where it was.
    /// </summary>
    private void SettleViewerRows(VirtualListElement<int> list, (int Row, float Share) anchor, float viewport, bool moved = false)
    {
        if (_viewerRowIndex is not { Count: > 0 } rows || !ReferenceEquals(_viewerTops, rows.Tops)) return;
        int count = rows.Count;
        int row = Math.Clamp(anchor.Row, 0, count - 1);
        moved |= rows.HasStaleTops;   // a row the list made before it was measured
        moved |= rows.Measure(row);
        float into = anchor.Share * rows.HeightOf(row);
        moved |= rows.MeasureUp(row, 0f, ViewerSlack + 1);
        moved |= rows.MeasureDown(row, into + viewport, ViewerSlack + 2);
        rows.FixTops();
        if (rows.Tops[count] - (rows.Tops[row] + into) < viewport + DiffLineH * ViewerSlack)
        {
            moved |= rows.MeasureUp(count, viewport, ViewerSlack + 1);
            rows.FixTops();
        }
        if (!moved) return;
        list.InvalidateHeights();
        list.ScrollOffsetY = rows.Tops[row] + into;
    }

    /// <summary>The height the reader's body shows: as laid out, and taller by what the window gained
    /// since, for a resize that has not been laid out yet.</summary>
    private float ViewerViewport(ScrollViewElement body) =>
        body.Layout.AbsoluteContentBox.Height + Math.Max(0f, _window.LayoutHeight - _bodyLaidOutWindowHeight);

    /// <summary>After the reader's offset moved (the user's scroll, a key, a reveal): the rows now on
    /// screen measured, the line at the top kept there.</summary>
    private void SettleViewerScroll()
    {
        if (_viewerState != ViewerState.Ok || !ViewerWrap) return;
        if (_viewerScrollRef.Current is not VirtualListElement<int> { IsHosted: true } list) return;
        SettleViewerRows(list, ViewerAnchorAt(list.ScrollOffsetY), ViewerViewport(list));
    }

    private Action? _viewerScrolled;

    /// <summary>
    /// A row the list made before it was measured, by a scroll that told no one (a reveal assistive
    /// technology asked for): it is measured now and drawn at its guessed height for this frame, and
    /// the next settles the rows around it. Every other path measures first.
    /// </summary>
    private void ViewerRowLate(int index)
    {
        ViewerLateRows++;
        if (!_viewerRowIndex!.Measure(index)) return;
        _app.Post(SettleViewerScroll);
    }

    private void ViewerScroll(float delta, float? to = null)
    {
        if (_viewerState != ViewerState.Ok || _viewerScrollRef.Current is not { } sv) return;
        // End: the last screenful measured first, so the offset clamps to the body's real end.
        if (to == float.MaxValue && ViewerWrap && sv is VirtualListElement<int> { IsHosted: true } list
            && _viewerRowIndex is { Count: > 0 } rows && ReferenceEquals(_viewerTops, rows.Tops))
        {
            float viewport = ViewerViewport(list);
            if (rows.MeasureUp(rows.Count, viewport, ViewerSlack + 1) | rows.HasStaleTops)
            {
                rows.FixTops();
                list.InvalidateHeights();
            }
        }
        sv.ScrollOffsetY = to ?? sv.ScrollOffsetY + delta;
        SettleViewerScroll();
    }

    /// <summary>A page is the viewport less one line, so the line you were reading stays on
    /// screen across a PgUp/PgDn.</summary>
    private float ViewerPage() => _viewerScrollRef.Current is { } sv
        ? Math.Max(DiffLineH, sv.Layout.AbsoluteContentBox.Height - DiffLineH)
        : DiffLineH;

    /// <summary>Tell the pan how much of a line the code column shows. Wrapped, nothing
    /// scrolls sideways, so the two modes cannot both be on.</summary>
    private void UpdateViewerPan() =>
        _viewerPan.ViewportWidth = ViewerWrap ? float.MaxValue : ViewerCodeWidth();

    /// <summary>Flips the wrap preference — the diff's, shared. Saving it here is what makes
    /// the two views agree the next time either is opened.</summary>
    private void ToggleViewerWrap()
    {
        _settings.DiffWrap = !_settings.DiffWrap;
        SettingsStore.Save(_settings);
        _viewerPan.Reset();   // the other mode's offset means nothing in this one
        MarkDirty();
    }

    private void HandleViewerKey(KeyDownEvent e)
    {
        // The find field, when it has the keyboard. Its own keys have to reach it — a letter
        // is a letter and Home is the start of the query — so the bar takes only the handful
        // it owns, and everything that moves the body is skipped entirely while typing.
        bool typing = e.Target is TextInputElement;

        if (_viewerFind.HandleKey(e)) { e.StopPropagation = true; return; }
        // Nothing else claimed Esc, so it leaves the view.
        if (e.Key == KeyCode.Escape) { CloseViewer(); e.StopPropagation = true; return; }
        // A function key is never text, so it closes the view whether or not the field has
        // the keyboard.
        if (e.Key == KeyCode.F3) { CloseViewer(); e.StopPropagation = true; return; }

        if (typing) return;

        switch (e.Key)
        {
            // n / p walk the matches, and the bar takes them (FindBar.LetterKeys). The body
            // is read-only, so the arrows scroll it rather than moving a cursor.
            case KeyCode.Up: ViewerScroll(-DiffLineH); e.StopPropagation = true; break;
            case KeyCode.Down: ViewerScroll(DiffLineH); e.StopPropagation = true; break;
            case KeyCode.PageUp: ViewerScroll(-ViewerPage()); e.StopPropagation = true; break;
            case KeyCode.PageDown: ViewerScroll(ViewerPage()); e.StopPropagation = true; break;
            case KeyCode.Home: ViewerScroll(0, to: 0); e.StopPropagation = true; break;
            case KeyCode.End: ViewerScroll(0, to: float.MaxValue); e.StopPropagation = true; break;
            // Sideways, for lines wider than the column. Ctrl jumps to either margin.
            case KeyCode.Left or KeyCode.Right:
                _viewerPan.HandleKey(e); e.StopPropagation = true; break;
            case KeyCode.W: ToggleViewerWrap(); e.StopPropagation = true; break;
            // Ctrl+F is find, handled above; bare f re-indents JSON or XML.
            case KeyCode.F when !e.Modifiers.HasFlag(KeyModifiers.Ctrl):
                ToggleViewerPretty(); e.StopPropagation = true; break;
        }
    }

    // ── Rendering ────────────────────────────────────────────────────────

    private Element BuildViewer()
    {
        var col = Flex.Column(gap: 0).FlexGrow(1).Background(Nocturne.Bg);
        col.AddChild(BuildViewerHeader());
        if (_viewerFind.IsOpen)
        {
            var bar = _viewerFind.Build();
            // Keyed so the bar reconciles as itself across rebuilds — a keyless element that
            // comes and goes takes the retained caret and focus of whatever was in its slot.
            bar.Key = "viewer-find";
            col.AddChild(bar);
        }
        col.AddChild(_viewerState switch
        {
            ViewerState.Ok => BuildViewerBody(),
            ViewerState.Loading => DiffMessage(Glyphs.TextContent, "Loading…",
                System.IO.Path.GetFileName(_viewerPath)),
            ViewerState.Binary => DiffMessage(Glyphs.BinaryFile, "Can't show this as text",
                "The file is binary."),
            // Distinct from binary on purpose: the file may be perfectly ordinary text, and
            // one message for both sent people looking for a problem with a small ini file.
            ViewerState.TooLarge => DiffMessage(Glyphs.BinaryFile, "Too large to show",
                "Viewing needs the file under 4 MB."),
            // Distinct from binary on purpose: the member may be perfectly ordinary text, and
            // saying otherwise sends people looking for a problem with the file itself.
            ViewerState.Unreadable => DiffMessage(Glyphs.Key, "Couldn't read this archive member",
                "It may need a password, or the archive may be damaged."),
            _ => DiffMessage(Glyphs.Prohibit, "File not found", _viewerPath),
        });
        _viewerBarBuilt = _viewerState == ViewerState.Ok && _viewerPan.CanPan;
        if (_viewerBarBuilt)
            col.AddChild(_viewerPan.Scrollbar(Nocturne.Surface, Nocturne.Neutral700, Nocturne.Divider));
        col.AddChild(BuildViewerFooter());
        return col;
    }

    private Element BuildViewerHeader()
    {
        var h = Flex.Row(gap: 10).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(8, 14, 8, 14))
            .Background(Nocturne.Surface)
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));

        var back = Box.New().Cursor(CursorType.Pointer).Padding(new Thickness(2, 8, 2, 8)).CornerRadius(5f)
            .Children(Ui.Icon(Glyphs.Back, 16f, Nocturne.Neutral300)).Tooltip("Back · Esc");
        back.OnClick(_ => CloseViewer());
        h.AddChild(back.HoverBg(Nocturne.Neutral900, Color.Transparent));

        h.AddChild(Ui.Icon(Glyphs.TextContent, 13f, Nocturne.Accent));
        h.AddChild(Text.New(System.IO.Path.GetFileName(_viewerPath)).FontSize(13f)
            .FontWeight(FontWeight.Medium).TextColor(Nocturne.Text).MaxLines(1).FlexShrink(0));
        // The path gives way before the name or the counts do.
        h.AddChild(Ui.Mono(_viewerPath, 10.5f, Nocturne.On(0.40))
            .MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexGrow(1));
        if (_viewerState == ViewerState.Ok)
            h.AddChild(Ui.Mono($"{_viewerLines.Length:N0} lines", 10.5f, Nocturne.On(0.50)).FlexShrink(0));
        return h;
    }

    private Element BuildViewerBody()
    {
        UpdateViewerPan();

        // What a row looks like depends on two things the list cannot see: the wrap mode and the
        // column width the text wraps into. A realized row is reused as-is across a patch, so
        // when the wrap mode moves the rows have to be thrown away and rebuilt, and the heights
        // remeasured when the wrap mode or the width does. Wrapped, a row reads neither the pan
        // nor the width: its line wraps into whatever column it is laid out in. So a width alone
        // changes only how tall the rows are, and the rows on screen are kept and take their new
        // heights from the list (plan 17 round 15: a resize step made every row on screen again,
        // ~37 rows). How far the view is panned sideways is not in it: the pan moves the cells on
        // screen itself (HorizontalPan.Cell). A step made every row on screen again until plan 17
        // round 21 (Right/Left keys 290–312 KB and 293 elements a step in a real window, 6 KB and
        // none now).
        var shape = (ViewerWrap, ViewerCodeWidth());
        // And what else a row shows: the syntax colouring once it lands, and find's query,
        // options and match count. The rows are on item rows, so a rebuild keeps every row on
        // screen unless one of these changed. An item is only a line's index; the lines come
        // with something already handled: another text (a file, or the same file re-indented) is
        // another list (keyed by it), new lines and the text face reset the heights above, and
        // another colour scheme is another Theme object, which makes a list's rows again by itself.
        // The current match is tinted on its own line only, so a step to the next one (Enter, F3,
        // n) makes the line it left and the line it reached, not every row on screen.
        var look = new ViewerRowLook(_viewerHl, ViewerFindShape());
        bool remake = look != _viewerRowLook;
        _viewerRowLook = look;
        if (_viewerTops.Length != _viewerLines.Length + 1 || _viewerRowShape != shape)
        {
            bool widthOnly = WrappedWidthOnly(_viewerRowShape, shape, _viewerTops.Length == _viewerLines.Length + 1);
            // Wrapped, a body with no box yet measures nothing here: its first layout does, at the
            // width it is laid out at, before the frame is drawn (BodyLaidOut).
            if ((_viewerRowShape.Wrap != shape.Item1 || _viewerHeightsWidth != shape.Item2
                || _viewerTops.Length != _viewerLines.Length + 1)
                && !(ViewerWrap && WaitsForTheBody(_viewerScrollRef.Current)))
                FitViewerHeights(shape.Item2, _viewerScrollRef.Current as VirtualListElement<int>);
            if (!widthOnly) remake = true;
            _viewerRowShape = shape;
        }
        var hit = CurrentHit(_viewerFind.Search);
        if (_viewerScrollRef.Current is VirtualListElement<int> mounted)
            RemakeForFind(mounted, remake, _viewerHit, hit);
        _viewerHit = hit;

        var list = VirtualListElement<int>.New()
            .ItemHeight(DiffLineH)
            .RowHeights((_, row) => row + 1 < _viewerTops.Length ? _viewerTops[row + 1] - _viewerTops[row] : DiffLineH)
            .Items(_viewerItems)
            // No list selection: a row is its line and the look above.
            .RenderWith((index, _) => BuildViewerRow(index))
            // Named for assistive technology by the line it shows. Unset, each item was read
            // out as its index: "0", "1", "2".
            .AccessibleItemLabel(_viewerLabelFn ??= ViewerLineLabel)
            .FlexGrow(1)
            .Background(Nocturne.Bg);
        // Keyed by file so opening another one starts at the top instead of inheriting the
        // previous one's offset, and so toggling wrap reconciles rather than rebuilding.
        list.Key = $"view:{ViewerTextKey}|{_viewerGen}";
        // Wrapped, the rows are fitted to the width the body is laid out at, in the frame that lays
        // it out; unwrapped, the pan takes that width's code column as its viewport. The first
        // listener turns the framework's layout watching on for the rest of the process: a look at
        // the element's handlers for each box a layout writes, nothing allocated. Until plan 17
        // round 21 only a wrapped body listened, and an unwrapped one's pan kept the viewport its
        // last build read across a resize.
        list.OnLayoutChanged(_bodyLaidOut ??= BodyLaidOut);
        // Wrapped, the rows a scroll of the user's brings on screen are measured before they are drawn.
        list.UserScrolled = _viewerScrolled ??= SettleViewerScroll;
        list.WithRef(_viewerScrollRef);
        // Focusable so that closing the find bar has somewhere in the tree to put the
        // keyboard. Out of the Tab cycle: the view has one thing to focus, so traversal
        // would be a no-op that looks like a broken Tab.
        list.IsFocusable = true;
        list.ShowsFocusVisual = false;
        list.TabIndex = -1;
        // The list's content is exactly as wide as its viewport, so it cannot scroll sideways
        // itself: it is told who does, and the wheel's sideways motion (a trackpad swipe, or
        // Shift+wheel) and the middle-click autoscroll's both go to the pan.
        list.ScrollSidewaysWith(_viewerPan);
        return list;
    }

    // The lines' labels, made the first time assistive technology asks for each and kept with
    // the file's lines (the tree asks for every item's label each time it is built).
    private (string[]? Lines, string?[] Labels) _viewerLabels = (null, []);
    private Func<int, string?>? _viewerLabelFn;

    private string ViewerLineLabel(int index)
    {
        if (!ReferenceEquals(_viewerLabels.Lines, _viewerLines)) _viewerLabels = (_viewerLines, new string?[_viewerLines.Length]);
        var labels = _viewerLabels.Labels;
        if ((uint)index >= (uint)labels.Length) return "";
        return labels[index] ??= $"line {index + 1}: {Spoken(_viewerLines[index])}";
    }

    /// <summary>What the viewer's rows show besides their line index, as the rows on screen were
    /// made with it (see <see cref="BuildViewerBody"/>).</summary>
    private readonly record struct ViewerRowLook(
        IReadOnlyList<TextSpan>[]? Highlight, (string Query, bool MatchCase, bool Regex, int Hits) Find);

    private ViewerRowLook _viewerRowLook;
    private (int Index, int Line) _viewerHit = (-1, -1);

    /// <summary>What find tints on every row: the query, its options and how many matches there
    /// are. The current match is not in it: it is tinted on one line (see <see cref="RemakeForFind"/>).</summary>
    private (string, bool, bool, int) ViewerFindShape()
    {
        var s = _viewerFind.Search;
        return (s.Query, s.MatchCase, s.UseRegex, s.Hits.Count);
    }

    /// <summary>One row of the virtualized body. Called only for rows near the viewport.</summary>
    private Element BuildViewerRow(int index)
    {
        string text = index >= 0 && index < _viewerLines.Length ? _viewerLines[index] : "";
        if (ViewerWrap && _viewerRowIndex is { } rows && (uint)index < (uint)rows.Count
            && ReferenceEquals(_viewerTops, rows.Tops) && !rows.IsMeasured(index))
            ViewerRowLate(index);

        // The row track is auto, so wrapped it grows to whatever the line needs and the gutter
        // beside it shares that band. A minimum keeps a blank line a row tall.
        var row = Grid.Of($"{ViewerGutterW()}px 1fr", gap: 0).AlignItems(AlignItems.Stretch);
        if (ViewerWrap) row.MinHeight(DiffLineH); else row.Height(DiffLineH);

        // Wrapped, the number belongs beside the *first* of the line's rows rather than
        // floating in the middle of a five-row block. See DiffGutter for why this is
        // JustifyContent and not AlignItems: a Box lays out as a column.
        row.AddChild(Box.New().AlignItems(AlignItems.FlexEnd)
            .JustifyContent(ViewerWrap ? JustifyContent.FlexStart : JustifyContent.Center)
            .Padding(new Thickness(ViewerWrap ? 3 : 0, 6, 0, 0))
            .Children(Ui.Mono((index + 1).ToString(), 10.5f, Nocturne.Neutral700))
            .GridColumn(0));
        row.AddChild(ViewerTextCell(text, index).GridColumn(1));
        return row;
    }

    private Element ViewerTextCell(string text, int index)
    {
        // No padding, and OverflowX.Hidden so the panned text clips at the cell's edge rather
        // than spilling back over the gutter. Padding here would cost twice, as it did in the
        // diff: the rows would be measured against a width the text does not actually get, and
        // a press in the margin would land on the box rather than the label — so selecting a
        // line by its leading whitespace, the natural place to start a drag, would do nothing.
        var box = Box.New().JustifyContent(JustifyContent.FlexStart).OverflowX(Overflow.Hidden);

        // FlexGrow on the vertical axis — the main axis of the column box it sits in — so the
        // label is as tall as its row. Without it the label keeps its own text height and the
        // rest of the row belongs to the box, which is a strip that swallows presses.
        var mono = Ui.Code(text, ViewerFontSize, TextFont, Nocturne.On(0.78)).FlexGrow(1);
        if (!ViewerWrap) mono.MaxLines(1).TextOverflow(TextOverflow.Clip);
        // Syntax colouring with any search hits tinted over it — see ViewerLineSpans.
        if (ViewerLineSpans(index, text) is { Count: > 0 } spans) mono.Spans(spans);
        // One group for the whole file, so a drag runs down its lines. The window owns the
        // group drag and the Ctrl+C that copies it.
        mono.Selectable().SelectionGroup(_viewerGroup, index);
        // Out of the Tab order, as the list is: a selectable label is a Tab stop, and Tab walked
        // the file a line a Tab, scrolling to each (plan 17 round 22). A click still focuses it.
        mono.TabIndex = -1;

        box.AddChild((ViewerWrap ? mono : _viewerPan.Cell(mono)).FlexGrow(1));
        return box;
    }

    private Element BuildViewerFooter()
    {
        var footer = Flex.Row(gap: 8).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(5, 12, 5, 12))
            .Background(Nocturne.Surface)
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(1, 0, 0, 0));
        footer.AddChild(Ui.Mono("read-only", 10f, Nocturne.On(0.40)));
        footer.AddChild(Box.New().FlexGrow(1));
        if (_viewerState == ViewerState.Ok)
        {
            footer.AddChild(Ui.Kbd("↑↓"));
            footer.AddChild(Ui.Kbd("PgUp"));
            footer.AddChild(Ui.Kbd("PgDn"));
            if (_viewerPan.CanPan) footer.AddChild(Ui.Kbd("←→"));
            footer.AddChild(Ui.Mono("scroll", 10f, Nocturne.On(0.45)));
            footer.AddChild(Ui.Kbd("w"));
            footer.AddChild(Ui.Mono(ViewerWrap ? "no wrap" : "wrap", 10f, Nocturne.On(0.45)));
            // Offered when the file looks like JSON or XML; a refusal says why, in its place.
            if (_viewerPrettyError is { } why)
            {
                footer.AddChild(Ui.Kbd("f"));
                footer.AddChild(Ui.Mono(why, 10f, Nocturne.MarkRed));
            }
            else if (_viewerPrettyKind != PrettyKind.None)
            {
                footer.AddChild(Ui.Kbd("f"));
                footer.AddChild(Ui.Mono(_viewerPretty ? "as stored" : $"format {(_viewerPrettyKind == PrettyKind.Json ? "JSON" : "XML")}",
                    10f, Nocturne.On(0.45)));
            }
            if (_viewerFind.IsOpen)
            {
                footer.AddChild(Ui.Kbd("n")); footer.AddChild(Ui.Kbd("p"));
                footer.AddChild(Ui.Mono("match", 10f, Nocturne.On(0.45)));
            }
            else
            {
                footer.AddChild(Ui.Kbd("Ctrl+F"));
                footer.AddChild(Ui.Mono("find", 10f, Nocturne.On(0.45)));
            }
        }
        footer.AddChild(Ui.Kbd("Esc")); footer.AddChild(Ui.Mono("back", 10f, Nocturne.On(0.45)));
        return footer;
    }
}
