namespace HultUI.Core.Styling;

/// <summary>What of a text reads from the right, for <see cref="TextDirection.AnyRtl"/> and for a field
/// that places the parts of its text itself.</summary>
internal static class RtlText
{
    /// <summary>In one of the blocks of the basic plane whose letters read from the right: Hebrew, Arabic,
    /// Syriac, Thaana, N'Ko, Samaritan and the Arabic presentation forms.</summary>
    internal static bool InBlock(char c) =>
        (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB1D' && c <= '\uFDFF')
        || (c >= '\uFE70' && c <= '\uFEFF');

    /// <summary>Whether a line of <paramref name="text"/> begins on the right: the direction of its paragraph,
    /// as the text pipeline finds it. The keys that go back and on in a text go by it, to the side that is on
    /// screen.</summary>
    internal static bool ReadsFromRight(ReadOnlySpan<char> text, TextDirection direction) => direction switch
    {
        TextDirection.Ltr => false,
        TextDirection.Rtl => true,
        TextDirection.AnyRtl => Has(text),
        _ => FirstLetterIsRtl(text),
    };

    private static bool FirstLetterIsRtl(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetter(c)) return InBlock(c);
            if (c is '\u200F' or '\u061C') return true;
            if (c == '\u200E') return false;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && Has(text.Slice(i++, 2))) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether the text has a right-to-left letter anywhere, or one of the two marks that stand for one
    /// (U+200F and U+061C), with which a culture says that its dates are read from the right. Arabic digits, a
    /// Hebrew point or an Arabic comma on its own say nothing of the text around them. The scripts outside the
    /// basic plane that read from the right (Adlam, Hanifi Rohingya and older ones) are U+10800 to U+10FFF and
    /// U+1E800 to U+1EFFF.
    /// </summary>
    internal static bool Has(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < '\u0590') continue;
            if (c is '\u200F' or '\u061C') return true;
            if (InBlock(c))
            {
                if (char.IsLetter(c)) return true;
            }
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                int point = char.ConvertToUtf32(c, text[++i]);
                if (point is (>= 0x10800 and <= 0x10FFF) or (>= 0x1E800 and <= 0x1EFFF)
                    && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(point)
                        is System.Globalization.UnicodeCategory.OtherLetter
                        or System.Globalization.UnicodeCategory.UppercaseLetter
                        or System.Globalization.UnicodeCategory.LowercaseLetter)
                    return true;
            }
        }
        return false;
    }
}
