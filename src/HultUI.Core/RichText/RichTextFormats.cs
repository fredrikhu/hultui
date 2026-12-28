using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.RichText;

/// <summary>What kind of paragraph a text is in, as a word processor's styles name them.</summary>
internal enum RichParagraphStyle : byte { Normal, Heading, BulletedList, NumberedList, TaskList, Quote, Code }

/// <summary>
/// How a run of text looks, as a screen reader is told it: the fonts and colours it is drawn in, not the
/// marks that gave them. A heading is semi-bold here though nobody marked it bold, and a link is underlined.
/// </summary>
/// <param name="Style">What kind of paragraph it is in.</param>
/// <param name="HeadingLevel">1 to 6 in a heading, else 0.</param>
/// <param name="Family">The font asked for.</param>
/// <param name="Points">Its size in points, to a tenth: what both platforms count fonts in.</param>
/// <param name="Weight">400 for regular, 700 for bold.</param>
/// <param name="Italic">Italic or oblique.</param>
/// <param name="Underline">A line under it.</param>
/// <param name="Strikethrough">A line through it.</param>
/// <param name="Foreground">The text's colour, opaque.</param>
/// <param name="Background">What is behind it, opaque; null where the field lets through what is under it.</param>
/// <param name="Align">Left, centre or right; null where the text's own direction decides.</param>
internal readonly record struct RichTextFormat(RichParagraphStyle Style, int HeadingLevel, string Family, double Points,
    int Weight, bool Italic, bool Underline, bool Strikethrough, Color Foreground, Color? Background, TextAlign? Align)
{
    /// <summary>The paragraph style's name in the app's language, asked for each time: the app may change it.</summary>
    public string StyleName
    {
        get
        {
            var s = HultUIStrings.Current;
            return Style switch
            {
                RichParagraphStyle.Heading => s.Heading(HeadingLevel),
                RichParagraphStyle.BulletedList => s.BulletedList,
                RichParagraphStyle.NumberedList => s.NumberedList,
                RichParagraphStyle.TaskList => s.TaskList,
                RichParagraphStyle.Quote => s.Quote,
                RichParagraphStyle.Code => s.CodeBlock,
                _ => s.Paragraph,
            };
        }
    }
}

/// <summary>
/// A rich text's runs of one format, by offset in the text a screen reader reads
/// (<see cref="Accessibility.AccessibleText.Formats"/>): what UI Automation's text attributes and AT-SPI's
/// attribute runs are read from. It never changes once made.
/// </summary>
internal sealed class RichTextFormats
{
    private readonly (int Start, RichTextFormat Format, bool Apart)[] _runs;
    private readonly int _length;

    /// <param name="document">The text's document.</param>
    /// <param name="look">The look it is drawn in.</param>
    /// <param name="text">The document's text as a reader has it: its blocks, a line break between two, and
    /// a picture's words on its line.</param>
    public RichTextFormats(RichDocument document, RichTextLook look, string text)
    {
        Default = FormatOf(RichBlock.Paragraph(), look.Body, look);
        var runs = new List<(int Start, RichTextFormat Format, bool Apart)>();
        int at = 0;
        for (int i = 0; i < document.BlockCount; i++)
        {
            if (i > 0) at++;   // the line break before it, which the last run of that block has
            var block = document[i];
            var style = look.StyleOf(block);
            var plain = FormatOf(block, style, look);
            // A heading is a run of its own, also right after another of its level: a reader jumps from one
            // to the next.
            bool apart = block.Kind == BlockKind.Heading;
            int length = block.Kind != BlockKind.Image ? block.Text.Length
                : (text.IndexOf('\n', at) is >= 0 and var end ? end : text.Length) - at;

            int done = 0;
            if (!block.IsPreformatted)
                foreach (var span in block.Spans)
                {
                    if (span.Start > done) Add(at + done, plain);
                    Add(at + span.Start, Marked(plain, span, style, look));
                    done = span.End;
                }
            if (done < length || length == 0) Add(at + done, plain);
            at += length;

            void Add(int start, RichTextFormat format)
            {
                if (apart || runs.Count == 0 || runs[^1].Format != format) runs.Add((start, format, apart));
                apart = false;
            }
        }
        _runs = [.. runs];
        _length = text.Length;
    }

    /// <summary>A plain paragraph's, which the rest differs from.</summary>
    public RichTextFormat Default { get; }

    /// <summary>The run holding <paramref name="offset"/>, with the line break after it where a block ends in
    /// it, as a paragraph has its own.</summary>
    /// <returns><c>Apart</c> where a heading starts: what is said of the run before it, however alike, is not
    /// said of it in one go.</returns>
    public (int Start, int End, RichTextFormat Format, bool Apart) RunAt(int offset)
    {
        int lo = 0, hi = _runs.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_runs[mid].Start <= offset) lo = mid;
            else hi = mid - 1;
        }
        var (start, format, apart) = _runs[lo];
        return (start, lo + 1 < _runs.Length ? _runs[lo + 1].Start : _length, format, apart);
    }

    private static RichTextFormat FormatOf(RichBlock block, ResolvedInheritedStyle style, RichTextLook look)
    {
        // Text on a code block's ground is drawn on it.
        Color? background = OnTo(block.IsPreformatted ? look.CodeBackground : Color.Transparent, look.Background);
        return new RichTextFormat(
            block.Kind switch
            {
                BlockKind.Heading => RichParagraphStyle.Heading,
                BlockKind.BulletItem => RichParagraphStyle.BulletedList,
                BlockKind.NumberedItem => RichParagraphStyle.NumberedList,
                BlockKind.TaskItem => RichParagraphStyle.TaskList,
                BlockKind.Quote => RichParagraphStyle.Quote,
                BlockKind.CodeBlock or BlockKind.Raw => RichParagraphStyle.Code,
                _ => RichParagraphStyle.Normal,
            },
            block.Kind == BlockKind.Heading ? block.HeadingLevel : 0,
            FirstOf(style.FontFamily), ToPoints(style.FontSize), (int)style.FontWeight, style.FontSlant != FontSlant.Normal,
            style.Decoration.HasFlag(TextDecoration.Underline), style.Decoration.HasFlag(TextDecoration.LineThrough),
            Opaque(style.TextColor, background), background,
            style.TextAlign switch
            {
                TextAlign.Center => TextAlign.Center,
                TextAlign.Left => TextAlign.Left,
                TextAlign.Right => TextAlign.Right,
                _ when style.TextDirection == TextDirection.Auto => null,
                TextAlign.Start => style.TextDirection == TextDirection.Rtl ? TextAlign.Right : TextAlign.Left,
                _ => style.TextDirection == TextDirection.Rtl ? TextAlign.Left : TextAlign.Right,
            });
    }

    private static RichTextFormat Marked(RichTextFormat plain, RichSpan marks, ResolvedInheritedStyle style, RichTextLook look)
    {
        var span = look.SpanOf(marks, style);
        var background = span.Background.A == 0 ? plain.Background : OnTo(span.Background, look.Background);
        return plain with
        {
            Family = span.FontFamily is { } family ? FirstOf(family) : plain.Family,
            Points = span.FontSize is { } size ? ToPoints(size) : plain.Points,
            Weight = span.Weight is { } weight ? (int)weight : plain.Weight,
            Italic = span.Slant is { } slant ? slant != FontSlant.Normal : plain.Italic,
            Underline = plain.Underline || span.Decoration.HasFlag(TextDecoration.Underline),
            Strikethrough = plain.Strikethrough || span.Decoration.HasFlag(TextDecoration.LineThrough),
            Foreground = Opaque(span.Color.A == 0 ? style.TextColor : span.Color, background),
            Background = background,
        };
    }

    // A font size here is in layout units, 96 to the inch; a point is a 72nd.
    private static double ToPoints(float size) => Math.Round(size * 0.75, 1);

    // The first of the families a style falls back through. An element that no window has styled yet has none.
    private static string FirstOf(string? families)
    {
        if (families is null) return "";
        int comma = families.IndexOf(',');
        return (comma < 0 ? families : families[..comma]).Trim().Trim('"', '\'');
    }

    /// <summary>What <paramref name="color"/> over <paramref name="ground"/> comes to; null where that is not
    /// opaque, since what shows through is not known here.</summary>
    private static Color? OnTo(Color color, Color ground) =>
        color.A == 255 ? color
        : ground.A < 255 ? null
        : new Color(Mix(color.R, ground.R, color.A), Mix(color.G, ground.G, color.A), Mix(color.B, ground.B, color.A));

    // Over a ground that is not known, a colour is told without its transparency.
    private static Color Opaque(Color color, Color? ground) =>
        ground is { } g ? OnTo(color, g)!.Value : color with { A = 255 };

    private static byte Mix(byte over, byte under, byte alpha) =>
        (byte)Math.Round((over * alpha + under * (255 - alpha)) / 255.0);
}
