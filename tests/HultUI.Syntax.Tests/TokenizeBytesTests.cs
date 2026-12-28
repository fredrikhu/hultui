using System.Runtime.CompilerServices;
using System.Text;
using HultUI.Core.Rendering;
using HultUI.Syntax;
using TextMateSharp.Grammars;
using Xunit;

namespace HultUI.Syntax.Tests;

/// <summary>
/// Most of a tokenize's bytes are TextMateSharp's own: its tokens, scope lists, state stacks
/// and copies of the lines. Until plan 17 round 9 the highlighter asked it for token objects,
/// each with a list of its scope names, and matched every list against the theme: Theme.Match built a
/// new list of rules each call, 58-75 bytes a token, 12 % of an XML response's tokenize. Now it asks
/// for the encoded tokens, two numbers a token with the theme's colour in them, and adds only the
/// spans it returns.
/// </summary>
public class TokenizeBytesTests
{
    /// <summary>An XML response as Meridian's pretty view shows it: groups of orders, one element
    /// or attribute run a line.</summary>
    private static string Orders()
    {
        var text = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<orders>\n");
        for (int g = 0; g < 10; g++)
        {
            text.Append($"  <group id=\"g{g}\">\n");
            for (int o = 0; o < 10; o++)
                text.Append($"    <order id=\"{g * 10 + o}\">\n      <customer>Customer {g}-{o}</customer>\n")
                    .Append($"      <total currency=\"EUR\">{(g * 31 + o * 7) % 997}.50</total>\n    </order>\n");
            text.Append("  </group>\n");
        }
        return text.Append("</orders>\n").ToString();
    }

    /// <summary>A JSON response as Meridian's pretty view shows it: an array of objects, one key a
    /// line.</summary>
    private static string Accounts()
    {
        var text = new StringBuilder("{\n  \"accounts\": [\n");
        for (int i = 0; i < 100; i++)
            text.Append("    {\n")
                .Append($"      \"id\": {i},\n      \"name\": \"Account {i}\",\n")
                .Append($"      \"active\": {(i % 3 == 0 ? "false" : "true")},\n      \"balance\": {i * 17 % 991}.25\n")
                .Append(i < 99 ? "    },\n" : "    }\n");
        return text.Append("  ]\n}\n").ToString();
    }

    public static TheoryData<string> Bodies => ["a.xml", "a.json"];

    private static string Body(string path) => path.EndsWith(".xml") ? Orders() : Accounts();

    /// <summary>The highlighter's own bytes a token, over what TextMateSharp allocates for the
    /// encoded tokens of the same lines with the same grammar: the spans it returns, 32 bytes a
    /// token in the XML and 20 in the JSON. With token objects and their scope lists it was 126
    /// and 167 on TextMateSharp 2.</summary>
    [Theory]
    [MemberData(nameof(Bodies))]
    public void ATokenizeAllocatesLittleOverTextMateSharpsOwn(string path)
    {
        var (ours, _, encoded, _, tokens) = Measure(path);

        double perToken = (ours - encoded) / (double)tokens;
        Assert.True(perToken < 60, $"{perToken:0} bytes a token over TextMateSharp's ({ours:N0} against {encoded:N0}, {tokens:N0} tokens)");
    }

    /// <summary>What the encoded tokens save: the tokenize allocates less than TextMateSharp's token
    /// objects for the same lines alone (79 % of them in the JSON, 81 % in the XML); coloured from
    /// token objects it is 105 % and 103 %. The spans it returns are left out, since they cost the
    /// same either way: they are a fifth of an XML tokenize now that TextMateSharp 3 no longer
    /// allocates a result for every match, and hid what the encoded tokens save.</summary>
    [Theory]
    [MemberData(nameof(Bodies))]
    public void ATokenizeAllocatesLessThanTokenObjectsWould(string path)
    {
        var (ours, spans, _, objects, _) = Measure(path);

        double share = (ours - spans) / (double)objects;
        Assert.True(share < 0.95, $"{share:P0} of the token objects' bytes ({ours:N0} less {spans:N0} of spans, against {objects:N0})");
    }

    /// <summary>Bytes of one tokenize by the highlighter and of the spans it returned, of
    /// TextMateSharp's walk over the same lines with encoded tokens and with token objects, and the
    /// walk's token count.</summary>
    private static (long Ours, long Spans, long Encoded, long Objects, long Tokens) Measure(string path)
    {
        string text = Body(path);
        IGrammar? grammar = null;
        IReadOnlyList<TextSpan>[]? coloured = null;
        for (int i = 0; i < 3; i++)   // the grammar's first use, and the colours' first lookup
            Tokenize(g => grammar = g);

        var lines = Slices(text);
        long tokens = 0;
        Walk(encoded: true);
        Walk(encoded: false);
        long encoded = Bytes(() => Walk(encoded: true));
        long objects = Bytes(() => Walk(encoded: false));
        long ours = Bytes(() => Tokenize(null));
        long spans = coloured!.Where(line => line.Count > 0)
            .Sum(line => ArrayHeader + (long)line.Count * Unsafe.SizeOf<TextSpan>());
        return (ours, spans, encoded, objects, tokens);

        void Tokenize(Func<IGrammar, IGrammar>? wrap)
        {
            coloured = SyntaxHighlighter.TokenizeLines(path, text, SyntaxHighlighter.DefaultMaxLines,
                CancellationToken.None, SteppingClock.Standing, wrap);
            Assert.NotNull(coloured);
        }

        void Walk(bool encoded)
        {
            tokens = 0;
            IStateStack? state = null;
            foreach (var line in lines)
            {
                if (encoded)
                {
                    var result = grammar!.TokenizeLine2(new LineText(line), state, TimeSpan.MaxValue);
                    state = result.RuleStack;
                    tokens += result.Tokens.Length / 2;
                }
                else
                {
                    var result = grammar!.TokenizeLine(new LineText(line), state, TimeSpan.MaxValue);
                    state = result.RuleStack;
                    tokens += result.Tokens.Length;
                }
            }
        }

        static long Bytes(Action run)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            run();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    /// <summary>An array's bytes before its first element, on 64 bits.</summary>
    private const int ArrayHeader = 24;

    /// <summary>The lines as the highlighter hands them over, slices of the text: TextMateSharp
    /// copies a slice once more than a line that is a string of its own.</summary>
    private static ReadOnlyMemory<char>[] Slices(string text)
    {
        var lines = new List<ReadOnlyMemory<char>>();
        for (int start = 0; start < text.Length;)
        {
            int end = text.IndexOf('\n', start);
            lines.Add(text.AsMemory(start, end - start));
            start = end + 1;
        }
        return [.. lines];
    }
}
