# Coin Field

A small Godot game whose menus are HultUI: roll the ball over twelve coins as fast as you can.

![The game, with its coins and clock in the corner](screenshots/play.png)

![The pause menu over the game](screenshots/pause-best.png)

## Play it

1. Open this folder in Godot 4.8 or later, the .NET edition. It needs the .NET 11 SDK.
2. Press Play. The first build takes a minute: it builds HultUI from this repository.

| | Keyboard | Gamepad |
|---|---|---|
| Roll | The arrows, or W, A, S and D | Left stick |
| Pause, and go on | Escape | Start |
| Move in a menu | Tab | Left stick, or the D-pad |
| Press, and go back | Enter, and Escape | A, and B |

## What to look at

| File | What it shows |
|---|---|
| `GameUi.cs` | The HultUI control: which page shows, the focus when a menu comes and goes, the player's settings |
| `Pages.cs` | The pages themselves. They do not know of Godot |
| `GameState.cs` | What the game and the pages share, with `[Reactive]` properties |
| `Main.cs`, `Arena.cs` | The game. It writes the state, pauses, and does not steer while the player types a name |

The guide is [docs/GODOT.md](../../docs/GODOT.md).

`scripts/godot/play_sample.gd` plays it through Godot's own input, and CI does so for every pull request.
