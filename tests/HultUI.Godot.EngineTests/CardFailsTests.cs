using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HColor = HultUI.Core.Primitives.Color;

namespace HultUI.Godot.EngineTests;

/// <summary>The card cannot be drawn on any more. The last thing its run does: it is not tried again.</summary>
public partial class CardFailsTests : Stage
{
    [EngineTest(Window = true)]
    public async Task The_game_goes_on_in_memory()
    {
        if (HultUIApplicationHost.Card is not { } card) return;
        TextInputElement field = null!;
        BoxElement box = null!;
        var ui = await Show(() => Flex.Column(gap: 8).Children(field = TextInput.New("").Width(200).Height(34),
            box = Box.New().Width(200).Height(200).Background(new HColor(255, 0, 0))));
        var hidden = await Show(() => Box.New().Width(50).Height(50), new Rect2(500, 0, 100, 100));
        hidden.Visible = false;
        await Click(Middle(ui, field));
        await Type("half a na");

        card.GiveUp(new InvalidOperationException("the test's own"));
        card.GiveUp(new InvalidOperationException("told of once"));
        await Frames(3);
        Check(HultUIApplicationHost.Card is null && !HultUIApplicationHost.CardIsComing);
        Check(ui.PlatformWindow!.Card is null);
        await Type("me");
        Equal("half a name", field.Text);
        box.Background(new HColor(0, 0, 255));
        var at = (Vector2I)(GetViewport().GetStretchTransform() * Middle(ui, box));
        using (var screen = await Screen()) Equal(Colors.Blue, screen.GetPixelv(at));

        // One that was hidden then, and one that comes after.
        hidden.Visible = true;
        await Frames(3);
        Check(hidden.PlatformWindow!.Card is null);
        var next = await Show(() => Box.New().Width(100).Height(100).Background(new HColor(0, 255, 0)), new Rect2(600, 100, 200, 200));
        Check(next.PlatformWindow!.Card is null);
        at = (Vector2I)(GetViewport().GetStretchTransform() * new Vector2(650, 150));
        using (var screen = await Screen()) Equal(Colors.Lime, screen.GetPixelv(at));
    }
}
