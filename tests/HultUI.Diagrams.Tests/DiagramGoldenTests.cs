using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Styling;
using HultUI.Headless;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// Golden images of a diagram (DIAGRAMS.md §10), at scale 1 and 1.5 in the light and the dark
/// theme: nested frames with their titles, the default node cards, routed edges solid and dashed
/// with counts, faded edges off the skeleton, and (the <c>-selected</c> ones) the selection ring
/// with the selected node's edges drawn over the rest and the rest dimmed. Baselines are in
/// <c>Golden/</c>; <c>HULTUI_UPDATE_GOLDENS=1</c> rewrites them.
/// </summary>
public sealed class DiagramGoldenTests
{
    private sealed class Scene(Theme theme, string? selected) : Component
    {
        public override Element Build() =>
            Flex.Column().Background(theme.Background).Children(
                Diagram.Surface(PlacementTests.Sample())
                    .EdgeStyle(e => e.To == "core.Theme" || e.To == "core.Color" ? EdgeLook.Dashed : EdgeLook.Solid)
                    .Selected(selected)
                    .ReducedMotion()
                    .FlexGrow(1));
    }

    private static HeadlessSession Session(Theme theme, float scale, string? selected = null)
    {
        var session = HeadlessSession.Create(760, 560, scale: scale, options: HeadlessOptions.Golden());
        session.Application.Theme = theme;
        session.Window.SetRoot(new Scene(theme, selected).Mount());
        session.PumpFrames(2);
        var surface = (DiagramSurfaceElement)session.Window.FindByRole(HultUI.Core.Accessibility.AccessibilityRole.Group, "Diagram")!.Element;
        session.PumpUntil(() => surface.EdgesRouted, TimeSpan.FromSeconds(20));
        session.PumpFrames(2);
        return session;
    }

    [Fact]
    public void Light()
    {
        using var session = Session(Theme.Light, 1);
        GoldenImage.Match(session.Window, "diagram-light");
    }

    [Fact]
    public void Light_Selected()
    {
        using var session = Session(Theme.Light, 1, "layout.Engine");
        GoldenImage.Match(session.Window, "diagram-light-selected");
    }

    [Fact]
    public void Dark_Selected()
    {
        using var session = Session(Theme.Dark, 1, "layout.Engine");
        GoldenImage.Match(session.Window, "diagram-dark-selected");
    }

    [Fact]
    public void Light_AtOneAndAHalf()
    {
        using var session = Session(Theme.Light, 1.5f);
        GoldenImage.Match(session.Window, "diagram-light-1.5x");
    }

    [Fact]
    public void Dark()
    {
        using var session = Session(Theme.Dark, 1);
        GoldenImage.Match(session.Window, "diagram-dark");
    }

    [Fact]
    public void Dark_AtOneAndAHalf()
    {
        using var session = Session(Theme.Dark, 1.5f);
        GoldenImage.Match(session.Window, "diagram-dark-1.5x");
    }
}
