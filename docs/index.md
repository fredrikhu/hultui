# HultUI

A fluent, retained-mode UI framework for .NET desktop applications. Flexbox and
grid layout, fine-grained reactivity in the SolidJS mould, HarfBuzz text with
full Unicode line breaking and BiDi, GPU rendering through SkiaSharp, and a
headless host that lets an application be tested without a screen.

```bash
dotnet new install HultUI.Templates
dotnet new hultui -n MyApp
```

It runs on Windows, Linux and Android, and is published on
[nuget.org](https://www.nuget.org/packages/HultUI). The source, the sample apps and
the issues are on [GitHub](https://github.com/fredrikhu/hultui). Versions are `0.x`:
a patch never breaks your app, and a minor version says what it breaks
([Versions and stability](STABILITY.md)).

## Start here

- **[Getting started](GETTING-STARTED.md)** — a window on screen, then a
  component that reacts to state.
- **[Elements](ELEMENTS.md)** — the built-in element and control vocabulary.
- **[Layout](LAYOUT.md)** and **[Grid](GRID.md)** — how boxes get their sizes.
- **[Reactivity](REACTIVITY.md)** — signals, computeds, effects, and what
  re-runs when.
- **[Errors](ERRORS.md)** — going on after your code throws, what is left when
  you do, and a fallback for a part that fails.
- **[Focus and keyboard](FOCUS.md)** — Tab order, where keys go, and the ways
  focus silently goes wrong.
- **[Accessibility](ACCESSIBILITY.md)** — what your app has to do for WCAG 2.2 AA, how to
  check it, and what the screen readers do differently.
- **[Localization](LOCALIZATION.md)** — the text HultUI shows by itself, in your app's
  language.
- **[Video playback](MEDIA.md)** — `MediaPlayer`, `VideoElement` and the
  libmpv backend.
- **[Charts](CHARTS.md)** — bars, lines, scatter plots, histograms, sparklines
  and flame graphs, keyboard and screen-reader ready.
- **[Diagrams](DIAGRAMS.md)** — nodes in nested frames with routed edges, on a
  surface that pans and zooms, collapses and drills down.
- **[Saving a PDF](PDF.md)** — a window, an element or content made for paper, as
  one page or split over several.
- **[Printing](PRINTING.md)** — the system's print dialog, with what the window
  shows or content made for paper.
- **[Godot games](GODOT.md)** — HultUI menus and a HUD inside a game, by mouse,
  keyboard or gamepad.

## While building

- **[Headless testing](HEADLESS.md)** — drive an app with a virtual clock and
  injected input, and assert on what it rendered.
- **[DevTools](DEVTOOLS.md)** — the in-app inspector and frame HUD.
- **[Hot reload](HOT-RELOAD.md)** — see a change in the running app with `dotnet watch`, and what
  needs a restart.
- **[Threading model](THREADING.md)** — what the UI thread owns and how to get
  back onto it.
- **[Environment variables](ENVIRONMENT.md)** — every `HULTUI_*` switch and
  build define, with exact values.

## Reference

- **[API reference](api/HultUI.yml)** — every public type, generated from the source.
- **[Versions and stability](STABILITY.md)** — what a new version may change, and
  what it never does.
- **[Changelog](../CHANGELOG.md)** — what changed in each version, and what your app
  has to do about it.
- **[Design decisions](DECISIONS.md)** — the choices behind the framework, and
  the things that were measured and then declined.
- **[Packaging](PACKAGING.md)** — what each package is, and what has to happen
  before one is published.
- **[WinForms interop](design/WINFORMS-INTEROP.md)** — hosting HultUI inside a
  WinForms application, spiked and costed.
