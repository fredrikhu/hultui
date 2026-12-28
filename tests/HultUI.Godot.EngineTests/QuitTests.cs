using Godot;
using HultUI.Core.Builders;

namespace HultUI.Godot.EngineTests;

/// <summary>How the game ends. The last thing its run does (run.py runs each class by itself).</summary>
public partial class QuitTests : Stage
{
    [EngineTest]
    public async Task Quit_in_HultUI_ends_the_game()
    {
        int closed = 0;
        var ui = await Show(() => Box.New());
        ui.Window!.Closed += () => closed++;
        Runner.QuitExpected = true;
        HultUIApplicationHost.Application!.Quit();
        Equal(1, closed);
        await Frames(100);
        throw new CheckFailed("the game goes on");
    }
}
