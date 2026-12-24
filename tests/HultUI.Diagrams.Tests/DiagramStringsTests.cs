using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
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

    /// <summary>The same with the keys going through the hub's edges, the last of which comes to it, and on
    /// to a node without any.</summary>
    private static void ShowAndStep(MarkedScene scene)
    {
        var star = Star();
        var surface = Diagram.Surface(new DiagramView([.. star.Nodes, new("alone", App("Alone"))], [], star.Edges)).ReducedMotion().FlexGrow(1);
        scene.Show(Flex.Column().Children(surface));
        surface.NodeElement("alone")!.Parent!.Focus();
        scene.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        surface.NodeElement("hub")!.Parent!.Focus();
        scene.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        scene.Look();
        scene.Window.PressKey(KeyCode.Left, KeyModifiers.Shift);
        scene.Look();
    }

    [Fact]
    public void EverythingADiagramSays_IsInTheAppsLanguage()
    {
        using var _ = MarkedStrings.Use<DiagramStrings>();
        Assert.Empty(Foreign(MarkedScene.Play(ShowAndStep)));
        Assert.Equal("", string.Join(", ", MarkedStrings.NotAsked<DiagramStrings>()));
    }

    [Fact]
    public void ADiagramOnScreen_ChangesLanguage() => ChangesLanguage(Show, MarkedStrings.Use<DiagramStrings>);

    /// <summary>With the keys on an edge, which says its own name.</summary>
    [Fact]
    public void AnEdgeWithTheFocus_ChangesLanguage() => ChangesLanguage(ShowAndStep, MarkedStrings.Use<DiagramStrings>);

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

    /// <summary>An edge's count is written as the user's culture writes numbers, also on a diagram on
    /// screen when the culture changes.</summary>
    [Fact, UseCulture("en-US")]
    public void AnEdgesCount_IsWrittenAsInTheUsersCulture()
    {
        using var scene = new MarkedScene();
        // Past the node between them, the edge is long enough to carry its count, and the selection shows it.
        var view = new DiagramView([new("a", App("A")), new("between", App("Between")), new("b", App("B"))], [],
            [new DiagramEdge("a", "between"), new DiagramEdge("between", "b"), new DiagramEdge("a", "b", 1234)]);
        scene.Show(Flex.Column().Children(Diagram.Surface(view).ReducedMotion().Selected("a").FlexGrow(1)));
        Assert.Contains("drawn: 1,234", scene.OnScreen());

        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
        Strings.Use(new HultUIStrings());
        scene.Look();
        Assert.Contains("drawn: 1\u00a0234", scene.OnScreen());
    }
}
