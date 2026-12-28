# HultUI

A cross-platform UI framework for C#/.NET: a fluent C# API, flexbox layout and fine-grained
reactivity. No XAML, no markup, just code. Rendered with SkiaSharp on SDL3, NativeAOT-ready.

**Preview.** Every package is `0.x` and nothing is API-stable yet.

## Start here

Install the everything-included package; it brings the `[Reactive]` source generator and the
analyzers with it:

```
dotnet add package HultUI --prerelease
```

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

The [getting started guide](https://github.com/fredrikhu/hultui/blob/main/docs/GETTING-STARTED.md)
goes on from there, and the [repository](https://github.com/fredrikhu/hultui) has the rest of the
documentation and the sample apps.

## The packages

- **`HultUI`** – the framework: core, text, the Skia renderer, SDL3 windows and the accessibility
  bridges for Windows and Linux.
- **`HultUI.Headless`** – run an app with no window or display, for tests.
- **`HultUI.Media`**, **`HultUI.Media.Mpv`**, **`HultUI.Media.Mpv.Natives`** – video playback,
  the libmpv backend and a trimmed LGPL libmpv.
- **`HultUI.WebView`**, **`HultUI.WebView.WebView2`**, **`HultUI.WebView.Cef`**,
  **`HultUI.WebView.Cef.Natives.<rid>`** – a web page as an element: Edge WebView2 on Windows,
  CEF on Linux.
- **`HultUI.Terminal`**, **`HultUI.Terminal.Pty`**, **`HultUI.Terminal.Ssh`** – a terminal
  emulator, a local shell and a shell over SSH.
- **`HultUI.Platform.Android`** – HultUI on Android 10 and later.
- **`HultUI.WinForms`** – a HultUI tree inside a Windows Forms control.
- **`HultUI.Godot`** – a HultUI tree inside a Godot game.
- **`HultUI.Charts`** – bar, line, scatter, histogram, flame graph and sparkline charts.
- **`HultUI.Diagrams`** – nodes and routed edges on a surface that pans, zooms and drills down.
- **`HultUI.Icons`**, **`HultUI.Icons.Files`**, **`HultUI.Syntax`**, **`HultUI.Themes`**,
  **`HultUI.RichText.Markdown`** – icons, syntax colouring, colour schemes and Markdown.

[docs/PACKAGING.md](https://github.com/fredrikhu/hultui/blob/main/docs/PACKAGING.md) describes
each one.

## License

[MPL-2.0](https://github.com/fredrikhu/hultui/blob/main/LICENSE). Packages built from third-party
code keep that code's licence and say so: `HultUI.Media.Mpv.Natives` (LGPL-2.1-or-later),
`HultUI.WebView.Cef.Natives.<rid>` (BSD-3-Clause, with Chromium's credits) and
`HultUI.Terminal.XTermNet` (MIT).
