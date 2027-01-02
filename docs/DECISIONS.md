# HultUI Design Decisions

This document records all architectural and design decisions for the HultUI framework.

---

## Framework Philosophy

| Decision | Rationale |
|----------|-----------|
| No XAML | Prefer programmatic C# API. If markup is added later, it compiles to C# code |
| No full CSS cascade | Cascade has perf overhead and complexity. Use property inheritance for a small set + explicit styles |
| Performance first | Full redraw per frame is fine initially, but architecture supports dirty tracking and caching |
| HTML/CSS-inspired layout | Flexbox is well-understood, covers 95% of layouts, maps naturally to a programmatic API |
| Source generators for boilerplate | `[Reactive]` reduces ceremony, improves perf, eases learning curve |

---

## Technology Stack

| Layer | Choice | Alternatives Considered | Rationale |
|-------|--------|------------------------|-----------|
| Rendering | SkiaSharp | Silk.NET, Veldrid, MAUI Graphics | Battle-tested 2D, handles text/shaping, used by Avalonia. Can be swapped later behind abstraction |
| Text shaping | HarfBuzz (via SkiaSharp.HarfBuzz) | Manual shaping | Industry standard, handles complex scripts |
| Text segmentation | Native ICU (P/Invoke) | Skia built-in, ICU4N | Full UAX #14/#29 support (line break, grapheme) via the platform's ICU, shared loader in `IcuLibrary`. UAX #9 (BiDi) uses the same library, including first-strong paragraph direction for `TextDirection.Auto`: text is complete (docs/plans/14-bidi.md); the interface is turned by the layout (docs/RIGHT-TO-LEFT.md) |
| Windowing/Input | SDL3 (ppy.SDL3-CS) | GLFW, platform-native | Cross-platform, provides GL context + input + clipboard + IME + drag-and-drop |
| Source generators | Roslyn incremental generators | Fody, PostSharp | No runtime dependency, standard .NET tooling |
| Test framework | xunit | NUnit, MSTest | Widely used, good async support |

---

## Architecture

### Project Structure

| Project | Purpose | External Dependencies |
|---------|---------|----------------------|
| HultUI.Core | Element tree, layout, reactivity, events, styling | **None** (zero deps) |
| HultUI.Text | Text pipeline interfaces, ICU4N segmentation, caching | ICU4N |
| HultUI.Rendering.Skia | SkiaSharp renderer, HarfBuzz shaping, font collection | SkiaSharp, SkiaSharp.HarfBuzz |
| HultUI.Platform.SDL3 | Window creation, input, GL context | ppy.SDL3-CS |
| HultUI.SourceGenerators | [Reactive] and future generators | Microsoft.CodeAnalysis.CSharp |
| HultUI | Meta-package, Application class | All above |

**Key constraint:** HultUI.Core has zero external NuGet dependencies. This makes layout, reactivity, events, and element tree testable with fast, pure unit tests.

### Dependency Direction

```
HultUI (meta-package)
  ├── HultUI.Platform.SDL3  ───► HultUI.Rendering.Skia ──► HultUI.Core
  │                                      │
  │                                      ▼
  │                                HultUI.Text ──────────► HultUI.Core
  └── HultUI.SourceGenerators (analyzer, no runtime dep)
```

---

## Layout System

| Decision | Rationale |
|----------|-----------|
| Custom C# Flexbox (not Yoga P/Invoke) | Better debugging, profiling, extensibility. P/Invoke overhead per node adds up. ~1000-1500 lines of algorithm |
| Box model (padding, border, margin) | Fundamental to all UI layout, matches CSS box model |
| Absolute positioning as escape hatch | Needed for popups, tooltips, overlays |
| Grid layout deferred to later | More complex, flexbox covers most needs initially |
| Layout is a pure function | Element tree + constraints in → LayoutResult on each node out. Fully testable without rendering |
| A leaf is measured once per width, not once per pass (2026-10-06) | Text measures at a width, so the leaf measure cache leaves the offered height out of its key unless the box has a percentage height, works a forced height out from the unforced measurement, and a leaf's `ComputeLayout` reads the same cache instead of measuring again. A 2,000-row resize went from 22,000 text measurements to 8,000 and its layout pass from 5.1 to 4.1 ms; all 71 perf-suite scenarios lay out bit-identically. Sharing the cache made a gap matter: the style pass never invalidated layout, so a font size changed by a theme or `MarkStyleDirty` kept the old size. It now marks an element layout-dirty when a property text is measured with changes |
| A measurement holds for a range of offered heights (2026-10-06) | Each measure-cache entry records the least offered height at which its answer holds (−∞ any, NaN its own only), worked out while measuring: a label any height; a percentage height, min or max exact; a definite height (given, forced, from a ratio) any; otherwise the content's floor plus padding — a row where its children hold, a column at or above its items' total when nothing grows or shrinks, a scrolling column anywhere. Grids, wrapping columns and rows aligning a container by baseline stay exact. A 2,000-row resize ran 22,001 container flex measurements, 14,000 of them repeats on the offered height alone; now 8,001: its layout pass went from 4.0 to 2.5 ms and the frame is 27 % shorter. `LayoutPathIndependenceTests` (1,000 random trees through windows that grow and shrink, against the same trees laid out fresh) is what keeps it honest. The next lever: the layout pass re-ran each container's flex phases 1–4 after the measure pass ran them at the same inputs — about a fifth of that resize's layout pass; taken in the row below |
| The layout pass takes the measure pass's flex resolution (2026-10-06) | The measure pass files each nowrap container's resolved items — Phases 1 to 3.5 and the baselines — with the content width and height they were worked out at and the heights they hold for (the range above); the layout pass takes them when its width matches and its height is in range, and sizes the lines itself, since they read the container's own size, definite only there. Filed per `PerformLayout` and dropped at its end, so an element carries only an index; wrapping containers are not filed. On a 2,000-row resize every container but the root takes one (−10 %). With it, an element's min-content width is kept in its measure cache until invalidated: it reads no constraint, and a shrinking styled label shaped its words for it on every pass (styled ellipsis resize −48 % for the two). Known miss: a row item laid out at its natural width, narrower than it was measured at, filed a plan it never took (wrap 1,000 chips: +0.03 ms of layout); taken by the widths in the row below |
| A measurement holds for a range of offered widths (2026-10-06) | A measure-cache entry keeps the widths its answer holds for. A box whose own width is set (given in pixels, forced, or from a set height by a ratio) holds at any; one sized from its content holds where its content does, mapped back through padding, min and max one float step in at each end. Text says where it holds through `IMeasureContext.MeasureText(..., out sameFromWidth)`: the pipeline answers from its single-line fast path (one line that fits is the same at any width it fits in); styled, BiDi, wrapped and truncated text, and every other context, answer NaN — that width only — which is always safe. A row holds where its children do and its items fit without growing; a column where its children do, unless it shrinks them. Percentage widths, bases, mins and maxes, wrapping, ratio boxes stretched across a column and rows aligning containers by baseline hold at their own width only. Flex plans take the same range. With it, `ComputeLayout` keeps a clean subtree on an axis whose size is set whatever it is offered there. A resize no longer measures or lays out again a fixed-width box, a label that fits, or a row item forced to its natural width: 2,000-row resize −30 %, deep-nesting edit −39 %, wrap chips −12 %, window-benchmark remove −41 %. Kept at 28 bytes an entry: the height measured at went, its exactness is a bit of a byte that was padding (at 32 bytes a 1,000-row rebuild allocated 94 KB more and ran 3–5 % slower). Left: mounting fresh icon tiles and control galleries 1–3 % slower, put down to the measuring code's shape — wrongly: see the row below |
| A leaf holds at any height when its height is set or its content ignores it (2026-10-06) | The mount regression above was real work, found by counting rather than timing: a leaf of a set height (a 20 px icon) recorded its measurement for the height it was measured at only, so its column's did too, and the column's flex plan never matched the height the layout pass offered — icons/mount 600 took no plan at all, before the width ranges or after. A leaf whose height is set, forced or made from its width by a ratio now holds at any height, as a container already did; controls whose `MeasureContent` never reads the height (checkbox, toggle, slider, progress, spinner, dropdown, stepper, radio, text field, splitter) say so with `Element.IgnoresAvailableHeight`, which promises nothing about forced heights or baselines (`MeasuresAtWidthOnly` does). Since 2026-10-10 it is true for every element and a video, the one leaf that reads the height, clears it: spacers, chevrons, sort marks and pickers kept their rows exact-height (an expander animation measured 72 % fewer containers after). A width range's ends are stepped in only where rounding needs it: always stepping cost every padless row item laid out at its natural width its plan. And a box whose old or new place is past 2^24 is laid out rather than moved by the difference: moved out to 1.7E+38 past an unbounded edge and back, its descendants came back at 0 — found by random trees of controls, older than the width ranges, which made it likelier. icons/mount −10 % (layout −40 %), controls gallery −6 % (layout −30 %) |
| A patch that changes nothing about the layout leaves it standing (2026-10-06) | `Element.PatchFrom` marked every element it patched for layout, and a rebuilt component patches every element it keeps: editing one row of a thousand laid all thousand out again (6,003 ComputeLayout calls, none kept). The layout style objects' `CopyFrom` now say whether they changed anything, and the base marks layout only then — for a kind of element that marks its own layout when the rest of what it copies changes (`PatchMarksOwnLayout`, answered for the exact type so a subclass is checked on its own): Box, Text (whose MaxLines and Overflow setters mark it when they change, since 2026-10-10; they were plain properties, checked here), Image and ScrollView; since 2026-10-11 also Canvas, Slider (whose patch marks it when ThumbRadius, the one copied value its measure reads, changes), and HultUI.Media's VideoElement and the video player's root (a player rebuild that moved nothing laid the player out again, and with a reader listening rebuilt the window's accessibility tree 100 ms later). Others keep the unconditional mark — Button's theme rewrites its padding, so its patches would differ anyway. Component edits of 1,000 rows −37 % (layout 1.2 → 0.06 ms). Random patched trees (`PatchRelayoutTests`) then found `ForcedDimMatches` keeping a box laid out unforced when forced to the size it came out at — not the same layout, since its content had been offered the room available, not the forced size; a kept layout now needs the forced sizes exactly. Left: the style pass still runs for every patched element (0.2 ms of the edit), and the rebuild itself (1.4 ms) |
| A forced width is the unforced measurement at that width (2026-10-06) | Counting text measurements per resize step found a growing label measured again at every step though it fits on one line: the measure cache keys on the exact forced width, a new one each step, while the label's answer holds for any width it fits in. For a leaf sized from its content a forced width changes nothing but the width — its content is offered what it would be offered at that width unforced — so the forced measurement is now the unforced one at that width, given that width, and that one is kept by its width range. Not for a leaf with a width of its own, a percentage min or max width, or a ratio (the counter-case has a test: a 140 px label shrunk to 100 wraps at 100). Text measurements a step: 2,000-row resize 2,000 → 0, baseline rows 500 → 0, ratio tiles and grid 600 → 0, wrapped paragraphs 300 → 150; 2,000-row resize −14 %, overfull rows −8 % |
| Aspect ratio kept, at its measured cost (2026-10-06) | Weighed against dropping it for speed. Knocked out of the current engine, flex relayout is 2–3 % faster; the +11 % its commit (08dffa1) measured when it landed was mostly code shape that later changes absorbed, and the leaf cache above more than repaid it. `VideoPlayer` sizes video by it, and pictures keep their shape when given one side (Aperture's posters, Junction's markdown images), so it stays. An element with no ratio and no picture answers `RatioOf` from a field, before any virtual call |

---

## Styling

| Decision | Rationale |
|----------|-----------|
| Small set of inheritable properties | FontFamily, FontSize, FontWeight, TextColor, TextDirection, Cursor. Null = inherit from parent |
| Everything else explicit per element | Padding, margin, background, border are not inherited — avoids cascade complexity |
| Theme object for root defaults | One Theme per Application. Swappable at runtime. Provides root values for inherited properties |
| Theme extension by key, not by selector | A control shipped outside the framework needs a themable slot. `theme.Get<T>()` over a keyed store, defaults from `IThemeExtension<T>.CreateDefault(theme)`, overridden with `theme.With(...)`. One dictionary lookup at style time — no cascade, no specificity, and the theme object stays inspectable. The built-in control themes are facades over the same store, so the framework's own controls are not a privileged case |
| Style resolution is O(1) with caching | Resolved value cached on element. Invalidated only when ancestor changes |

### Reduced motion is applied by the tweens, contrast by the app (plan 25, step 2.8)

For a user who asked for less motion a tween jumps to its end, in the framework and in the app alike. The
theme is the app's to change ([THEMES.md](THEMES.md#following-the-desktops-contrast-setting)). Declined:

- **A flag each control and app must read.** Most would not. A jump is right for nearly every tween, and the few
  that count time say `.Essential()`.
- **Skipping tweens, with their `OnComplete`.** Code waits in there: a dialog closes, the next step starts.
- **Short fades instead of jumps**, as some systems do. It needs a second animation for each first one. A jump
  is what CSS's `prefers-reduced-motion` styles mostly come to.
- **Changing `Application.Theme` to a high-contrast one.** An app with colours of its own would get half of each.
- **A contrast theme from the app's own palette**, its colours pushed apart. The user chose Windows' colours by
  name, and pushed colours are nobody's choice.

**An endless `Animate.Value` goes on.** It has no end to go to, and the framework cannot know what it draws. One
that drives a property of an element rests at the value it goes to.

**Linux is read over D-Bus from the settings portal only**, not from GNOME's settings library: the portal passes
GNOME's own keys on, works in a sandbox, and needs no native library. **Windows is read with a hidden window**
that hears the broadcasts, because SDL passes on only the colour scheme.

### The desktop's text size zooms the whole window (plan 25, step 2.8)

A window's scale is the display's, times `UserScale`, times the text size
([THEMES.md](THEMES.md#the-desktops-text-size)). On by default, since the user has already asked. Declined:

- **Larger fonts only**, as Android and Windows' own apps do. Control themes hold sizes in pixels and rows have
  fixed heights, in the framework and in every app: text would be cut.
- **Writing it into `UserScale`.** Junction saves that as its own setting and reads it back. The desktop's size
  would be saved with it, and count twice at the next start.
- **Leaving a new window's size alone.** At 200 % an app would open with a quarter of what it was designed to show.
  An open window does keep its size: the user chose it, or has other windows beside it.
- **Growing a window with a saved placement.** What was saved was the size at that text size already, but for the
  one start after the user changes it.
- **A lower limit on phones**, where 200 % leaves about 200 units of width. It is what the user asked for, and
  which app can take it is the app's to know: `FollowsDesktopTextScale`.

**A minimum size is at most the screen**, less the window's frame. Apps ask for up to 900 x 600 units, which at
200 % is larger than a 1080p screen, and Windows would then put the close button outside it.

**Windows' text size is read from the registry**, where the settings page keeps it, not from
`UISettings.TextScaleFactor`. Every first window needs it now, and `UISettings` takes 0.5 to 2.5 ms the first time
against 0.02. WinForms reads the registry too.

---

## Reactivity

| Decision | Rationale |
|----------|-----------|
| Signal<T> / Computed<T> / Effect | Fine-grained reactivity (SolidJS-inspired). Most performant model — surgical updates, no diffing |
| ReactiveScope with `[ThreadStatic]` | Thread-local dependency tracking. Safe nesting. Works with single UI thread. Was an `AsyncLocal` until plan 17 (2026-10-10): it flowed into a `Task.Run` or the rest of an `async` lambda started inside an Effect, so a read there subscribed from another thread, and every set made an ExecutionContext (72 B an effect run, 160 B with another AsyncLocal live; a signal read by 500 effects 94 → 16 KB a write). A read on another thread or after an `await` no longer subscribes |
| Batch updates | Multiple signal changes coalesce into one effect flush. Prevents redundant rebuilds |
| [Reactive] source generator | Generates Signal<T> backing from property declaration. Reduces boilerplate |
| Direct mutation as escape hatch | Any element can be mutated directly (dirty-flag style) for perf-critical paths |

---

## Component Model

| Decision | Rationale |
|----------|-----------|
| Class-based primary | Natural C# unit, IDE-friendly, source-generator-friendly, lifecycle hooks as virtual methods |
| Function shorthand for stateless | Static methods returning Element. Concise for simple components |
| Build() wrapped in Effect | Auto-rebuilds when signals read during Build() change |
| Lightweight tree diffing | Match by type + key, patch in-place. Full vDOM diffing not needed since reactive system knows what changed |
| **A table the app sorts shows only the order its rows are in** (2026-11-22) | A file manager sorts a million names by keys only it can make (collation keys, folders first), off the UI thread, and answers a header press hundreds of milliseconds later. `TableView` sorted on the UI thread by one `Compare`, and applied a click before the rows were sorted. `SortMode = External` makes the header report a press (`SortRequested`, with the keys the table would have used) and show only the keys the app sets with `SetSortKeys` once its rows are in that order, so the header never describes a pending sort; the table never compares. A cancellable "sort changing" event was rejected: an async answer does not fit a synchronous cancel. The built-in sort stays single-key: no consumer needs more, and several keys would change the memo and the compare loop every Internal-mode table pays for. Internal mode costs one enum compare per `Sort` and a rank lookup per header cell per build: two alternated JIT captures against the base on Linux, `table/TableView 10k sort` −2 % and −1 %, `10k wheel` −1 % and −2 %, `1M wheel, unsorted` −4 % both, `10k resize column` +4 % and −2 % (minimum), allocation unchanged. `table/TableView 1M external sort` (a press, the answer and a frame over a million rows) is 0.53 ms with 281 KB and no comparison |
| **A keyed list that comes back as it was is left in place** (2026-10-06) | Reconciling keyed children ended in `ReplaceChildren` even when every child matched in the same order. That changes nothing, but it marked the parent and every ancestor as structurally changed and stale for layout, and a structural change rebuilds the accessibility tree that frame — so any rebuild of anything holding a keyed list rebuilt the whole tree while a client listened. The list is now replaced only when the result differs from the children the parent has; a child that changed still marks its own way up. Junction keys its root, sidebar rows and overlays, so every rebuild paid it: a move of the History selection (Native AOT, UIA client listening, 3 interleaved runs a side) 2.05 → 1.39 ms a frame, accessibility 0.69 → 0.04 ms. The scenario suite and the table benchmark have no such list and are flat. Splitting Junction into components instead was measured at about 0.1 ms: the whole-app rebuild is 0.22 ms |
| **Virtual lists scroll sideways with their own offset** (2026-10-17) | A file manager's Brief view is items in columns that scroll sideways, and a wide table wants its rows and header to scroll together. `HorizontalPan` keeps the offset in app state, so every wheel step rebuilds the owner and lays out every visible row again, and the app wires the pan, the bar and the keys; one outer horizontal scroll view scrolls the body's vertical bar out of view. The list now has `Flow = Columns` (one geometry: rows per column from the height, only the columns shown realized, a notch a column) and `RowWidth`, with its own `ScrollOffsetX`, `ItemRect` and `IndexAfter`; the keys stay the app's. A list that sets neither pays one enum compare per pass. `HorizontalPan` stays for a cell panned beside fixed gutters |
| **A wide table's header belongs to its list** (2026-12-02) | An app kept a header above a `RowWidth` list in step from `UserScrolled`, which is the user's input only: a reveal, the setters and a screen reader's Scroll pattern moved the rows and left the header. `VirtualListElement.Header` holds it in a box the list places at the top of the viewport at its vertical offset, as wide as a row, so the one `ScrollOffsetX` moves both. The box is the list's last child, not a sticky one, so no row index moves; the spacer takes its height and the rows are cut off below it when drawn. Walks in reading order meet it before the list: its nodes are the list node's siblings (the bridges take a list node's children for its items), and Tab reaches it first. A reveal of a header control scrolls sideways only. `TableView.List` uses it. The bars' room went in with it: content that scrolls both ways reserves each bar's 12 px press band at its end, since the bar is drawn over the content and takes presses wider than it shows at rest; column flow had reserved the 6 px at rest |
| **A wide table's frozen column, keys and finger** (2026-12-02) | The app team's note (findings 29–31) asked for the rest of a wide table. A frozen leading column is `.Sticky(top: null, left: 0)` in each row and in the header; the list's highlights are drawn under the rows, which the block's opaque fill covered, so the selection and the tint under the pointer stopped at it, and a row's own hover never reached it from the scrolled part. The renderer now asks a sticky element's nearest scroll view to draw on it whatever it drew under the content, for a held row as before and now for a sticky block deeper in a row (`RenderOverStickyCell`): the list draws the row's highlight again, clipped to the block, after its fill. Only a block with a fill of its own, so a see-through one is not tinted twice. Sideways keys are an opt-in apart from `KeyboardScroll` (`SidewaysKeys`: plain or Shift arrows), since a tree's rows take the plain arrows, and a press that moves nothing goes on. A finger pans wide rows only when asked (`PansSideways`), and then one way a swipe, so a swipe down a table does not drift; `OverflowX = Scroll` stays the two-way view it was. A list in columns pans sideways without asking: it had no finger scroll at all |
| **TableView freezes columns itself** (2026-12-03) | The frozen-column pattern (sticky block, offsets, fill, `top: null`) is four things to get right by hand, and TableView builds the header and every row from one list of columns, so it is the one place that can freeze a column in both alike. `TableColumn.Frozen` makes each frozen grid cell sticky at the total width of the visible frozen columns before it, with no wrapping block; the offsets come from the widths on every build, so a resize or a hidden frozen column moves the rest. A flag per column, not a count (WinUI's `FrozenColumnCount`): with a count, hiding the first column would quietly freeze another. Frozen columns must come first and have a fixed width, since a `Fill` column's width is not known when the offsets are worked out. Their fill is `TableTheme.FrozenBackground` (the palette's background unless set), with the header's fill and hover laid over it; a rule ends the last frozen column. No app used TableView when it was built: it completes the wide-table story that `List()` began |
| **A list's cursor is not its selection** (2026-10-17) | A file manager walks a list with a cursor and marks items apart from it, and a reader must follow the cursor, not the selection. `VirtualListElement.CurrentIndex` is that cursor: the app moves it (the list never does), rows show it through `.RenderWithState` and are kept like item rows, so a move makes two rows and allocates nothing, and it is the list's current item for readers (the selection is, while it is -1), moved on the applied accessibility tree with no rebuild. Making the cursor the selection, or adding keys to the list, would have bound every app to one keyboard model |
| Discarded build elements are marked, not forwarded | Patching keeps the live element and throws the incoming one away, so an element captured during a build is a corpse one frame later. `Element.IsDetached` says so, and in a strict-lifetime build reading its `Layout` or writing its scroll offset throws. Forwarding those accesses to the live counterpart was considered and rejected: after a keyed reorder the counterpart is a *different row*, so forwarding would quietly act on the wrong element — worse than failing. `Ref<T>` remains the way to hold an element across a frame |

### The detached-element trap

Every rebuild constructs a fresh tree. `TreeDiffer` patches its values into the live tree and
discards it, so a reference app code captured during the build points at something that will
never be laid out, rendered or hit-tested again. Both halves fail silently: reads return
geometry that was never computed, writes land on state nothing consumes. The symptom is always
"this control has stopped responding", with nothing in the log and nothing to breakpoint.

Three defences, in descending order of how much they catch:

1. **`Ref<T>`** — the fix. The reconciler repoints it at the live element on every patch. Inside
   a handler, `e.CurrentTarget` is already live.
2. **The runtime guard** (`HULTUI_STRICT_LIFETIME`, on in Debug) — sound, because the reconciler
   is the one place that knows which elements it threw away. Names the element and its origin
   line, so the message points at the build site rather than the crash site.
3. **HULTUI003** — catches the one shape of the mistake that is decidable at compile time:
   comparing an event's `Target` against an element from elsewhere.

There is deliberately **no** analyzer for "element stored in a field". Deciding whether a given
element came from a build needs interprocedural escape analysis — the value is routinely a
method parameter — and the shape is legitimate elsewhere: `Window` holds the live root and the
drag source, and the Benchmark sample holds a statically built tree it never reconciles. A rule
firing on those would be noise, and warning noise is the failure these rules exist to prevent.

---

## Events

| Decision | Rationale |
|----------|-----------|
| Capture → Target → Bubble | Matches DOM event model. Well-understood, flexible |
| Hit testing: depth-first, reverse child order | Front-to-back testing. Respects visual stacking order |
| **Small targets: a second look, not larger boxes** (2026-12-23) | A press goes to what is drawn there. Only where that has no use for the pointer is the nearest small element that asks (`ExtendsHitArea`) looked for. Larger boxes in the hit test itself would take presses from neighbours by the order they are drawn in. An element asks, rather than every small one with a click: apps have small parts that must not reach out (a link in text, a swatch in a grid). A tree with none skips the look by one field; 1,000 rows with a checkbox each cost 4.5 µs more a move. Readers' hit tests stay on the drawn boxes: a reader must be told of an element whose rectangle has the point |
| Focus management built in | Tab/shift-tab traversal, focus/blur events, FocusManager |
| **Handler storage: one small array per element** (2026-10-26; was `Dictionary<Type, List>`) | Each entry holds the handler as the app typed it; one `EventKind` per event type runs it, so there is no list per kind and no closure per handler. Builds make their elements' handlers again on every key, which cost 18–28 KB a key in Junction, Vesper and Meridian: −11…−20 % bytes a key, dispatch no slower — see "Handler storage rebuilt" under Rendering. The bitmask stays declined (≤5 ns per event, "Allocation items P4/P5") |

### A click picks an edge up, and the window keeps the pointer for it (plan 25, step 2.7)

A splitter and a column's edge can be moved without holding a button (WCAG 2.5.7): one click picks the edge up,
the next places it. The window does this as a capture that outlasts the release, with an internal request on
`PointerUpEvent`, until the edge lets go.

- **Not arrow buttons beside each splitter:** permanent clutter for a rare need (plan 25, B5).
- **Not handlers on the root alone**, which the splitter has already: the placing click would also press the
  button, open the menu or focus the field under it. An invisible overlay over the window would stop that,
  but take hover, the cursor and accessibility hit tests with it.
- **Distance tells a click from a drag, not time.** A hand that shakes moves a few pixels in any click, and a slow
  one holds the button long. 5 px is the window's threshold for a drag everywhere else.
- **It ends by putting the edge back**, not by leaving it, whenever the placing click cannot come. An edge left
  where the pointer happened to be is a change nobody asked for.
- **Internal for now.** An app's own "pick up and place" would be a public API with one user. The menu pattern
  in DRAG-AND-DROP.md covers what apps make draggable.

### Shift and an arrow go through a node's edges (plan 25, step 3.5b)

**The keys.** The arrows alone go to the nearest node, Ctrl and an arrow pans, and Alt+Left goes up a level, so Shift
is the free modifier. It works on every keyboard layout. GoJS uses Ctrl and an arrow for the same, after the user has
turned its keyboard mode on.

- **Not a letter or a bracket:** the app's own letters would clash, and `[` needs AltGr on a Nordic keyboard.
- **Not Tab into the edges:** a node with 300 edges would be 300 stops before the next control.
- **Not by direction**, as between nodes: edges cross, share a border and leave the same side. Next and previous always
  reach all of them, in the order the node's description has.

**The edge is a real focus target, one at a time.** A link made for the step sits in the node's own element and goes with
the next step. A reader then tells it, draws its box and follows it with its own keys, and nothing in Core is new. An
element for each edge would cost every frame and every reader in a diagram with thousands. An announcement with the focus
left on the node would cost nothing, but a reader could neither repeat the edge nor follow it.

### The player's bar stays for the keyboard, not for a click (plan 25, step 3.5b)

**A focus the keyboard or a screen reader put in the bar holds it; one a click left there does not**, as in Chromium.
Firefox shows its bar for the focus but then hides it with the focus inside.

- **Not a hidden bar without Tab stops:** Tab would then skip the player's buttons until something else had shown them.
- **A click does not hold it**, because the button that was clicked keeps the focus, and the bar would stay over the film
  until the user clicked the picture. The focus goes to the picture as the bar goes, as it did on a D-pad.
- **Escape leaves the bar**, because a bar that stays for the keys needs a key to be rid of it. Tab to its end would do,
  after a stop at each control on the way.
- **A D-pad keeps the user's choice** (`docs/design/TV-VIDEO.md` §2b): the bar goes, and the focus with it.

### Who has the keyboard: a box is not focusable by itself, a scroll view can be (plan 25, step 2.4)

**`OnClick` does not make a box focusable.** It would fix every mouse-only button at once, but a list that has the
focus and moves a cursor would get a Tab stop for each row. A box says that it is a button with `Pressable`, and
`HULTUI004` finds the ones that do not. The rule is quiet where the keys are the list's (rows, items, tabs), as a
warning that is often wrong gets turned off. It does not follow an element out of the member that makes it.

**A scroll view is a stop only while nothing in it is one**, as in Chrome and Firefox. Always a stop would be two stops for
each list of buttons. Whether it is one is worked out as Tab walks the tree and not kept: a kept answer would have
to follow every change of the content, its size and its Tab stops. `IsFocusable` therefore stays false, and a
screen reader is told that the view can take the focus only while it has it.

**Its keys come before the app's handlers above it, and a key from inside it after them.** In the first case the user went
to the view to scroll it. In the second the key may be anyone's, so only one that nothing used scrolls.

**The focus ring is on for every element, and one with a look of its own turns it off.** It was the other way round, and
the elements that forgot to ask took the focus unseen, which no test shows. Two marks on one element are seen at once.

---

## Threading

| Decision | Rationale |
|----------|-----------|
| Single UI thread | No locks in hot path. Simplest correct model |
| Thread affinity is checked, not assumed | No locks means a background write corrupts state silently instead of failing. `UIThread.VerifyAccess` on the Signal setter, effect scheduling, and the `Element.Mark*Dirty` funnel throws at the offending call. Debug-on / Release-off by default; one thread-id comparison |
| Custom SynchronizationContext | Standard async/await automatically marshals back to UI thread |
| Same-thread rendering | Layout + paint on UI thread. Simpler than separate render thread. Sufficient with VSync |

---

## Text Rendering

| Decision | Rationale |
|----------|-----------|
| Build font fallback chain | SkiaSharp doesn't auto-fallback. Required for emoji + multi-script text |
| Three-level caching | MeasurementCache (full layout), GlyphCache (shaped runs), FontFallbackCache (codepoint→font). Text is the hot path |
| ICU4N for segmentation | Full Unicode algorithm support. Needed for correct cursor movement, selection, line breaking |
| HarfBuzz for shaping | Industry standard. Handles ligatures, kerning, complex scripts |
| **Left-to-right text takes the plain path unless it can need BiDi** (2026-10-06) | Any char at or above U+0590 used to send its text down the BiDi path — an em dash, an arrow, a check mark, CJK — at twice the time and memory of the plain path for the same labels with a hyphen. Now only text that can need the BiDi path takes it: a char that can be right-to-left or steers direction, or one that can join its neighbours into one user-perceived character (surrogates, marks, joiners and variation selectors, Hangul jamo, format chars, separators, unassigned), which the plain path's cuts between chars would split. Broken into lines the two paths lay the rest out the same to the bit, except that the BiDi path, adding up break segments shaped alone, broke some lines that fit (Noto Sans CJK on Fedora, letter spacing) — the plain path keeps them. Truncated, the text now truncates the way Latin text always has. `PlainPathEquivalenceTests`, `BidiRoutingTests`; `PlainPathForLtr = false` keeps the old routing as the reference. `text/create 2,000 unique labels` 8.6 → 4.9 ms, 14.9 → 7.6 MB |
| **A TextArea finds each line break from a guess at a line's length** (2026-10-06) | Wrapping a line measured the whole rest of it and then bisected all of it, measuring prefixes up to the line's length for every line it wrapped to — a 1,700-character paragraph was shaped some 150,000 characters' worth, and opening a 900-line document took 30 ms and 41 MB. The search now starts where the line should end, from the width of the text so far, and settles between a probe that fits and one that does not: about three measurements of a line's length per wrapped line (31.6 → 8.5 ms, 41 → 13.5 MB). It counts grapheme clusters, because a cut inside one measures nonsense — half of 👩‍💻 draws as a woman and a laptop, wider than the whole — so over clusters, and only there, more of a line never measures narrower; a line can no longer be broken inside a cluster either. A line that fits is measured once, whole, as before, and a line of plain characters skips the cluster walk. `TextAreaWrapTests` holds it to every whole-cluster prefix measured, with real fonts |
| **A TextArea reads a line's widths off one table of its prefixes** (2026-10-06) | Each of the three or so prefixes the break search measured was a new string, laid out whole: itemized, shaped, a single-line layout built and cached, the cache filled with strings nobody would draw. `IRenderContext.MeasureTextPrefixes` hands back the widths of every prefix of a string at once — `TextPipeline.MeasurePrefixes`, the table one-line truncation already used, itemized once with the word cache's shapes and the running sums laid out the way a measurement adds them, so each width is `MeasureText` of that prefix to the bit. The search asks for one per wrapped line, half as long again as its first probe. A prefix is a paragraph of its own, so one that stops short of the line's kana or Hangul can draw its Han in another face: those are laid out the long way. Text on the BiDi path, or with a newline in it, gets no table (null, also the default for other contexts), and its prefixes are measured one at a time as before. A table is built where the old probes found the pipeline's caches warm, though: every keystroke wraps every line again, and typing in a document of long paragraphs went 1.0 → 3.1 ms. So the TextArea remembers where each long line broke, by its text, for the same width, style, render context and UI culture, keeping only the lines there are now; an edit searches the line it changed (0.80 ms, below the 1.0 it was). (Until 2026-10-12: the area now keeps its rows by line, and the table by text went, below.) Lines that fit were not kept — measuring one whole was a hit in the pipeline's cache (until 2026-10-10: the area keeps their widths now, below). `TextPrefixWidthsTests` (every prefix of a corpus, HarfBuzz and system fonts, five styles), `PrefixWidthsTests` (faces of different widths per Han context), `TextAreaWrapTests` (a plain-path corpus, letter-spaced too; 80 edits under changing widths and styles). `text/open a long document in a TextArea` 8.3 → 4.6 ms, 13.5 → 7.1 MB; `input/type in a wrapped 900-line TextArea` 1.0 → 0.8 ms, 0.93 → 0.49 MB |
| **The text caches are bounded by bytes, not only by entries** (2026-10-09) | An application keeps one `TextPipeline` for its whole life, so what its caches hold outlives the text that filled them, and an entry count bounded little: a label's shaping keeps ~0.5 KB alive, a long line's 16 bytes a glyph more, and 16,384 shapings or 8,192 words of any length could stay. Once closed, a CSV file of 1,000-character lines without spaces in a `TextArea` left 23 MB of "words" behind; a 5,000-block document in the rich text editor 8.8 MB, mostly laid-out paragraphs. The shape, word and layout caches now also stop at 24 (8 since 2026-10-10), 4 (16, and 32,768 entries, since plan 17 round 14) and 4 MB of estimated bytes (16 a glyph, 2 to 4 a character, a few hundred an entry: within 6 % of what full collections measure), least recently used out first: the CSV leaves 4.2 MB, the rich text document 4.5. An entry counts for at most half a bound, so a whole document laid out in one label stays cached beside the labels drawn around it instead of pushing them out, and being pushed out, every frame. The shape cache's bound is as large as it is because a `TextArea` measures every line that fits again on each keystroke and finds it there: it holds 16,384 lines of 55 characters, the count's worth. At 8 MB, typing in a 10,000-line JSON document went from 2 to 26 ms a keystroke, and opening the suite's 19,000-line JSON response again from 7.5 to 8.7 ms. So a document of short lines still leaves its shapings (19,000 lines of JSON: 22 MB) until something else takes their place; once a `TextArea` keeps its own line widths, the bound can come down to ~8 MB. It did (2026-10-10, row above): 8 MB, where every perf-suite row finds what it found at 24, and 4 MB was too small (the 5,000-block rich text document took twice as long to open). A 19,000-line JSON document closed now leaves 4.3 MB behind (9.6 before), TODO.md 2.5 (4.0), a 20,000-line log scrolled through from top to bottom 11.3 (26.8); a JSON document scrolled through keeps its lines' shapes, under the bound, and their widths: 11.3 MB (9.8). Longer lines that fit get fewer entries than before: typing stays fast (3–7 ms a keystroke) up to ~7,000 lines of 150 characters, and takes 31–77 ms from 8,000 (16,384 before). Every perf-suite row finds what it found before in all three caches (hits and misses counted per row), Junction and Vesper Commander use under 2 % of the bounds, and no suite row is slower (the NativeAOT `grid/` rows move ±10 % with a never-run method added). The BiDi/styled memos are still bounded by entries only: 15 MB after a 5,000-block rich text document is opened twice and resized (by bytes too since 2026-10-12, row below). `CacheBoundTests`, `LruCacheTests` |
| **A TextArea keeps each line's width, and asks for a width, not a layout** (2026-10-10) | A TextArea works its line starts out again on every edit and every resize, and of a line that fits it needs one number, its width. It got it by laying the line out (`MeasureText`), so every line of a document it opened was shaped whole and kept in the shape cache, drawn or not (a 19,000-line JSON response: ~4,500 new entries, ~9 MB), and that cache was each keystroke's store of line widths, which is why it was 24 MB. Now the area keeps the width of each hard line, 4 bytes a line, and carries the widths to an edited text: the old text and the new are compared from each end, the hard lines inside the part they start with alike keep their numbers, those inside the part they end with alike move by the change in line count, and only the lines between are measured; another style's metrics, render context or UI culture forgets them all. A width it does not have it asks for with `IRenderContext.MeasureTextWidth(ReadOnlySpan<char>, style)` — by default `MeasureText(…).Width` — which the pipeline answers by adding the line's words up as the shaping does (`MeasureString`): the layout's width to the bit, nothing shaped whole, nothing kept but the number. Text on the BiDi path or with a newline in it is still laid out; since 2026-10-11 the width of BiDi text is kept as well, under its paragraph direction (the space in "a ב c" sides with the Latin in a left-to-right paragraph and with the Hebrew in a right-to-left one, and measures as its run does), because a caret or a selection on a line of emoji or marks asks for the widths of the same prefixes of a run on every frame (`TextPrefixMeasurer`, handed the run's text and a length, which a Skia context answers with `MeasureTextWidth` over a span of it: no string cut per boundary). Lines repeat — a JSON response's `"draft": false,`, most of the response to a request sent again — and finding one is cheaper than adding its words up, so the pipeline keeps widths too (4 MB, ~180 bytes and 2 a character an entry, looked up by a span of the document): every width while there is room, then only a line measured lately, because putting every line of a long document into a full cache to push another out cost the lines that never repeat more than it saved (a 900-line document of prose opened 9 % slower than with no width cache, 3 % with the rule; the 19,000-line JSON response 12 %, then 24 %, faster). `text/open highlighted JSON in a TextArea` 7.95 → 6.26 ms JIT (−21 %), 9.79 → 7.87 NativeAOT (−20 %), 6,599 → 1,903 KB (−71 %); a long document −8 %/−10 %, −26 % KB; typing in a 2,000-line TextArea −22 %/−23 %, 465 → 222 KB; undo-redo −28 %/−24 %, 477 → 233 KB; typing in a wrapped document −10 %/−5 %. Meridian, ten JSON responses of 18,884 lines in a row, some sent again: the frames that show the second to the tenth 24.9 → 7.3 MB, 131–142 → 119 ms (the first, 12.4 → 5.8 MB). Typing in a 10,000-line JSON document no longer depends on the shape cache: 1.6 ms a keystroke at any bound (it was 25 ms at 8 MB). A line is shaped when first drawn instead: a wheel step through the JSON response that draws new lines allocates 3.4 KB more. The area also draws the line strings it cut last frame while its line starts stand, and gives the caret and the selection the same strings: a repaint — a caret blink, a search tint — cut every line on screen again (~3 KB a frame over a screen of JSON) and allocates nothing now. `TextWidthTests` (a corpus of Latin, digits, tabs, letter spacing, Han with and without kana, emoji, right-to-left, a newline: bit-equal to the layout, found or measured), `TextAreaLineWidthTests` (what an edit measures; 600 random edits, every kept width its own line's, line starts a fresh area's), `CacheBoundTests`; line starts identical to the old code's for every list the perf suite and the Headless, Meridian, Vesper Commander and Junction suites computed (2.0 M lines, a scratch audit). Since 2026-10-12 the same comparison also says which lines' rows an edit keeps (row below). |
| **A TextArea edit wraps again only the lines it touched** (2026-10-12) | Every edit worked all of a document's line starts out again: a new list of every row, each line checked against its kept width, and each long line's breaks looked up by its text in a table of the last pass's — a second copy of the document's wrapped lines, made anew on every keystroke (8.3 MB held while a wrapped 20,000-line log was open; 2.4 of the 8.6 MB a keystroke allocated there). The area now keeps its list and patches it in place: the hard lines before and after the edit are the ones whose widths it keeps (the old text and the new compared from each end, above), the rows of those before it stay, those after it move by the characters the edit added or took away, and only the lines between are wrapped; what was drawn from the list is tied to a version of it, not to the list. A line's breaks depend on its text, the width, the style's metrics, the render context and the UI culture alone, which the break search now makes true: it starts every line from the same guess at a character's width, where it started from the lines above, and a longer prefix does not always measure wider (Arabic joining forms, kerning), so the old code broke an edited Arabic line at a 19-pixel width where a fresh area did not. When many rows are replaced at once — a new text whose ends differ, as a response sent again with a time at its top and bottom, a file read again — the lines that replace them are compared with the replaced lines in order, and looked up by the hash of their text after eight misses (hashing every line first cost 1.5 ms of a 6 ms pass), and the rows of one found are moved instead of searched; without that, showing the log again took 91 ms instead of 6. Typing in the log: 8,777 → 6,353 KB a keystroke (the rest is the new 6.3 MB string), 4.9 → 2.1 ms JIT, 5.0 → 2.4 NativeAOT; in a 19,000-line JSON document 981 → 724 KB, 0.92 → 0.77 ms JIT, 0.75 → 0.62 AOT; the log shown again with new ends 5.7 → 2.2 ms JIT, 4.2 → 2.3 AOT, opened 72.1 → 62.7 MB allocated, held while open 8.63 → 0.34 MB. Perf suite: typing in 2,000 lines 221.8 → 205.6 KB (−7 %, −5 % JIT / −2 % AOT on the minimum), in a wrapped 900-line document 291.5 → 268.2 (−8 %, −7 % / −3 %), undo-redo 225.1 → 207.8 (−8 %, −7 % / −4 %); a long document opened 1,439 → 1,373 KB, its time within −1…+3 % JIT and +3.5 % on NativeAOT, where `richtext/open`, which runs none of this, moved +4 % in the same runs. `TextAreaEditWrapTests` (1,500 random edits — typing, Enter, Backspace, Delete, selections typed over, pastes of several lines, undo and redo, new texts from the parent, widths, font sizes and fonts changing — over surrogates, ZWJ, flags, VS16, CJK, Hangul, Hebrew, Arabic, marks, Thai, Devanagari, soft hyphens, tabs and CRLF, each against a fresh area's list; 30,000 more in a soak), `TextAreaLineWidthTests` (an edit measures only its lines, a keystroke's bytes do not grow with the document, new ends and lines in another order are found again); line starts identical to a fresh area's for every list the perf suite and the Core, Headless, Meridian, Vesper Commander and Junction suites computed (10.7 M lines, 2,099 of the lists patched, a scratch audit). |
| **The BiDi and styled memos are bounded by bytes too** (2026-10-12) | What the BiDi and styled paths keep of a string between widths — its entry (levels, breaks, segment widths, the line of the whole text) and the lines it was cut into — was bounded by counts alone (4,096 entries, 4,096 lines, 16,384 widths), and a remembered width's or line's key held its entry, so an entry the cache had let go stayed alive as long as any of its ranges did. Paragraphs of 2,000 characters, Hebrew mixed with Latin, laid out at a few widths left 64.7 MB in the pipeline after their texts were gone; styled ones 45.2 MB; 400-character ones 32.9. Entries and lines now also count the bytes they keep (`MemoBytes`, `LineBytes`: within 3 % and 5 % of what full collections measure, for paragraphs of 400 and 2,000 characters and labels, BiDi and styled, ellipsized or not; an entry that gets the line of its whole text later is weighed again, `LruCache.Reweigh`), up to 10 and 12 MB, and a range names its entry by a number, keeping nothing of it (after the last number every entry, width and line goes and the numbers start over). The same three cases now leave 26.5, 22.1 and 26.0 MB, the memos at their bounds and the rest the other caches. The bounds sit above what real use fills, because what is kept is used again: the perf suite's 5,000-block document, opened twice and resized, fills both counts with 6.8 and 8.4 MB as weighed, and opens again as before (31.18 MB allocated, the same); an 8 MB bound on the lines already let 337 of them go. A width stays count-bounded: ~100 bytes with its key, 1.6 MB at most. Perf suite: 0 slower, 0 faster; `text/styled ellipsis 1,000 labels resize` 1,906 → 1,861 KB (−2 %, the smaller keys), every other row within its run-to-run allocation. `CacheBoundTests` (the bounds hold and are what stops; weights at least the text, levels and glyphs kept; an entry let go is collected though its lines stay; labels laid out again shape nothing; numbers that start over find nothing old), `LruCacheTests` (reweighing). |
| **A TextArea's break search reads a range of the document, in scratch the pipeline keeps** (2026-10-24) | Each wrapped line's break search asked for a table of its prefix widths (row of 2026-10-06 above), and each table was a string cut from the document, an exact copy of its segments, an array of its runs and the two objects holding them: nearly all a wrapped document's line pass allocated — 1.3 MB a step of a resize drag over the perf suite's 900-line notes file, 65.8 MB to open a 20,000-line log of 160-character lines, 69.2 MB a step to resize it. `IRenderContext.MeasureTextPrefixes(text, start, length, style)` now takes the range, and the pipeline answers with a view built in lists it keeps, good until the next call into it that measures, lays out or draws text (the default still measures a substring, so other contexts keep their answers). The range is itemized as the substring would be — a span of the text, looking ahead no further than its end (a `#` before a variation selector it does not reach stays text), its Han characters in the face its own kana or Hangul call for — so every width is the substring table's to the bit; a prefix that stops short of the range's kana is still laid out the long way, and the view survives that call into the pipeline. The next call lets go of the document. `FontItemizer` reports runs as ranges to a sink, so the durable tables (truncation) no longer cut a string per run either. A wrap's last line had such a table too, made for the one search for its cut and then dropped; since 2026-10-25 it is filled into the lists the pipeline keeps and read from there, itemized as before (`text/wrap` 481 → 397 KB a step, −17 %; `richtext/open` and `richtext/resize` −12 %; `ParagraphAllocationTests`). Allocated: `text/resize a wrapped TextArea` 1,028 → 19 KB a step (−98 %), `text/open a long document in a TextArea` 1,373 → 372 KB (−73 %), typing in a wrapped 900-line document −5 %; the 20,000-line log opened 65.9 → 6.7 MB, resized 69.2 → 6.3 MB a step (the rest is its unique words, shaped again at each width). On the minimum the resize −4 % JIT and −5 % NativeAOT, the long document −1 % and −4 %, no row slower. `PrefixWidthsTests` (ranges against their substrings, faces per Han context, a view used after the next call throws, survives its own long-way layout, allocates nothing, lets go of its text), `TextPrefixWidthsTests` (random ranges of random documents with real fonts, fallback faces and emoji, cut before a variation selector: every prefix bit-equal to its substring laid out), `TextAreaWrapTests` (a re-wrap at a new width allocates nothing; the reference line starts as before) |
| **A TextArea takes a line of printable ASCII in a proven monospace face as fitting by its count, and breaks a longer one by its count** (2026-10-24, approved by the user 2026-10-13; breaks 2026-11-09, under the same approval) | To wrap, a TextArea needs to know which hard lines fit, and it measured every line it had no width for — all of them when a document opens: a 19,000-line JSON response measured 18,887 lines (every one fitting) and kept their widths in a 4 MB cache. Junction's diff heights and Vesper Commander's comparison already answered "does it fit" by arithmetic in a monospace face, with a weaker proof. Now `IRenderContext.MonospaceAsciiAdvance(style)` (default 0) gives the advance every printable ASCII character (U+0020–U+007E) has in the style's face at its size when the pipeline has proven it with the shaper, once per face and size: the face has its own glyph for all 95 (none falls back to another face), each shaped alone is one glyph of that advance, and every ordered pair of them side by side (a de Bruijn sequence of order 2, 9,026 characters, shaped in pieces of 256 so the shaper's float pen stays exact — whole, at 13.5 px, it rounded advances by 1/256 px) is one glyph a character of that advance, to within 1/4096 of it, below any face's least kern of one unit of its em. No letter spacing. The area asks once a pass, so a face registered since, a theme or a font size change is proven again, and takes a line of those characters as fitting, unmeasured, when one character more would fit: n of them measure n times the advance, give or take float rounding, which a character's room covers. A tab, a carriage return, any other character, or a line that fits by less than a character is measured as before, and the rows are the measured path's (`FitsByCount = false`, internal, is that reference). The approved risk — a face kerning ASCII past one advance across a line would draw it clipped — is closed for pairs by the proof. JSON open 2,126 → 318 KB (−85 %) on the first open, kept after closing 4.38 → 0.17 MB (−96 %); TODO.md 1,805 → 1,282 KB, kept 2.66 → 1.52 MB. Perf suite: `text/open highlighted JSON in a TextArea` 6.23 → 0.57 ms JIT (−91 %), 8.02 → 0.73 NativeAOT, 1,902 → 270 KB; a wheel step through it draws lines whose words were not shaped at the open, 7.9 → 9.6 KB (time +2 %); no row slower. The proof costs ~0.5 ms and 219 KB once per face and size. **Breaking by count** (2026-11-09, plan 17 round 9 step 6): a line too long to fit still built a table of prefix widths over about a row and a half for every row it wrapped to, and shaped each word its probes cut — a 1 MB minified script wrapped at 703 px, 63.6 MB for its 12,525 rows. Now a row breaks at n = floor(width / advance) characters, walked back to the last space as the search walks, when the n + 1 characters that settle it are all printable ASCII (one scan a row, so a line with a `é` far along still breaks its ASCII rows by count) and the width is not within the proof's rounding of a multiple of the advance — (n + 1) × advance / 4096 and a thousandth of a pixel for float noise, either side — nor under one advance (the search's one-character floor) nor NaN; any other row is searched as before. The rows are the measured path's: 11 corpus runs (1 MB of HTML as received, pretty and on one line, a 173 KB page as received and on one line, 1 MB of JSON, a 1 MB minified bundle, TODO.md in Consolas and in Cascadia Mono, DECISIONS.md, the ledger archive at 11.5 px), 216–396 widths each — random from 40 to 1,400 px and 196 within ±0.0001–0.01 px of multiples of the advance, each wrapped for itself (`GetLineStarts` hands back its rows for any width within half a pixel of theirs, so a sweep that does not forget them compares one width seven times) — 37 M rows, 0 widths differ. Bytes for `area.Text = body` and one frame (headless 1440 × 900, the response pane 703 px; JIT, NativeAOT within 0.3 %), cold / warm: Meridian's 1 MB HTML as received (Consolas 12) 8,104.5 → 329.7 KB (−96 %) / 6,862.7 → 181.5, pretty 6,524.4 → 378.1 / 5,274.0 → 235.3, on one line 9,307.7 → 276.8 / 8,015.1 → 150.3; Junction's 1 MB minified bundle (Cascadia Mono 13) 63,637.0 → 360.5 (−99.4 %) / 62,501.2 → 145.9; 1 MB of docfx's index.json 11,821.5 → 5,084.9 (−57 %) / 9,854.2 → 3,074.0 — 74 % of its characters are on 110 lines with something outside ASCII, whose rows holding it are searched; TODO.md 2,652.5 → 1,987.2 (−25 %), warm 24.2 unchanged. The words of a row are shaped when it is first drawn now: the first 20 wheel notches after the open 6.9 → 7.2 KB a notch (HTML), 19.0 → 22.5 (bundle), 8.8 → 11.9 (HTML on one line), 7.9 → 26.1 for an 83 KB page on one line (+363 KB over 20 notches against −1,655 KB at the open); JSON 15.1 → 14.5. Perf suite: `text/open a minified file in a monospace TextArea` (256 K characters on one line, Cascadia Mono 13) 26.39 → 1.02 ms JIT (−96 %), 28.62 → 1.05 NativeAOT, 9,016 → 38 KB; every other text row the same. Layout dumps unchanged (48,000 layouts 7A18AF8DE8E05271, 240,000 F09E9038726E4BD6 laid out late and on the reference path): the pipeline is untouched. `MonospaceAsciiTests` (a proportional face, one character of another width, a kerned pair, a pair kerned by one unit in 512, a ligature, a missing glyph, letter spacing: no advance; float noise of a millionth: proven; once per face and size; the pieces hold every pair), `MonospaceAsciiAdvanceTests` (the platform's monospace faces at 12, 13.3, 13.5, 10.67 px and bold proven, sans-serif and serif not, 2,000 random code lines each never past their count and one), `TextAreaAsciiFitsTests` (what is measured: a line with a character to spare not, exactly the width, a tab, `é`, a carriage return yes; a narrower width measures a line skipped before; rows equal to the reference at character edges), `TextAreaFitsByCountTests` (real fonts: rows at 48 widths on and a hair either side of character edges, each wrapped for itself, and pinned-font frames with the caret and a selection, identical to the measured path; long lines in the platform's monospace face at 12, 13, 13.33 and 10.67 px and Consolas at 96 widths each, on and within ±0.0001–0.01 px of multiples of the advance; their pinned frames with clicks on wrapped rows, a selection and find highlights; a 100,000-character line wrapped by count allocates 16 KB where the search's 1,074 KB), `TextAreaBreakByCountTests` (between multiples nothing is measured, on and a hair from one the search runs, the rows the reference's; an `é` anywhere in a row's first n + 1 sends it to the search, one after them does not; NaN, zero, negative and sub-character widths never break by count and wrap as the reference does) |
| **A TextArea places a row's characters for a reader with one ask of the render context** (2026-10-25) | With a reader reading, every keystroke makes the area's accessible text from the layout, with where each character of the rows on screen (and one either side) is drawn. It asked `TextCaretX` once a character, and each ask cut the row's string again while a keystroke's rows were not drawn yet and looked the row's layout up again, hashing the row: O(rows × length²) a key. The row's string is now cut once, and `IRenderContext.TextCaretXs(lineText, style, xs)` (API addition, a default member that asks `TextCaretX` for each offset) fills every boundary of it; Skia finds the line and its prefix measurer once and answers each boundary with `CaretXAt`, exactly what `TextCaretX` gives, so a row costs its length. The row's first boundary stays 0, as it was. `a11y/type in a 2,000-line TextArea, a reader reading, bridge on` 704 → 309 KB a key (−56 %) and 0.746–0.764 → 0.561–0.566 ms (−25 %; the string cut once alone: 0.712–0.722 ms). `TextCaretXsTests` (every boundary of plain, spaced, monospace, emoji, combining, ligature, Han, right-to-left and empty lines in six styles bit-equal to `TextCaretX`), `TextAreaTextPatternTests` (every character box on screen bit-equal to the one-at-a-time answer, for each corpus), `TextAreaCaretXsTests` (one ask a row, none a character) |
| **A run of several words makes its glyph array when its glyphs are first read** (2026-10-25) | Most text laid out is never drawn: the lines of a paragraph off screen, the single line the shape cache keeps of a text that wraps, the layouts at every width a resize drag passes through. Each run of several words still got its glyph array, put together from the word cache's shapes, when it was laid out, and those arrays were 59 % of what wrapping 150 paragraphs allocated a step, 37 % of opening a 5,000-block rich text document and most of what that document kept. Such a run now keeps its width and glyph count (the caches weigh it by the count) and makes its array the first time `ShapedRun.Glyphs` is read, from the same words looked up again — shaped again if the word cache let one go — added up in the same order, so the array is the one it would have had, to the bit. The run stays 56 bytes: one field holds the array or the pipeline that makes it, and the count fits 16 bits in room the other fields leave (a run of more glyphs, or a letter-spaced one, makes its array at once). The glyphs are read on the thread that lays the text out, as the pipeline is used: drawing, the caret, hit-test and selection mapping, and the accessible text's character boxes (made on the UI thread, their numbers copied for the bridges' threads) all are. `ComposeGlyphsWhenRead = false` (internal) is the reference. Allocated per step: `text/wrap` 1,367 → 544 KB (−60 %), `text/ellipsis` 1,844 → 740 (−60 %), `richtext/open` 9,259 → 5,737 (−38 %), `richtext/resize` 2,016 → 1,207 (−40 %), `text/create` 4,200 → 3,332 (−21 %), cards −20 %, the multi-font, styled and BiDi rows −5…−24 %; on the minimum `richtext/open` −11 % JIT / −10 % NativeAOT, wrap −7 / −8 %, ellipsis −8 / −7 %, `richtext/resize` −7 / −7 %, cards −5 / −5 %; no row slower. Held: the 5,000-block document open 24.8 → 10.6 MB, after it closes 10.5 → 4.0; 150 paragraphs resized through 40 widths 1.70 → 0.82. A line drawn for the first time pays its words' lookups again and its array there, so a step that scrolls new lines into view allocates more (the selectable viewer wheel 2.7 → 10.5 KB, `richtext/wheel` 1.3 → 8.3, `scroll/jump` over 5,000 laid-out rows 2.4 → 9.8 KB, its minimum +6 %, median −1 % JIT / +5 % NativeAOT) and a session never more: the 5,000 rows mounted 35.1 → 34.4 MB and 35.1 once every row has been drawn; the document opened and wheeled to its end 41.8 → 38.5 MB; Junction headless (80 long commits stepped through, resize drags) 13.0 → 12.3 MB, held 41.0 → 40.3. `GlyphsOnFirstReadTests` (Text: no array until read, the caches' weights included; the reference's arrays to the bit after the word cache is flushed; a run 56 bytes; Skia: the same with HarfBuzz, styled spans, BiDi, emoji, fallback faces, ellipsis and line limits), `WordShapeLookupTests`; 20,000 layouts bit-identical to the old build's (a scratch dump: 498 k runs, 10.5 M glyphs, half read after a flush); 180 headless frames of the text rows identical |
| **A line, an ellipsis and a measure cut one string or none** (2026-10-27) | A line was cut out of its paragraph as a string, cut again without its trailing space, and each of several font runs cut out of that. An ellipsized line cut its prefix out, then joined it to the mark. A measure cut its range out and itemized that string, which cut each of several runs out again. And truncation handed each layout path's line builder over as a lambda: a closure and a delegate on every layout with Ellipsis, truncated or not. Lines and measures now itemize ranges of the text (`ItemizeRange`): a line cuts out only the strings its shaped runs keep, and a measure none (`MeasureRange`, `MeasureString` of the range to the bit). The ellipsized line is the prefix and the mark in one `string.Concat`. Truncation is a test of the last line (`TruncatedTail`) and its replacement (`WithLastLine`), with the builder called between them. Allocation per step, JIT and NativeAOT alike: `text/multi-font ellipsis` −38 %, `text/ellipsis` −27 %, `text/wrap` −26 %, `text/styled ellipsis` −20 %, `text/spans bold` −18 %, the BiDi ellipsis rows −11…−15 %, typing in a 600-span paragraph −13 %; time flat. Layouts the same to the bit (a scratch dump of 48,000 layouts, and two of 240,000, one on the reference path). Tests: `ParagraphAllocationTests`, `WordShapeLookupTests.MeasureRange_*` |
| **Text put into a rich text block is joined to it in one pass** (2026-10-27) | Typing or a one-block paste sliced the block at the caret and joined it around the new text: two slices and two appends, four strings and four span builders a key, each copied out and the slices' grown by doubling, 6.4 times the bytes of the block's spans. The text is now one `string.Concat` of the head, the new text and the tail, and the spans one pass (`RichSpans.Insert`) that adds the same spans in the same order, merged as `Add` merges them, into an array made at their number by a counting pass first. The block comes back the same, text, spans and identity (itself when nothing is put in at its end, a copy otherwise), as 20,000 random inserts against the old slices and joins show. Typing in a paragraph of 600 spans 514.8 → 327.9 KB a key (−36 %), JIT and NativeAOT; time flat. Tests: `RichInsertTests` |
| **Find hands a TextArea its matches as a layer of highlights** (2026-10-27, API addition approved by the user the same day) | Meridian's response and Junction's Files view tinted their find matches by merging them into the TextArea's syntax spans: a copy of every span of the document, the matches added, the list sorted, on every find key and every Enter — Junction on every repaint of the pane while a search had matches — and the area indexed the new list again. Over a 2,000-line JSON response that was 1,529 KB a key, in arrays big enough for the large-object heap: a gen-2 collection every key (98,004 lines: 14.5 MB, the app's own note). `TextAreaElement.Highlights` (`IReadOnlyList<TextHighlight>`, a range and a background, 12 bytes where a span is 40) is a layer of its own: the apps hand it their matches and the area the same spans as before, and the area merges the two for each row it draws, each found from its own index of running ends, a highlight as a background-only span after a span that starts where it does. A find key now costs a highlight a match and an index of them; another list draws the area again and lays nothing out, the same list again costs nothing. A highlight never changes the text's colour, which needed one change to the renderer: a span of transparent colour no longer paints the text it covers in the element's colour where spans overlap (a match that started with a token, as an unstable sort put it, or ran into the next one painted those characters in the editor's colour); lists that do not overlap — every label's and field's — draw as before. Readers are not told about highlights (they were not about the merged tints either). Junction works its line starts out once per file, with the text (they were not made again per build, as the survey thought: a memo on the file's lines held; but a selection in a file no search had matched in yet was read against the starts of the file searched before), and keeps its tints between repaints. Headless walks, a key and its two frames, idle-gated, before and after alternated twice, JIT / NativeAOT, minimum ms: Meridian, find typing over a 2,000-line JSON response 1,529 → 132 KB (−91 %), 3.01 → 2.25 / 3.09 → 1.87 ms; Enter 1,458 → 65 KB (−96 %), 2.91 → 1.66 / 3.20 → 1.76; over a 19,000-line one find 14,009 → 730 KB (−95 %), 11.6 → 3.0 / 14.1 → 3.4 ms, Enter 13,414 → 172 KB (−99 %), 14.0 → 1.7 / 16.4 → 1.8; gen-2 collections per 240 keys 24–78 → 0. Junction's Files view, a 6,000-line C# file with 59,000 spans: find 7,089 → 145 KB (−98 %), 7.3 → 2.7 / 8.4 → 2.9 ms; Enter 7,023 → 80 KB, 8.4 → 3.7 / 9.6 → 3.8; a repaint with find open 7,140 → 186 KB, 6.7 → 1.8 / 7.6 → 2.0. With a reader's bridge the same. A key still lays out once, as before: the find bar's row (its count); the body lays nothing out, works out no line starts, shapes nothing and indexes no span. Perf suite rows added: `text/find typing in highlighted JSON in a TextArea` and `text/find Enter in highlighted JSON in a TextArea` 0.725 → 0.460 ms JIT, 0.791 → 0.489 NativeAOT, 333 → 54 KB a key; Enter 0.657 → 0.391 and 0.708 → 0.397 ms, 305 → 26 KB; no row slower in both runs. Pixels: the suite's frames A/B identical; the apps' find scenes identical but where a match starts with a token or runs into one, now in the token's colour. `TextAreaHighlightLineTests` (each row's list the merged list's slice, over random overlapping spans and highlights; a new list reads no span but the row's, the same list is not indexed again; allocation-free), `TextAreaHighlightTests` (pixels equal to the merged tints for seven kinds of match, a selection, light and dark; a find step lays nothing out, works out no line starts, shapes nothing), `SkiaTextSpanRenderTests` (a transparent span over coloured ones leaves their colour; beside them draws as no span), and the apps' find tests on the layer |
| **A line makes its runs the first time they are read** (2026-11-02) | Most lines laid out are never drawn: of the 450 a step of a resize drag over 150 paragraphs breaks, 36 are; of the 984 a step over 1,000 truncated labels, 38. Each still got its run strings, run objects and the list of them when it was laid out. A line on the plain or the styled path now keeps its width, metrics and extent, measured and not shaped (`MeasureRuns` adds up what shaping would, to the bit; a styled line walks its pieces once to measure and once to shape, the same walk), and makes its runs the first time `TextLine.Runs` is read, from a `LineSource` the lines of a layout share: the text and, styled, a copy of its metric spans, the list handed in may be filled again. The style, the Han context and the UI culture the faces were chosen in are one `LineStyle` for all the lines of a style: a style is ~60 bytes, a third of what a line saves. The line stays 56 bytes: one field holds the runs, the source, or the remembered line a copy shares them with. An ellipsized line is measured from its characters on the stack and joins its prefix to the mark only when read. The caches weigh a line as if its runs were made (a weight cannot grow later), and a remembered line counts once for the text it keeps alive. Read on the UI thread, as `ShapedRun.Glyphs`. Declined: a line on the BiDi path makes its runs at once (a right-to-left run is measured by shaping it), and so does the first layout of a styled paragraph with more than 32 spans: typing in a paragraph of 600 spans lays a new string out each key, mostly on screen, and the copy and second walk took it from 2.33 to 2.59 ms a key; at its later widths the entry's copy is used. Allocated per step, JIT and NativeAOT alike: `text/wrap` 221 → 67 KB (−70 %), `text/multi-font ellipsis` 1,337 → 414 (−69 %), `text/ellipsis` 398 → 172 (−57 %), `text/styled wrap` 155 → 81 (−48 %), `layout/shrink 300 overfull rows` −38 %, `text/spans bold` −35 %, `text/styled ellipsis` −34 %, `richtext/resize` 899 → 699 (−22 %), `richtext/open` 4,331 → 3,480 (−20 %), cards −5 %; time 0 slower, 0 faster at 10 % (multi-font ellipsis −5 % JIT / −7 % NativeAOT, `richtext/open` −6 % NativeAOT). Held: the 5,000-block document open 10.5 → 8.1 MB, after it closes 4.0 → 3.4. A line drawn for the first time itemizes and looks its words up again, so a step that scrolls laid-out lines into view allocates more (`richtext/wheel` 6.3 → 8.0 KB, a table's 0.1 → 1.1), and a whole session in which every line is drawn (open, wheel through, resize, wheel back) costs 1–3 % more time and up to 1 % more bytes (a list of labels +1.3 % / +0.8 %, styled paragraphs +2.6 % / −25 %, a rich text document +1.2 % / −10 %); one that leaves lines undrawn costs a quarter to a half fewer bytes. `ComposeRunsWhenRead = false` (internal) is the reference. `RunsOnFirstReadTests` (Text and Skia), `ParagraphAllocationTests`, `CacheBoundTests`; the 48,000-layout dump and two of 240,000 the same to the bit, read at once and after 300 more layouts |
| **A wrapped layout is kept for the widths that break it into the same lines** (2026-11-15) | A resize drag lays every wrapped paragraph of a view out again at each width it passes, and nearly every paragraph keeps its lines from one width to the next. Vesper Commander's wrapped reader asks every row's height again at each step (`TextMeasure.MeasureWrapped`): over this repository's 602,000-character ledger archive that was 1,683 layouts, a million characters itemized and 2.2 MB a 1 px step, as the 8 MB shape cache could not hold the archive's shapings and made them all again each step. The layout cache is keyed by the exact width, so a width a pixel away found nothing. A wrapped plain layout is now kept with the widths at which the break pass takes every decision it took. Each test of a measured width against the box (a line's segments with the next one, a segment alone, a prefix of a word cut by character, the last line before its table) notes the widest that fitted and the narrowest that did not (`Over`, `Within`); at any width in between every test comes out the same over the same widths, so the lines are the same to the bit. The range ends below the text's own width, from which it is one line: segments measured apart can add up to more than the text shaped whole. The layout is kept by text and style, not width (one range a paragraph, the latest), and asked before the shape cache, so a kept paragraph is not shaped again. Size.Width is not the bound: it leaves out a line's trailing space and the last line's cut by character, and differed from a fresh layout in 1–179 rows a 1 px step of the real documents. Only plain text clipped: truncation reads the width again, and the styled and BiDi paths have break passes of their own (not done). The key keeps its hash, so a miss hashes a long paragraph once more and not four times, and `LruCache.Put` gives a replaced entry's node to the new one (a miss replaces an entry: +30 KB a full-width resize before). Bounded like the layout cache, by entries (4,096) and estimated bytes (16 MB: the archive's wraps count 5.8 MB at 1,440 px and 10.4 MB at 724 px; what a paragraph not drawn really keeps is far less, its lines measured and not shaped). Vesper's reader, NativeAOT, headless, alternated twice and idle-gated, 1 frame a step, UI-thread KB and time a 1 px step: the archive 2,181 → 44 KB, 21.9 / 20.8 → 3.6 / 3.6 ms; README.zh-CN 133 → 31 KB, 5.4 / 5.2 → 3.0 / 3.0 ms; README.ja 126 → 58 KB, 4.4 / 4.3 → 2.8 / 2.8 ms; TODO.md 19.6 → 13.8 KB, 2.19 / 2.09 → 2.02 / 1.93 ms; a 4 px step 2,187 → 111 KB (archive), 138 → 69 (zh). A real window on the 4K at 150 %, 1 physical px a step: the archive 2,179 → 35 KB, 21.5 / 21.1 → 2.9 / 2.6 ms; zh 131 → 24 KB, 5.4 / 5.5 → 2.6 / 2.5 ms. Rows kept on a 1 px step (Vesper's face): 88–95 % of the wrapped rows (the archive 362 of 363 on most steps, ~140 re-broken on one that crosses a character cell). A width no paragraph was kept for costs the same (the archive's resize to 1,200 px 23.1 / 22.9 → 23.4 / 23.0 ms, 2,396 → 2,391 KB); opening a document puts its wraps once (+22 KB the archive, +87 KB zh). Junction's Files view and Meridian's response body (TextArea) the same to the KB. Held after a full collection with the reader open: the archive 16.9 → 16.5 MB, zh 13.5 → 13.7. Equivalence over the real documents (archive, TODO.md, zh, ja, ko, th, the 154,000-character README; five styles, three modes, 47 widths of a drag in whole, fractional and 4 px steps): 5,038,170 layouts, 0 differ; 36,144 kept ranges probed at their ends, 108,432 widths inside answered and equal, 72,288 just past laid out again and equal. `KeepsWrapRanges = false` (internal) is the reference. `WrapRangeTests` (Text and Skia), `CacheBoundTests`; dumps 48k 7A18AF8DE8E05271 and 240k F09E9038726E4BD6 (late and reference), the CJK wrap corpus 0 of 1,344,616 widths differ |
| **Numbers with punctuation are composed from the digit table, each mark proven on first use; whole runs are not shaped at once** (2026-11-19) | HarfBuzz 14.4 made each `hb_shape` call cost more on Windows (Segoe UI one-letter word 237 → 414 ns), and cold words pay it. Shaping a run in one call and cutting it into its words where `UNSAFE_TO_BREAK` is clear was measured and declined (docs/plans/19-run-shaping.md): exact, and 26–40 % less HarfBuzz time when every word is cold, but cold words in real text come one at a time among cached ones, so the docs' first layout was flat to 8 % slower, and the row that regressed has one cold word per label. That word was `-38913`: a number whose minus sign kept it off the digit table. The table now also composes `- + . , : / %` and U+2212 in a segment with at least one digit. Each mark is proven for a face and size the first time a segment has it, as the digits are at the first digits: alone one glyph at no offset; beside itself, each digit and each mark proven before, both ways round, at the summed advances; and in every digit–mark–digit triple, because a contextual form that needs a digit on each side (a colon raised between figures) passes every pair. 122 calls for the first mark, two more for each before it; a mark that fails is refused alone, and numbers with it are shaped as words. Marks without a digit stay words and prove nothing. Composed numbers are within the digits' 0.01 px of the shaped ones, not equal to the bit (`NumberPunctuationTests` holds them to the reference, `ComposesNumberPunctuation = false`). Segoe UI and Cascadia Mono pass every mark; Arial already fails the digits' proof. `text/create 2,000 unique labels` 3.31 → 1.40 ms JIT and 3.95 → 2.00 ms NativeAOT, emoji labels −33 to −37 %, 705 KB less a step (Windows); 2.56 → 1.57 ms and −22 % on Fedora; no row slower on either |
| **Right-to-left runs are kept whole, by their characters, face and size** (2026-11-19) | Right-to-left runs bypass the word cache (its space-split assumptions are unproven for them: docs/plans/14-bidi.md) and were shaped whole each time, so a resize shaped every right-to-left run of every line again at each width: 500–5,700 `hb_shape` calls a step on the BiDi rows. A second word cache now keeps them, keyed on the run's characters, the face and the size, which is all a run's shaping depends on (no language or features are passed): a run found is the shaper's to the bit, so it needs no proof, unlike splitting runs into words would. Measuring reads it by span; a line takes a run object of its own over the kept string and glyphs, since layout sets a run's offset and level. Bounds as the word cache's, 32,768 entries and 16 MB by weight, since right-to-left text never reaches that cache; nothing is kept for text without it. Calls a step on the BiDi rows 2,510 → 12 and 504, 5,678 and 989 → 0; Hebrew alone, whose line runs change wherever its breaks do (two rows added for it), 249 → 185 and 52 → 44. Windows JIT: BiDi ellipsis 10.2 → 2.6 ms, styled 15.8 → 3.2, the wraps −54 %, Hebrew ellipsis −15 %, Hebrew wrap flat; NativeAOT the same; Fedora −19 to −52 % on all six. `MemoizesRtlRuns = false` is the reference the tests hold it to (docs/plans/19-run-shaping.md, item 3) |
| **The text pipeline counts its shaper calls, and the perf suite reports them a step** (2026-11-19) | Plan 19 found the regressed row's cause only by counting HarfBuzz calls and logging their strings in a scratch tree: the row shaped one word a label by an `int` overflow, and the BiDi rows' calls were right-to-left runs no cache held. `TextPipeline.ShaperCalls` (public, read through `HeadlessWindow.TextShaperCalls`) counts every string the pipeline hands its shaper, always on: a plain increment, measured at 0 slower and allocation unchanged on every text row. The perf suite reads it around each step (`shaped` in its table, captures, `--compare` and `step-ab.ps1`), so a row's shaping is known from any run, and a change to the text caches shows as an exact count, not a timing. `text/create 200 paragraphs of unseen words` keeps the case the label rows miss: cold words several to a paragraph (docs/plans/19-run-shaping.md, item 4) |

### White space at a line's end hangs

A break segment is a word and the white space after it. The break passes counted both; a line's width counts the word
alone. So a word that fitted moved to the next line, and a label in a box of the width it had measured wrapped once
more. Now a segment fits when its word does, on the plain, the styled and the BiDi path and in `TextArea`, which
breaks its rows itself. The white space stays on the line it follows, so offsets, selections and a reader's ranges
still cover every character.

- **What hangs is what a line's width leaves out** (`char.IsWhiteSpace`), all of it. CSS keeps the no-break space and
  a few others from hanging. Two rules in one pipeline are how the fault came about, so there is one (`InkEnd`).
- **Every wrapped line may be 1/256 px too wide**, as a line that does not wrap already could. The parts of a line are
  measured apart, and their sum can differ from the line's own width in the last bits. Without the tolerance, some
  paragraphs still wrapped once more at the width they had measured.
- **Rejected: count the space in the measured width too.** The two would agree, but a box round a wrapped text would be
  a space wider than its text on one side, and a word that fits would still move.
- **A `TextArea` draws the caret at its edge** when it stands after a space that hangs, as browsers do. Past the edge it
  would be clipped. A reader gets the same place for those characters.
- **Known limit:** text that may break where there is no space, as Japanese kana, and Thai with some fonts. The font
  can set the letters on both sides of such a place closer, so the line measures narrower than its parts, by more than
  the tolerance, and the paragraph can still wrap once more at its own width. It has nothing to do with spaces.

### A tab is four spaces wide, not a tab stop

A tab was looked up as any other character, no font has it, and it came out as the box of a missing glyph (2026-12-28). It is
blank now, `TextMeasure.TabSpaces` spaces wide.

- **As wide wherever it stands.** A line's width is the sum of its words' widths, each shaped once and kept, and carets, wraps
  and prefix tables add up the same sums. The width of a real tab stop depends on where the tab is in its line, so each
  of those paths would have to know the line. Indentation, which is what nearly all tabs are, comes out the same.
- **The shaper lays it**, as the space's glyph with a longer advance: one glyph for one character, so offsets hold, in either
  direction. Letter spacing is added to it once.
- **It stays in the text's own face**, as a space does: asking the system for a font with a tab split the line in two runs.
- **A view that needs columns expands its tabs itself.** Junction's diff does, to the width its options set.

### A soft hyphen shows where a line breaks at it

ICU has always let a line break at a soft hyphen (U+00AD), but the shaper gives the character no width and no ink, so
"inter|national" came out as two words. A line that breaks at one is now drawn with a hyphen (2026-12-28).

- **The hyphen stands in the soft hyphen's place in the drawn line**, one character for one. So a line's offsets are
  still the text's: carets, selections, spans, links and a reader's ranges need to know nothing of it. The text itself is
  not changed, and a copy has the soft hyphen in it.
- **It takes room.** A line ends at a soft hyphen only where the hyphen fits, else at the break before it. The
  min-content width counts it too.
- **Where the line has no break before it, it ends at the soft hyphen without one.** The letters fit and the hyphen
  does not: drawn, it would run out of the box, and the other way out is to cut the syllable. A word cut between
  characters has no hyphen either.
- **U+2010 where the word's face has it, else "-"**, in the style of the soft hyphen, as CSS's `hyphenate-character: auto`.
- **A `TextArea` does not break at soft hyphens**: its rows break at white space alone, so there is nothing to draw.
- **Rejected: hyphenation dictionaries.** One a language, and none of the apps asks for it. A text that wants its words
  broken can carry soft hyphens.
- **Known limit:** after a Hebrew letter, the ICU this was tested with breaks no line at a soft hyphen (UAX #14, rule
  LB21a), so there is no hyphen there either.

---

## Rendering

| Decision | Rationale |
|----------|-----------|
| Full redraw per frame | Simple, correct. SkiaSharp + GPU can repaint complex UI in <2ms |
| GPU-accelerated via OpenGL | SkiaSharp renders to GRContext backed by SDL3's GL context. Zero pixel copying |
| IRenderContext abstraction | Backend-swappable. Core doesn't depend on SkiaSharp |
| SKPaint pooling | Avoid per-draw-call allocation. Reuse paint objects |
| **No damage rects** (2026-08-16) | Measured, not assumed — see below |
| **An animating page or video redraws the window; it gets no surface of its own** (2026-12-28) | Measured and declined — see "Animating pages and video" below |
| **A frame keeps its extra GPU submits** (2026-10-10) | Measured and declined — see "One submit per frame" below |
| **Text blobs are native handles: the renderer calls SkiaSharp's C API directly** (2026-10-11) | A run's text blob was an `SKTextBlob`, a managed wrapper SkiaSharp also registers in its handle table: 80 B per new blob, all a new blob still cost, and a scrolled list makes one for each row it shows for the first time. `NativeTextBlob` calls the four functions of libSkiaSharp's C API the wrapper calls — `sk_textblob_builder_make` (Build), `sk_canvas_draw_text_blob` (DrawText), `sk_textblob_get_bounds` (Bounds), `sk_textblob_unref` (Dispose) — and the render context keeps the handles. The same native calls, so the same pixels (headless frames, the goldens, and GL and Vulkan readbacks in a real window, byte for byte) and the same lifetimes: a blob is made with one reference, the context's, released once, when its map lets it go (since 2026-10-26 a full map keeps what the last two frames drew; see below), when the context is disposed, or by the context's finalizer if nobody disposed it (as the wrappers' finalizers did); a draw takes what it needs before the context lets go (a raster canvas draws before it returns, a recording canvas refs the blob, Skia's GPU text keeps glyphs of its own and is told when the blob dies). This ties HultUI.Rendering.Skia to SkiaSharp's C API at the pinned 3.119.2 (3.119.4 since 2026-11-16: its `SkiaApi.generated.cs`, the bindings the four signatures come from, is byte-identical to 3.119.2's; 4.156.1 since 2026-11-17, whose bindings declare the four with the same signatures; 4.158.1 since 2026-12-12, the same signatures, but its bindings now name the convention, cdecl, with `[UnmanagedCallConv]`, so the function pointers are `delegate* unmanaged[Cdecl]` too: the only convention on x64 and arm64, so the same code there), as SkiaSharp's own bindings are; the user approved it on 2026-10-11 on condition that headless still works (it does: Headless, Rendering.Skia and the goldens on Windows, the Linux suite in WSL Fedora). The exports are looked up in the library SkiaSharp itself loaded when the first render context is made, which fails there naming any that is missing; `NativeTextBlobTests` fails if an export goes, if SkiaSharp's own binding of one changes signature, if its convention stops being cdecl, or on any SkiaSharp but the pinned one — check the four against the new headers before moving the pin. `scroll/jump 5,000-row list` 6.3 → 2.4 KB a step (−62 %, JIT and NativeAOT), the other scroll rows −33…−45 %, the selectable viewer wheel −33 %, the rich text wheel −67 %; time unchanged |
| **Pooled paths are drawn through SkiaSharp's C API too** (2026-11-17) | SkiaSharp 4 builds paths with `SKPathBuilder`: `SKPath` sits on an immutable native path, and its `MoveTo`/`LineTo`/`Rewind` are obsolete shims that make a new `SKPathBuilder` (80 B, with a finalizer) whenever a path that was drawn is changed again, and `SKPathBuilder.Detach` makes a new `SKPath` wrapper instead. The render context's pooled path, redrawn every frame for polygons, polylines, Bezier connectors and a rounded per-side border's corner clips, cost 80 B a shape (20 shapes 1,600 B a frame; ticked tasks 1,440 B). It is now one `SKPathBuilder`, and `NativePath` draws or clips its path through four functions of libSkiaSharp's C API, the ones the wrappers call: `sk_pathbuilder_detach_path` (Detach, which also empties the builder), `sk_canvas_draw_path`, `sk_canvas_clip_path_with_operation` and `sk_path_delete`. The same calls, so the same pixels (`NativePathTests` compares a fill, a stroke and a clip with SkiaSharp's own); 0 B a frame again (`PolygonTests`, `TextDrawAllocationTests`, `FrameAllocationTests`). Pinned with the text blobs, under the same condition: the exports are looked up in the library SkiaSharp loaded, the render context fails at once, by name, when one is missing, and a SkiaSharp other than the pinned one is checked again |
| **Golden-image text takes its outlines from HarfBuzz, not the OS** (2026-11-17) | `TextAsOutlines` (pinned text, the golden images) drew each glyph's `SKFont.GetGlyphPath`, which Skia reads through DirectWrite on Windows and FreeType on Linux. Those disagree on some glyphs: for the pinned DejaVu faces at 11, 13, 14 and 24 px, 44 of 1,260 outlines differ in structure (DirectWrite keeps a cubic where FreeType has a quadratic and a line, e.g. the oblique t), and 16 differ by 0.005–0.02 px (Å, ä), the same in SkiaSharp 3.119.4 and 4.156.1. Skia m119 rasterized both to the same pixels; with m156, `text.png` came out 21 pixels apart on Linux (largest channel difference 45), past the tolerance. `GlyphOutlines` now reads the outlines through HarfBuzz's draw API (`hb_font_draw_glyph` and the `hb_draw_funcs_*` setters), which parses the font's glyf/CFF tables with the same code on every OS: its outlines of those 1,260 glyphs are byte-identical on Windows and Linux, with the points Skia's have. Contours that never leave their first point (hinting anchors, as in DejaVu's u) are dropped, as DirectWrite and FreeType drop them; a round-capped halo would otherwise draw them as dots. HarfBuzzSharp does not bind the draw API, so its eight functions are called through function pointers from the library HarfBuzzSharp loaded. Unlike SkiaSharp's, HarfBuzz's C API is stable (nothing released is removed or changed), so there is no version pin: turning `TextAsOutlines` on fails at once, by name, if an export is missing, and `GlyphOutlinesTests` checks the exports, holds each outline's bounds to Skia's within 0.03 px, and holds the exact floats of the troublesome glyphs to one SHA-256 hash that the Windows and Linux CI jobs must both reproduce. Only pinned text is affected; the screen still draws text blobs. With it, Windows' `text.png` and `opacity-overflow.png` became byte-identical to the frames Linux makes; the other 12 goldens did not change |
| **The CPU surface draws in Skia's native byte order, BGRA, not RGBA** (2026-11-17) | `SkiaRasterRenderSurface` (headless sessions, golden images, the perf suite) drew into RGBA8888 to match the GL framebuffer. The software renderer real windows fall back to draws into SDL's window surface in that surface's own order (BGRA on Windows, "Software renderer: draw straight into SDL's window surface", d62c2a73), and into the surface's own memory only where SDL's is in a format Skia cannot draw. Skia's CPU rasterizer is only fast into its native order, `SKImageInfo.PlatformColorType`, which is BGRA8888 on Windows, Linux and macOS. The same draws timed alone (P-cores, min of 200–300 batches), RGBA against BGRA: on Windows 400 AA rects 0.95 against 0.41 ms, 400 rounded rects 1.90 against 1.13, 1,600 11 px text blobs 2.36 against 1.18 (Skia m119); on Linux 3.54 against 0.45, 5.58 against 1.70 and 7.97 against 1.54. Skia m156 (SkiaSharp 4.156) widened it: into RGBA it is 14–36 % slower than m119 on Windows and 6–14 % on Linux, while into BGRA it is the same or faster (text −10 % and −16 %). That was all of the SkiaSharp 4 perf A/B's render regression (+10–17 % on 38–67 Windows rows). GPU windows are not affected: their surfaces are the GPU's own. What changes for a reader: `PeekPixels` and `HeadlessWindow.CapturePixels` hand out the surface's own order (`PixelColorType`); `ReadPixels`, `PresentCapturing` (so `Window.SaveFrame`) and the golden comparison still convert to RGBA; the software renderer's copy, for those other window-surface formats, tells SDL `ARGB8888` (B, G, R, A in a little-endian word). Every golden was regenerated: blends round differently in the native blitters, by at most 4 of 255 (`opacity-scrolled` on 95 % of its pixels by up to 4, the rest on 0.2–20 %). Tests: `SkiaRasterRenderSurfaceTests.TheFrame_IsInSkiasNativeOrder_BgraOnTheDesktop` fails if the surface goes back to RGBA. |
| **A colour stretch of a spanned line draws only the glyphs that can reach it** (2026-10-11) | A line with colour spans draws each stretch of one colour under a clip of its own, and drew every run under it whole: a line of code in six stretches handed Skia six times its glyphs, and Skia works on each glyph before the clip throws it away. Each stretch now draws a kept sub-blob (a native handle, as above) of the glyphs whose ink can reach its clip: a glyph at X inks inside its face's bounding box around X (what Skia itself culls whole blobs by; simulated bold and oblique faces report boxes that include the simulation), plus an eighth of the size (three eighths for a slanted face) and two device pixels, taken from the canvas matrix so a scaled-down or rotated line keeps its margin. So the pixels are the same by construction, and are held to it: in-process A/B tests at three scales and five transforms over eight scripts, emoji, marks and italics, byte for byte; app frames, the goldens and GL and Vulkan readbacks before and after. Colour and bitmap faces (COLR, CBDT, sbix, SVG, EBDT: Segoe UI Emoji, and Calibri and Courier New Regular, which carry bitmap strikes) draw the run whole, as does a part that is the whole run. A face whose box Skia marks as a guess — every variable font, whose box is its default instance's: Cascadia Mono and Code (`FontFamilies.Monospace` on Windows, the terminal's default; Junction and Vesper Commander use Consolas), Segoe UI Variable, Bahnschrift, Fedora's Noto Sans — drew its runs whole too until 2026-10-24; since then each run takes its extent from its own glyphs instead: one `GetGlyphWidths` at 2048 per 256 glyphs into kept buffers, the union of their bounds with the same slack. The extents were kept per run in a map made at the sub-blobs' bound (~57 KB), which kept up to 2,048 runs alive after the text caches had let them go (2.29 MB after a 20,000-line Cascadia document closed, 18 % of the heap left); since 2026-10-25 the face keeps its glyphs' bounds instead, each read once, in pages of 256 glyph ids (2 KB each), and a run's extent is their union, taken again where a line draws the run: the same floats to the bit, 2.29 → 0.01 MB held, the variable-font rows within ±2.7 %. Glyphs per frame in Cascadia Mono (headless): a selectable viewer 34,374 → 4,268, highlighted JSON 3,872 → 1,250, a coloured terminal screen 42,445 → 3,549; frame time `terminal/coloured screen, forced frame` −60 % (JIT) / −61 % (NativeAOT), `text/selectable viewer …` −47…−49 %, the JSON open, wheel and rebuild rows −7…−16 %. A line drawn for the first time makes about 7 native blobs where it made 1 (a 20,000-line spanned document paged through: the sub-blob map starts over 68 times in 389 screens), and is still drawn faster: `text/page down through highlighted JSON` −5 % / −9 %. Pixels: in-process whole runs against sub-blobs over 160 scenes (eight faces, four scales, five transforms) byte for byte with a 512 MB glyph cache; with the default 2 MB, drawing the same scene twice already differs in 12 of them (DirectWrite remakes some glyph masks differently after the cache lets them go), so such comparisons need that A/A control; on Fedora (FreeType) 140 scenes and 138 headless frames are identical either way. A run's glyphs are found by binary search on X, or by one pass when X goes back (marks, reordered clusters). Sub-blobs are keyed by the run, not its glyphs, so a lookup hashes nothing; the map is made at its bound (~74 KB) by the first context that draws a spanned line. Glyphs handed to Skia per frame (headless): Junction's diff hover 10,650 → 2,763, Vesper's reader 11,012 → 2,932, re-coloured spans 99,167 → 8,734; frame time −15…−27 % in Junction's diff and Vesper's reader, `text/spans recolor` −65 % (JIT) / −67 % (NativeAOT), `text/spans bold` −24 % / −41 %, the rich text rows −9…−14 %; bytes per frame unchanged |
| **A full text-blob map lets go only of what the last two frames did not draw** (2026-10-26) | The render context keeps a native blob for each run it draws and for each part of a run a colour stretch draws, in two maps bounded at 2,048 each, and a full map emptied whole: a screen that needed more made every blob again on every frame, each a native copy of its glyphs (and, on a GPU surface, a new blob ID whose vertex data Skia makes again). Headless counts: a dense-colour terminal (htop- or diff-like, every row different) made 2,338 sub-blobs a frame at 1200×900, 6,662 at 1600×1000 and 12,520 at 3840×2100; a Chinese terminal (each wide character drawn on its own) 4,096 run blobs a frame at 1920×1080. Now each blob carries the frame that last drew it, and a full map releases only the blobs neither this frame nor the last drew. Two counts per map (blobs this frame and the last drew) say whether there is anything to let go: a map holding only those is not looked through, so a big screen's first frame is linear, and the next sweep waits until the map holds twice what the last one kept, at least the bound (a sweep on every new blob past the bound is O(n²) as a big screen first fills, and a dense screen with one changing row looked through the whole screen for each new row). A screen whose two frames need fewer than half the bound keeps the map at its bound, as before; past it the map holds what two frames drew and grows by doubling. A hard cap: when the blobs two frames drew hold more than 262,144 glyphs (~2.6 MB of glyph ids and places), a full map empties whole as before. Steady frames make 0 blobs at every size measured (the terminals above to 3840×2100); `terminal/dense colour screen, unique rows, forced frame` (1600×1000) −23 % JIT, −22 % NativeAOT; 0 slower; the same pixels (190 headless frames byte for byte with a 512 MB glyph cache). Cost: a map entry is 8 B larger (the frame and the glyph count), a one-time ~60 KB more as a window's run-blob map grows; paging through a 19,000-line JSON keeps both maps within 2,048 as before. |
| **A run of words finds its text blob by its text** (2026-10-27) | The render context keeps a native blob for each run it draws, keyed by what the run draws, and the key was the run's glyphs: hashed and compared on every lookup of a run new to the map. Since a run of several words makes its glyph array when its glyphs are first read (2026-10-25, under Text Rendering), that lookup made the array only to find a blob made before, for each line of a paragraph laid out again at each width a resize passes through and each row a scroll reveals (plan 17, round 6: 3,885 of the 4,599 glyphs a step of `text/wrap` put together were for a blob that existed). The runs the word cache makes (`TextPipeline.ShapeByWords`: one word, or several set side by side) hold glyphs that follow from their face, size and text, and are marked so (`ShapedRun.GlyphsFollowText`); a letter-spaced run, spaced into a run of its own, and a right-to-left run, which the shaper makes whole, are not. The maps hash every run by face, size and text; two marked runs of the same text are equal without reading a glyph, and any other pair needs the same glyphs too. A new blob for a run whose array is not made yet is built from the run's words through a buffer the context keeps (made with the first such blob, grown to the longest run up to 4,096 glyphs; a longer run makes its array as before), so a run that is only drawn whole never makes one. The run stays 56 bytes: the flag fits the room the other fields leave. This is neither earlier lookup the plan declined: round 3's identity-first side map (a second map from each run to its blob, +38 % bytes) and round 4's hash kept on each run (+8 B a run). There is no second map and the run does not grow; the new evidence is the arrays the lookup made. Runs of the same glyphs and other text now make a blob each; no suite row draws one. Allocated per step, JIT and NativeAOT alike: `scroll/jump` 10.5 → 3.0 KB (−71 %), the scroll wheels −41…−57 %, `text/resize a wrapped TextArea` 18.4 → 12.2 (−34 %), `richtext/wheel` −27 %, `text/wrap` 294.1 → 221.4 (−25 %), a long document opened in a `TextArea` 368.6 → 308.0 (−16 %), popover open −11 %, `text/ellipsis` −10 %, 39 rows down by 1 % or more, none up. Time: 0 slower, 0 faster; `text/wrap` −6.4 % on the minimum (JIT), steady frames, which only find blobs, within ±2 %. Pixels: 1,057 headless frames of all 151 suite rows identical before and after, with a 512 MB glyph cache and an A/A run identical too; the goldens byte-identical (matched at zero tolerance). Tests: `RunBlobsByTextTests` (no array made to find or make a blob, one blob per line text through a resize, the kept buffer's blobs drawn as the arrays' are, letter-spaced and right-to-left runs of the same text apart), `GlyphsOnFirstReadTests.RunsMarkedAsFollowingTheirText_HoldTheSameGlyphs_ForTheSameText` (over the real-font corpus, both paths, after a word-cache flush) |
| **Text blobs draw with their baseline on a whole device pixel** (2026-11-02) | Skia's GPU text-blob cache keeps a blob drawn from its glyph atlas once per fraction of a device pixel its origin lands on and scans that list on every draw of the blob (`TextBlob::Key::Make`, `BlobIDCacheEntry::findBlobIndex` in Skia m119, which SkiaSharp 3.119.2 builds); an entry goes only with its blob or the cache's budget. The run-blob maps share one blob between all runs of the same face, size and text (2026-10-27 above), so a table cell or a line drawn at many fractional heights gathered an entry per height and a frame cost more the further the view had scrolled: emulated over a 200-notch walk at 1.5×, 819 → 5,815 entries scanned a frame in a 300×10 table and 170 → 1,217 in a 13 px JSON `TextArea` (its line height is fractional at any scale); a list of whole-pixel rows never grew. A blob whose glyphs all sit on the baseline is drawn at the baseline whose device y is the whole pixel its glyphs land on anyway — Skia puts them on row `floor(device y + ½)`, subpixel positioning being along x only — while the canvas only scales and moves and the text is under 128 device pixels. Not moved: a run with a glyph the shaper raised or lowered (a stacked or attached mark lands on `floor(device y + offset + ½)`, which a moved baseline can change), text Skia draws as a distance field (162 device px up on the GPU) or as paths (256 up in the raster backend), a rotated or skewed canvas. The matrix is read once after each push or pop that moves it, not per blob; the on-baseline flag rides in the sign bit of a kept blob's glyph count (a field of its own made every map entry 8 B bigger, `scroll/jump` 3.0 → 3.7 KB a step). Floats map back to the whole pixel exactly 93–98 % of the time; the rest leave a handful of fractions per blob, not one per height. Real window, 1200×800 at 1.5×, NativeAOT, the RichTextTable sample after a 200-notch walk, render ms a frame at 0/25/50/75/100 %: GL 0.156/0.251/0.256/0.257/0.271 → 0.142/0.147/0.154/0.162/0.149, Vulkan 0.151/0.240/0.255/0.270/0.287 → 0.158/0.162/0.166/0.167/0.172 (frame at 75 %: GL 0.437 → 0.338, Vulkan 0.522 → 0.396); over the walk render rose 0.166 → 0.224 ms before and stayed ~0.15 after. Perf suite: 0 slower, 0 faster, allocations unchanged on every row, JIT and NativeAOT. Pixels: the app's own frame read back in process on GL and Vulkan at 1.0× and 1.5× (38 states each: table, JSON, marks, BiDi, emoji, CJK, colour stretches, rich text, sizes to 120 px, rotated and scaled text) A/A and A/B identical, and Vulkan swapchain captures identical. Tests: `BaselineOnPixelTests` (whole pixel at 1–2× through a scroll and a scale, sub-blobs too; skew, rotation, raised glyphs and big text not moved; one matrix read per move; the same raster bytes with and without at 1, 1.25, 1.5 and 2×, which fails if raised glyphs or big text are snapped) |
| **A faded image draws its picture at its alpha** (2026-11-09) | `Opacity` below 1 draws an element and its subtree in an offscreen group, a layer on every frame; a lone `Box` already skipped it by filling in a fainter colour. A plain `ImageElement` with no children now does the same: its still picture is drawn once with its alpha scaled by the opacity (the alpha the group is composited with), through an internal seam the Skia renderer and the headless recorder implement (`IFadingImageContext`; no public API). A crop (`SourceRect`), a subclass, and a GPU or frame-stream source (a video, a web view) keep the group. Vesper draws a cut file's icon at 45 %: 26.6 groups a frame in Detail and 61 in Brief. Real window, 1240×820, NativeAOT, idle-gated, before and after switched in process and alternated (GL and Vulkan 8-bit ABAB + BABA, F16 ABAB), medians a frame: Detail Down/Up GL 1.147 → 0.827 ms (−28 %), GPU 0.754 → 0.211 (−72 %), Vulkan 8-bit 1.227 → 1.024 (−17 %), GPU 0.486 → 0.080 (−84 %); Brief Down/Up GL 1.458 → 0.824 (−43 %), GPU 1.321 → 0.215 (−84 %), Vulkan 1.463 → 1.036 (−29 %), GPU 0.892 → 0.080 (−91 %); the wheel −16…−29 %; F16 −18…−29 % a frame, −64…−78 % GPU. Pixels (≤ 2/255, approved by the user, plan 17 round 9 question 20): Detail's icons 611 / 431 / 8 of 6,976 px (GL / Vulkan 8-bit / F16), max 2 / 2 / 1; Brief's 0 / 0 / 360 px at 1/255; nothing else in either frame; A/A 0. Headless: `paint/400 faded icons` 2.96 → 2.29 ms (JIT, `--quick`). Tests: `OpacityLayerTests` (no group recorded; the picture within 2/255 of its group at 1× and 1.5×; a frame stream and a crop keep theirs) |
| **The accessibility bounds refresh runs whenever layout ran, even if nothing moved** (2026-10-12) | Measured and declined. Plan 17 round 3 built the skip (8b5ed82, reverted): each `Element.Layout` write compared with the box at the last look and marked its path, so the coalesced refresh could be skipped when no box moved. A shadow audit (a fresh tree diffed against the applied one at every skipped refresh, 1,155 audits over the Headless, Junction, Meridian, Aperture, Vesper and Media suites with a listening bridge forced on) found every skip empty, so it was correct — but it cost every app with or without a reader: +16 B per element (BoxElement 584 → 600 B), +0.5…+1.9 % allocation on rows that build elements (+24 KB a frame in its own 300-row rebuild-per-frame probe, more than the 11.4 KB a frame it saved), `a11y/create 1,000 rows, bridge on` +5.3 % min / +6.0 % median (JIT). It paid off only for a rebuild that moves nothing with a reader listening, and plan 17 had just removed the common one (whole-app rebuilds per animation frame: toasts, spinners, the video bar). Revisit only with a design that costs nothing per element (track moves only while a client listens, in an existing field) |
| **A scroll reaches assistive tech on the resize schedule** (2026-10-06) | A scroll moves the bounds of everything under the view and changes nothing else, so it is a layout-only change: the accessibility tree is rebuilt as the scroll starts, at most every 100 ms while it goes on, and once after it stops — the batching browsers apply to location updates, and the one a resize already had. The scroll offset reported its change as a property change instead, which rebuilt the whole tree on every frame of a wheel turn. Junction's History list (Native AOT, a UIA client listening, 3 interleaved runs a side): a frame while scrolling 1.90 → 1.20 ms down and 1.76 → 0.98 ms up, the tree rebuilt on 100 % → 18 % of those frames, p95 4.4 → 2.3 ms; the accessibility time of the whole scripted session 131 → 63 ms. The coalescing runs on the platform clock, so a headless session's virtual time drives it and tests count the rebuilds exactly |
| **A layout refresh is made in place where a build would make the same nodes, and compares what a build would** (2026-10-26) | The coalesced layout refresh walks the elements against the applied tree by the builder's rules and writes what changed in place (plan 17 round 5 step 13; see ACCESSIBILITY-PLAN.md). It compares everything a build reads, a list's item labels too: a one-argument list makes a label on each ask, so its walk at a reader's pace is 338.1 → 251.9 KB/op, not the ~97 a structure-only walk would have been. Not comparing them was declined: a label that changed with no `InvalidateRow` (an item changed in place) would never be told, where a build tells it. A walk that fails at its end costs nearly a build (426 µs against 484 µs for a build and a diff over 3,203 nodes), so refreshes that keep failing go straight to a build for a while (1, 3, 7, 15 after 1–4+ in a row): `a11y/filter a list below 1,000 rows, keys 500 ms apart, bridge on` 0.517 ms before the step, 0.704 walking and failing every key, 0.492 with the skips. A structure-only first pass to fail early was not built: it would add a walk to every refresh that succeeds |
| **A list over 2,000 items tells a move of its selection, and its items' number, on its own node; both bridges serve its items on request** (2026-10-26) | Its items have no nodes, so the list's node carries their number and the selected indices, and a change of either is the node's own (`ItemSelection`, `ItemCount`), patched in place as an item node's `IsSelected` is (plan 17 round 5 step 14; see ACCESSIBILITY-PLAN.md, increment 4). Each bridge tells it on the items as it tells item nodes' changes: 40 moves over 3,000 items, 0 → 80 events on UIA and on AT-SPI, the same items in the same order as 1,500 items; AT-SPI's list answers ChildCount 3,000 (was 0) and makes an item's object when a client asks. It costs 0.3–0.4 KB a move in the suite's 3,000-item walks (24.4 → 24.7 KB/op, UIA 24.8), O(1), no row slower. Declined: telling a relabelled item (its name is read when asked; telling it would keep a label per item a client holds and compare them on every refresh); `manages-descendants` on AT-SPI's list (libatspi would stop keeping its children and Orca would expect `active-descendant-changed`, which the item-node path does not send either; wants a live check with Orca first); UIA `ElementSelected` events (the item-node path raises none) |
| **UI Automation serves a list over 200 items on demand; AT-SPI keeps 2,000** (2026-11-18) | The number is the bridge's (internal `IEagerItemsLimit`, no API): the user's question 64 (a), Windows only, after two live Narrator and NVDA checks that read both the same. A UIA client asks for an item when it reads it, and a list keyed by index whose contents change in place renamed every item node to the desktop's listener, about 13 provider calls each (plan 17 round 16 step 3, real windows on NativeAOT with this desk's listener: a ref move in Junction with History shown 1,314.7 → 598.8 KB on the UI thread, 1,002 → 3 Name raises, 13,186 → 199 calls; Vesper's move between two 1,000-file folders 504.7 → 293.7 KB, 1,003 → 3 raises; Junction's start 2,212.3 → 1,835.7 KB). A rename of the item the reader's focus is on is told as a Name change on it (no diff tells a served item's); a list crossing 200 builds its tree whole once; a key move in a served list costs about 1.2 KB more than in a list of item nodes (fresh providers for its events). AT-SPI keeps 2,000: its clients keep a copy of each item they read, so a rename must be told, and Orca was unchecked with lists served on demand (it reads them as short ones, 2026-12-25; the number has not been measured again). See ACCESSIBILITY-PLAN.md, Virtualized lists |
| **A box with a click whose child is a dialog is the dialog's backdrop, not a button** (2026-10-27) | A box with a click is inferred to be a button named from its content, and `Dialog.Show`'s scrim (so every command palette) and Meridian's Options backdrop have one, to close the dialog: a reader heard each dialog inside a button named after all of its text (2,182 characters over 2,000 commands), whose name changed on every keystroke, and a name change inside it was under an ancestor named from its content, so no leaf patch applied and each one built the window's whole tree. The user approved the change of what a reader hears on 2026-10-27 (plan 17 round 6 step 3; see ACCESSIBILITY-PLAN.md). Now such a box infers no role: in the app's own tree it is no node, and the scrim, an overlay's root, is an unnamed UIA Pane (AT-SPI panel) with no Invoke; the dialog's role, name and node are unchanged, Escape and the click outside still close it. Only the box's children are looked at, where `Dialog.Show` and Meridian put the dialog. A label ticking every 50 ms over 1,000 rows (JIT, NativeAOT to 1 %): in a dialog 260.4 → 1.2 KB a tick with UIA, 1.226 → 0.952 ms (−22 %; NativeAOT −27 %); in an in-tree modal 260.2 → 0.8 KB, 1.234 → 0.958 ms (−22 %; −29 %); trees 1.0 → 0 a tick; AT-SPI 1,081 → 400 KB (dialog, whose overlay part is still built on its bounds refresh) and 1,058 → 1.3 KB (in-tree). A palette keystroke over 2,000 commands raises one Name change, not two: UIA 494.6 → 481.6 KB a key (−2.6 %). Left: Junction's modal backdrops hold cards with no role, so they are still buttons until the app gives the cards the Dialog role (needs the user: it adds a dialog a reader hears). Done since (user-approved 2026-10-27): Meridian's prompt is a dialog named by its title (round 6 step 7a); in round 6 step 5, Vesper's cards are dialogs named by their titles, and a dialog with nothing focusable focuses the dialog itself, where it focused the scrim, an unnamed pane |
| **A maximized custom frame takes off its frame at the window's own DPI** (2026-10-27) | Windows hangs a maximized window over each edge of the work area by the window's frame (`SM_CXFRAME` + `SM_CXPADDEDBORDER`) at the window's DPI, and `WindowsCustomFrame` took off the frame `GetSystemMetrics` gives, which is at the system DPI (the primary monitor's scale at sign-in). With a 4K monitor at 150 % as primary (144 DPI, 11 px) and a 1440p monitor at 100 % (96 DPI, 8 px), a `WindowStyle.Borderless` window maximized on the 1440p one had a client 2,554 px wide, not 2,560: a 3 px strip of frame at every edge, so the screen's edge and corner missed the close button; on a monitor scaled above the primary, 3 px of content went off the screen. Now the client inset, the DWM caption margin that keeps the Snap Layouts flyout on the maximize button, and the Alt+Space menu position all use `GetSystemMetricsForDpi(…, GetDpiForWindow)` (plan 17 round 6 step 4). Pinned by `MaximizedFrameInsetTests` against `AdjustWindowRectExForDpi` at 96–192 DPI, and by a work-area check of the maximized client on every monitor in `WindowPlacementTests` |
| **NVIDIA's one-time GL thread walk is set off once the window has settled and rests** (2026-10-27) | NVIDIA's GL driver on Windows walks every thread on the system once a process (a Toolhelp snapshot, ~12,000 `Thread32Next`, 400–930 `OpenThread`, counted on its imports), on its own thread, right after the first present that follows a thread starting in the process; the UI thread's next GL call waits it out. A thread made before the first frame does not set it off, nor a `glFlush` or `glFinish`: the next swap does. Left alone it was the second frame of the first thing that starts a thread: Meridian's first send, 61.1–62.6 ms where a repeat send takes 4.8–5.7 (NativeAOT, idle-gated, alternated). Set off right after the first frame (plan 17 round 6 step 4), the frame ~45 ms after the first waited it out (56–99 ms), which in Junction was the first frame of the repository view (+94–97 → +115–153 ms). Now (step 4c), on NVIDIA's driver only (`GL_VENDOR`), the Application waits until 200 ms after the first frame of the first GL window and then for it to rest (no window with anything to draw, no tween, no work posted; one deadline of its own, the one wake), and `SDL3Window.StartDriverThreadWalk` starts and joins a no-op thread and the window is drawn once more (0.5–0.9 ms). The walk comes at +240–250 ms and is over by +283–315, with no frame waiting in Junction, Meridian or Vesper: Junction's repository frame +94–96 ms; Meridian's first send at ~1.07 s 2.4–2.7 ms, at ~0.34 s 2.3–2.8 ms; time to the first presented frame unchanged (227–245 ms); no pass at all once settled, as before. Waiting 500 ms kept Junction (+92–96) but a send at 0.34 s came first and waited the walk out (60–64 ms). Left: a request within ~0.3 s of the window showing, or in an app that never rests before it (a tween that runs for good), still meets the walk; skipping the thread and frame when the process has walked already was not done (the thread pool's count misses native threads; the frame costs under a millisecond). Vulkan has no walk; other GL drivers were not seen to make one, so they get neither the thread nor the frame. Pinned by `GLDriverThreadWalkTests`: a pool of eight started 1 s after start-up costs no frame (0.2 / 0.2 ms; 0.2 / 56.6 with no walk set off), the walk's frame comes 202 ms after the first (2 ms with no settle delay), and a window kept drawing for 0.8 s gets it 4 ms into its rest (during the work when the rest is not looked for) |
| **A long document scrolls through a standalone `long`-range scrollbar, not a wider ScrollView offset** (2026-11-21) | A document too big to hold — a 50 GB log read page by page — is drawn a screen at a time and positioned in the app's own unit, a byte offset or a row index, past what `ScrollViewElement`'s `float` offset can address (exact to about 16.7 M px). Widening that offset to `double` or `long` was rejected: layout coordinates are `float` (`Rect`), so children could not be placed past 2^24 px anyway, and the change would cross the layout hot path, every scroll consumer and the accessibility scroll accumulation. Making the internal `Scrollbar` painter public for owner-painted bars was rejected too: only an element subclass can paint it, an app's subclass cannot patch its own state, and it would need the `IScrollbarDraggable` routing. `ScrollbarElement` composes beside a `CanvasElement` that draws with `DrawTextLine`, and shares the painter through `Scrollbar.PaintAt`. A drag past one pixel is coarse on a huge range, as in every toolkit: the wheel, the keys and the app's Go to position finely |
| **A PDF is drawn twice, and its fonts are cut by HarfBuzz through function pointers** (2026-12-28) | `Window.SavePdf` hands the window's own renderer a canvas of Skia's PDF document, so the page needs no second renderer. Skia cuts the fonts it embeds only when it is built with HarfBuzz, and SkiaSharp's is not: one line of DejaVu Sans (760 KB on disk) made a 390 KB file, and a Chinese or Japanese face is 5 to 15 MB. HarfBuzzSharp's library exports `hb_subset_or_fail` but does not bind it, so `FontSubset` calls it as `GlyphOutlines` calls the draw API. The first drawing goes to a canvas that draws nothing and tells which glyphs of each face are used; the faces are cut with their glyph numbers kept, so shaped text is drawn with the copy as it is; the second drawing makes the page. A face goes in whole when its flags forbid cutting, when the exports are missing, or when the copy does not measure the same (a weight or slant the system makes up is not in the file). Variable, colour and CFF faces Skia writes glyph by glyph itself. The text of each run goes along with its glyphs, so ligatures, Arabic and emoji are copied as they were written, and a line broken at a soft hyphen has the soft hyphen in its text where the page shows a hyphen, so a reader can join the word. A line in several colours draws each glyph once instead of under a clip per colour, which put it in the file once per colour. Pages were declined then and came on 2027-01-02, below. **Declined: a source on the graphics card** (a video, a web page): the first surface that asks decides for good whether it hands out textures or pixels, so a PDF would take the window's video off the card. |
| **Content is split over pages after layout, not by it** (2027-01-02) | A PDF of several pages and a printout (`PdfOptions.Pages`, `Window.Print`) lay the content out once, as tall as it comes out, as a window would. `PagePlan` then walks the boxes and moves down what the end of a page would cut, and each page is that content drawn under a clip, with its boxes moved for as long as the drawing takes. So layout knows nothing of pages: no element pays for them on screen (the four rules take one byte of the rarely used `Extras`), and what is printed is what the element's own layout and `Render` make. Text, tables and the rich text say where they can be cut; a third party's element does the same in `AddPageParts`. Declined: fragments in layout, as browsers have them, where one box becomes one per page with a width of its own. It reaches every layout algorithm, and what it adds is other page widths within one document. Headers and footers are functions of the page's number and the count, which depends on the room they take, so the split is made again until the count stands still; a footer that only the last page has can make it go round in a circle, and then the larger count is taken. |
| **Every system prints the same PDF, in its own dialog** (2027-01-02) | `IPrinting` gets a job that makes the PDF for a paper, from any thread and as often as the user picks another; nothing else about printing differs by system. The dialog is the system's: the XDG portal on Linux (no CUPS and no GTK to depend on, and it works in a Flatpak), `Windows.Graphics.Printing` on Windows, `PrintManager` on Android. **Windows has no way to hand a printer a PDF,** so its own reader (`Windows.Data.Pdf`) draws the pages as Direct2D commands, which keep text as text, on the processor's Direct3D device (WARP): it is the same on each PC, and no graphics driver can be lost under it. Declined: the older `PrintDlgEx` and GDI, which have no preview and no transparency; an XPS document from Skia, which would be a second format with its own faults; a dialog of HultUI's own, which would have to know each printer's choices. The pages are made in the window's next frame on the UI thread, as `SavePdf` makes them, so the system's threads wait for it and it never waits for them. |

### Damage rects: measured and declined

`DamageProbe` (attach `DamageProbe.OnFrame`, or read the per-frame `Damage`
annotations in an F11 trace) reports what a damage-rect renderer would have
repainted: the union of the deepest paint-dirty elements, a deliberate best case
for partial repaints. Junction hosted headlessly on this repository at 1400×900,
per rendered frame:

| Workload | Frames | Damage union p50 | Full-repaint cost p50 |
|----------|-------:|-----------------:|----------------------:|
| History hover sweep | 30 | 100% (40% of frames <10%) | 1.1 ms |
| History selection walk | 25 | 97% | — (git work dominates) |
| History wheel scroll | 25 | 64% | 1.1 ms |
| Files find-bar typing | 5 | 97% | 1.3 ms |
| Files tree cursor walk | 15 | 45% | 0.9 ms |
| View switch | 3 | 100% | 0.8 ms |
| Tooltip appears | 1 | 100% | 1.2 ms |
| Idle | 0 | — | — |

Three reasons partial repaints don't pay here:

1. **Idle is already free.** Frame-granularity dirty tracking renders nothing
   when nothing changed — the caret-blink scenario damage rects classically fix
   does not exist in this framework.
2. **The frames that do render are honestly large or conservatively large.**
   Scrolling moves 64% of the window; rebuild-driven frames (typing, selection)
   patch whole views; and the input safety net (`Window` marks the root when any
   handler ran, because handlers may mutate without marking) turns most pointer
   traffic into whole-window invalidations. Damage rects cannot shrink a frame
   the invalidation system cannot describe — tightening invalidation (the
   HULTUI002 analyzer is the migration path for silent mutations) would have to
   come first, and it, not clipping, is where the win lives.
3. **A full repaint costs ~1 ms** at 1400×900 on the CPU raster path (GPU is
   cheaper still) — ~6% of a 60 Hz budget, only while the user is actively
   interacting. The complexity price of damage rects (old-bounds tracking,
   shadow bleed, buffer age) buys back part of one millisecond.

Revisit only if a workload appears where frames are frequent, small-change, and
expensive — the probe stays in the tree to make that check cheap.

### Animating pages and video: a surface of their own, measured and declined

A web page that animates, or a playing video, brings a frame up to 60 times a second, and each
one redraws the whole window. The alternative is to hand the page or the video to the
compositor as a surface of its own (a DirectComposition visual on Windows, a `wl_subsurface` on
Wayland), so that HultUI draws nothing while only the page changes.

**What one frame repaints** (`DamageProbe`, real CEF pages at 60 frames a second, and the fake
media backend; real windows on OpenGL):

| Window | Damage union, every steady frame | Drawing everything but the page or picture |
|---|---:|---:|
| WebView sample, 1100×760 (19 elements) | 89% | 0.10–0.12 ms |
| Meridian, an HTML response in the web preview, 1440×900 (471 elements) | 33% | 0.74–0.84 ms |
| `VideoPlayer` filling 1280×720, its bar up or gone | 100% | 0.11 ms with the bar up |

The last column is the UI thread's time in the render pass outside the page's element, from a
trace (median a frame, Release JIT, a 4-core cloud container). It is work a GPU does not take
over, so it holds as a size, not to the digit, on other machines. The container has no GPU: its
flush and present times were a software driver's and are not recorded here. The split of those
two on a real GPU, and the GPU's own time and power, are **not measured**.

**What there is to win**, from the real-GPU figures already recorded:

- An animating 1650×1072 page costs this process 62–106 ms of CPU a second on GL and 19–94 on
  Vulkan on Windows, and the same page in a child window of the browser's own about 5
  (design/WEBVIEW.md). So the most a surface of its own could save there is about a tenth of one
  core, and only while a page animates. Linux with zero-copy is much the same, 95–119.
- A 4K HDR film costs 43–51 ms a second in all (design/HDR.md).
- Drawing the rest of the window, before the flush, comes to 6–7 ms a second in the sample and
  44–50 in Meridian, at 60 frames a second.

Declined, for four reasons:

1. **No app here has the workload.** Meridian's preview runs no scripts, so only a response with
   a CSS animation or an animated `data:` image moves. Aperture's and Reel's video fills the
   window, where there is next to nothing else to draw.
2. **The fix is a second way to present a window, not a flag on an element.** Menus, tooltips and
   dialogs are drawn in the window's surface and must stay over the page, so that surface would
   have to be see-through where the page is and lie above it, on GL and on Vulkan. X11 would keep
   today's path, so both would have to be kept. HDR video turned DirectComposition down for the
   same kind of reason (design/HDR.md).
3. **It gives back what "composited" was chosen for** (design/WEBVIEW.md): a page that clips,
   scrolls and fades like any element, and is in `Window.SaveFrame`.
4. **Damage rects do not help instead.** The union is the page's whole element even when the page
   changes less: for a 24 px spinner on a still page CEF reported 0.1–0.2% of the page as changed
   and the probe still read 89%. The engines' own dirty rects would have to be carried through to
   use that.

Revisit when an app keeps a page or a video moving beside a dense window for minutes at a time,
and a trace on a real GPU shows more than 1 ms a frame outside the page. Try the smaller step
first: keep the rest of the window from the last frame when only the page is dirty and nothing
lies over it, which needs no second surface. The sample measures a machine without any code:
set `HULTUI_FRAME_TIMES` and `HULTUI_TRACE` to file paths and run it with `--bench`; the trace
has each frame's damage and each element's time, the CSV the flush and the present.

### One submit per frame: measured and declined

A GL frame submits three times: the render context's `EndFrame` flushes and submits, and
`SkiaGLRenderSurface.Present` submits twice more with nothing in them. Each submit ends in a
`glGetError`, which under NVIDIA's threaded driver waits for the driver's thread. A frame drawn
through the scRGB offscreen on Vulkan makes two `vkQueueSubmit`s (the frame, then the blit into
the swapchain). Plan 17 (round 2) built one submit per frame — `EndFrame` issues the commands
without submitting, the surface submits once in `Present` and then returns the frames borrowed
from pixel sources — and measured it in real windows (counters on the resolvers handed to Skia;
captures `2026-10-10-f8e449e-onesubmit-{before,after}.json`, 2 idle-gated runs a side, alternated):

| Window | glGetError / Skia submits a frame | Frame, wall min | UI-thread cycles | Flush → Present |
|---|---|---|---|---|
| GL, Junction-like, unpaced, JIT / AOT | 3 → 1 | −0.8 % / −2.4 % | −1.3 % / −2.0 % | 0.086 → 0.057 ms; 0.026 → 0.047 |
| GL, paced at 5 ms, JIT / AOT | 3 → 1 | −2.9 % / −1.1 % | −2.9 % / −1.8 % | 0.110 → 0.070; 0.035 → 0.065 |
| Vulkan F16, Aperture-like, unpaced, JIT / AOT | 2 → 1 | −4.1 % / −3.7 % | −4.2 % / −3.3 % | 0.097 → 0.051; 0.165 → 0.166 |
| Vulkan F16, paced at 5 ms, JIT / AOT | 2 → 1 | −2.5 % / −4.5 % | −3.5 % / −2.8 % | 0.123 → 0.064; 0.162 → 0.209 |
| Vulkan 8-bit (one submit before too) | 1 → 1 | flat | flat | 0.076 → 0.047; 0.069 → 0.101 |

Pixels were identical (GL back buffer and Vulkan swapchain captures, F16 and 8-bit). **The wait
moves, it does not go:** on GL the first `glGetError` of a frame is the one that waits for the
driver's thread, and it now waits in `Present` instead of `Flush`; the two empty submits cost a
few microseconds each. No row reached the 5 % bar. The lever left is not calling `glGetError` at
all, which costs Skia its GL out-of-memory detection (a question for the user, not taken). The
DevTools "Flush" phase stays where it was: issuing and submitting the frame.

### Skia's Graphite backend: measured and declined

SkiaSharp 4 binds Graphite, Skia's newer GPU backend, beside Ganesh, which HultUI draws with. A probe
drew the same scenes with both on the production Vulkan host (2026-11-18, SkiaSharp 4.156.1, RTX 4080;
[the whole report](design/GRAPHITE-SPIKE.md)). Graphite can draw everything the Vulkan renderer draws.
Declined, for three reasons:

1. **SkiaSharp leaves out what Graphite would have fixed.** Skia's C++ API takes the acquire
   semaphore, moves the image to its present layout itself and can store compiled pipelines.
   SkiaSharp's binding passes none of the three through, so the fence, the host's layout barriers and
   the start-up compiles would all stay.
2. **Frame time is a wash.** 27 % faster on paths and images, 49 % slower on dense text, level on the
   rest: 0.02 to 0.17 ms a frame either way. With the driver's shader cache cold, the first frame is
   60 to 180 ms slower on every scene but text.
3. **A port is as large as the Vulkan renderer was**, with an image provider, asynchronous readback and
   a second set of Vulkan tests.

Revisit when SkiaSharp hands Graphite the device's extensions and features, and binds persistent
pipeline storage. 4.158.1 adds nothing to its Graphite binding (names compared 2026-12-28).

### Allocation items P4/P5: measured and declined

The external review (2026-08-12) listed four remaining allocation/locality
items after the SKPaint pooling, copy-on-write dispatch and `Signal` 0/1/many
work landed. Measured 2026-09-20 (Release, i7-14700K, headless session, mins of
five rounds; a temporary `GC.GetAllocatedBytesForCurrentThread` probe inside
`TreeDiffer` for the reconcile numbers):

| Item | What it would replace | Measured cost today | Verdict |
|------|-----------------------|---------------------|---------|
| P4 handler bitmask | one `Dictionary<Type, List>` probe per path element that has handlers | 2.6 ns miss / 3.5 ns hit; a full depth-8 `Dispatch` is 105 ns (170 ns with all 8 listening) | ≤5 ns per event. Declined |
| P4 inline handler array | the dictionary + list behind the first handler | first handler +424 B on a 576 B `BoxElement` (dictionary ~216, list ~120, closure+delegate ~88); second event type +208 B | ~250–300 B per handled element is the only real number here. Not needed by any app; revisit if element memory becomes a target. **Built 2026-10-26** on new evidence: every rebuild pays it again (see "Handler storage rebuilt" below) |
| P5 `TreeDiffer` pooling | the two `ToArray` snapshots and the keyed `Dictionary<string, Element>` | 1,000-row keyed rebuild: 3.6 ms, 4.2 MB, of which snapshots 112 KB + keyed 118 KB = 5.4 % (2.8 % unkeyed; same ratio at 50 rows) | ~5 % of gen0 churn on rebuild frames, no measurable time. Declined |
| P5 text `LruCache` ring | the `LinkedList` relink on a cache hit | hit 57 ns vs 50 ns for the bare dictionary lookup; ~7 ns of the 70 ns warm `Layout` call | Declined |
| P5 `Element` bool packing | six `bool`s and one `bool?` | ≤8 B of 576 B; the size is inline structs (`LayoutResult`, 4-slot `MeasureCache`, `ResolvedInheritedStyle`, constraint cache) | Declined |

Rebuild bytes are dominated by constructing the new tree (~1 KB per element),
and a pointer move is dominated by hit-testing, not dispatch: the same move
costs 107 ns over a 10-row table and ~5 µs over a 1,000-row column (~5 ns per
child), with enter/leave allocating 528 B vs 1,016 B. That linear hit test is
the lever if pointer cost ever matters; none of the review's items touch it.

### Handler storage rebuilt (P4's inline half, 2026-10-26)

P4 was declined on element memory and dispatch time. Plan 17's round 5 survey found the cost
somewhere else: a component's build makes every element's handlers again on every key, and the
dictionary, the list per event type and the closure around each handler were 18–28 KB a key in
Junction, Vesper and Meridian (~320 B a registration), plus 13 KB a key of lists a patch made
again. Two changes, in plan 17 round 5 step 10:

- **A patch keeps the live element's lists** and gives them the build's handlers. 208 → 0 B a
  patched element with a click handler; −2…−5 % bytes a key. Under the plan's bar on its own.
- **One array of entries per element**, each entry the handler as typed plus its event type's
  `EventKind`, which runs it; the patch keeps the array. An element's first two handlers take
  one 72 B array; a third grows it to four slots (120 B).

Headless, i7-14700K pinned to its P-cores, idle-gated, JIT / NativeAOT; a step is one key or
character and two frames:

| | Before | After |
|---|---|---|
| Bytes a key: Vesper Detail Down | 250.0 / 246.8 KB | 214.1 / 212.2 KB (−14 %) |
| Meridian URL typing | 264.9 / 263.3 KB | 230.9 / 230.6 KB (−13 %) |
| Meridian History Down | 108.9 / 108.0 KB | 96.2 / 95.8 KB (−12 %) |
| Junction summary typing | 98.0 / 96.4 KB | 78.6 / 78.0 KB (−20 %) |
| Time a key, the same walks | | −2…+1 % (flat) |
| Kept: a `BoxElement` with a click handler | 1,005 B | 654 B (582 B with none, unchanged) |
| 10,000 rows, a click handler on each, Enter and Leave on a box in each | 28.4 MB | 19.8 MB (−30 %) |
| Managed heap of a settled app: Vesper, Meridian, Junction | 1.59, 3.10, 4.85 MB | 1.54, 3.03, 4.75 MB (−2…−4 %) |
| `Dispatch` on a depth-8 path, all 8 listening | 117 / 180 ns | 88 / 156 ns |
| … all 8 with four other kinds of handler first | 117 / 180 ns | 116 / 181 ns |
| … nothing listening; a pointer move nothing hears | 74 / 95; 54 / 71 ns | 68 / 84; 49 / 74 ns |
| A key down a depth-25 path to an 8-kind control | 245 / 277 ns | 213 / 258 ns |

The perf suite (148 rows, two runs a side): 0 rows slower or faster past 10 % on either runtime;
allocation −19…−35 % on ten rows (gallery mount, dialog and menu open, typing beside a large
`TextArea`, a signal tween), none higher. One row read slower on NativeAOT only:
`table/TableView 10k sort`, +3.6…+5.4 % (min and median) in four pairs of runs, +0.11 ms in its
build phase, which is an `Array.Sort` of 10,000 rows with the app's comparison (JIT +0.4 %). The
change runs nothing in that phase but the header's few dozen handler registrations and patches,
which got cheaper (allocation −2.3 %); a cold change to the base did not move the row, nor did
one to the change. It stays unexplained.

An element's handlers are found by a scan of its few entries rather than a hash lookup, once
per dispatch (the path pins whole arrays; the walk picks the event's own). Kept dispatch
semantics: handler order, owned handlers before the build's after a patch, copy-on-write while
a dispatch walks an element (an add or a patch mid-dispatch replaces the array), passive and
listening handlers, the pinned path.

### A per-element "move pending" mark: measured and declined

A child a component's build moves out of a live parent waits in a list of pending moves until the
reconcile puts it back or it lands elsewhere (`Element.TryRestoreMoved`, `SettleMove`). Any child
that joins a live parent while moves wait searches that list for its own. Plan 17's round 5 survey
counted 6,284 comparisons a key in Vesper's Brief view and suggested a counter on each element, so
a child with no move of its own would skip the search. Built and counted (round 5, step 1;
headless, a key and two frames):

| | Searches a key | Comparisons a key | `BoxElement` |
|---|---|---|---|
| Brief, before the reconciler put back containers whose children were all handed back | 222 | 12,569 | 584 B |
| Brief, Detail, Reel, three apps' find bars, after it | 0 | 0 | 584 B |
| With the counter | 0 | 0 | 592 B |

The searches were the handed-back cells themselves, settling one by one; once their columns come
back whole, nothing searches. The counter would cost 8 B on every element (the fields fill their
padding) and +1.0–1.4 KB a key in Vesper for no work saved. Declined; revisit if a profile shows
`SettleMove` again.

### An element's layout state in its own object: measured and declined

Most elements a rebuild makes are copies of kept elements. The reconciler patches the kept
element from the copy and drops it, so the copy is never styled, measured or laid out: 48 of 55
elements a Meridian History key makes, and all of them on a typed key. Plan 17's round 6 survey
proposed moving the layout output and caches out of `Element`: `_layout` (72 B), `MeasureCache`
(120 B), the layout cache (32 B) and `FlexPlan` (4 B). They would go into an object made at the
element's first layout or measurement. An element not laid out yet would point at one shared,
empty object, so reads need no null check. This was built in round 6, step 8 (2026-10-28).
Measured headless, i7-14700K pinned to its P-cores, idle-gated, JIT / NativeAOT:

| | Before | After |
|---|---|---|
| `BoxElement` / `TextElement`, not laid out | 584 / 656 B | 384 / 456 B |
| A laid-out element | | +48 B (the reference, a 16 B copy of its border box, the object's header) |
| Bytes a key: Junction summary typing | 75.6 / 74.2 KB | 63.7 / 62.2 KB (−16 %) |
| Meridian URL typing | 72.6 / 71.8 KB | 62.0 / 61.2 KB (−15 %) |
| Meridian History Down | 70.4 / 70.2 KB | 61.9 / 61.8 KB (−12 %) |
| Vesper Brief | 33.6 / 33.7 KB | 30.1 / 30.2 KB (−10 %) |
| Aperture grid Right, Down; Vesper Detail, Insert, folder in/out | | −9, −4; −7, −4, −4 % |
| Junction History Down | 56.3 / 58.9 KB | 56.9 / 59.6 KB (+1 %) |
| Settled heap: Vesper (481 elements), Meridian (171) | 1,449, 857 KB | 1,472, 865 KB (+1.6, +0.9 %) |
| Suite: `component/edit one of 1,000 keyed rows` | | −22 % bytes, −5…−6 % min |

It was exact. Box hashes and layout counts matched in all 163 suite scenarios: 512,637 layouts,
94,939 kept subtrees, 93,744 + 492,982 measure-cache hits, the same before and after. Nothing
wrote to the shared empty state in the nine test projects. It was declined for time:

- **Painting and hit testing** read every child's box, seen or not. With the box one object
  further, `scroll/wheel 5,000-row list` read +9…+14 % (JIT) and +8…+9 % (AOT). A 16 B copy of
  the absolute border box kept in the element made both flat again.
- **The layout pass** reads and writes the state of every element it visits. A full relayout
  of 2,000 rows read +3…+5 % on NativeAOT in three pairs of runs (`layout/resize 2,000-row
  list`, min 2.51–2.53 → 2.62–2.63 ms). An A/A build, the base with one cold change, moved the
  same row by ±1 %. JIT read +0…+2 %. Keeping the first-write allocation out of line, so the
  `Layout` setter inlines, still read +2…+4 % in three more pairs. Rows that lay out new rows
  every step (`TableView`, `VirtualList`) also allocated +2…+4 % more.

Revisit for fields that no per-element pass reads: the focus, accessibility-observer and
overlay-host references, `OverlayOrigin`, and `TextElement`'s selection state. The survey put
these at 50–100 B a copy. They can move out without these costs. The layout state cannot, unless
the layout pass can reach it as cheaply as a field of the element.

### A smaller gen-0 budget for the apps: measured and declined

The GC sizes its gen-0 budget from the CPU's cache: 17,301,504 B on this desk's i7-14700K (33 MB
L3). An app fills it once and the GC keeps it committed, so an idle window holds about 18 MB of
GC memory it no longer uses. Plan 17's round 5 survey measured a 6 MB cap (`GCgen0MaxBudget`) at
−10 % working set in Junction and −9 % in Vesper. Round 5, step 6 timed it in the apps' own
components in AOT windows (a host per app; default frame, never focused, accessibility off;
idle-gated; every value alternated with the default in the same batch). The walks: Junction
History (100 keys) and Changes (93 typed characters) on a clone of this repository, Vesper's pane
(100 keys), Meridian's URL (91 characters, a 312 KB response open) and an 89,000-character request
body (169 characters), and Aperture's library on the lab server (100 keys). "Work" is a key's
handler plus the frames drawn before the next key. Medians, each value against the default runs of
its own batches (6 MB: 3 runs a side; 8 MB: 5; 10 and 12 MB: 2):

| Cap | Private bytes after the walk | Frame and per-key work | GC pause and counts over the walk |
|---|---|---|---|
| 6 MB | Vesper −8.5 %, Aperture −6.4 %, Meridian URL −4.7 %, body −1.1 %; **Junction +11 %** (GC heap 73 → 111 MB, all 3 runs) | Junction History frame p99 1.26 → 2.07 ms (all 3 runs above every default run), work p95 1.42 → 1.81, p99 1.51 → 2.37; Meridian URL work p95 +9 % | Junction History 95 → 111 ms, gen-0 26 → 84, gen-1 10 → 14; Meridian body 20.5 → 27.0 ms, gen-1 1 → 25 |
| 8 MB | Vesper −6.9 %, Junction −6.0 %, Aperture −4.7 %, Meridian URL −4.3 %, Junction Changes −4.0 %, body −1.4 % | p95 within ±10 % and inside the run-to-run spread (Junction Changes frame 1.31 → 1.43, Vesper work 1.70 → 1.79, Meridian URL work 1.57 → 1.72); p99 moved both ways between batches | Junction History 95.6 → 102.6 ms (ranges apart), gen-0 26 → 58, gen-1 10 → 16; Meridian body 20.2 → 24.8 ms, gen-1 1 → 13; URL +22 %; Vesper 1.45 → 3.16 ms. Process CPU over the History walk 10.48 → 10.92 s (+4 %, 3 runs a side, ranges apart) |
| 10 MB | Vesper −5.5 %, Aperture −3.9 %, Junction −3.1 %, URL −1.8 %, body +1.8 % | Junction History frame p99 1.42 → 1.83 ms (both runs above every default run), Changes 1.54 → 1.91; Vesper work p95 +5 % | Junction History +5 %, Meridian body +17 %, Vesper ×1.9 |
| 12 MB | Vesper −4.3 %, Aperture −2.3 %, URL −0.7 %, body +3.5 %; Junction +4.9 % (its heap after the walk is 70 or 110 MB, run to run) | Junction History frame p99 1.42 → 1.78 ms (both runs above every default run), work p99 +26 %; Changes frame p99 +29 %; Vesper work p95 +7 % | Junction History −6 %, Meridian body +4 %, Vesper ×1.6 |

What the cap saves is the budget itself: GC committed memory 18.3 → 9–14 MB in Vesper, Aperture and
Meridian's URL walk, 4–8 % of private bytes. What it costs is more collections, and in a window
that allocates fast it costs more than it saves. Junction's History view tokenizes the selected
commit's diff on a worker, about 6 MB a key on this repository (612 MB over 100 keys, 126 KB of it
on the UI thread). With a smaller budget more of that worker's live data is caught by each
collection and promoted, so at 6 MB the heap after the walk grew and pause time rose. The survey
used a 30-commit repository where the worker barely allocates. Page faults over a walk fell with the
cap (Aperture 1,446 → 453 at 8 MB), so the cost is the collections, not memory handed back and
taken again. Start-up to the first frame did not move at any value (Junction 240–248 ms, Vesper
263–277, Meridian 255–260, Aperture 367–379), and bytes per key were the same.

Declined. 6, 10 and 12 MB cost frame time (Junction History frame p99 above every default run) or
memory. 8 MB came closest: 1–7 % less private memory with frame percentiles inside the run-to-run
spread, but more GC pause wherever it added collections (Junction History +7 %, Meridian URL
+22 %, body +23 %, Vesper 1.45 → 3.16 ms) and 4 % more CPU over Junction's History walk, the
History pause and CPU outside the spread, while only two of the six walks reached the 5 % memory
bar. The setting that did land is the large-object threshold in `apps/AppRuntime.props`; an
app whose windows stay light could add the cap there. Revisit if Junction's highlight worker stops
allocating per key (apps-junction-highlight-prefetch).

### Vesper's one-off double builds: left as they are

A component's `MarkDirty` builds at once, so a handler that calls it twice builds the window twice
(signal writes in one event come to one build; two `MarkDirty` calls do not). Plan 17's round 5
survey logged every component built twice in one event across the apps' test suites. Vesper's
Insert was one, on a hot path, and builds once since round 5, step 8 (646 → 414 KB a key). The
others are actions taken once, each costing one more build of the window (about 200–250 KB, a
millisecond or two), and none folds without changing how the action is put together:

- **Opening the viewer** (Shift+F3, and the next file inside it): loading the file unbinds the
  find bar's search, whose change callback is `MarkDirty`, so a build runs with the panes still
  showing before `OpenViewer`'s own. Folding it means opening the view before the load and leaning
  on the search's callback to build it.
- **The name prompts** (go to path, mark by pattern, new folder, copy and move into an archive,
  rename in an archive): `CommitNamePrompt` runs the prompt's action, which builds as it navigates
  or starts its work, then closes the prompt and builds again. Folding it means every action stops
  building, or the prompt closes first, which is the path that keeps it open on an error.
- **Picking a drive** closes the picker (`CloseOverlays`, a build) and then navigates (another);
  **cancelling a confirm** whose answer posts a notice builds for the notice and for the close.

Declined for now: each is a structural change to an action that runs once. The general fix is a
`MarkDirty` that coalesces within an event, as Junction's revision signal does
(`RerenderView`); that changes when every Vesper handler sees its rebuild, and would be a
change of its own, measured across the app.

### Junction's Changes list stayed a scroll view until round 6

Round 6, step 11 made it one virtual list of tagged rows, on `VirtualList.StickyRows` (below the
reasons it was declined: what changed). Round 5, step 8 made the Commit view's file list a virtual list of item rows, as the Files tab's
tree already was: a key on a commit of 300 files had built every row (2.0 MB a key), and now builds
the two the cursor moved between. The Changes view's lists have the same per-key shape, one row per
file built on every key, and were looked at in the same step. They do not fit the same change:

- **Sticky section headers.** Conflicts, Staged, Changes and Hidden are each a column whose header
  is held at the top while its own rows scroll under it (`Sticky()`), and the next section's header
  pushes it off. One virtual list of every row has no sections to hold a header in; a list per
  section would each scroll on its own.
- **Rows of more than one height.** A hidden file's row has its directory on a second line, and
  the headers have a gap above them when another section precedes them; the heights would all have
  to be worked out up front, as the Commit list's are.
- **The composer below, in the same column.** Typing in it rebuilds the lists too; that is the
  Waiting candidate junction-changes-composer (the composer as its own component), which removes
  the lists from a keystroke's build without touching their shape.

Declined in that step. Worth revisiting with sticky headers in a virtual list (a framework
feature), or when a working tree with hundreds of changed files shows up in a profile.

What changed: round 6 measured that shape at 8.8 KB per changed file on every key, and the
framework got the feature. `.StickyRows(…)` holds a section's header among one list's rows and the
next pushes it off, in the same pixels; the heights come from the fonts, as the Commit list's do;
the composer had become its own component (ff460715). One trade: a row off screen is not an element,
so a reader finds only the rows on screen and the header held at the top, and Tab no longer reaches
a Hidden file's Watch again button while it is off screen. The user approved that trade for Commit,
Files and the palette, and the brief for this list.

### Junction's History kept drawing its own selection until round 6 (Vesper's panes too)

Round 5, step 9 let a virtual list draw its selection itself (`SelectionHighlight`, ELEMENTS.md
"A selection the list draws"): the rows are made unselected, so a selection move makes no row.
Junction's Tags table took it. The survey named two more lists, and neither takes it with the
same pixels:

- **Junction's History** (the survey's counting prototype: −30 % bytes a key). The caret's row
  shows more than a background: it ends in "Details →" ("Compare →" with a multi-selection), an
  element in the row's flow, so the subject's ellipsis comes earlier on that row than on the
  others. A row made unselected cannot show it, and telling the list the two rows the caret moved
  between (`InvalidateRow`) makes them again, which is what a move costs today. Its other rows
  also tint under the pointer and the selected row does not (`HoverBg` only when not selected): a
  kept row never learns it became selected, so a row under the pointer that the caret reaches would
  keep its tint over the highlight. The prototype counted rows as unselected and so lost both.
- **Vesper's panes** (−5…−6 % in the survey, under the bar: the window's build is most of a key).
  The cursor is a fill and a 1 px ring, which the list could draw identically over a row that keeps
  a transparent border, but the rows also read the cursor elsewhere: the zebra stripe is drawn in
  place of the cursor's fill (under the highlight it would tint it), the partner ring is only drawn
  when the row is not the cursor's, and the row's pointer handling takes the cursor.

Declined in that step, as pixel changes the step did not have. **Vesper's panes took it in round
6, step 6**, with new evidence: with the window's build in parts a Detail key is 35 KB, and the
two cursor rows are a third of it. The objections were answered there: the partner ring is only
in the inactive pane, whose list has no selection, so it never meets the cursor; the zebra stripe
is off by default, and with it on (or while a drag hovers a folder in the pane, whose tint takes
the cursor row's fill) the rows draw the cursor as before; the context-menu key works out the
cursor row's box from the list. Detail Down −34 % a key, the same pixels in 35 scenes (dark and
light, zebra off and on, at 1× and 1.5×). **Junction's History took it in round 6, step 10b**: the
user approved the pixels, the affordance is an overlay the list holds at the row's end
(`SelectionOverlay`) and the list draws the hover tint (`HoverHighlight`). Meridian's History (step
8) is the same shape, but its older rows fade with `Opacity`, which fades their background with
them, and they tint under the pointer, so it still draws its own.

### A list of items keeps its items when a row holds a control (round 6)

A reader could not reach the comment being typed in Junction's review: the composer is a row of the
diff's list, which publishes one node per item, so the editor had no node and the focus was on
nothing. Two routes, at the same commit, UIA, headless:

| | `RowsAreComposite` while reviewing | The row with the focus opens |
|---|---|---|
| The diff's lines | Those on screen only, each a button named by what it draws ("19 19 line 19;") | All of them, with their spoken labels ("line 19: …") |
| A caret key through the diff | 134.6 KB, 0.34 trees | 120.4 KB, 0 trees, as before |
| A wheel notch over the composer | 25.2 KB, 0.33 trees | 13.2 KB, 0 trees, as before |
| A key in the composer | 37.0 KB, 1 tree (before the keystroke patch) | 2.7 KB, 0 trees |
| Cost to the app | One line per list | None |

`RowsAreComposite` was declined for this list: it trades every line a reader could walk to and every
label for a row of buttons on screen, and pays a tree on every third key to do it. The row that holds
the focus opens instead, internal to the list and the tree builder, with no API: a reader gets the
row it is in, all the items, and every control in an item row of any list. The one thing it does not
give is a draft read with the focus elsewhere: the row is its item then ("new comment"), and Tab goes
back into it.

### A find step writes its count; the find bar got no part of its own (round 7)

A find step (Enter, F3, `n`) built the whole view around the find bar: Junction's window, Meridian's
response panel, Vesper's view. The candidate was to give the bar a `Part` of its own, so a step would
build the bar and not the view. Three routes, NativeAOT walk host, UI-thread KB a key, each run twice
alternated with the baseline (plan 17, round 7, step 6):

| | Junction diff, Enter | Meridian response, Enter | Vesper reader, Enter | Typing: Junction / Meridian / Vesper |
|---|---|---|---|---|
| Baseline: a step builds the view | 87.8 | 60.2 | 69.1 | 406.3 / 51.0 / 291.4 |
| The bar a `Part` of its own | 48.8 | 28.6 | 38.4 | 406.3 / 51.3 / 291.4 |
| The count a `Part` of its own | 32.2 | 13.3 | 21.8 | 406.6 / 51.4 / 291.7 |
| The step writes the count (kept) | 31.5 | 12.6 | 21.1 | 406.3 / 51.0 / 291.4 |

The bar's own build is 16 KB: its field, chips, buttons and glyphs made again for one label. A part
holding the count alone costs every build of the bar a component build of its own, 0.3–0.4 KB a typed
key. What was kept is `FindBar.Moved`: a step that moves only the current match writes the count into
the label on screen, as `REACTIVITY.md` shows for a value that changes ten times a second, and the owner
tints the two places the match moved between on the body as it is. It builds nothing, costs typing
nothing, and adds one property and no `Place()`. The label is found by its automation id beside the live
field, as `FindBarElement` finds its parts: a `Ref` on it cost every build of the bar a list (0.1 KB a
typed key).

### A long line is coloured on its first 2,000 characters (round 7)

*Replaced on 2026-12-28: the limit is [20,000 characters](#a-long-line-is-coloured-on-its-first-20000-characters-2026-12-28), and
2,000 in C++ and shell scripts. That a line is cut, and what a cut line leaves the next, still holds.*

Tokenizing one line costs the square of its length: each doubling costs 3.2–3.8 times the time,
likely because TextMateSharp's regex wrapper (Onigwrap 1.0.11) measures the whole line on every
search. With no budget, as on a headless clock, a 32,000-character line took 16.3 s of JavaScript and
26.1 s of C#. On the window's clock it spent its whole 250 ms line budget on every tokenize that reached
it, and the longer it was the less colour it got: a JavaScript line of 4,000, 8,000, 16,000 and 32,000
characters got 2,442, 876, 373 and 173. The user agreed (2026-11-02) that a line over P characters is
coloured on its first P characters only, and the rest draws plain (VS Code gives a line over 20,000 no
colour at all).

P was picked by the time to tokenize a dense line (strings and punctuation all along, as in a minified
bundle), idle machine, pinned, the least of five, in ms:

| Characters | JS | C# | TS | Java | Go | Rust | Python | C++ | CSS | PowerShell | Markdown | SQL | shell | YAML | HTML | JSON | XML |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1,000 | 24 | 36 | 37 | 38 | 21 | 46 | 66 | 74 | 73 | 78 | 23 | 229 | 13 | 8 | 6 | 2 | 1 |
| 2,000 | 79 | 131 | 137 | 141 | 78 | 174 | 246 | 268 | 284 | 281 | 160 | 849 | 47 | 26 | 19 | 5 | 3 |
| 4,000 | 293 | 495 | 522 | 518 | 288 | 649 | 888 | 966 | 1,063 | 1,033 | 1,099 | 3,097 | 171 | 90 | 71 | 18 | 11 |
| 8,000 | | | | | | | | | | | | | | 328 | 250 | 65 | 40 |

P is 2,000, the number the user approved: a third of the budget in JavaScript, half in C#. JSON and XML
(`source.json`, `source.json.comments`, `text.xml`) tokenize 17 times and more cheaper and get 8,000, which
costs them what 2,000 costs JavaScript. A table per grammar was not made: SQL, CSS, PowerShell, C++ and
Python spend most or all of the budget on 2,000 dense characters, and in a window such a line still stops
at its budget, as before, with less colour than a smaller P would give it. P is an internal constant
(`SyntaxHighlighter.LongLine`, `LongDataLine`); nothing asked for a knob.

A cut line leaves the next line the state it started in, as a line stopped at its budget does (VS Code's
rule). So a long line that a diff walks only for its state is not tokenized at all.

Before → after, two idle-gated pinned runs each, alternated (plan 17, round 7, step 12):

| | Before | After |
|---|---|---|
| One line, no budget: JavaScript 4k / 8k / 16k / 32k | 296 / 1,124 / 4,191 / 16,291 ms, 32k 13.8 MB | 78–80 ms, 0.9 MB each |
| C# 32k / JSON 32k / XML 32k, no budget | 26,108 / 907 / 593 ms; 22.3 / 11.0 / 9.7 MB | 129–132 / 64–68 / 39–41 ms; 1.6 / 3.0 / 2.5 MB |
| Window budget, characters coloured: JavaScript 4k–32k | 2,442 / 876 / 373 / 173, 250 ms each | 2,000 each, 78–82 ms |
| C# 4k–32k / JSON 32k | 1,160 / 480 / 224 / 108; 4,517 (250 ms) | 2,000 (130 ms); 8,000 (66 ms) |
| Diff walk, change below a 4k, 8k and 16k line: window JS / C# / JSON | 821 / 789 / 332 ms | 70 / 39 / 21 ms |
| The same, headless: JS / C# | 5,686 / 9,322 ms | 72 / 38 ms |
| Diff walk, the 8k line itself changed: window JS / headless JS | 788 / 2,589 ms, 890 / 8,005 coloured | 195 / 193 ms, 2,000 coloured |
| Files view, 322 real `node_modules` files with a line over 2,000, window clock | 89.5 s, 1,757 MB all threads | 48.1–49.4 s, 1,808–1,811 MB |
| The same, headless, 60 files whose longest line is under 8,000 | 30.4 s, 904 MB | 15.3 s, 867 MB |

On the window's clock the Files walk allocates 3 % more: 2,000 characters coloured cost more bytes than
a line stopped at its budget a few hundred characters in. Its 393 long lines got 769,000–775,000 coloured characters
against 758,000–764,000. Lines between 2,000 and the length the budget used to reach (about 3,000 in
JavaScript, 16,000 in JSON) get less colour than before.

Spans: 3,206 files (3,094 with a grammar, from this repository, five other local repositories and 40
`node_modules` files with long lines), tokenized whole on a standing clock before and after. Every line of
2,000 characters or fewer with no longer line above it is identical: 1,687,032 lines, 3,922,381 spans.
71 of the 80 lines over 2,000 changed. Of the 54,779 lines below such a line, 396 changed, all in one file
(Babel's `helpers-generated.js`), whose long line ends inside a construct its start is not in: a headless
tokenize used to carry that state on.

### A hidden web view gives back its capture, not its picture or its capture session (round 9)

A WebView2 page whose element leaves the screen gives back, in its window's next frame, the
capture's interop texture and its GL registration, and on Vulkan the image the renderer lent its
frame sink (plan 17 round 9, step 12). Four other parts were measured and left out, on NVIDIA 610,
a page of 2160×779 px, DXGI `QueryVideoMemoryInfo` for this process:

- **Restarting the capture on show** (so a still page sends a frame): its first frames were black,
  then white, then the page as it was before it was hidden, then the page as it is, at every show.
  With the capture left running, WebView2 sends the page's frame when it is shown — in every show
  measured, 11–28 ms after the element is added — the same frames as when nothing was given back.
- **Closing the capture's session and frame pool while hidden:** 0 MB (the survey).
- **Deleting the frame sink's own GL texture** (GL renderer): 0 MB freed (hidden 72.2 MB, deleted
  or kept), and the page's last picture with it. Kept, a page shown again shows that picture until
  WebView2's frame replaces it, as before.
- **Closing the WGL interop device while hidden:** opened again on show, it left 7.4 MB more behind
  after a show or two, shown and hidden. It stays open until the controller goes. Likewise the D3D11
  context is flushed after the release: without it a show added a new texture's 7.4 MB while the old
  one's stayed.

### A tokenize's bytes are TextMateSharp's; the highlighter matches each scope list once (round 9)

`SyntaxHighlighter.TokenizeLines` allocated 4–15 KB a line (plan 17 round 9, step 14). Measured on three
of Meridian's pretty response bodies: 2,000 lines of an OpenAPI spec in JSON, 2,463 lines of XML and
3,641 of HTML. The split is the call's bytes less those of TextMateSharp's own `TokenizeLine` walk
over the same lines with the same grammar, on NativeAOT (JIT within a point), and allocation ticks by
type on JIT:

| Bytes of a call | JSON | XML | HTML |
|---|---|---|---|
| The whole call, a line | 4.10 KB | 5.19 KB | 14.71 KB |
| TextMateSharp's own, a line | 3.68 KB | 4.26 KB | 13.96 KB |
| The highlighter's `Theme.Match` on every token (58–75 bytes a token) | 8.2 % | 12.2 % | 3.4 % |
| The spans it returns, and the rest | 2.2 % | 5.7 % | 1.7 % |

TextMateSharp's share is spread over its scope lists (`string[]`, `List<string>`), tokens
(`Token`, `IToken[]`), `AttributedScopeStack`, `StateStack` and Onigwrap's match results, 2–17 %
each; in HTML two thirds are Onigwrap's capture results (`OnigCaptureIndex` 35 %, `int[]` 22 %,
`IOnigCaptureIndex[]` 10 %). That is left alone: no fork of TextMateSharp or its regex wrapper.

The theme match was the highlighter's. `Theme.Match` builds a new list of every rule of every scope
on each call, and a token's colour depends only on its scope names, of which a text has few lists
(15 in the XML's 22,039 tokens, 108 in the JSON's 11,841, 126 in the HTML's 24,981). Each list is now
matched once, until the theme changes. Before → after, idle-gated and pinned, alternated (JIT twice,
NativeAOT once; the least of 15 calls after 5 s of warm-up):

| | JSON | XML | HTML |
|---|---|---|---|
| KB a call, JIT | 7,909 → 7,240 (−8.5 %) | 12,362 → 10,803 (−12.6 %) | 51,695 → 49,895 (−3.5 %) |
| KB a call, NativeAOT | 8,201 → 7,532 (−8.2 %) | 12,783 → 11,224 (−12.2 %) | 53,558 → 51,758 (−3.4 %) |
| ms a call, NativeAOT | 15.5 → 13.9 | 16.8 → 15.6 | 100.2 → 97.8 |

Meridian's pretty toggle on the HTML page, all threads: 55,100–55,189 → 53,319–53,609 KB on JIT,
56,564 → 54,763 KB on NativeAOT, 34–36 gen-0 collections in 20 toggles either way. Spans: 3,206 files
(this repository, five other local ones and 40 `node_modules` files), 1,752,925 lines and 4,130,773
spans, all identical.

**Since then (step 14c, the user's yes to question 23): colour from TextMateSharp's encoded
tokens.** `TokenizeLine2` hands back each token as two numbers, its start and its attributes, with
the theme's colour already in them: no token objects and no scope lists, so the per-list cache above
is gone too. Same probe, same way:

| | JSON | XML | HTML |
|---|---|---|---|
| KB a call, JIT | 7,240 → 5,112 (−29.4 %) | 10,803 → 8,765 (−18.9 %) | 49,895 → 47,675 (−4.4 %) |
| KB a call, NativeAOT | 7,532 → 5,404 (−28.3 %) | 11,224 → 9,186 (−18.2 %) | 51,758 → 49,539 (−4.3 %) |
| ms a call, JIT | 10.3–10.6 → 7.2 | 11.8–12.0 → 10.4–10.5 | 80.0–80.5 → 80.5–80.8 |
| ms a call, NativeAOT | 13.8 → 9.6 | 15.5 → 13.8 | 97.9 → 96.8 |

Meridian's pretty toggle: 53,333–53,403 → 51,096–51,146 KB on JIT, 54,765 → 52,544 on NativeAOT;
gen-0 collections in 20 toggles 34–35 → 32–33 and 36 → 33.

The colours change in Dark+ and Light+ only. TextMateSharp matches a token's colour scope by scope
as VS Code does: each scope takes its own most specific rule, the innermost with a colour wins, and
a rule naming a parent scope ("source.cpp keyword.operator.new") does not colour a token outside it.
The highlighter used to take the first rule with a colour from any of the token's scopes, the theme's
own file before the one it includes, parents ignored. The two differ only where a theme's file and
the one it includes both have a rule for a token's scopes, or where a rule names a parent: of the
bundled themes, Dark+ (which includes dark_vs) and Light+ (light_vs). On the 3,206 files: 2,388 of
1,753,525 lines in each of the two, exactly the lines step 14b listed (TypeScript and JavaScript
quoted keys become strings, `new` a keyword, numeric keys numbers, braces in `.tsx` lose the key
colour, C members become variables, operators in a shell `${…}` plain; PowerShell members lost
their yellow, below), and none in Solarized Light and Dark, Kimbie Dark, One Dark, Dracula or
Tomorrow Night Blue, nor in any JSON, XML or HTML file. A token's bold or italic is still not
taken from the theme: it would change how wide a line is.

One thing TextMateSharp 2.0.4 does not do as VS Code does: it never applies a rule that names a
parent scope, because it looks for the rule's own scope among the token's parents too. Dark+'s
"source.powershell variable.other.member", a member's yellow in a PowerShell file, names the scope
every token of such a file sits in, so 53 lines of the six `.ps1` files went light blue, away from
VS Code. A grammar whose root scope a rule's one parent names now gets a registry of its own whose
theme has that rule without the parent, last in its file (VS Code prefers a rule with parents to
one without for the same scope): PowerShell, and Less for dark_vs's "source.css.less
entity.other.attribute-name.id". No fork. After it, Dark+ and Light+ change 2,335 lines and 9,067
tokens, exactly step 14b's less the 61 PowerShell member tokens; a PowerShell fence in Markdown has
no source.powershell scope and its members stay light blue, as in VS Code.

### A theme that includes another is merged with it, as VS Code merges them (round 11)

Three of TextMateSharp 2.0.4's 21 bundled themes include another file: Dark+ includes dark_vs, and
Light+ and High Contrast Light include light_vs. VS Code reads the two files as one list of rules, the
included file's first, so for each scope the most specific rule of either file wins, and of two as
specific the theme's own. TextMateSharp keeps the included file in a second lookup that it reads only
when no rule of the theme's own applies to the scope, however broad. So Dark+'s "support.type" teal
beat dark_vs's "support.type.property-name" light blue on every JSON key, and Dark+'s "variable"
beat dark_vs's "variable.language" on `this`. Step 14b of round 9 found it; the user chose VS Code's
colours (plan 17, question 26).

`SyntaxHighlighter` now builds every registry over the theme merged as VS Code merges it
(`MergedOptions`): one theme with no include, the included file's rules first and the theme's own
after them in one list, so a rule's place breaks ties across both files, and the editor colours
(`editor.foreground`) of the theme over those of the file it includes. A theme that includes
nothing is handed over as it is. The rule a PowerShell or Less file gets without its parent (above)
still goes last, now after the rules of both files. No fork.

Round 9's corpus, frozen into a copy so both sides read the same texts: 3,206 files, 3,094 of them
tokenized, 1,759,787 lines. Each line went through the highlighter in each theme, before and after,
and each token's colour was checked against an emulation of VS Code (vscode-textmate's rule trie over
the same theme files, include merged) and of TextMateSharp with two lookups and with one; each
TextMateSharp emulation reproduces the real spans of its side on every token of Dark+ and Light+.

| Theme | Lines whose colour differs from VS Code, before → after | Lines whose spans changed |
|---|---|---|
| Dark+ | 974,248 → 0 | 974,248 (JSON 962,423, JavaScript 9,736, C# 1,187, CSS 650, TypeScript 117, Markdown 78, HTML 52, PowerShell 4, Rust 1) |
| Light+ | 974,478 → 0 | 974,478 |
| High Contrast Light | 0 → 0 | 0 |
| The other 18 | unchanged | 0 |

In Dark+ that is 2,891,518 property-name tokens (JSON, JSONC and CSS keys) from #4EC9B0 to #9CDCFE,
13,108 `this`, `self`, `base`, `super`, `arguments` and C# `_` discard tokens from #9CDCFE to
#569CD6, and two C macro names in a Markdown fence from #DCDCAA to #569CD6. Light+ moves the same
tokens to its own colours: JSON keys #267F99 → #0451A5, CSS property names → #FF0000, `this` #001080 →
#0000FF. The tokenizer's state after each line is the same before and after in all three themes
(its rules and scopes; the colour ids it carries differ). Monokai, Quiet Light, Red and Dimmed Monokai
still differ from VS Code on 166,353, 63,784, 17,264 and 6,870 lines, before and after: mostly rules
naming parent scopes (Monokai's "meta.structure.dictionary.json string.quoted.double.json"), which
TextMateSharp does not apply.

Cost: the merge runs once per theme load, and tokenizing is unchanged. The theme file is now read
once per load, not once per registry: idle-gated, pinned, two alternated pairs, least of 300 after
5 s of warm-up, JIT:

| | Dark+ before → after | Solarized Light before → after |
|---|---|---|
| Theme load (the first registry) | 1.666–1.675 → 1.587 ms; 4,519,568 → 4,277,080 B | 1.555–1.596 → 1.535–1.586 ms; 4,297,056 → 4,113,976 B |
| Each further registry (a Markdown text's set of grammars, a PowerShell file) | 0.123–0.127 → 0.067–0.070 ms; 387,384 → 139,736 B | 0.067–0.069 → 0.023–0.024 ms; 230,120 → 46,896 B |

### A long label tests each of its lines against the clip: a binary search measured and declined (round 10)

`DrawText` (both overloads) and `DrawParagraph` test every line of a text against the clip each
frame (`LineOutsideClip`, round 9), and draw only the lines it reaches. Plan 17's round 10, step 14
built a binary search on the line tops for texts of 32 lines or more. It starts at the first line
whose top is at least clip.Top − 2 × the tallest line, and stops at the first top past the clip's
bottom plus the tallest line. The tallest line and a flag saying the tops are sorted were worked
out on the first draw and kept on `TextLayout` and `PipelineTextParagraph` (+8 B each). It was exact by
`LineOutsideClip`'s own sums, and `HultUI.Rendering.Skia.Tests` passed 387/387 with it, including
the 27 cases of `LabelLinesCullTests` (40-line labels). The survey's prototype counted line visits
a step on `text/wheel over a 2,000-line plain label in a ScrollView`: 1,999 → 60, plus 11 probes;
`richtext/type in a paragraph of 600 spans` 77 → 41 + 7; Meridian's Request tab with an 89k body
about 1,906 → 200 a frame.

Measured with `scripts/perf/step-ab.ps1` against 1488ede6, the whole suite, two alternated
idle-gated pairs, i7-14700K on its P-cores (min / median ms, before → after):

| Row | JIT pair 1 | JIT pair 2 | AOT pair 1 | AOT pair 2 |
|---|---|---|---|---|
| wheel, 2,000-line label, min | 0.231 → 0.225 (−2.9 %) | 0.237 → 0.227 (−4.4 %) | 0.234 → 0.226 (−3.7 %) | 0.232 → 0.225 (−3.1 %) |
| wheel, 2,000-line label, median | 0.255 → 0.247 | 0.262 → 0.248 | 0.255 → 0.244 | 0.274 → 0.259 |
| rich text, 600 spans, min | 2.383 → 2.395 (+0.5 %) | 2.373 → 2.388 (+0.6 %) | 2.625 → 2.639 (+0.5 %) | 2.698 → 2.593 (−3.9 %) |

No row moved past 10 % either way and no row's allocation moved (3.1 and 325.6–325.7 KB an op
stayed). The A/A line moved the wheel row 2.4 % (JIT) and 0.8 % (AOT). The win is real but 3–4 %,
under the 5 % bar: the step got 7–10 µs faster for 1,939 lines not tested, about 4–5 ns a line.
Declined. Revisit if a text of tens of thousands of lines is drawn every frame: at that cost a
20,000-line body would spend about 0.1 ms a frame on the scan.

### The itemizer asks the primary face about every character: a mask of found ASCII measured and declined (round 11)

`FontItemizer.Itemize` asks the primary face `HasGlyph` once for every character that no earlier
rule placed: one interface call each, into `SkiaResolvedFont`'s bitset. With round 11's word table
and the U+0300 arm in `Extends` (5e439ac8, 187e981b), the survey's NativeAOT profile put the call at
8.5 % of a long document's line walk. Counted a step (a JIT probe):

| Row | Itemize calls | Primary asks | Of them ASCII | Asked before in the same call |
|---|---|---|---|---|
| text/open a long document in a TextArea | 648 | 116,260 | 116,260 | 101,154 (87 %) |
| text/resize a wrapped TextArea | 668 | 117,547 | 117,547 | 102,128 (87 %) |
| richtext/open 5,000 blocks | 4,643 | 284,349 | 284,349 | 206,776 (73 %) |
| text/ellipsis 1,000 labels resize | 1,055 | 74,426 | 73,401 | 51,823 (70 %) |

Plan 17's round 11, step 1 tried a mask for each call: 128 bits, in two `ulong`s, of the ASCII
characters the primary face was found to have, so a character met again skips the call. Two forms
were tried: an inlined helper that took the two by `ref`, and the test written into the loop's
condition. Measured with `scripts/perf/step-ab.ps1` against 187e981b, the 42 text and rich text
rows, two alternated idle-gated pairs, i7-14700K on its P-cores (min ms, best of pairs, before →
after):

| Row | JIT, helper | JIT, in the loop | AOT, helper | AOT, in the loop |
|---|---|---|---|---|
| open a long document | 2.125 → 2.333 | 2.258 → 2.320 | 2.650 → 2.830 | 2.666 → 2.792 |
| resize a wrapped TextArea | 1.959 → 2.093 | 1.966 → 2.088 | 2.358 → 2.469 | 2.359 → 2.415 |
| richtext/open 5,000 blocks | 7.290 → 7.796 | 7.261 → 7.613 | 8.619 → 9.173 | 8.618 → 9.221 |
| wrap 150 paragraphs resize | 1.795 → 1.894 | 1.757 → 1.887 | 2.036 → 2.139 | 2.023 → 2.086 |

Both forms were slower on every row that itemizes much, by 2–10 %; the other rows moved within
noise, and the A/A lines moved nothing. The answer is already a bitset read behind one well-predicted call, and the
mask's own test and branch in the loop cost more than the calls it saved. Declined.

The width cache (`TextPipeline.Widths`) still finds its entries through `Dictionary.AlternateLookup`
and dispatches through `IAlternateEqualityComparer` on NativeAOT 11 as the word cache did. It was
left on `LruCache`: it makes 595 lookups a step on the long-document row (about 7 µs), and the word
table is made for word keys, so sharing it would need a generic key and comparer layer for less
than any bar.

### A column that scrolls down is measured once for every height forced on it; a row that scrolls sideways is not (round 11)

Plan 17's round 11, step 4 gave a flex column with `OverflowY == Scroll` its unforced measurement
at the same width when a height is forced on it, with that height applied (`LayoutEngine.MeasureSize`,
`ScrollsDown`): it measures its children against unbounded height, so the forced height changes only
its own. Meridian's map list went from 869 to 245 measurements a click.

The mirror case is the same shape: a flex row with `OverflowX == Scroll` measures its children
against unbounded width, so a forced width changes only its own width. It was not built, because it
does not occur. A probe counted every `MeasureSize` of such a row with a forced width: 0 on all 230
perf-suite rows, 0 in the app walks (Junction History, Commit, Branches, Tags, Files search, palette
and Changes; Vesper's panes; Aperture's grid) and 0 on Meridian's map. The two such rows in the apps
(Meridian's request tab strip, Vesper's Brief view) are never measured at a forced width there.
Build it when a sideways strip turns up measured at a forced width: the rule is the column's with
the axes swapped, and its width validity is `WidthRange.Any`.

### A list's item nodes and their labels are made with the tree; a live resize's structure walks tell bounds (round 12)

Plan 17's round 12, step 3 split what Junction's commit file walk pays a key with a reader in a real
window (NativeAOT, 633 diff rows a file): 391 KB on the UI thread over the bridge off, of which the
in-place walk 286.6 KB, the UIA bridge's wrappers 85.5 KB and the diff's id sets 30.6 KB; the raises
0 B (5 a key, 65 provider calls and 65 QueryInterface calls). The bridge's two parts were cut
(aa6b1b29: 980 → 864 KB a key). The walk was examined and kept: it makes the next file's rows as item
nodes (~144 B each), their labels (~220 B, the app's delegate) and the app's row records, which with
no reader are made only for the rows on screen. They are what a reader is given: AT-SPI pushes every
node's name with its cache-add, the walk compares kept labels to tell a relabel, and a list over 2,000
items already serves its items on request, where a relabel is not told and AT-SPI's client keeps the
names it fetched. Serving smaller lists that way, or naming item nodes on request, changes what a
reader gets on both bridges: it needs the user, with a live check in Narrator, NVDA and Orca.

The same step made a live resize wait for the size to rest before its layout refresh (a80941fd). The
walks a drag still makes are the ones its structure changes bring (rows coming into view: Vesper 3 and
Junction 3 a drag of 60 steps, 428 and 181 bounds raised, from 1,645 and 599), told at once because a
reader must hear what came and went. Holding their bounds back while the size changes would mean
walking without writing the boxes and a second walk at rest; not built (2.8 to 5.4 ms of raises are
left in a drag of about a second in Junction and Vesper).

### A prefix table's row-start words are still shaped at every width (rounds 12 to 14)

Plan 17's round 12, step 4 (d84cc784) reads a word a prefix table cuts short off the whole word's
cuts where HarfBuzz says the cut is safe. In Junction's Files view on a Japanese README, NativeAOT,
a resize to 1000 px went from 14,105 HarfBuzz calls to 11,223 (frame 28.1 → 24.7 ms headless). What
is left at a new width is the row-start words: in text without spaces a row's table starts at the
row start, so its first word is a new string at every width, a slice from the middle of the line's
word. Reading it off the line's word would need the script HarfBuzz guesses for the slice (from its
own first character: in Japanese, kana and kanji start rows about equally, and Hiragana, Katakana and
Han are three scripts), safe cuts at both ends, and the advances summed again from the slice's start
(the pens hold sums from the word's start, which a difference of floats does not give back to the
bit); not built. Reading the cuts before looking the cut word up made a 40-frame drag 4 % slower (two
lookups for every hit), so the lookup comes first, after only the last cuts given, which take none.

Round 12 also dropped giving a word the cache holds without cuts its cuts the first time a table
cuts it, for saving 7 calls of 11,223. That was measured only on its fixture, which draws ideographs
evenly: its 11,000 new words a width overflow the 8,192-entry word cache, so the thrash there is the
fixture's own. On real text (README.ja.md of 79,011 characters and README.zh-CN.md of 75,265, made
from installed gettext translations) it is the largest share left, and round 13, step 3 (f72732d6)
built it with a second part: a table's last word, cut by the table's end from a start that is the
same at every width, is read off the word to its natural end (the next space or line end), shaped
once with its cuts. Headless, NativeAOT, UI-thread CPU: Japanese resize to 1000 px 13.5 → 12.3 ms
(HarfBuzz calls 2,086 → 1,119), to 960 14.7 → 11.6 ms; Chinese, a 40-frame drag at 960 logical px
(a 1,440 px window at 150 %) 651 → 337 ms and 88.6 → 2.0 MB, where every new word had evicted one
from the full cache; in a real window there 694 → 381 ms. The cost is the first width that wraps a
line, whose word to its natural end is longer than the table's own segment: Chinese, opening the
file +4 % and the first new width 9.3 → 10.5 ms (+290 KB). A document whose words at one width
outgrow the word cache lets those words go before the next width reads them, and there making them
only shapes more: they are made only while words read again earn more credit than words let go
spend, and both READMEs in one file (154,000 characters) resize within −2 … +7 % of before.

Round 14's review found that cost paid at every new width on Chinese, not only the first: its
gettext text sets spaces around Latin words and `%s`, so each width's table ends in a segment that
starts somewhere new, and 460 to 693 such words were made at each width; 58 % of the characters
they shaped ran past a change between ASCII letters or digits and ideographs on to the next space.
Round 14, step 1 keeps the words and trims what they cost: a table's last segment the word cache
already has is its own answer (no word to its natural end is looked up or made for it), and such a
word also ends at the first change between ASCII letters or digits and other characters after its
start, when that is at or past the table's end. Headless, NativeAOT, UI-thread CPU: Chinese resize
to 1000 px 11.4 → 10.6 ms (808 → 555 KB, 1,433 → 1,141 HarfBuzz calls), to 960 11.5 → 10.6 ms, a
drag at 960 1,928 → 1,353 KB; Japanese to 1000 px 12.1 → 11.2 ms; the 154,000-character file within
±1 %. What is left at a new width is still the row-start words above and short words cut at need.

### A full word cache takes every word: a scan-resistant admission measured and declined (rounds 14 and 15)

A TextArea wraps every row of a document again at each width of a drag, so its prefix tables
walk the document's words in the same order every frame. Least recently used out first, a walk
longer than the cache misses every word: both READMEs in one file (154,000 characters) wanted
~19,000 entries and ~11 MB where the word cache held 8,192 and 4 MB, and a 40-frame drag at 1440
logical px shaped the whole document every frame (157.5 MB and 396,886 HarfBuzz calls). Before
raising the bounds (question 56), plan 17's round 14, step 1 measured four admissions once the
cache is full, which change no bound: a word seen before (the width cache's rule), a word refused
once and taken at its next miss, one miss in eight, and none. Headless, the probe host's counts in
Junction's Files view; the drag at 1440, then at 960:

| Once full | KB | HarfBuzz calls | KB at 960 | calls at 960 |
|---|---|---|---|---|
| every word (as before) | 157,469 | 396,886 | 212,872 | 540,906 |
| a word seen before | 183,906 | 454,541 | 265,884 | 661,886 |
| refused once | 177,020 | 427,155 | 338,127 | 830,452 |
| one in eight | 63,059 | 137,108 | 173,606 | 366,817 |
| none | 76,110 | 239,825 | 137,122 | 384,902 |
| 32,768 entries and 16 MB | 954 | 908 | 5,044 | 5,148 |

None removes most of the cliff, and the first two and the last make README.zh-CN.md's drag at 960
worse (2,572 calls → 5,380, 5,480 and 17,085): a word refused is shaped again at the line search's
next probe in the same frame. No rule can do much better: the walk is about 2.5 times the cache,
and a cache that keeps any fixed share of it finds at most that share. The user approved the larger
bounds (question 56); the word cache now holds 32,768 entries and 16 MB.

Round 15's review read the larger bounds as a cost a step: Junction's Files view on README.zh-CN.md,
a 1,440 px window at 150 %, dragged 1 physical px a step (0.667 logical px), 41.4 → 51.7 KB a step
against round 13. Plan 17's round 15, step 1 found the word cache growing once. Its slots double
only when every slot holds an entry, and the old bound of 8,192 entries never let them pass 8,192.
On that drag the Chinese README's words first pass 8,192, so one step of the 40 makes the 16,384-slot
arrays: 960 KB in that one step. Without that step the drag costs 29.1 KB a step, against round 13's
42.4. The next 40 widths cost 25.9 against 39.8, with no growth and no garbage collection where
round 13's text had one. Japanese first passes 8,192 one drag later, which is why the review saw it
11 % lower. Both READMEs in one file grow once more, to 32,768 slots (1,920 KB). Headless at whole
layout widths, 1 logical px a step, the growth shows too (59.6 → 64.5 KB a step); the review's walk
at whole widths missed it because there the growth came before the measured steps. A table of slots that grows
without copying (pages of entries) would add a step to every lookup to save about 1 MB once per
process; not built.

Real window, NativeAOT, the 4K at 150 % (dpi 144, 120 Hz, GL), client 1,418 → 1,378 px (945.3 →
918.7 logical) and then on to 1,338 px. Round 13's text is round 14's three changes switched off in
the same probe build. UI KB a step agreed within 0.1 KB between the two launches of each side;
UI-thread CPU a step is the minimum of 2, idle-gated, with the sides alternated. Headless at the same widths
gave the same bytes to within 0.6 KB a step.

| Drag | Round 13's text | Now | Now, without the growth step |
|---|---|---|---|
| Chinese, first 40 steps | 42.4 KB, 10.24 ms | 53.1 KB, 9.75 ms | 29.1 KB |
| Chinese, next 40 | 39.8 KB, 10.30 ms | 25.9 KB, 9.92 ms | |
| Japanese, first 40 | 54.2 KB, 9.74 ms | 48.5 KB, 9.88 ms | |
| Japanese, next 40 | 60.2 KB, 10.22 ms | 75.3 KB, 9.96 ms | 51.3 KB |
| Both in one file, first 40 | 5,374 KB, 39.4 ms | 69.4 KB, 17.1 ms | |
| Both in one file, next 40 | 5,533 KB, 40.2 ms | 117.4 KB, 17.8 ms | 69.4 KB |

### A Vulkan window's video loads the GL driver in its first frame: a preload measured and declined (round 14)

The first frame that draws a GPU source on a Vulkan window makes the video interop's hidden GL
context (`SdlVulkanHost.EnableInterop`), and with it loads the GL driver on the UI thread. Plan 17's
round 14, step 8 (question 55 (b)) built the preload behind `HULTUI_GL_PRELOAD`'s opt-in, Windows
only: `SDL_GL_LoadLibrary` on a worker once the device is made, joined only by `EnableInterop`, and
Aperture taking the opt-in as Reel does. NativeAOT probe host built as each app's `Main` builds it,
real windows on the 4K at 150 % (120 Hz), idle-gated, the old and new builds alternated in each
hold; means of 4 and 6 launches (Reel at rest), 4 and 4 (Aperture), 3 and 3 (Reel with a film),
2 and 2 (the empty player):

| | Before | After |
|---|---|---|
| Reel opens a film at rest: Open → "vulkan interop ready" | 96.5 ms | 44.0 ms |
| the same: Open → first window frame | 154.5 ms | 133.1 ms |
| the same: Open → mpv's position past 0 | 196.5 ms | 177.3 ms |
| Aperture's first playback: Open → interop ready | 96.6 ms | 46.1 ms |
| the same: Open → first window frame | 149.4 ms | 138.5 ms |
| the same: Open → position past 0 (streamed) | 236 ms | 230 ms |
| Reel started with a film: device → first frame shown | 150.7 ms | 137.1 ms |
| the same: Open → interop ready / → position past 0 | 58.9 / 177 ms | 59.5 / 162 ms |
| A window that never plays (Reel's empty player): NVIDIA's threads at rest | 4, 113 wakes a second | 5, 123 a second |
| the same: working set / private bytes | 108 / 106 MB | 127 / 132 MB |
| Aperture signed in, before any playback: working set / private bytes | 143 / 153 MB | 161 / 181 MB |

The load saves ~50 ms in `EnableInterop`, but only 11–21 ms reaches the frame: mpv's
`mpv_render_context_create` takes 76–88 ms instead of 49–62 when the driver was loaded seconds
earlier, whether on the worker or on the UI thread (both measured), so most of what the load moved
reappears in the same frame. Started with a film, the load overlaps only ~13 ms before the first
frame joins it. And a session that never plays a video now holds the GL driver: one more NVIDIA
thread waking ten times a second at rest for the life of the process, ~19 MB of working set and
~27 MB of private bytes. The first UI frame was not held (device → first frame: Reel's empty
player 25 ms either way, Aperture 50.3 → 50.9 ms). Declined: a first video frame 11–21 ms sooner,
once a process, against an idle and memory cost on every session that plays nothing. The
off-thread load itself held on WGL: SDL's probe pumps nothing on the calling thread (a message
posted to the worker's queue before `SDL_GL_LoadLibrary` was still queued after it).

### A Vulkan window keeps its video interop's GL context after the last video: a release measured and declined (round 15)

The video interop's hidden GL context and its one-pixel window (`SdlVulkanHost.EnableInterop`) live
until the window closes. Plan 17's round 15, step 8 (media-interop-context-release) let them go,
with the barrier ring, once the last source had given its image back (right after the device wait
that frees that image), and made them again on the next video's first frame. Built as an internal
method behind a switch and measured in a NativeAOT probe host built as Reel's `Main` builds it: Reel
on Vulkan, a 320×180 clip, an Aperture-shaped dispose (the player and the scrubber stills disposed,
8 s rest, two cycles a launch), real windows on the 1440p at 100 % (200 Hz, HDR on, SDR white 240
nits; the 4K was not attached), idle-gated, the switch alternated in two holds; 3 launches kept and
4 released (a cold first launch after the publish left out). Before any clip: private bytes
97.5–99.9 MB, working set 98.4–98.9 MB.

| | Kept (today) | Released |
|---|---|---|
| After the first dispose: private bytes | 155.9–158.2 MB | 147.6–149.7 MB |
| the same: working set | 147.3–149.6 MB | 147.2–148.3 MB |
| the same: GPU memory, local / non-local (DXGI, this process) | 44.7 / 29.2 MB | 38.4 / 29.2 MB |
| the same: "other" private allocations (resident) | 62.9–65.8 (32.7) MB | 53.5–56.7 (32.0) MB |
| The next video: Open → "vulkan interop ready" | — (kept) | 29.2–30.0 ms |
| the same: Open → its first frame drawn (the image lent) | 70.2–77.5 ms | 96.3–106.9 ms |
| the same: Open → first window frame | 62.6–65.9 ms | 85.6–95.8 ms |
| the same: Open → mpv's position past 0 | 103–107 ms | 125–135 ms |

The release took 1.4–1.7 ms, and the next video drew the same picture (the paused frame's middle,
read from the window's own surface: mean 171/171/171 in 8 colours either way; the empty player
16/17/21). But the context itself holds about 9 MB of commit, 6 MB of GPU memory and under 1 MB of
resident memory. The survey's "about 40 MB private and 17 MB resident" was everything the first video
leaves behind, of which the context is a small part: libmpv's and CUDA's process-wide state (five
modules, `nvcuda64` among them, stay loaded: 94 → 99) and NVIDIA's driver, whose `nvoglv64` is also
the Vulkan driver and is loaded before any video.

Over ten cycles (one launch each way, the same dispose and rest) the release also stops a growth of
about 1 MB a video. Each mpv render context made and freed in the long-lived context leaves ~0.9 MB
committed and resident in the NVIDIA driver's own 1 GB reservation (see the next entry); made in a
fresh context each time, that reservation stays level from the fourth video on:

| | Kept (today) | Released |
|---|---|---|
| After the 10th dispose: private bytes / working set | 172.7 / 161.0 MB | 158.5 / 153.9 MB |
| Growth a video, videos 2–10 (least squares): private / working set | +1.23 / +1.10 MB | +0.88 / +0.39 MB (heap noise; steps 5–10 within ±0.7) |
| The driver's reservation, committed / resident, after videos 1 and 10 | 38.3 / 29.6 → 45.8 / 37.5 MB | 38.3 / 29.7 → 41.2 / 31.1 MB |
| GPU memory, local | 44.7 → 45.5 MB | 38.4 → 38.4 MB |
| Videos 2–10: Open → first window frame / mpv's position past 0 | 58.7–82.6 / 98–124 ms | 89.0–103.7 / 128–144 ms |

Declined. After a dispose shaped like the survey's, it frees under 1 MB of working set (0.4 %); the
growth it stops is about 1 MB a film, 7 MB (4.4 %) after ten, for a first frame about 30 ms later
on every video after the first. Nor is it small to make safe: a next episode is opened in the same
turn as the last one is disposed (Aperture's `OpenStream`), so the new player has made its mpv render
context in the hidden context before the old image is destroyed; the release would need every GPU
source to register with the host before its first GL call, not only when it is lent an image, or it
destroys a context a live renderer is in. Between autoplayed episodes it would then never release.

### A player's open and dispose leaves about 1 MB in NVIDIA's GL driver: measured, not ours (round 15)

Plan 17's round 15, step 8 (media-player-cycle-growth) measured ten open, play, pause and dispose
cycles of Reel's player in the same probe host and windows as the entry above: private bytes,
working set, the process heaps (HeapWalk), the managed heap and the threads 8 s after each
dispose, with a region dump after two forced collections. It grows by about a megabyte a cycle,
and does not level off:

| Ten cycles, growth a cycle (least squares, cycles 2–10) | Private bytes | Working set |
|---|---|---|
| Vulkan (two launches) | +1.07, +1.23 MB | +1.02, +1.10 MB |
| Vulkan, dumps only after cycles 1 and 10 (no forced collections between) | +1.36 MB | +1.16 MB |
| GL (two launches, 10 and 8 cycles) | +1.70, +1.97 MB | +1.36, +1.39 MB |
| Vulkan, `gpu-hwdec-interop=no` | +0.88 MB | +0.91 MB |

The managed heap stays at 2.8 MB, the threads fall (27 → 21, the pool trimming), GPU memory
(DXGI, this process) moves under 0.1 MB a cycle, and the process heaps swing ±3 MB with no trend.
All of the growth is in one 1 GB reservation that sits right after the GC's: committed 38.3 → 45.8
MB and resident 29.6 → 37.5 over cycles 1–10 on Vulkan, 55.9 → 70.4 / 37.7 → 48.5 on GL. It is not
the runtime's: with `DOTNET_GCRegionRange` at 4 GB the GC's range shrinks to 4 GB and this one stays
1 GB, and before any video it already holds 31.9 MB on Vulkan and 54.8 MB on GL, which follows the
graphics API, not the managed heap. The controls place it in the NVIDIA driver's handling of mpv's
GL renderer:

- the same dumps and rests with no player: level (31.9 → 32.0 MB);
- the framework's own GPU path with no libmpv (a fake backend whose renderer clears the image it is
  lent, a shared image and its GL objects made and destroyed every cycle): level (37.1 → 37.2 MB);
- mpv drawing with its software renderer (`HULTUI_VULKAN_INTEROP=0`): level (31.9 → 32.1 MB);
- mpv's GL render context made in a fresh hidden context each time (the release above): level
  from the fourth video (41.2 MB).

So each mpv render context made and freed in a GL context that outlives it leaves about 0.9 MB
(Vulkan's hidden context) to 1.5 MB (the GL window's) in the driver: libmpv's or NVIDIA's, not
HultUI's, and not fixed here. The one thing of ours the cycles turned up is fixed: the GL
renderer kept a wrapper over each GPU source's texture, keyed by the source, and never let it go,
so every disposed player's sink stayed reachable with its renderer and its frame buffers. Now the
GL surface lets the wrapper go when the source does (`ReleaseFrameTarget`): the managed heap's
growth a cycle went from +0.22 MB to 0 with a backend that writes a 320×180 frame into the sink's
pixel ring, and from +0.02 MB to 0 with mpv, Open's timings unchanged (videos 2–8, Open → first
window frame 51.6–63.9 ms before, 48.2–76.8 ms after).

### A GL window's first bursts of frames fill a pool in NVIDIA's driver, which then stays level: measured, not ours (round 16)

Plan 17's round 16 survey saw each scrollbar hover on GL add 2–6 MB of resident write-combined
memory (DXGI non-local, the process's GPU-visible system memory, 16.0 → 28.5 MB over five visits in
Vesper; +0 on Vulkan) and asked whether it keeps growing. Step 10 ran fifty visits in real windows
(NativeAOT at aa57a2b2, a 2560×1440 monitor at 100 %, 200 Hz; a sample after every five and after a
30 s rest; every app and renderer with its own warmed NVIDIA shader cache, and no cache file written
in any measured run). DXGI non-local, MB:

| Fifty of them | Before | 5 | 10 | 20 | 50 | 30 s later |
|---|---|---|---|---|---|---|
| Vesper GL, scrollbar hover (28 frames each) | 11.6 | 23.6 | 23.6 | 23.6 | 23.6 | 23.6 |
| the same with `HULTUI_A11Y=0` | 11.6 | 23.6 | 23.6 | 23.6 | 23.6 | 23.6 |
| Junction GL, History's scrollbar | 15.1 | 23.1 | 23.1 | 23.1 | 23.1 | 23.1 |
| Junction GL, palette open and close | 15.1 | 23.1 | 25.1 | 25.1 | 25.1 | 25.1 |
| Junction GL, a toolbar button's hover (2 frames each) | 16.1 | 16.1 | 15.1 | 19.1 | 23.1 | 23.1 |
| Vesper Vulkan, scrollbar hover | 17.3 | 17.3 | 17.3 | 19.8 | 19.8 | 19.8 |
| Junction Vulkan, History's scrollbar | 18.3 | 18.3 | 20.3 | 20.8 | 20.8 | 20.8 |
| Junction Vulkan, palette | 18.3 | 18.3 | 18.3 | 20.8 | 20.8 | 20.8 |

It levels off, in steps of 2–4 MB, and stays for the process's life. On GL all of it is resident
write-combined private memory (Vesper 3.3 → 15.8 MB at visit 5, 14.8 from visit 10 on), so the
working set rises the same +7 to +14 MB once (Vesper 86.1 → 100.2 MB) and then by +1 MB from
visit 10 to 50, which is the managed heap's first allocation budget being touched (no collection
ran; 5.4 → 6.4 MB allocated). It is not ours nor Skia's:

- Skia's resource cache stays at 33 resources and 8.2 MB in Vesper, 53 and 9.3 MB in Junction (65
  and 11.3 after the first palette) through all fifty; its buffers stay at 0.33 MB.
- `glFinish` after every presented frame, so no frame is in flight when the next starts, fills the
  same pool (Vesper +11.0 MB, Junction +8.0 to +8.5), and so does waiting for the previous frame's
  fence (+12.0). It is not frames queued ahead of the GPU.
- One-frame changes fill it too, only later, and to the same ceiling (the button row above).
- It is one pool, not one per kind of burst: fifty scrollbar visits and then fifty palette cycles
  in one launch end at 25.1 MB, the palette's own ceiling.

The survey's windows (the 4K at 150 %, about twice the pixels) grew from higher starting points by
about the same amounts (Vesper +12.5, Junction +9.0 MB). Nothing in HultUI makes it or can give it
back. A GL window whose write-combined memory or DXGI non-local grows over its first bursts should
be run for fifty or more before it is called a leak. Not tried: swap interval 1 during tweens (the
interval stays 0 by design; see THREADING.md).

### Junction's kept texts give the walk's memory back by one collection at rest, not by keeping less (round 17)

Since round 16 (0d624954) Junction keeps the texts of big files whose colours a key cancelled (up to
16 MB), which takes away the re-reads and the gen-2 collections they brought when the reader comes
back. Expert 8 found the window holding +48 MB working set for it. Plan 17's round 17 step 2 measured
the ways out in real windows (NativeAOT, the 4K at 150 % (DPI 144), 120 Hz; expert 8's jbig
scene on bigrepo: the Commit view's file walk, 12 first visits and 12 revisits at 400 ms, 40 held
keys; one build at HEAD with the choice switched in-process, so "keep" is 0d624954's behaviour and
"none" 3224213b's; two holds, the order reversed in the second; 0 foreground takes). Working set,
private and committed MB at the scene's end (28.5 s, 5.5 s after the last key), then after a forced
compacting full collection; the revisit pass's all-thread MB and gen-2 collections; gen-2s in the
scene:

| Choice | End ws / committed | After a full GC ws / committed | Revisits MB, gen-2 | Scene gen-2 |
|---|---|---|---|---|
| keep (0d624954) | 202.7, 202.5 / 92.3, 92.4 | 183.2, 179.9 / 72.8, 69.7 | 367.5, 369.4 / 0, 0 | 3, 3 |
| none (3224213b) | 154.0, 157.3 / 43.7, 46.8 | 144.7, 147.6 / 34.4, 37.1 | 377.8, 372.3 / 4, 4 | 10, 9 |
| **one aggressive collection 1 s into a rest** | **134.0, 134.1 / 23.7, 23.8** | 134.8, 134.6 / 24.5, 24.3 | 369.3, 366.8 / 0, 0 | 4, 4 |
| one compacting gen-2 (large heap compacted) at rest | 182.2, 179.1 / 72.2, 69.0 | 182.9, 179.6 / 72.8, 69.5 | 362.1, 367.8 / 0, 0 | 4, 4 |
| `DOTNET_GCConserveMemory=5` | 175.4, 175.7 / 64.8, 65.4 | 159.2, 155.4 / 48.5, 45.0 | 369.2, 365.9 / 2, 2 | 8, 8 |
| a 6 MB bound (two pairs) | 165.0, 158.9 / 54.6, 48.8 | 151.8, 147.5 / 41.3, 37.3 | 371.6, 376.3 / 3, 3 | 8, 8 |
| drop the texts 1 s into a rest | 202.7, 172.8 / 92.3, 62.6 | 169.0, 172.1 / 58.6, 61.8 | 368.1, 366.0 / 0, 0 | 3, 4 |
| keep them as UTF-8 (one run) | 183.9 / 73.5 | 155.6 / 45.1 | 397.0 / 2 | 7 |

Expert 8's own builds of the two commits read the same (0d624954 202.3 / 92.0 here; 3224213b 154.3
in the survey). The aggressive collection paused the UI thread 8.1 and 12.0 ms, 3.5 s after the
last key. The others fail one way or another: a compacting gen-2 frees the heap and keeps the
committed memory (the collector sizes it from the budgets the walk set), ConserveMemory and a smaller
bound bring back gen-2 collections and the revisits' bytes and keep 20–40 MB more, dropping the texts
frees nothing until a collection, and UTF-8 texts lose the kept walk (its key is the string) and so
cost more than keeping nothing. Pooled buffers were not tried: SyntaxHighlighter takes strings and
keeps the walk by the string.

Built (the commit after 9d427562): once the worker has stood idle 2 s after a walk that kept texts,
one `GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true)` on the UI thread.
A third hold, with the scene followed by a second pass of 12 keys and a rest, alternated with keep and
none: 134.0 / 134.0 MB at 28.5 s (keep 202.5 / 202.6, none 154.5 / 154.7), 141.6 / 141.8 after the
second pass and its own collection (keep 186.7 / 186.4, none 163.3 / 163.8); revisits 369.4 / 371.7
MB with 0 gen-2 (none 377.3 / 377.2, 4); the second pass 382.2 / 385.8 MB, 0 gen-2 (keep 381.3 /
379.9, 1; none 392.5 / 392.7, 4); pauses 9.6 / 10.5 and 7.6 / 7.7 ms, with no frame and no key
between the last frame (25.5 s) and the next key (29.0 s). `ConserveMemory` would also change every
other app, and the apps leave it unset.

### Aperture keeps a picture's decoded copy beside its GPU texture (round 18)

Aperture's `PosterCache` keeps each picture decoded (`SKBitmap`) while Skia also holds a GPU texture of
it. Plan 17's round 18 step 6 measured a real Jellyfin walk (NativeAOT, Vulkan, the 4K at 150 %, a
1440×900 window): back at Home after 20 item pages, private 327 MB against 148 MB before the walk;
decoded pictures 67 MB (210 pictures, 3 heroes 30.5 MB of it); Skia's GPU cache 84 MB, 65 MB of it
textures of live pictures (60 MB not on screen) and 12 MB upload staging buffers. On NVIDIA Vulkan the
GPU memory counts in private bytes, about 1 s behind a purge. With every picture dropped and Skia
purged, private falls to 163–170 MB.

Built (db783234): heroes are kept by their bytes (always the latest 2, up to 4 while they fit 24 MB)
and a hero let go is disposed at once: after 20 pages private 341.5 → 317.1 MB (−7.1 %), DXGI local
148.9 → 137.7 (−7.5 %); a hero let go loads again on Back (2–4 blank frames against 1).

Declined: dropping the decoded copy once Skia has uploaded it (−67 MB, about −20 % private). There
is no device-loss path to make a texture again; a texture belongs to one window's `GRContext`; the
raster and capture paths need the pixels; and decoding again on demand would put 10–35 ms JPEG
decodes on the UI thread. Not tried: a rest-time `PurgeUnusedResources` on Vulkan (about −70 MB at
Aperture's Home), which is framework-wide and needs its own measurement.

### Aperture keeps only the rows of a hero's picture its box can show (round 19, built in round 20)

An item page's hero is asked for at its box's width and drawn `Cover` into a box never taller than
420 layout units, so a 16:9 backdrop shows about half of its rows and a 2:3 poster under a fifth.
`PosterCache` cuts each hero to the middle rows the tallest box at the step below the asked width
can show (one step more for a stand-in), plus 2 rows at each end for the filter
(`HeroRowsPerColumn`), and `HeroBytesKept` went from 24 to 12 MB so the same number of heroes is
kept. Plan 17's round 19 step 11 built it and declined it for pixels; the user saw the frames on
2026-11-25 and accepted them (question 82 (b)), and round 20's step 1 built it again. Measured on
the lab Jellyfin as a library user (NativeAOT, Vulkan, the 4K OLED at 150 %, 120 Hz; 6 item pages
and back to Home, in a 1440×900 window and then in the monitor's work area, 3840×2088; base and band
alternated over two holds; the mean of two pairs, read before any rest purge):

| At Home after 6 pages | Hero pixels MB | Picture textures MB | DXGI local MB | Private MB |
|---|---|---|---|---|
| 1440×900 | 19.3 → 11.4 (3 heroes) | 35.1 → 27.2 | 102.0 → 93.2 (−8.6 %) | 239.2 → 220.1 (−8.0 %) |
| filling the 4K | 19.3 → 8.6 (3 → 4 heroes) | 43.2 → 32.5 | 190.5 → 182.3 (−4.3 %) | 286.6 → 263.9 (−7.9 %) |

The server sends no backdrop larger than its original (most were 1920×1080, one 3840×2160, one
1280×720), so filling the 4K saved far less than heroes of 33 MB each would.

The frames are not the same, and the user accepted that. Cutting the band moves the coordinates
Skia samples the picture at by float rounding, on the GPU and in raster alike: each hero frame of
the real window differs from the base's by one level (1 of 255) in 112–4,830 pixels, 0.009–0.206 %
of the hero's pixels, all inside the hero; most such pixels differ in one colour channel, up to
14 % of them in two or three, each by one level. Headless frames of five picture shapes in seven
windows differ by one level in at most 0.051 % of the hero's bytes, and never outside the hero. A
band aligned to 64 rows still differs, and so does one drawn without mipmaps in four of nine shapes
tried (whole rows, up to 16 levels), wherever a row's position rounds the other way. A window
narrowed by more than one step before its new picture lands draws the old band zoomed (76 % of the
hero's bytes, up to 60 levels) until it does; once it lands, the frame is within one level again.

### A ref's lock file alone is a working-tree event, not dropped (round 13)

Plan 17's round 13, step 1 stopped Junction's repository watcher from reading a ref transaction
that changes nothing as a ref moving: git creates the ref's lock and deletes it, and the folder
reports a Changed. Every `git fetch` does it for the remote's HEAD, so a fetch that brought
nothing read the log, the branches and the tags again. Two ways were measured. Dropping such
events costs least (headless, the background fetch with nothing new: 3 git commands and 1.5 KB on
the UI thread a sweep in the survey's prototype, against 5 and 24 KB told as a working-tree event,
and 17 and 254 KB before), but over 53 real git operations it left 4 unheard: `merge --abort` and `cherry-pick --abort` (a reset that writes only HEAD's
reflog), `reflog expire` and `worktree add` of an existing branch, whose only sign in the watched
folders is a ref's lock. So they are told as working-tree events, which read the status and the
worktrees, and the reflog panel keys on the data generation. A reftable repository's lock alone
(`tables.list.lock`) is not heard at all: reftable writes reflog entries into its tables, so
every move there renames `tables.list`.

### The app's own action is forgotten by the watcher, not fingerprinted or paused (round 13)

Plan 17's round 13, step 4 stopped Junction reading the repository twice after its own actions
(its `RefreshAll`, then the watcher's event for the same writes 300 ms later). The survey proposed
two ways. A fingerprint of HEAD, the refs and the config, read before the action's reload and
again at the event, costs one or two git commands at each end and must be read before the reload
starts, so it delays every action's reload by a git command. Pausing the watcher around the app's
commands loses an outside change made during the pause. What was built is neither: the watcher
forgets what it heard before `RefreshAll` (all of it was made before the reload's loads read the
repository) and tells what it hears after, so no change is lost and no git command is added. An
in-app checkout: 28 → 15 git commands headless (14 with no watcher at all), 28 → 17 in a real
window. A change the watcher hears late (its file-system event delivered after `RefreshAll` ran)
is told and read again, as before.

### A Vesper navigation's bridge time is UI Automation's own work on events a reader needs (round 13)

Plan 17's round 13, step 5 (b) split what the UIA bridge does when Vesper opens or leaves a folder or
opens its viewer. Real window, NativeAOT, the 4K primary display at 150 %, with the desktop-wide UIA
listener this machine always has (it takes our events and never asks for the window's root). The
UI thread's CPU was read with `QueryThreadCycleTime`.

- **Expert 8's scene** (30 navigations 100 ms apart between folders of 61 and 28 files, pointer on the
  list): "other" is 31–34 % of the six frame phases, against 1 % with `HULTUI_A11Y=0`. That is
  0.80–0.88 ms a navigation.
  - The bridge takes 0.59–0.62 ms of the UI thread's 2.38 ms a navigation (1.75 ms with it off).
  - 51 raises take 0.46–0.49 ms of CPU and 0.60–0.71 ms of wall time: 36 Name, 13 BoundingRectangle
    and 2 StructureChanged.
  - The in-place walk takes 0.07–0.09 ms. It runs 1.5 times a navigation, always structural, and
    builds no tree. Wrapper upkeep takes about 0.02 ms.
- **Each raise of those kinds** gets 13 provider calls and 13 QueryInterface calls on the UI thread,
  inside the `UiaRaise…` call:
  - GetProviderOptions 5 times, the host provider 3, the fragment root 2, the runtime id, the native
    window handle and one Navigate.
  - With every call timed, our answers take under 2 µs of a raise's 13.5–14.4 µs. The rest is UI
    Automation's own work.
- **Enter into a folder of 200 files, Backspace out:** 35 raises, 29 of them Name (the 26 rows that
  kept their index, the pane, its title button and its footer). They take 0.48–0.52 ms of the UI
  thread's 2.5–2.7 ms.
- **The viewer:** opening it takes 0.29–0.30 ms over 2 frames, with 8 raises. Its 179 KB are the 300
  lines' item nodes and labels. Closing it takes 0.21–0.22 ms with 3 raises.

Every event describes a change a reader can still reach. Rows that kept their index got another
file's name, and the breadcrumb's buttons got another folder's name and place. None was told twice.
Rows that left raised nothing, and each list's change of children was one event. So nothing was cut.

Telling a bulk rename another way changes what a reader hears, and needs the user with a live check
in Narrator and NVDA. One way is a single ChildrenInvalidated on the list instead of the rows' Name
changes. Another is no Name change for rows no client has fetched, a finer form of question 50's
gate.

### A spreading row item's base is its max-content width: rows only, opt-in leaves (2026-11-17)

A row item of auto basis whose content grows with the room (a row with a `FlexGrow` child) took
all the room offered as its base, against CSS (§9.2: the base is max-content; grow runs only
after). The fix gives such an item its max-content width as its base, under three limits:

- **Rows only.** A column's max-content height depends on its width, so it is no constraint-free
  number to keep, and apps lean on a column of auto height filling the room (the many
  `FlexShrink(0)` headers). Grid `auto` tracks are a follow-up with the same query.
- **Known without measuring, or nothing changes.** The width comes from labels' lines, empty
  boxes, set widths and sums of them (`Element.MeasureMaxContentWidth`, +∞ by default). Anything
  else (a scroll view, a grid, a percentage, a control drawing its own content) keeps the
  measurement made before, so split panes holding lists keep splitting evenly.
- **Measured once.** The item's height is measured when flexing has given it its width, not at
  the room as well: two measurements per level would double at every nested row.

Found by an application team (finding 8). The layout audit across every suite lists the boxes it
moves.

### After-layout work is an element event, not a canvas drawn at any size (2026-11-17)

An application team re-fitted a toolbar from a 0×0 canvas's `Draw`, which never ran: a box of
no area meets no clip. Drawing is no layout hook at any size (a frame that changes nothing
draws nothing, nor does a minimized window, and state set while drawing shows a frame late),
so the fix is `LayoutChangedEvent` (`.OnLayoutChanged`), not a canvas exempt from culling:

- **Told after the layout, laid out before the drawing.** The window tells each changed box once,
  after the frame's layout passes, then styles and lays out what the handlers marked, so the
  frame drawn has it. `RequestPostFrameCallback` drew every such change twice.
- **Bounded.** Four rounds a frame; what is still changing is told in the next frame, with one
  warning. A handler that grows what it measures costs a frame each time instead of hanging one.
- **Free until used.** The `Layout` setter notes a box only after some element has listened, and
  only for the engine running the pass. No per-element field: the box last told lives in a weak
  table keyed by the element.
- **Canvases are still culled by their box.** Exempting them would draw every canvas a scroll
  view holds off screen.

### An application team's fixes that HultUI built another way, or not at all (2026-11-17)

An application team sent 23 findings (checked on 4a2d3d84). Their analysis held up, but several
of the fixes they proposed would have broken something. These are the designs set aside, so
they are not proposed again without the reason in hand:

- **A read-only `Key` on `ComponentHost` (finding 1).** `Key` is not virtual and every patch
  rewrites it, and hosts with no key (a single slot, Tabs, Expander, VirtualList) meet the same
  bug. `TreeDiffer.CanPatch` refuses two hosts of different components instead.
- **One window key event, stopped by `Handled` (2).** The dispatcher ignores `Handled`; only
  `StopPropagation()` ends a route. An idle timer needs every input and must not stop any, so
  it is a second event: `Window.PreviewKeyDown` (stoppable) and `Window.InputActivity` (not).
- **A dropdown's choice as its value alone (4).** No reader heard it: UIA offered a value only
  for text fields and documents, AT-SPI none. The choice names a control the app left unnamed,
  and a named combo box gets a read-only Value pattern.
- **`Placement` redefined as the visible rectangle (10).** Every saved placement would grow by
  the invisible borders once. `Window.VisiblePlacement` is a separate property.
- **A remount that rebuilds, or a public `MarkDirty` (12).** A rebuild on every remount defeats
  kept parts; a public `MarkDirty` skips an app's own wrappers and rebuilds mid-dispatch. A
  parent asks through `[Reactive]` properties, a method of the child's that calls `MarkDirty`,
  `Part.Place(stale: true)` or `PartGroup.Invalidate()`; `Component.Mount()`'s doc says so.
- **Text fields that stop the keys they take (13), or a `KeyChord` that skips handled keys.**
  Stopping hides keys from the field's ancestors (a search box's Up and Down, Esc closing a
  dialog), and apps such as Aperture mark their own matched keys handled. Fields set `Handled`
  on the keys they act on, stop nothing, and `KeyDownEvent.TargetTakesText` tells a chord a
  field took the key.
- **`Resized` raised on a move (17).** A move changes no size, and a move onto a monitor at
  another scale already raises it. `Window.Moved` and `Window.DisplayChanged` are their own
  events.
- **Exact label matching by default in `GetByLabel` (23).** It breaks labels such as "Email:".
  The nearest label decides instead, matching or not.
- **Dropping an image's CPU bitmap after upload (19): declined.** The GPU copy is Skia's
  evictable cache; Vulkan drops textures on resize, each window has its own GPU context, and
  the raster renderer, headless tests and `IntrinsicSize` read the CPU copy. HultUI handles no
  device loss to re-upload from.
- **A colour-space tag on `FromPixels` (20).** Only the Vulkan renderer could honour it, and
  decoding from files drops ICC profiles anyway. Converting to sRGB at decode is the better
  form, at low priority.
- **A real-time floor on locator waits by default (22).** It slows every failing wait, and
  frames pumped while waiting move virtual time past the timeout, which tests assert. The form
  to build is opt-in, pumping zero-length frames.

Two are open in a smaller form than proposed: a cross-window drag (16) starts with
`Window.DragPosition` and a `DragMove` event, since a full session needs the windows' stacking
order and Wayland gives no positions; image seams (18) want a per-draw antialiasing switch,
left on by default, plus an antialiased clip.

### The Windows bridge waits for a client to ask for a window's root (round 16)

Plan 17's questions 50 and 66, decided by the user on 2026-11-16 and 2026-11-18 after two live
listening runs with Narrator and NVDA. `UiaClientsAreListening()` says yes on any desktop with a UI
Automation client, and this desk always has one that takes events and never asks for a window's
root (0 root asks in 16 launches). For it every window built its accessibility tree, kept it up to
date and raised every change, and the client made about 13 provider calls an event.

- **Built:** a window builds its tree and raises events only once a client has asked for its root
  (`WM_GETOBJECT` with `UiaRootObjectId`). Each window has its own gate; it never closes. The tree is
  built inside the ask when the window has nothing to draw, so the client's first reads find it.
- **"A client listens" (`AccessibilityClients`) waits for the same ask, for the whole process**
  (question 66 (a)): a terminal's settle timers and announcements, text versions and a CEF page's
  tree start at the first ask. The terminal takes the place it announces from as that ask's tree takes
  it; a subscription to `AccessibilityClients.ActiveChanged` was measured and dropped (a static event
  holds every terminal whose window was disposed without an unmount).
- **What it gives up:** a client that only listens for events and never asks for a root hears
  nothing from a window nobody has asked for. Readers ask for the window they read. The cost and the
  checks are in `docs/ACCESSIBILITY-PLAN.md`, "The gate on Windows".
- **No switch.** `HULTUI_A11Y=0` and `HULTUI_UIA_EVENTS=0` stay; the prototype's `HULTUI_UIA_GATE=0`
  was not kept.
- **Linux is unchanged:** AT-SPI's `org.a11y.Status` already says whether a reader runs.

### Built-in text is a class with a virtual member per string, not resource files (plan 25, step 1.3a)

`HultUIStrings` has a member for each string HultUI shows or says, English by default; a translation
overrides them. Declined:

- **`.resx` with satellite assemblies.** Trimmed and NativeAOT builds would need extra care, each package
  would carry files per language, and a plural rule is still code.
- **A dictionary with string keys.** A misspelt or missing key shows only when the app runs, and a sentence
  with a number in it needs a format string that cannot choose a plural.

**The table is process-wide**, not a property of `Application` or `Theme`: the accessibility bridges ask for
text on their own threads, with neither at hand. Controls read it when they show text instead of
keeping it, so a change of language is one rebuild and one walk over the tree. The few that keep parts
write them again in `Element.OnStringsChanged`.

**Media, web views, charts and diagrams each have a table of their own** (step 1.3b), so that an app
without video has no player's words to translate. The bridges and the terminal use `HultUIStrings`: their
few words do not earn a table each. Three things that look like text stay as they are, because something
finds by them:

- **`MediaTrack.Title`.** Apps save it with a file, to find the track again. Menus show `DisplayTitle`.
- **`Shortcut.Group`.** `ShortcutMap.Find` takes it.
- **AT-SPI's role names and an action's `GetName`.** A client's own library translates a standard role by its
  number and never asks the application, so `GetLocalizedRoleName` in the app's language would reach
  nobody. Only an action's `GetLocalizedName` is asked for.

**How numbers, dates and times are written comes from .NET's culture, not from the table** (step 1.3c). A
person can want English text and a decimal comma, and the system already knows which. Controls ask for the
current culture each time instead of keeping the one they were made with, so `Strings.Use` moves those on
screen too. Units stay the international symbols ("µs", "MB"): a language with its own, such as "Mo" in
French, is understood with ours, and no app has asked.

**A chord has two texts, `ToString` to save and `ToDisplayString` to show**, not one with a setting. A settings
file written in German must open in English. Making `ToString` the shown one would have changed what every
app saves.

**`ContextMenuItem.Chord` does not bind the key.** A menu that is closed is not in the tree, and its items are
often made only when it opens, so there is nothing there to listen. `ShortcutMap` and the app's handler do.

### No language is told until the app gives one (plan 25, step 3.4)

`Strings.Language` is null by default, and then no reader is told a language. Declined:

- **The culture, as AT-SPI had it.** `CurrentCulture` is how numbers are written. An English app on a Swedish system
  said it was in Swedish.
- **The language of the strings table.** A table is a class with no language, and most apps have no table: their
  own text is in one language, and HultUI cannot know which.
- **The app's language for what a field holds.** The user may write in any language. The field's name has the app's
  language, and its text only one that the app gave the field or something around it.
- **A rule in the accessibility audit.** It checks a view in a test, where the app's `Main` has not run, so it would
  report apps that do set it.

**The language of an element is looked up when it is asked for**, by walking up from it, and not kept in each. Few
apps set any, and until one element has one the lookup is one test of a flag. After that, a tree of 4,500 nodes
20 levels down takes 1.15 ms to build, not 1.10.

### An unhandled exception ends the application unless the app says otherwise (plan 25, step 1.4a)

`Application.UnhandledException` tells the app; `Handled` goes on ([ERRORS.md](ERRORS.md)). Declined:

- **Going on by default.** It hides bugs, and only the app knows whether its own state is still good.
- **A `try` around `Run()`** in the app. It cannot tell what failed, or what is left of it.
- **A `catch` for every element that is drawn.** The frame has one. Which element failed comes from an
  exception filter in the renderer, which runs only when something throws, and the frame is drawn again
  without that element: half of it is on the surface by then, with its clips and transforms still pushed.

**With nobody listening, nothing is caught**, but for what an `ErrorBoundary` takes. Every place that runs app
code has a filter (`UnhandledExceptions.Catches`) that is false then, so a debugger and a crash dump show the throw itself, as
they did before. The event dispatcher has its catch in a method of its own, called with a listener only: the
JIT does not inline a method that has one, and in the dispatcher itself it made every event slower.

**The app is told when its answer can take effect**, not always where the exception was caught. A write from
inside a build is ignored by that build, and what is marked during a frame is wiped with the frame's own
marks. So an error from inside either is held until it is over.

### An application in the tray keeps its window, and the system draws the menu (plan 25, step 3.3)

`Window.Hide`, `ExitMode.OnQuit` and `TrayIcon` ([DESKTOP-INTEGRATION.md](design/DESKTOP-INTEGRATION.md)). Declined:

- **Closing the window and building it again** as the way into the tray. It loses what the person had open,
  and the next show pays for a new window. `ExitMode.OnQuit` still allows it.
- **A menu of HultUI's own at the icon.** On Wayland an app cannot place one there, a screen reader would not
  find it where the desktop's menus are, and it would look like no other icon's menu.
- **Asking SDL whether there is a tray on Linux.** SDL looks once, closes the D-Bus connection it shares with the
  rest of SDL when it finds none, and does not register again with a panel that starts later. HultUI watches
  the panel itself.
- **Global hotkeys.** Three systems with three sets of rules, and no app here needs one.

### An error boundary replaces its content, also content that had worked (plan 25, step 1.4b)

`ErrorBoundary` ([ERRORS.md](ERRORS.md#a-part-that-may-fail)) shows its fallback when a rebuild inside it
fails, not only when the first build does. Declined:

- **Keeping the old content after a failed rebuild.** It looks right and may be wrong, and the user gets no error and
  nothing to press. Typed text and scroll positions in that part are the price.
- **Staying on the fallback until `retry` or a new key**, as React does. The parent's build has the new
  input, such as another report's id, and an app that forgot the key would show the old error under the new title.
- **Telling the listener at every attempt.** A listener that shows a toast builds the component around the boundary,
  which tries the content again, which fails: without end. The same error is told once until `retry`.

**Its content is part of the parent's build**, not a component of its own. The functions capture what that build
has, and what they read is what it builds again for. After a failure or a retry on its own the boundary follows what
they read by itself, until the parent builds next.

**Which boundary an error is for is looked up when something throws**, not kept in each element. A component builds
before it is in any tree, so its parents cannot say. Each thread keeps a short list of what is being made instead
(`Making`), and that is all a boundary costs an app that has none.

### Disabling is one setting on any element, and covers what is inside it (plan 25, step 2.1)

`Enabled(false)` ([ELEMENTS.md](ELEMENTS.md#enabled)) is kept in `Element` and answered where input is handed
out: the dispatcher, focus, hover, the cursor, menus, drags and readers' actions. Declined:

- **A setting per control**, as `ButtonElement` and `ToggleSwitchElement` had. Every other control would
  have to stop every kind of input itself, and a form of them would need each one set.
- **Moving the focus away** when the focused element is disabled. A form disabled while it saves would lose the
  user's place, and a reader would announce the move.
- **Taking a disabled element out of the hit test**, as CSS's `pointer-events: none`. The click would go to the row
  behind it, and its tooltip could not say why it is off.
- **A disabled colour for each control.** One opacity works for an app's own controls too. It is applied
  at the outermost disabled element only, as one group.

**Each element knows whether something above it is disabled** (`_disabledAbove`), kept as its parent or the
setting above changes. Walking up at each question would have cost every press, pointer move and Tab.

**`ReadOnly` and `MaxLength` sit where a field's edits go in** (`Replace`), so typing, paste, an input method, undo and
a reader are all covered. An input filter was declined: `NumericUpDown` and `MaxLength` cover the ordinary cases,
and a filter that refuses characters stops input methods and confuses readers.

### A form field is an element of its own, and the framework checks no values

`Field.New(label, control)` draws the label, the star, the error and the hint, and tells screen readers the same, from one
call each. There is no validation framework: rules, and when to show that one is broken, belong to the app.

- **Not `.Label(...)` and `.Error(...)` on every element.** A control has no place to draw them; it would have to wrap
  itself in another element, which breaks its refs, sizes and keys.
- **The control is not looked for.** With something beside it the app gives its ref. A guess would be silent when wrong.
- **An error is announced only after the control was left.** Told earlier it interrupts, and on the focused control
  a reader says it already.

### An element that leaves is out of the tree at once, and only its picture fades (plan 25, step 3.1)

`.Exit(Motion.Fade(…))` draws a removed subtree a while longer ([design/ENTER-EXIT.md](design/ENTER-EXIT.md)). The parent keeps
it beside its children, and only the renderer looks there. Declined:

- **Keeping the element in the tree, marked as leaving.** Focus, hit testing, Tab, the accessibility tree, the differ and
  every app that walks `Children` would each have to know. A modal dialog would keep the keys while it fades.
- **Siblings that wait for the space.** The page would move twice, or late. An app that wants it animates the height.
- **A bitmap of the element as it was.** It costs a render target the size of the element, is blurred at another scale,
  and cannot be made in the frame the element leaves, which has nothing to draw into yet.
- **The app's `Opacity`** as what fades. A rebuild writes it and a hover style gives it back, both in the middle
  of a fade. The fade has a level of its own.
- **An exit for rows of a `VirtualList`.** A scroll takes rows away all the time, and nothing tells that from a row
  that was deleted.

**A closed popup's components wait with their builds until it has faded.** Closing an overlay unmounts nothing, and a
choice in a popover usually changes what the popover shows. It would change in front of the user as it goes.

### A popup is held to its window by its own maximum size, not by the layout engine (plan 25, step 2.5)

No popup may be larger than its window less a margin. There were three places to say so.

- **A flag in `LayoutEngine`** (the root's constraint is a limit, not an offer) was rejected. It is asked of every
  element in every layout, and it does not help: the engine shrinks boxes to nothing before anything overflows, so
  what is to scroll, and what is to stay in view, still has to be said for each kind of popup.
- **Each popup by itself** was rejected. There are a dozen of them, and an app's own overlay would have been forgotten.
- **Chosen: `PopupFit`, one per overlay.** It writes the popup's `MaxWidth` and `MaxHeight` before the layout and gives
  the app's own back when the window grows. A popup that wants more than that implements `IFitsWindow`. Popups that
  fit pay one comparison and a walk over their elements.

**A popup scrolls with `overflow: auto` semantics**, which `ScrollView` does not have. A `ScrollView` lays its content
out with no limit down, so a list in a dialog would keep its height and push the buttons out. `PopupScrollElement`
lays out as a box with its overflow hidden, and scrolls what is left over. It is internal: an app's page has `ScrollView`.

**An app's own overlay is held only when it is larger than the window**, not when it is within the margin: one made
as large as the window on purpose stays so.

### A table's cells are made when a reader asks, and its keyboard still moves by row (plan 25, step 3.2)

A `TableView` tells its rows as it did, and its columns as one object on the list. Each bridge makes a cell from
the two when a client asks for it.

- **Not a node for every cell.** 200 rows of six columns would be 1,200 nodes more to build, compare and tell on
  every change, for cells nobody may ask about. A sort or a scroll costs what it did.
- **Not cells only for rows on screen, as nodes.** Every scrolled row would come and go in the tree with all its cells,
  and a reader could not read down a column past the edge.
- **The keyboard does not move by cell.** WPF's `ListView` with columns and Explorer's list move by row and are read by cell
  with the reader's own keys, and so is ours. A keyboard that moves by cell belongs to a grid that is edited, which
  `TableView` is not, and would change the keys of every app that has one.
- **A cell is a text to UI Automation, not a custom control.** Narrator says "custom" before every cell of WPF's
  `DataGrid`, which says so, and nothing before those of its `ListView`, which are texts. A cell with a control in it, in the
  row that holds the focus, is a custom one, as WPF's is.
- **We do not say that we are WPF.** NVDA's Ctrl+Alt+arrows work in a native table only where the class is
  `ListViewItem` and the framework `WPF`. Saying so would bring NVDA's other rules for WPF with it. Its object keys
  reach every cell.
- **The sort is in the header's name** ("Size, sorted descending"), as before. Neither native table we heard tells it any other
  way that a reader says.

### A link in a text is a place inside the text's element, and each is a Tab stop (plan 25, step 2.3)

A link ([FOCUS.md](FOCUS.md#links-in-text)) is a range of a label's or a document's text. The element keeps the
keyboard focus and knows which link the keyboard is on (`LinkNodes`), and a reader is told of that link as it is
told of a menu's highlighted entry. Declined:

- **An element per link**, to hold the focus. The text would no longer flow, wrap and select as one, which is why
  links are ranges in the first place. A hidden element per link would be laid out, hit-tested and
  walked for nothing.
- **One Tab stop per text, with arrows between its links.** Browsers stop at each link, and the arrows
  scroll a document and move a caret already.
- **AT-SPI's Hypertext and Android's clickable spans.** A child node works in all three bridges. Add the
  others if a reader needs them.
- **A theme's link colour as the default look.** It has to stand out from the text around it and from what is
  behind both, whatever colours the app gave them. An underline in the text's own colour always does.

**An editable document's links are no Tab stops.** Tab indents and goes to the next cell there, and Enter breaks
the line. The editor's context menu has "Open link" for the keyboard.

### The terminal's way out is a chord of its own, and its keyboard selection is a mode (plan 25, step 3.5)

The program in a terminal needs Tab, so [Ctrl+Shift+L leaves it and Ctrl+Shift+M selects](design/TERMINAL.md#input).
Declined:

- **F6, Ctrl+F6 or Ctrl+Tab as the way out.** VS Code moves between its parts with F6. Midnight Commander,
  htop, Far and byobu use F6 or Ctrl+F6, and an app with tabs has Ctrl+Tab. A program in a terminal cannot tell
  Ctrl+Shift with a letter from Ctrl with it, unless it speaks the kitty protocol, so none misses this one.
- **A key that gives Tab back to the window until it is pressed again** (Ctrl+M in VS Code). It is a state
  to remember with nothing on the screen for it, and Ctrl+M is Enter to a program.
- **Escape, or Escape twice.** Vim, a shell's vi mode and every full-screen program take it.
- **Shift with the arrows selecting at once, without a mode.** Shells and editors in the terminal use these keys
  (PSReadLine selects with them), and there would be no place to start from but the program's cursor.
- **A second chord for the way back.** The mode and then Shift+Tab does it, and every chord is one more that an app or
  a program may have.

**The terminal's own chords come after the app's.** An app that already used one keeps it, and `Rebind` finds the
terminal another.

### The highlighter's regex engine is managed (2026-12-28)

`HultUI.Syntax` ran its grammars on Onigwrap, a native build of Oniguruma. Oniguruma ended on 2025-04-24, so the C
code that read any file a user opened got no more security fixes. TextMateSharp 3 replaces it with GregsEx, a managed port of
Oniguruma 6.9.10, and `HultUI.Syntax` moved from 2.0.5 to 3.0.2 (approved by the user). A mistake in it can cost time or
throw, and both are caught (the budgets, and a line that throws draws plain). It cannot overwrite memory.

The other ways out were a maintained Oniguruma fork shipped as HultUI's own native, a translation to .NET's `Regex`, which
lacks constructs the grammars use, and a tokenizer with no TextMate grammars. All cost more and gain nothing over this.
**The risk taken:** GregsEx was about two months old and has one author. If it fails us, TextMateSharp's 2.x line still runs on
Onigwrap.

**The colours are the same where the grammars are.** 3,080 files with 73 extensions or names (this repository and 12 open-source ones,
768,658 lines, 1,616,950 spans in Dark+) went through both engines with TextMateSharp 3.0.2's grammars: every span is identical, on
JIT and on NativeAOT. Against 2.0.5 as it shipped, 420 files change, all from its grammars and the choice of one: XML comments are
coloured, C++ and `.h` files use the C++ grammar rather than C's, `.gitignore` its own rather than a diff's, `.html` the one VS Code
uses, and CSS is newer.

NativeAOT, Linux x64, four cores of a cloud container, the least of a few runs:

| | Onigwrap (2.0.5) | GregsEx (3.0.2) |
|---|---|---|
| C#, `TextElement.cs`: first / again | 127 / 83 ms | 25 / 5 ms |
| JavaScript, undici's `fetch/index.js` | 503 / 330 ms | 61 / 15 ms |
| Rust, ripgrep's `main.rs` | 51 / 47 ms | 5 / 2 ms |
| Markdown, `README.md` | 48 / 10 ms | 36 / 1 ms |
| Kept after the first JavaScript file (managed memory only; Onigwrap's own is not counted) | 2.1 MB | 4.7 MB |
| One line of JavaScript, 2,000 / 32,000 characters, no budget | 812 ms / not run | 1 / 19 ms |
| One line of C#, 2,000 / 32,000 | 330 ms / not run | 1 / 24 ms |
| One line of C++, 2,000 / 32,000 | not run | 15 / 275 ms |
| One line of JSON, 8,000 / 32,000 | 109 ms / not run | 2 / 7 ms |

**Hostile lines.** Every bundled grammar was given 2,000 characters of each of 41 repeated pieces (`<a `, `((`, `a::` …), after
nothing, `x = ` and `class A`, 7,503 lines on JIT. The 250 ms budget is looked at between matches, so one match can overrun it: GregsEx
took 0.5 s at most and passed 260 ms on 13 lines. Onigwrap took 59 s on `<a <a <a …` in C#.

**What it costs.** The first C++ file, `.h` files included, allocates 156 MB in 0.2 s and keeps 16 MB until the theme changes, where it
took 3 MB. That is mostly the C++ grammar: on Onigwrap the same grammar allocates 32 MB, adds 51 MB to the working set (GregsEx:
146 MB) and keeps 13 MB, and it colours a 5,210-line header (Redis's `server.h`) three times slower.

**The limits on a long line** were left as they were here, and raised after it: see the next entry.

Two tests rested on the old engine. `ATokenizeAllocatesLessThanTokenObjectsWould` counted the spans a tokenize returns, which used
to be lost in Onigwrap's match results and are a fifth of an XML tokenize now: they are left out. Junction's tests of a walk left part-way
waited 300 ms, in which the walk now finishes: they hold it at a line instead (`HeldWalkClock`).

### A long line is coloured on its first 20,000 characters (2026-12-28)

It was 2,000, and 8,000 in JSON and XML, for an engine whose time grew with the square of a line. The user asked for more now that the
engine is managed. It is 20,000 for every language but C++, CUDA and shell scripts, which keep 2,000 (`SyntaxHighlighter.LongLine`,
`SlowLongLine`). 20,000 is also where VS Code stops, though it then gives the line no colour at all.

**An ordinary line is no limit any more.** Its time grows with its length. 32,000 dense characters, no budget, NativeAOT, Linux x64, in ms:

| JS | C# | Java | Go | Rust | Python | CSS | PowerShell | Markdown | SQL | shell | YAML | HTML | JSON | XML | C++ |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 19 | 24 | 13 | 21 | 11 | 41 | 43 | 11 | 10 | 16 | 9 | 28 | 31 | 7 | 6 | 275 |

**A hostile line is.** The 250 ms budget is looked at between matches, so one match can overrun it. Every bundled grammar was given lines
of 41 repeated pieces after three starts, and of every pair of 39 characters. The worst line of each grammar, in ms:

| Characters | C++ | CUDA | shell | Less | C# | AsciiDoc | any other |
|---|---|---|---|---|---|---|---|
| 2,000 | 427 | 436 | 23 | | 319 | | under 300 |
| 5,000 | 2,941 | 2,891 | 178 | 61 | 553 | 165 | under 260 |
| 20,000 | 20,987 | 20,320 | 2,602 | 571 | 464 | 361 | under 270 |

C++ and CUDA take the square of `a::a::a::…`, and the shell of `<<<<…`. Nothing can stop them there, so they keep the limit they had. So
does a text that can reach one of them, such as a Markdown file with a C++ or a shell fence, a Ruby file with a shell heredoc, and any Julia,
Typst or LaTeX file (`EmbeddedLanguages.SlowOnLongLines`). The whole text has the lower limit, not only the lines in the
fence: a grammar can enter another in the middle of a line, and the state a line starts in does not say which. Through `SyntaxHighlighter`
itself the worst of 16,873 texts, each with a line of 25,000 characters, took 0.54 s. They were every extension, every Markdown fence, and
scripts, styles, heredocs and doc comments.

**Drawing it had to be made cheaper first.** A line in several colours is drawn a stretch at a time, and it drew every stretch, off screen
or not. A panned row (a diff's code cell) now skips the stretches wholly left or right of the clip. The pixels are the same
(`StretchCullTests`). One frame of a 1,200 × 800 window drawn in software, 30 rows of one 20,000-character line of JavaScript, in ms:

| Characters coloured | 0 | 2,000 | 8,000 | 20,000 |
|---|---|---|---|---|
| Before | 15 | 18 | 66 | 136 |
| Now | 15 | 6 | 9 | 16 |

Two thousand coloured characters cost less than none, because the plain line is one stretch and is handed to Skia whole. Wrapped, a
line costs what a screen of code does: 6 ms for a frame full of it, at 20,000 characters or 100,000.

### After a click between two controls, Tab goes to the next one (2026-12-28)

With nothing focused, Tab goes on from the last click ([FOCUS.md](FOCUS.md#where-tab-goes-on-from)), HTML's "sequential focus navigation
starting point". It differs from Chrome, as tried in Chromium, in two places:

- **A click on a box's own ground goes by where it was.** Chrome goes on from the box that was hit, so in the gap between the
  first and the second button of a column Tab goes to the first. Here the place is after the last child above the click or before it
  on its line. Children out of the flow are passed over, and with none before the click it is the box, as in Chrome.
- **A click inside a pane that takes the focus goes on from the click.** Chrome goes on from the pane, to its first control.
  Dialogs, lists and panes take the focus at a click here more often than in a web page, and each would start over.

Declined:

- **`ClearFocus()` leaving the place of what had the focus**, as a browser's `blur()` does. Apps and hosts call it to start over.
- **The place kept as a point in the window.** Nothing to do at the click, but a scroll or a rebuild before the Tab would move
  what is under it.

### A patch never breaks an app, and a minor version says what it breaks (2027-01-02)

Other people build on HultUI now, so the previews' "nothing is stable" was not enough. Chosen by the user from three:

- **Breaks only in minor versions**, from 0.2.0 on ([Versions and stability](STABILITY.md)). Chosen.
- **1.0 when the features being built are in**, with nothing broken until 2.0. Too early: much new API was being added that week,
  and a mistake found later would have had to stay.
- **No promise, breaks announced.** It gives an app nothing to hold on to when it updates.

It costs little: of the four previews only the third broke anything in the public API that `scripts/check_api.py` sees, eleven members and
types, and the fourth nothing. Three of the eleven were marked "Breaking" in the changelog, which is why a script checks it and not
people.

**Compared with the published package, not with lists in the repository.** `Microsoft.CodeAnalysis.PublicApiAnalyzers` keeps every
public member in a text file per project, and each new one has to be added there. That is work, and a merge conflict, for every
addition, to catch the few removals. Package validation in the SDK (`EnablePackageValidation`) compares with a package as well, but
its baseline is a version written down and raised by hand after each release, and every restore in the repository would download it.
The script asks nuget.org which release is the last.

**References are given to ApiCompat**, HultUI's packages and .NET's own. Without them it cannot follow a type into another assembly,
and reported that `VideoElement` had lost an interface which was internal all along.

**The documentation site follows releases, not `main`**: it describes what people install.

### SVG files are read by HultUI itself, and a GIF plays where it is drawn (2027-01-02)

**SVG: a reader of our own**, in `src/HultUI.Rendering.Skia/Svg`, about 3,900 lines. What was weighed:

- **Skia's own.** Skia has an SVG module, and SkiaSharp does not build it in. Its `SKSvgCanvas` only writes SVG.
- **The package Svg.Skia** (6.0.0). It draws more than we do: animation, for one. It brings seven assemblies from several projects, about
  2 MB, a CSS parser and an SVG object model built on reflection among them. Every app on HultUI would carry them, and the
  renderer has only SkiaSharp and HarfBuzz now. Each of them would also have to keep up with SkiaSharp's versions.
- **A package of ours around it**, for the apps that want it. Then the framework itself, a rich text document and `SkiaImages` could not
  show an SVG file, and an app would have two kinds of pictures.

What it costs is that we look after it. It was held against Chromium's drawing: 88 files written for it, one a feature, and 664
from test sets and projects, looked alike except for fonts. 15,441 icons, flags and logos from npm were drawn without an error.

**It is made into pixels at the size it is drawn**, not drawn from its shapes each frame: an icon is then a texture, as Phosphor's are.
While its size changes its shapes are drawn instead, so dragging a window's edge does not make pixels for every width. In a PDF they
stay shapes. A pattern is the exception: Skia turns one into a picture of one pixel to the point, which was blurred, so the tile is made
into a picture at the page's 288 dots to the inch first.

**Its text is drawn as outlines.** Gradients and strokes then work on it as on any shape, and a PDF needs no font for it. The cost is
that it cannot be searched in the PDF.

**It reads nothing but the file, and gives up in time.** An app shows files from people it does not know. A file cannot name another
file or an address, entities are counted, and the elements, layers and tiles drawn have limits. 80,000 files damaged at random were drawn to
look for crashes.

**GIFs: the source keeps the time, not the element.** The same picture in two places then shows one frame, and it plays on a canvas and in a
document, which have no element for it. It moves only while something draws it. Each frame drawn asks for the next, so a picture out of
view stops with nothing to unregister. Pausing for a user who asked for less motion is the default, because the app that forgets it is
the usual one.

**`SkiaImageSource` was left as it is**: a still picture, also of a GIF. An app that updates HultUI should not find its thumbnails moving.

### Right-to-left *text* is done; right-to-left *UI* is a separate project

BiDi (docs/plans/14-bidi.md) is finished as a **text** feature: mixed-direction
lines reorder per UAX #9, brackets mirror, the paragraph direction can be
auto-detected, and the caret, click targeting, selection and arrow keys all
follow the visual order. `TextAlign.Start`/`End` follow the direction the text
resolved to.

Mirroring the **interface** — a `direction: rtl` that flips flex rows,
`JustifyContent.Start`, absolute Left/Right, grid column order, logical
padding/margin sides, and the scrollbar to the other edge — is deliberately not
part of it. `LayoutEngine` has no notion of direction at all today (the word
appears nowhere in its 1,100 lines), so this is not a switch to flip: it is
logical-vs-physical box sides across the whole layout API, ~14 explicit
right-edge placements in Core's elements, and every app's own left/right
choices. It is a capability like Grid or animations, and belongs in the roadmap
with its own design — not smuggled in behind a text change.

The line between them is where the value is: a chat message, a commit subject or
a file name in Hebrew renders and edits correctly **today**, inside an interface
that stays left-to-right. That is what an LTR application showing user content
needs. A fully mirrored interface is what an application *localized into* Hebrew
or Arabic needs, and nothing in the tree asks for that yet.

**2026-12-31:** it is designed and was tried ([design/RIGHT-TO-LEFT.md](design/RIGHT-TO-LEFT.md)), and will be built when an app
needs Hebrew or Arabic, not before. It turned out not to need new names across the layout API: `Left` can mean the side a line
starts on, and apps then mirror as they are. Most of the work is in the controls that draw themselves.

### `Left` mirrors in a right-to-left layout (2027-01-02)

The user chose to build right-to-left layout now: HultUI has apps outside this repository, and another developer builds on it, so a
feature does not wait for an app here to ask for it. They settled the design's two open choices:

- **`Left` is the side a line starts on**, so it is on the right in a right-to-left app. There are no `Start` and `End` names beside it. An app's
  layout code then needs no change, and a part that must stay left to right says so with a direction of its own.
- **Text without a Hebrew or Arabic letter keeps its own order**, and still lines up on the right (`TextDirection.AnyRtl`). "2.4 MB" and
  "/home/user" stay readable, which setting everything to `TextDirection.Rtl` would not give.

How to use it is in [RIGHT-TO-LEFT.md](RIGHT-TO-LEFT.md).

---

## Future Considerations

- **Grid layout** — Phase 2 layout addition after flexbox is stable
- **Animation system** — Frame-based update loop, easing functions, spring physics
- **Multi-window** — SDL3 supports it, architecture should accommodate
- **Hot reload** — Detect tree changes and re-render without restart
- **Accessibility** — Design for it from start (Role, AccessibleName on elements), platform bridges later
- **Compiled markup** — Optional DSL that compiles to C# Build() methods
- **Units for measurements** - points, percentage, etc. What makes sense; cm/inches do not.
- **Theme improvements** - Color.Themed(light, dark) or something like that. We need to make some design decisions here.
- **Keyboard navigation** - E.g. tab to focus next element (and possibility to decide what is next), arrows to change between radiobox selection.
- **Right-to-left interface mirroring** - Being built: [RIGHT-TO-LEFT.md](RIGHT-TO-LEFT.md). Distinct from right-to-left *text*; see the notes above.
