namespace HultUI.Core.RichText;

/// <summary>
/// Which parts of a rich text are headings, and of which level, by offset in the text a screen reader
/// reads (<see cref="Accessibility.AccessibleText.Headings"/>): what UI Automation's StyleId attribute and
/// AT-SPI's <c>paragraph-style</c> are read from. It never changes once made.
/// </summary>
internal sealed class RichTextHeadings
{
    // Where each part starts, and its level: a heading is a part of its own, and what stands between
    // two headings is one, of level 0.
    private readonly (int Start, int Level)[] _parts;
    private readonly int _length;

    /// <param name="document">The text's document.</param>
    /// <param name="text">The document's text as a reader has it: its blocks, a line break between two, and
    /// a picture's words on its line.</param>
    public RichTextHeadings(RichDocument document, string text)
    {
        var parts = new List<(int Start, int Level)>();
        int at = 0;
        for (int i = 0; i < document.BlockCount; i++)
        {
            if (i > 0) at++;   // the line break before it
            var block = document[i];
            int level = block.Kind == BlockKind.Heading ? block.HeadingLevel : 0;
            if (level > 0 || parts.Count == 0 || parts[^1].Level > 0) parts.Add((at, level));
            if (block.Kind != BlockKind.Image) at += block.Text.Length;
            else if (text.IndexOf('\n', at) is >= 0 and var end) at = end;
            else at = text.Length;
        }
        _parts = [.. parts];
        _length = text.Length;
    }

    /// <summary>The part holding <paramref name="offset"/>, with the line break that ends it, as a
    /// paragraph has its own: a heading, or all the text between two (<c>Level</c> 0).</summary>
    public (int Start, int End, int Level) PartAt(int offset)
    {
        int lo = 0, hi = _parts.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_parts[mid].Start <= offset) lo = mid;
            else hi = mid - 1;
        }
        return (_parts[lo].Start, lo + 1 < _parts.Length ? _parts[lo + 1].Start : _length, _parts[lo].Level);
    }
}
