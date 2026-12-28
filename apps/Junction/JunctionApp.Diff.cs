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
    // ── Diff pane (header + body), shared by Commit / Changes / fullscreen ──

    // Stable tokens that let a drag select across the diff's per-line code labels
    // (Ctrl+C copies the span). Unified is one column; split keeps its two columns
    // separate so a drag down one side doesn't rope in the other.
    // The selection is held as row numbers into the flattened diff, not as references to the
    // labels showing those rows — the list recycles a label as soon as it scrolls out of
    // view, which used to end the drag and truncate the copy to whatever was on screen.
    private readonly TextSelectionGroup _diffGroupUnified = new();
    private readonly TextSelectionGroup _diffGroupLeft = new();
    private readonly TextSelectionGroup _diffGroupRight = new();

    // ── Horizontal position ──────────────────────────────────────────────
    // The list cannot provide this itself: VirtualListElement pins its content width to the
    // viewport, so its own ScrollOffsetX can never leave zero. HorizontalPan moves the code
    // by margin inside a clipping cell instead, which virtualization does not obstruct and
    // which leaves the line-number and staging columns where they are. It moves the cells on
    // screen itself, so no row is made again for the offset.
    private readonly HorizontalPan _diffPan;
    // The comparison the line width was measured for, so it is measured once per file.
    private string _diffLongestFor = "";

    private readonly Ref<Element> _diffBodyRef = new();

    // Find in the diff. Two lanes in split mode, one in unified — see BindDiffSearch.
    private readonly FindBar _diffFind;
    // What the diff search was last bound to: Build runs on every repaint, and rebinding
    // unguarded would rescan the whole file every frame.
    private object? _diffFindKey;

    private Element BuildDiffPane(string path, GitFileDiff? diff, DiffInteract? interact = null)
    {
        var col = Flex.Column(gap: 0).FlexGrow(1);

        var header = Flex.Row(gap: 10).AlignItems(AlignItems.Center).FlexShrink(0)
            .Padding(new Thickness(8, 12, 8, 12))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
        // Selectable: the path is the one thing in this pane a reader regularly wants out of
        // the app — into a terminal, a chat, a bug report — and reaching for the row's
        // context menu to copy the whole path is a detour when only part of it is wanted.
        // Keyed so the label reconciles as itself; a drag-selection lives on the element.
        var pathLabel = Ui.Mono(path.Length > 0 ? path : "—", 12f, Nocturne.Text)
            .Selectable().FlexGrow(1).FlexShrink(1).OverflowMode(TextOverflow.Ellipsis).MaxLines(1);
        pathLabel.Key = "diff-path";
        pathLabel.TabIndex = -1;   // as the code's labels are (DiffCodeCell): a click focuses it
        header.AddChild(pathLabel);
        header.AddChild(DiffModeToggle());
        header.AddChild(IgnoreWhitespaceToggle());
        // A binary file has no two texts to compare, so the external-diff button is inert
        // rather than absent — the tooltip says why. The two variants carry different keys
        // so the reconciler replaces one with the other: patched in place, the disabled
        // button would inherit the live one's click handler and still open VS Code.
        var external = diff is { IsBinary: true }
            ? Ui.DisabledIconButton(Icons.FileCode,
                "Binary file — there are no two texts for VS Code to compare")
            : Ui.IconButton(Icons.FileCode, OpenSelectedDiffExternally, $"Open in {EditorName(_settings.ExternalTools)} ({Shortcuts.Keys("diff.editor")})");
        external.Key = diff is { IsBinary: true } ? "diff-external#off" : "diff-external";
        // Named as the live one is, the reason it is off its description: its tooltip, the reason
        // alone, is no name for what the button does.
        if (diff is { IsBinary: true })
        {
            external.AccessibleDescription = external.AccessibleName;
            external.AccessibleName = $"Open in {EditorName(_settings.ExternalTools)}";
        }
        header.AddChild(external.FlexShrink(0));
        header.AddChild(Ui.IconButton(Icons.ArrowsOut, ToggleDiffFullscreen, "Fullscreen diff (F11)").FlexShrink(0));
        col.AddChild(header);
        if (_diffFind.IsOpen)
        {
            var bar = _diffFind.Build();
            // Keyed so it reconciles as itself: a keyless element that comes and goes
            // inherits the retained caret and focus of whatever last held its slot.
            bar.Key = "diff-find";
            col.AddChild(bar);
        }

        // Interactive staging: an action bar appears while lines are selected, plus
        // a one-line hint when nothing is selected yet (so the affordance is discoverable).
        // A binary file has no lines to click, so it gets neither.
        if (interact != null && diff is { IsBinary: false })
        {
            if (_stageSel.Count > 0)
                col.AddChild(BuildStageActionBar(diff, interact));
            else
                col.AddChild(BuildStageHint(interact));
        }
        else if (diff is { IsBinary: false } && View == JunctionView.Changes && !_changeSelConflicted
                 && _settings.Git.IgnoreWhitespace)
        {
            // Explain the missing affordance rather than just dropping it.
            col.AddChild(Flex.Row(gap: 6).FlexShrink(0).AlignItems(AlignItems.Center)
                .Padding(new Thickness(5, 12, 5, 12))
                .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0))
                .Children(
                    Ui.Mono("W", 11f, Nocturne.Accent300),
                    Text.New("Ignoring whitespace — line staging is off (this view no longer matches the file exactly)")
                        .FontSize(10.5f).TextColor(Nocturne.On(0.45))));
        }

        col.AddChild(BuildDiffBody(path, diff, interact));
        // Reviewing: the pending strip while a review is being written, and the key legend.
        if (ReviewRowsActive && _review is { } review && diff is { IsBinary: false })
        {
            if (review.ReviewMode) col.AddChild(BuildPendingStrip(review));
            col.AddChild(BuildReviewLegend());
        }
        return col;
    }

    /// <summary>
    /// What goes under the diff header. Three bodies share the slot, and which one applies
    /// is decided in one place so the pane, the fullscreen overlay, split and unified all
    /// agree: an image comparison, a binary summary, or the scrolling text diff.
    ///
    /// <para>Only the last of the three reaches <see cref="HighlightForCurrent"/>, so a
    /// binary blob is never handed to the tokenizer.</para>
    /// </summary>
    private Element BuildDiffBody(string path, GitFileDiff? diff, DiffInteract? interact = null)
    {
        // Images have no textual diff (git reports "Binary files … differ"), so they
        // get a before/after view instead of the empty "No textual changes" pane.
        if (IsImagePath(path) && BuildImageDiffBody(path) is { } imagePane)
            return imagePane;
        // A file of a commit read a file at a time whose patch is on its way, with no diff of the
        // commit to keep on screen meanwhile (CommitPane keeps the last one when there is), or a file
        // of a working tree read in part whose diff is (ChangePatchLoading).
        if (diff is null && (CommitPatchLoading(path) || ChangePatchLoading(path)))
            return Box.New().FlexGrow(1)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Children(Text.New("Loading…").FontSize(13f).TextColor(Nocturne.On(0.45)));
        // Every other binary — archive, font, PDF, compiled output — says it differs and
        // by how much, and stops there.
        if (diff?.Binary is { } binary)
            return BuildBinaryDiffBody(path, binary);
        return BuildDiffScroll(diff, interact);
    }

    private Element BuildStageHint(DiffInteract it) =>
        Flex.Row(gap: 6).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(5, 12, 5, 12))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0))
            .Children(
                Ui.Icon(Icons.CheckSquare, 11f, Nocturne.On(0.4)),
                Text.New(it.Staged
                        ? "Click a line or hunk header to unstage part of this file"
                        : "Click a line or hunk header to stage or discard part of this file")
                    .FontSize(10.5f).TextColor(Nocturne.On(0.4)));

    private Element DiffModeToggle()
    {
        // FlexShrink(0) so the toggle keeps its size as the diff pane narrows (the
        // header path ellipsizes to absorb the shrink instead of the buttons
        // overlapping); compact windows drop the labels to icon-only.
        var seg = Flex.Row(gap: 2).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(2))
            .Background(Nocturne.Surface)
            .BorderColor(Nocturne.Divider).BorderWidth(1f)
            .CornerRadius(Nocturne.RadiusRow);
        // The key each button answers to is in its tooltip. Unified and Split share one —
        // S moves between them — the way the Branches tree/list pair shares T.
        seg.AddChild(DiffModeButton("Unified", Icons.Rows, !_diffSplit, () => SetDiffSplit(false), Shortcuts.Keys("diff.split")));
        seg.AddChild(DiffModeButton("Split", Icons.Columns, _diffSplit, () => SetDiffSplit(true), Shortcuts.Keys("diff.split")));
        seg.AddChild(DiffModeButton("Wrap", Icons.Rows, _diffWrap, ToggleDiffWrap, Shortcuts.Keys("diff.wrap")));
        return seg;
    }

    private void SetDiffSplit(bool split)
    {
        if (_diffSplit == split) return;
        _diffSplit = split;
        Persist();
        MarkDirty();
    }

    private void ToggleDiffFullscreen()
    {
        _diffFull = !_diffFull;
        MarkDirty();
    }

    /// <summary>Whether a diff pane is on screen to be toggled — docked in Commit or
    /// Changes, or filling the window. What gates the view keys below, so that S, W and I
    /// stay free letters everywhere else.</summary>
    private bool DiffOnScreen => _diffFull || View is JunctionView.Commit or JunctionView.Changes;

    /// <summary>Puts a diff on screen for the palette's diff commands, which can be run from
    /// anywhere: a toggle applied to a view showing no diff would look like nothing
    /// happening. Whichever diff view is already up is left alone.</summary>
    private void ShowDiffView()
    {
        if (!DiffOnScreen) SetView(JunctionView.Commit);
    }

    /// <summary>
    /// The diff pane's view toggles as keys: <c>s</c> moves between unified and split,
    /// <c>w</c> wraps long lines or lets them scroll sideways, <c>i</c> ignores whitespace
    /// changes, <c>F11</c> fills the window (Esc also leaves). Bare letters, like the other
    /// per-view keys in this app — which is why they are gated on a diff actually being on
    /// screen, and why they must not grow a Ctrl variant without being intercepted ahead of
    /// the per-view handlers (see <c>HandleKeyDown</c>).
    ///
    /// <para><c>i</c> rather than the <c>w</c> its button is drawn with: that <c>w</c> is
    /// git's own <c>-w</c> notation, and the key was already spoken for by wrapping. Both
    /// buttons name their key in their tooltip so the two are told apart where they sit.</para>
    /// </summary>
    private bool HandleDiffViewKey(KeyDownEvent e)
    {
        if (!DiffOnScreen) return false;
        if (Shortcuts.Pressed("diff.split", e)) { SetDiffSplit(!_diffSplit); return true; }
        if (Shortcuts.Pressed("diff.wrap", e)) { ToggleDiffWrap(); return true; }
        if (Shortcuts.Pressed("diff.whitespace", e)) { ToggleIgnoreWhitespace(); return true; }
        if (Shortcuts.Pressed("diff.fullscreen", e)) { ToggleDiffFullscreen(); return true; }
        return false;
    }

    // "Ignore whitespace" (git --ignore-all-space). Lit while active; the tooltip
    // names the staging trade-off, since a -w diff can't produce appliable patches.
    private Element IgnoreWhitespaceToggle()
    {
        bool on = _settings.Git.IgnoreWhitespace;
        var b = Flex.Row(gap: 0).Width(30).Height(30).FlexShrink(0)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .CornerRadius(Nocturne.RadiusSm)
            .BorderColor(on ? Nocturne.Accent : Nocturne.Divider).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .Tooltip(on
                ? $"Ignoring whitespace ({Shortcuts.Keys("diff.whitespace")}) — line staging is off while active"
                : $"Ignore whitespace changes ({Shortcuts.Keys("diff.whitespace")})");
        if (on) b.Background(Nocturne.Alpha(Nocturne.Accent, 0.14));
        b.AddChild(Ui.Mono("W", 12f, on ? Nocturne.Accent300 : Nocturne.On(0.55)));
        b.Key = "ws-toggle" + (on ? "#on" : "");
        b.OnClick(e => { e.StopPropagation = true; ToggleIgnoreWhitespace(); });
        if (!on) b.HoverBg(Nocturne.Alpha(Nocturne.Text, 0.07), Color.Transparent);
        return b;
    }

    private void ToggleIgnoreWhitespace()
    {
        _settings.Git.IgnoreWhitespace = !_settings.Git.IgnoreWhitespace;
        _stageSel.Clear();     // a -w diff's lines aren't stageable; drop any picks
        Persist();
        RefreshAll();          // diff loaders re-key on the flag and reload
    }

    private Element DiffModeButton(string label, string glyph, bool active, Action onClick, string key)
    {
        var fg = active ? Nocturne.Accent : Nocturne.On(0.58);
        var b = Flex.Row(gap: 5).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(4, 9, 4, 9)).CornerRadius(5f).Cursor(CursorType.Pointer)
            .Tooltip($"{label} ({key})");
        // An outline, not a border: these size to their content, so a border on the active
        // one would make it 2px wider and slide every button beside it. Layout never reads
        // an outline.
        if (active) b.Background(Nocturne.Bg).Outline(1f, Nocturne.Accent);
        b.AddChild(Ui.Icon(glyph, 12f, fg));
        if (!_compactChrome)
            b.AddChild(Text.New(label).FontSize(11.5f).FontWeight(FontWeight.Medium).TextColor(fg));
        else
            b.AccessibleName(label);   // icon-only: named as the labelled one reads (a tooltip is no name), as Ui.IconButton names its buttons
        b.OnClick(e => { e.StopPropagation = true; onClick(); });
        return b;
    }

    /// <summary>The height of one unwrapped diff row. Follows the code size rather than
    /// being a number of its own, so raising the font does not crowd the lines: the ten
    /// units above and below the glyphs are the padding the design chose at 12.</summary>
    private float DiffRowHeight => MathF.Round(DiffCodeSize) + 10f;

    /// <summary>Size and family for every body of code in the app — the diff, the file
    /// viewer, the blame text. Both are settings; the defaults are what they always were.</summary>
    private float DiffCodeSize => _settings.Appearance.CodeFontSize;
    internal string CodeFont =>
        string.IsNullOrWhiteSpace(_settings.Appearance.CodeFont) ? Fonts.Mono : _settings.Appearance.CodeFont;

    /// <summary>A line of code in the user's chosen face and size.</summary>
    private TextElement CodeText(string text, Color color) =>
        Text.New(text).FontFamily(CodeFont).FontSize(DiffCodeSize).TextColor(color);

    // ── Tabs ─────────────────────────────────────────────────────────────
    // The diff draws and measures tabs expanded to the width Options › Code & diff says;
    // the model keeps the tabs, so a copy and the search still see the line as git has it.
    // A syntax or search span is an offset into the original line, so it is moved by the
    // spaces the tabs before it became.

    private int TabWidth => Math.Clamp(_settings.Appearance.TabWidth, 1, 16);

    private string ExpandTabs(string text)
    {
        if (text.IndexOf('\t') < 0) return text;
        int w = TabWidth;
        var sb = new System.Text.StringBuilder(text.Length + 16);
        int col = 0;
        foreach (var c in text)
        {
            if (c == '\t') { int n = w - col % w; sb.Append(' ', n); col += n; }
            else { sb.Append(c); col++; }
        }
        return sb.ToString();
    }

    private IReadOnlyList<HultUI.Core.Rendering.TextSpan>? RemapSpans(IReadOnlyList<HultUI.Core.Rendering.TextSpan>? spans, string original)
    {
        if (spans is null || spans.Count == 0 || original.IndexOf('\t') < 0) return spans;
        // map[i] = where original index i lands in the expanded text; map[Length] = its end.
        var map = new int[original.Length + 1];
        int w = TabWidth, col = 0;
        for (int i = 0; i < original.Length; i++)
        {
            map[i] = col;
            col += original[i] == '\t' ? w - col % w : 1;
        }
        map[original.Length] = col;
        var moved = new HultUI.Core.Rendering.TextSpan[spans.Count];
        for (int i = 0; i < spans.Count; i++)
        {
            var s = spans[i];
            int start = map[Math.Clamp(s.Start, 0, original.Length)];
            int end = map[Math.Clamp(s.End, 0, original.Length)];
            moved[i] = s with { Start = start, Length = Math.Max(0, end - start) };
        }
        return moved;
    }

    /// <summary>Drops everything measured in the old code face: the per-row heights of a
    /// wrapped diff, the width of its longest line, and the monospace advance the wrap
    /// shortcut leans on. Called when the family or the size changes — none of those caches
    /// is keyed on the font, because until now it could not change.</summary>
    private void InvalidateCodeMetrics()
    {
        _diffHeightShape = (false, false, -1f, -1, -1);
        _diffHeights = [];
        _diffLongestFor = "";
        _diffMonoAdvance = -1f;
        _diffMonoLineHeight = 0f;
        _diffNumberTop = -1f;
    }

    /// <summary>Whether a line too wide for its column wraps rather than scrolling sideways.
    /// The two are alternatives: wrapping means every line is visible in full, so there is
    /// nothing left to scroll to. Session state, like the split/unified choice beside it.</summary>
    private bool _diffWrap;

    private void ToggleDiffWrap()
    {
        _diffWrap = !_diffWrap;
        _diffPan.Reset();   // the other mode's sideways offset means nothing in this one
        Persist();
        MarkDirty();
    }

    // Row heights for the wrapped body, and the shape they were measured under. Wrapped rows
    // have no common height, so the list is given a per-row height instead of one number.
    private float[] _diffHeights = [];
    private float _diffCodeWidth;   // the code column, which is what wrapped text wraps into

    /// <summary>The code label for a diff line, wrapped or clipped to one line and panned.
    /// Wrapping and sideways scrolling are alternatives, so a wrapped line takes neither the
    /// one-line clip nor the panning cell.</summary>
    private Element DiffCodeCell(TextElement label, float padX)
    {
        // Wrapped, the cell takes what the fixed columns leave and nothing more. A definite
        // basis is what says so: with the default `auto` the item is sized to its own content
        // first, and the content width of a line holding one unbreakable token is that token — a
        // minified bundle, a base64 blob, a long hash. The label then grew to a thousand
        // pixels inside a three-hundred-pixel column, wrapped its text at the width it had
        // taken rather than the one on screen, and let the pane clip the overflow. The row
        // was the right height for the wrap nobody could see.
        //
        // The basis is the width the label will have, the code width the rows' heights were
        // measured at plus the label's padding, and only the label grows or shrinks (the fixed
        // columns do not), so it takes what they leave as a zero basis did. Not zero: an item
        // is measured at its basis before it grows, and at zero width a wrapped line is laid out
        // a word to a line, its most expensive layout (~20 KB for a line of 290 characters).
        // That layout lived in the text pipeline's layout cache only while the rows a build
        // measures left room for it: once a resize's build measured 400 wrapped rows just
        // before the frame (LeadWrappedDiffWidth), the frame laid the rows on screen out at zero
        // width again, 372 KB a step (plan 17 round 14). At the code width the measure is the
        // layout the build made for the row's height. A row kept over a width change is given the
        // new basis (RebaseCodeLabels).
        // Out of the Tab order (plan 17 round 22): a selectable label is a Tab stop, so Tab from
        // the diff's list walked the code a line a Tab, and since Tab reveals what it focuses
        // (8869e7a7) scrolled the diff to each, 11.6 KB a Tab. A click still focuses a label, so
        // a drag selects and Ctrl+C copies; the keys reach the code through the list.
        label.TabIndex = -1;
        if (_diffWrap) return label.FlexGrow(1).FlexShrink(1).FlexBasis(CodeBasis(_diffCodeWidth, padX));
        return _diffPan.Cell(label.MaxLines(1).OverflowMode(TextOverflow.Clip).FlexGrow(1));
    }

    /// <summary>A wrapped code label's flex basis: the code width plus the label's padding.</summary>
    private static Dimension CodeBasis(float codeWidth, float padX) => Dimension.Px(Math.Max(0, codeWidth + padX));

    /// <summary>
    /// Gives the wrapped code labels of the rows on screen, made at <paramref name="was"/>, the basis
    /// <paramref name="now"/> a row made now gets (<see cref="DiffCodeCell"/>), so a kept row lays out
    /// as a new one does.
    /// </summary>
    /// <remarks>
    /// A kept row with its old basis is laid out at it and then grows or shrinks into the column, and
    /// that is not the same: a shrinking item stops at its content's min-content width, so a line of
    /// one unbreakable token stayed as wide as the old column in a narrowed one; and the label was
    /// measured at the old width first, a text layout the build's heights had not just made, which a
    /// split diff of long tokens laid out again on every step (plan 17 round 15: 465 → 779 KB a step).
    /// A few elements a row; nothing is made (only the selectable labels, the code, have their flex style read).
    /// </remarks>
    private static void RebaseCodeLabels(Element e, Dimension was, Dimension now)
    {
        if (e is TextElement { Selectable: true } && e.Flex.FlexBasis == was)
        {
            e.Flex.FlexBasis = now;
            e.MarkLayoutDirty();
            return;
        }
        var children = e.Children;
        for (int i = 0; i < children.Count; i++) RebaseCodeLabels(children[i], was, now);
    }

    /// <summary>
    /// The file's colours moved and nothing else a row shows did (they landed after the rows' first
    /// frame, or a working-tree event brought others): the code labels of the rows on screen take the
    /// spans a row made now would give them, and the list keeps its rows. A label knows its row and
    /// lane by its selection group and index (<see cref="UnifiedRow"/>, <see cref="SplitHalf"/>).
    /// </summary>
    /// <remarks>
    /// Colours are paint: a label given spans that only colour marks itself for paint, so nothing is
    /// made or measured. Until plan 17 round 17 the landing made every row on screen again: a Commit
    /// view file's first visit (headless, 1,440×900) made 68 rows and 499 text measures in two
    /// frames, the landing's frame alone 34 rows, 249 measures and 335–347 KB; now 34 rows, 250
    /// measures, and 80–94 KB for the landing. A label whose old or new spans change its face
    /// (weight, slant, size, family) would break its lines elsewhere: its row is made again, as
    /// before. Kept rows also keep what is focused in them, a review row's control.
    /// </remarks>
    private void RecolourKeptRows(VirtualListElement<DiffRow> list, IReadOnlyList<DiffRow> rows)
    {
        List<int>? remake = null;
        var onScreen = list.Children;
        for (int i = 0; i < onScreen.Count; i++) RecolourCodeLabels(onScreen[i], rows, ref remake);
        if (remake is null) return;
        foreach (var row in remake) list.InvalidateRow(row);
    }

    private void RecolourCodeLabels(Element e, IReadOnlyList<DiffRow> rows, ref List<int>? remake)
    {
        if (e is TextElement label)
        {
            if (!label.Selectable || label.SelectionGroup is not { } group) return;
            int lane = ReferenceEquals(group, _diffGroupRight) ? 1 : 0;
            if (lane == 0 && !ReferenceEquals(group, _diffGroupUnified) && !ReferenceEquals(group, _diffGroupLeft)) return;
            int index = label.SelectionIndex;
            if ((uint)index >= (uint)rows.Count) return;
            var r = rows[index];
            var line = r.Type switch
            {
                DiffRowType.Unified => r.Line,
                DiffRowType.Split => lane == 0 ? r.Left : r.Right,
                _ => null,
            };
            // A blank split half draws no spans, whatever the colours.
            if (line is null) return;
            var spans = RemapSpans(FoundIn(_diffRows!.SpansOf(r, line), r.Index, lane, line.Content), line.Content);
            if (ChangesFace(label.Spans) || ChangesFace(spans)) (remake ??= []).Add(index);
            else label.Spans = spans;
            return;
        }
        var children = e.Children;
        for (int i = 0; i < children.Count; i++) RecolourCodeLabels(children[i], rows, ref remake);
    }

    private static bool ChangesFace(IReadOnlyList<HultUI.Core.Rendering.TextSpan>? spans)
    {
        if (spans is null) return false;
        for (int i = 0; i < spans.Count; i++)
            if (spans[i].IsMetricAffecting) return true;
        return false;
    }

    /// <summary>Times every row's height was measured (<see cref="RebuildDiffHeights"/>), for tests.</summary>
    internal int DiffHeightPasses { get; private set; }

    // Review is the review's height version, so a card opening or a composer appearing
    // measures the rows again; -1 when no review is on.
    private (bool Wrap, bool Split, float Width, int Rows, int Review) _diffHeightShape = (false, false, -1f, -1, -1);

    /// <summary>
    /// The height of every row at the current width, measured once per change of shape rather
    /// than per frame. Unwrapped every row is <see cref="DiffRowHeight"/> and the list is told
    /// so directly; this only runs when wrapping, or when the review's cards are among the rows.
    /// </summary>
    private void RebuildDiffHeights(IReadOnlyList<DiffRow> rows, float codeWidth)
    {
        DiffHeightPasses++;
        var heights = new float[rows.Count];
        var style = TextMeasure.StyleFor(DiffCodeSize, CodeFont);
        float cardText = CardTextWidth;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Type == DiffRowType.Hunk) { heights[i] = DiffRowHeight; continue; }
            if (r.Type is DiffRowType.Thread or DiffRowType.Composer or DiffRowType.Section) { heights[i] = ReviewRowHeight(r, cardText); continue; }
            if (!_diffWrap) { heights[i] = DiffRowHeight; continue; }
            float text = r.Type == DiffRowType.Split
                ? Math.Max(WrappedHeight(ExpandTabs(r.Left?.Content ?? ""), style, codeWidth),
                           WrappedHeight(ExpandTabs(r.Right?.Content ?? ""), style, codeWidth))
                : WrappedHeight(ExpandTabs(r.Line?.Content ?? ""), style, codeWidth);
            // The label carries its padding above and below it.
            heights[i] = Math.Max(DiffRowHeight, text + 2f * CodePadY);
        }
        _diffHeights = heights;
    }

    // Same shortcut Vesper's comparison uses: the code font is monospace, so a short enough
    // line certainly fits on one line and needs no shaping to find that out. Anything else,
    // and anything outside printable ASCII, is measured properly — a height that disagrees
    // with what the row lays out to is a clipped row, not a slow one.
    private float _diffMonoAdvance = -1f;
    private float _diffMonoLineHeight;

    private float WrappedHeight(string? text, ResolvedInheritedStyle style, float width)
    {
        text ??= "";
        EnsureDiffMonoMetrics(style);
        if (_diffMonoAdvance > 0f && width > 0f && IsPlainAscii(text)
            && (text.Length + 1) * _diffMonoAdvance <= width)
            return _diffMonoLineHeight;
        return TextMeasure.MeasureWrapped(text, style, width).Height;
    }

    private static bool IsPlainAscii(string text)
    {
        foreach (var c in text) if (c < ' ' || c > '~') return false;
        return true;
    }

    private void EnsureDiffMonoMetrics(ResolvedInheritedStyle style)
    {
        if (_diffMonoAdvance >= 0f) return;
        float advance = TextMeasure.MeasureWidth("M", style);
        if (advance <= 0f) { _diffMonoAdvance = 0f; return; }
        foreach (var c in " iMW0(_~lI'")
            if (Math.Abs(TextMeasure.MeasureWidth(c.ToString(), style) - advance) > 0.01f)
            { _diffMonoAdvance = 0f; return; }
        if (Math.Abs(TextMeasure.MeasureWidth("MM", style) - advance * 2f) > 0.01f)
        { _diffMonoAdvance = 0f; return; }
        _diffMonoLineHeight = TextMeasure.MeasureWrapped("M", style, advance * 4f).Height;
        if (_diffMonoLineHeight <= 0f) { _diffMonoAdvance = 0f; return; }
        _diffMonoAdvance = advance;
    }

    // Where a row's numbers start below its top; -1 until measured in the code face.
    private float _diffNumberTop = -1f;

    /// <summary>
    /// How far below a row's top its line numbers start, wrapped or not: their baseline on the code's
    /// first line, whose label starts <see cref="CodePadY"/> down. The numbers have their own face and
    /// size, so the two baselines are measured rather than their tops matched. Once per code face
    /// and size (<see cref="InvalidateCodeMetrics"/>).
    /// </summary>
    private float NumberTop()
    {
        if (_diffNumberTop >= 0f) return _diffNumberTop;
        if (TextMeasure.Context is not { } ctx) return CodePadY;
        float code = ctx.MeasureFirstBaseline("0", TextMeasure.StyleFor(DiffCodeSize, CodeFont), float.PositiveInfinity, 1);
        float number = ctx.MeasureFirstBaseline("0", TextMeasure.StyleFor(DiffNumberSize, Fonts.Mono), float.PositiveInfinity, 1);
        return _diffNumberTop = Math.Max(0f, CodePadY + code - number);
    }

    // Thread, Composer and Section are the review's rows (JunctionApp.Review): a thread card
    // under the line it anchors to, the composer under the end of its range, and the header
    // of the outdated threads listed after the diff.
    private enum DiffRowType : byte { Hunk, Unified, Split, Thread, Composer, Section }

    /// <summary>What the review's caret and range make of a line row: its gutter lit, its
    /// background banded. Part of the row, so a caret move changes the two rows it moves
    /// between and the list makes those again and keeps the rest.</summary>
    [Flags]
    private enum ReviewMark : byte { None = 0, Caret = 1, InRange = 2 }

    private sealed record DiffRow
    {
        public DiffRowType Type { get; init; }
        /// <summary>Position in the flattened list — what a cross-line selection is anchored to.</summary>
        public int Index { get; init; }
        /// <summary>Position among the line rows alone, before the review's cards are woven
        /// in — what the caret and the range are held as. A card carries the index of the
        /// line it follows.</summary>
        public int LineIndex { get; init; } = -1;
        /// <summary>Where this line sits for GitLab: side, numbers, line code. Only while reviewing.</summary>
        public ReviewLine? Review { get; init; }
        public ThreadView? Thread { get; init; }
        /// <summary>The review's caret and range on this line row (see ReviewRowsFor).</summary>
        public ReviewMark Mark { get; init; }
        public string Hunk { get; init; } = "";
        public GitDiffHunk? HunkRef { get; init; }   // set on Hunk rows, for hunk-level staging
        public GitDiffLine? Line { get; init; }   // unified
        public GitDiffLine? Left { get; init; }   // split
        public GitDiffLine? Right { get; init; }
        /// <summary>Which hunk of the diff the row is in.</summary>
        public int InHunk { get; init; }
    }

    // Virtualized so large diffs keep constant row height and stay cheap — a
    // plain ScrollView over a tall column compresses its rows to fit.
    private Element BuildDiffScroll(GitFileDiff? diff, DiffInteract? interact = null)
    {
        if (diff == null || diff.Hunks.Count == 0)
            return Box.New().FlexGrow(1)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Children(Text.New(diff == null ? "Select a file" : "No textual changes")
                    .FontSize(13f).TextColor(Nocturne.On(0.45)));

        if (interact != null) SyncStageSelection(interact);

        var hl = HighlightForCurrent(diff);
        // Reviewing is unified only: GitLab's positions are one column of lines, and the
        // cards need a row to follow.
        var review = ReviewRowsActive ? _review : null;
        IReadOnlyList<DiffRow> rows = FlattenedRows(diff, _diffSplit && review is null, hl);
        // The review weaves its cards in and gives each line its position, into a list of its
        // own (the flattened rows are kept as they are for the next build), and marks the caret
        // and range on it. It reads every row, so it is the one thing that has them all made. A
        // caret or range move keeps that list and changes only the rows whose marks moved;
        // anything else weaves again.
        bool reviewMarksOnly = false;
        int reviewRemakeRow = -1;
        if (review is not null)
            rows = ReviewRowsFor(diff, _diffRows!.All(), review, out reviewMarksOnly, out reviewRemakeRow);
        BindDiffSelection(diff, rows);
        BindDiffSearch(diff, rows);

        // Decided before the list is built, and that ordering is load-bearing: WithRef points
        // the Ref at the element being *built*, which has no layout yet, and only PatchFrom
        // repoints it to the live one. Ask afterwards and DiffCodeWidth reads zero, falls
        // back to the window — several times this pane's width — and concludes there is
        // nothing to scroll, on every build forever.
        UpdateDiffPan(diff, rows.Count, interact != null);
        _diffBarBuilt = _diffPan.CanPan;

        // What a row looks like depends on three things the list cannot see: whether lines
        // wrap, which layout is showing, and — when lines wrap or the review's cards are among
        // the rows — how wide the code column is. When any of them moves the rows have to be
        // measured again and rebuilt, because a realized row is otherwise reused exactly as it was.
        float codeWidth = _diffCodeWidth;
        bool perRow = _diffWrap || review is not null;
        // The width is part of the shape only when the rows are measured at it. Unwrapped and
        // with no review every row is one line high, and the width reaches only the pan's
        // viewport, whose offset the pan moves the cells to when the column widens. A split drag
        // or a window resize then makes no row again (plan 17 round 10 step 8: a drag move
        // 159.3 → 42.0 KB, a 4 px resize step 32.1 → 20.3). -1 is no width a column has.
        var shape = (_diffWrap, _diffSplit, perRow ? codeWidth : -1f, rows.Count, review?.HeightKey ?? -1);
        // A list with no box on screen yet (the Commit or Changes view's first build, or the first
        // since it was away), or one in another place (the other view's, or the pane's for the
        // fullscreen diff), cannot tell this build its width: the window's or another list's stood
        // in, every row was measured at it, and the check after the frame built and measured them
        // all again at the width laid out (plan 17 round 16: the first wrapped Commit view at
        // 1,318 px, then 808). Such a build measures nothing; the list's first layout does, before
        // the frame is drawn (OnDiffListLaidOut). A resize or a file list drag leads the width; a
        // file switch reads the list it replaces, which is where the new one goes.
        var slot = (View, _diffFull);
        bool waitForBox = perRow && float.IsNaN(_diffWrapLead)
            && (_diffBodyRef.Current is not { IsHosted: true, Layout.AbsoluteContentBox.Width: > 0 } || _diffListSlot != slot);
        _diffListSlot = slot;
        _diffListRows = rows;
        if (_diffHeightShape != shape || _diffHeightsPending)
        {
            if (waitForBox) { _diffHeights = []; _diffHeightsPending = true; }
            else
            {
                if (perRow) RebuildDiffHeights(rows, codeWidth); else _diffHeights = [];
                _diffHeightsPending = false;
            }
            // Wrapped and with no review, a width alone changes how tall the rows are and, but
            // for its code labels' basis, nothing they show: a code label wraps into whatever
            // column it is laid out in. The rows on screen are kept, their labels take the new
            // basis, and the list gives them their new heights (plan 17 round 15: a resize step or
            // a file list drag made every row on screen again, 279 → 153 KB a 4 px step).
            bool widthOnly = _diffWrap && review is null && _diffHeightShape with { Width = shape.Item3 } == shape;
            if (_diffHeightShape == shape) { }   // only the heights were owed (a build before the list's first layout)
            else if (widthOnly && _diffBodyRef.Current is VirtualListElement<DiffRow> kept)
            {
                float pad = _diffSplit ? SplitCodePadX : UnifiedCodePadX;
                var was = CodeBasis(_diffHeightShape.Width, pad);
                var now = CodeBasis(codeWidth, pad);
                var onScreen = kept.Children;
                for (int i = 0; i < onScreen.Count; i++) RebaseCodeLabels(onScreen[i], was, now);
            }
            // Not on the first build: there is nothing realized yet to throw away, and doing
            // it mid-build disturbs the rows the very first frame lays out.
            else if (_diffHeightShape.Rows >= 0 && _diffBodyRef.Current is VirtualListElement<DiffRow> mounted)
                mounted.InvalidateRows();
            _diffHeightShape = shape;
        }

        // Key by file so each file gets its own scroll position instead of one shared
        // offset — switching files reconciles to a fresh list that starts at the top.
        var listKey = "diff:" + diff.Path;

        // The list keeps a realized row while its item is the same row (the flattened rows are
        // the same objects from build to build until what they were flattened from changes), so
        // a keystroke elsewhere in the window makes no row again. Everything else a row shows is
        // gathered here, and when any of it moves the rows on screen are made again: the staging
        // marks, find's tints, wrapping, the code face, size and tab width, the colour scheme, the
        // file's colours. Not the sideways offset: the pan moves the code cells on screen itself,
        // and a step made every row on screen again (plan 17 round 21: 250 KB and 240 elements a
        // step in a real window, 8 KB and none now). The review's cards read its composer and
        // threads, so while reviewing the rows are made again on every build that wove them
        // again; a caret or range move only changes the marks of the line rows it moved
        // between, which their items carry. Typing in a comment makes no row; a move of its
        // formatting bar's buttons changes the one card holding its editor, made again alone. A
        // find step changes the row the current match left and the row it reached. The file's
        // colours landing changes what the code labels draw and nothing else: the rows on screen
        // are kept and their labels take the new spans (RecolourKeptRows).
        var rowShape = new DiffRowShape(rows, hl, interact, _diffWrap, CodeFont, DiffCodeSize, TabWidth,
            Nocturne.Theme, DiffFindShape(), Ui.DisplayScale);
        // Only the list this build patches: another file's list is replaced, rows and all.
        var mountedList = _diffBodyRef.Current is VirtualListElement<DiffRow> { Key: { } k } m && k == listKey ? m : null;
        var hit = DiffFindHit();
        // First: the staging snapshot is brought up to date on every build, whatever else moved.
        bool remakeAll = DiffStageSelectionChanged() || (review is not null && !reviewMarksOnly);
        if (!remakeAll && rowShape != _diffRowShape && rowShape with { Highlight = _diffRowShape.Highlight } == _diffRowShape)
        {
            if (mountedList is not null) RecolourKeptRows(mountedList, rows);
            _diffRowShape = rowShape;
        }
        if (remakeAll || rowShape != _diffRowShape)
        {
            mountedList?.InvalidateRows();
            _diffRowShape = rowShape;
        }
        else
        {
            if (reviewRemakeRow >= 0) mountedList?.InvalidateRow(reviewRemakeRow);
            if (hit != _diffHit)
            {
                mountedList?.InvalidateRow(_diffHit.Line);   // -1 does nothing
                mountedList?.InvalidateRow(hit.Line);
            }
        }
        _diffHit = hit;

        var list = VirtualListElement<DiffRow>.New()
            .ItemHeight(DiffRowHeight)
            .Items(rows)
            // No list selection: `selected` is always false, and a row is its item alone.
            .RenderWith((r, _) => RenderDiffRow(r, interact))
            // Named for assistive technology by what each row says ("added, line 12: …").
            // Unset, every row was read out as the DiffRow record's ToString().
            // The review's label reads its item alone: one delegate, so the list keeps each
            // row's label while the row is the same (a new one each build dropped them all).
            .AccessibleItemLabel(review is null ? _diffRows!.Label : _reviewRowLabel ??= DiffRowLabel)
            .FlexGrow(1)
            .Background(Nocturne.Bg);
        // Unwrapped every row is the same height and the list does its own arithmetic; only
        // wrapping, and the review's cards, need the measured index.
        if (perRow)
            list.RowHeights((_, i) => i < _diffHeights.Length ? _diffHeights[i] : DiffRowHeight);
        list.Key = listKey;
        // Named for what it holds: a reader entering it heard "list" and nothing more.
        list.AccessibleName = "Diff";
        // Focusable so clicking the diff lets arrow / page / home / end scroll it.
        // KeyboardScroll handles those (and leaves chorded keys to the app, so
        // Ctrl+↑/↓ commit stepping still works while the diff has focus). Not while
        // reviewing: there the arrows are the caret's, and revealing the caret scrolls.
        list.IsFocusable = true;
        list.TabIndex = 0;
        if (review is null) list.KeyboardScroll();
        list.On<KeyDownEvent>(DiffPaneKey);
        // A range drag released off the rows — over the scrollbar, the gutter's padding —
        // still ends in the composer.
        if (review is { } rv)
            list.On<PointerUpEvent>(_ => { if (rv.Dragging) { rv.Dragging = false; OpenComposer(rv); } });
        // Measured rows are fitted to the width the list is laid out at, in the frame that lays it
        // out. Only then: the first listener turns the framework's layout watching on for the rest
        // of the process.
        if (perRow) list.OnLayoutChanged(_diffListLaidOut ??= OnDiffListLaidOut);
        list.WithRef(_diffBodyRef);
        // The list's content is exactly as wide as its viewport, so it cannot scroll sideways
        // itself: it is told who does, and the wheel's sideways motion (a trackpad swipe, or
        // Shift+wheel) and the middle-click autoscroll's both go to the pan.
        list.ScrollSidewaysWith(_diffPan);

        if (!_diffBarBuilt) return list;

        var col = Flex.Column(gap: 0).FlexGrow(1);
        col.AddChild(list);
        col.AddChild(_diffPan.Scrollbar(Nocturne.Surface, Nocturne.Neutral700, Nocturne.Divider));
        return col;
    }

    // Whether the last build included the scrollbar.
    private bool _diffBarBuilt;

    // The diff list's content width the last time it was laid out; 0 before it ever was.
    // UpdateDiffPan's fallback for a build that finds the list without a layout.
    private float _diffLaidOutWidth;

    // What the number / sign / staging-mark columns took in the last build. Kept so the
    // layout hook and the check after the frame can redo the same arithmetic against the width
    // the body ended up with, rather than reconstructing the column model a second time and
    // drifting from it.
    private float _diffFixedCols;

    // The horizontal padding a code label carries, and the hairline between the two halves
    // in split mode. Named rather than written twice, because the row builder and the height
    // measurement have to agree about them exactly: text measured at a width the label never
    // has wraps into fewer lines than it draws into, and the row is then a line too short and
    // the overflow lands on the row below. That is a `sometimes`, not an always — it only
    // shows when those few pixels are what a line needed to fit.
    private const float UnifiedCodePadX = 14f;
    private const float SplitCodePadX = 10f;
    private const float SplitDividerWidth = 1f;

    // The padding above and below a code label: the row heights count it, and a wrapped row's
    // numbers and sign sit on the line it starts.
    private const float CodePadY = 2f;

    // The line numbers' size, in the chrome's monospace face whatever the code's are.
    private const float DiffNumberSize = 11f;

    /// <summary>The width text actually wraps into in one code column of a body
    /// <paramref name="body"/> pixels wide — what the fixed columns leave over, halved in
    /// split mode, less the label's own padding, which is part of the column and not room
    /// the text can use.</summary>
    private float CodeWidthFor(float body) => _diffSplit
        ? Math.Max(0, (body - _diffFixedCols - SplitDividerWidth) / 2 - SplitCodePadX)
        : Math.Max(0, body - _diffFixedCols - UnifiedCodePadX);

    // The rows the list on screen was built with, for its layout hook to measure, and where it
    // was built: the view, and whether as the fullscreen diff.
    private IReadOnlyList<DiffRow>? _diffListRows;
    private (JunctionView View, bool Full) _diffListSlot;

    // A build left the rows' heights to the list's first layout (it had no box to read).
    private bool _diffHeightsPending;

    // A row a reveal asked for while the heights were owed; -1 for none.
    private int _diffRevealHeld = -1;

    private Action<LayoutChangedEvent>? _diffListLaidOut;

    /// <summary>How far the width a resize or a drag led the rows to may be from the one laid out
    /// and still be it: the float error of adding and taking away widths (a 150 % window is
    /// 1,440.6666 logical px wide), far below a width a line wraps differently at.</summary>
    private const float LedWidthError = 0.01f;

    /// <summary>
    /// The diff list was laid out at a new size (its <c>OnLayoutChanged</c>, after the frame's
    /// layout and before it is drawn): rows measured at another code width, or owed by a build
    /// that had no box to read, are measured at the width laid out, and the list takes them in
    /// this frame's layout.
    /// </summary>
    /// <remarks>
    /// <para>Heights come from measuring each line at the code width, so a width guessed too
    /// wide measures fewer lines than the row goes on to draw, and the overflow lands on top of
    /// the next row. A build measures at the width the list has, or at the one a window resize
    /// or a move of the file list beside it leads to (<see cref="LeadWrappedDiffWidth"/>,
    /// <see cref="LeadWrappedDiffSplit"/>), and a resize or a drag step that builds nothing
    /// measures at its lead before the layout (<see cref="FitWrappedDiffInPlace"/>); this is the
    /// check that finds nothing to do when that was right, and the first measure of a list with no
    /// box yet. The rows on screen are kept:
    /// their code labels take the new basis, as a build's would, or with the review's cards
    /// they are made again.</para>
    /// <para>Until plan 17 round 16 this ran after the frame and asked for another build. The
    /// first wrapped Commit view measured its rows at the window's width (1,318 px against the
    /// 808 laid out), drew a frame at those heights, and built and measured again: 7 builds and
    /// 401 line measures against 3 and 201. The pan's viewport and the scrollbar's presence,
    /// which only an unwrapped diff has, are still followed after the frame
    /// (<see cref="FollowDiffWidth"/>): a scrollbar that comes or goes is a build.</para>
    /// </remarks>
    private void OnDiffListLaidOut(LayoutChangedEvent e)
    {
        if (!e.SizeChanged) return;
        if (_diffBodyRef.Current is not VirtualListElement<DiffRow> { IsHosted: true } list) return;
        FitDiffRows(list, list.Layout.AbsoluteContentBox.Width);
    }

    /// <summary>
    /// A width change that crosses no breakpoint, a window resize step or a move of the file
    /// list's splitter beside a wrapped diff (or one with a review's cards), builds nothing: the
    /// rows are measured at the width the change leads the list to (<paramref name="body"/>) and
    /// fitted in place before the frame is laid out, as the list's layout hook would fit them
    /// after it, and the frame lays the list out once, at its new heights. Only from a width the
    /// check after the frame saw (<see cref="DiffLaidOutAsSeen"/>): otherwise the layout hook
    /// measures, in the same frame.
    /// </summary>
    /// <remarks>
    /// Until plan 17 round 16 each such step built the view for the rows' heights (156–164 KB a
    /// step of jrepo's Commit view in a real window), where Vesper Commander's wrapped reader fits
    /// its rows in place (FitWrappedRowsInPlace). Nothing else the view shows reads the width: an
    /// unwrapped diff's resize builds nothing either, and the pan follows the width after the frame.
    /// </remarks>
    private void FitWrappedDiffInPlace(float body)
    {
        if (_diffHeightsPending || _diffLaidOutWindowWidth <= 0 || !DiffLaidOutAsSeen()) return;
        if (_diffBodyRef.Current is VirtualListElement<DiffRow> list) FitDiffRows(list, body);
    }

    /// <summary>Measures the rows at the code width of a body <paramref name="body"/> pixels wide,
    /// when they were measured at another (or owed), and fits <paramref name="list"/>'s rows to
    /// them: kept rows' code labels take the new basis, or with the review's cards the rows are
    /// made again, and the list takes the new heights in its next layout.</summary>
    private void FitDiffRows(VirtualListElement<DiffRow> list, float body)
    {
        if (_diffListRows is not { } rows) return;
        bool review = ReviewRowsActive;
        if (!(_diffWrap || review)) return;
        if (body <= 0) return;
        float codeWidth = CodeWidthFor(body);
        if (!_diffHeightsPending && MathF.Abs(codeWidth - _diffHeightShape.Width) <= LedWidthError) return;

        float was = _diffHeightShape.Width;
        _diffHeightsPending = false;
        _diffBodyWidth = body;
        _diffCodeWidth = codeWidth;
        RebuildDiffHeights(rows, codeWidth);
        _diffHeightShape = _diffHeightShape with { Width = codeWidth };
        if (_diffWrap && !review)
        {
            float pad = _diffSplit ? SplitCodePadX : UnifiedCodePadX;
            var from = CodeBasis(was, pad);
            var to = CodeBasis(codeWidth, pad);
            var onScreen = list.Children;
            if (from != to)
                for (int i = 0; i < onScreen.Count; i++) RebaseCodeLabels(onScreen[i], from, to);
        }
        else list.InvalidateRows();
        list.InvalidateHeights();

        if (_diffRevealHeld >= 0)
        {
            int line = _diffRevealHeld;
            _diffRevealHeld = -1;
            RevealDiffLine(line);
        }
    }

    /// <summary>
    /// Gives the pan the viewport of the diff list as it was laid out, after a frame: the
    /// sideways wheel, the keys and the scrollbar then reach the end of the longest line, and
    /// the thumb on screen takes its size and place with no build (HorizontalPan.ViewportWidth).
    /// A build reads the width of the frame before it, and a window resize or a drag of the file
    /// list beside the diff lays out again without one, so the width the build gave the pan is
    /// a frame old at best, and at the start, before the list was ever laid out, the window's.
    /// Asks for a build only when the scrollbar comes or goes: an offset a wider viewport clamps
    /// moves the code cells on screen with no build (plan 17 round 21; until then the rows were
    /// made again at it). True when it asked.
    /// </summary>
    private bool FollowDiffWidth()
    {
        if (_diffBodyRef.Current is not { IsHosted: true, Layout.AbsoluteContentBox.Width: > 0 } body) return false;
        _diffLaidOutWidth = body.Layout.AbsoluteContentBox.Width;
        _diffLaidOutWindowWidth = _window.LayoutWidth;
        // Wrapped, the viewport is unbounded and nothing pans (UpdateDiffPan).
        if (_diffWrap) return false;
        _diffPan.ViewportWidth = CodeWidthFor(_diffLaidOutWidth);
        if (_diffBarBuilt != _diffPan.CanPan) { MarkDirty(); return true; }
        return false;
    }

    // Whether a FollowDiffWidth is waiting for the frame to end.
    private bool _diffWidthFollowQueued;

    /// <summary><see cref="FollowDiffWidth"/> after the next frame, once however often it is
    /// asked for before then: for what moves the diff's width without a build.</summary>
    private void FollowDiffWidthAfterFrame()
    {
        if (_diffWidthFollowQueued || _diffBodyRef.Current is not { IsHosted: true }) return;
        _diffWidthFollowQueued = true;
        _window.RequestPostFrameCallback(() =>
        {
            _diffWidthFollowQueued = false;
            FollowDiffWidth();
        });
    }

    // The window's layout width when FollowDiffWidth last read the list; 0 before it ever did.
    private float _diffLaidOutWindowWidth;

    /// <summary>
    /// A window resize that builds nothing hands the diff the width the window gained or lost,
    /// and this gives the pan the viewport that width makes before the frame is laid out: the
    /// frame draws the thumb at the size and place its layout gives it, and the check after it
    /// (<see cref="FollowDiffWidth"/>) finds nothing to move. That check gave the thumb its
    /// width a frame late, and drew every size change of a diff with a scrollbar twice (plan 17
    /// round 12). It stays as the check: where the layout gives the diff some other width, it
    /// corrects the pan after the frame as before. What needs a build (the scrollbar coming or
    /// going) is left to it too. A wider viewport that clamps the offset is led like any other:
    /// the pan moves the code cells on screen to the clamped offset, laid out in this frame.
    /// </summary>
    private void LeadDiffWidth()
    {
        if (_diffWrap || _diffLaidOutWindowWidth <= 0 || _diffBodyRef.Current is not { IsHosted: true }) return;
        float viewport = CodeWidthFor(_diffLaidOutWidth + _window.LayoutWidth - _diffLaidOutWindowWidth);
        if ((_diffPan.ContentWidth > viewport) != _diffBarBuilt) return;
        _diffPan.ViewportWidth = viewport;
    }

    // The diff list's width a resize or a move of the file list's splitter hands the build it
    // starts (LeadWrappedDiffWidth, LeadWrappedDiffSplit); NaN otherwise. OnAfterBuild forgets it.
    private float _diffWrapLead = float.NaN;

    /// <summary>
    /// A window resize that builds (one across a breakpoint, or a scale change) hands a wrapped
    /// diff's build the width the frame is about to lay the list out at, so the rows are measured
    /// at the width they are drawn at: the frame the resize lays out draws each row as tall as its
    /// text, and the list's layout hook (<see cref="OnDiffListLaidOut"/>) finds nothing to correct.
    /// Any other resize builds nothing and fits the rows in place (<see cref="LeadWrappedDiffRows()"/>).
    /// </summary>
    /// <remarks>
    /// Without it the build read the list's width from the frame before, the frame drew every row
    /// at the old width's height, and the check built and drew a second frame, the chrome with it:
    /// each size change of a wrapped diff built twice and drew twice (plan 17 round 14). The list
    /// takes the window's slack, so it moves by what the window gained or lost since the check
    /// after the frame last read it (<see cref="FollowDiffWidth"/>), as the pan does
    /// (<see cref="LeadDiffWidth"/>) and as Vesper Commander's wrapped viewer does. Only from a
    /// width that check saw: a list laid out since at some other width, or never read, is left to
    /// the build to read and to the layout hook to correct, in the same frame.
    /// </remarks>
    private void LeadWrappedDiffWidth()
    {
        _diffWrapLead = float.NaN;
        if (!DiffWrapNeedsRemeasure() || _diffLaidOutWindowWidth <= 0 || !DiffLaidOutAsSeen()) return;
        _diffWrapLead = Math.Max(0, _diffLaidOutWidth + _window.LayoutWidth - _diffLaidOutWindowWidth);
    }

    /// <summary><see cref="FitWrappedDiffInPlace"/> for a window resize that builds nothing: the
    /// list moves by what the window gained or lost, as a build's lead does
    /// (<see cref="LeadWrappedDiffWidth"/>).</summary>
    private void LeadWrappedDiffRows() =>
        FitWrappedDiffInPlace(Math.Max(0, _diffLaidOutWidth + _window.LayoutWidth - _diffLaidOutWindowWidth));

    /// <summary><see cref="FitWrappedDiffInPlace"/> for a move of a file list's splitter: the diff
    /// gains what the file list (<paramref name="list"/>, laid out at its old width) loses.</summary>
    private void LeadWrappedDiffRows(PaneSplitter split, Element list)
    {
        if (list.Layout.Width > 0) FitWrappedDiffInPlace(Math.Max(0, _diffLaidOutWidth + list.Layout.Width - split.Size));
    }

    /// <summary>
    /// <see cref="LeadWrappedDiffWidth"/> for a move of a file list's splitter beside a wrapped
    /// diff that builds the view (an arrow key on the handle; a drag's steps build nothing, see
    /// <see cref="FitWrappedDiffInPlace"/>): the list gains what the file list
    /// (<paramref name="list"/>, laid out at its old width) loses. Such a build read the width of
    /// the frame before, so each step built and drew twice, the second time the chrome too. A
    /// review's cards are measured at the width as wrapped lines are, so the same while reviewing.
    /// </summary>
    private void LeadWrappedDiffSplit(PaneSplitter split, Element? list)
    {
        _diffWrapLead = float.NaN;
        if (!(_diffWrap || ReviewRowsActive) || list is not { IsHosted: true, Layout.Width: > 0 } || !DiffLaidOutAsSeen()) return;
        _diffWrapLead = Math.Max(0, _diffLaidOutWidth + list.Layout.Width - split.Size);
    }

    /// <summary>Whether the diff list on screen is laid out at the width the check after the frame
    /// last read (<see cref="FollowDiffWidth"/>), which a lead is made from.</summary>
    private bool DiffLaidOutAsSeen() =>
        _diffBodyRef.Current is { IsHosted: true, Layout.AbsoluteContentBox.Width: > 0 } body
        && body.Layout.AbsoluteContentBox.Width == _diffLaidOutWidth;

    /// <summary>Tell the pan how wide the content and its window are. The width of one code
    /// column is what the fixed number and sign columns leave over, halved in split mode —
    /// taken from the laid-out body when there is one, otherwise from the body the last time
    /// one was laid out, and from the window before there ever was one, since the first build
    /// after opening a file runs before any layout and still has to decide whether there is a
    /// scrollbar. Line widths are measured once per comparison; the rows are the same objects
    /// across a rebuild and measuring is a shaping call. The lines are read from the diff: this
    /// is what every row would be made for, on every file a reader passes.</summary>
    private void UpdateDiffPan(GitFileDiff diff, int rowCount, bool interactive)
    {
        // A build can find the list with no layout after the first one too. Switching wrap on
        // drops the pan's scrollbar from around the list, so the list is replaced rather than
        // patched, and a MarkDirty before the next frame lays the new one out lands in the gap.
        // Guessing the window there measured every wrapped row at several times the pane's
        // width — a line or two short — and that frame drew each line over its neighbour. The
        // width the list last had is a far better guess; the window only bounds it. A resize or a
        // drag of the file list beside a wrapped diff hands the build the width it leads to.
        float body = !float.IsNaN(_diffWrapLead) ? _diffWrapLead
            : _diffBodyRef.Current is { Layout.AbsoluteContentBox.Width: > 0 } b
            ? _diffLaidOutWidth = b.Layout.AbsoluteContentBox.Width
            : _diffLaidOutWidth > 0 ? Math.Min(_diffLaidOutWidth, _window.LayoutWidth) : _window.LayoutWidth;
        // Split: two 44px number columns. Unified: two 46px number columns, a 16px sign,
        // and — while staging — a 20px checkbox; while reviewing, the 22px gutter.
        bool reviewing = ReviewRowsActive;
        _diffFixedCols = _diffSplit && !reviewing ? 44f * 2 : 46f * 2 + 16f + (interactive ? 20f : 0f) + (reviewing ? 22f : 0f);
        _diffBodyWidth = body;
        _diffCodeWidth = CodeWidthFor(body);
        // Wrapped, every line is visible in full, so there is nothing left to scroll to. An
        // unbounded viewport is what says so: it leaves no offset to pan by, so CanPan goes
        // false and the scrollbar disappears with it. The real column width is kept
        // separately, because that is still what the text wraps into.
        _diffPan.ViewportWidth = _diffWrap ? float.MaxValue : _diffCodeWidth;
        if (_diffWrap) { _diffPan.Reset(); return; }

        var key = diff.Path + "#" + (_diffSplit ? "s" : "u") + "#" + rowCount;
        if (_diffLongestFor == key) return;
        _diffLongestFor = key;
        _diffPan.Reset();
        _diffPan.ContentWidth = HorizontalPan.MeasureWidest([ExpandTabs(LongestLine(diff))], DiffCodeSize, CodeFont);
    }

    /// <summary>The line of the diff with the most characters once its tabs are expanded, which
    /// in the code font is the widest. No line is expanded to find it.</summary>
    private string LongestLine(GitFileDiff diff)
    {
        string longest = "";
        int most = 0;
        foreach (var hunk in diff.Hunks)
            foreach (var line in hunk.Lines)
            {
                if (line.Kind == DiffLineKind.HunkHeader) continue;
                int length = ExpandedLength(line.Content);
                if (length > most) (longest, most) = (line.Content, length);
            }
        return longest;
    }

    /// <summary>The length <see cref="ExpandTabs"/> gives <paramref name="text"/>.</summary>
    private int ExpandedLength(string text)
    {
        if (text.IndexOf('\t') < 0) return text.Length;
        int w = TabWidth, col = 0;
        foreach (var c in text) col += c == '\t' ? w - col % w : 1;
        return col;
    }

    // Vertical scrolling is the list's own (KeyboardScroll); sideways is not, because the
    // list cannot do it — see _diffScrollX. The view toggles (s / w / F11) are deliberately
    // absent: they belong to every diff on screen, focused body or not, so they are handled
    // once in HandleDiffViewKey and reach it by bubbling out of here.
    private void DiffPaneKey(KeyDownEvent e)
    {
        switch (e.Key)
        {
            case KeyCode.Escape when _diffFull:
                _diffFull = false;
                MarkDirty();
                e.StopPropagation = true;
                break;
            // Sideways is the pane's, whatever the pan makes of the key: Super+← off the Mac is
            // no pan key, and bubbling on it would step the Changes tree behind the diff.
            case KeyCode.Left or KeyCode.Right:
                _diffPan.HandleKey(e);
                e.StopPropagation = true;
                break;
            default:
                if (_diffPan.HandleKey(e)) e.StopPropagation = true;
                break;
        }
    }


    // ── The flattened rows, kept between builds ──────────────────────────
    //
    // Flattening a whole diff made a record per line, a word diff per changed pair and the
    // merged spans of both: about 600 KB for a 180-line file, 3.3 KB a line. Every build used to
    // do it again, then a new file's first build and again when its colours landed, and a reader
    // sees about thirteen rows of it. So the list knows how many rows there are from the hunks,
    // makes a row when it is asked for one, and a row's spans when it is drawn. What needs every
    // row asks for them all then: a find, a copy, wrapped heights, the review's weave.

    /// <summary>The rows of one diff in one layout, made as they are asked for, the colours its
    /// lines draw with, and their labels. Depends on the diff, the layout and the scheme's
    /// word-diff tint; the file's colours are only read by <see cref="SpansOf"/>.</summary>
    private sealed class DiffRowList : IReadOnlyList<DiffRow>
    {
        private const int PageRows = 64;

        private readonly List<GitDiffHunk> _hunks;
        private readonly int[] _firstRow;           // of each hunk, then the count
        private readonly bool[] _paired;            // each hunk: its changed lines are in _partners
        private readonly DiffRow?[]?[] _pages;
        private readonly (GitDiffLine? Left, GitDiffLine? Right)[]?[]? _pairs;   // split, each hunk
        private readonly Dictionary<GitDiffLine, GitDiffLine> _partners = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<GitDiffLine, IReadOnlyList<(int Start, int End)>?> _words = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<GitDiffLine, IReadOnlyList<HultUI.Core.Rendering.TextSpan>?> _spans = new(ReferenceEqualityComparer.Instance);
        private FileHighlight? _highlight;
        private List<DiffRow>? _all;
        private int _made;

        public DiffRowList(GitFileDiff diff, bool split, object theme)
        {
            (Diff, Split, Theme) = (diff, split, theme);
            _hunks = diff.Hunks;
            _firstRow = new int[_hunks.Count + 1];
            _paired = new bool[_hunks.Count];
            if (split) _pairs = new (GitDiffLine?, GitDiffLine?)[]?[_hunks.Count];
            int rows = 0;
            for (int h = 0; h < _hunks.Count; h++)
            {
                _firstRow[h] = rows;
                rows += 1 + (split ? SplitPairs(_hunks[h].Lines, FirstLine(_hunks[h])).Count() : _hunks[h].Lines.Count - FirstLine(_hunks[h]));
            }
            _firstRow[^1] = rows;
            _pages = new DiffRow?[]?[(rows + PageRows - 1) / PageRows];
        }

        public GitFileDiff Diff { get; }
        public bool Split { get; }
        public object Theme { get; }

        /// <summary>How many row records have been made, for tests.</summary>
        public int Made => _made;

        public int Count => _firstRow[^1];

        // A list of more than 2,000 rows has its labels read on a reader's own threads: a row
        // made there is the row, and making one touches nothing the UI thread writes.
        public DiffRow this[int index]
        {
            get
            {
                ref var page = ref _pages[index / PageRows];
                var rows = page ?? Interlocked.CompareExchange(ref page, new DiffRow?[PageRows], null) ?? page!;
                ref var row = ref rows[index % PageRows];
                return row ?? Interlocked.CompareExchange(ref row, Make(index), null) ?? row!;
            }
        }

        public IEnumerator<DiffRow> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Every row, for what reads them all and changes its copy.</summary>
        public List<DiffRow> All()
        {
            if (_all is not null) return _all;
            _all = new List<DiffRow>(Count);
            for (int i = 0; i < Count; i++) _all.Add(this[i]);
            return _all;
        }

        /// <summary>The first line of a hunk that is a line of the diff: the parser keeps git's
        /// header line as the first of its lines, and it has a row of its own.</summary>
        private static int FirstLine(GitDiffHunk hunk) =>
            hunk.Lines.Count > 0 && hunk.Lines[0].Kind == DiffLineKind.HunkHeader ? 1 : 0;

        private DiffRow Make(int index)
        {
            Interlocked.Increment(ref _made);
            int h = Array.BinarySearch(_firstRow, 0, _hunks.Count, index);
            if (h < 0) h = ~h - 1;
            var hunk = _hunks[h];
            int row = index - _firstRow[h];
            if (row == 0)
                return new DiffRow { Type = DiffRowType.Hunk, Index = index, InHunk = h, Hunk = hunk.Header, HunkRef = hunk };
            int first = FirstLine(hunk);
            if (!Split)
                return new DiffRow { Type = DiffRowType.Unified, Index = index, InHunk = h, Line = hunk.Lines[first + row - 1] };
            var (left, right) = (_pairs![h] ??= SplitPairs(hunk.Lines, first).ToArray())[row - 1];
            return new DiffRow { Type = DiffRowType.Split, Index = index, InHunk = h, Left = left, Right = right };
        }

        /// <summary>The colours a build found for the file. Spans made with others are forgotten;
        /// the word diffs, which are only the text's, are kept.</summary>
        public FileHighlight? Highlight
        {
            get => _highlight;
            set
            {
                if (ReferenceEquals(_highlight, value)) return;
                _highlight = value;
                _spans.Clear();
            }
        }

        /// <summary>What a line of <paramref name="row"/> draws with: its syntax spans, and the
        /// word diff with the line it is paired with over them. Made the first time it is drawn:
        /// a row scrolled away and back is made again, and finds them here.</summary>
        public IReadOnlyList<HultUI.Core.Rendering.TextSpan>? SpansOf(DiffRow row, GitDiffLine? line)
        {
            if (line is null) return null;
            if (_spans.TryGetValue(line, out var known)) return known;
            var syntax = SpansFor(_highlight, line);
            var spans = WordsOf(line, row.InHunk) is { } ranges
                ? MergeHighlight(syntax, ranges, line.Kind == DiffLineKind.Addition ? Nocturne.DiffAddHl : Nocturne.DiffDelHl)
                : syntax;
            _spans[line] = spans;
            return spans;
        }

        // Deletion/addition lines that SplitPairs puts side by side get a word diff; the changed
        // ranges render as brighter background spans on top of the syntax colors. Keyed by line
        // identity: identical lines can repeat within a hunk, and each occurrence pairs with a
        // different partner.
        private IReadOnlyList<(int Start, int End)>? WordsOf(GitDiffLine line, int hunk)
        {
            if (line.Kind == DiffLineKind.Context) return null;
            if (_words.TryGetValue(line, out var known)) return known;
            if (!_paired[hunk])
            {
                _paired[hunk] = true;
                foreach (var (l, r) in SplitPairs(_hunks[hunk].Lines, FirstLine(_hunks[hunk])))
                    if (l is { Kind: DiffLineKind.Deletion } && r is { Kind: DiffLineKind.Addition })
                        (_partners[l], _partners[r]) = (r, l);
            }
            if (!_partners.TryGetValue(line, out var partner)) return null;
            var (left, right) = line.Kind == DiffLineKind.Deletion ? (line, partner) : (partner, line);
            var (old, @new) = IntralineDiff.Compute(left.Content, right.Content);
            _words[left] = old;
            _words[right] = @new;
            return line.Kind == DiffLineKind.Deletion ? old : @new;
        }

        // What a reader hears for each row, made the first time assistive technology asks for
        // it and kept with the rows: the tree asks for every item's label each time it is built.
        private string?[]? _labels;
        private Func<DiffRow, string?>? _label;

        /// <summary>The list's item label for these rows (one delegate, so a build adds nothing).</summary>
        public Func<DiffRow, string?> Label => _label ??= r =>
            (uint)r.Index < (uint)Count && ReferenceEquals(this[r.Index], r)
                ? (_labels ??= new string?[Count])[r.Index] ??= DiffRowLabel(r)
                : DiffRowLabel(r);
    }

    private DiffRowList? _diffRows;
    private int _diffRowRecords;

    /// <summary>Lists of a diff's rows made so far, for tests.</summary>
    internal int DiffFlattens { get; private set; }

    /// <summary>Row records made so far, for tests: what a list makes of a diff is what was asked
    /// of it, not the size of the file.</summary>
    internal int DiffRowRecords => _diffRowRecords + (_diffRows?.Made ?? 0);

    /// <summary>Diff rows the list's template has made so far, for tests.</summary>
    internal int DiffRowsMade { get; private set; }

    /// <summary>
    /// The diff's rows in the given layout, each knowing its position. The same list, holding
    /// the same rows, as the last build's when the diff, the layout and the scheme are the same
    /// objects. Callers must not change it; the review weaves its cards into a copy.
    /// </summary>
    private DiffRowList FlattenedRows(GitFileDiff diff, bool split, FileHighlight? hl)
    {
        var theme = Nocturne.Theme;   // the word diff's tint is in the spans
        if (_diffRows is not { } rows || !ReferenceEquals(rows.Diff, diff) || rows.Split != split
            || !ReferenceEquals(rows.Theme, theme))
        {
            _diffRowRecords = DiffRowRecords;
            rows = _diffRows = new DiffRowList(diff, split, theme);
            DiffFlattens++;
        }
        rows.Highlight = hl;
        return rows;
    }

    /// <summary>
    /// What a diff row shows besides its item — the one thing its list compares. The rows are
    /// compared by identity (the flattened list is new when anything they were made from is);
    /// the rest are the file's colours, the settings and state the row builders read, and the
    /// display scale the staging checkboxes' glyphs are cut at (a change retires the old rasters).
    /// Not the sideways offset, which the pan gives the code cells on screen itself.
    /// </summary>
    private readonly record struct DiffRowShape(
        IReadOnlyList<DiffRow> Rows, FileHighlight? Highlight, DiffInteract? Interact, bool Wrap, string CodeFont, float CodeSize,
        int TabWidth, object Theme, (string Query, bool MatchCase, bool Regex, int Hits) Find,
        float Scale);

    private DiffRowShape _diffRowShape;

    /// <summary>What find tints on every row: the query and its options and how many matches
    /// there are (the matches themselves only move with a new query, option or binding, and a
    /// new binding comes with new rows). The current match is not in it: it is tinted on one
    /// row, so a step makes the row it left and the row it reached (<see cref="DiffFindHit"/>).
    /// With its index here every Enter or F3 made every row on screen again, 462 KB a step.</summary>
    private (string, bool, bool, int) DiffFindShape()
    {
        var s = _diffFind.Search;
        return (s.Query, s.MatchCase, s.UseRegex, s.Hits.Count);
    }

    private (int Index, int Line) _diffHit = (-1, -1);

    /// <summary>The current match as the rows show it: its index and its row (the search's line
    /// numbers are the rows'), or -1 for both. The index too: two matches on one row move the
    /// tint within it.</summary>
    private (int Index, int Line) DiffFindHit() =>
        _diffFind.Search is { Current: { } hit } s ? (s.Index, hit.Line) : (-1, -1);

    /// <summary>A find step (<see cref="FindBar.Moved"/>): the list makes the row the current
    /// match left and the row it reached, as the build does when it sees the match move, with no
    /// build. The next build then finds it where the rows show it.</summary>
    private void DiffFindMoved()
    {
        var hit = DiffFindHit();
        if (hit == _diffHit) return;
        if (_diffBodyRef.Current is VirtualListElement<DiffRow> list)
        {
            list.InvalidateRow(_diffHit.Line);   // -1 does nothing
            list.InvalidateRow(hit.Line);
        }
        _diffHit = hit;
    }

    // The staged-line picks as the rows on screen last drew them.
    private readonly HashSet<GitDiffLine> _diffRowStageSel = new();

    /// <summary>Whether the lines picked for staging changed since the rows on screen were
    /// made: a picked line draws its checkbox ticked and its row tinted.</summary>
    private bool DiffStageSelectionChanged()
    {
        if (_diffRowStageSel.SetEquals(_stageSel)) return false;
        _diffRowStageSel.Clear();
        _diffRowStageSel.UnionWith(_stageSel);
        return true;
    }

    // Overlays background ranges onto (possibly absent) syntax spans, keeping
    // the result sorted and non-overlapping as TextSpan requires. Segments are
    // cut at every syntax-span or range boundary; a segment with no syntax
    // color gets a transparent foreground (= element text color).
    private static IReadOnlyList<HultUI.Core.Rendering.TextSpan> MergeHighlight(
        IReadOnlyList<HultUI.Core.Rendering.TextSpan>? syntax,
        IReadOnlyList<(int Start, int End)> ranges, Color bg)
    {
        var cuts = new SortedSet<int>();
        foreach (var (s, e) in ranges) { cuts.Add(s); cuts.Add(e); }
        if (syntax != null)
            foreach (var s in syntax) { cuts.Add(s.Start); cuts.Add(s.End); }

        var result = new List<HultUI.Core.Rendering.TextSpan>();
        int prev = -1;
        foreach (var cut in cuts)
        {
            if (prev >= 0 && cut > prev)
            {
                var fg = SyntaxColorAt(syntax, prev);
                bool highlighted = RangeContains(ranges, prev);
                if (fg.A > 0 || highlighted)
                    result.Add(new HultUI.Core.Rendering.TextSpan(
                        prev, cut - prev, fg, highlighted ? bg : default));
            }
            prev = cut;
        }
        return result;
    }

    private static Color SyntaxColorAt(IReadOnlyList<HultUI.Core.Rendering.TextSpan>? syntax, int pos)
    {
        if (syntax != null)
            foreach (var s in syntax)
                if (pos >= s.Start && pos < s.End)
                    return s.Color;
        return Color.Transparent;
    }

    private static bool RangeContains(IReadOnlyList<(int Start, int End)> ranges, int pos)
    {
        foreach (var (s, e) in ranges)
            if (pos >= s && pos < e)
                return true;
        return false;
    }

    // ── What a reader hears for a row ────────────────────────────────────

    /// <summary>The review's item label: a row as a reader hears it, from the row alone.</summary>
    private Func<DiffRow, string?>? _reviewRowLabel;

    /// <summary>A row as a screen reader says it: what happened to the line, its number in
    /// the file it belongs to, and its text (the hunk header as git writes it; a thread by
    /// where it is and how many comments it holds).</summary>
    private static string DiffRowLabel(DiffRow r) => r.Type switch
    {
        DiffRowType.Hunk => "hunk " + r.Hunk,
        DiffRowType.Unified => r.Line is { } line ? LineLabel(line) : "",
        DiffRowType.Split => SplitLabel(r.Left, r.Right),
        DiffRowType.Thread => r.Thread is { } t ? ThreadLabel(t) : "thread",
        DiffRowType.Composer => "new comment",
        _ => "outdated threads",
    };

    private static string LineLabel(GitDiffLine l) => l.Kind switch
    {
        DiffLineKind.Addition => $"added, line {l.NewLineNumber}: {Spoken(l.Content)}",
        DiffLineKind.Deletion => $"removed, line {l.OldLineNumber}: {Spoken(l.Content)}",
        _ => $"line {l.NewLineNumber}: {Spoken(l.Content)}",
    };

    /// <summary>A split row: a context line once, a changed pair as both its halves.</summary>
    private static string SplitLabel(GitDiffLine? left, GitDiffLine? right) => (left, right) switch
    {
        ({ } l, { } r) when ReferenceEquals(l, r) => LineLabel(l),
        ({ } l, { } r) => LineLabel(l) + "; " + LineLabel(r),
        ({ } l, null) => LineLabel(l),
        (null, { } r) => LineLabel(r),
        _ => "",
    };

    private static string ThreadLabel(ThreadView t)
    {
        int n = t.Notes.Count;
        var what = (t.Pending ? "pending " : "") + (t.Resolved ? "resolved " : "") + "thread";
        var first = t.Notes.Count > 0 ? t.Notes[0] : null;
        var line = first is null ? "" : first.Body.ReplaceLineEndings("\n").Split('\n', 2)[0];
        return $"{what} on {t.Where}, {n} comment{(n == 1 ? "" : "s")}"
            + (first is null ? "" : $": {first.Author}: {line}")
            + (t.Outdated ? ", outdated" : "") + (t.New ? ", new" : "");
    }

    /// <summary>A line's text as a reader says it: an empty or all-blank line is "blank".</summary>
    private static string Spoken(string text) => string.IsNullOrWhiteSpace(text) ? "blank" : text;

    private Element RenderDiffRow(DiffRow r, DiffInteract? interact)
    {
        DiffRowsMade++;
        return r.Type switch
        {
            DiffRowType.Hunk => HunkHeaderRow(r.Hunk, r.HunkRef, interact),
            DiffRowType.Split => SplitRow(r.Left, r.Right,
                FoundIn(_diffRows!.SpansOf(r, r.Left), r.Index, 0, r.Left?.Content),
                FoundIn(_diffRows!.SpansOf(r, r.Right), r.Index, 1, r.Right?.Content), r.Index),
            DiffRowType.Thread => ThreadCardRow(_review!, r),
            DiffRowType.Composer => ComposerRow(_review!, r),
            DiffRowType.Section => OutdatedSectionRow(),
            _ => UnifiedRow(r.Line!, FoundIn(_diffRows!.SpansOf(r, r.Line), r.Index, 0, r.Line?.Content), interact, r.Index, r),
        };
    }

    /// <summary>A code cell's syntax spans with any search matches tinted over them. A match
    /// takes a background and never a foreground, so it stacks on the add/delete tint and the
    /// intra-line emphasis instead of replacing either.</summary>
    private IReadOnlyList<HultUI.Core.Rendering.TextSpan>? FoundIn(
        IReadOnlyList<HultUI.Core.Rendering.TextSpan>? spans, int row, int lane, string? content) =>
        _diffFind.Search.Decorate(spans, row, lane, content?.Length ?? 0,
            Nocturne.FindHitBg, Nocturne.FindCurrentBg);

    /// <summary>
    /// Points the search at the rows on display. Guarded by a key because this runs inside
    /// Build, which runs on every repaint — rebinding unguarded would rescan the whole file
    /// every frame.
    /// <para>Split mode is two lanes over one set of row numbers, so a match knows which
    /// column it is in; unified is one. Rows carrying no text of that lane — a hunk header, or
    /// the blank half opposite an add — return null and are skipped.</para>
    /// </summary>
    private void BindDiffSearch(GitFileDiff diff, IReadOnlyList<DiffRow> rows)
    {
        var key = (diff, _diffSplit, rows.Count);
        if (Equals(_diffFindKey, key)) return;
        _diffFindKey = key;
        _diffFind.Search.Bind(rows.Count, _diffSplit ? 2 : 1, (row, lane) =>
        {
            if (row < 0 || row >= rows.Count) return null;
            var r = rows[row];
            return r.Type switch
            {
                DiffRowType.Split => (lane == 0 ? r.Left : r.Right)?.Content,
                DiffRowType.Unified => r.Line?.Content,
                _ => null,
            };
        });
    }

    /// <summary>Brings the current match on screen. Row tops are summed rather than stored:
    /// unwrapped every row is the same height, and wrapped this runs once per keystroke
    /// rather than once per row per frame.</summary>
    private void RevealDiffHit()
    {
        if (_diffFind.Search.Current is { } hit) RevealDiffLine(hit.Line);
    }

    /// <summary>Brings one row of the diff on screen, whoever asked — the find bar, or a
    /// keyboard selection whose loose end has walked past the edge of the viewport.</summary>
    private void RevealDiffLine(int line)
    {
        // The rows' heights are owed to the list's first layout, which reveals the row with them
        // (a thread asked for as the Commit view opens on it).
        if (_diffHeightsPending) { _diffRevealHeld = line; return; }
        if (_diffBodyRef.Current is not ScrollViewElement sv) return;

        float top = 0f, height = DiffRowHeight;
        if (_diffHeights.Length > 0)
        {
            for (int i = 0; i < line && i < _diffHeights.Length; i++) top += _diffHeights[i];
            if (line < _diffHeights.Length) height = _diffHeights[line];
        }
        else top = line * DiffRowHeight;

        sv.ScrollRangeIntoView(top, height);
    }

    /// <summary>Points the selection groups at the rows currently on display. A different
    /// file or layout rebinds under a new key, which drops a selection that no longer maps.</summary>
    private void BindDiffSelection(GitFileDiff diff, IReadOnlyList<DiffRow> rows)
    {
        // null where a row carries no text of that side: a hunk header, or the blank half
        // opposite an add/delete. Those contribute nothing to a copy.
        var key = (diff.Path, _diffSplit, rows.Count);
        _diffGroupUnified.Bind(key, rows.Count, i => At(i)?.Line?.Content);
        _diffGroupLeft.Bind(key, rows.Count, i => At(i)?.Left?.Content);
        _diffGroupRight.Bind(key, rows.Count, i => At(i)?.Right?.Content);
        // Shift+↓ walks off the bottom of the viewport within a screenful; the list is the
        // only thing that knows where its rows are, so it does the scrolling.
        _diffGroupUnified.RevealLine = RevealDiffLine;
        _diffGroupLeft.RevealLine = RevealDiffLine;
        _diffGroupRight.RevealLine = RevealDiffLine;

        DiffRow? At(int i) => i >= 0 && i < rows.Count ? rows[i] : null;
    }

    private Element HunkHeaderRow(string header, GitDiffHunk? hunk, DiffInteract? interact)
    {
        var box = Box.New()
            .Padding(new Thickness(5, 14, 5, 14))
            .Background(Nocturne.Alpha(Nocturne.Accent, 0.06))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0))
            .Children(Ui.Mono(header, 11.5f, Nocturne.Accent300).MaxLines(1).OverflowMode(TextOverflow.Ellipsis));

        // Interactive: clicking the hunk header toggles all its changed lines.
        if (interact != null && hunk != null && HunkChangedLines(hunk).Any())
        {
            box.Cursor(CursorType.Pointer).Tooltip("Select all lines in this hunk");
            box.OnClick(_ => ToggleStageHunk(hunk));
        }
        return box;
    }

    private Element UnifiedRow(GitDiffLine line, IReadOnlyList<HultUI.Core.Rendering.TextSpan>? spans,
        DiffInteract? interact, int rowIndex, DiffRow? model = null)
    {
        var (bg, code, sign, signColor) = line.Kind switch
        {
            DiffLineKind.Addition => (Nocturne.DiffAddBg, Nocturne.DiffAddText, "+", Nocturne.DiffAddSign),
            DiffLineKind.Deletion => (Nocturne.DiffDelBg, Nocturne.DiffDelText, "−", Nocturne.DiffDelSign),
            _ => (Color.Transparent, Nocturne.On(0.80), " ", Color.Transparent),
        };

        bool selectable = interact != null && line.Kind is DiffLineKind.Addition or DiffLineKind.Deletion;
        bool selected = selectable && _stageSel.Contains(line);
        if (selected) bg = Nocturne.Alpha(Nocturne.Accent, 0.22);

        // Reviewing: the range band takes the row, the caret lights its gutter — as the row's
        // marks say, which is what lets the list keep a row the caret did not touch.
        var review = model?.Review is not null && ReviewRowsActive ? _review : null;
        bool inRange = review is not null && (model!.Mark & ReviewMark.InRange) != 0;
        bool caret = review is not null && (model!.Mark & ReviewMark.Caret) != 0;
        if (inRange) bg = Nocturne.Accent900;

        // Stretch, so the code label can fill the row's height. Centred, the label was only
        // as tall as its own text and the pixel or two above and below it belonged to the
        // row — a strip between the lines where a press began no selection at all.
        // Stretching alone is not enough: the label also has to grow inside its cell, or the
        // cell fills the row and the label still does not fill the cell.
        var row = Flex.Row(gap: 0).AlignItems(AlignItems.Stretch).Background(bg);

        if (review is not null)
        {
            var anchored = AnchoredThreads(model!.LineIndex);
            row.AddChild(ReviewGutterCell(review, model, inRange, caret, anchored));
            WireReviewRow(review, row, model.LineIndex);
            if (caret) row.AutomationId = "review-caret-row";
        }

        // Interactive mode gets a leading checkbox column (transparent on context
        // rows) so the sign/number columns stay aligned across every row. The box is as tall
        // as a row of one line and at the row's top, so a tall wrapped row has its checkbox on
        // its first line, where a row of one line has it; stretched, it sat at the row's middle.
        if (interact != null)
        {
            var mark = Box.New().Width(20).Height(DiffRowHeight).FlexShrink(0).AlignSelf(AlignSelf.FlexStart)
                .JustifyContent(JustifyContent.Center);
            if (selectable)
                mark.AddChild(Ui.Icon(selected ? Icons.CheckSquare : Icons.Square, 12f,
                    selected ? Nocturne.Accent : Nocturne.On(0.34)));
            row.AddChild(mark);
        }

        // The numbers and the sign are labels of the row itself (NumLabel). Wrapped, the sign is a
        // fixed column: only the code label gives way when its basis is more than the row has
        // (DiffCodeCell), so a context line's blank sign draws nothing and needs no label.
        // Unwrapped it shrinks with the panned cell as it always has (the cell's basis is the
        // line, so the two share what the row lacks: 2-3 px of the 16), so it stays a label.
        // The numbers and the sign sit on the code's first line, wrapped or not (NumLabel).
        bool blankSign = _diffWrap && line.Kind is not (DiffLineKind.Addition or DiffLineKind.Deletion);
        AddNumbers(row, line.OldLineNumber, line.NewLineNumber, 46f, blankSign ? 16f : 0f, NumberTop());
        if (!blankSign)
        {
            // The sign is in the code's face and size: on the line the code label starts, padded
            // down as the code label is. Padded rather than given a margin: the layout measures a
            // leaf with a margin again where it places it, one text measure a row more.
            var signLabel = CodeText(sign, signColor).Width(16)
                .AlignSelf(AlignSelf.FlexStart).Padding(new Thickness(CodePadY, 0, 0, 0));
            if (_diffWrap) signLabel.FlexShrink(0);
            row.AddChild(signLabel);
        }
        // Clip rather than ellipsise: the line is scrollable now, so cutting it at the edge
        // says "there is more that way", where an ellipsis says "this is all there is".
        row.AddChild(DiffCodeCell(
            CodeText(line.Content.Length == 0 ? " " : ExpandTabs(line.Content), code)
                .Selectable().SelectionGroup(_diffGroupUnified, rowIndex)
                .Spans(RemapSpans(spans, line.Content))
                .Padding(new Thickness(CodePadY, UnifiedCodePadX, CodePadY, 0)), UnifiedCodePadX));

        if (selectable)
        {
            row.Cursor(CursorType.Pointer);
            row.OnClick(_ => ToggleStageLine(line));
        }
        return row;
    }

    /// <summary>A hunk's lines from <paramref name="first"/> on, side by side: a context line
    /// with itself, and each run of deletions beside the additions that follow it.</summary>
    private static IEnumerable<(GitDiffLine? Left, GitDiffLine? Right)> SplitPairs(List<GitDiffLine> lines, int first)
    {
        var i = first;
        while (i < lines.Count)
        {
            var cur = lines[i];
            if (cur.Kind is not (DiffLineKind.Deletion or DiffLineKind.Addition))
            {
                yield return (cur, cur);
                i++;
                continue;
            }
            int dels = i;
            while (i < lines.Count && lines[i].Kind == DiffLineKind.Deletion) i++;
            int adds = i;
            while (i < lines.Count && lines[i].Kind == DiffLineKind.Addition) i++;
            int deleted = adds - dels, added = i - adds;
            for (var k = 0; k < Math.Max(deleted, added); k++)
                yield return (k < deleted ? lines[dels + k] : null, k < added ? lines[adds + k] : null);
        }
    }

    private Element SplitRow(GitDiffLine? left, GitDiffLine? right,
        IReadOnlyList<HultUI.Core.Rendering.TextSpan>? leftSpans,
        IReadOnlyList<HultUI.Core.Rendering.TextSpan>? rightSpans, int rowIndex) =>
        Flex.Row(gap: 0).AlignItems(AlignItems.Stretch)
            .Children(
                SplitHalf(left, isLeft: true, leftSpans, rowIndex),
                SplitHalf(right, isLeft: false, rightSpans, rowIndex));

    private Element SplitHalf(GitDiffLine? line, bool isLeft,
        IReadOnlyList<HultUI.Core.Rendering.TextSpan>? spans, int rowIndex)
    {
        var (bg, code) = line?.Kind switch
        {
            DiffLineKind.Addition => (Nocturne.DiffAddBg, Nocturne.DiffAddText),
            DiffLineKind.Deletion => (Nocturne.DiffDelBg, Nocturne.DiffDelText),
            DiffLineKind.Context => (Color.Transparent, Nocturne.On(0.80)),
            _ => (Nocturne.DiffBlankBg, Color.Transparent),
        };
        var num = isLeft ? line?.OldLineNumber : line?.NewLineNumber;
        var text = line == null ? " " : (line.Content.Length == 0 ? " " : line.Content);

        // Stretch for the same reason as the unified row: a centred label leaves a strip of
        // the row above and below it that swallows presses meant to start a selection.
        var half = Flex.Row(gap: 0).AlignItems(AlignItems.Stretch).FlexGrow(1).FlexBasis(Dimension.Px(0))
            .Background(bg);
        if (isLeft) half.BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 1, 0, 0));
        if (num is { } n) half.AddChild(NumLabel(n, 44f, NumberTop()));
        // Both halves share one offset, so the two files stay aligned as they move.
        var cell = DiffCodeCell(
            CodeText(ExpandTabs(text), code).Selectable()
                .SelectionGroup(isLeft ? _diffGroupLeft : _diffGroupRight, rowIndex)
                .Spans(RemapSpans(spans, text))
                .Padding(new Thickness(CodePadY, SplitCodePadX, CodePadY, 0)), SplitCodePadX);
        // A blank half has no number: the column is the cell's margin. The cell is all that
        // shrinks in a half, so the margin takes nothing from anything else (AddNumbers).
        if (num is null) cell.Margin(new Thickness(0, 0, 0, 44f));
        half.AddChild(cell);
        return half;
    }

    /// <summary>
    /// A line number as a label of its row: the column's width less the padding on its right,
    /// right-aligned and <paramref name="top"/> below the row's top, its baseline on the code's first
    /// line, as most diff viewers place it (<see cref="NumberTop"/>). Wrapped or not.
    /// </summary>
    /// <remarks>
    /// Until plan 17 round 18 each number and the sign were a label in a box that placed it: a diff
    /// row was 9 elements unified and 11 split (8 and 9 wrapped). A label places itself as the box
    /// did (its width, its padding and its own cross-axis alignment), and a missing number is a
    /// margin (<see cref="AddNumbers"/>), so a unified row is 5 or 6 elements (4 wrapped) and a split
    /// row 8 or 9 (6 or 7): 984 B to make a number or sign instead of 1,656, nothing for an empty one,
    /// and a row made and drawn 5.0–5.2 KB instead of 7.3–8.2 (unified). The frames are the same,
    /// byte for byte. Until round 21 a wrapped row's numbers sat at its foot, on its last line, at the
    /// column's left edge: the boxes' <c>JustifyContent.FlexEnd</c> was their column's foot. Until
    /// round 22 an unwrapped row's did too: 6.2 px below the code's baseline, a 9 ending 6 px before
    /// a 10.
    /// </remarks>
    private static TextElement NumLabel(int n, float width, float top) =>
        Ui.Mono(n.ToString(), DiffNumberSize, Nocturne.On(0.30)).Width(width).FlexShrink(0)
            .Padding(new Thickness(top, 8, 0, 0)).AlignSelf(AlignSelf.FlexStart).TextAlign(TextAlign.Right);

    /// <summary>
    /// Adds a unified row's two number columns: a label for each number there is. A missing one (an
    /// added line's old number, a removed line's new one) drew nothing, and nor does an empty column
    /// <paramref name="after"/> them: those are margins of the number label beside them.
    /// </summary>
    /// <remarks>
    /// On a number, never on the sign or the code cell: a number does not shrink, and a row that lacks
    /// room shares the shortfall among the items that do by their sizes with their margins, so a
    /// margin on the sign would have it give up more of its 16 px than the boxes' sign did.
    /// </remarks>
    private static void AddNumbers(Element row, int? oldNumber, int? newNumber, float width, float after, float top)
    {
        var first = oldNumber is { } o ? NumLabel(o, width, top) : null;
        var second = newNumber is { } n ? NumLabel(n, width, top) : null;
        if (first is null) second?.Margin(new Thickness(0, after, 0, width));
        else if (second is null) first.Margin(new Thickness(0, width + after, 0, 0));
        else if (after > 0f) second.Margin(new Thickness(0, after, 0, 0));
        if (first is not null) row.AddChild(first);
        if (second is not null) row.AddChild(second);
    }

    // ── Fullscreen diff overlay ──────────────────────────────────────────

    private Element BuildFullscreenDiff()
    {
        var (path, diff) = CurrentDiffTarget();

        var overlay = Box.New()
            .Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .Background(Nocturne.Bg)
            .ZIndex(20);
        overlay.Position.Type = PositionType.Absolute;
        overlay.Position.Top = Dimension.Px(0);
        overlay.Position.Left = Dimension.Px(0);

        var col = Flex.Column(gap: 0).FlexGrow(1);

        var bar = Flex.Row(gap: 12).AlignItems(AlignItems.Center).FlexShrink(0)
            .Padding(new Thickness(11, 16, 11, 16))
            .Background(Nocturne.Surface)
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
        bar.AddChild(Ui.Icon(Icons.FileCode, 16f, Nocturne.Accent300));
        var fullPathLabel = Ui.Mono(path.Length > 0 ? path : "—", 13f, Nocturne.Text)
            .Selectable().FlexGrow(1).FlexShrink(1).OverflowMode(TextOverflow.Ellipsis).MaxLines(1);
        fullPathLabel.Key = "diff-full-path";
        fullPathLabel.TabIndex = -1;   // as the diff pane's path label is
        bar.AddChild(fullPathLabel);
        bar.AddChild(DiffModeToggle());
        bar.AddChild(Ui.SecondaryButton("Exit fullscreen (Esc)", Icons.ArrowsIn,
            ToggleDiffFullscreen, 12f).Tooltip($"Esc or {Shortcuts.Keys("diff.fullscreen")}"));
        col.AddChild(bar);

        // Same three-way choice as the docked pane, so fullscreen is not the one place a
        // binary file (or an image) still shows an empty text diff.
        col.AddChild(BuildDiffBody(path, diff));
        overlay.AddChild(col);
        return overlay;
    }

    /// <summary>The (path, diff) the fullscreen overlay should show for the active view.</summary>
    private (string Path, GitFileDiff? Diff) CurrentDiffTarget()
    {
        if (View == JunctionView.Commit && _selectedFilePath != null)
            return CommitPane(_commitDetail.Value);
        if (View == JunctionView.Changes && _changeSelPath != null)
        {
            // ChangesView, not the raw load: a file whose staging is still in flight has
            // already moved sides in the list, and its diff has to move with it or the pane
            // beside the row it just left goes blank until git answers.
            return (_changeSelPath, ChangesDiffFor(ChangesView, _changeSelStaged, _changeSelPath));
        }
        return (_selectedFilePath ?? "", null);
    }

    private enum ExternalDiffMode { Commit, Staged, Unstaged }

    /// <summary>A Ctrl+D that waits for the open file's patch in the Commit tab: the commit's
    /// file-at-a-time source and the file. Taken by the next file patch that lands, which runs
    /// it again only when that is this file and it is still the open one.</summary>
    private (object? Source, string? Path) _editorDiffOnLanding;

    // Ctrl+D in the Commit / Changes views: open the selected file's diff in VS Code
    // (`code --wait --diff <left> <right>`). Reuses ExternalDiffLauncher's PATH/.cmd
    // resolution and its temp-file plumbing; --wait keeps the launched process alive
    // until the diff tab closes so its temp files survive, then are cleaned on exit.
    private async void OpenSelectedDiffExternally()
    {
        if (ActiveRepo is not { } repo) return;

        // The Commit tab acts on the open file's own diff, not on the one the pane keeps on
        // screen while the open file's patch is on its way (CommitPane): asked then, the
        // refusal below read the kept file while the launch opened the selected one. Until
        // that patch lands it is not known whether the file is binary, so the key waits for
        // it (AskFilePatch's landing comes back here).
        GitFileDiff? target;
        if (View == JunctionView.Commit && _selectedFilePath is { } open)
        {
            var detail = _commitDetail.Value;
            target = CommitDiffFor(detail, open);   // asks for the patch if nothing has yet
            if (target is null && FilePatchPending(detail, open))
            {
                _editorDiffOnLanding = (detail.Patches, open);
                return;
            }
        }
        else if (View == JunctionView.Changes && _changeSelPath is { } shown && !_changeSelConflicted)
        {
            // The same wait in Changes, for a file of a working tree read in part (AskChangePatch).
            var changes = ChangesView;
            target = ChangesDiffFor(changes, _changeSelStaged, shown);   // asks for the diff if nothing has yet
            if (target is null && ChangePatchPending(changes.Patches, _changeSelStaged, shown))
            {
                _editorDiffOnLanding = (changes.Patches, shown);
                return;
            }
        }
        else target = CurrentDiffTarget().Diff;

        // Both sides would be fetched as text, so a binary file reaches VS Code as two
        // temp files of mojibake. The header button is disabled for these; this is the
        // same refusal for the keyboard, which does not go through the button.
        if (target is { IsBinary: true })
        {
            Flash("Binary file — there are no two texts for VS Code to compare");
            return;
        }

        string path;
        ExternalDiffMode mode;
        string? commitHash = null;
        string? baseHash = null;
        if (View == JunctionView.Commit && !string.IsNullOrEmpty(_selectedFilePath) && _detailRange is { } r)
        {
            path = _selectedFilePath!;
            mode = ExternalDiffMode.Commit;
            commitHash = r.HeadHash;
            baseHash = r.BaseHash;
        }
        else if (View == JunctionView.Commit && !string.IsNullOrEmpty(_selectedFilePath) && _detailHash is { } h)
        {
            path = _selectedFilePath!;
            mode = ExternalDiffMode.Commit;
            commitHash = h;
        }
        else if (View == JunctionView.Changes && !string.IsNullOrEmpty(_changeSelPath))
        {
            path = _changeSelPath!;
            mode = _changeSelStaged ? ExternalDiffMode.Staged : ExternalDiffMode.Unstaged;
        }
        else
        {
            Flash("Select a file to diff first");
            return;
        }

        var editor = EditorName(_settings.ExternalTools);
        var opts = EditorLaunchOptions(_settings.ExternalTools);
        Flash($"Opening diff in {editor}…");
        var (ok, err) = await Task.Run(() => LaunchEditorDiff(repo, path, mode, commitHash, baseHash, opts));
        if (!ok) Flash(string.IsNullOrEmpty(err) ? $"Could not open {editor}" : err);
    }

    /// <summary>What Options › External tools chose, as the launcher's executable and
    /// arguments. A custom command is split at its first space: the program, then the
    /// arguments with <c>{left}</c> and <c>{right}</c> for the two files.</summary>
    internal static ExternalToolOptions EditorLaunchOptions(ExternalToolOptions tools)
    {
        switch (tools.Editor)
        {
            case EditorPreset.VisualStudio:
                return new ExternalToolOptions { ExternalDiffToolPath = "devenv", ExternalDiffToolArgs = "/diff {left} {right}" };
            case EditorPreset.Rider:
                return new ExternalToolOptions { ExternalDiffToolPath = "rider", ExternalDiffToolArgs = "diff {left} {right}" };
            case EditorPreset.Custom:
                var command = tools.EditorCommand.Trim();
                if (command.Length == 0) break;
                int space = command.IndexOf(' ');
                var program = space < 0 ? command : command[..space];
                var args = space < 0 ? "{left} {right}" : command[(space + 1)..];
                if (!args.Contains("{left}")) args += " {left} {right}";
                return new ExternalToolOptions { ExternalDiffToolPath = program, ExternalDiffToolArgs = args };
        }
        return new ExternalToolOptions { ExternalDiffToolPath = "code", ExternalDiffToolArgs = "--wait --diff {left} {right}" };
    }

    internal static string EditorName(ExternalToolOptions tools) => tools.Editor switch
    {
        EditorPreset.VisualStudio => "Visual Studio",
        EditorPreset.Rider => "Rider",
        EditorPreset.Custom when tools.EditorCommand.Trim().Length > 0 => "the editor",
        _ => "VS Code",
    };

    // Runs off the UI thread (git show + temp-file writes + process start).
    private static (bool ok, string err) LaunchEditorDiff(
        GitRepository repo, string path, ExternalDiffMode mode, string? commitHash, string? baseHash, ExternalToolOptions opts)
    {
        var request = BuildExternalDiffRequest(repo, path, mode, commitHash, baseHash);
        bool ok = ExternalDiffLauncher.TryLaunch(opts, request, out var err);
        return (ok, err);
    }

    /// <summary>The two sides of the comparison, separated from launching anything so the
    /// choice of sides can be tested without starting an editor.</summary>
    private static ExternalDiffRequest BuildExternalDiffRequest(
        GitRepository repo, string path, ExternalDiffMode mode, string? commitHash, string? baseHash = null)
    {
        string leftLabel, rightLabel, left, right;
        // Set for the one comparison whose right-hand side is a real file: the working tree.
        // VS Code then edits the file in the repository instead of a temp copy that vanishes
        // when the diff tab closes — reading an unstaged diff and fixing what you see there
        // is the same motion, and it used to be silently thrown away.
        string? rightPath = null;
        switch (mode)
        {
            case ExternalDiffMode.Commit:
                var hash = commitHash!;
                leftLabel = baseHash == null ? "parent" : Short7(baseHash);   // range compare: oldest selected
                rightLabel = Short7(hash);
                left = repo.GetFileText(baseHash ?? hash + "^", path) ?? "";   // "" for an added file / root commit
                right = repo.GetFileText(hash, path) ?? "";
                break;
            case ExternalDiffMode.Staged:
                leftLabel = "HEAD"; rightLabel = "index";
                left = repo.GetFileText("HEAD", path) ?? "";
                right = repo.GetIndexFileText(path) ?? "";
                break;
            default: // Unstaged
                leftLabel = "index"; rightLabel = "working";
                left = repo.GetIndexFileText(path) ?? repo.GetFileText("HEAD", path) ?? "";
                right = repo.GetWorkingFileText(path) ?? "";
                // A deleted file has no working copy; the launcher falls back to a temp file
                // holding the empty right-hand side when this path isn't there.
                rightPath = System.IO.Path.Combine(repo.Path,
                    path.Replace('/', System.IO.Path.DirectorySeparatorChar));
                break;
        }

        var request = new ExternalDiffRequest
        {
            RepoPath = repo.Path,
            RelativePath = path,
            LeftLabel = leftLabel,
            LeftContent = left,
            RightLabel = rightLabel,
            RightContent = right,
            RightPath = rightPath,
        };
        return request;
    }
}
