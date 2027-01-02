using System.Globalization;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

// The numbers left of a text area's lines (docs/ELEMENTS.md §16, "Line numbers"). Drawn by the area, in its own
// font: not part of its text, so not selected, copied or read out.
public partial class TextAreaElement
{
    private sealed class NumberColumn
    {
        public int First = 1;

        // How many lines `CountedText` has.
        public string? CountedText;
        public int Lines;

        // The widest digit, in the style's metrics and the context it was measured in.
        public float Digit;
        public ResolvedInheritedStyle DigitStyle;
        public object? DigitContext;

        // The line that row `Row` is of, in version `Version` of the rows.
        public int Version = -1, Row, Line;

        // The numbers drawn last, by how far down they are: a frame that draws the same makes no string.
        public (int Number, string Text)[] Shown = [];

        // The press was on a number: the drag goes on by whole lines.
        public bool Pressed;
    }

    // None while the area shows no numbers.
    private NumberColumn? _lineNumbers;

    /// <summary>
    /// Whether each line has its number left of it. A line that wraps has one, at its first row. False by default.
    /// A click on a number selects the line, and a drag from it the lines it passes.
    /// <para>The builder is <c>.LineNumbers()</c>.</para>
    /// </summary>
    public bool LineNumbers
    {
        get => _lineNumbers is not null;
        set
        {
            if (LineNumbers == value) return;
            _lineNumbers = value ? new() { First = _firstLineNumber } : null;
            // The text has another width to wrap at.
            InvalidateLines();
            MarkPaintDirty();
        }
    }

    /// <summary>The number of the first line: 1, unless the text is a part of something longer.</summary>
    public int FirstLineNumber
    {
        get => _firstLineNumber;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (_firstLineNumber == value) return;
            _firstLineNumber = value;
            if (_lineNumbers is not { } numbers) return;
            numbers.First = value;
            InvalidateLines();
            MarkPaintDirty();
        }
    }
    private int _firstLineNumber = 1;

    /// <summary>The line numbers' colour; the caret's line has the text's while the area has the focus.
    /// From <see cref="TextInputStyle.LineNumber"/>, the theme, or else the placeholder's.</summary>
    public Color LineNumberColor { get; set; } = new(150, 150, 150, 255);

    // ──── How wide the column is ────

    /// <summary>The numbers' width with the space between them and the text; 0 without any.</summary>
    private float LineNumbersWidth()
    {
        if (_lineNumbers is not { } numbers) return 0f;
        if (!ReferenceEquals(numbers.CountedText, _text))
        {
            numbers.Lines = _text.AsSpan().Count('\n') + 1;
            numbers.CountedText = _text;
        }
        return Digits(numbers) * DigitWidth(numbers) + Gap(ResolvedInherited);
    }

    // Room for two at least, so that the tenth line moves nothing.
    private static int Digits(NumberColumn numbers)
    {
        int digits = 2;
        for (long last = (long)numbers.First + numbers.Lines - 1; last >= 100; last /= 10) digits++;
        return digits;
    }

    private static float Gap(ResolvedInheritedStyle style) => MathF.Round(style.FontSize);

    private float DigitWidth(NumberColumn numbers)
    {
        var style = ResolvedInherited;
        object? context = (object?)_renderCtx ?? _measureCtx;
        // With nothing to measure in, between a measure and the first frame, the width it had.
        if (numbers.Digit > 0f && (context is null || ReferenceEquals(numbers.DigitContext, context))
            && StyleResolver.SameMetrics(numbers.DigitStyle, style)) return numbers.Digit;
        float widest = 0f;
        for (int digit = 0; digit <= 9; digit++)
        {
            string text = digit.ToString(CultureInfo.InvariantCulture);
            widest = Math.Max(widest, _renderCtx?.MeasureTextWidth(text, style)
                ?? _measureCtx?.MeasureText(text, style, float.PositiveInfinity, 1).Width ?? style.FontSize * 0.6f);
        }
        (numbers.Digit, numbers.DigitStyle, numbers.DigitContext) = (widest, style, context);
        return widest;
    }

    // ──── Drawing ────

    private void DrawLineNumbers(IRenderContext ctx, Rect contentBox, ResolvedInheritedStyle style, List<int> starts,
        float lh, int firstVisible, int lastVisible)
    {
        if (_lineNumbers is not { } numbers) return;
        float right = contentBox.X + LineNumbersWidth() - Gap(style);
        var plain = style with { TextColor = LineNumberColor, TextAlign = TextAlign.Right, Decoration = TextDecoration.None };
        int caretLine = _focused && TakesEdits ? HardLineStart(_cursorPos) : -1;
        int line = LineOfRow(numbers, starts, firstVisible);
        if (numbers.Shown.Length <= lastVisible - firstVisible)
            numbers.Shown = new (int, string)[lastVisible - firstVisible + 8];

        ctx.PushClip(contentBox);
        for (int row = firstVisible; row <= lastVisible; row++)
        {
            int start = starts[row];
            if (start > 0 && _text[start - 1] != '\n') continue;   // the rest of a line that wraps
            if (row > firstVisible) line++;
            ref var shown = ref numbers.Shown[row - firstVisible];
            int number = numbers.First + line;
            if (shown.Text is null || shown.Number != number)
                shown = (number, number.ToString(CultureInfo.InvariantCulture));
            // From outside the box, for a face whose digits differ in width to have room: they end at `right`.
            var box = new Rect(contentBox.X - style.FontSize, contentBox.Y + row * lh - _scrollOffsetY,
                right - contentBox.X + style.FontSize, lh);
            ctx.DrawText(shown.Text, box, start == caretLine ? plain with { TextColor = style.TextColor } : plain, TextOverflow.Clip, 1);
        }
        ctx.Pop();
    }

    // The hard line that row `row` is of, counted from the last one asked for.
    private int LineOfRow(NumberColumn numbers, List<int> starts, int row)
    {
        if (_sideways is not null) return row;
        if (numbers.Version != _linesVersion) (numbers.Version, numbers.Row, numbers.Line) = (_linesVersion, 0, 0);
        int from = starts[Math.Min(row, numbers.Row)], to = starts[Math.Max(row, numbers.Row)];
        int between = _text.AsSpan(from, to - from).Count('\n');
        numbers.Line += row >= numbers.Row ? between : -between;
        numbers.Row = row;
        return numbers.Line;
    }

    // ──── A press on them ────

    /// <summary>Whether <paramref name="layoutPoint"/> is on the line numbers, or on the space right of them.</summary>
    private bool IsOnLineNumbers(Point layoutPoint)
    {
        if (_lineNumbers is null) return false;
        var box = Layout.AbsoluteContentBox;
        return layoutPoint.X < TextBox(box).X && layoutPoint.X >= Layout.AbsoluteBorderBox.X
            && layoutPoint.Y >= box.Y && layoutPoint.Y < box.Bottom;
    }

    /// <summary>The cursor at <paramref name="pointer"/>: the arrow over the line numbers, and elsewhere what the
    /// style asks for, by null.</summary>
    internal CursorType? CursorAt(Point pointer) =>
        _lineNumbers is not null && IsOnLineNumbers(PointerToLayout(pointer)) ? CursorType.Default : null;

    // The whole line at `pos`, with its line break.
    private (int Start, int End) HardLineAt(int pos) => (HardLineStart(pos), Math.Min(_text.Length, HardLineEnd(pos) + 1));
}
