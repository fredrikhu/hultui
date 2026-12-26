using Godot;

namespace CoinField;

/// <summary>The game's root. It runs also while the game is paused; the arena below it does not.</summary>
public partial class Main : Node3D
{
    private readonly GameState _state = new();

    public override void _Ready()
    {
        GetNode<Arena>("Arena").State = _state;
        GetNode<GameUi>("Layer/Ui").Show(_state);
    }

    // What the menus had no use for. Escape in an open menu is not among it: the menu closes with it.
    public override void _UnhandledInput(InputEvent @event)
    {
        if (!@event.IsActionPressed("pause")) return;
        if (_state.Phase == Phase.Playing) _state.Phase = Phase.Paused;
        else if (_state.Phase == Phase.Paused) _state.Phase = Phase.Playing;
    }

    public override void _Process(double delta) => GetTree().Paused = _state.Phase != Phase.Playing;
}
