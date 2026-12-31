using System.Globalization;
using System.Text;

namespace HultUI.Core.Spelling;

/// <summary>
/// Which words of a text are worth asking a spell-checker about: the prose, not the names, paths and code in
/// it (docs/design/SPELL-CHECK.md §3.3, with what each part of the rule was measured to do). The same on every
/// system, so that a text is marked alike whatever checker the system has.
/// </summary>
internal static class SpellingWords
{
    /// <summary>Adds the words of <paramref name="line"/> to check to <paramref name="into"/>. A line is a
    /// whole one of the text, never a row of a wrapped one: half a path does not look like a path.</summary>
    public static void Find(ReadOnlySpan<char> line, List<(int Start, int Length)> into)
    {
        bool code = false;
        for (int i = 0; i < line.Length;)
        {
            if (char.IsWhiteSpace(line[i])) { i++; continue; }
            int start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
            var token = line[start..i];
            // `code`, as in Markdown and in commit messages, over several words too.
            int ticks = token.Count('`');
            bool wasCode = code;
            if ((ticks & 1) != 0) code = !code;
            if (!wasCode && ticks == 0) FindInToken(token, start, into);
        }
    }

    /// <summary>The word as a checker is asked about it: composed, with a plain apostrophe and without the
    /// soft hyphens that only say where it may break.</summary>
    public static string Question(string word)
    {
        if (Ascii.IsValid(word)) return word;
        word = word.Replace('’', '\'').Replace("\u00AD", "");
        return word.IsNormalized() ? word : word.Normalize();
    }

    private static void FindInToken(ReadOnlySpan<char> token, int at, List<(int, int)> into)
    {
        for (int k = 0; k < token.Length; k++)
        {
            char c = token[k];
            // src/Foo.cs, user@host, #228, x=1, C++, 0.7, snake_case.
            if (char.IsDigit(c) || c is '_' or '/' or '\\' or '@' or '#' or '<' or '>' or '=' or '|' or '~' or '$' or '%' or '^' or '&' or '+')
                return;
            // Foo.Bar and a:b, not the stop at the end of a sentence.
            if (c is '.' or ':' && k > 0 && k + 1 < token.Length && char.IsLetter(token[k - 1]) && char.IsLetter(token[k + 1]))
                return;
            // --flag
            if (c == '-' && k > 0 && token[k - 1] == '-') return;
            // Call()
            if (c == '(' && k + 1 < token.Length && token[k + 1] == ')') return;
            // No spaces between the words, so where one ends takes a dictionary to know.
            if (IsWrittenWithoutSpaces(c)) return;
        }

        for (int k = 0; k < token.Length;)
        {
            if (!char.IsLetter(token[k])) { k++; continue; }
            int start = k++;
            while (k < token.Length && (IsInWord(token[k])
                || (token[k] is '\'' or '’' && k + 1 < token.Length && char.IsLetter(token[k + 1])))) k++;
            var word = token[start..k];
            // "Skia's" is right when "Skia" is.
            if (word.Length > 3 && word[^1] == 's' && word[^2] is '\'' or '’') word = word[..^2];
            if (word.Length > 2 && !IsName(word)) into.Add((at + start, word.Length));
        }
    }

    // A letter, a mark on one, the joiners Persian and Hindi write with, a soft hyphen.
    private static bool IsInWord(char c) => char.IsLetter(c) || c is '\u200C' or '\u200D' or '\u00AD'
        || (c >= '\u0300' && char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark);

    // A capital after the first letter: HultUI, iPhone, NVDA.
    private static bool IsName(ReadOnlySpan<char> word)
    {
        foreach (var c in word[1..])
            if (char.IsUpper(c)) return true;
        return false;
    }

    private static bool IsWrittenWithoutSpaces(char c) => c >= '\u0E00' && c is
        <= '\u0FFF'                          // Thai, Lao, Tibetan
        or >= '\u1000' and <= '\u109F'       // Burmese
        or >= '\u1780' and <= '\u17FF'       // Khmer
        or >= '\u3040' and <= '\u30FF'       // Japanese kana
        or >= '\u3400' and <= '\u9FFF'       // Chinese characters
        or >= '\uF900' and <= '\uFAFF'
        or >= '\uD840' and <= '\uD8BF';      // and the rarer ones, which take two chars
}
