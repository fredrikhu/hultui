using Godot;

namespace CoinField;

/// <summary>The game itself: a ball to steer, and coins to fetch. Nothing of HultUI's.</summary>
public partial class Arena : Node3D
{
    private const float Speed = 9, Radius = 0.6f;
    private static readonly Vector2 Half = new(11.4f, 7.4f);

    private readonly List<Node3D> _coins = [];
    private Node3D _ball = null!;
    private Vector3 _speed;
    private double _time;
    private int _round = -1;

    public GameState State { get; set; } = null!;

    public override void _Ready() => _ball = GetNode<Node3D>("Ball");

    public override void _Process(double delta)
    {
        if (_round != State.Round) Begin();

        var push = Input.GetVector("move_left", "move_right", "move_up", "move_down");
        _speed = _speed.Lerp(new Vector3(push.X, 0, push.Y) * Speed, 1 - Mathf.Exp(-6 * (float)delta));
        var from = _ball.Position;
        var to = from + _speed * (float)delta;
        _ball.Position = to = new Vector3(Mathf.Clamp(to.X, -Half.X, Half.X), from.Y, Mathf.Clamp(to.Z, -Half.Y, Half.Y));
        var moved = to - from;
        if (moved.Length() > 0.0001f)
            _ball.GlobalRotate(Vector3.Up.Cross(moved).Normalized(), moved.Length() / Radius);

        foreach (var coin in _coins)
        {
            if (!coin.Visible) continue;
            coin.RotateY((float)delta * 2.5f);
            if (new Vector2(coin.Position.X - to.X, coin.Position.Z - to.Z).Length() > Radius + 0.45f) continue;
            coin.Visible = false;
            State.Coins++;
        }

        _time += delta;
        State.Tenths = (int)(_time * 10);
        if (State.Coins == GameState.AllCoins) State.Phase = Phase.Finished;
    }

    private void Begin()
    {
        _round = State.Round;
        _time = 0;
        _speed = Vector3.Zero;
        _ball.Position = new Vector3(0, Radius, 0);
        var scene = GetNode<Node3D>("Coin");
        for (int i = 0; i < GameState.AllCoins; i++)
        {
            if (_coins.Count <= i)
            {
                _coins.Add((Node3D)scene.Duplicate());
                AddChild(_coins[i]);
            }
            // Around the middle, one in each twelfth of the way round, so that no two are in one place.
            float angle = (i + GD.Randf() * 0.6f) * Mathf.Tau / GameState.AllCoins, far = 0.45f + GD.Randf() * 0.5f;
            _coins[i].Position = new Vector3(Mathf.Cos(angle) * Half.X * far, 0.75f, Mathf.Sin(angle) * Half.Y * far);
            _coins[i].Visible = true;
        }
    }
}
