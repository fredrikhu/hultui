using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The dotted underline as it is drawn: a golden image of a <see cref="TextDecoration.DottedUnderline"/>
/// span, in the bundled fonts as outlines (<see cref="HeadlessOptions.Golden"/>), so the dots' size,
/// spacing and depth come out the same on Windows and Linux. Baselines are in <c>Golden/</c>;
/// <c>HULTUI_UPDATE_GOLDENS=1</c> rewrites them.
/// </summary>
public sealed class AtomicRunsRenderTests
{
    [Fact]
    public void ADottedUnderlineSpan_DrawsSquaresUnderItsRange()
    {
        using var session = HeadlessSession.Create(160, 40, options: HeadlessOptions.Golden());
        session.Application.Theme = Theme.Light;
        session.Window.SetRoot(Box.New().Padding(new Thickness(8)).Children(
            Text.New(@"caf\xE9.txt").FontSize(16)
                .Spans([new TextSpan(3, 4, new Color(204, 51, 26), Decoration: TextDecoration.DottedUnderline)])));
        session.PumpFrames(2);
        GoldenImage.Match(session.Window, "dotted-underline");
    }
}
