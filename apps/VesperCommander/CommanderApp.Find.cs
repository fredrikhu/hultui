using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using VesperCommander.Theme;

namespace VesperCommander;

public partial class CommanderApp
{
    // ── Find files (Alt+F7) ──────────────────────────────────────────────
    private bool _findOpen;
    private char _findSide;
    private string _findPattern = "";
    private string _findContains = "";
    private bool _findRecursive, _findMatchCase, _findRegex, _findHidden, _findArchives;
    // Scope limits, seeded from Settings and sticky across opens (like the option chips above).
    private int _findMaxDepth;            // folder levels below the root; 0 = unlimited
    private string _findExclude = "";     // ";"-separated folder patterns, e.g. ".git;.vs"
    private readonly List<FindEngine.Hit> _findResults = new();   // main-thread only
    private readonly System.Collections.Concurrent.ConcurrentQueue<FindEngine.Hit> _findIncoming = new();
    private long _lastFindRepaint;
    private int _findSel;
    private int _findScanned, _findApproxTotal, _findDenied;
    private bool _findSearching;
    private System.Threading.CancellationTokenSource? _findCts;
    private bool _pendingFindFocus;
    private bool _pendingFindScroll;   // keyboard nav moved _findSel → reveal it after build
    private readonly Ref<TextInputElement> _findPatternRef = new();
    private readonly Ref<VirtualListElement<FindRowItem>> _findVList = new();
    private readonly Ref<ScrollViewElement> _findScrollRef = new();   // the inline (small-set) list

    // Dialog size (session-remembered) and the live corner-grip drag. Width sizes the card;
    // height sizes the results area (the one part worth growing). Defaults match the original
    // fixed layout.
    private float _findW = 560f;
    private float _findListH = 360f;
    private bool _findResizing;
    private float _findResizeX0, _findResizeY0, _findResizeW0, _findResizeH0;
    private const float FindMinW = 460f, FindMinListH = 160f;

    private const int FindResultCap = 2000;
    /// <summary>Upper stop for the depth stepper — past this a bound stops meaning anything
    /// a real tree would notice, and "Unlimited" is one click away at the other end.</summary>
    private const int MaxFindDepth = 32;

    /// <summary>How the depth stepper reads. 0 is unbounded (the default, so an untouched
    /// dialog searches exactly as it always did); N counts folder levels *below* the search
    /// root, so "1 level" means this folder and its immediate subfolders and no further.</summary>
    private static string DepthLabel(int d) => d <= 0 ? "Unlimited" : d == 1 ? "1 level" : $"{d} levels";

    /// <summary>The depth bound as a number field, 0..<see cref="MaxFindDepth"/>, reading
    /// <see cref="DepthLabel"/> so 0 says "Unlimited". Shared by the dialog and Options.</summary>
    private static NumericUpDownElement DepthField(int value, Action<int> set, string id)
    {
        var n = NumericUpDown.New(value, 0, MaxFindDepth)
            .Format(v => DepthLabel((int)v))
            .OnValueChanged(v => set((int)v));
        n.AutomationId = id;
        n.AccessibleName = "Max search depth";
        return n;
    }

    /// <summary>Adopt the persisted find defaults. Called at start-up and after Options is
    /// saved; between those the dialog keeps whatever the user sets in it.</summary>
    private void SeedFindDefaults()
    {
        _findMaxDepth = Math.Clamp(_settings.FindMaxDepth, 0, MaxFindDepth);
        _findExclude = _settings.FindExcludeFolders;
    }

    /// <summary>Depth and excludes are the "set once" half of the dialog, so a change made
    /// there becomes the default for the next search too. Written only when it actually
    /// changed — closing the dialog shouldn't rewrite settings.json every time.</summary>
    private void PersistFindDefaults()
    {
        if (_findMaxDepth == _settings.FindMaxDepth && _findExclude == _settings.FindExcludeFolders) return;
        _settings.FindMaxDepth = _findMaxDepth;
        _settings.FindExcludeFolders = _findExclude;
        SettingsStore.Save(_settings);
    }

    private void OpenFind(char side)
    {
        if (AnyOverlayOpen) return;
        _findSide = side;
        _findOpen = true;
        _findPattern = ""; _findContains = "";
        _findRecursive = false;
        _findResults.Clear(); _findSearchGen++;
        _findSel = 0; _findScanned = 0; _findApproxTotal = 0; _findDenied = 0;
        _findSearching = false;
        _pendingFindFocus = true;
        MarkDirty();
    }

    private void CloseFind()
    {
        StopFind();
        PersistFindDefaults();
        _findOpen = false;
        PaneRef(_findSide).Current?.Focus();
        MarkDirty();
    }

    private void StopFind()
    {
        _findCts?.Cancel();
        _findCts = null;
        _findSearching = false;
    }

    /// <summary>(Re)start the search from the current inputs. Cancels any running search.
    /// The walk runs off-thread; hits queue lock-free and a throttled repaint drains them,
    /// so a big recursive search never floods the UI thread. Empty query ⇒ idle.</summary>
    private void RunFind()
    {
        StopFind();
        _findResults.Clear(); _findSearchGen++;
        _findIncoming.Clear();
        _findSel = 0; _findScanned = 0; _findApproxTotal = 0; _findDenied = 0;
        if (_findPattern.Length == 0 && _findContains.Length == 0) { MarkDirty(); return; }

        _findSearching = true;
        var cts = new System.Threading.CancellationTokenSource();
        _findCts = cts;
        var opts = new FindEngine.Options(
            _findPattern, _findContains.Length > 0 ? _findContains : null,
            _findRecursive, _findMatchCase, _findRegex, _findHidden, _findArchives, _sevenZip,
            _findMaxDepth, _findExclude);
        string root = Dir(_findSide);

        // Callbacks run on the walker thread. We do NOT marshal + MarkDirty per hit (that
        // rebuilds the whole result list every time and saturates the UI thread on a large
        // recursive search). Instead hits enqueue lock-free and FindRepaint coalesces the
        // UI refresh to ≤ ~12/s; DrainFindResults moves them onto the list during Build.
        var task = FindEngine.Run(root, opts,
            onHit: h => { if (!cts.IsCancellationRequested) { _findIncoming.Enqueue(h); FindRepaint(); } },
            onProgress: (s, t) => { if (!cts.IsCancellationRequested) { _findScanned = s; _findApproxTotal = t; FindRepaint(); } },
            onDenied: _ => { if (!cts.IsCancellationRequested) { System.Threading.Interlocked.Increment(ref _findDenied); FindRepaint(); } },
            cts.Token);
        task.ContinueWith(_ => Application.InvokeOnMainThread(() =>
        {
            if (_findCts == cts) { _findSearching = false; MarkDirty(); }   // final refresh drains the tail
        }));
    }

    /// <summary>Coalesced repaint request from the walker thread — at most one queued
    /// MarkDirty per ~80 ms, regardless of how fast hits arrive.</summary>
    private void FindRepaint()
    {
        var now = Environment.TickCount64;
        if (now - _lastFindRepaint < 80) return;
        _lastFindRepaint = now;
        Application.InvokeOnMainThread(MarkViewDirty);   // the dialog's results: the parts stay
    }

    /// <summary>Move queued hits onto the (main-thread-only) results list, honoring the cap.
    /// Called from Build so the list reflects the walk without per-hit marshalling.</summary>
    private void DrainFindResults()
    {
        while (_findResults.Count < FindResultCap && _findIncoming.TryDequeue(out var h))
            _findResults.Add(h);
    }

    private void JumpFindResult(char side)
    {
        if (_findSel < 0 || _findSel >= _findResults.Count) return;
        var h = _findResults[_findSel];
        _findOpen = false; StopFind(); PersistFindDefaults();
        _active = side;
        // Land the cursor on the hit (or on the folder itself if the hit is a folder).
        NavigateTo(side, h.IsDir ? h.FullPath : h.ParentDir, focusChildName: h.IsDir ? null : h.Name);
        PaneRef(side).Current?.Focus();
    }

    private void HandleFindKey(KeyDownEvent e)
    {
        switch (e.Key)
        {
            case KeyCode.Escape:
                if (_findSearching) StopFind(); else CloseFind();
                e.StopPropagation = true; break;
            case KeyCode.Up:
                _findSel = Math.Max(0, _findSel - 1); _pendingFindScroll = true; MarkViewDirty(); e.StopPropagation = true; break;
            case KeyCode.Down:
                _findSel = Math.Min(Math.Max(0, _findResults.Count - 1), _findSel + 1); _pendingFindScroll = true; MarkViewDirty(); e.StopPropagation = true; break;
            case KeyCode.PageUp:
                _findSel = Math.Max(0, _findSel - FindPageRows()); _pendingFindScroll = true; MarkViewDirty(); e.StopPropagation = true; break;
            case KeyCode.PageDown:
                _findSel = Math.Min(Math.Max(0, _findResults.Count - 1), _findSel + FindPageRows()); _pendingFindScroll = true; MarkViewDirty(); e.StopPropagation = true; break;
            // Ctrl+R flips the scope segment (This folder ↔ Recursive) without leaving the field.
            case KeyCode.R when e.Modifiers.HasFlag(KeyModifiers.Ctrl):
                _findRecursive = !_findRecursive; RunFind(); e.StopPropagation = true; break;
            // Ctrl+L hands the whole result set to the pane the search ran from, so the normal
            // pane machinery can operate on it (Total Commander's "feed to listbox").
            case KeyCode.L when e.Modifiers.HasFlag(KeyModifiers.Ctrl):
                FeedResultsToPane(_findSide); e.StopPropagation = true; break;
            case KeyCode.Enter:
                if (_findResults.Count > 0)
                {
                    // Ctrl+Enter opens the hit in the other pane.
                    char target = KeyChord.IsPrimaryHeld(e.Modifiers)
                        ? (_findSide == 'L' ? 'R' : 'L') : _findSide;
                    JumpFindResult(target);
                }
                else if (!_findRecursive)
                {
                    _findRecursive = true; RunFind();   // escalate a fruitless shallow search
                }
                e.StopPropagation = true; break;
            // Text keys fall through to the focused pattern field (OnTextChanged re-runs).
        }
    }

    /// <summary>Rows one Page key jumps — a viewport of results minus a row of overlap.</summary>
    private int FindPageRows() => Math.Max(1, (int)(_findListH / RowHeight) - 1);

    /// <summary>Live corner-grip resize (called from the root pointer-move handler). Grows the
    /// card width and the results height from where the drag began, clamped to the window.</summary>
    private void UpdateFindResize(float x, float y)
    {
        float maxW = Math.Max(FindMinW, (_window.LayoutWidth > 0 ? _window.LayoutWidth : 1240f) - 80f);
        float maxH = Math.Max(FindMinListH, (_window.LayoutHeight > 0 ? _window.LayoutHeight : 800f) - 320f);
        // The card is horizontally centred, so it grows from both edges — double the width
        // delta so the right edge tracks the mouse 1:1. It's top-aligned vertically, so the
        // bottom edge already follows the mouse and the height delta stays as-is.
        _findW = Math.Clamp(_findResizeW0 + 2f * (x - _findResizeX0), FindMinW, maxW);
        _findListH = Math.Clamp(_findResizeH0 + (y - _findResizeY0), FindMinListH, maxH);
        MarkViewDirty();   // the card is the view's; no part shows its size
    }

    /// <summary>Collapse a path to fit <paramref name="budget"/> px the way the breadcrumb does:
    /// keep the drive, drop leading folders behind a "…", and keep as many trailing folders as
    /// fit (the leaf always survives). Returns the path unchanged when it already fits.</summary>
    private static string CollapsePath(string path, float budget)
    {
        if (budget <= 0 || EstTextWidth(path, mono: true) <= budget) return path;
        char[] seps = { System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar };
        string sep = System.IO.Path.DirectorySeparatorChar.ToString();
        string root = System.IO.Path.GetPathRoot(path) ?? "";
        string head = root.TrimEnd(seps);                                  // "C:"
        var segs = (path.Length > root.Length ? path[root.Length..] : "").Split(seps, StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length == 0) return path;

        float used = EstTextWidth(head + sep + "…", mono: true);
        var kept = new List<string>();
        for (int i = segs.Length - 1; i >= 0; i--)
        {
            float w = EstTextWidth(sep + segs[i], mono: true);
            if (kept.Count > 0 && used + w > budget) break;                // always keep the leaf
            used += w; kept.Insert(0, segs[i]);
        }
        if (kept.Count == segs.Length) return path;                        // nothing dropped after all
        return head + sep + "…" + sep + string.Join(sep, kept);
    }

    // ── Find overlay ─────────────────────────────────────────────────────
    private Element BuildFind()
    {
        DrainFindResults();   // pull queued hits onto the list before rendering
        // Collapse the path breadcrumb-style ("C:\…\a\b\c") so a deep folder can't wrap the
        // header onto a second line. Budget = card width minus the title, close ✕ and paddings.
        float pathBudget = _findW - 28f - EstTextWidth("Find files", mono: false) - 8f - 30f;
        var card = Card(_findW, "Find files", CollapsePath(Dir(_findSide), pathBudget), Glyphs.Search);

        // Pattern + optional "containing text" inputs.
        card.AddChild(FindInputRow(Glyphs.Search, _findPattern, "*.rs, name fragment, or /regex/…",
            _findPatternRef, v => { _findPattern = v; RunFind(); }));
        card.AddChild(FindInputRow(Glyphs.TextContent, _findContains, "Containing text (optional)…",
            null, v => { _findContains = v; RunFind(); }));

        // Scope + option toggles.
        var controls = Flex.Row(gap: 14).AlignItems(AlignItems.Center)
            .Padding(new Thickness(8, 14, 10, 14))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
        controls.AddChild(Seg(
            ("This folder", !_findRecursive, () => { _findRecursive = false; RunFind(); }),
            ("Recursive", _findRecursive, () => { _findRecursive = true; RunFind(); })));
        controls.AddChild(FindCheck("Match case", _findMatchCase, () => { _findMatchCase = !_findMatchCase; RunFind(); }));
        controls.AddChild(FindCheck("Regex", _findRegex, () => { _findRegex = !_findRegex; RunFind(); }));
        controls.AddChild(FindCheck("Hidden", _findHidden, () => { _findHidden = !_findHidden; RunFind(); }));
        controls.AddChild(FindCheck("Archives", _findArchives, () => { _findArchives = !_findArchives; RunFind(); }));
        card.AddChild(controls);
        card.AddChild(FindScopeRow());

        card.AddChild(BuildFindBody());
        card.AddChild(BuildFindFooter());
        card.AddChild(FindResizeGrip());   // absolute — pinned to the card's corner, over the footer
        return Backdrop(card, "Find files", topAligned: true, topPad: 70f);
    }

    private Element FindInputRow(string icon, string value, string placeholder,
        Ref<TextInputElement>? refBox, Action<string> onChange)
    {
        var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center)
            .Padding(new Thickness(8, 14, 8, 14))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
        row.AddChild(Ui.Icon(icon, 14f, Nocturne.On(0.45)));
        // Explicit height: a flex-only TextInput collapses its content box and paints
        // neither text nor placeholder (known HultUI gotcha). 30 clears the 13.5px field
        // font's ascenders/descenders — 22 clipped them top and bottom.
        var input = Ui.Field(TextInput.New(value));
        input.PlaceholderText(placeholder);
        input.OnTextChanged(v => onChange(v));
        if (refBox != null) input.WithRef(refBox);
        row.AddChild(input);
        return row;
    }

    /// <summary>The two scope limits — folders to skip, and how deep to go. On their own row
    /// rather than in the chip row above so the chips keep their single line at the dialog's
    /// minimum width, and so the exclude field has somewhere to shrink to.</summary>
    private Element FindScopeRow()
    {
        var row = Flex.Row(gap: 10).AlignItems(AlignItems.Center)
            .Padding(new Thickness(8, 14, 8, 14))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));
        row.AddChild(Ui.Icon(Glyphs.Prohibit, 14f, Nocturne.On(0.45)).FlexShrink(0));

        // Same explicit-height rule as the pattern fields: a flex-only TextInput collapses
        // its content box and paints nothing.
        var input = Ui.Field(TextInput.New(_findExclude)).FlexShrink(1);
        input.PlaceholderText("Skip folders: .git;.vs");
        input.OnTextChanged(v => { _findExclude = v; RunFind(); });
        input.AutomationId = "find-exclude";
        row.AddChild(input);

        row.AddChild(Text.New("Depth").FontSize(11.5f).TextColor(Nocturne.Neutral300)
            .MaxLines(1).FlexShrink(0)
            .Tooltip("How many folder levels below this one to search. Unlimited is the default."));
        row.AddChild(DepthField(_findMaxDepth, v => { _findMaxDepth = v; RunFind(); }, "find-depth").FlexShrink(0));
        return row;
    }

    private Element FindCheck(string label, bool on, Action toggle)
    {
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Cursor(CursorType.Pointer);
        var box = Box.New().Width(14).Height(14).CornerRadius(3f)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .BorderColor(on ? Nocturne.Accent : Nocturne.Neutral600).BorderWidth(1.5f)
            .Background(on ? Nocturne.Accent : Color.Transparent);
        if (on) box.AddChild(Ui.Icon(Glyphs.Check, 9f, Nocturne.Accent100));
        row.AddChild(box);
        row.AddChild(Text.New(label).FontSize(11.5f).TextColor(Nocturne.Neutral300));
        row.OnClick(_ => toggle());
        return row;
    }

    private Element BuildFindBody()
    {
        // Idle: nothing typed yet.
        if (_findPattern.Length == 0 && _findContains.Length == 0 && !_findSearching)
            return Box.New().Padding(new Thickness(22, 14, 22, 14))
                .AlignItems(AlignItems.Center)
                .Children(Text.New("Type to filter this folder · ↵ searches recursively")
                    .FontSize(11.5f).TextColor(Nocturne.On(0.40)));

        // No matches (settled, nothing found).
        if (_findResults.Count == 0 && !_findSearching)
        {
            var empty = Flex.Column(gap: 10).Padding(new Thickness(22, 14, 22, 14)).AlignItems(AlignItems.Center);
            empty.AddChild(Text.New($"No matches for \"{_findPattern}\" here")
                .FontSize(12f).TextColor(Nocturne.On(0.55)));
            if (!_findRecursive)
            {
                var btn = Box.New().Cursor(CursorType.Pointer)
                    .Padding(new Thickness(5, 12, 5, 12)).CornerRadius(Nocturne.RadiusSm)
                    .BorderColor(Nocturne.Accent700).BorderWidth(1f);
                var lbl = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
                lbl.AddChild(Text.New("Search recursively").FontSize(11.5f).TextColor(Nocturne.Accent200));
                lbl.AddChild(Ui.Kbd("↵"));
                btn.AddChild(lbl);
                btn.OnClick(_ => { _findRecursive = true; RunFind(); });
                empty.AddChild(btn);
            }
            return empty;
        }

        // Results. Small sets render inline (grow-to-content); large sets virtualize so a
        // recursive search with thousands of hits only realizes the visible rows.
        const int InlineMax = 60;
        if (_findResults.Count <= InlineMax)
        {
            var scroll = ScrollView.Vertical().MaxHeight(_findListH).Padding(new Thickness(6, 6, 6, 6)).WithRef(_findScrollRef);
            var col = Flex.Column(gap: 0);
            for (int i = 0; i < _findResults.Count; i++)
                col.AddChild(FindResultRow(_findResults[i], i == _findSel, i));
            scroll.AddChild(col);
            return scroll;
        }

        // Item rows: the list keeps a row while its hit, its place and whether it is selected are
        // what they were, so a key makes the two rows the selection moves between. The rows used
        // to be made again on every key, each looking its own place up in the results (two
        // IndexOf walks a row, up to 2,000 hits: O(results × rows) a key). What else a row shows
        // — the pattern's tint, the folder it is shown relative to, the row height — makes them
        // all again when it changes.
        var shape = (_findPattern, _findMatchCase, _findRegex, Dir(_findSide), RowHeight);
        if (shape != _findRowShape)
        {
            _findVList.Current?.InvalidateRows();
            // The labels read the folder too, and the list keeps them through InvalidateRows: a new
            // folder is a new delegate, which makes them again.
            if (shape.Item4 != _findRowShape.Item4) _findItemLabel = null;
            _findRowShape = shape;
        }
        return VirtualListElement<FindRowItem>.New()
            .ItemHeight((int)RowHeight)
            .Items(FindRowItems())
            .SelectedIndex(_findSel)
            .RenderWith((item, selected) => FindResultRow(item.Hit, selected, item.Index))
            // Each result is read out as its row shows it (FindResultLabel); it was the Hit record's
            // ToString, every field and the full path. One delegate from build to build, so the
            // list keeps the labels; the folder they are relative to is in the rows' shape, and a
            // change makes a new delegate (above).
            .AccessibleItemLabel(_findItemLabel ??= item => FindResultLabel(item.Hit))
            .WithRef(_findVList)
            .Height(_findListH)
            .Padding(new Thickness(6, 6, 6, 6));
    }

    /// <summary>A row of the find results as its list sees it: the hit and its place among the
    /// results (a click picks it by place). Whether it is selected is the list's.</summary>
    private readonly record struct FindRowItem(FindEngine.Hit Hit, int Index);

    /// <summary>The results as the list's items, over a copy of them taken when they changed: the
    /// mounted list reads its items between builds, and the results grow and clear under it.</summary>
    private sealed class FindRows(FindEngine.Hit[] hits, int search) : IReadOnlyList<FindRowItem>
    {
        public readonly int Search = search;
        public int Count => hits.Length;
        public FindRowItem this[int index] => new(hits[index], index);

        public IEnumerator<FindRowItem> GetEnumerator()
        {
            for (int i = 0; i < hits.Length; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private Func<FindRowItem, string?>? _findItemLabel;

    /// <summary>A result as a screen reader says it, which is what its row shows: the name, a
    /// folder said to be one, where it is (the folder relative to the one searched, or the archive
    /// and the folder inside it; nothing when it is the searched folder itself), the content hits
    /// and a file's size.</summary>
    internal string FindResultLabel(FindEngine.Hit h)
    {
        var sb = new System.Text.StringBuilder(h.Name);
        if (h.IsDir) sb.Append(", folder");
        string where = ArchivePath.TryParse(h.ParentDir) is { } ap
            ? (ap.Internal.Length > 0
                ? System.IO.Path.Combine(System.IO.Path.GetFileName(ap.ArchiveFile), ap.Internal)
                : System.IO.Path.GetFileName(ap.ArchiveFile))
            : RelativeParent(h.ParentDir);
        if (where.Length > 0) sb.Append(", in ").Append(where);
        if (h.ContentHits > 0) sb.Append(", ").Append(h.ContentHits).Append(h.ContentHits == 1 ? " hit" : " hits");
        if (!h.IsDir) sb.Append(", ").Append(FileSystem.ByteCount(h.Size));
        return sb.ToString();
    }

    private FindRows? _findRows;
    /// <summary>Bumped whenever the results are cleared, so a copy of the last search's is not
    /// taken for this one's.</summary>
    private int _findSearchGen;
    private (string, bool, bool, string, float) _findRowShape;

    /// <summary>The results as items: the same copy while they are what they were (a key walk
    /// copies nothing), a new one when hits landed or a search started.</summary>
    private FindRows FindRowItems()
    {
        if (_findRows is not { } rows || rows.Search != _findSearchGen || rows.Count != _findResults.Count)
            _findRows = rows = new FindRows(_findResults.ToArray(), _findSearchGen);
        return rows;
    }

    /// <summary>The matched span in a result name, coloured accent so the match stands out.
    /// Substrings and leading-dot extensions get an exact span; a regex highlights its match;
    /// globs (non-contiguous) get none.</summary>
    private IReadOnlyList<TextSpan>? FindNameSpans(string name)
    {
        var p = _findPattern;
        if (p.Length == 0) return null;
        var cmp = _findMatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        try
        {
            if (_findRegex)
            {
                var m = System.Text.RegularExpressions.Regex.Match(name, p,
                    _findMatchCase ? System.Text.RegularExpressions.RegexOptions.None
                                   : System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return m.Success && m.Length > 0 ? [new TextSpan(m.Index, m.Length, Nocturne.Accent200)] : null;
            }
            if (p.Contains('*') || p.Contains('?')) return null;   // glob spans aren't contiguous
            if (p.Length > 1 && p[0] == '.')
                return name.EndsWith(p, cmp) ? [new TextSpan(name.Length - p.Length, p.Length, Nocturne.Accent200)] : null;
            int idx = name.IndexOf(p, cmp);
            return idx >= 0 ? [new TextSpan(idx, p.Length, Nocturne.Accent200)] : null;
        }
        catch { return null; }
    }

    /// <summary>One result: what it shows is its hit, whether it is selected, the pattern's tint and
    /// the folder searched (see <see cref="BuildFindBody"/>); <paramref name="index"/> is its place,
    /// which a click selects.</summary>
    private Element FindResultRow(FindEngine.Hit h, bool selected, int index)
    {
        FindRowsMade++;
        // Reserve the 1px border on every row (transparent when unselected) so selecting
        // one doesn't nudge its contents inward.
        // Icon · name · size, the size slot only on a file so a folder's name runs to the
        // edge. A 1fr row track: the row is a fixed height and the cells centre in the track.
        var row = Grid.Of(h.IsDir ? "auto 1fr" : "auto 1fr auto", rows: "1fr", gap: 8)
            .AlignItems(AlignItems.Center).Height(RowHeight)
            .Padding(new Thickness(0, 10, 0, 10)).CornerRadius(Nocturne.RadiusSm)
            .BorderWidth(1f).BorderColor(selected ? Nocturne.Accent600 : Color.Transparent)
            .Cursor(CursorType.Pointer);
        if (selected)
            row.Background(Nocturne.Alpha(Nocturne.Accent500, 0.13));

        var fe = new FileEntry(h.Name, h.FullPath, h.IsDir, h.Size, h.Modified);
        row.AddChild(Icons.Draw(Icons.KindFor(fe)).GridColumn(0));

        var name = Flex.Row(gap: 6).AlignItems(AlignItems.Center).GridColumn(1).Overflow(Overflow.Hidden);
        name.AddChild(Ui.Mono(h.Name, 12f, h.IsDir ? Nocturne.DirText : Nocturne.Text)
            .MaxLines(1).TextOverflow(TextOverflow.Ellipsis).Spans(FindNameSpans(h.Name)));
        // Archive member: "· archive.zip › internal" with the archive name amber.
        if (ArchivePath.TryParse(h.ParentDir) is { } ap)
        {
            name.AddChild(Ui.Mono("· ", 10.5f, Nocturne.On(0.42)));
            name.AddChild(Icons.Draw(IconKind.Archive, ArchiveAmber));
            name.AddChild(Ui.Mono(System.IO.Path.GetFileName(ap.ArchiveFile)
                + (ap.Internal.Length > 0 ? " › " + ap.Internal : ""), 10.5f, ArchiveAmber)
                .MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        }
        else
        {
            string parent = RelativeParent(h.ParentDir);
            if (parent.Length > 0)
                name.AddChild(Ui.Mono("· " + parent, 10.5f, Nocturne.On(0.42)).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        }
        if (h.ContentHits > 0)
            name.AddChild(Ui.Mono($"· {h.ContentHits} hit{(h.ContentHits == 1 ? "" : "s")}", 10.5f, Nocturne.Accent300));
        row.AddChild(name);

        if (!h.IsDir)
            row.AddChild(Ui.Mono(FileSystem.ByteCount(h.Size), 10.5f, Nocturne.On(0.45)).GridColumn(2));

        row.OnClick(_ => { _findSel = index; JumpFindResult(_findSide); });
        return row;
    }

    /// <summary>Result rows made so far, for tests.</summary>
    internal int FindRowsMade { get; private set; }

    /// <summary>Parent folder shown relative to the search root when possible (e.g. "src\vfs").</summary>
    private string RelativeParent(string parentDir)
    {
        string root = Dir(_findSide);
        if (PathEquals(parentDir, root)) return "";
        if (parentDir.StartsWith(root, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return parentDir[root.Length..].TrimStart(System.IO.Path.DirectorySeparatorChar,
                System.IO.Path.AltDirectorySeparatorChar);
        return parentDir;
    }

    private Element BuildFindFooter()
    {
        var footer = Flex.Row(gap: 8).AlignItems(AlignItems.Center)
            .Padding(new Thickness(6, 12, 6, 12))
            // Transparent (the card's Surface shows through) with a top hairline —
            // the shared dialog-footer idiom. Bottom radius matches the card.
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(1, 0, 0, 0))
            .CornerRadius(new CornerRadius(0, 0, Nocturne.RadiusLg, Nocturne.RadiusLg));

        if (_findSearching)
        {
            footer.AddChild(Spinner.New(12f));
            footer.AddChild(Ui.Mono($"Searching… {_findScanned} of ~{_findApproxTotal} folders · {_findResults.Count} found",
                10.5f, Nocturne.On(0.55)));
            footer.AddChild(Box.New().FlexGrow(1));
            footer.AddChild(Ui.Kbd("Esc")); footer.AddChild(Ui.Mono("stop", 10.5f, Nocturne.On(0.45)));
        }
        else if (_findResults.Count > 0)
        {
            footer.AddChild(Ui.Mono($"{_findResults.Count} match{(_findResults.Count == 1 ? "" : "es")}"
                + (_findResults.Count >= FindResultCap ? " (capped)" : ""), 10.5f, Nocturne.On(0.55)));
            int inArc = _findResults.Count(h => ArchivePath.InArchive(h.ParentDir));
            if (inArc > 0)
                footer.AddChild(Ui.Mono($" · {inArc} inside archives", 10.5f, ArchiveAmber));
            footer.AddChild(Box.New().FlexGrow(1));
            footer.AddChild(Ui.Kbd("↵")); footer.AddChild(Ui.Mono("jump", 10.5f, Nocturne.On(0.45)));
            footer.AddChild(Ui.Kbd("Ctrl+R")); footer.AddChild(Ui.Mono("scope", 10.5f, Nocturne.On(0.45)));
            footer.AddChild(FeedToPaneButton());
        }
        else
        {
            footer.AddChild(Ui.Kbd("Ctrl+R")); footer.AddChild(Ui.Mono("scope", 10.5f, Nocturne.On(0.45)));
            footer.AddChild(Box.New().FlexGrow(1));
            footer.AddChild(Ui.Kbd("Esc")); footer.AddChild(Ui.Mono("close", 10.5f, Nocturne.On(0.45)));
        }

        if (_findDenied > 0)
        {
            var banner = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
            banner.AddChild(Ui.Icon(Glyphs.Warning, 11f, Nocturne.MarkRed));
            banner.AddChild(Ui.Mono($"{_findDenied} folder{(_findDenied == 1 ? "" : "s")} skipped — access denied",
                10f, Nocturne.MarkRed));
            footer.AddChild(banner);
        }
        return footer;
    }

    /// <summary>"Feed to pane" — hand the hits to the pane the search ran from, where they
    /// become a browsable listing that takes the ordinary file operations. Total Commander
    /// calls this "feed to listbox"; it's the difference between finding a hundred files and
    /// being able to do something with them.</summary>
    private Element FeedToPaneButton()
    {
        var btn = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(4, 10, 4, 10)).CornerRadius(Nocturne.RadiusSm)
            .BorderColor(Nocturne.Accent700).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .Tooltip("Browse the results in the pane — mark, copy, move, delete, rename them there");
        btn.AutomationId = "find-feed-to-pane";
        btn.Role = HultUI.Core.Accessibility.AccessibilityRole.Button;
        btn.AccessibleName = "Feed results to pane";
        btn.AddChild(Text.New("Feed to pane").FontSize(11.5f).TextColor(Nocturne.Accent200));
        btn.AddChild(Ui.Kbd("Ctrl+L"));
        btn.OnClick(_ => FeedResultsToPane(_findSide));
        return btn.HoverBg(Nocturne.Alpha(Nocturne.Accent, 0.12), Color.Transparent);
    }

    /// <summary>The corner resize grip. Absolutely positioned in the card's bottom-right so it
    /// pins to the dialog edge without taking part in (or nudging) the footer's layout.</summary>
    private Element FindResizeGrip()
    {
        // A fully-visible triangle whose tip rests at the rounded corner. We deliberately do NOT
        // overflow it past the edge — the card's Overflow.Hidden would slice the oversized glyph
        // into an odd crescent. Big top/left padding keeps a comfortable hit target.
        var grip = Box.New().Cursor(CursorType.ResizeNWSE)
            .Padding(new Thickness(6, 0, 0, 9))
            .Children(Ui.Icon(Glyphs.ResizeGrip, 14f, Nocturne.On(0.50)))
            .Tooltip("Drag to resize");
        grip.Position.Type = PositionType.Absolute;
        grip.Position.Right = Dimension.Px(1);
        // The glyph carries empty descent space below the triangle, so it reads higher than it
        // sits to the right. Nudge down by ~that descent: only the empty space overflows (clipped
        // invisibly), bringing the triangle's bottom leg level with its right one.
        grip.Position.Bottom = Dimension.Px(-2);
        grip.On<PointerDownEvent>(ev =>
        {
            if (ev.Button != 0) return;
            _findResizing = true;
            _findResizeX0 = ev.Position.X; _findResizeY0 = ev.Position.Y;
            _findResizeW0 = _findW; _findResizeH0 = _findListH;
            ev.StopPropagation = true;
        });
        return grip;
    }
}
