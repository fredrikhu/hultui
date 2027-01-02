using System.Numerics;
using System.Runtime.InteropServices;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

// A text area that does not wrap (docs/ELEMENTS.md §16, "Lines that do not wrap"): each hard line is one row,
// however long, and the area scrolls sideways to the end of the widest.
//
// Its rows are found by the same pass as a wrapped area's (ComputeLineStarts), at a width no line reaches, so an
// edit works out only the lines it touched; what differs is that every line's width is kept (_lineWidths), for the
// widest of them is how far the area scrolls.
public partial class TextAreaElement
{
    // The width such an area wraps at. Not infinity: the passes subtract widths to compare them.
    private const float NoWrap = float.MaxValue;

    // A row longer than this is cut to what shows before it is drawn, in a face where a character's place is its
    // count (RowAdvance). Shaping a line of a minified file whole, for every key typed in it, is what it saves.
    internal const int LongRow = 2048;

    // Such a cut starts at a multiple of this, so that a scroll mostly draws the string it drew before.
    private const int CutStep = 256;

    private sealed class SidewaysScroll(TextAreaElement area)
    {
        public readonly Scrollbar Bar = new(area);
        public float Offset;
        // The widest line, as of the last pass over the line starts.
        public float Widest;
        // Where in its row each shown string starts, beside _shown and _shownNext.
        public int[] Cuts = [], CutsNext = [];
        public bool DraggingBar;
        public float GrabOffset;
    }

    // None while the area wraps.
    private SidewaysScroll? _sideways;

    /// <summary>
    /// Whether a line too long for the area goes on in the next row. True, the default. False for code and other
    /// text whose lines mean something: each is one row, and the area scrolls sideways, by a bar, the wheel with
    /// Shift, a finger, and with the caret.
    /// <para>The builder is <c>.WordWrap(false)</c>.</para>
    /// </summary>
    public bool WordWrap
    {
        get => _sideways is null;
        set
        {
            if (WordWrap == value) return;
            _sideways = value ? null : new(this);
            _sideways?.Bar.CopyFrom(_bar);
            if (_sideways is { } sideways) sideways.Bar.ThemeThumb = _bar.ThemeThumb;
            // A width taken by its count is not the measured one to the bit, and wrapping compares those.
            _widthsText = null;
            InvalidateLines();
            _needsScrollToCursor |= _focused;
            MarkPaintDirty();
        }
    }

    /// <summary>How far the text is scrolled sideways, in pixels. Always 0 while it wraps (<see cref="WordWrap"/>).
    /// Setting it clamps to the widest line.</summary>
    public float ScrollOffsetX
    {
        get => _sideways?.Offset ?? 0f;
        set
        {
            if (_sideways is not { } sideways) return;
            float clamped = Math.Clamp(value, 0, MaxScrollX());
            if (clamped == sideways.Offset) return;
            sideways.Offset = clamped;
            MarkPaintDirty();
        }
    }

    // ──── Where the text is ────

    /// <summary>The part of the content box the text shows in: what the line numbers leave of it.</summary>
    private Rect TextBox(Rect contentBox)
    {
        float numbers = Math.Min(LineNumbersWidth(), contentBox.Width);
        return numbers == 0f ? contentBox
            : new Rect(contentBox.X + numbers, contentBox.Y, contentBox.Width - numbers, contentBox.Height);
    }

    /// <summary><see cref="TextBox"/> in the window.</summary>
    internal Rect WindowTextBox => TextBox(WindowContentBox);

    /// <summary>The width the text wraps at in a content box <paramref name="contentWidth"/> wide.</summary>
    private float WrapWidthIn(float contentWidth) =>
        _sideways is not null ? NoWrap
        : _lineNumbers is null ? contentWidth
        : Math.Max(1f, contentWidth - LineNumbersWidth());

    // ──── How far it scrolls ────

    private float SidewaysExtent()
    {
        if (_sideways is not { } sideways) return 0f;
        GetLineStarts(NoWrap, ResolvedInherited);
        // Room past the widest line for the caret at its end, clear of the bar down the side.
        return sideways.Widest + CursorWidth + _bar.Width;
    }

    /// <summary>A line is too long for the area, and it does not wrap.</summary>
    internal bool ScrollsSideways =>
        _sideways is { } sideways && SidewaysExtent() > 0 && sideways.Widest > TextBox(Layout.AbsoluteContentBox).Width;

    private float MaxScrollX() =>
        ScrollsSideways ? SidewaysExtent() - TextBox(Layout.AbsoluteContentBox).Width : 0f;

    /// <summary>The height the bar along the bottom takes from the rows: the last of them scrolls clear of it.</summary>
    private float BottomBar() => ScrollsSideways ? _sideways!.Bar.Width : 0f;

    private bool ScrollSidewaysTo(float offset)
    {
        float before = ScrollOffsetX;
        ScrollOffsetX = offset;
        return ScrollOffsetX != before;
    }

    /// <summary>Scrolls sideways by the least that shows <paramref name="x"/>, a place in the text, with
    /// <paramref name="margin"/> either side of it.</summary>
    private void RevealSideways(float x, float margin)
    {
        if (_sideways is not { } sideways) return;
        float width = TextBox(Layout.AbsoluteContentBox).Width;
        margin = Math.Clamp(margin, 0f, Math.Max(0f, (width - CursorWidth) / 3));
        float offset = sideways.Offset;
        if (x - margin < offset) offset = x - margin;
        else if (x + CursorWidth + margin > offset + width) offset = x + CursorWidth + margin - width;
        ScrollOffsetX = offset;
    }

    // ──── The lines ────

    // As WrapLines, where no line wraps: each line's start, and its width.
    private void TakeLines(List<int> into, int line, int pos, int endLine, ResolvedInheritedStyle style)
    {
        float advance = _renderCtx?.MonospaceAsciiAdvance(style) ?? 0f;
        for (; line < endLine; line++)
        {
            into.Add(pos);
            int end = HardLineEnd(pos);
            if (float.IsNaN(_lineWidths[line]))
            {
                var text = _text.AsSpan(pos, end - pos);
                _lineWidths[line] = text.Length == 0 ? 0f
                    : advance > 0f && IsPrintableAscii(text) ? text.Length * advance
                    : _renderCtx is not null ? _renderCtx.MeasureTextWidth(text, style)
                    : MeasureSubstring(pos, text.Length, style);
            }
            pos = end + 1;
        }
    }

    private static float Widest(ReadOnlySpan<float> widths)
    {
        float widest = 0f;
        int i = 0;
        if (Vector.IsHardwareAccelerated && widths.Length >= Vector<float>.Count)
        {
            var vectors = MemoryMarshal.Cast<float, Vector<float>>(widths);
            var most = Vector<float>.Zero;
            foreach (var v in vectors) most = Vector.Max(most, v);
            for (int k = 0; k < Vector<float>.Count; k++) widest = Math.Max(widest, most[k]);
            i = vectors.Length * Vector<float>.Count;
        }
        for (; i < widths.Length; i++) widest = Math.Max(widest, widths[i]);
        return widest;
    }

    // ──── A long row ────

    /// <summary>
    /// The advance that places every character of row [<paramref name="start"/>, <paramref name="end"/>) by its
    /// count, where the row is long and its face and characters allow it: printable ASCII in a face the context
    /// proves monospace for that. 0 for any other row, which is laid out whole.
    /// </summary>
    private float RowAdvance(int start, int end, ResolvedInheritedStyle style)
    {
        if (_sideways is null || end - start <= LongRow || _renderCtx is null) return 0f;
        float advance = _renderCtx.MonospaceAsciiAdvance(style);
        return advance > 0f && IsPrintableAscii(_text.AsSpan(start, end - start)) ? advance : 0f;
    }

    /// <summary>What is drawn of row [<paramref name="start"/>, <paramref name="end"/>): all of it, or of a long one
    /// what shows, from a multiple of <see cref="CutStep"/>. Offsets in the row.</summary>
    private (int From, int To) ShownPart(int start, int end, ResolvedInheritedStyle style)
    {
        float advance = RowAdvance(start, end, style);
        if (advance == 0f) return (0, end - start);
        int length = end - start;
        int first = Math.Clamp((int)(ScrollOffsetX / advance), 0, length) / CutStep * CutStep;
        int across = (int)(TextBox(Layout.AbsoluteContentBox).Width / advance) + 2;
        return (first, Math.Min(length, first + across + CutStep));
    }

    // As ShowLines, for rows that may be cut: what was drawn of a row last time is drawn again while the same
    // part of it shows.
    private void ShowLinesAcross(SidewaysScroll sideways, List<int> starts, int first, int last, int keptFrom, int keptCount)
    {
        if (sideways.CutsNext.Length < last - first + 1) sideways.CutsNext = new int[_shownNext.Length];
        var style = ResolvedInherited;
        for (int i = first; i <= last; i++)
        {
            var (start, end) = VisualLineRange(starts, i);
            var (from, to) = ShownPart(start, end, style);
            sideways.CutsNext[i - first] = from;
            string? kept = i >= keptFrom && i < keptFrom + keptCount && sideways.Cuts[i - keptFrom] == from ? _shown[i - keptFrom] : null;
            _shownNext[i - first] = end <= start ? null
                : kept is not null && kept.Length == to - from ? kept
                : _text[(start + from)..(start + to)];
        }
        (sideways.Cuts, sideways.CutsNext) = (sideways.CutsNext, sideways.Cuts);
    }
}
