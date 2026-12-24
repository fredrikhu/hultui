using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Text;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A paragraph laid out again at the width it measured breaks where it did, with real fonts: what a
/// box that takes its text's width asks. The white space each line ends in took part in the fit but not
/// in the width measured, so the second layout broke once more and drew over what was below the box.
/// (HultUI.Text.Tests has the rule itself, HangingSpaceTests, over a face of one width.)
/// <para>Where text may break with no space, as in Thai and Japanese, a font can set the letters on both
/// sides of the place closer than it sets them apart, so a line measures narrower than its parts: such a
/// line still breaks once more at its own width (docs/DECISIONS.md, "White space at a line's end hangs").
/// Which texts depends on the machine's fonts, so the test measures the parts and lets only that pass.</para>
/// </summary>
public class HangingSpaceTests
{
    private static readonly ResolvedInheritedStyle Sans = new(
        FontFamily: "sans-serif", FontSize: 13f, FontWeight: FontWeight.Regular,
        TextColor: new(0, 0, 0, 255), TextDirection: TextDirection.Auto, Cursor: CursorType.Default);

    [Fact]
    public void AParagraph_LaidOutAtTheWidthItMeasured_BreaksWhereItDid()
    {
        var pipeline = new TextPipeline(new SkiaFontCollection(), new SkiaTextShaper());
        var styles = new[] { Sans, Sans with { FontSize = 13.333f }, Sans with { FontSize = 16f, LetterSpacing = 0.4f },
            Sans with { TextDirection = TextDirection.Rtl } };
        string[] texts = [.. WrapRangeTests.Texts, .. BidiProbeWidthsTests.Paragraphs];
        int wrapped = 0;
        var wrong = new List<string>();
        foreach (var style in styles)
        foreach (string text in texts)
        foreach (var spans in new TextSpan[]?[] { null, [new TextSpan(5, 40, Color.Black, Weight: FontWeight.Bold)] })
        for (float offered = 90f; offered < 700f; offered += 23.7f)
        {
            var first = pipeline.Layout(text, style, offered, null, TextOverflow.Clip, spans);
            if (first.Lines.Count > 1) wrapped++;
            foreach (float own in new[] { first.Size.Width, (first.Size.Width + 12f) - 12f })
            {
                var again = pipeline.Layout(text, style, own, null, TextOverflow.Clip, spans);
                if (Starts(first).SequenceEqual(Starts(again))) continue;
                int k = Enumerable.Range(0, first.Lines.Count).First(i => first.Lines[i].Length != again.Lines[i].Length);
                var line = first.Lines[k];
                float tighter = Tighter(pipeline, text, line, style, spans);
                if (again.Lines[k].Length < line.Length && line.Width + tighter > own + TextPipeline.OneLineFitTolerance)
                    continue;
                wrong.Add($"\"{text[..16]}\" {style.FontSize}px spans={spans is not null} {style.TextDirection}: "
                    + $"{first.Lines.Count} lines at {offered}, {again.Lines.Count} at their own {own:R}; line {k} is "
                    + $"{line.Length} characters, then {again.Lines[k].Length}, {line.Width:R} wide and its parts {tighter:R} wider");
            }
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {wrapped * 2}:\n" + string.Join('\n', wrong.Take(12)));
        Assert.True(wrapped > 1_000, $"only {wrapped} layouts wrapped");
    }

    private static IEnumerable<int> Starts(TextLayout layout) => layout.Lines.Select(l => l.Start);

    // How much narrower the line is than the parts it may break into, where they touch: each stretch of it with no
    // white space, against its parts measured one by one.
    private static float Tighter(TextPipeline pipeline, string text, TextLine line, ResolvedInheritedStyle style,
        TextSpan[]? spans)
    {
        var breaks = LineBreaker.FindBreakOpportunities(text).ToHashSet();
        float tighter = 0;
        int end = line.Start + line.Length;
        for (int from = line.Start, to; from < end; from = to + 1)
        {
            to = from;
            while (to < end && !char.IsWhiteSpace(text[to])) to++;
            int part = from;
            float parts = 0;
            for (int at = from + 1; at <= to; at++)
            {
                if (at < to && !breaks.Contains(at)) continue;
                parts += Width(part, at);
                part = at;
            }
            tighter += parts - Width(from, to);
        }
        return tighter;

        float Width(int from, int to) => to == from ? 0f : pipeline.Layout(text[from..to], style, float.PositiveInfinity, null,
            TextOverflow.Clip, spans?.Where(s => s.Start < to && s.End > from)
                .Select(s => s with { Start = Math.Max(s.Start, from) - from, Length = Math.Min(s.End, to) - Math.Max(s.Start, from) })
                .ToArray()).Size.Width;
    }
}
