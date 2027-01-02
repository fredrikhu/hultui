# Getting Started with HultUI

Build your first HultUI desktop application from scratch.

## Prerequisites

- [.NET 11.0 SDK](https://dotnet.microsoft.com/download) or later
- A GPU with OpenGL 3.3+ support
- Windows or Linux (X11 or Wayland). An Android app is another kind of project: [Android](ANDROID.md).
  macOS is untested and not supported

## Create a New Project

Install HultUI's project templates once, and make an app from one:

```bash
dotnet new install HultUI.Templates
dotnet new hultui -n MyApp
cd MyApp
dotnet run
```

A window opens with a button that counts its clicks. Visual Studio and Rider list the template too, as "HultUI App".

| File | What is in it |
|------|---------------|
| `MyApp.csproj` | The `HultUI` package, which brings the `[Reactive]` source generator and the analyzers with it |
| `Program.cs` | The window, in light or dark as the desktop is set |
| `MainView.cs` | What the window shows: a [component](REACTIVITY.md) |

- **`--aot`** makes an app that publishes as one native executable, with no .NET to install beside it: [NativeAOT](NATIVE-AOT.md).
- **On Windows the app has no console**, so what it writes with `Console.WriteLine` is not seen. To see it, change `WinExe` to
  `Exe` in `MyApp.csproj`.

### Tests for it

The other template makes tests that click and type in the app with no window or display, in a folder beside the app's:

```bash
cd ..
dotnet new hultui-test -n MyApp.Tests
dotnet test MyApp.Tests
```

The app to test is the name without `.Tests`, or what `--app` says. [Headless testing](HEADLESS.md) tells what a test can do.

### Without the templates

Add the package to a console app:

```bash
dotnet new console -n MyApp
cd MyApp
dotnet add package HultUI
```

To build against HultUI's source instead, reference the projects. The generator is then a reference of its own:

```xml
<ItemGroup>
  <ProjectReference Include="..\hultui\src\HultUI\HultUI.csproj" />
  <ProjectReference Include="..\hultui\src\HultUI.SourceGenerators\HultUI.SourceGenerators.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false" />
</ItemGroup>
```

What a new version of HultUI may change in your app is in [Versions and stability](STABILITY.md).

## Minimal App

The rest of this guide starts from less. Replace `Program.cs` with:

```csharp
using HultUI;
using HultUI.Core.Builders;

var root = Text.New("Hello, HultUI!");

using var app = new Application("My App", 800, 600);
app.SetRoot(root);
app.Run();
```

Run it:

```bash
dotnet run
```

A window opens with the text "Hello, HultUI!" rendered on screen. That is the entire program -- three lines of setup.

## Understanding the Tree

Everything in HultUI is an **Element**. Elements form a tree. You pass the root of that tree to the `Application`, which renders it into a window.

```
Application
  └── root Element
        ├── child Element
        │     └── ...
        └── child Element
```

There is no XAML, no markup language. You build the tree directly in C# using the builder API:

- `Box.New()` -- a container (like `<div>`)
- `Text.New("...")` -- text content (like a text node)
- `Flex.Row()` / `Flex.Column()` -- a container with flex direction pre-set

Every builder returns an element. Fluent methods chain off of it to set properties. `.Children(...)` attaches child elements.

## Adding Layout

HultUI uses CSS Flexbox semantics. `Flex.Row()` lays out children horizontally. `Flex.Column()` lays them out vertically. The `gap` parameter adds spacing between children.

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;

var root = Flex.Column(gap: 16).Padding(24).Children(
    Text.New("Header").FontSize(24f),

    Flex.Row(gap: 12).Children(
        Box.New().Width(100).Height(100).Background(Color.FromHex("#4F46E5")),
        Box.New().Width(100).Height(100).Background(Color.FromHex("#7C3AED")),
        Box.New().Width(100).Height(100).Background(Color.FromHex("#06B6D4"))
    ),

    Box.New().FlexGrow(1).Background(Color.FromHex("#F1F5F9"))
);

using var app = new Application("Layout Demo", 800, 600);
app.SetRoot(root);
app.Run();
```

Key layout concepts:

| Method | Effect |
|--------|--------|
| `Flex.Row(gap: 8)` | Horizontal container with 8px gap between children |
| `Flex.Column(gap: 16)` | Vertical container with 16px gap between children |
| `.Padding(24)` | 24px padding on all sides |
| `.Padding(new Thickness(top, right, bottom, left))` | Per-side padding |
| `.Width(100)` / `.Height(50)` | Fixed dimensions |
| `.FlexGrow(1)` | Expand to fill remaining space |
| `.AlignItems(AlignItems.Center)` | Center children on the cross axis |

`AlignItems` and other layout enums live in `HultUI.Core.Layout`.

## Styling

Style any element with fluent methods. No separate stylesheet, no cascade -- the style is right there on the element.

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

var root = Flex.Column(gap: 16).Padding(24).Children(
    Text.New("Bold Title")
        .FontSize(28f)
        .FontWeight(FontWeight.Bold)
        .TextColor(Color.FromHex("#1E293B")),

    Box.New()
        .Padding(16)
        .Background(Color.FromHex("#4F46E5"))
        .CornerRadius(8f)
        .TextColor(Color.White)
        .Cursor(CursorType.Pointer)
        .Children(Text.New("Styled Button"))
);

using var app = new Application("Styling Demo", 800, 600);
app.SetRoot(root);
app.Run();
```

Common style methods:

| Method | What it does |
|--------|--------------|
| `.FontSize(16f)` | Set font size in pixels |
| `.FontWeight(FontWeight.Bold)` | Set font weight |
| `.TextColor(Color.White)` | Set text color |
| `.Background(Color.FromHex("#hex"))` | Set background color |
| `.CornerRadius(8f)` | Round corners |
| `.Cursor(CursorType.Pointer)` | Change cursor on hover |

Text properties like `FontSize`, `FontWeight`, and `TextColor` are inherited by child elements, so setting them on a container applies to all text within it.

## Handling Events

Attach event handlers with `.Pressable()`, `.OnPointerEnter()`, and `.OnPointerLeave()`. `Pressable` makes a box a button:
a click, Enter or Space presses it, Tab reaches it, and a screen reader is told what it is. `Button.New("Save").OnClick(...)`
is a button with the theme's look.

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

var baseColor = Color.FromHex("#4F46E5");
var hoverColor = Color.FromHex("#3730A3");

var button = Box.New()
    .Padding(12)
    .Background(baseColor)
    .CornerRadius(8f)
    .TextColor(Color.White)
    .FontWeight(FontWeight.Bold)
    .Children(Text.New("Hover me"));

button.OnPointerEnter(_ => button.BackgroundColor = hoverColor);
button.OnPointerLeave(_ => button.BackgroundColor = baseColor);
button.Pressable(() => Console.WriteLine("Clicked!"));

var root = Flex.Column(gap: 16).Padding(24).Children(button);

using var app = new Application("Events Demo", 800, 600);
app.SetRoot(root);
app.Run();
```

When you mutate an element's property (like `BackgroundColor`), the framework automatically marks it dirty and re-renders only what changed.

A handler that throws ends the application, unless you listen to `app.UnhandledException` and go on: see
[When your code throws](ERRORS.md). To let one part fail while the rest goes on, wrap it in an
[`ErrorBoundary`](ERRORS.md#a-part-that-may-fail).

## Theme Switching

HultUI includes built-in light and dark themes. Set the theme on the `Application` instance:

```csharp
app.Theme = Theme.Dark;   // switch to dark
app.Theme = Theme.Light;  // switch back to light
```

The `Theme` class lives in `HultUI.Core.Styling`. Theme switching is immediate -- the window re-renders on the next frame.

Here is a full example with a toggle button:

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

var isDark = false;

var label = Text.New("Dark Mode");
var toggle = Box.New()
    .Padding(12)
    .Background(Color.FromHex("#F59E0B"))
    .CornerRadius(8f)
    .TextColor(Color.White)
    .FontWeight(FontWeight.Bold)
    .Children(label);

var root = Flex.Column(gap: 16).Padding(24).Children(
    Text.New("Theme Demo").FontSize(24f),
    toggle
);

using var app = new Application("Theme Demo", 800, 600);
app.SetRoot(root);

toggle.Pressable(() =>
{
    isDark = !isDark;
    app.Theme = isDark ? Theme.Dark : Theme.Light;
    label.Content = isDark ? "Light Mode" : "Dark Mode";
});

app.Run();
```

## DevTools

Press **F12** at any time while your app is running to toggle the DevTools overlay. It shows:

- Bounding boxes on every element
- A hover inspector displaying element type, name, and dimensions
- A performance HUD with FPS, style/layout/render/present timing, and element count

This is built into every HultUI application. No extra setup required.

## Hot Reload

Start the app with `dotnet watch` instead of `dotnet run`, and a change to a component shows in the running window when you
save, with its state kept. The trees in this guide are made in `Program.cs`, outside any component, so a change to them
restarts the app instead. What shows at once and what needs a restart is in [Hot reload](HOT-RELOAD.md).

## Next Steps

- [Layout Guide](LAYOUT.md) -- flexbox layout in depth: grow, shrink, wrap, alignment, nesting
- [Elements Reference](ELEMENTS.md) -- all built-in elements and their properties
- [Reactivity Guide](REACTIVITY.md) -- signals, computed values, effects, and the Component model
