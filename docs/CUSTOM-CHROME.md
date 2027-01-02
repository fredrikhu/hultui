# Custom Window Chrome

HultUI can create **borderless windows** where your application provides its own title bar, window controls, and drag/resize behavior. The OS title bar is removed entirely and you build the chrome with regular HultUI elements.

---

## Quick Example

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

using var app = new Application("My App", 800, 600, WindowStyle.Borderless);
app.Theme = Theme.Dark;
var window = app.PrimaryWindow;

app.SetRoot(Flex.Column().Children(
    // Custom title bar -- draggable
    Flex.Row(gap: 8).WindowDrag()
        .AlignItems(AlignItems.Center)
        .Height(Dimension.Px(40))
        .Padding(new Thickness(4, 12, 4, 12))
        .Background(new Color(24, 24, 36))
        .Children(
            Text.New("My App").FlexGrow(1),
            CloseButton(window)
        ),
    // App content
    ScrollView.New().FlexGrow(1).Children(
        Text.New("Hello from a borderless window!").Padding(24)
    )
));

app.Run();

static Element CloseButton(Window window) =>
    Box.New().Padding(new Thickness(4, 12, 4, 12))
        .CornerRadius(4f).AccessibleName("Close")
        .Pressable(() => window.RequestClose())
        .Children(Text.New("\u00D7").FontSize(14f));
```

---

## Creating a Borderless Window

Pass `WindowStyle.Borderless` when creating the application or a new window:

```csharp
// Primary window
using var app = new Application("Title", 800, 600, WindowStyle.Borderless);

// Additional windows
var settings = app.CreateWindow("Settings", 400, 300, WindowStyle.Borderless);
```

The window opens with no OS title bar or borders. You are responsible for providing window drag, resize, and close functionality.

---

## Window Drag Regions

Mark any element as a title bar drag region with `.WindowDrag()`:

```csharp
var titleBar = Flex.Row().WindowDrag()
    .Height(Dimension.Px(40))
    .Background(new Color(24, 24, 36))
    .Children(Text.New("My App"));
```

When the user clicks and drags on this element (or any child without event handlers), the OS moves the window. The `.WindowDrag()` marker applies to the element and all its descendants, so you can build a full title bar layout and it all becomes draggable.

### Buttons Inside the Drag Region

Interactive elements (those with event handlers, as `Pressable` or `OnClick` give them) inside a drag region remain clickable. The framework detects that the clicked element or a closer ancestor has event handlers and lets the click through to your handler instead of starting a window drag.

```csharp
Flex.Row().WindowDrag().Children(
    Text.New("My App").FlexGrow(1),
    // These buttons work normally despite being inside a drag region:
    Box.New().AccessibleName("Minimize").Pressable(() => window.Minimize()).Children(Text.New("\u2212")),
    Box.New().AccessibleName("Maximize").Pressable(() => window.ToggleMaximize()).Children(Text.New("\u25FB")),
    Box.New().AccessibleName("Close").Pressable(() => window.RequestClose()).Children(Text.New("\u00D7"))
)
```

The close button calls `RequestClose()`, not `Close()`: it raises `Window.CloseRequested`
first, as Alt+F4, the task bar's close and the window menu's do, so an app that asks
"Close? There is unsaved work" asks it on every way out. A handler calls `request.Cancel()`
to keep the window open, and `window.Close()` once the user has answered. A quit does not ask it:
every window closes, and `Closed` is raised. Windows shutting down asks the application instead
([MULTI-WINDOW.md](MULTI-WINDOW.md#when-windows-signs-out-or-shuts-down)).

---

## Edge Resize

Borderless windows automatically support edge and corner resizing. An invisible border (default 6 density-independent units) around the window edges lets the user grab and resize. This works without any element setup.

Adjust the border thickness:

```csharp
window.ResizeBorderWidth = 8;  // default is 6
```

### Which edges resize

By default a window resizes from **all four edges**. Control this per window with `ResizableEdges` -- for example, drop the top edge when a custom title bar sits flush against it:

```csharp
using HultUI.Core.Styling;

window.ResizableEdges = ResizeEdges.SidesAndBottom;           // no top-edge resize
window.ResizableEdges = ResizeEdges.Left | ResizeEdges.Right; // sides only
window.ResizableEdges = ResizeEdges.None;                     // fixed size
```

A corner is grabbable only when **both** of its adjacent edges are enabled (so `ResizeEdges.SidesAndBottom` gives the two bottom corners but not the top ones). Corners use a deeper grab zone than the flat edges, since they are the most common and hardest-to-hit resize target.

Resize handles are disabled while the window is maximized.

### Native frame on Windows

On Windows a borderless window keeps a real native frame with the title bar hidden, so it gets the **DWM drop shadow, the Windows 11 rounded corners and accent border, Aero Snap, and snap layouts** for free, and resizing/moving is handled natively by the OS. Because the native side and bottom resize borders sit a few pixels *outside* the visible content (as with any native window), you can grab a resize just past the window edge rather than having to land exactly on it. On other platforms the same behavior is provided through SDL's hit-testing. The public API is identical either way.

### Border colour

Windows 11 draws a thin border around a window, in the accent colour or a grey. An app whose title bar has its own colour can match it:

```csharp
window.FrameBorderColor = new Color(52, 73, 94);   // null, the default, for the system's
```

It is `DWMWA_BORDER_COLOR`, and only Windows 11 draws it; elsewhere setting it does nothing. Full screen takes the border away, as below, and gives this colour back on the way out. It works on a window with the system's frame too.

---

## Window Management

The `Window` class exposes methods for the standard window actions:

```csharp
window.Minimize();         // minimize to taskbar
window.Maximize();         // maximize to fill screen
window.Restore();          // restore from maximized/minimized
window.ToggleMaximize();   // maximize if normal, restore if maximized
window.RequestClose();     // close as the title bar's close does: asks CloseRequested first
window.Close();            // close at once, asking nothing

bool max = window.IsMaximized;  // query current state
```

Use these to wire up your custom window control buttons.

### Full screen is not a bigger maximize

```csharp
window.SetFullscreen(true);     // covers the display, no chrome, no mode change
window.ToggleFullscreen();
bool fs = window.IsFullscreen;  // distinct from IsMaximized, which stays false
```

`Maximize` fills the *work area*: the task bar stays, and so does the window's frame —
which for a custom-chrome app means your own title bar is still across the top. Full
screen is the borderless kind games use: the window takes the whole display and the
display mode is untouched, so there is no black flash going in and alt-tab is instant.

Two things are the app's job, because the framework cannot know them:

- **Stop drawing your chrome.** Build the title bar only `if (!window.IsFullscreen)`, or a
  strip of app furniture sits over the content.
- **Offer a way out.** The window has no close button while it is fullscreen; wire Escape,
  or the same key that entered it, to `SetFullscreen(false)`.

Resize edges are dropped while fullscreen and restored on the way out, so the screen
border does not hand back a resize cursor.

**How it is done, and why it matters.** On Windows this is the custom frame moving an
ordinary window over the monitor — not SDL's fullscreen, which swaps the window to a popup
sized exactly to the display. That exact match is what Windows and the display driver read
as a request for the screen itself, and alt-tabbing out of one blanks the display for a
moment while the compositor takes it back. Staying an ordinary composited window one pixel
proud of the monitor on each edge keeps switching instant; the task bar still steps aside,
because the shell hides it for any foreground window that covers the display. Elsewhere
(X11, Wayland, macOS) the compositor handles it and `SDL_SetWindowFullscreen` is used.

Staying an ordinary window means keeping the two pieces of Windows 11 chrome that come
with one, so both are turned off for the duration: `DWMWA_WINDOW_CORNER_PREFERENCE` to
`DWMWCP_DONOTROUND`, or the desktop shows through all four corners of the picture, and
`DWMWA_BORDER_COLOR` to `DWMWA_COLOR_NONE`, or a hairline runs down its edges. The frame
extension (`DwmExtendFrameIntoClientArea`) goes to zero too — it exists to give a windowed
custom-chrome window its shadow and a caption band for Snap Layouts, and neither belongs
over a full-screen picture. All three are restored on the way out.

---

## Window Style Query

Check the window's style at runtime:

```csharp
if (window.Style == WindowStyle.Borderless)
{
    // show custom title bar
}
```

---

## Key Imports

| Namespace | What it provides |
|-----------|-----------------|
| `HultUI.Core.Styling` | `WindowStyle`, `ResizeEdges` enums |
| `HultUI.Core.Builders` | `.WindowDrag()` fluent builder |
| `HultUI` | `Window.Minimize()`, `Maximize()`, `Restore()`, `Close()`, etc. |
