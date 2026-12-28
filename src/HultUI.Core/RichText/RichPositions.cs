using System.Collections.Immutable;
using System.Text;

namespace HultUI.Core.RichText;

/// <summary>Follows a place in a document through edits of it, for what is waiting to go there.</summary>
internal static class RichPositions
{
    /// <summary>
    /// Where <paramref name="at"/> in <paramref name="before"/> is in <paramref name="after"/>, the document
    /// an edit made of it. Text put in right at it goes after it. In a stretch that was replaced, it is where
    /// that starts.
    /// </summary>
    /// <param name="at">The place to follow.</param>
    /// <param name="before">The document it is in.</param>
    /// <param name="after">The document after the edit, which shares the blocks the edit left alone.</param>
    /// <param name="caret">Where the edit left the caret: of the ways to read a letter typed among its like,
    /// "aa" to "aaa", the one that ends there.</param>
    public static RichPosition Follow(RichPosition at, RichDocument before, RichDocument after, RichPosition caret)
    {
        var (a, b) = (before.Blocks, after.Blocks);
        int shared = Math.Min(a.Length, b.Length), start = 0, same = 0;
        while (start < shared && ReferenceEquals(a[start], b[start])) start++;
        if (at.Block < start) return at;
        while (same < shared - start && ReferenceEquals(a[^(same + 1)], b[^(same + 1)])) same++;
        if (at.Block >= a.Length - same) return at with { Block = at.Block + b.Length - a.Length };

        // Inside what was replaced: by its text, a line to a block, so that a block split in two, two
        // joined and one that only changed its format are all told apart from text that was put in.
        string was = TextOf(a, start, a.Length - same), now = TextOf(b, start, b.Length - same);
        int offset = OffsetOf(a, start, at), added = now.Length - was.Length;
        int most = Math.Min(was.Length, now.Length), prefix = was.AsSpan().CommonPrefixLength(now);
        int head = prefix;
        if (caret.Block >= start && caret.Block < b.Length - same)
            head = Math.Clamp(OffsetOf(b, start, caret) - Math.Max(0, added), 0, prefix);
        int tail = Suffix(was, now, most - head);
        if (head + tail < most) (head, tail) = (prefix, Suffix(was, now, most - prefix));

        if (offset > head) offset = offset >= was.Length - tail ? offset + added : head;
        for (int i = start; i < b.Length - same; i++)
        {
            if (offset <= b[i].Text.Length) return new RichPosition(i, offset);
            offset -= b[i].Text.Length + 1;
        }
        // Nothing was put in the place of what it was in: before what came next.
        return start < b.Length ? new RichPosition(start, 0) : after.End;
    }

    private static int Suffix(string a, string b, int most)
    {
        int n = 0;
        while (n < most && a[^(n + 1)] == b[^(n + 1)]) n++;
        return n;
    }

    private static string TextOf(ImmutableArray<RichBlock> blocks, int from, int to)
    {
        if (to - from == 1) return blocks[from].Text;
        var text = new StringBuilder();
        for (int i = from; i < to; i++)
        {
            if (i > from) text.Append('\n');
            text.Append(blocks[i].Text);
        }
        return text.ToString();
    }

    private static int OffsetOf(ImmutableArray<RichBlock> blocks, int from, RichPosition at)
    {
        int offset = at.Offset;
        for (int i = from; i < at.Block; i++) offset += blocks[i].Text.Length + 1;
        return offset;
    }
}
