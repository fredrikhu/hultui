# Lattice

Architecture diagrams of .NET solutions, drawn from their built assemblies (plan 23 §1.1).

Open a `.slnx`, `.sln` or project file (build it first), a folder of assemblies, or one `.dll`. The tree
on the left says what is included and which namespaces are drawn as frames; the diagram draws the types
and the references between them, summed to what is shown; the details on the right list the selected
node's references.

- **Opening:** Ctrl+O, or Ctrl+Shift+O for a folder; or drop it on the window; or `Lattice <path>`.
  F5 reads it again. Projects with nothing under `bin` are listed; **Ask MSBuild** asks where they build.
- **The tree:** the check box includes or leaves out; the frame button draws a namespace as a frame, or
  folds it into the one around it. Ctrl+F filters. Up, Down, Left, Right, Space and Enter work in it.
  Tests, benchmarks and samples are listed after the code, tagged, and left out when a solution is
  first opened: tick them to draw them.
- **The diagram:** drag to pan, Ctrl+wheel to zoom, 0 to fit. Double-click a collapsed namespace or
  assembly to open it in place; the buttons on a frame's title drill into it and collapse it. Ctrl+E
  shows the assemblies that were not read, one node each. With the keyboard: Tab into it, arrows move
  between nodes and frames, Space opens or collapses, Enter drills in. Shift and an arrow go through a
  node's references one at a time, saying their kinds, and Enter follows one to its other end.
- **Drilling down:** a frame, or a collapsed namespace or assembly, shown on its own, with what it
  references outside it and what references it around it. A double-click on a frame drills in too. The
  breadcrumbs over the diagram lead back, as do Backspace in the diagram and Alt+Left.
- **Kinds** draws only the kinds of reference ticked: inherits, implements, fields, signatures,
  attributes, calls, creates and other uses.
- **Views:** a solution opens in the view it was left in. Views saves what is shown under a name, and
  Start over goes back to the first view.
- **Reduce motion** (the film strip) makes the diagram jump instead of animating.

Projects:

- **`Lattice`**: the window, on HultUI and HultUI.Diagrams.
- **`Lattice.Core`**: the reader and the views. It finds each project's built assembly, reads every
  assembly's types and the references between them with `System.Reflection.Metadata`, and turns that into
  views. No HultUI reference.

## Installing

Tagging `lattice-v<x.y.z>` builds the Windows installer and the Fedora RPM, and publishes a
release with both ([workflow](../../.github/workflows/lattice-installer.yml),
`packaging/linux/README.md`). The installer is per-user by default and ships the NativeAOT exe
with its three native libraries; the RPM installs the `lattice` command and a desktop entry.

The app icon is generated, not hand-drawn: `python scripts/generate-lattice-tempo-icons.py`
redraws Lattice's and Tempo's from the framework's icon family (`docs/BRAND.md`).

## Tests

Both are tested in `tests/Lattice.Tests`. How they were built and measured on this repository:
`docs/plans/23-diagrams-charts-and-two-apps.md` §4.1 and §4.7 to §4.10.
