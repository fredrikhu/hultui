# HultUI in a Godot game

`HultUI.Godot` shows a HultUI element tree as a Godot control: menus, a HUD, an inventory, an editor inside the game. Or on
a thing in the 3D world: a screen on a wall, a keypad. Godot keeps its window, its loop and its input. Where HultUI draws
nothing, the game shows and takes the clicks.

**It is a preview, and not tested on AMD graphics cards.** Its drawing on the card is tested on NVIDIA and on Intel's built-in
graphics. If a player's card shows something wrong, `HultUIApplicationHost.UseGraphicsCard = false` draws in memory instead
([Speed](#speed)). It is on nuget.org from 0.1.0-preview.3 on.

| Needs | |
|---|---|
| Godot | 4.8 or later, the .NET edition |
| .NET | The .NET 11 SDK, and `net11.0` as the game's target |
| Players' systems | Windows and Linux, x64. Not macOS, phones or the web |

## Set it up

In the game's `.csproj`, set the target framework and add the package:

```xml
<PropertyGroup>
  <TargetFramework>net11.0</TargetFramework>
  <ImplicitUsings>enable</ImplicitUsings>
  <Nullable>enable</Nullable>
</PropertyGroup>

<ItemGroup>
  <PackageReference Include="HultUI.Godot" Version="0.1.0-preview.*" />
</ItemGroup>
```

Write `net11.0` out. Godot's editor changes a target it cannot read, such as `$(MyTarget)`, to `net10.0`, and restoring then
fails with NU1202.

The package brings the rest of HultUI, with the `[Reactive]` generator and the analyzers.

## A first menu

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

1. Add a `CanvasLayer` to the scene, and a `Control` in it with the anchors preset **Full Rect**.
2. Attach the script to the control, and press Play.

`RootFactory` is called once, when the control first enters the scene. The editor does not run it: there the control is an
empty rectangle.

**One control over the whole screen is better than many small ones.** A dropdown or a dialog cannot leave its control. An
empty root draws nothing, so the game shows and takes the clicks between the panels.

**Keep pages in files of their own, without `using Godot;`.** Both sides have a `Button`, a `Color`, a `Key` and a `Window`,
and the compiler cannot tell which is meant. Pages that do not know of Godot can also be tested without it
([below](#test-the-menus)). Do not end a namespace of your own in `.Godot`: it hides Godot's.

## Share state with the game

A class with `[Reactive]` properties is enough. A page that reads one while it builds is built again when it changes:

```csharp
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;

public sealed partial class GameState
{
    [Reactive] public partial int Coins { get; set; }
}

public sealed class Hud(GameState state) : Component
{
    public override Element Build() => Text.New($"{state.Coins} coins");
}
```

The control shows it with `RootFactory = () => new Hud(state).Mount();`, and the game writes `state.Coins++`. More in
[REACTIVITY.md](REACTIVITY.md).

- **Write what the player sees, not what the game counts.** A clock written as tenths of a second builds its page ten times a
  second. As a `double` it would do so in every frame.
- **Godot's main thread is HultUI's UI thread.** Code after an `await` in a handler is back on it. From another thread, go
  through `HultUIApplicationHost.Application!.InvokeOnMainThread(...)`.

## Input

| What the player does | Who gets it |
|---|---|
| Clicks or touches | HultUI, where it has a control, a background or a picture. The game elsewhere: in `_UnhandledInput`, or the Godot control behind |
| Uses a pen | The same as the mouse: HultUI is not told how hard it presses ([PEN.md](PEN.md)) |
| Presses a key | HultUI, while its control has Godot's focus. A key it has no use for goes on to `_UnhandledInput` |
| Uses the gamepad | The same as a key |

So one `_UnhandledInput` can open the pause menu with Escape, and it does not hear the Escape that closed a HultUI dialog.

**A game that polls sees every key,** before any control does. Ask whether the player is typing, or the player walks while
writing a W:

```csharp
if (!HultUIApplicationHost.IsTyping && Input.IsActionPressed("walk")) Walk();
```

**A paused game:** set the control's `ProcessMode` to `Always`, or its menu gets no input either. Its animations run on real
time, so `Engine.TimeScale = 0` does not stop them.

### Focus and the gamepad

The game says where the player begins. Call `GrabFocus()` when you show a menu, and `ReleaseFocus()` when it goes, as with a
menu of Godot's own.

- **The gamepad goes by the project's `ui_` actions,** as Godot's controls do. The D-pad and the left stick move the focus.
- **A presses and B goes back.** They do so while the project has no gamepad button for `ui_accept` and `ui_cancel`, which a new
  project has not. Give those actions buttons if the game also has menus of Godot's own, which do not know A and B.
- **Tab and the arrows cross between Godot's controls and HultUI's.** Godot looks for the next control beside the whole HultUI
  control. One that fills the screen has none there, unless you set `FocusNeighborRight` and its like.
- **A keyboard's arrows do not move the focus inside HultUI.** Tab does.
- **`Window.ArrowKeysMoveFocus` is the control's to set.** It overwrites a value of yours.

More about focus inside HultUI is in [FOCUS.md](FOCUS.md).

## Look and size

- **Theme:** `HultUIApplicationHost.Theme`, `Theme.Dark` unless set, for every control. Its background shows only with
  `TransparentBackground = false`, which also makes the control take every click.
- **Size:** HultUI's units are the control's, after the project's stretch settings. Text is as sharp as Godot's own at any
  stretch. `UserScale` (0.5 to 3) is for a setting that lets the player enlarge the menus.
- **Fading:** `Modulate` and `SelfModulate` work as on any control.
- **A font of the game's own:** set its import in Godot to **Keep File (exported as is)**, and register it before the first page
  is built. Inside `RootFactory` is early enough:

  ```csharp
  var font = Godot.FileAccess.GetFileAsBytes("res://fonts/Title.ttf");
  HultUIApplicationHost.Application!.RegisterFont(new MemoryStream(font));
  ```

- **HDR 2D:** with `rendering/viewport/hdr_2d` on, see-through panels look more see-through in Forward+ and Mobile, as Godot's
  own controls do. Solid ones and their text do not change.

## Panels in the 3D world

`HultUIPanel3D` shows a tree on a surface in the world:

```csharp
using HultUI.Core.Builders;
using HultUI.Godot;

public partial class DoorPanel : HultUIPanel3D
{
    public event Action? Opened;

    public DoorPanel()
    {
        LayoutSize = new Godot.Vector2(480, 320);
        TransparentBackground = false;
        RootFactory = () =>
            Flex.Column(gap: 16).Padding(32).Children(
                Text.New("Airlock 3").FontSize(32f),
                Button.New("Open the door").OnClick(_ => Opened?.Invoke()));
    }
}
```

1. Add a `MeshInstance3D` to the scene, and give it a `QuadMesh` of 0.6 by 0.4 m: the proportions of `LayoutSize`.
2. Attach the script to it, and press Play.

- **The mesh is yours.** The picture follows its texture coordinates, so a curved screen works as well. Without a mesh the panel
  makes a flat one, 1 m wide, that faces the node's +Z.
- **It shines by itself, as a screen does.** No light or shadow falls on it. Fog and the environment's tone mapping change its
  colours, as they do all others.
- **Use `TransparentBackground = false` for a screen.** Godot then draws it as a solid thing. Glass and smoke near a see-through
  one can come in the wrong order, as with all that is see-through in Godot.
- **The keyboard and the gamepad work the panel with the focus:** after a click in it, or `GrabFocus()`. A click beside it gives
  them back to the game. Tab and the arrows do not leave it, and none comes to it from a menu.

### Who gets the mouse

The mouse and a finger work a panel as they do a control, through the current camera of its viewport.

- **What is on the screen comes first,** then the nearest panel. From behind, a panel takes nothing.
- **A crosshair works.** With the mouse caught (`Input.MouseMode = Captured`) the pointer is in the middle of the screen. Motion
  still reaches `_UnhandledInput`, so the player looks around, and drags a slider by it.
- **A wall is in the way if it has a physics body** in one of the layers of `CollisionMask`, the first unless set. In a project
  that runs 3D physics on a separate thread no wall is.
- **`Reach`** is how far from the camera it works, in metres. There is no limit unless set.

A game with a pointer of its own, such as a laser from the player's hand, gives the panel the point in each frame:

```csharp
panel.Reach = 0;   // not for the mouse

var at = panel.PointOn(hand.GlobalPosition, -hand.GlobalBasis.Z);
bool isUi = panel.Point(at, pressed: trigger > 0.5f);
```

`Point` says whether HultUI has something there. What is between the hand and the panel is the game's to find out: give `null`
then.

### Many panels

- **A panel is drawn when it changes and a camera sees it.** One change costs what it does in a control.
- **Panels that stand still cost little:** ten of them about 0.1 ms a frame, fifty 0.3 to 0.8 ms, at 1080p on the computer
  below.
- **`PixelsPerUnit` is how sharp it is,** 2 unless set. 800 by 450 units take 15 MB of the card's memory then with Direct3D 12,
  and 22 with Vulkan. At 1 it is a third of that, and also less work for the card from far away: enough for all that nobody
  reads from close up.

## Screen readers

Narrator, NVDA and Orca read HultUI's controls in a game as they read Godot's own: what has the focus, its state and what is
wrong with it, text by character and line, lists with an item's place, and what the app announces. The game does nothing for
it. What makes a page good for a reader is in [ACCESSIBILITY.md](ACCESSIBILITY.md).

- **The game must give the menu the focus** when it shows one, with `GrabFocus()`. A reader reads what has the focus, and Godot
  leaves Tab alone until something has it.
- **NVDA may say only the window's name** when the game takes long to start. It has then given up on the window, Godot's own
  controls too, until the player goes to another window and back
  ([godotengine/godot#125827](https://github.com/godotengine/godot/issues/125827)).
- **Godot tells readers only when it finds one running.** Start the game with `--accessibility always` for other tools, such as
  Accessibility Insights and UI tests.
- **Without a reader it costs nothing.** With one, a changed frame takes up to half a millisecond more.

Godot has no word for some things, and there a game says less than a HultUI app does:

| In a game | What a reader says |
|---|---|
| A table | A list. Each row is read whole, without the names of its columns |
| A dropdown | A button, with its value and whether it is open. Narrator says "combo box". Orca reads the value in the name: "Size: Medium" |
| A heading | Its text. Narrator adds "heading level 2" |
| A password field | A text field. The characters stay hidden from the reader |
| A field with an error | The error's text, without the word "invalid" |

## Speed

A menu that stands still costs nothing. One that changes is drawn once for that frame:

| The game draws with | HultUI is drawn | A changed frame at 1080p | At 4K |
|---|---|---|---|
| Direct3D 12 (Windows, the default for new projects) or Vulkan | On the graphics card | 0.2 to 0.3 ms | 0.2 to 0.3 ms |
| OpenGL (Compatibility) | On the graphics card | 0.3 to 0.5 ms | 0.3 to 0.5 ms |
| Any of them, where HultUI cannot use the card | In memory, and sent to the card | about 2 ms | 6 to 11 ms |

Measured on Windows with an i7-14700K and an RTX 4080. A slower processor needs longer for the last row.

**On graphics built into the processor it takes longer, but far less than in memory.** Measured on Intel's UHD Graphics 770
with Direct3D 12, for the whole frame, so with the card's own time:

| | A changed frame at 1080p | At 4K |
|---|---|---|
| On the graphics card | 0.7 to 0.9 ms | 3 to 4 ms |
| In memory | 2 to 3.5 ms | 7 to 15 ms |

- **On the card it begins a little after the first control,** when the shaders are made: about a second with OpenGL, and some
  seconds with the others. Until then it is drawn in memory, and it looks the same.
- **`HultUIApplicationHost.UseGraphicsCard = false`** keeps it in memory. Offer it as a setting, for a player whose card shows
  something wrong. No AMD card has been tested.
- **Leave Godot's rendering on the main thread,** as projects have it. With a thread of its own HultUI is drawn in memory,
  except with OpenGL.
- **With Vulkan, some cards draw it in memory too:** those with a single queue, Intel's UHD Graphics 770 for instance. Godot's
  loading threads use that queue as well, and HultUI cannot take turns with them.
- **With OpenGL, it is drawn in memory through ANGLE,** which Godot takes on Windows for cards with poor OpenGL drivers.
- **A full screen of HultUI takes 71 MB of the card's memory at 4K** with Direct3D 12, 106 with Vulkan and 35 with OpenGL.

## Export

Godot exports the game as usual. HultUI and its libraries add 25 MB on Windows and 27 MB on Linux.

- **Skia's debug symbols, 125 MB on Windows, are left out.** For a crash inside Skia, put
  `<HultUIKeepNativeSymbols>true</HultUIKeepNativeSymbols>` in the game's project.
- **Look for `ERROR` in what an export prints.** Godot exits with 0 also when the C# build failed.
- **On Linux, line breaking uses the system's ICU library.** Steam's runtimes have it. Without it Chinese and Japanese lines can
  start with a full stop, and right-to-left text is ordered by a simpler rule.

## Test the menus

Pages that do not know of Godot run in a [headless test](HEADLESS.md), without a game or a display:

```csharp
using var session = HeadlessSession.Create(1280, 720);
var state = new GameState { Coins = 3 };
session.Window.SetRoot(new Hud(state).Mount());
session.PumpFrame();

Assert.NotNull(session.Window.FindByText("3 coins"));
```

## What does not work yet

- The on-screen keyboard, files dropped on the window, and mouse pointers of the app's own.
- The system's settings for reduced motion, contrast and text size: HultUI does not hear of them in a game.
- Panels in the 3D world have not been tried in virtual reality. On a split screen a panel answers the pointer in its own
  viewport only.
- A tray icon, a custom title bar and the inspector window (F12): the window is the game's.
- Video (`HultUI.Media`) and web pages (`HultUI.WebView`) in a game have not been tried.
- With OpenGL ES, a `Canvas`'s drawing cannot read one of Godot's pictures back (`GetImage`). Read it before, in `_Process` for
  instance. Loading a picture there works.

## When something is wrong

| What you see | Why |
|---|---|
| NU1202, or NU1201 with a project reference | The game does not target `net11.0` |
| CS9248, CS0751 or CS0102 at a `[Reactive]` property | Its class or the property itself is not `partial` |
| A paused menu does not answer | Its `ProcessMode` is not `Always` |
| Clicks do not reach the game | An element over it has a background. Take it off, or set `IsHitTestVisible = false` |
| A dropdown is cut off | The control is too small for it. Use one over the whole screen |
| A panel in the world is of one colour, and does not answer | Its mesh has no texture coordinates |
| A panel in the world shows, and does not answer | A physics body is before it, the player's own for instance: see `CollisionMask`. Or it is out of `Reach` |
| A panel in the world cannot be seen | It faces away: a `QuadMesh` faces the node's +Z |
| NVDA says the window's name and no more | The game started slowly. Go to another window and back |
| A tool that reads the controls finds an empty window | Godot found no screen reader. Start the game with `--accessibility always` |
| Tab does not leave for a Godot control | The two are in different trees of controls. Give them one parent `Control` |
| The game walks while the player types | It polls the keys. Ask `HultUIApplicationHost.IsTyping` |

The plan behind it, with the measurements, is `docs/plans/26-game-engines.md`.
