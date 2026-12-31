using HultUI.Core.Accessibility;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;

namespace HultUI.Platform.Accessibility.Windows;

/// <summary>
/// UI Automation's text attributes: of a rich text's formats, and of the misspelled words in any text. The
/// answers, with no COM in them, so that they can be tested on any system. <see cref="UiaTextRange"/> hands them over.
/// </summary>
internal static class UiaTextFormat
{
    private static readonly int[] SpellingError = [UiaInterop.AnnotationType_SpellingError], NoAnnotation = [];

    /// <summary>The attribute's value in <paramref name="run"/> of <paramref name="text"/>; null for one that is
    /// not told there.</summary>
    private static object? ValueOf(AccessibleText text, in AccessibleTextRun run, int attributeId) =>
        attributeId == UiaInterop.UIA_AnnotationTypesAttributeId
            ? text.Misspelled is null ? null : run.Misspelled ? SpellingError : NoAnnotation
            : run.Format is { } format ? ValueOf(format, attributeId) : null;

    // The arrays are always the same two here; a client that looks for annotations has one of its own, or the one type.
    private static bool Is(object? value, object? wanted) => value is int[] types && !ReferenceEquals(value, wanted)
        ? wanted is int type ? types.Contains(type) : wanted is int[] all && types.AsSpan().SequenceEqual(all)
        : Equals(value, wanted);

    /// <summary>The attribute's value for text of <paramref name="format"/>, of the type UI Automation gives
    /// it (int, double, bool or string); null for one that is not told.</summary>
    public static object? ValueOf(in RichTextFormat format, int attributeId) => attributeId switch
    {
        UiaInterop.UIA_FontNameAttributeId => format.Family,
        UiaInterop.UIA_FontSizeAttributeId => format.Points,
        UiaInterop.UIA_FontWeightAttributeId => format.Weight,
        UiaInterop.UIA_IsItalicAttributeId => format.Italic,
        UiaInterop.UIA_UnderlineStyleAttributeId => LineStyle(format.Underline),
        UiaInterop.UIA_StrikethroughStyleAttributeId => LineStyle(format.Strikethrough),
        UiaInterop.UIA_ForegroundColorAttributeId => ColorRef(format.Foreground),
        UiaInterop.UIA_BackgroundColorAttributeId => format.Background is { } background ? ColorRef(background) : null,
        UiaInterop.UIA_HorizontalTextAlignmentAttributeId => format.Align switch
        {
            TextAlign.Left => UiaInterop.HorizontalTextAlignment_Left,
            TextAlign.Center => UiaInterop.HorizontalTextAlignment_Centered,
            TextAlign.Right => UiaInterop.HorizontalTextAlignment_Right,
            _ => null,
        },
        UiaInterop.UIA_StyleIdAttributeId => StyleId(format),
        UiaInterop.UIA_StyleNameAttributeId => format.StyleName,
        _ => null,
    };

    /// <summary>The attribute's one value over [<paramref name="start"/>, <paramref name="end"/>), or at
    /// <paramref name="start"/> for an empty range: null for one that is not told there, and
    /// <c>Mixed</c> where the runs differ.</summary>
    public static (object? Value, bool Mixed) ValueOver(AccessibleText text, int start, int end, int attributeId)
    {
        var run = text.RunAt(start);
        var value = ValueOf(text, run, attributeId);
        while (run.End < end)
        {
            run = text.RunAt(run.End);
            if (!Is(ValueOf(text, run, attributeId), value)) return (null, true);
        }
        return (value, false);
    }

    /// <summary>The first stretch of [<paramref name="start"/>, <paramref name="end"/>) whose attribute is
    /// <paramref name="value"/>, or the last when <paramref name="backward"/>: runs that differ in something
    /// else are one, but a heading is never one with the text before it.</summary>
    public static (int Start, int End)? Find(AccessibleText text, int start, int end, int attributeId, object value, bool backward)
    {
        (int Start, int End)? found = null;
        for (int at = start; at < end;)
        {
            var run = text.RunAt(at);
            int to = Math.Min(run.End, end);
            if (Is(ValueOf(text, run, attributeId), value))
            {
                if (found is { } f && f.End == at && !run.Apart) found = (f.Start, to);
                else if (found is not null && !backward) break;
                else found = (at, to);
            }
            else if (found is not null && !backward) break;
            at = to;
        }
        return found;
    }

    private static int LineStyle(bool line) => line ? UiaInterop.TextDecorationLineStyle_Single : UiaInterop.TextDecorationLineStyle_None;

    // COLORREF: 0x00BBGGRR.
    private static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;

    private static int StyleId(in RichTextFormat format) => format.Style switch
    {
        // What NVDA and Narrator tell a heading in Word by.
        RichParagraphStyle.Heading => UiaInterop.StyleId_Custom + format.HeadingLevel,
        RichParagraphStyle.Quote => UiaInterop.StyleId_Quote,
        RichParagraphStyle.BulletedList => UiaInterop.StyleId_BulletedList,
        RichParagraphStyle.NumberedList => UiaInterop.StyleId_NumberedList,
        // UI Automation has none for these two: StyleName says which.
        RichParagraphStyle.TaskList or RichParagraphStyle.Code => UiaInterop.StyleId_Custom,
        _ => UiaInterop.StyleId_Normal,
    };
}
