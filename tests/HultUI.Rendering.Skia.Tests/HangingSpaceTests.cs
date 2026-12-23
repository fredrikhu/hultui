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
        string[] texts = [.. WrapRangeTests.Latin, .. BidiProbeWidthsTests.Paragraphs];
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
                if (!Starts(first).SequenceEqual(Starts(again)))
                    wrong.Add($"\"{text[..16]}\" {style.FontSize}px spans={spans is not null} {style.TextDirection}: "
                        + $"{first.Lines.Count} lines at {offered}, {again.Lines.Count} at their own {own:R}");
            }
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {wrapped * 2}:\n" + string.Join('\n', wrong.Take(12)));
        Assert.True(wrapped > 1_000, $"only {wrapped} layouts wrapped");
    }

    private static IEnumerable<int> Starts(TextLayout layout) => layout.Lines.Select(l => l.Start);
}
