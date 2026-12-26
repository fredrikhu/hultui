using HultUI.Core.Reactivity;

namespace CoinField;

public enum Phase { Playing, Paused, Finished }

/// <summary>The time a round took, and whose it was.</summary>
public sealed record BestTime(string Name, int Tenths);

/// <summary>
/// What the game and its menus share. The game writes it, and a menu that reads a <c>[Reactive]</c> property while it
/// builds is built again when that changes; a menu writes it, and the game reads it in its next frame. Neither knows the
/// other.
/// </summary>
public sealed partial class GameState
{
    public const int AllCoins = 12;

    public GameState() => Best = [];

    [Reactive] public partial Phase Phase { get; set; }
    [Reactive] public partial int Coins { get; set; }

    /// <summary>The round's time in tenths of a second, as the player sees it. The game writes it in every frame, and only a
    /// new value builds anything.</summary>
    [Reactive] public partial int Tenths { get; set; }

    [Reactive] public partial IReadOnlyList<BestTime> Best { get; set; }

    /// <summary>Goes up when a round begins, for the game to lay out its coins.</summary>
    public int Round { get; private set; }

    public void PlayAgain()
    {
        Coins = Tenths = 0;
        Phase = Phase.Playing;
        Round++;
    }

    public void Keep(string name)
    {
        var mine = new BestTime(name.Trim() is { Length: > 0 } given ? given : "Nobody", Tenths);
        Best = [.. Best.Append(mine).OrderBy(b => b.Tenths).Take(5)];
    }

    public static string Clock(int tenths) => $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
}
