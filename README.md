# HultUI

[![NuGet](https://img.shields.io/nuget/vpre/HultUI?label=NuGet)](https://www.nuget.org/packages/HultUI)

A cross-platform UI framework for C#/.NET. Build desktop applications with a fluent C# API, flexbox layout, and fine-grained reactivity. No XAML. No markup. Just code.

## Features

- **Fluent C# API** -- build UI trees with a clean, composable syntax
- **Flexbox layout** -- row, column, grow, shrink, wrap, alignment, gap
- **Fine-grained reactivity** -- Signal/Computed/Effect system (SolidJS-inspired)
- **Component model** -- class-based components with automatic reactive rebuilds
- **Source generators** -- `[Reactive]` attribute generates Signal-backed properties
- **Text rendering** -- HarfBuzz shaping, font fallback, emoji, Unicode line breaking,
  BiDi (mixed Arabic/Hebrew/Latin lines reorder per UAX #9, brackets mirror,
  paragraph direction can be auto-detected from the content, and caret, clicks,
  selection and arrow keys all follow the visual order; the *interface* itself
  does not mirror -- see docs/DECISIONS.md)
- **Built-in controls** -- text input, checkbox, radio button, dropdown, tabs, slider, scroll view, canvas
- **Animations** -- tween-based system with easing, delays, and chaining
- **Drag and drop** -- internal element drag and OS file/text drops
- **Custom window chrome** -- borderless windows with custom title bars and edge resize
- **Multi-window** -- multiple windows with shared reactive state
- **Theme support** -- light/dark themes, runtime switching, custom themes
- **GPU-accelerated** -- SkiaSharp rendering on OpenGL via SDL3
- **DevTools overlay** -- F12 to inspect elements, view layout bounds, and monitor performance
- **Zero-dependency core** -- layout, reactivity, and events have no external NuGet dependencies
- **NativeAOT-ready** -- publishes to a single self-contained native executable, no runtime install, no JIT warmup

## Quick Start

```bash
dotnet new install HultUI.Templates
dotnet new hultui -n MyApp
cd MyApp && dotnet run
```

Or write it yourself, in a console app with the `HultUI` package:

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;

var root = Flex.Column(gap: 16).Padding(24).Children(
    Text.New("Hello, HultUI!").FontSize(24f).FontWeight(FontWeight.Bold),
    Box.New().Padding(12).Background(Color.FromHex("#4F46E5")).CornerRadius(8f)
        .TextColor(Color.White).Cursor(CursorType.Pointer)
        .Children(Text.New("Click me"))
);

using var app = new Application("My App", 800, 600);
app.SetRoot(root);
app.Run();
```

## Reactive Components

Define stateful components with automatic UI updates:

```csharp
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;

partial class Counter : Component
{
    [Reactive] public partial int Count { get; set; }

    public override Element Build()
    {
        return Flex.Row(gap: 12).AlignItems(AlignItems.Center).Children(
            Box.New().Padding(12).Background(Color.FromHex("#4F46E5")).CornerRadius(8f)
                .TextColor(Color.White)
                .Pressable(() => Count++)
                .Children(Text.New("Increment")),
            Text.New($"Count: {Count}").FontSize(18f)
        );
    }
}
```

When `Count` changes, `Build()` automatically re-runs and the UI updates via tree diffing.

## Project Structure

```
HultUI.Core                 Zero external dependencies. Elements, layout, reactivity, events, styling.
HultUI.Text                 Text pipeline: ICU4N segmentation, shaping, line breaking, caching.
HultUI.Rendering.Skia       SkiaSharp GPU renderer, HarfBuzz text shaping, font collection.
HultUI.Platform.SDL3        SDL3 windowing, OpenGL context, input translation.
HultUI.SourceGenerators      [Reactive] source generator (Roslyn incremental).
HultUI                      Meta-package. Application class ties everything together.

HultUI.Icons                Optional. SVG icons: the Phosphor set.
HultUI.Icons.Files          Optional. File-type glyphs; code is what HultUI.Syntax can colour.
HultUI.Syntax               Optional. TextMate syntax highlighting for code views.
HultUI.Charts               Optional. Bar, line, scatter, histogram, flame graph and sparkline charts.
HultUI.Diagrams             Optional. Nodes and routed edges on a surface to pan, zoom and drill into.
```

The optional ones are satellites an app references directly; nothing in the framework depends on
them, so an app pays only for the ones it references.

### Dependency Graph

```
HultUI (Application)
  +-- HultUI.Platform.SDL3 --> HultUI.Rendering.Skia --> HultUI.Core
  |                                     |
  |                                     v
  |                               HultUI.Text ----------> HultUI.Core
  +-- HultUI.SourceGenerators (analyzer, no runtime dep)
```

## Layout

HultUI uses CSS Flexbox semantics. The `Flex.Row()` and `Flex.Column()` helpers create containers:

```csharp
// Horizontal layout with spacing
Flex.Row(gap: 8).Children(
    Box.New().Width(100).Height(100).Background(Colors.Red),
    Box.New().Width(100).Height(100).Background(Colors.Blue)
)

// Vertical layout with stretch
Flex.Column(gap: 16).Children(
    Text.New("Header").FontSize(24f),
    Box.New().FlexGrow(1).Background(Colors.LightGray)  // fills remaining space
)
```

All CSS Flexbox properties are supported: `FlexGrow`, `FlexShrink`, `FlexBasis`, `FlexWrap`, `JustifyContent`, `AlignItems`, `AlignSelf`, `AlignContent`, `Gap`.

## Built-in Elements

| Builder | Element | Description |
|---------|---------|-------------|
| `Box.New()` | BoxElement | Container with background, border, corner radius |
| `Text.New("...")` | TextElement | Text content with overflow and max lines |
| `TextInput.New()` | TextInputElement | Editable text field with selection, clipboard |
| `Checkbox.New()` | CheckboxElement | Toggle checkbox |
| `RadioButton.New("group")` | RadioButtonElement | Radio button with group exclusion |
| `ScrollView.New()` | ScrollViewElement | Scrollable container with scrollbar overlay |
| `Canvas.New(draw)` | CanvasElement | Custom drawing via callback |
| `Image.New(source)` | ImageElement | Pictures with fit modes: photos, GIFs that move, SVG files |
| `Flex.Row()` / `Flex.Column()` | BoxElement | Shorthand for flex containers |

## Themes

Switch between light and dark themes at runtime:

```csharp
app.Theme = Theme.Dark;  // or Theme.Light
```

Create custom themes:

```csharp
var custom = new Theme
{
    Background = Color.FromHex("#1a1a2e"),
    TextColor = Color.FromHex("#eaeaea"),
    Primary = Color.FromHex("#e94560"),
    FontFamily = "monospace",
    FontSize = 14f,
};
```

## DevTools

Press **F12** at runtime to toggle the performance overlay:
- Bounding boxes on every element
- Hover inspector showing element type, name, and dimensions
- Performance HUD: FPS, style/layout/render/present timing, element count

Press **Ctrl+Shift+I** for the element inspector, which opens in its own window: a live
element tree, the box model, and every resolved property of the selection.

All of it is one switch — `app.DevToolsHotkeysEnabled = false` keeps developer surfaces
out of a shipped build. See [DevTools](docs/DEVTOOLS.md).

## Documentation

**<https://fredrikhu.github.io/hultui/>** has all of it, with search and an API reference, for the latest release. The same guides are here:

- [Getting Started](docs/GETTING-STARTED.md) -- create your first app step by step
- [Layout Guide](docs/LAYOUT.md) -- flexbox layout in depth
- [Elements Reference](docs/ELEMENTS.md) -- all built-in elements and their properties
- [Reactivity Guide](docs/REACTIVITY.md) -- signals, computed values, effects, and components
- [Animations](docs/ANIMATIONS.md) -- tweens, easing, chaining, and cancellation
- [Drag and Drop](docs/DRAG-AND-DROP.md) -- internal element drag and OS file/text drops
- [Saving a PDF](docs/PDF.md) -- a window, an element or content made for paper, as one page or split over several
- [Printing](docs/PRINTING.md) -- the system's print dialog, with what the window shows or content made for paper
- [Custom Window Chrome](docs/CUSTOM-CHROME.md) -- borderless windows with custom title bars
- [Multi-Window](docs/MULTI-WINDOW.md) -- multiple windows with shared state
- [Icons](docs/ICONS.md) -- SVG icon rendering, the bundled Phosphor set, and file-type glyphs
- [DevTools](docs/DEVTOOLS.md) -- element inspector (Ctrl+Shift+I) and performance HUD (F12)
- [Hot Reload](docs/HOT-RELOAD.md) -- see a change in the running app with `dotnet watch`, and what needs a restart
- [Errors](docs/ERRORS.md) -- going on after your code throws, what is left when you do, and a fallback for a part that fails
- [Threading Model](docs/THREADING.md) -- what the UI thread owns, and how to get back onto it
- [Accessibility](docs/ACCESSIBILITY.md) -- what an app has to do for WCAG 2.2 AA, and how to check it
- [Headless Testing](docs/HEADLESS.md) -- drive an app with a virtual clock and assert on what it rendered
- [NativeAOT](docs/NATIVE-AOT.md) -- publishing a self-contained native executable
- [Versions and stability](docs/STABILITY.md) -- what a new version may change in your app, and what it never does
- [Packaging](docs/PACKAGING.md) -- what ships, and the gates before anything is published
- [Continuous Integration](docs/CI.md) -- the workflows, the GitHub-hosted runners they use, and the rules for a public repository
- [Design Decisions](docs/DECISIONS.md) -- architectural rationale
- [Changelog](CHANGELOG.md) -- what changed in each version, and what an app has to do about it
- [Release notes by month](docs/release-notes/README.md) -- what was built, why, and what it took

### Building the docs site

The guides above plus a generated API reference for every public type build into
one browsable site with [DocFX](https://dotnet.github.io/docfx/):

```bash
dotnet tool restore && dotnet docfx docfx.json --serve
```

CI builds it on every pull request with `--warningsAsErrors`, so a broken
`<see cref="..."/>` or a link to a page that moved fails the build rather than
the published site. A release publishes it -- see
[docs/PACKAGING.md](docs/PACKAGING.md#the-documentation-site).

## Apps

Full applications built on HultUI, each with its own installer workflow and test project.
They are the framework's real proving ground -- the samples show one feature at a time,
these carry a whole product's worth of them.

- [`Junction`](apps/Junction/) -- git client: history graph, staging, diffs, conflicts,
  rebase, multi-repo workspaces ([tests](tests/Junction.Tests/))
- [`VesperCommander`](apps/VesperCommander/) -- dual-pane file manager: archives, sync,
  multi-rename, find ([tests](tests/VesperCommander.Tests/))
- [`Meridian`](apps/Meridian/) -- HTTP/API client over folders of plain text files:
  requests, collection runner, OpenAPI discovery ([tests](tests/Meridian.Tests/))
- [`Aperture`](apps/Aperture/) -- Jellyfin client: poster shelves over a real media server,
  with the framework's video player behind Play ([tests](tests/Aperture.Tests/))
- [`Reel`](apps/Reel/) -- local video player: a file, its folder as the running order, and
  where you stopped; the same video overlay as Aperture ([tests](tests/Reel.Tests/))
- [`Tempo`](apps/Tempo/) -- benchmark results: BenchmarkDotNet reports and perf-suite
  captures as bar charts, two runs compared, marking only real changes, and profiles as hot
  paths and flame graphs ([tests](tests/Tempo.Tests/))
- [`Lattice`](apps/Lattice/) -- architecture diagrams of .NET solutions from their built
  assemblies: namespaces as frames, drill-down with a zoom, saved views
  ([tests](tests/Lattice.Tests/))

## Samples

- [`HultUI.Samples.Minimal`](samples/HultUI.Samples.Minimal/) -- bare minimum app
- [`HultUI.Samples.HelloWorld`](samples/HultUI.Samples.HelloWorld/) -- kitchen sink demo
- [`HultUI.Samples.TodoList`](samples/HultUI.Samples.TodoList/) -- reactive todo list
- [`HultUI.Samples.Theming`](samples/HultUI.Samples.Theming/) -- custom themes and runtime switching
- [`HultUI.Samples.Animation`](samples/HultUI.Samples.Animation/) -- animation demos
- [`HultUI.Samples.DragDrop`](samples/HultUI.Samples.DragDrop/) -- internal drag and OS file drops
- [`HultUI.Samples.ZIndex`](samples/HultUI.Samples.ZIndex/) -- z-index layering
- [`HultUI.Samples.MultiWindow`](samples/HultUI.Samples.MultiWindow/) -- multi-window with shared state
- [`HultUI.Samples.CustomChrome`](samples/HultUI.Samples.CustomChrome/) -- borderless window with custom title bar
- [`HultUI.Samples.ThemedControl`](samples/HultUI.Samples.ThemedControl/) -- theming a control the app didn't write
- [`HultUI.Samples.Clipboard`](samples/HultUI.Samples.Clipboard/) -- one selection copied in several formats
- [`HultUI.Samples.Dropdown`](samples/HultUI.Samples.Dropdown/) -- single-select dropdowns, mouse and keyboard
- [`HultUI.Samples.Fluent`](samples/HultUI.Samples.Fluent/) -- the Windows 11 / WinUI look, built from HultUI primitives
- [`HultUI.Samples.RichTextTable`](samples/HultUI.Samples.RichTextTable/) -- a rich text editor holding a 300-row, 10-column table, with the DevTools HUD on continuous redraw: scroll and read the FPS at each depth
- [`HultUI.Samples.Printing`](samples/HultUI.Samples.Printing/) -- prints an order of three pages, with a table's header on each, and saves it as a PDF
- [`HultUI.Samples.VideoPlayer`](samples/HultUI.Samples.VideoPlayer/) -- open a video file (dialog, drop, or argument) and play it through libmpv, with the overlay that appears on pointer movement and fades
- [`HultUI.Samples.ProceduralVideo`](samples/HultUI.Samples.ProceduralVideo/) -- video from an algorithm: plasma, a Julia set, Life, computed per frame from the playhead's time, no decoder; a slider sets the delivery pace from 1 to 250 fps
- [`HultUI.Samples.Godot`](samples/HultUI.Samples.Godot/) -- a small Godot game with its HUD, pause menu and name entry in HultUI, by mouse, keyboard or gamepad; opened in Godot, not by `dotnet run` ([docs/GODOT.md](docs/GODOT.md))

## Requirements

- .NET 11.0+
- OpenGL 3.3+ capable GPU
- Windows, Linux (X11 or Wayland), or Android 10 and later ([ANDROID.md](docs/ANDROID.md))

Not supported:

- **macOS:** the libraries compile there, but no window has been tested on a Mac, and there is no
  accessibility, notification or credential support for it.
- **iOS:** put off for now, because there are no Apple devices here to build and test on
  ([the plan](docs/plans/20-mobile-support.md)).
- **The browser (WebAssembly):** not planned. HultUI is for native windows.
- **Vertical text:** lines run horizontally only, so Japanese or Chinese cannot be set from top to bottom.
- **Global hotkeys:** no keys that work while another program has the keyboard. An app for Windows
  only can register them with Windows ([how](docs/MULTI-WINDOW.md#global-hotkeys)).

## Security

Report a vulnerability privately, not in a public issue: see [SECURITY.md](SECURITY.md).

## License

[Mozilla Public License 2.0](LICENSE) (MPL-2.0). The files the project templates make in your project are yours, under any terms
you like.

Third-party code and assets in the tree keep their own licenses, noted beside them:

- `external/XTerm.NET/` -- MIT (upstream's `LICENSE`), HultUI's patches to it included
- `src/HultUI.Headless/Fonts/` -- DejaVu fonts, Bitstream Vera / Arev license (`LICENSE-DejaVu.txt`)
- `src/HultUI.Icons/Phosphor.Paths.g.cs` -- Phosphor Icons, MIT (`LICENSE-Phosphor.txt`)
- `apps/Junction/Assets/` -- Octicons, MIT (`OCTICONS-LICENSE.txt`)
- `native/mpv/` builds an LGPL-2.1-or-later libmpv (`src/HultUI.Media.Mpv.Natives/THIRD-PARTY-NOTICES.md`); `native/cef/` packages CEF, BSD-3-Clause
