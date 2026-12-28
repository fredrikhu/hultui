using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.RichText;

/// <summary>
/// What a theme makes of a document's formats: the style each block's text is laid out in and how each
/// mark is drawn. The editor lays out and paints from it, and a screen reader is told the fonts and
/// colours from the same one (<see cref="RichTextFormats"/>), so the two cannot differ. It never changes
/// once made, so any thread may read it: another theme or text style is another look.
/// </summary>
internal sealed class RichTextLook
{
    /// <summary>The style of the text around everything else: the element's own.</summary>
    public required ResolvedInheritedStyle Body { get; init; }
    public required RichTextTheme Theme { get; init; }
    public required Color Link { get; init; }
    public required Color CodeBackground { get; init; }
    public required Color QuoteText { get; init; }
    public required Color CheckedText { get; init; }
    public required Color RawText { get; init; }

    /// <summary>The field the text is drawn on.</summary>
    public required Color Background { get; init; }

    /// <summary>Whether a document laid out in <paramref name="other"/> would be the same in this one: all but
    /// the field behind it is in the paragraphs, so a field that is filled anew when it takes the focus does
    /// not lay out its text again.</summary>
    public bool LaysOutAs(RichTextLook? other) =>
        ReferenceEquals(this, other)
        || (other is not null && Body == other.Body && ReferenceEquals(Theme, other.Theme) && Link == other.Link
            && CodeBackground == other.CodeBackground && QuoteText == other.QuoteText
            && CheckedText == other.CheckedText && RawText == other.RawText);

    /// <summary>The style a block's text is laid out in: the element's, sized and weighted for a
    /// heading, in the code face for code, muted for a quote or a done task, weighted for a
    /// table's header.</summary>
    public ResolvedInheritedStyle StyleOf(RichBlock block)
    {
        var style = Body with
        {
            TextAlign = block.Align switch
            {
                BlockAlign.Center => TextAlign.Center,
                BlockAlign.End => TextAlign.End,
                _ => TextAlign.Start,
            },
        };
        switch (block.Kind)
        {
            case BlockKind.Heading:
                return style with
                {
                    FontSize = Body.FontSize * Theme.HeadingScaleOf(block.HeadingLevel),
                    FontWeight = Theme.HeadingWeight,
                };
            case BlockKind.CodeBlock:
                return style with { FontFamily = Theme.CodeFamily, FontSize = Body.FontSize * Theme.CodeScale, TextAlign = TextAlign.Start };
            case BlockKind.Raw:
                return style with
                {
                    FontFamily = Theme.CodeFamily, FontSize = Body.FontSize * Theme.CodeScale,
                    TextColor = RawText, TextAlign = TextAlign.Start,
                };
            case BlockKind.Quote:
                return style with { TextColor = QuoteText };
            case BlockKind.TaskItem when block.Checked:
                return style with
                {
                    TextColor = CheckedText,
                    Decoration = Theme.StrikeCheckedText ? TextDecoration.LineThrough : style.Decoration,
                };
            case BlockKind.TableCell when block.Row == 0:
                return style with { FontWeight = Theme.TableHeaderWeight };
            default:
                return style;
        }
    }

    /// <summary>A block's marks as the spans its paragraph is shaped and drawn with. An exact array: a
    /// list of them was a list and its array for every block laid out.</summary>
    public TextSpan[]? SpansOf(RichBlock block, ResolvedInheritedStyle style)
    {
        if (block.IsPreformatted || block.Spans.Length == 0) return null;
        var spans = new TextSpan[block.Spans.Length];
        for (int i = 0; i < spans.Length; i++) spans[i] = SpanOf(block.Spans[i], style);
        return spans;
    }

    /// <summary>What one run of marks looks like, in a block whose text has <paramref name="style"/>.</summary>
    public TextSpan SpanOf(RichSpan span, ResolvedInheritedStyle style)
    {
        var m = span.Marks;
        bool code = m.Has(InlineStyle.Code);
        var decoration = TextDecoration.None;
        if (m.Has(InlineStyle.Underline) || m.Link is not null) decoration |= TextDecoration.Underline;
        if (m.Has(InlineStyle.Strike)) decoration |= TextDecoration.LineThrough;

        return new TextSpan(
            span.Start, span.Length,
            m.Link is not null ? Link : m.Color ?? (m.Highlight is { } marker ? TextOn(marker) : default),
            m.Highlight ?? (code ? CodeBackground : default),
            decoration,
            m.Has(InlineStyle.Bold) ? FontWeight.Bold : null,
            m.Has(InlineStyle.Italic) ? FontSlant.Italic : null,
            m.Size ?? (code ? style.FontSize * Theme.CodeScale : null),
            m.Family ?? (code ? Theme.CodeFamily : null));
    }

    // Text on a highlight whose own colour was not chosen: dark on a light marker, light on a
    // dark one. The theme's text colour would put white on yellow in a dark theme.
    private static Color TextOn(Color background)
    {
        float luminance = (0.2126f * background.R + 0.7152f * background.G + 0.0722f * background.B) / 255f;
        return luminance > 0.55f ? new Color(17, 17, 17) : new Color(250, 250, 250);
    }
}
