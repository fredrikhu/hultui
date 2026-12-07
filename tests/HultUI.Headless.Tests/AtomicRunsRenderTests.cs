using System.Globalization;
using System.Text.RegularExpressions;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// Atomic runs and the dotted underline as they are drawn: a text field's escape is drawn as its
/// shown text in its own style, a click on it puts the caret on its nearer edge, and the arrow keys
/// cross it in right-to-left text. The golden pins the dots' size, spacing and depth, in the bundled
/// fonts as outlines (<see cref="HeadlessOptions.Golden"/>), the same on Windows and Linux; baselines
/// are in <c>Golden/</c>, and <c>HULTUI_UPDATE_GOLDENS=1</c> rewrites them.
/// </summary>
public sealed class AtomicRunsRenderTests
{
    private static readonly Color EscapeColor = new(204, 51, 26);

    private static IReadOnlyList<AtomicRun>? Escapes(string value)
    {
        List<AtomicRun>? runs = null;
        for (int i = 0; i < value.Length; i++)
            if (value[i] is >= '\uDC80' and <= '\uDCFF')
                (runs ??= []).Add(new AtomicRun(i, 1, $"\\x{value[i] - 0xDC00:X2}", EscapeColor, TextDecoration.DottedUnderline));
        return runs;
    }

    private const string Name = "caf\uDCE9.txt";

    [Fact]
    public void ADottedUnderlineSpan_DrawsSquaresUnderItsRange()
    {
        using var session = HeadlessSession.Create(160, 40, options: HeadlessOptions.Golden());
        session.Application.Theme = Theme.Light;
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(
            Text.New(@"caf\xE9.txt").FontSize(16)
                .Spans([new TextSpan(3, 4, EscapeColor, Decoration: TextDecoration.DottedUnderline)])));
        session.PumpFrames(2);
        GoldenImage.Match(session.Window, "dotted-underline");
    }

    [Fact]
    public void AnEscape_IsDrawnAsItsShownText_WithItsDottedSpan()
    {
        using var session = HeadlessSession.Create(300, 60, options: HeadlessOptions.DeterministicRecording());
        var input = TextInput.New(Name).FindAtomicRuns(Escapes).Width(Dimension.Px(260));
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(input));
        session.PumpFrame();

        var text = Assert.Single(session.Window.RenderLog.Named("DrawText"), o => o.Args.Contains(".txt"));
        Assert.Contains(@"""caf\\xE9.txt""", text.Args); // the log escapes the backslash
        Assert.Contains("spans=[3+4:#CC331A/DottedUnderline]", text.Args);
    }

    [Fact]
    public void AppSpans_AreDrawnBesideTheRuns_AndANewListIsFollowedWithoutCallingTheFunction()
    {
        using var session = HeadlessSession.Create(300, 60, options: HeadlessOptions.DeterministicRecording());
        int calls = 0;
        var input = TextInput.New(Name).FindAtomicRuns(v => { calls++; return Escapes(v); }).Width(Dimension.Px(260));
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(input));
        session.PumpFrame();
        int before = calls;

        // An app span over "f" + the byte + "." is cut where the run interrupts it.
        input.Spans = [new TextSpan(2, 3, new Color(0, 0, 255))];
        session.Window.RenderLog.Clear();
        session.PumpFrame();

        var text = Assert.Single(session.Window.RenderLog.Named("DrawText"), o => o.Args.Contains(".txt"));
        Assert.Contains("spans=[2+1:#0000FF, 3+4:#CC331A/DottedUnderline, 7+1:#0000FF]", text.Args);
        Assert.Equal(before, calls);
    }

    /// <summary>A preedit is spliced in at the caret; an escape after it keeps its style, moved past
    /// the preedit, so it never looks like typed text (app spans are dropped while composing).</summary>
    [Fact]
    public void WhileComposing_AnEscapeAfterTheCaret_KeepsItsSpan_MovedPastThePreedit()
    {
        using var session = HeadlessSession.Create(300, 60, options: HeadlessOptions.DeterministicRecording());
        var input = TextInput.New(Name).FindAtomicRuns(Escapes).Width(Dimension.Px(260));
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(input));
        session.PumpFrame();
        session.Window.Click(input);
        input.CursorPosition = 3;
        EventDispatcher.Dispatch(new TextEditingEvent { Text = "ni" }, input);
        session.Window.RenderLog.Clear();
        session.PumpFrame();

        var text = Assert.Single(session.Window.RenderLog.Named("DrawText"), o => o.Args.Contains(".txt"));
        Assert.Contains(@"""cafni\\xE9.txt""", text.Args); // the log escapes the backslash
        Assert.Contains("spans=[5+4:#CC331A/DottedUnderline]", text.Args);
    }

    [Fact]
    public void AClickOnAnEscape_PutsTheCaretOnItsNearerEdge()
    {
        using var session = HeadlessSession.Create(300, 60, options: HeadlessOptions.DeterministicRecording());
        var input = TextInput.New(Name).FindAtomicRuns(Escapes).Width(Dimension.Px(260));
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(input));
        session.PumpFrame();
        session.Window.Click(input);
        session.PumpFrame();

        // Where the field draws its caret before and after the escape.
        var (x3, y) = CaretAt(session, input, 3);
        var (x4, _) = CaretAt(session, input, 4);
        Assert.True(x4 - x3 > 8, $"the escape is drawn {x4 - x3} wide");

        session.Window.Click(x3 + (x4 - x3) / 4, y);
        Assert.Equal(3, input.CursorPosition);
        session.Window.Click(x3 + (x4 - x3) * 3 / 4, y);
        Assert.Equal(4, input.CursorPosition);
    }

    private static (float X, float Y) CaretAt(HeadlessSession session, TextInputElement input, int position)
    {
        input.CursorPosition = position;
        input.MarkPaintDirty();
        session.Window.RenderLog.Clear();
        session.PumpFrame();
        // The caret is the field's one rect of its CursorWidth.
        var caret = session.Window.RenderLog.Named("DrawRect").Select(o => Regex.Match(o.Args, @"^\(([-\d.]+),([-\d.]+) 1\.5x([\d.]+)\)"))
            .Single(m => m.Success);
        float x = float.Parse(caret.Groups[1].Value, CultureInfo.InvariantCulture);
        float top = float.Parse(caret.Groups[2].Value, CultureInfo.InvariantCulture);
        float height = float.Parse(caret.Groups[3].Value, CultureInfo.InvariantCulture);
        return (x, top + height / 2);
    }

    /// <summary>In right-to-left text Right lowers the offset: a step into a run's shown text lands
    /// on the run's edge in the direction the step moved in the text, so the caret crosses it both
    /// ways and is never stuck before it (the Skia context's visual steps, no recording). The chip
    /// shows right-to-left text: an escape's left-to-right "\xE9" inside right-to-left text meets
    /// the visual steps' own trouble with an embedded left-to-right stretch, which plain text has
    /// too.</summary>
    [Fact]
    public void InRightToLeftText_TheArrowKeysCrossARunBothWays()
    {
        using var session = HeadlessSession.Create(300, 60);
        const string value = "שלום{u:42}עולם"; // the chip at 4..10, the value 14 long
        var input = TextInput.New(value).FindAtomicRuns(v =>
        {
            int at = v.IndexOf("{u:42}", StringComparison.Ordinal);
            return at < 0 ? null : [new AtomicRun(at, 6, "אנה")];
        }).Width(Dimension.Px(260));
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(input));
        session.PumpFrame();
        session.Window.Click(input);
        session.PumpFrame();

        foreach (var (key, from, to) in new[] { (KeyCode.Right, value.Length, 0), (KeyCode.Left, 0, value.Length) })
        {
            input.CursorPosition = from;
            var seen = new List<int> { from };
            for (int i = 0; i < 20 && input.CursorPosition != to; i++)
            {
                session.Window.PressKey(key);
                session.PumpFrame();
                seen.Add(input.CursorPosition);
            }
            Assert.True(input.CursorPosition == to, $"{key}: {string.Join(",", seen)}");
            Assert.Contains(4, seen);
            Assert.Contains(10, seen);
            Assert.DoesNotContain(seen, p => p is > 4 and < 10);
        }
    }
}
