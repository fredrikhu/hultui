using HultUI.Core.Rendering;
using HultUI.Syntax;
using TextMateSharp.Grammars;
using Xunit;

namespace HultUI.Syntax.Tests;

/// <summary>
/// A line longer than <see cref="SyntaxHighlighter.LongLine"/> characters is coloured on those
/// first characters only, and leaves the state it started in, as a line stopped at its budget
/// does. A budget alone does not bound a line: it is looked at between matches, and one match can
/// take the square of the line, 21 s for 20,000 characters of <c>a::</c> in C++. So a text that
/// can reach such a grammar (<see cref="EmbeddedLanguages.SlowOnLongLines"/>) is held to
/// <see cref="SyntaxHighlighter.SlowLongLine"/>.
/// </summary>
public class LongLineTests
{
    private static IReadOnlyList<TextSpan>[] Tokenize(string path, string text) =>
        SyntaxHighlighter.TokenizeLines(path, text, SyntaxHighlighter.DefaultMaxLines, default, SteppingClock.Standing)!;

    /// <summary>Strings and punctuation all the way along, as a minified bundle's line.</summary>
    private static string Dense(int chars)
    {
        var line = new System.Text.StringBuilder("var a = [");
        for (int i = 0; line.Length < chars; i++) line.Append('"').Append(i).Append("\",");
        return line.Append("];").ToString();
    }

    [Theory]
    [InlineData("a.js", SyntaxHighlighter.LongLine)]
    [InlineData("a.cs", SyntaxHighlighter.LongLine)]
    [InlineData("a.json", SyntaxHighlighter.LongLine)]
    [InlineData("a.cpp", SyntaxHighlighter.SlowLongLine)]
    [InlineData("a.h", SyntaxHighlighter.SlowLongLine)]
    [InlineData("a.cu", SyntaxHighlighter.SlowLongLine)]
    [InlineData("a.sh", SyntaxHighlighter.SlowLongLine)]
    [InlineData("a.jl", SyntaxHighlighter.SlowLongLine)]
    public void ALongLine_IsColouredOnItsFirstCharacters_AndTheRestIsPlain(string path, int longLine)
    {
        string line = Dense(SyntaxHighlighter.LongLine + 4_000);

        var spans = Tokenize(path, line)[0];

        Assert.Equal(Tokenize(path, line[..longLine])[0], spans);
        Assert.InRange(spans[^1].End, longLine - 8, longLine);
    }

    /// <summary>A text whose grammar embeds others has the limit of what it can reach: Markdown's own
    /// lines are cheap, but one in a C++ fence is C++. A text after one that reached C++ may use its
    /// registry, and keeps its own limit.</summary>
    [Theory]
    [InlineData("a.md", "", SyntaxHighlighter.LongLine)]
    [InlineData("a.md", "```cpp\nint a;\n```\n", SyntaxHighlighter.SlowLongLine)]
    [InlineData("a.md", "```sh\nls\n```\n", SyntaxHighlighter.SlowLongLine)]
    [InlineData("a.md", "```js\nvar a;\n```\n", SyntaxHighlighter.LongLine)]
    [InlineData("a.rb", "", SyntaxHighlighter.LongLine)]
    [InlineData("a.rb", "x = <<~SH\n  ls\nSH\n", SyntaxHighlighter.SlowLongLine)]
    public void ATextThatEmbedsLanguages_HasTheLimitOfThoseItReaches(string path, string above, int longLine)
    {
        Tokenize("a.md", "```cpp\nint a;\n```\n```js\nvar a;\n```\n");
        string line = string.Concat(Enumerable.Repeat("`a` ", (SyntaxHighlighter.LongLine + 4_000) / 4));

        var spans = Tokenize(path, above + line)[above.Count(c => c == '\n')];

        Assert.InRange(spans[^1].End, longLine - 8, longLine);
    }

    /// <summary>Of the grammars a file can get, the slow ones and those that name one, however far
    /// down, are the ones held to the lower limit for every text of theirs. The rest that name one
    /// scan each text for it.</summary>
    [Fact]
    public void TheGrammarsThatReachASlowOne_AreTheOnesHeldToTheLowerLimit()
    {
        var options = new RegistryOptions(ThemeName.DarkPlus);
        var names = new Dictionary<string, string[]?>();
        string[] slow = ["source.cpp", "source.cuda-cpp", EmbeddedLanguages.Shell];
        var roots = options.GetAvailableLanguages().SelectMany(l => l.Extensions ?? [])
            .Select(options.GetScopeByExtension).Where(s => s is not null && NamesOf(s) is not null).Distinct().ToList();
        Assert.True(roots.Count > 50, $"{roots.Count} grammars");

        foreach (var root in roots)
        {
            var reached = new HashSet<string> { root };
            var queue = new Queue<string>(reached);
            while (queue.TryDequeue(out var scope))
                foreach (var name in NamesOf(scope)!)
                    if (NamesOf(name) is not null && reached.Add(name)) queue.Enqueue(name);
            bool held = EmbeddedLanguages.SlowOnLongLines.Contains(root);
            if (EmbeddedLanguages.Scans(root)) Assert.Equal(slow.Contains(root), held);
            else Assert.True(reached.Overlaps(slow) == held, $"{root}: reaches a slow grammar {!held}, held to the lower limit {held}");
        }

        string[]? NamesOf(string scope)
        {
            if (names.TryGetValue(scope, out var known)) return known;
            object? grammar = null;
            try { grammar = options.GetGrammar(scope); }
            catch { }   // no such grammar
            return names[scope] = grammar is null ? null : EmbeddedLanguages.NamesIn(grammar, scope);
        }
    }

    /// <summary>A fence whose language is cut short at a limit is the fence of what is left, and which
    /// of the limits a text has is known only after its fences are: the scan reads it at both.</summary>
    [Theory]
    [InlineData(SyntaxHighlighter.SlowLongLine)]
    [InlineData(SyntaxHighlighter.LongLine)]
    public void AFenceCutShortAtALimit_IsFound(int longLine)
    {
        string line = "> " + new string(' ', longLine - 7) + "```js";
        Assert.Equal(longLine, line.Length);
        var found = new HashSet<string>();

        Assert.False(EmbeddedLanguages.FencesIn(line + "q", found));

        Assert.Equal(["source.js"], found);
        // One character on, the cut leaves "```j", and the whole line's "jsq" names no language either.
        found.Clear();
        Assert.False(EmbeddedLanguages.FencesIn(" " + line + "q", found));
        Assert.Empty(found);
    }

    /// <summary>A comment opened in the coloured part and left open: the next line starts from
    /// the state the long line started in, so it is code, not comment.</summary>
    [Fact]
    public void TheLineAfterALongLine_StartsFromTheStateTheLongLineStartedIn()
    {
        string code = "var b = 1;";
        var spans = Tokenize("a.js", "/* " + new string('x', SyntaxHighlighter.LongLine) + "\n" + code);

        Assert.Equal(Tokenize("a.js", code)[0], spans[1]);
    }

    /// <summary>A line of exactly the limit is a whole line, and a comment it leaves open runs on.</summary>
    [Fact]
    public void ALineOfTheLimit_IsWhole()
    {
        string line = "var a = 1;" + new string(' ', SyntaxHighlighter.LongLine - 12) + "/*";
        var spans = Tokenize("a.js", line + "\nvar b = 1;");

        Assert.Equal(SyntaxHighlighter.LongLine, line.Length);
        Assert.Equal(spans[0][^1].Color, Assert.Single(spans[1]).Color);
    }

    /// <summary>The limit falls between the two halves of an emoji: the line is cut before it.</summary>
    [Fact]
    public void ACutNeverSplitsASurrogatePair()
    {
        string head = "var s = \"" + new string('x', SyntaxHighlighter.LongLine - 10);
        string line = head + "\U0001F600" + new string('y', 500) + "\";";
        Assert.True(char.IsHighSurrogate(line[SyntaxHighlighter.LongLine - 1]));

        Assert.Equal(Tokenize("a.js", head)[0], Tokenize("a.js", line)[0]);
    }

    /// <summary>A long line a diff walks only for its state leaves the state it started in, so
    /// it needs no tokenize at all: the walk costs what it would with a short line there, and
    /// the lines shown below it are coloured as a whole tokenize colours them.</summary>
    [Fact]
    public void ALongLineNobodyShows_IsNotTokenized()
    {
        static string Text(string line) => "/* c */\n" + line + "\nvar b = 1; // after\n";
        LineRange[] shown = [new(3, 3)];

        string comment = Text("/* " + new string('x', SyntaxHighlighter.LongLine));
        Assert.Equal(Tokenize("a.js", comment)[2], Diff(comment).New![2]);

        string dense = Text(Dense(SyntaxHighlighter.LongLine + 4_000));
        Diff(Text("x"));
        long @long = Bytes(() => Diff(dense)), @short = Bytes(() => Diff(Text("x")));
        Assert.True(@long < @short + 100_000, $"{@long:N0} bytes against {@short:N0}");

        TokenizedDiff Diff(string t) => SyntaxHighlighter.TokenizeDiff("a.js", null, [], t, shown,
            SyntaxHighlighter.DefaultMaxLines, default, SteppingClock.Standing);

        static long Bytes(Action tokenize)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            tokenize();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }
}
