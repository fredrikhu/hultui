# HultUI — Implementation TODO

Open work only. When something is done, its note goes in that month's file in
[docs/release-notes](docs/release-notes/README.md), and a change that an app built on HultUI can see
goes in [CHANGELOG.md](CHANGELOG.md) too. Decisions are in [docs/DECISIONS.md](docs/DECISIONS.md).

## Up Next (in order)
- **Rich text editor** — docs/plans/16-rich-text-editor.md; all nine stages done, and Junction's Create
  MR description, review comments and replies use it. Left: pasting picture data (an upload hook), and
  formatting as text attributes for a screen reader (UIA `FontWeight` and `IsItalic`, AT-SPI attribute runs).

## Deferred
- **Replace Onigwrap** — `HultUI.Syntax` tokenizes through TextMateSharp 2.0.5, whose regex engine is
  Onigwrap 1.0.11 (`libonigwrap.so`, a native build of Oniguruma). Oniguruma's upstream ended on
  2025-04-24, so the engine that runs grammar regexes over arbitrary file content gets no more security
  fixes. Until it is replaced, callers keep highlighting to files under a size cap, with a per-file
  time budget, off the UI thread. The ways out, cheapest first: (1) done: `FileIcons`, which calls
  `SyntaxHighlighter.CanHighlight`, moved to `HultUI.Icons.Files`, so an app that needs only the
  Phosphor set (`HultUI.Icons`) no longer carries Syntax, TextMateSharp or Onigwrap; (2) follow TextMateSharp if it moves to a maintained engine (ask upstream; its public API
  shows `IOnigCaptureIndex` and `IOnigNextMatchResult` but no way to plug an engine in); (3) a maintained
  Oniguruma fork, rebuilt and shipped as HultUI's own native, which then needs the same glibc floor
  checks as the other natives; (4) a tokenizer that does not run TextMate regexes (tree-sitter, or a
  translation to .NET `Regex`, which lacks some Oniguruma constructs the bundled grammars use). Decide
  between (2)–(4) when (1) is done and the remaining users of highlighting are known.
- **The card fill is probably too dark, but the measurements disagree** — on one capture of the
  Gallery's All page the pane is #272727 and a tile is #343434, while ours is #2D2D2D; real
  Settings gives a clean 5.1% white for a card over its page (#000000 -> #0D0D0D, exactly
  `#0DFFFFFF`), which over our #272727 layer would be #323232. Both references say our card is
  too dark. But the Gallery's own Color page shows its swatch cards at #2B2B2B on a #282727
  page, a delta of 3 rather than 11, and that fits neither — so something about what
  `PrintWindow` returns for a Mica window, or about which brush those swatches actually paint,
  is not understood yet. Changing `Card` also forces `CardHover`, and the Gallery labels the
  hover brush `CardBackgroundTertiary` while showing a warning on it. Not worth guessing at:
  what would settle it is a hover measurement on a Settings card, which needs the real pointer.
- **Render-log element attribution** — recorded ops carry no element identity, so "what did this element draw?" means matching on coordinates. `ElementRenderer` has a single per-element call site to hook.
- **Rich text editor: dragging to resize pictures and columns** — the rest of plan 16's stage 9, for
  later (decided 2026-12-28). Not planned: estimated heights for blocks off screen, so that opening a long
  document costs a screenful. Opening 5,000 blocks takes 15.5 ms, about one frame.
- **Selectable labels as text for assistive technology** — text fields, text areas, the rich text editor,
  the terminal and a canvas with a `TextSource` offer their text to be read by word and line (UIA's text
  pattern, AT-SPI `Text`). A label (`TextElement.Selectable`) does not: a screen reader reads it as a whole
  and cannot tell what the mouse or the keyboard selected in it.
- **AT-SPI `EditableText`** — an assistive tool cannot set a field's text on Linux, as it can on Windows
  (UIA `Value`). It can place the caret and select (`Text`).
- **AT-SPI screen coordinates on X11** — `Component` answers in pixels from the window's corner for
  SCREEN as for WINDOW. Wayland tells a client no more than that; on X11 the window's place could be added.
- **Graphite**, Skia's newer GPU backend, which SkiaSharp 4 binds — a new render backend for HultUI, so
  a plan of its own (docs/plans/18-major-dependency-upgrades.md).
- **Checks that wait for a machine** — KDE on Wayland with HDR since SDL 3.5 (plan 18), and Orca by ear on a real
  desktop: so far its speech is checked as text, from its log (docs/plans/24-reader-vm.md, §10).

## Traps & decisions (durable)

Engineering notes that aren't obvious from the code, carried over from the AT-SPI
and benchmark work.

- **Do not change the `FlexShrink = 1` default.** Fixed-height items shrinking in a
  bounded, overflowing column is correct CSS; the real bug was narrower (a scroll
  container's indefinite main axis not propagating into nested flex containers), and
  it is fixed. (The `min-height:auto` clamp shipped 2026-08-16, default-on: plan 13.)
- **A/B every layout-engine change with the benchmark** — `--auto` and
  `--auto --virtual`, in one session, with `SDL_WINDOW_ACTIVATE_WHEN_SHOWN=0` so the
  window doesn't steal focus. Unit tests passed straight through a viewport-collapsing
  regression that only the benchmark caught. Compare within a single session only;
  cross-session numbers are noise. For the breadth, also the scenario suite
  (`samples/HultUI.Samples.PerfSuite -- --filter layout,grid,text --json …` on both
  sides, then `--compare`): it covers grid, wrap, baseline, shrink, text and resize
  paths the table never takes.
- **Snapshot baselines in raw string literals carry the source file's line endings**
  (CRLF on Windows, LF on Linux under autocrlf), so a baseline can pass one CI leg and
  fail the other. Normalise with `ReplaceLineEndings("\n")`.
- **`FlexGrow(1)` alone does not mean "take the leftover space".** The default `auto` basis
  sizes the item to its own content first and grows from there, so an item whose content is
  wide — a text line holding one unbreakable token, a base64 blob or a long hash — takes that
  width and overflows its row. `FlexBasis(Px(0))` is what says "start from nothing and take
  what is left"; the app already uses it where a column must not be pushed out. Wrapped text
  makes it look like a wrapping bug, but the text had wrapped correctly at the width the
  label had wrongly taken.
- **Measure text at the width the label actually gets, padding included.** A wrapped row's
  height comes from measuring its line at the code column's width; the label's own horizontal
  padding is part of that column and not room the text can use. Junction subtracted the
  number/sign columns and not the label's 14px, so every line was wrapped 14px too wide and
  any line that band was the difference for came out a visual line short and drew over the row
  below. It reads as an intermittent fault — it only shows when a line's length lands in the
  band. Measuring *narrower* than the truth is the safe direction: a row a line too tall is a
  small gap, a row a line too short is overlapping text. The row builder and the measurement
  must share named constants, since this is exactly what drifts.
- **A resize relayouts but does not rebuild.** An app that skips the rebuild on an ordinary
  resize (both apps do, to keep a drag off the build path) is fine for every fixed-height
  row and wrong for any height *derived from the width* in the build — a wrapped diff row,
  say. Layout then stacks rows at the new width using heights measured at the old one, and
  the overflow draws over the row below. It only showed on a window resize: dragging the
  pane's own splitter is app state and rebuilds anyway. Junction's diff and Vesper's diff
  *and* viewer all had it; Vesper's auto grid tracks did not save it, because the virtualized
  body forces the measured height regardless of what the track would have grown to.
- **`IsDetached` does not mean "no longer in the tree".** `TreeDiffer` marks the *incoming*
  element of a patch, the one thrown away — so a patched element is still the right object and
  correctly unflagged. An element that a rebuild *replaces* is dropped from the tree without
  being marked at all, and looks perfectly alive. Anything holding an element across frames
  has to ask `Window.IsInTree` as well; the middle-click autoscroll went on scrolling a
  replaced list nobody could see. And when the live one cannot be found yet — a fresh element
  has no layout until the pass after the tick that looks for it — keep the old reference and
  ask again next frame rather than giving up, or one rebuild ends the gesture for good.
- **A click belongs to the primary button.** `ClickEvent` used to be synthesized for whatever
  button was pressed, and `OnClick` takes no button — so every handler in every app fired on a
  middle click too. It only mattered once middle-drag became the way to scroll a list: a press
  that never left the autoscroll's dead zone staged the diff line under it in Junction. Clicks
  are now the primary button's alone, which is what the DOM does (`auxclick` for the rest) and
  what half this framework's own controls were already doing by hand with
  `if (evt.Button != 0) return`. A handler that really wants the middle or right button reads
  it off PointerDown, where the button is.
- **A control that owns its own wrapping is immune to all of this — but test that it does.**
  Meridian shows response bodies through `TextAreaElement`, which wraps during layout and
  caches its line starts against the width it wrapped at, so a resize re-wraps with nothing
  for the app to do. The measured-height fault only exists where an app measures wrapped rows
  itself and hands them to a virtualized list; reach for the control before building that
  machinery. What "it wraps itself" does not buy you is the width being right: adding 14px to
  the wrap width inside the control left every suite in the repository green, all four apps
  and the framework, because nobody had asserted that a wrapped line fits the box it is in.
  `TextAreaWrapWidthTests` does now.
- **Correcting a width takes two halves, and each is useless alone.** The column width is
  read from a laid-out box, so a build started before layout sees the width from a frame ago
  — one rebuild on resize measures at the *old* width and fixes nothing. The post-frame
  settle that re-reads the width is what corrects it. But that settle is registered from a
  build, so with no rebuild on resize it is never scheduled and never runs. Disable either
  half and the fault comes back; both were verified that way in Vesper.
- **A row grows to fit its text; the list still stacks it at the height it was given.** So
  "is this row tall enough" has to be asked of the label's own line boxes, not of its
  laid-out box — the box reads back as the row's either way, and a check against it passes
  straight through the bug. `LayoutProbe.DrawnText(label).Height` is the clamped one; summing
  the element's `_lines` is not. Two tests written the first way were green against provably
  broken code.
- **Keys among siblings used to be all-or-nothing** — fixed 2026-09-02, and worth knowing
  because the workaround is still visible in the apps. A single keyed child made the
  reconciler match its whole child list by key, so every unkeyed sibling was *replaced*
  rather than patched and lost focus, caret and scroll: one key on Junction's commit
  composer left the summary field discarding everything typed after the first character,
  and the History include bar cost its `/` filter the same way. `ReconcileKeyed` now matches
  the unkeyed children by position among themselves, the way `ReconcileIndexed` does, so
  keys can be added one at a time again. The keys added to those two bars to work around it
  are harmless and still correct; nothing needs unpicking.
- **An event runs the handlers that were live when it was dispatched.** `Dispatch` pins
  each element on the path (`Element.PinHandlers`) before the walk starts, because the path
  is *elements* and reconciliation keeps an element while changing what it is: a handler
  that marks dirty can have an ancestor still to be bubbled through patched into something
  else entirely, and reading its handler list at invoke time then ran the new build's
  handlers. That is how one click both added a row and deleted it — Meridian's "add
  assertion" starter ran `AddAssert`, the rebuild patched the button's parent into the new
  row's ✕, and the same click bubbled into `RemoveAssert`. A corollary worth knowing: a
  handler attached to an ancestor mid-dispatch does not run for the event that attached it.
  Found 2026-09-02 by the differ change above, which is what turned a latent bug into two
  failing app tests — Meridian's assertion starters and Junction's repo drag-reorder. It was
  reachable before that in any all-unkeyed list, just harder to hit. Measured on both: event
  dispatch is at parity (the path and the pinned lists are pooled, which pays for itself —
  the old path `List<Element>` grew 4→8→16→32 on a deep tree), and a keyed reconcile of 500
  rows costs ~3% more.
- **Inside `HultUI.*`, bare `Text` binds to the `HultUI.Text` namespace**, not the
  builder — alias `using Text = HultUI.Core.Builders.Text;` inside the namespace.
- **`grep "warning CS"` does not match `warning CA1416`** — platform-analyzer warnings
  hide from that filter, so a clean-looking `warning CS` grep can still be masking
  CA1416. The Linux a11y test project carries a scoped `<NoWarn>CA1416</NoWarn>`
  because its pure role-mapping tests call `[SupportedOSPlatform("linux")]` helpers on
  every CI leg (Windows included).
- **AT-SPI wire-level gotchas:** `Tmds.DBus.Protocol`'s `MessageWriter`/`Reader` are
  ref structs — they can't be a `using` variable and passed by `ref` at once (dispose
  by hand). Never guess AT-SPI role numbers — introspect a live GTK app with `busctl`.
  The registry probes the app root *during* the `Embed` round-trip on the receive
  thread, so seed the root into the snapshot **before** `Embed` or that probe answers
  `UnknownObject` (visible only on the raw bus, not through pyatspi). Verify with two
  lenses: pyatspi for tree/semantics, `busctl monitor` for wire-format and timing —
  each catches bugs the other misses.
- **Re-verifying the AT-SPI bridge** needs a running `at-spi2-registryd`.
  `samples/AtSpiVerify` drives the bridge headlessly
  (`HeadlessWindow.InstallAccessibilityBridge` / `InstallActionRouter`), and
  `atspi_inspect.py` / `atspi_action.py` / `atspi_reorder.py` read it back with pyatspi.
