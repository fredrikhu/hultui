using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

public partial class TextInputElement
{
    // ── Atomic runs: stretches of the value drawn as other text ──
    //
    // The value stays the truth and the runs are a view of it: AtomicRuns is a function of the value,
    // called once per change of the value (or of the function, or of Masked), never per frame. Its
    // answer becomes a ShownMap: the shown text and, per run, where it starts in the value and in the
    // shown text. Every path that measures, draws or hit-tests reads the shown text, so each maps its
    // offsets through the map; with no map (no function, an empty answer, or Masked) every mapping is
    // the identity behind one null check, and ShownText is _text itself.
    //
    // The map is built before a new value is committed (Replace, the Text setter, Undo, Redo), so a
    // function that throws leaves the value, the undo history and the old map as they were. A new
    // function or Masked only marks the map stale, and it is built where the field next reads it:
    // a rebuild hands every fresh element the function, and only the live one, which keeps the same
    // reference through PatchFrom, should ever call it.

    private Func<string, IReadOnlyList<AtomicRun>?>? _atomicRuns;
    private ShownMap? _map;
    private bool _mapStale;
    private IReadOnlyList<TextSpan>? _spans;

    // What Copy and Cut last put on the clipboard while runs were drawn: the shown text and the value
    // it stood for, so a paste of that same text puts the value's characters back.
    private (string Shown, string Value)? _lastCopy;

    /// <summary>
    /// Finds the atomic runs of a value: stretches drawn as other text (an escape such as \xE9 for an
    /// undecodable byte, a chip for a token), which the caret, the selection and deletion treat as one
    /// character. Called once each time the value changes, never per frame. Null (the default) or an
    /// empty answer: the value is drawn as it is. Ignored while <see cref="Masked"/>. Runs are sorted,
    /// apart, at least one character long, show at least one character, keep surrogate pairs whole
    /// and lie inside the value; anything else throws <see cref="InvalidOperationException"/> where
    /// the field first uses the answer (an edit, a layout, a render), and so does a value holding an
    /// unpaired surrogate that no run covers; an edit that would throw is not made. Compared by
    /// reference, so hand the same function each build.
    /// </summary>
    public Func<string, IReadOnlyList<AtomicRun>?>? AtomicRuns
    {
        get => _atomicRuns;
        set
        {
            if (ReferenceEquals(_atomicRuns, value)) return;
            _atomicRuns = value;
            _mapStale = true;
            MarkLayoutDirty(); // the content is measured on what is shown
            MarkPaintDirty();
            NotifyAccessibilityPropertyChanged(Accessibility.AccessibilityProperties.Value);
        }
    }

    /// <summary>The map for the value, built here when the function or Masked changed since; the
    /// caret and the anchor are then kept out of the runs it found.</summary>
    private ShownMap? Map
    {
        get
        {
            if (!_mapStale) return _map;
            var map = BuildShownMap(_text, _atomicRuns, _spans);
            _map = map;
            _mapStale = false;
            _cursorPos = SnapToBoundary(_cursorPos);
            _selectionStart = SnapToBoundary(_selectionStart);
            return map;
        }
    }

    /// <summary>Makes <paramref name="map"/>, built for the value being committed, the field's.</summary>
    private void SetMap(ShownMap? map)
    {
        _map = map;
        _mapStale = false;
    }

    /// <summary>Optional paint-only colour spans over the value (e.g. mask-token highlighting), in
    /// the value's offsets. The caret and the selection still operate on the value; ignored while
    /// masked or composing, and clipped out of atomic runs, which draw in their own style.</summary>
    public IReadOnlyList<TextSpan>? Spans
    {
        get => _spans;
        set
        {
            if (ReferenceEquals(_spans, value)) return;
            _spans = value;
            if (!_mapStale) _map?.MergeSpans(value); // the function is not called again: the value did not change
            MarkPaintDirty();
        }
    }

    /// <summary>Where value offset <paramref name="i"/> is in the shown text.</summary>
    private int ToShown(int i) => Map?.ToShown(i) ?? i;

    /// <summary>The selection as it is shown: what Copy and Cut carry while runs are drawn.</summary>
    internal string SelectedShownText =>
        Map is not { } map || !HasSelection ? SelectedText : map.Shown[map.ToShown(SelectionStart)..map.ToShown(SelectionEnd)];

    /// <summary>Any string as this field would show it, through its <see cref="AtomicRuns"/> (a combo
    /// box's rows): the shown text and the runs' spans, null when no run applies.</summary>
    internal (string Shown, IReadOnlyList<TextSpan>? Spans) ShownFor(string value) =>
        BuildShownMap(value, _atomicRuns, null) is { } map ? (map.Shown, map.Spans) : (value, null);

    /// <summary>The map for <paramref name="value"/> under <paramref name="runs"/>, validated; null
    /// when no run applies. Touches nothing of the field's.</summary>
    private ShownMap? BuildShownMap(string value, Func<string, IReadOnlyList<AtomicRun>?>? runs, IReadOnlyList<TextSpan>? spans)
    {
        if (runs is null || Masked) return null;
        var found = runs(value);
        if (found is null || found.Count == 0) return null;

        var array = new AtomicRun[found.Count];
        int end = 0;
        for (int i = 0; i < array.Length; i++)
        {
            var run = found[i];
            if (run.Length < 1 || run.Start < end || run.End > value.Length || string.IsNullOrEmpty(run.Shown)
                || SplitsPair(value, run.Start) || SplitsPair(value, run.End))
                throw BadRuns($"run {i} at [{run.Start}, {run.End}) with {run.Shown?.Length ?? 0} shown characters " +
                    $"is empty, shows nothing, overlaps or comes before run {i - 1}, leaves the value of length " +
                    $"{value.Length} or splits a surrogate pair");
            array[i] = run;
            end = run.End;
        }

        // The shaper cannot take an unpaired surrogate, so a run must cover each.
        int r = 0;
        for (int i = 0; i < value.Length; i++)
        {
            while (r < array.Length && array[r].End <= i) r++;
            if (r < array.Length && array[r].Start <= i) { i = array[r].End - 1; continue; }
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) { i++; continue; }
            if (char.IsSurrogate(c))
                throw BadRuns($"the unpaired surrogate U+{(int)c:X4} at {i} is in no run");
        }

        var map = new ShownMap(value, array);
        map.MergeSpans(spans);
        return map;
    }

    private static bool SplitsPair(string value, int offset) =>
        offset > 0 && offset < value.Length && char.IsHighSurrogate(value[offset - 1]) && char.IsLowSurrogate(value[offset]);

    private InvalidOperationException BadRuns(string what) =>
        new($"AtomicRuns: {what}{(Origin is { } origin ? $" (the TextInput built at {origin})" : "")}.");

    /// <summary>
    /// The value as it is drawn when atomic runs apply: the shown text, the runs, and where each run
    /// starts in the value and in the shown text, with the spans the field draws it with (the runs'
    /// own and the app's, mapped and clipped out of the runs) merged once, so a frame allocates
    /// nothing.
    /// </summary>
    private sealed class ShownMap
    {
        public readonly string Shown;
        public readonly AtomicRun[] Runs;
        private readonly int[] _shownStarts;
        /// <summary>The runs' own spans, in shown offsets.</summary>
        public readonly TextSpan[] RunSpans;

        /// <summary>The spans to draw the shown text with: sorted, apart.</summary>
        public TextSpan[] Spans { get; private set; }

        public ShownMap(string value, AtomicRun[] runs)
        {
            Runs = runs;
            _shownStarts = new int[runs.Length];
            RunSpans = new TextSpan[runs.Length];
            var shown = new System.Text.StringBuilder(value.Length + runs.Length * 4);
            int at = 0;
            for (int i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                shown.Append(value, at, run.Start - at);
                _shownStarts[i] = shown.Length;
                RunSpans[i] = new TextSpan(shown.Length, run.Shown.Length, run.Color, Decoration: run.Decoration);
                shown.Append(run.Shown);
                at = run.End;
            }
            shown.Append(value, at, value.Length - at);
            Shown = shown.ToString();
            Spans = RunSpans;
        }

        private int ShownEnd(int run) => _shownStarts[run] + Runs[run].Shown.Length;

        /// <summary>How far the shown text is ahead of the value after the first <paramref name="runs"/> runs.</summary>
        private int ShiftAfter(int runs) => runs == 0 ? 0 : ShownEnd(runs - 1) - Runs[runs - 1].End;

        /// <summary>Value offset <paramref name="i"/> in the shown text; inside a run, the run's start.</summary>
        public int ToShown(int i)
        {
            int k = CountEndingBy(i);
            if (k < Runs.Length && Runs[k].Start < i) return _shownStarts[k];
            return i + ShiftAfter(k);
        }

        /// <summary>Shown offset <paramref name="s"/> in the value. Inside a run's shown text: the run's
        /// start for a negative bias, its end for a positive one, the nearer edge for none.</summary>
        public int FromShown(int s, int bias)
        {
            int k = RunAtShown(s);
            if (k >= 0)
            {
                if (bias == 0) bias = s - _shownStarts[k] <= ShownEnd(k) - s ? -1 : 1;
                return bias < 0 ? Runs[k].Start : Runs[k].End;
            }
            int lo = 0, hi = Runs.Length; // runs whose shown text ends by s
            while (lo < hi) { int mid = (lo + hi) / 2; if (ShownEnd(mid) <= s) lo = mid + 1; else hi = mid; }
            return s - ShiftAfter(lo);
        }

        /// <summary>The run whose shown text has <paramref name="s"/> strictly inside, or −1.</summary>
        public int RunAtShown(int s)
        {
            int lo = 0, hi = Runs.Length;
            while (lo < hi) { int mid = (lo + hi) / 2; if (ShownEnd(mid) <= s) lo = mid + 1; else hi = mid; }
            return lo < Runs.Length && _shownStarts[lo] < s ? lo : -1;
        }

        /// <summary>The run with value offset <paramref name="i"/> strictly inside, or −1.</summary>
        public int RunIndexContaining(int i)
        {
            int k = CountEndingBy(i);
            return k < Runs.Length && Runs[k].Start < i ? k : -1;
        }

        /// <summary>The run starting exactly at <paramref name="i"/>, or −1.</summary>
        public int RunStartingAt(int i)
        {
            int k = CountEndingBy(i);
            return k < Runs.Length && Runs[k].Start == i ? k : -1;
        }

        public int RunEndingAt(int i)
        {
            int k = CountEndingBy(i);
            return k > 0 && Runs[k - 1].End == i ? k - 1 : -1;
        }

        // How many runs end at or before value offset i.
        private int CountEndingBy(int i)
        {
            int lo = 0, hi = Runs.Length;
            while (lo < hi) { int mid = (lo + hi) / 2; if (Runs[mid].End <= i) lo = mid + 1; else hi = mid; }
            return lo;
        }

        /// <summary>Merges the app's spans (value offsets) with the runs' (shown offsets): each app
        /// span is cut where runs interrupt it and moved to shown offsets.</summary>
        public void MergeSpans(IReadOnlyList<TextSpan>? app)
        {
            if (app is null || app.Count == 0) { Spans = RunSpans; return; }
            var merged = new List<TextSpan>(app.Count + RunSpans.Length);
            int r = 0;
            foreach (var span in app)
            {
                int start = span.Start, end = span.End;
                for (int k = CountEndingBy(start); start < end; k++)
                {
                    // The stretch of the span before run k (or to its end, past the last run).
                    int gapEnd = k < Runs.Length ? Math.Min(end, Runs[k].Start) : end;
                    if (gapEnd > start)
                    {
                        int shownStart = start + ShiftAfter(k);
                        while (r < RunSpans.Length && RunSpans[r].Start < shownStart) merged.Add(RunSpans[r++]);
                        merged.Add(span with { Start = shownStart, Length = gapEnd - start });
                    }
                    if (k >= Runs.Length) break;
                    start = Math.Max(start, Runs[k].End);
                }
            }
            while (r < RunSpans.Length) merged.Add(RunSpans[r++]);
            Spans = [.. merged];
        }
    }
}
