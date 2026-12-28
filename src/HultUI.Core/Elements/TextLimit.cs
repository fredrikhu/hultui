using System.Globalization;

namespace HultUI.Core.Elements;

/// <summary>A text field's <c>MaxLength</c>, applied where its edits go in.</summary>
internal static class TextLimit
{
    /// <summary>As much of the start of <paramref name="inserted"/> as fits beside the
    /// <paramref name="kept"/> characters that stay, in whole characters as a reader of the text counts
    /// them: an emoji of several code points goes in whole or not at all.</summary>
    public static string Fit(string inserted, int? max, int kept)
    {
        if (max is not { } limit || inserted.Length <= limit - kept) return inserted;
        int room = limit - kept, end = 0;
        while (end < inserted.Length)
        {
            int next = end + StringInfo.GetNextTextElementLength(inserted.AsSpan(end));
            if (next > room) break;
            end = next;
        }
        return inserted[..end];
    }
}
