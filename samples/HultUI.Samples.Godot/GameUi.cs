using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Godot;

namespace CoinField;

/// <summary>The control in the scene, over the whole screen, that shows the menus of <see cref="Pages"/>. In the scene its
/// process mode is "Always": Godot gives a paused control no input.</summary>
public partial class GameUi : HultUIControl
{
    private GameState _state = null!;
    private Phase _shown = Phase.Playing;

    public void Show(GameState state)
    {
        _state = state;
        var settings = new Settings(
            () => UserScale, scale => UserScale = scale,
            () => HultUIApplicationHost.UseGraphicsCard, on => HultUIApplicationHost.UseGraphicsCard = on);
        RootFactory = () => new Pages(state, settings, Quit).Mount();
    }

    private async void Quit()
    {
        if (await Dialog.Confirm(Window!, "Quit the game?", "This round is lost.", "Quit", "Stay", destructive: true))
            GetTree().Quit();
    }

    // The game says where the player begins, as with a menu of Godot's own: with the focus in the menu, Tab and a gamepad go
    // on from its first button.
    public override void _Process(double delta)
    {
        if (_state.Phase == _shown) return;
        _shown = _state.Phase;
        if (_shown == Phase.Playing) ReleaseFocus();
        else GrabFocus();
    }
}
