# HultUI.Godot

Menus, a HUD or an editor for a [Godot](https://godotengine.org) game, written as [HultUI](https://github.com/fredrikhu/hultui)
elements in C#. The element tree is a Godot control. Where it draws nothing, the game shows and takes the clicks.

```csharp
using HultUI.Core.Builders;
using HultUI.Godot;

public partial class PauseMenu : HultUIControl
{
    public PauseMenu()
    {
        ProcessMode = ProcessModeEnum.Always;   // Godot gives a paused control no input
        RootFactory = () =>
            Flex.Column(gap: 12).Padding(24).Children(
                Text.New("Paused").FontSize(24f),
                Button.New("Go on").OnClick(_ => GetTree().Paused = false),
                Button.New("Quit").OnClick(_ => GetTree().Quit()));
    }
}
```

Attach it to a `Control` that fills a `CanvasLayer`, and press Play.

`HultUIPanel3D` does the same on a mesh in the 3D world: a screen on a wall, or a keypad. The mouse, a finger, a crosshair, the
keyboard and the gamepad work it.

**It needs** Godot 4.8 or later in the .NET edition, the .NET 11 SDK, and `<TargetFramework>net11.0</TargetFramework>` in the
game's project. Games run on Windows and Linux, x64.

**Screen readers** (Narrator, NVDA and Orca) read the controls through Godot's own support for them.

**Not tested on AMD graphics cards.** Its drawing on the card is tested on NVIDIA and on Intel's built-in graphics. Give players
a setting for `HultUIApplicationHost.UseGraphicsCard`: false draws in memory instead, for a card that shows something wrong.

**Not there yet:** an on-screen keyboard.

The guide has the rest, from gamepads and pausing to speed and exporting:
[docs/GODOT.md](https://github.com/fredrikhu/hultui/blob/main/docs/GODOT.md). A small game that uses it is
[samples/HultUI.Samples.Godot](https://github.com/fredrikhu/hultui/tree/main/samples/HultUI.Samples.Godot).

License: [MPL-2.0](https://github.com/fredrikhu/hultui/blob/main/LICENSE).
