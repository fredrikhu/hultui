using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Testing;
using Xunit;
using static HultUI.Testing.MarkedScene;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// What a diagram tells a reader comes from <see cref="DiagramStrings"/> (plan 25, step 1.3b): shown in a
/// made-up language (<see cref="MarkedStrings"/>), all of it must carry its marks.
/// </summary>
public sealed class DiagramStringsTests
{
    /// <summary>A node with ten edges to others and one back: more than a description names.</summary>
    private static DiagramView Star() => new(
        [new("hub", App("Hub")), .. Enumerable.Range(0, 10).Select(i => new DiagramNode("n" + i, App("Node" + i)))],
        [],
        [.. Enumerable.Range(0, 10).Select(i => new DiagramEdge("hub", "n" + i, i + 1)), new DiagramEdge("n3", "hub")]);

    private static void Show(MarkedScene scene) =>
        scene.Show(Flex.Column().Children(Diagram.Surface(Star()).ReducedMotion().FlexGrow(1)));

    [Fact]
    public void EverythingADiagramSays_IsInTheAppsLanguage()
    {
        using var _ = MarkedStrings.Use<DiagramStrings>();
        Assert.Empty(Foreign(MarkedScene.Play(Show)));
        Assert.Equal("", string.Join(", ", MarkedStrings.NotAsked<DiagramStrings>()));
    }

    [Fact]
    public void ADiagramOnScreen_ChangesLanguage() => ChangesLanguage(Show, MarkedStrings.Use<DiagramStrings>);

    /// <summary>The app's own name and descriptions stay, before and after a change of language.</summary>
    [Fact]
    public void TheAppsOwnWords_Win()
    {
        using var scene = new MarkedScene();
        var surface = Diagram.Surface(Star()).ReducedMotion().NodeDescription(n => "about " + n.Id).FlexGrow(1);
        surface.AccessibleName = "Types";
        scene.Show(Flex.Column().Children(surface));
        using (MarkedStrings.Use<DiagramStrings>())
        {
            scene.Look();
            Assert.NotNull(scene.Window.FindByRole(AccessibilityRole.Group, "Types"));
            Assert.Contains("Description: about hub", scene.OnScreen());
        }
    }
}
