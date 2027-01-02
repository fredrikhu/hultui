using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The white space a line ends in takes no room, in the controls: a label that takes its text's width
/// is as tall as the lines it draws, and a <see cref="TextAreaElement"/>, which breaks its rows itself,
/// breaks them where a label does, starts none with the space before it, and keeps the caret after such
/// a space in sight. (The rule in the text pipeline: HultUI.Text.Tests, HangingSpaceTests.)
/// </summary>
public class HangingSpaceTests
{
    private static readonly string[] Prose =
    [
        "Requestable 3 of them today, and more to come",
        "Play the trailer, then resume from where you stopped the last time you watched this one",
        "one  two   three    four     five      six",
        "the row has to grow with it or the text is clipped and that reads as a fault rather than a narrow pane",
    ];

    [Fact]
    public void ALabelInABoxOfItsOwnWidth_IsAsTallAsTheLinesItDraws()
    {
        // A box no wider than its text, in less room than the text takes on one line: the label is
        // measured in that room, and laid out in the width it measured.
        using var session = HeadlessSession.Create(900, 600);
        int wrapped = 0;
        foreach (string text in Prose)
        for (int room = 90; room < 420; room += 13)
        {
            var label = Core.Builders.Text.New(text);
            var area = TextArea.New("x").Width(20).Height(20);
            session.Window.SetRoot(Flex.Column().Width(room).AlignItems(AlignItems.FlexStart)
                .Children(Box.New().Padding(6.3f).Children(label), area));
            session.PumpFrame();

            var box = label.Layout.AbsoluteContentBox;
            var lines = ContextOf(area).LayoutTextLines(text, label.ResolvedInherited, box.Width, null);
            float drawn = lines[^1].OffsetY + lines[^1].Height;
            Assert.True(drawn <= box.Height + 0.01f,
                $"\"{text}\" in {room}: {lines.Count} lines, {drawn} high, in a label of {box.Width} x {box.Height}");
            if (lines.Count > 1) wrapped++;
        }
        Assert.True(wrapped > 30, $"only {wrapped} labels wrapped");
    }

    [Theory]
    [InlineData("sans-serif", true)]
    [InlineData("Consolas", true)]    // where it is there, its rows break by their count
    [InlineData("Consolas", false)]
    public void ATextArea_BreaksPlainWordsWhereALabelDoes(string family, bool fitsByCount)
    {
        using var session = HeadlessSession.Create(900, 600);
        var area = TextArea.New("").FlexGrow(1).FontFamily(family).FontSize(13f);
        area.FitsByCount = fitsByCount;
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(area));
        session.PumpFrame();
        var ctx = ContextOf(area);
        var style = area.ResolvedInherited;

        // No word is wider than the narrowest: a label cuts such a word where the area does, but may break a
        // word at a hyphen, which the area does not.
        int hanging = 0;
        foreach (string text in Prose)
        {
            area.Text = text;
            for (float width = 80f; width < 700f; width += 1.7f)
            {
                var rows = area.GetLineStarts(width, style).ToArray();
                var lines = ctx.LayoutTextLines(text, style, width, null);
                Assert.True(lines.Select(l => l.Start).SequenceEqual(rows),
                    $"\"{text}\" at {width}: rows at {string.Join(',', rows)}, a label's lines at {string.Join(',', lines.Select(l => l.Start))}");
                Assert.All(rows, start => Assert.True(start == 0 || text[start] != ' '));
                for (int i = 1; i < rows.Length; i++)
                    if (ctx.MeasureText(text[rows[i - 1]..rows[i]], style).Width > width) hanging++;
            }
        }
        Assert.True(hanging > 50, $"only {hanging} rows had a space hang");
    }

    [Theory]
    [InlineData("sans-serif")]
    [InlineData("Consolas")]
    public void ASpaceTypedAtTheEndOfAFullRow_StaysOnIt_WithTheCaretInSight(string family)
    {
        using var session = HeadlessSession.Create(900, 600, options: new HeadlessOptions { RecordDrawCalls = true });
        TextAreaElement Mount(float width)
        {
            var mounted = TextArea.New("first words").FontFamily(family).FontSize(13f).Width(width).Height(200);
            session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(mounted));
            session.PumpFrame();
            return mounted;
        }
        var area = Mount(300);
        var style = area.ResolvedInherited;
        var chrome = area.Layout.AbsoluteBorderBox.Width - area.Layout.AbsoluteContentBox.Width;
        float words = ContextOf(area).MeasureText("first words", style).Width;
        area = Mount(words + chrome + 0.5f);   // the words fit, a space after them does not
        area.CursorPosition = area.Text.Length;
        area.Focus();
        session.PumpFrames(2);
        var content = area.Layout.AbsoluteContentBox;
        Assert.Equal(words + 0.5f, content.Width, 2);
        float top = Caret(area).Y;

        foreach (string typed in new[] { " ", " ", " " })
        {
            session.Window.RenderLog.Clear();
            session.Window.TypeText(typed);
            session.PumpFrame();
            Assert.Equal([0], area.GetLineStarts(content.Width, style));
            var caret = Caret(area);
            Assert.Equal(top, caret.Y);
            Assert.True(caret.X >= content.Right - 3f && caret.Right <= content.Right + 0.01f, $"the caret at {caret} in {content}");
            Assert.True(DrewCaretAt(session, caret), $"no caret drawn at {caret}");
        }

        // The next word starts the next row, with none of the spaces before it.
        session.Window.TypeText("x");
        session.PumpFrame();
        Assert.Equal([0, "first words   ".Length], area.GetLineStarts(content.Width, style));
        Assert.True(Caret(area).Y > top);

        Assert.Equal("first words   x", area.Text);
    }

    /// <summary>In right-to-left text the space a row ends in is at its left: it hangs there too, and never
    /// moves the words off the other edge, away from where the caret takes them to be. The caret after it is
    /// past the words.</summary>
    [Theory]
    [InlineData(TextDirection.Ltr)]
    [InlineData(TextDirection.Rtl)]
    public void ARightToLeftRow_IsDrawnInsideTheBox_WhereTheCaretTakesItToBe(TextDirection direction)
    {
        const string hebrew = "שלום עולם זה טקסט ארוך מספיק כדי להישבר לכמה שורות בתוך התיבה הצרה";
        const string arabic = "مرحبا بالعالم هذا نص طويل بما يكفي لينكسر إلى عدة أسطر داخل المربع الضيق";
        using var session = HeadlessSession.Create(900, 600);
        var area = TextArea.New("").FlexGrow(1).FontSize(13f);
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(area));
        session.PumpFrame();
        var ctx = ContextOf(area);
        var style = area.ResolvedInherited with { TextDirection = direction };
        float space = ctx.MeasureText("x x", style).Width - 2 * ctx.MeasureText("x", style).Width;
        int hanging = 0;
        foreach (string text in new[] { hebrew, arabic, hebrew + " and some English " + arabic })
        {
            area.Text = text;
            for (float width = 90f; width < 500f; width += 3.3f)
            {
                var starts = area.GetLineStarts(width, style).ToArray();
                for (int i = 0; i < starts.Length; i++)
                {
                    string row = text[starts[i]..(i + 1 < starts.Length ? starts[i + 1] : text.Length)];
                    Assert.False(char.IsWhiteSpace(row[0]));
                    // As the area draws it: one line in the area's width.
                    var drawn = Assert.Single(ctx.LayoutTextLines(row, style, width, null));
                    Assert.True(drawn.Width <= width + 0.01f, $"\"{row}\" is {drawn.Width} wide in {width}");
                    float left = float.MaxValue, right = float.MinValue;
                    string words = row.TrimEnd();
                    for (int k = 0; k <= words.Length; k++)
                    {
                        float x = ctx.TextCaretX(words, style, k);
                        (left, right) = (Math.Min(left, x), Math.Max(right, x));
                    }
                    if (char.IsWhiteSpace(row[^1]))
                    {
                        float end = ctx.TextCaretX(row, style, row.Length);
                        Assert.Equal(direction == TextDirection.Rtl ? -space : right + space, end, 0.1f);
                    }
                    // In one direction the caret goes from edge to edge of what is drawn.
                    Assert.True(left > -0.01f && right < drawn.Width + 0.01f, $"\"{row}\": the caret from {left} to {right}");
                    if (!row.Any(char.IsAsciiLetter))
                        Assert.True(left < 0.01f && right > drawn.Width - 0.01f, $"\"{row}\": the caret from {left} to {right}");
                    if (char.IsWhiteSpace(row[^1]) && drawn.Width + space > width)
                        hanging++;
                }
            }
        }
        Assert.True(hanging > 20, $"only {hanging} rows had a space hang");
    }

    /// <summary>The rich text editor lays its paragraphs out with the pipeline: a space typed after a full
    /// line stays on it, the caret beside the last word, and the next word starts the next line.</summary>
    [Fact]
    public void ASpaceTypedAfterAFullLineOfRichText_StaysOnIt_WithTheCaretInSight()
    {
        using var session = HeadlessSession.Create(900, 600);
        RichTextEditorElement Mount(float width)
        {
            var mounted = RichTextEditor.New(RichDocument.FromPlainText("first words")).FontSize(13f).Width(width).Height(200);
            session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(mounted));
            session.PumpFrames(2);
            return mounted;
        }
        Rect CaretOf(RichTextEditorElement e) => ((ITouchTextEditing)e).TouchCaretBoxes()!.Value.End;
        void ToEnd(RichTextEditorElement e, int offset)
        {
            e.State.Select(RichSelection.Caret(0, offset));
            session.PumpFrame();
        }

        var editor = Mount(300);
        ToEnd(editor, 11);
        float words = CaretOf(editor).X - editor.Layout.AbsoluteContentBox.X;
        float chrome = editor.Layout.AbsoluteBorderBox.Width - editor.Layout.AbsoluteContentBox.Width;
        editor = Mount(words + chrome + 2f);   // the words and the caret fit, a space after them does not
        editor.Focus();
        ToEnd(editor, 11);
        var content = editor.Layout.AbsoluteContentBox;
        var before = CaretOf(editor);

        foreach (string typed in new[] { " ", " " })
        {
            session.Window.TypeText(typed);
            session.PumpFrame();
            var caret = CaretOf(editor);
            Assert.Equal(before.Y, caret.Y);
            Assert.True(caret.X >= before.X - 0.01f && caret.Right <= content.Right + 0.01f, $"the caret at {caret} in {content}");
        }
        session.Window.TypeText("x");
        session.PumpFrame();
        Assert.True(CaretOf(editor).Y > before.Y);
        Assert.Equal("first words  x", editor.State.Document.Blocks[0].Text);
    }

    private static Rect Caret(TextAreaElement area) => ((ITouchTextEditing)area).TouchCaretBoxes()!.Value.End;

    // Whether the last frame drew the caret where the area says it is, to the precision the log keeps.
    private static bool DrewCaretAt(HeadlessSession session, Rect caret)
    {
        foreach (var op in session.Window.RenderLog.Named("DrawRect"))
        {
            var m = Regex.Match(op.Args, @"^\(([-\d.]+),([-\d.]+) 1\.5x([\d.]+)\)");
            if (!m.Success) continue;
            float F(int g) => float.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
            if (Math.Abs(F(1) - caret.X) < 0.06f && Math.Abs(F(2) - caret.Y) < 0.06f) return true;
        }
        return false;
    }

    // The context the last frame drew with, which an area takes when it is drawn.
    private static IRenderContext ContextOf(TextAreaElement area) =>
        (IRenderContext)typeof(TextAreaElement)
            .GetField("_renderCtx", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(area)!;
}
