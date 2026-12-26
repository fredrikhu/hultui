using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;

namespace CoinField;

/// <summary>What the player can set, and how: the pages do not know of Godot, so they run in a headless test too.</summary>
public sealed record Settings(Func<float> Scale, Action<float> SetScale, Func<bool> OnCard, Action<bool> SetOnCard);

/// <summary>What is on the screen: the coins and the clock while the player plays, and else a menu.</summary>
/// <remarks>The root fills the screen and draws nothing itself. There the game shows, and takes the clicks.</remarks>
public sealed class Pages(GameState state, Settings settings, Action quit) : Component
{
    public override Element Build() =>
        Flex.Column().Width(Dimension.Percent(100)).Height(Dimension.Percent(100)).Children(state.Phase switch
        {
            Phase.Playing => new Hud(state).Mount(),
            Phase.Paused => new PauseMenu(state, settings, quit).Mount(),
            _ => new Finish(state).Mount(),
        });
}

internal static class Look
{
    public static readonly Color Panel = new(18, 24, 38, 224);
    public static readonly Color Gold = Color.FromHex("#FBBF24");
    public static readonly Color Quiet = Color.FromHex("#A9B8CE");

    /// <summary>A panel in the middle of a screen that is darker around it.</summary>
    public static Element Menu(string title, params Element[] children) =>
        Box.New().FlexGrow(1).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center).Background(new Color(0, 0, 0, 110)).Children(
            Flex.Column(gap: 14).Width(380).Padding(24).CornerRadius(14).Background(Panel)
                .BorderWidth(1).BorderColor(new Color(255, 255, 255, 36)).Children(
                    [Text.New(title).Heading(1).FontSize(24f).FontWeight(FontWeight.Bold), .. children]));

    public static Element Best(IReadOnlyList<BestTime> times) =>
        Flex.Column(gap: 4).Children(
            [Text.New("Best times").Heading(2).FontSize(13f).TextColor(Quiet), .. times.Select((t, i) =>
                Flex.Row(gap: 10).FontSize(14f).Children(
                    Text.New($"{i + 1}").Width(16).TextColor(Quiet),
                    Text.New(t.Name).FlexGrow(1).MaxLines(1).TextOverflow(TextOverflow.Ellipsis),
                    Text.New(GameState.Clock(t.Tenths))))]);
}

/// <summary>Built again ten times a second, for the clock: so it is a component of its own, and small.</summary>
public sealed class Hud(GameState state) : Component
{
    public override Element Build() =>
        Flex.Row(gap: 12).Padding(16).AlignItems(AlignItems.Center).Children(
            Pill(Text.New($"{state.Coins} of {GameState.AllCoins} coins").TextColor(Look.Gold)),
            Pill(Text.New(GameState.Clock(state.Tenths))),
            Box.New().FlexGrow(1),
            Button.New("Menu", ButtonVariant.Secondary).Background(Look.Panel).OnClick(_ => state.Phase = Phase.Paused));

    private static Element Pill(TextElement text) =>
        Box.New().Padding(new Thickness(8, 14)).CornerRadius(18).Background(Look.Panel).Children(text.FontSize(18f).FontWeight(FontWeight.Bold));
}

public sealed class PauseMenu(GameState state, Settings settings, Action quit) : Component
{
    private static readonly float[] Scales = [0.75f, 1f, 1.5f];


    public override Element Build() =>
        Look.Menu("Paused", [
            Button.New("Go on").OnClick(_ => state.Phase = Phase.Playing),
            Field.New("Size of the menus",
                Dropdown.New(["Small", "Normal", "Large"], Array.IndexOf(Scales, settings.Scale())).Changed(i => settings.SetScale(Scales[i]))),
            ToggleSwitch.New(settings.OnCard(), "Draw on the graphics card").OnToggled(settings.SetOnCard),
            .. state.Best.Count > 0 ? [Look.Best(state.Best)] : Array.Empty<Element>(),
            Flex.Row(gap: 8).Children(
                Button.New("Start over", ButtonVariant.Secondary).OnClick(_ => state.PlayAgain()),
                Button.New("Quit", ButtonVariant.Danger).OnClick(_ => quit()))])
            // Escape, and B on a gamepad. With a dialog open, that has it first.
            .OnKeyDown(e =>
            {
                if (e.Key != KeyCode.Escape) return;
                e.Handled = true;
                state.Phase = Phase.Playing;
            });
}

public sealed class Finish(GameState state) : Component
{
    private string _name = "";
    private readonly Signal<bool> _kept = new(false);
    private readonly Ref<ButtonElement> _again = new();

    public override Element Build()
    {
        string title = $"Every coin in {GameState.Clock(state.Tenths)}";
        if (_kept.Value)
            return Look.Menu(title, Look.Best(state.Best),
                Button.New("Play again").WithRef(_again).OnClick(_ => state.PlayAgain()));

        return Look.Menu(title,
            Field.New("Your name", TextInput.New(_name).OnTextChanged(t => _name = t).OnKeyDown(e => { if (e.Key == KeyCode.Enter) Keep(); })),
            Flex.Row(gap: 8).Children(
                Button.New("Keep the time").OnClick(_ => Keep()),
                Button.New("Play again", ButtonVariant.Secondary).OnClick(_ => state.PlayAgain())));
    }

    // What had the focus is gone with the name. On the only button left, the player goes on with one press.
    protected override void OnAfterBuild()
    {
        if (_kept.Value) _again.Current?.Focus();
    }

    private void Keep()
    {
        state.Keep(_name);
        _kept.Value = true;
    }
}
