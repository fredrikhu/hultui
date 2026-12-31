using System.Globalization;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// AT-SPI's Text interface over an <see cref="AccessibleText"/> (seam A1 on Linux): the answers,
/// with no D-Bus in them, so they can be tested without a bus. The handler marshals them.
/// </summary>
/// <remarks>
/// Every offset in and out is AT-SPI's: it counts characters (Unicode code points), as a client's
/// Python string does. The text counts UTF-16 units, so an emoji is one here and two there. What a
/// client's selection asks for (<see cref="SetSelection"/>) is for the text's element, in its units.
/// Coordinates are device pixels from the window's top left whatever coordinate type is
/// asked for, as the Component interface answers (under Wayland a client has no screen origin).
/// A sentence is a line: the text knows no smaller structure. A paragraph is a paragraph, which
/// is a line unless the text wraps.
/// </remarks>
[SupportedOSPlatform("linux")]
internal static class AtSpiText
{
    /// <summary>The character at the text's <paramref name="offset"/>, or -1 for -1: the units before it
    /// less one for each of the <paramref name="surrogatePairs"/> that starts before it. An offset inside a
    /// pair is the pair's character.</summary>
    public static int ToCharacter(int[] surrogatePairs, int offset)
    {
        if (surrogatePairs.Length == 0) return offset;
        int before = Array.BinarySearch(surrogatePairs, offset);
        return offset - (before >= 0 ? before : ~before);
    }

    private static int ToCharacter(AccessibleText t, int offset) => ToCharacter(t.SurrogatePairs, offset);

    /// <summary>The text's offset of a client's <paramref name="character"/>. One outside the text stays
    /// outside.</summary>
    private static int ToOffset(AccessibleText t, int character)
    {
        var pairs = t.SurrogatePairs;
        if (pairs.Length == 0 || character <= 0 || character > t.Length) return character;
        // How many pairs are characters before it. The one at index i is character pairs[i] - i.
        int low = 0, high = pairs.Length;
        while (low < high)
        {
            int mid = (low + high) >> 1;
            if (pairs[mid] - mid < character) low = mid + 1;
            else high = mid;
        }
        return character + low;
    }

    public static int CharacterCount(AccessibleText t) => ToCharacter(t, t.Length);

    public static int CharacterCount(string text) => text.Length - AccessibleText.FindSurrogatePairs(text).Length;

    /// <summary>The caret, or -1 when there is none.</summary>
    public static int CaretOffset(AccessibleText t) => ToCharacter(t, t.Caret);

    private static (string Text, int Start, int End) Range(AccessibleText t, int start, int end) =>
        (t.Text[start..end], ToCharacter(t, start), ToCharacter(t, end));

    /// <summary>Text from <paramref name="start"/> to <paramref name="end"/>; an end of -1 (or
    /// past the text) is its end.</summary>
    public static string GetText(AccessibleText t, int start, int end)
    {
        start = Math.Clamp(ToOffset(t, start), 0, t.Length);
        end = end < 0 ? t.Length : Math.Clamp(ToOffset(t, end), start, t.Length);
        return t.Text[start..end];
    }

    /// <summary>The run of one format at <paramref name="offset"/>, and its attributes under the names and with
    /// the values GTK gives them, which are ATK's: what Orca says the formatting of the text at the caret from.
    /// The whole text, with none, where it has no formatting of its own.</summary>
    /// <param name="includeDefaults">Whether those that are a plain paragraph's
    /// (<see cref="GetDefaultAttributes"/>) are among them.</param>
    public static (IReadOnlyList<(string Name, string Value)> Attributes, int Start, int End) GetAttributeRun(
        AccessibleText t, int offset, bool includeDefaults)
    {
        if (!t.HasRuns) return ([], 0, CharacterCount(t));
        var run = t.RunAt(Math.Clamp(ToOffset(t, offset), 0, t.Length));
        var attributes = run.Format is { } format ? AttributesOf(format) : [];
        if (!includeDefaults && t.Formats is { } formats)
        {
            var defaults = AttributesOf(formats.Default);
            attributes.RemoveAll(defaults.Contains);
        }
        if (run.Misspelled) attributes.Add((AtSpiConstants.AttributeInvalid, AtSpiConstants.InvalidSpelling));
        return (attributes, ToCharacter(t, run.Start), ToCharacter(t, run.End));
    }

    /// <summary>A plain paragraph's attributes; none where the text has no formatting of its own.</summary>
    public static IReadOnlyList<(string Name, string Value)> GetDefaultAttributes(AccessibleText t) =>
        t.Formats is { } formats ? AttributesOf(formats.Default) : [];

    /// <summary>One attribute at <paramref name="offset"/>, or null where the text there has none of that name.</summary>
    public static string? GetAttributeValue(AccessibleText t, int offset, string name)
    {
        foreach (var attribute in GetAttributeRun(t, offset, includeDefaults: true).Attributes)
            if (attribute.Name == name) return attribute.Value;
        return null;
    }

    private static List<(string Name, string Value)> AttributesOf(in RichTextFormat f)
    {
        var all = new List<(string, string)>(12)
        {
            (AtSpiConstants.AttributeFamilyName, f.Family),
            (AtSpiConstants.AttributeSize, f.Points.ToString(CultureInfo.InvariantCulture)),
            (AtSpiConstants.AttributeWeight, f.Weight.ToString(CultureInfo.InvariantCulture)),
            (AtSpiConstants.AttributeStyle, f.Italic ? "italic" : "normal"),
            (AtSpiConstants.AttributeUnderline, f.Underline ? "single" : "none"),
            (AtSpiConstants.AttributeStrikethrough, f.Strikethrough ? "true" : "false"),
            (AtSpiConstants.AttributeForeground, Rgb(f.Foreground)),
        };
        if (f.Background is { } background) all.Add((AtSpiConstants.AttributeBackground, Rgb(background)));
        if (f.Align is { } align)
            all.Add((AtSpiConstants.AttributeJustification, align switch
            {
                TextAlign.Center => "center",
                TextAlign.Right => "right",
                _ => "left",
            }));
        // Named in the app's language: "Heading 2". A plain paragraph has no style to tell.
        if (f.Style != RichParagraphStyle.Normal) all.Add((AtSpiConstants.AttributeParagraphStyle, f.StyleName));
        return all;
    }

    private static string Rgb(Color c) => string.Create(CultureInfo.InvariantCulture, $"{c.R},{c.G},{c.B}");

    /// <summary>The unit of <paramref name="granularity"/> holding <paramref name="offset"/>.</summary>
    public static (string Text, int Start, int End) GetStringAtOffset(AccessibleText t, int offset, uint granularity)
    {
        var (start, end) = Unit(t, ToOffset(t, offset), granularity switch
        {
            AtSpiConstants.GranularityChar => Granularity.Char,
            AtSpiConstants.GranularityWord => Granularity.Word,
            AtSpiConstants.GranularityParagraph => Granularity.Paragraph,
            _ => Granularity.Line,
        });
        return Range(t, start, end);
    }

    /// <summary>GetTextAtOffset, -BeforeOffset and -AfterOffset (<paramref name="relative"/> 0,
    /// -1, 1): the unit holding the offset, or the one before or after it.</summary>
    public static (string Text, int Start, int End) GetTextRelative(AccessibleText t, int offset, uint boundary, int relative)
    {
        var g = boundary switch
        {
            AtSpiConstants.BoundaryChar => Granularity.Char,
            AtSpiConstants.BoundaryWordStart or AtSpiConstants.BoundaryWordEnd => Granularity.Word,
            _ => Granularity.Line,
        };
        var (start, end) = Unit(t, ToOffset(t, offset), g);
        if (relative < 0)
            (start, end) = start == 0 ? (0, 0) : Unit(t, t.PreviousCharacter(start), g);
        else if (relative > 0)
            (start, end) = end >= t.Length ? (t.Length, t.Length) : Unit(t, end, g);
        return Range(t, start, end);
    }

    private enum Granularity { Char, Word, Line, Paragraph }

    private static (int Start, int End) Unit(AccessibleText t, int offset, Granularity g)
    {
        offset = Math.Clamp(offset, 0, t.Length);
        return g switch
        {
            Granularity.Char => offset >= t.Length ? (t.Length, t.Length) : (offset, t.NextCharacter(offset)),
            Granularity.Word => offset >= t.Length && t.Length > 0 ? (t.PreviousWordStart(t.Length), t.Length) : t.WordRange(offset),
            Granularity.Paragraph => t.ParagraphRange(offset),
            _ => t.LineRange(t.LineAt(offset)),
        };
    }

    /// <summary>The code point at <paramref name="offset"/>, or 0 outside the text.</summary>
    public static int GetCharacterAtOffset(AccessibleText t, int offset)
    {
        offset = ToOffset(t, offset);
        if (offset < 0 || offset >= t.Length) return 0;
        return char.IsHighSurrogate(t.Text[offset]) && offset + 1 < t.Length && char.IsLowSurrogate(t.Text[offset + 1])
            ? char.ConvertToUtf32(t.Text[offset], t.Text[offset + 1])
            : t.Text[offset];
    }

    /// <summary>A character's box, in device pixels; zeros where the text has no geometry.</summary>
    public static (int X, int Y, int Width, int Height) GetCharacterExtents(AccessibleText t, int offset, float scale)
    {
        offset = ToOffset(t, offset);
        if (t.Geometry is null || offset < 0 || offset > t.Length) return default;
        return Pixels(t.Geometry.CharacterBounds(t, offset), scale);
    }

    /// <summary>The box around a range, in device pixels: its lines' boxes together.</summary>
    public static (int X, int Y, int Width, int Height) GetRangeExtents(AccessibleText t, int start, int end, float scale)
    {
        var boxes = t.RangeBounds(ToOffset(t, start), EndOffset(t, end));
        if (boxes.Count == 0) return default;
        float left = boxes.Min(b => b.X), top = boxes.Min(b => b.Y);
        float right = boxes.Max(b => b.X + b.Width), bottom = boxes.Max(b => b.Y + b.Height);
        return Pixels(new Rect(left, top, right - left, bottom - top), scale);
    }

    /// <summary>The character at a point in device pixels, or -1.</summary>
    public static int GetOffsetAtPoint(AccessibleText t, int x, int y, float scale)
    {
        if (scale <= 0) scale = 1;
        return ToCharacter(t, t.OffsetAt(new Point(x / scale, y / scale)));
    }

    public static int SelectionCount(AccessibleText t) => t.HasSelection ? 1 : 0;

    public static (int Start, int End) GetSelection(AccessibleText t, int index) =>
        index == 0 && t.HasSelection ? (ToCharacter(t, t.SelectionStart), ToCharacter(t, t.SelectionEnd)) : (0, 0);

    // What a client's change of the selection asks for, from its anchor to its caret in the text's own
    // offsets, or null where it is refused. One selection at a time, by GTK's rules: a second is not
    // added, and an index that names none is refused. An end of -1 is the text's end, as in GetText.

    public static (int Anchor, int Caret)? AddSelection(AccessibleText t, int start, int end) =>
        t.HasSelection ? null : (ToOffset(t, start), EndOffset(t, end));

    public static (int Anchor, int Caret)? SetSelection(AccessibleText t, int index, int start, int end) =>
        index == 0 && t.HasSelection ? (ToOffset(t, start), EndOffset(t, end)) : null;

    public static (int Anchor, int Caret) SetCaretOffset(AccessibleText t, int offset) =>
        (ToOffset(t, offset), ToOffset(t, offset));

    private static int EndOffset(AccessibleText t, int end) => end < 0 ? t.Length : ToOffset(t, end);

    /// <summary>The caret stays where it is.</summary>
    public static (int Anchor, int Caret)? RemoveSelection(AccessibleText t, int index) =>
        index == 0 && t.HasSelection ? (t.Caret, t.Caret) : null;

    private static (int X, int Y, int Width, int Height) Pixels(Rect r, float scale) =>
        ((int)MathF.Round(r.X * scale), (int)MathF.Round(r.Y * scale),
         (int)MathF.Round(r.Width * scale), (int)MathF.Round(r.Height * scale));

    /// <summary>
    /// What changed between two texts, as AT-SPI tells it: one deletion and one insertion at the
    /// first differing offset, each null when there is none. Common ends are left out, so typing
    /// a character is an insertion of one. Whole characters: two emoji may share half their units.
    /// </summary>
    /// <param name="afterPairs">The surrogate pairs of <paramref name="after"/>.</param>
    public static ((int Offset, string Text)? Deleted, (int Offset, string Text)? Inserted) Difference(string before, string after, int[] afterPairs)
    {
        int max = Math.Min(before.Length, after.Length);
        int prefix = before.AsSpan().CommonPrefixLength(after);
        if (InsidePair(before, prefix) || InsidePair(after, prefix)) prefix--;
        int suffix = 0;
        while (suffix < max - prefix && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;
        if (InsidePair(before, before.Length - suffix) || InsidePair(after, after.Length - suffix)) suffix--;
        int offset = ToCharacter(afterPairs, prefix);
        var deleted = before.Length - prefix - suffix > 0 ? (offset, before.Substring(prefix, before.Length - prefix - suffix)) : ((int, string)?)null;
        var inserted = after.Length - prefix - suffix > 0 ? (offset, after.Substring(prefix, after.Length - prefix - suffix)) : ((int, string)?)null;
        return (deleted, inserted);
    }

    private static bool InsidePair(string text, int offset) =>
        offset > 0 && offset < text.Length && char.IsLowSurrogate(text[offset]) && char.IsHighSurrogate(text[offset - 1]);
}
