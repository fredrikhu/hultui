# HultUI Built-in Elements Reference

This document covers every built-in element in HultUI, including builder syntax, key properties, fluent API methods, and short examples.

**Key imports used throughout:**

```csharp
using HultUI.Core.Builders;   // Box, Flex, Text, TextInput, etc.
using HultUI.Core.Elements;    // BoxElement, TextElement, etc.
using HultUI.Core.Primitives;  // Color, Rect, Point, Size, Thickness, CornerRadius
using HultUI.Core.Layout;      // FlexDirection, JustifyContent, AlignItems, TextOverflow, ImageFit
using HultUI.Core.Styling;     // FontWeight, CursorType
using HultUI.Core.Rendering;   // ICanvasDrawingContext, IImageSource
```

---

## Common Properties (all elements)

Every element inherits from `Element` and exposes these properties, settable directly or through fluent extension methods.

### Layout (Box model)

| Property | Fluent | Type |
|---|---|---|
| `Box.Width` | `.Width(value)` | `Dimension` |
| `Box.Height` | `.Height(value)` | `Dimension` |
| `Box.MinWidth` | `.MinWidth(value)` | `Dimension` |
| `Box.MaxWidth` | `.MaxWidth(value)` | `Dimension` |
| `Box.MinHeight` | `.MinHeight(value)` | `Dimension` |
| `Box.MaxHeight` | `.MaxHeight(value)` | `Dimension` |
| `Box.Padding` | `.Padding(thickness)` or `.Padding(uniform)` | `Thickness` / `float` |
| `Box.Margin` | `.Margin(thickness)` or `.Margin(uniform)` | `Thickness` / `float` |

There is also `.Size(w, h)` as a shorthand for setting both width and height.

### Flex Layout

| Property | Fluent | Type |
|---|---|---|
| `Flex.Direction` | `.FlexDirection(dir)` | `FlexDirection` |
| `Flex.Wrap` | `.FlexWrap(wrap)` | `FlexWrap` |
| `Flex.FlexGrow` | `.FlexGrow(value)` | `float` |
| `Flex.FlexShrink` | `.FlexShrink(value)` | `float` |
| `Flex.FlexBasis` | `.FlexBasis(value)` | `Dimension` |
| `Flex.Gap` | `.Gap(value)` | `float` |
| `Flex.JustifyContent` | `.JustifyContent(jc)` | `JustifyContent` |
| `Flex.AlignItems` | `.AlignItems(ai)` | `AlignItems` |
| `Flex.AlignSelf` | `.AlignSelf(a)` | `AlignSelf` |
| `Flex.AlignContent` | `.AlignContent(ac)` | `AlignContent` |

### Inherited Style

These propagate to child elements unless overridden.

| Property | Fluent | Type |
|---|---|---|
| `Inherited.FontFamily` | `.FontFamily("name")` | `string` |
| `Inherited.FontSize` | `.FontSize(16f)` | `float` |
| `Inherited.FontWeight` | `.FontWeight(FontWeight.Bold)` | `FontWeight` |
| `Inherited.TextColor` | `.TextColor(color)` | `Color` |
| `Inherited.Cursor` | `.Cursor(CursorType.Pointer)` | `CursorType` |
| `Inherited.CursorImage` | `.Cursor(new CursorImage(w, h, rgba, hotX, hotY))` | `CursorImage`, with `CursorType.Image` |

An image cursor is RGBA pixels with a hotspot, inherited together with the cursor type: a child
that sets its own `.Cursor(...)` does not keep its parent's picture. Make one `CursorImage` per
shape and reuse it; the platform keeps a native cursor per instance. After changing it on a live
element, call `MarkStyleDirty()`.

### Font families and metrics

- **One family or a list.** `.FontFamily("JetBrains Mono, Consolas, monospace")` uses the first
  family that is installed, as CSS's `font-family` does. A list chooses the face; a character that
  face lacks still falls back to another installed font. A single name that is not installed
  draws in the platform's default face, so end a list with a generic name to say what happens
  instead.
- **Fonts an app ships.** `app.RegisterFont(stream)` takes a .ttf or .otf (an embedded resource,
  a file) for every window, open or made later, without installing it: a family name the face
  carries finds it ahead of an installed face of that name, so a terminal can ask for
  `"FiraCode Nerd Font Mono, monospace"`. Register each face drawn in (regular, bold, italic); a
  style without its own takes the nearest. Open windows lay their text out again. Pinned windows
  (`HeadlessOptions.Golden()`) keep to their own faces. The platform implements `IAppFonts`
  (SDL, WinForms and headless do); `SdlWindowingPlatform.RegisterFont` can also be called before
  the `Application` exists.
- **Generic names.** `FontFamilies.Monospace` (`"monospace"`) is the platform's monospace face:
  Cascadia Mono, then Consolas, on Windows; Menlo on macOS; fontconfig's `monospace` on Linux.
  `FontFamilies.SansSerif` is the default interface face.
- **Metrics.** `TextMeasure.MeasureFont(style)` at build time, and `ctx.MeasureFont(style)` while
  drawing, return a `FontMetrics`: the ascent, descent and line gap, `LineHeight`, the
  `CharacterWidth` (the advance of `0`, which in a monospace face is the cell width), whether the
  face is fixed-pitch, the face actually used, and where an underline and a strikeout go.
- **Wrapped heights at each width of a resize.** `TextMeasure.MeasureWrapped(text, style, width)` is
  cheap to ask again at a new width while the text keeps its lines: a wrapped layout is kept for
  every width that breaks it into the same lines, so a list that measures every row's height at
  each step of a resize lays out only the rows whose lines change (Vesper Commander's reader over a
  602,000-character file: 2.2 MB to 44 KB a 1 px step). It makes no layout either: plain text is
  broken into lines and their sizes added up, and only the size and its range of widths are kept, so
  measuring the rows a list does not show allocates nothing (Junction's wrapped diff of 200 long
  lines: 63.6 to 21.7 KB a 6 px step); a row that is drawn is laid out when it is. That holds for
  plain text clipped; text with bold, italic or resized spans, text that can need bidirectional
  layout (right-to-left scripts, emoji, combining marks) and `TextOverflow.Ellipsis` are laid out
  again at each width.
- **Glyph coverage.** `HasGlyph(style, codePoint)` says whether the face itself has a glyph, not a
  fallback font. A character grid draws a missing one on its own, since a fallback glyph's advance
  need not be the cell's.
- **Fallback keeps a sequence in one font.** A character that only extends the one before it — a
  joiner, a variation selector, an emoji tag, and a skin tone or combining mark the font has — stays
  in that one's font, as does a character after a joiner that the font has. A sequence split across
  fonts is never shaped into its one glyph: the joiners in 👨‍👩‍👧 are in most text faces, and used to
  break the family into three people.
- **A character that asks to be an emoji is drawn from the colour emoji face** (Segoe UI Emoji,
  Apple Color Emoji, fontconfig's emoji face — Noto Color Emoji on most Linux desktops), before
  the face's own glyph is used, as Unicode's emoji presentation rules say: a character that is an
  emoji by default (😀 ⭐ ☕), one followed by U+FE0F (❤️ ™️ ©️ #️⃣ 1️⃣), and the first of a skin-tone
  or joined sequence (☝🏽 👁‍🗨). Everything else stays text: a plain ™ © # 1, ❤ or ↔ without the
  selector, and any character followed by U+FE0E, which asks for text. Text faces have many emoji
  in black and white — DejaVu Sans has 😀 and ❤, Segoe UI has # © ™ — and used to win. A machine
  without a colour emoji face, and a pinned collection (golden images), fall back as before.
- **Measure contexts that cannot read a font** (test stubs, the headless fixed-metrics context)
  answer with estimates from a measured `"0"`, and say every glyph is there.

### Events

| Fluent | Handler type |
|---|---|
| `.OnClick(handler)` | `Action<ClickEvent>`; on a box the mouse's alone |
| `.Pressable(action)` | `Action` or `Action<ClickEvent>`; a box only: a button for the mouse, the keyboard and a screen reader ([FOCUS.md](FOCUS.md#a-box-that-is-a-button-pressable)) |
| `.OnPointerDown(handler)` | `Action<PointerDownEvent>` |
| `.OnPointerUp(handler)` | `Action<PointerUpEvent>` |
| `.OnPointerEnter(handler)` | `Action<PointerEnterEvent>` |
| `.OnPointerLeave(handler)` | `Action<PointerLeaveEvent>` |
| `.OnScroll(handler)` | `Action<ScrollEvent>` |
| `.OnLayoutChanged(handler)` | `Action<LayoutChangedEvent>` |

You can also call `el.On<TEvent>(handler)` directly for any event type.

**Work that needs the laid-out size goes in `.OnLayoutChanged`.** The element hears its border
box (window coordinates, unscrolled) after the frame's layout and before that frame is drawn:
after its first layout (`Previous` is null) and whenever its size or place changes after that:
once a frame, unless a handler's change moves it again. It is told on the element alone; it does
not bubble. What the handler
changes (a signal a build reads, a size set and marked) is styled and laid out again in the same
frame, so a toolbar that fits its items to its width draws fitted, not one frame late as with
`Window.RequestPostFrameCallback`. A handler that keeps changing the layout is stopped after
`Window.LayoutChangeRounds` (4) rounds in a frame; the rest is told in the next frame, and the
window writes one warning. Test `SizeChanged` when only the size matters: a sibling above that
grows moves the element without resizing it. Scrolling moves no box, so it tells nothing.
Don't use a canvas's `Draw` as this hook: a frame that changes nothing draws nothing, a minimized
window draws nothing, and a canvas whose box lies outside a clipping ancestor's visible area is
skipped, which is how a canvas of no size is never drawn.

**A pointer event is made only for a listener.** A move, enter or leave event is created
only when an element it would reach has a handler for it. Hover styles (`.OnHover`),
cursors and tooltips need no event, so the pointer crossing a screen that only styles its
hover allocates nothing beyond the platform's own input record. A `PointerMoveEvent`
handler makes an event on every move over its element or anything inside it — on a root,
every move in the window — so attach a move handler to the element that needs it.

**Hover follows a build under a still pointer.** Enter and leave work as the DOM's
`mouseenter` and `mouseleave` do: moving between an element and one inside it tells the outer
one nothing. When a build removes the element under the pointer (a key switches the view, a
list makes its rows again, an overlay closes), the window hit-tests hover again at the end of
that frame, where the pointer rests, as a browser does. Each element that went gets one
`PointerLeave`; each element now under the pointer that was not before gets one `PointerEnter`
and its `.OnHover` look in the next frame; the part of the chain that survived hears nothing,
and what it is no longer over gets its leave. A tooltip owned by what went closes, and the new
element's opens after the usual delay. Nothing happens while a press holds the pointer (a
capture, a drag, a text selection, a slider, an autoscroll): hover stays where it is until the
release, as it does on a move, and the release settles it — at once when nothing in the window is
marked (the window then shows the tree as it is laid out), or else at the end of the frame the
release draws. Settled at once, the enter and leave handlers run at the release rather than after
a frame, and the release draws a frame only when something shows the new hover, as below: a
right click in Vesper Commander, whose mark rebuilt the rows under the held button, drew its
release as the same pixels 6 times of 6 until plan 17's round 15. Nothing happens
when the pointer is outside the window or has never been in it, or when the build kept the
hovered element. The settle draws a frame of its own only when something shows the new
hover, as a pointer move does (see "Which inputs draw a frame" below): a hover or pressed
style (`.OnHover`), a list's tint under the row (`.HoverHighlight`), or an enter or leave
handler, which may change what is drawn without marking it. Otherwise the frame that replaced
the elements stands: Junction drew every key of its commit file walk twice while the pointer
rested on the diff, the second frame the same pixels (plan 17 round 12). Until plan 17's
round 9, hover stayed on the removed element until the pointer moved, and through its parents
that element kept the whole old view alive: in Meridian with a 2,000-endpoint spec, 7.8 MB of
a 28 MB heap after a key switched the view.

**Hover follows a scroll under a still pointer.** When content scrolls under a resting pointer —
the wheel, a key, a scrollbar, a reveal, an offset set from code, and a sticky header moving with
them — the frame that draws the scroll hit-tests the pointer again before it draws, as a browser
does: the element that scrolled away gets its `PointerLeave`, the one now under the pointer its
`PointerEnter`, its `.OnHover` look, its list's tint (`.HoverHighlight`) and its cursor, all in the
scroll's own frame, with no frame of its own. A list first makes the rows its offset now shows, so
a long jump lands on a real row. A tooltip showing for what scrolled away closes, as on a move off
it; the new element's opens after the usual delay. An enter or leave handler that marks style or
layout is styled and laid out in that same frame. Nothing follows while a press holds the pointer
(a drag, a selection, the scrollbar's thumb, an autoscroll keeps its target); the release follows,
at once when nothing in the window is marked, or else in the frame the release draws. Followed at
once, it draws a frame only when something shows the new hover (a hover style, a list's tint, an
enter or leave handler, the inspector), as the settle above does. It drew one every time until
plan 17's round 15: a click on a request in Meridian's map, which scrolls the row into view
under the held button, drew its release as the same pixels 9 times of 10, and each click two
frames. Nothing follows when the pointer is outside the window. Touch
arrives as mouse events and is followed the same way. A pan made with a negative margin
(`HorizontalPan`) or a layout that moves content without scrolling is not a scroll and is not
followed. It costs one hit test in a frame that scrolled (12–33 elements visited in Junction,
Vesper Commander and the Fluent sample) and allocates nothing of its own; an enter or leave event
an app listens to, or a tooltip's delay, is made as on a move. Until plan 17's round 14 hover
stayed on the row that scrolled away until the pointer moved: Junction's History tinted a row the
pointer had left after every wheel series.

So an enter or leave handler must not rebuild the element the pointer is over into a new one:
the next frame's hit-test enters the new one, the handler builds another, and the window
rebuilds every frame while the pointer rests. Keep the element (the same kind at the same
place, or the same key) and change what it shows, as Vesper Commander's column headers do.

**Which inputs draw a frame.** An input draws a frame when it changes something: an element
marked itself dirty (a control's own state, a scroll, a hover or pressed style, an overlay),
the hover moved onto or off a row its list tints (`.HoverHighlight`), or to another element
while the DevTools inspector is open, a drag is under way or has just ended, or the focus ring
moved, showed or hid. It also draws one when an app handler ran for an event the input
dispatched — the key, the press and the focus and blur it caused, the release and its
click, the wheel's `ScrollEvent` — on that event's way through the tree (`On<TEvent>`,
`.OnClick` and the other fluent ones). A handler may change what is drawn without marking
anything (see "Layout styles do not self-invalidate" in REACTIVITY.md; `HULTUI002` catches
the common case), so the window repaints after one to be safe. Nothing else draws a frame: a
key-up no handler hears, a wheel notch over a list that has nothing to scroll, a press on
static text, a move onto an element that shows no hover. Until plan 17's round 4 every input
but a pointer move drew one, and a key-up's frame was 42–46 % of a key press's frame time in
Junction and Vesper Commander.

The hover moving to another element draws nothing by itself. What shows a hover marks what it
changes: a hover or pressed style its element, a scrollbar its bar, a tooltip opens an overlay,
the framework's controls (a splitter, a calendar, a menu, a slider) what their enter and leave
handlers change; an app's enter or leave handler gets the frame any handler gets. Only a list's
tint under the row (`.HoverHighlight`) and the DevTools inspector are drawn from the hover
itself, so a change of the hovered row or of the inspected element draws. Until plan 17's
round 13 every change of the hovered element drew a frame: a sweep of the pointer down
Junction's diff drew 42, now 3, the rest the pixels already on screen. So a custom element that
draws from its own `IsHovered` shows that with `.OnHover` or an enter or leave handler.

So a handler that runs often and usually does nothing — a move tracker on a root that acts
only during a resize drag or a right-drag selection — belongs in `el.OnPassive<TEvent>(handler)`.
A passive handler promises to mark what it changes (`MarkDirty()` on its component,
`MarkPaintDirty()` or `MarkLayoutDirty()` on an element), and an input that ran only passive
handlers draws no frame of its own. A move handler that acts only while something is under
way can say so: `el.OnPassive<PointerMoveEvent>(handler, listening)` asks `listening` before a
move is made, and a move that nothing on its way listens for makes no event at all (64 bytes
a move otherwise, on every move over the element — over a root, over the window). Hand the
same delegate to every build, from a field (`_listening ??= () => _resizing`), or each build
makes one. Vesper Commander's two move handlers, the root's (the Find dialog's resize grip, a
right-button hold) and each file row's (a right-drag marking rows), drew a full frame for
every move over the panes as ordinary handlers: 60 idle moves along a row drew 60 frames.
Passive and listening only during their gesture, the same moves draw 1 (where the hover left
the file's name), and a move allocates 40 bytes instead of 104.
So does a handler that acts on one button or one key only and marks what it does then: an
ordinary one draws a frame for every event it hears and ignores. Junction's rows hear
`PointerDownEvent` only to collapse the selection to the row on a right press, and mark it
(`row.OnPassive<PointerDownEvent>(e => { if (e.Button == 2 && ...) { ...; MarkDirty(); } })`).
As ordinary handlers, every left press on a row drew the window again, the same pixels, before
the click's frame: 10 History row clicks drew 20 frames in a real window, 10 since plan 17's
round 15.
**A root key handler** — an app's handler for its global keys, on its root — hears every key,
Shift, Ctrl and Alt on their own and their auto-repeats included. As an ordinary handler it
draws a frame for each, and those show nothing new: a shortcut such as Ctrl+S drew two frames,
one of them the same pixels, a capital letter one more, and a Shift or Ctrl held for a range or
a multi-select about 30 a second after the repeat delay. Register it passively and ask for the
frame an ordinary handler gets for every other key, as all five apps do since plan 17's
round 15:

```csharp
Mount().OnPassive<KeyDownEvent>(e =>
{
    HandleKeyDown(e);
    if (!KeyChord.IsModifierKey(e.Key)) Mount().MarkPaintDirty();
});
```

A handler that shows something for a modifier on its own (a hint while Alt is held) marks that
itself. The chords still act and draw: the key that comes with the modifier is not a modifier.
Nor does a key the handler takes and does nothing with need a frame: an arrow that would take a
cursor past the end of its list. Aperture's root leaves out its frame when the cursor's key left
the cursor where it was, as every key that moves the cursor marks what it changes (the ring is an
outline, the focus moves, a build is a build); 50 Downs at a library grid's end drew 50 frames of
the same pixels, now none (plan 17 round 21). Every other ordinary key handler on the key's way
draws a frame too: a box that presses on Enter and Space, or a rail that acts only on a D-pad,
hears keys passively and marks what it acts on.
A callback a control calls
(`OnChanged`, `LinkActivated`, a toast's action) is not a handler: it shares the frame the
control's own change asks for, so one that changes something on screen while the control
itself changes nothing must mark it.

**Pointer capture.** A `PointerDownEvent` handler can call `e.CapturePointer()`.
From then until the button comes up, every `PointerMoveEvent` and the
`PointerUpEvent` go to that element wherever the pointer is, in that element's
coordinates; nothing else sees the pointer meanwhile (no enter/leave, no drag
start, no context menu from that press), and hover catches up on the release.
This is how `Slider` keeps following a drag that wanders off its track. The
release still synthesizes a click when it lands on the captured element.

**Positions inside a transformed subtree.** `e.Position` is in window coordinates;
`e.LocalPosition` is relative to the current target's content box *in that element's own
layout units*: the `Element.Transform` of every ancestor (and the element's own) is undone
first, with the scroll offsets and sticky shifts between them, in the order drawing applies
them. So a view laid out at full size and drawn scaled down — a monitor preview, a live
thumbnail, a zoomed diagram — reads a drag at the size it was laid out, and a click in a text
field inside it puts the caret under the pointer. `HitTester.ToElementSpace(element,
windowPoint)` undoes the transforms alone, for a point with no scroll view between them.

**What follows a transform.** `.Transform(t)`, `.Scale(s)`, `.Rotate(deg)` and `.TranslateBy(dx,
dy)` draw an element and its subtree scaled, turned and moved about the element's centre; layout
does not see them. Everything that places against an element sees where it is drawn:

- `ScreenBorderBox`, `ScreenContentBox`, `WindowBorderBox` and `WindowContentBox` map the box
  through every transform above it (and its own). Under a rotation they give the turned box's
  axis-aligned bounds, as a browser's `getBoundingClientRect` does. So a popover, dropdown or
  tooltip opened from a node in a zoomed view opens at the drawn node, arrow-key focus moves
  between drawn boxes, and the headless driver's `Click(element)` lands on it.
- The accessibility tree reports drawn boxes, so a reader's highlight, UIA's bounding rectangle
  and "offscreen" are right in a zoomed view; changing `Transform` tells readers the new boxes.
- Drawing still culls: the clip is taken back through the transform, so a view zoomed in on 20
  of its 500 nodes draws about 20.
- An ancestor that brings its descendants into view in its own way (a diagram's camera pans)
  implements `IRevealHost` (`Reveal(target, box)`, the box in the host's own layout space):
  Tab's reveal and a reader's ScrollIntoView ask it before the scroll views above it, then
  scroll those to show the host. FOCUS.md, "Scrolled into view".

A list that serves its items to readers on demand (more than 2,000) places them by unscaled
offsets, so under a scale those items' boxes are off; the list's own node and its realized rows
are right. Design and limits: docs/design/ELEMENT-TRANSFORM.md.

**Small targets.** `.ExtendsHitArea()` lets an element under 24 × 24 px take the pointer up to that round
its centre (WCAG 2.5.8), with nothing drawn or laid out differently. A press, hover, the cursor and a tooltip
follow it; the wheel, a drop and a screen reader's hit test go by what is drawn. These have it already:
`Checkbox`, `RadioButton`, `ToggleSwitch`, `Slider`, `ScrollbarElement`, `SplitterHandleElement`, a tab's close
button and a table column's edge. Set it on small targets of your own, such as a 16 px icon with a click.

- **What else takes the pointer keeps its own box:** an element with a handler for a pointer event, a menu,
  a tooltip or a drag, a field's label, one with an absolute position or a `ZIndex`, and a scroll view's bar.
- **What it is in gives way to it:** a close button takes the press from its tab, a checkbox from its row.
- **Two small targets share the ground between them,** each up to the middle. Checkboxes stacked closer than
  24 px from centre to centre therefore have less than 24 each. Keep them that far apart: the accessibility audit
  reports them (HEADLESS.md, `TargetSize`).
- **A disabled one has only its own box.** It is no target, so the ground round it goes to its row or its neighbour.
- **It ends** at a clip, at a scroll view's edge and at the edge of the popup it is in. A transform scales it
  with the element. What is covered or scrolled away takes nothing.

Some controls do it inside their own box. A number field's step buttons and a combo box's arrow are at least
24 wide to the pointer; the step buttons stay half the field high, where typing does the same. Each part of a
time field has the ground up to the next one, colons included. Where that is under 24 px for a part in the
middle, the field is wider: by less than 1 px on Windows, and by 5 with both seconds and AM/PM. A scroll view's bar is 12 wide, and its thumb can be grabbed up to 24 px in from the
edge where the content there takes no press. Text areas keep 12, because their text takes the press.

Handlers are replaced by each rebuild's versions during reconciliation, so closures stay in sync with what the element displays. One rule: never capture the element variable itself — for hover/press/focus styling use the declarative `.OnHover`/`.OnPressed`/`.OnFocus` overrides (they survive rebuilds and restore the base look automatically), use `e.CurrentTarget` for other self-references (e.g. reading `.Layout`), and `Ref<T>` for cross-element reach. See "Event handlers follow the latest build" in REACTIVITY.md.

### Enabled

`.Enabled(false)` (`IsEnabled`) switches off any element with everything inside it: a field, a row, a whole
form while it saves.

```csharp
Flex.Column(gap: 8).Enabled(!_saving).Children(
    TextInput.New(Name).OnTextChanged(v => Name = v),
    Checkbox.New(Remember, "Remember me"),
    Button.New("Save").OnClick(_ => SaveAsync()))
```

- **Input:** no press, click, key or typed text reaches a handler in it. A click on it does nothing, also not to a
  clickable row or card around it. Presses and keys still reach the elements above, so a shortcut on the page works.
- **Keyboard:** Tab passes it. An element that has the focus when it is disabled keeps it and takes no keys. It
  can be typed in again as soon as it is enabled, and Tab goes on from its place.
- **Look:** drawn at the theme's `Button.DisabledOpacity`, 0.45, over the app's own `Opacity`. What is
  disabled inside something disabled is not dimmed twice. It has no hover or pressed look and no hand cursor.
- **What still works:** its tooltip, so it can say why. The wheel, a finger, the scrollbar and the
  [scroll keys](FOCUS.md#scrolling-with-the-keys) scroll what scrolls in it: a scroll view with more than it
  shows is a Tab stop while everything in it is disabled, also when it is disabled itself.
- **Readers** are told that each control in it is unavailable, and their actions on it are refused.

`IsEffectivelyEnabled` is false in all of it; `IsEnabled` is only what was set on the element itself. An element an
app draws disabled itself, and which should keep its focus or its click, uses `AccessibleEnabled(false)` instead: that
only tells readers. For a value the user may read and copy but not change, use `.ReadOnly()` on the field.

A popup is not inside the element that opened it. One anchored to an element (a dropdown's list, a calendar, a
`Popover`) closes when that is disabled. A dialog stays open and stays enabled.

### Identity

| Fluent | Type | Purpose |
|---|---|---|
| `.Name("ContactCard")` | `string` | A developer-facing label. Shows in the inspector as `#ContactCard` and in frame traces. Duplicates are fine — nothing resolves elements by it. |
| `.AutomationId("save-btn")` | `string` | A selector for tests and UI Automation. Keep it unique per window and stable across runs; lookups take the first match. |

`Key` (set as a property, not fluent) is a third identity field with a stricter rule: it must be unique **among siblings**, because the reconciler matches children by it across rebuilds. See "Name, AutomationId, Key" in DEVTOOLS.md.

### Accessibility

| Fluent | Type |
|---|---|
| `.AccessibleRole(role)` | `AccessibilityRole` |
| `.AccessibleName("label")` | `string` |
| `.AccessibleDescription("desc")` | `string` |
| `Text.New("Age").LabelFor(ref)` | `Ref<T>` of the field the text labels: the field's name is the text |
| `.AccessibleRequired()` | `bool`: the field has to be filled in |
| `.AccessibleError("message")` | `string?`: what is wrong with the field; null = nothing |
| `.Heading(level)` | `int`: 1 for the page's title, down to 9; 0 = no heading |
| `.AccessibleExpanded(open)` | `bool?` — `null` = cannot open |
| `.AccessibleSelected(selected)` | `bool?` — `null` = not one of a set |
| `.Language("fr")` | `string?`: the language of the element's words and of everything inside it; null = the one above, else the app's |

`AccessibleSelected` is for one of a set the user picks from, such as a tab: a reader is told
it is selectable and whether it is the one selected, and selecting it from assistive tech
clicks it, so the element has to select itself on click. `TabsElement` sets it on its headers
(role `Tab`, in a strip of role `TabList`, beside a panel of role `TabPanel`).

A view that lays out its own items and moves a cursor through them with no build (a grid of
cells made of boxes, the tiles in a composite list's rows: Vesper's Brief and Thumbnails) gives
each item the role `ListItem`, a name, and `AccessibleSelected` (true on the cursor's, false on
the rest) as it is made, and sets it where it moves the cursor (with the ring's `Restyle`). The window marks an
item's selected state on its node and tells it with no tree. A row of a set the user picks from
that is a button (Meridian's endpoint map was one until it became a virtual list in plan 17 round 10:
role `Button` set on the row, `AccessibleSelected` on every row, a click moving it between kept rows)
is marked the same way. The role has to be set on
the element (`.AccessibleRole(...)`): a `ButtonElement` or a clickable box with no role of its own,
or any other role (a tab), builds the tree, as does an element that starts or stops saying it is
selected. Keep what changes often out of such an item's name: a new name on an element with
children builds the tree.

`AccessibilityHidden` (a property, not fluent) leaves an element and everything inside it out of
what assistive technology is told, on every platform, as the web's `aria-hidden` does. The subtree
has no nodes, nothing a reader reaches by swiping, touch or its own commands, and its text names
nothing around it, but it is still drawn and still takes the pointer and the keys. Use it for what a
reader should not meet: a page another covers (Aperture hides its title bar and page while the
player is open; TalkBack swiped from the player into the film's page), or a decoration that is text
(the "·" between two names was a stop of its own). A change rebuilds the tree.

`AccessibleName` is what a screen reader announces. `Name` is only its last-resort fallback — reach for `AccessibleName` on anything user-facing, and leave `Name` for debugging.

A text field (`TextInput`, `TextArea`, the rich text editor) with neither is named by its
`Placeholder`, as a browser names an input: an unlabelled field was read as "edit" and nothing more.
The name stays once text is typed, and a new placeholder is told as a new name. A text beside the
field does not name it by where it stands: point it at the field with `LabelFor`, below, above all
when the placeholder is an example ("e.g. Ada") rather than what the field is for.

**Labels, required fields and errors.** `Field.New(label, control)` (section 31) draws and says all of it. In a layout
of your own, a form's field tells a screen reader what it is, that it has to be filled in, and what is wrong with it:

```csharp
private readonly Ref<TextInputElement> _postcode = new();

Text.New("Postcode").LabelFor(_postcode),
TextInput.New(Postcode).OnTextChanged(v => Postcode = v)
    .AccessibleRequired()
    .AccessibleError(error)          // "Enter five digits.", or null
    .WithRef(_postcode),
```

Narrator says "Postcode, edit, 12, Enter five digits, required, invalid".

- **`LabelFor(ref)`** makes the text the field's name, read when a screen reader asks, so the two cannot
  differ. It works with every element that can have a ref: a dropdown (which then says its choice as its
  value), a slider, a picker. The label and the field may be built in either order and by different
  components. A name you give the field itself (`AccessibleName`) comes first. One label per field: the last
  text built for it. A press on the label focuses the field, and a click on it clicks a check box, a radio button or a
  switch, as in a web page. A click on a link in the label only follows the link. A `Selectable` label keeps the press
  for itself.
- **`AccessibleError(message)`** makes the field invalid to a reader, which then says the message, before the
  description. NVDA and TalkBack also say a new message while the user types in the field. One that comes as the user
  leaves the field, or later, is not said: announce it with the field's name (`Announce`), as `Field` does. Null or an
  empty text means that nothing is wrong. Say what to do ("Enter five digits."), not only that it is wrong.
- **These draw nothing and check nothing.** Show the star, the message and an outline too, and do not mark an
  error by colour alone. `Field` does.
- **Android** says a label's words as the field's name and the message as its error. "Required" is a property
  from Android 16, and part of the field's state before that; Android 10 has neither, so put it in the label
  there if it matters.

**Headings.** `Text.New("Sales").Heading(2)` makes the text a heading of level 2. A screen reader says
"Sales, heading level 2" and jumps from heading to heading (Narrator's scan mode, H and 1 to 9). It changes
nothing that is drawn: size and weight stay the app's to set. Give the page's title level 1, its sections 2,
what is inside those 3, and skip no level on the way down.

- It works on any element. A box with a level (an icon and a text in a row) is named by the texts in it and
  read as one. An explicit `.AccessibleRole(...)` stays, so a clickable header can be a button with a level.
- A dialog's title (`Dialog.Confirm`, `Dialog.Alert`) is level 2 by itself, and so are headings in a
  `RichTextEditor`, each at its own level.
- `.AccessibleRole(AccessibilityRole.Heading)` without a level is told as level 2, as a browser tells
  `role="heading"`. Android has headings but no levels.
- **NVDA has no heading keys in a native window**, and says no level there: only the text. That is so for
  WinUI's headings too (docs/plans/24-reader-vm.md, 7.3). It does say the headings in a rich text editor.

**Language.** `Text.New("Bonjour").Language("fr")` lets a screen reader read the text with a French voice. It
covers everything inside the element, changes nothing that is drawn, and is a language tag ("pt-BR"). The app's own
language is `Strings.Language`. See [Localization](LOCALIZATION.md#say-what-language-the-app-is-in).

**A `BoxElement` with a click handler is announced as a button.** When no role is set, the
tree builder infers one from the element type, and the last rule is "a box with an
`OnClick` is a `Button`", named from the text inside it. That is right for a clickable
card (make it one with `Pressable`, or the keyboard cannot reach it) and wrong for a row whose click merely selects it: give that an explicit
`.AccessibleRole(...)`. An explicit role always wins over inference. A box's first click
handler added after it is in a window, or the last one a rebuild drops, is told by the next
frame (the window walks its accessibility tree in place, in a frame that draws nothing); it was
told only when something else rebuilt or walked the tree.

**A backdrop is not a button when its card is a dialog.** A box with a click whose child
has the role `Dialog` is the dialog's backdrop: it gets no role and no name, so in your own
tree it is no node at all and the dialog is its parent's child; `Dialog.Show`'s scrim, the
root of its overlay, is an unnamed pane (UIA) or panel (AT-SPI) holding the dialog. The
click still closes the dialog, and Escape still does. For a modal you keep in your own
tree, give the card `.AccessibleRole(AccessibilityRole.Dialog).AccessibleName("…")` and put
it directly in the backdrop. Without that the backdrop is a button named after all the
card's text: a reader hears the whole modal as one button, told again whenever any text in
it changes, and every such change builds the window's whole accessibility tree, 260 KB per
change over 1,000 rows with UIA (1,058 KB with AT-SPI), where the card's label is otherwise
patched for about 1 KB (plan 17, round 6). The rule looks at the backdrop's children only,
not further down.

**A menu you draw yourself.** A short list of commands built from elements, on a box whose
click closes it, gets `.AccessibleRole(AccessibilityRole.Menu)` on the card, directly in that
box, and `.AccessibleRole(AccessibilityRole.MenuItem).AccessibleName(label)` on each row,
directly in the card. The box is then no button, as a dialog's backdrop is not, and a reader
hears a menu of items where it heard two buttons named after every row. A row is selected
while the pointer is on it, as a context menu's item is, and that is patched into the tree with
none built; Invoke (UIA) and the click action (AT-SPI) run its click. Junction's and Meridian's
dropdowns are drawn this way. A `Popover` stays a dialog: it takes the keyboard, and a press
outside it goes on to what was pressed, which is not how those two close.

### Tree

| Method | Description |
|---|---|
| `.Children(params Element[])` | Replace all children (fluent) |
| `.AddChild(element)` | Append a child |
| `.RemoveChild(element)` | Remove a child |
| `.ReplaceChildren(elements)` | Replace all children |
| `.Parent` | The parent element (read-only) |
| `.Children` | List of child elements (read-only) |

`.Children(...)` **replaces** the whole child list — a second call throws the first one
away. Assemble the full list and call it once, or use `AddChild` for the odd extra.
`ReplaceChildren` unmounts only the elements that actually leave, so a child present in
both the old and the new list is moved, not remounted.

Removing an element unmounts everything under it too: a component hosted three levels
down stops rebuilding and gets its `OnUnmount`. Putting a removed element back (a cached
panel, say) mounts it and everything under it again, even if it is a descendant of the
removed subtree and still has its old parent. A mounted element added somewhere else is
moved and hears neither.

### Opacity and what an element paints

`.Opacity(value)` below 1 draws the element and its subtree into an offscreen group and
blends the group once, so overlapping children do not show through each other. The group
is sized to what the subtree paints — each element's `PaintBounds`, unioned down the tree
until a clip (`Overflow.Hidden`, a scroll view) cuts the children off. A plain `Box` with
no children and one fill skips the group and fills in a fainter colour, and a plain `Image`
with no children draws its picture once at that alpha (within 2/255 of the group; a crop
(`SourceRect`), a video or another GPU or frame-stream source keeps the group).

A group is a layer on every frame it is drawn, about 0.01 ms of CPU and 0.013–0.02 ms of GPU
each in a real window, and a list that fades a row with children makes one for each row on
screen (Vesper's Brief view with 61 cut files: 43 % of a GL frame, 84 % of its GPU time; plan 17
round 9). To dim a row, a card or a tile, fade its colours instead (each text and fill at the
same share of its alpha, as an element at that opacity shows it) and give `Opacity` only to lone
boxes and images. What overlaps then blends part by part: text over a faded fill is a level or
two off at glyph edges, and a faded part shows what is under it, which the group hid.

Never fade a window-sized element by its `Opacity`, such as a backdrop with a panel on it: each
frame draws the whole window through a layer, and on GL Skia keeps that layer's texture for the
window's life (18 MB at 2160×1350, 32 MB maximized on a 4K screen). Fade the backdrop's colour and
the panel's own opacity instead, as `Dialog.Show` does (plan 17 round 16: the first command
palette's video memory +18 → +8 MB).

To fade something as it comes or goes, use `.Enter(Motion.Fade(…))` and `.Exit(Motion.Fade(…))`, not a tween of
`Opacity`: see [ANIMATIONS.md](ANIMATIONS.md#enter-and-exit).

`PaintBounds` is the border box unless the element says otherwise. `BoxElement` adds its
shadows and outline, `TextElement` the ink of text longer than its box. **A custom element
whose `Render` paints outside its border box must override `PaintBounds`** — whatever falls
outside it is cut off under opacity. Return `null` when the extent is not known cheaply:
the group is then as large as the clip, which is always right and, on a CPU surface, slow
(a window-sized image per faded element). The framework's controls with focus rings or
thumbs past their box (checkbox, toggle and others) return `null`; a `Slider` reports its
track and the square its thumb and focus ring can reach, and a `NumericUpDown` its box, its
value's ink and its step strip (Vesper's Multi-rename fades a row of three; plan 17 round 18).
A `Canvas` returns `null`, as its callback may draw anywhere.

**One element with unknown bounds makes its faded ancestor window-sized**, whatever the
ancestor's own size: the group covers the clip, and on GL and Vulkan Skia keeps that texture for
the window's life. A video player's 1280×52 bar faded through a 1920×1140 layer on every frame of
its fade, and the first fade kept 12 MB of video memory (32 MB in a 3800×2100 window), because it
held two sliders and three canvas glyphs (plan 17 round 17). Before fading a panel, check what is
in it; a glyph drawn on a `Canvas` that stays inside its box can be a `CanvasElement` subclass that
returns its border box, grown by what its strokes reach (`VideoPlayer`'s glyphs: 2).

At opacity 0 a subtree is not drawn at all when every element in it only paints — a plain box,
a canvas, a label nothing hit-tests, a plain image, a slider — so a hidden bar costs nothing a
frame. Anything else in it (a scroll view, a text field, a selectable label, a video, a web view,
an app's own element) keeps the subtree drawn, as its `Render` does more than paint.

---

## 1. BoxElement

The universal container. Equivalent to a `<div>`. Use it for layout grouping, backgrounds, and borders.

**Builders:**

```csharp
Box.New()             // Empty container, default column direction
Flex.Row(gap: 8)      // BoxElement with FlexDirection.Row and gap
Flex.Column(gap: 4)   // BoxElement with FlexDirection.Column and gap
```

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `BackgroundColor` | `.Background(color)` | `Color` | `Color.Transparent` |
| `BorderColor` | `.BorderColor(color)` | `Color` | `Color.Transparent` |
| `CornerRadius` | `.CornerRadius(8f)` or `.CornerRadius(new CornerRadius(...))` | `CornerRadius` | `0` |
| `Outline` | `.Outline(width, color, offset = 0)` | `Outline` | `Outline.None` |

**Outline is the ring for a selected or active state.** It is CSS's `outline`: drawn
outside the border box and never read by layout, so it cannot resize an auto-sized
element or push its siblings. A border added only in the selected state does both —
HultUI is border-box, but that only decides how a *declared* size is read, and an
element with no declared width is `content + padding + border` either way. Positive
`offset` pushes the ring outward, negative pulls it in; `offset: -width` lands exactly
where a border of that width would sit, which is what you want where elements touch
(list rows), since a ring at offset 0 is painted over by the next sibling. A width of 0
or a transparent colour draws nothing, so the unselected branch needs no `if`. See
[LAYOUT.md — Outline, not a conditional border](LAYOUT.md#12-outline-not-a-conditional-border).

**Example:**

```csharp
var card = Box.New()
    .Background(new Color(255, 255, 255, 255))
    .BorderColor(new Color(200, 200, 200, 255))
    .CornerRadius(8f)
    .Padding(16f)
    .Children(
        Text.New("Card title").FontSize(18f).FontWeight(FontWeight.Bold),
        Text.New("Some body text here.")
    );
```

**Row layout example:**

```csharp
var toolbar = Flex.Row(gap: 8)
    .Padding(12f)
    .AlignItems(AlignItems.Center)
    .Children(
        Text.New("File"),
        Text.New("Edit"),
        Text.New("View")
    );
```

---

## 2. TextElement

Renders text. Supports multi-line wrapping, text overflow with ellipsis, and line clamping.

**Builder:**

```csharp
Text.New("content")
```

**Properties (in addition to common):**

| Property | Type | Default |
|---|---|---|
| `Content` | `string` | `""` |
| `Overflow` | `TextOverflow` | `TextOverflow.Clip` |
| `MaxLines` | `int?` | `null` (unlimited) |
| `Selectable` | `bool` | `false` |
| `SelectionGroup` / `SelectionIndex` | `TextSelectionGroup?` / `int` | `null` / `-1` |
| `Spans` | `IReadOnlyList<TextSpan>?` | `null` |
| `Links` / `LinkActivated` | `IReadOnlyList<TextLink>?` / `Action<string>?` | `null` |

`TextOverflow` values: `Clip`, `Ellipsis`.

A `TextSpan`'s `Decoration` is `Underline`, `LineThrough` or `DottedUnderline`, a row of squares
under the text where `Underline` draws a solid line (an escape such as `\xE9` that stands for
something the text cannot show); with both set, `Underline` wins.

**Soft hyphens.** A soft hyphen (U+00AD, `"\u00AD"` in C#) in the text marks a place where a long word may
break: `"inter\u00ADnational"`. A line that breaks there is drawn with a hyphen; anywhere else it shows nothing.
HultUI breaks words only where the text says so, and has no dictionaries. It works wherever text is laid out in
lines, the rich text editor included, but not in a `TextArea`, which breaks its rows at white space alone.

**Tabs.** A tab is blank, `TextMeasure.TabSpaces` (4) spaces wide wherever it stands, here and in the text fields. Tabs in
front of a line indent it. There are no tab stops: a tab after other text leaves a gap, but does not line up with the line
above. A view that needs columns replaces its tabs with spaces before it draws them, as Junction's diff does.

**Selection (opt-in via `.Selectable()`):**

- Click-drag to select, Shift-click to extend, Ctrl+A / Ctrl+C, right-click Copy
- A drag held above or below the scroll view the label is in scrolls that view, faster the
  further past its edge the pointer is, and the selection follows the text that comes into
  sight — for one long label and for a group alike
- Double-click selects the run of same-class characters under the pointer — letters, digits
  and `_` are one class, whitespace another, punctuation and symbols a third. So a
  double-click in code yields one identifier rather than everything up to the next space,
  and one in the indentation yields the indentation.
- Triple-click selects the line
- Shift with ←/→/↑/↓/Home/End/PageUp/PageDown moves the loose end of the selection;
  Ctrl+Shift+Home/End reach the ends of the document

Give several labels the same `SelectionGroup` and their own `SelectionIndex` and one
selection runs across all of them — the group holds it as line numbers, so it survives
virtualized rows being recycled and copies lines that were never realized. Set the group's
`RevealLine` so keyboard extension can scroll a line that has walked off screen into view.

A screen reader reads a selectable label by character, word and line, is told what is selected in it, and can select in it
itself. A label that is not selectable is read as a whole. In a group each label tells its own part of the selection.

**Links:**

`Links` marks ranges of `Content` as links; following one calls `LinkActivated` with that range's
target. They stay part of the flowing, selectable text instead of becoming their own elements, and
work for everyone:

- **Pointer:** a hand over the link, and a click or a tap follows it. A press beside the links goes to
  what is behind the label, such as a list's row.
- **Keyboard:** Tab and Shift+Tab stop at each link, with the focus ring round it, and Enter follows it.
  To keep links out of Tab's way, see "Links in text" in [FOCUS.md](FOCUS.md#links-in-text).
- **Screen reader:** each link is a node of its own under the label, read as a link and opened from there.
- **Look:** underlined, in the text's own colour. A `TextSpan` over the link that sets a colour or a
  decoration takes the underline's place. Keep an underline in it: a colour alone is lost to who cannot
  tell the two apart (WCAG 1.4.1).

```csharp
Text.New(message)
    .Selectable()
    .Spans([new TextSpan(start, length, accent, Decoration: TextDecoration.Underline)])
    .Links([new TextLink(start, length, url)], OpenInBrowser);
```

**Example:**

```csharp
var heading = Text.New("Welcome to HultUI")
    .FontSize(24f)
    .FontWeight(FontWeight.Bold)
    .TextColor(new Color(30, 30, 30, 255));

var truncated = Text.New("This is a very long description that will be cut off...")
    .Width(200f)
    .FontSize(14f);
truncated.Overflow = TextOverflow.Ellipsis;
truncated.MaxLines = 2;
```

---

## 3. TextInputElement

A single-line text input field. Extends `BoxElement`, so it supports backgrounds, borders, and corner radius.

**Builder:**

```csharp
TextInput.New()              // Empty input
TextInput.New("initial text") // Pre-filled
```

**Properties (in addition to BoxElement):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `Text` | -- | `string` | `""` |
| `Placeholder` | `.PlaceholderText("hint")` | `string` | `""` |
| `PlaceholderColor` | -- | `Color` | `rgb(150,150,150)` |
| `SelectionColor` | -- | `Color` | `rgba(66,135,245,80)` |
| `CursorColor` | -- | `Color` | `rgb(0,0,0)` |
| `FocusBorderColor` | -- | `Color` | `rgb(66,135,245)` |
| `CursorWidth` | -- | `float` | `1.5f` |
| `Masked` | `.Password()` | `bool` | `false` |
| `ReadOnly` | `.ReadOnly()` | `bool` | `false` |
| `MaxLength` | `.MaxLength(50)` | `int?` | `null` (no limit) |
| `SpellCheck` | `.SpellCheck()` | `bool` | `false` |
| `SpellCheckWords` | `.SpellCheck(words)` | `IReadOnlySet<string>?` | `null` |
| `Spans` | `.Spans(spans)` | `IReadOnlyList<TextSpan>?` | `null` |
| `AtomicRuns` | `.FindAtomicRuns(fn)` | `Func<string, IReadOnlyList<AtomicRun>?>?` | `null` |
| `TextChanged` | `.OnTextChanged(handler)` | `Action<string>?` | `null` |
| `Clipboard` | -- | `IClipboard?` | Set by Application |
| `CanUndo`, `CanRedo` | -- | `bool` (read-only) | |

**`Masked`** makes a password field. The value is drawn as bullets — while an input method
composes, its preedit shows among them, the rest stays bullets — and everything about the
field's geometry is measured on the bullets too: the selection highlight, where a click puts
the caret, how the arrow keys step, and the width a field without one of its own grows to.
Measured on the text, each of those would trace what the bullets hide. For the same reason the
value is one word, as a browser's password field is: Ctrl+Left/Right go to the ends,
Ctrl+Backspace/Delete erase to them, a double-click selects it all, and Ctrl+Z takes a run of
typing back whole rather than a word at a time. Focused, it asks the platform for password
input (`TextInputKind.Password`): on Wayland the input method is told the field is a password;
on Windows, where SDL ignores that, the window is left with no input context while the field
has the keyboard, as a native password box does — no composition, nothing learned. A screen reader is told
the field is a password (UIA's `IsPassword`, AT-SPI's `password text` role) and is given the
bullets as its value and its text, never the value itself (the text gives a magnifier the caret's
place); and Cut and Copy do nothing — the keys and the menu
items alike, greyed out in the menu — because any application can read the clipboard. Paste
still works, and `Text`, `TextChanged`, the caret and the selection all work on the real
value. Its fluent setter is `.Password()` (`.Password(false)` clears it), named unlike the
property for the reason `.Chromeless()` is. It follows a rebuild like every other property,
which matters most here: unkeyed siblings are matched by position, so when a field before it
goes away the live element that becomes the password field may be one that was built unmasked.

**`ReadOnly`** shows a value that the user can select and copy, and not change. The field keeps its focus, its caret
and its place in Tab's order, which a disabled one does not. Typing, paste, cut, undo, an input method and a
reader's `SetValue` do nothing. Its menu has Copy and Select All, and a phone shows no keyboard for it. Enter,
Backspace and the other editing keys go on to the app. Setting `Text` from code still works. `TextArea`, `RichTextEditor`,
`ComboBox`, `NumericUpDown`, `DatePicker`, `TimePicker` and `ColorPicker` have it too. It looks like any other field; give it another
`TextInputStyle` if the difference should show.

**`MaxLength`** is the most the user can put in, counted in UTF-16 units as HTML's `maxlength` is: "é" is one
or two, most emoji are two or more. What is typed or pasted, committed by an input method or set by a reader is cut to
what fits, never inside a character, and an emoji that does not fit whole stays out. Text set from code is not cut, and neither is
text that was too long already: the user can shorten it. Nothing tells the user why typing stopped, so
show the limit beside the field. `TextArea` has it too, where a line break is one.

**`SpellCheck`** puts a wavy line, in the theme's `ErrorColor`, under misspelled words, and starts the menu on one with up to five
suggestions, "Add to dictionary" and "Ignore". It is for text the user writes in their own words, so turn it on there: a
message, a title, a description. `TextArea` and `RichTextEditor` have it too.

```csharp
TextInput.New(summary).SpellCheck()
TextArea.New(message).SpellCheck(projectWords)      // right here, whatever a dictionary says
TextArea.New(answer).SpellCheck().Language("fr")    // held to French, not to the user's languages
```

- **The system's checker is asked:** Windows' own, or Enchant on Linux where it is installed. Where there is none, or no dictionary for
  the language, nothing is marked. `Application.SpellChecker` holds it: set your own `ISpellChecker`, or null for none.
- **The languages are the user's own,** as they told the system. A word is right when one of them has it.
- **Left alone:** the word being typed until the caret leaves it, names and code (`HultUI`, `Foo.Bar`, `--flag`, a path, anything between
  backticks), and a line that is mostly wrong, which is in another language. In a rich text also code blocks and inline code.
- **`words`** is your set, and may grow while the field shows. Its comparer says whether letter case counts. Hand the same set on each build.
- **"Add to dictionary"** adds to the user's words in the system, so other apps know the word too. "Ignore" lasts until the app closes.
- **A correction** is one undo step, and in a rich text it keeps the word's format.
- A masked, read-only or disabled field is never checked, nor one of another `InputKind` than text, nor one that shows `AtomicRuns`.
- **For a setting:** `Application.SpellChecker = null` turns it off in every field at once, and the checker it held turns it on again.
  `Application.GetSpellingDictionariesAsync()` tells which languages are checked. Say so in the setting: a language without a
  dictionary has no marks, which looks as if all were right.
- A headless session starts without a checker, so a test does not depend on the machine: give it a `WordListSpellChecker`.

A screen reader is told which words are marked: NVDA says "spelling error", Narrator and Orca "misspelled". They are told of the whole text, or in one
of over 20,000 characters of the line with the caret. [The design](design/SPELL-CHECK.md) says why it is built as it is.

**`Spans`** colours ranges of the value without changing it (mask-token highlighting, say),
the same `TextSpan` that `TextElement` and `TextAreaElement` take. They are not drawn while
the field is masked or an input method is composing.

**`AtomicRuns`** draws stretches of the value as other text: an escape such as `\xE9` for a
byte a file name holds that is not text (kept in the value as the lone surrogate U+DC80 + byte,
which no shaper or clipboard takes), a chip for a token. The function is handed the value and
returns `AtomicRun(Start, Length, Shown, Color, Decoration)`s, sorted and apart; each is drawn
as `Shown` in its colour (transparent: the field's) and decoration (`DottedUnderline` marks an
escape as not typed text), and the caret, the selection, Backspace, Delete and the word keys
treat it as one character. The value stays the truth: deleting an escape and pressing Ctrl+Z
brings the byte back with its escape, and typing `\xE9` types four characters no run covers.
Copy and Cut carry the shown text, and pasting that same text back into the field puts the
value's characters back; text copied anywhere else pastes as typed. A screen reader is given the
shown text, with the caret in it, and its edits leave the runs it did not touch alone. The
function is called once per change of the value, never per frame, and is ignored while the
field is `Masked`. It is compared by reference, so hand the same function each build (a
static). A run that is empty, shows nothing, overlaps the one before, leaves the value or
splits a surrogate pair throws `InvalidOperationException`, and so does an unpaired surrogate
in the value that no run covers, where the field first uses the answer; an edit that would
throw is not made. The builder is `.FindAtomicRuns(fn)`, not `.AtomicRuns(fn)`, because the
property is a delegate and `el.AtomicRuns(fn)` would call it.

```csharp
static IReadOnlyList<AtomicRun>? Escapes(string value)
{
    List<AtomicRun>? runs = null;
    for (int i = 0; i < value.Length; i++)
        if (value[i] is >= '\uDC80' and <= '\uDCFF')
            (runs ??= []).Add(new AtomicRun(i, 1, $"\\x{value[i] - 0xDC00:X2}",
                EscapeColor, TextDecoration.DottedUnderline));
    return runs;
}

var name = TextInput.New(decoded).FindAtomicRuns(Escapes).OnTextChanged(v => edited = v);
name.Select(0, decoded.LastIndexOf('.') is > 0 and var dot ? dot : decoded.Length);
```

`Undo()` and `Redo()` do what Ctrl+Z and Ctrl+Y do, for an Edit menu or a toolbar button;
both return false when there was nothing to do.

`Select(anchor, caret)` selects a range from code, the caret drawn at `caret`, as
`TextAreaElement.Select` does: a rename field selects the name without its extension with
`Select(0, dot > 0 ? dot : name.Length)`, where `dot` is `name.LastIndexOf('.')`. Both offsets are clamped to the value and the range is
widened outward to whole surrogate pairs and atomic runs; it raises nothing, since the text did not change, and
it ends the current undo step. `InsertText(text)` types text at the caret over the selection, as
a paste does: one undo step of its own, never merged with typing, the caret after it, and
`TextChanged` raised so a controlled field's value follows. It works on a field without focus
(an Insert menu, text typed elsewhere and forwarded here). Both cancel an input method's
composition first, and neither publishes the PRIMARY selection.

**Built-in interaction features:**

- Click to place caret
- Click-drag to select text
- Shift-click to extend selection
- Double-click to select a word
- Triple-click to select all
- Ctrl+A to select all
- Ctrl+C / Ctrl+X / Ctrl+V for clipboard (only Ctrl+V on a `Masked` field)
- Ctrl+Z to undo, Ctrl+Y or Ctrl+Shift+Z to redo
- Ctrl+Left/Right for word navigation, Ctrl+Backspace/Delete to erase a word
- Horizontal scroll when text overflows the box
- Right-click menu: Undo, Redo, Cut, Copy, Paste, Select All. The press moves the caret there first, unless it is inside the selection

The Ctrl+letter chords match the letter printed on the key (`KeyDownEvent.LayoutKey`), not
its position: on a German keyboard Ctrl+Z is the key `KeyCode` calls `Y`, and on a French one
Ctrl+A is the key it calls `Q`.

**Undo** takes back one action as a person counts them, not one keystroke: typing undoes a
word at a time (a step ends where the next word starts), a run of Backspaces or of Deletes
undoes as one, and a paste, a cut, deleting a selection and an input-method commit are each a
step of their own. Moving the caret or clicking ends a run. Undoing an edit made over a
selection brings the selection back with the text. 200 steps are kept.

**A value set from code forgets the history.** Setting `Text` to a different string — the app
clearing a field after its form was sent, or reformatting what was typed — drops every step,
because their offsets describe the old text. The rebuild after each keystroke in a controlled
field hands back the value the field already holds, which changes nothing and keeps the
history. A rebuild that *replaces* the element (see Reconciliation under `TextAreaElement`)
loses it along with the caret.

A "word" means the same thing to every one of these as it does to a double-click:
letters, digits and `_` form one class, whitespace another, and punctuation and symbols a
third — so `feature/my-branch` and `src/core/Foo.cs` are several stops, not one. The rule
lives in `WordBoundary` and is shared by `TextInputElement`, `TextAreaElement` and
`TextElement`.

**The theme owns the box — style the theme or give the element a `Style`.** `ApplyTheme`
runs on *every* style pass, not once, and it re-imposes `Padding`, `BorderWidth`,
`CornerRadius`, `BackgroundColor` and `BorderColor` each time. A `.Padding(...)` or
`.Background(...)` set on the input itself survives exactly until the next pass and then
silently reverts. Three ways to a field that differs from the theme's:

- **`.Style(TextInputStyle)`** — a reusable look, resolved ahead of the theme: every knob
  of `TextInputStyle` is nullable (`Background`, `FocusBackground`, `Border`,
  `FocusBorder`, `Underline`, `FocusUnderline`, `Placeholder`, `Cursor`, `Selection`,
  `Padding`, `BorderWidth`, `CornerRadius`, `FontSize`, `UnderlineThickness`,
  `FocusUnderlineThickness`), and null falls through to `Theme.TextInput`, then the
  palette. Declare it once as a static and apply it per field; it is compared by
  reference, so a fresh object every build is a style pass every build. A height the
  style does not name is left to the element, and **the line is centred in whatever height
  the field has**, the same place the caret goes — so a bordered form field is one
  element:

  ```csharp
  static readonly TextInputStyle Field = new()
  {
      Background = Bg, Border = Divider, BorderWidth = new Thickness(1f),
      CornerRadius = new CornerRadius(8f), Padding = new Thickness(0, 10, 0, 10),
  };

  TextInput.New(value).Style(Ui.Field).Height(34f).FlexGrow(1)
  ```

- **`DrawsChrome = false`** hands the box back to you: the theme then leaves padding,
  border, radius and fill alone, and the element draws only its text, caret and selection.
  Use it for an input embedded in a search box or a toolbar that draws its own frame.
- **Wrap the input in a `Box`** that carries the frame, for a composed control — a
  magnifier beside the text, a button inside the field. A plain bordered field no longer
  needs this.

`FontSize` is the exception: the theme value is only a default (`??=`), so a builder
`.FontSize(...)` on the input wins over both the style and the theme. `TextColor` and
`FontFamily` are not touched by the theme at all. `TextAreaElement` takes the same
`TextInputStyle` through its own `.Style(...)` and has **no** `DrawsChrome`.

**Example:**

```csharp
var searchBox = TextInput.New()
    .PlaceholderText("Search...")
    .Width(300f)
    .Height(36f)
    .CornerRadius(4f)
    .Background(new Color(245, 245, 245, 255))
    .OnTextChanged(text => Console.WriteLine($"Query: {text}"));
```

---

## 4. CheckboxElement

A toggle checkbox. Click to toggle between checked and unchecked. Draws a check mark when checked.

**Builder:**

```csharp
Checkbox.New()          // Unchecked
Checkbox.New(true)      // Pre-checked
```

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `IsChecked` | -- | `bool` | `false` |
| `OnChanged` | `.OnCheckedChanged(handler)` | `Action<bool>?` | `null` |
| `CheckboxSize` | -- | `float` | `18f` |
| `BorderWidth` | -- | `float` | `2f` |
| `BoxColor` | -- | `Color` | `rgb(200,200,200)` |
| `CheckedColor` | -- | `Color` | `rgb(66,135,245)` |
| `CheckmarkColor` | -- | `Color` | `rgb(255,255,255)` |
| `CornerRadius` | -- | `float` | `3f` |
| `UseMnemonic` | -- | `bool` | `false` |

**Mnemonics** (`UseMnemonic`): `&` in `Label` marks the letter, `&&` is an ampersand. The box
draws and reads out `DisplayLabel` ("&Wrap lines" is "Wrap lines"), and `Mnemonic` is the
letter, lower case ('w'). The letter is underlined only while Alt is held, as a menu bar's
titles are (`AltGr`, which types, shows nothing), and not after a click or after the window
loses the foreground with Alt down. Choosing the control with Alt and the letter is the app's: a
dialog matches the key against `Mnemonic`, as an app routes its `MenuBar`. A label that comes
from data leaves it off, so its ampersands stay ampersands.

**Example:**

```csharp
var row = Flex.Row(gap: 8)
    .AlignItems(AlignItems.Center)
    .Children(
        Checkbox.New(false)
            .OnCheckedChanged(v => Console.WriteLine($"Dark mode: {v}")),
        Text.New("Enable dark mode")
    );
```

---

## 5. RadioButtonElement

A radio button. Only one radio button in the same group can be checked at a time. When a radio button is selected, all others in the same group within the element tree are automatically deselected.

**Builder:**

```csharp
RadioButton.New("groupName")          // Unchecked, in group
RadioButton.New("groupName", true)    // Pre-checked, in group
```

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `GroupName` | -- | `string` | `""` |
| `IsChecked` | -- | `bool` | `false` |
| `OnChanged` | `.OnRadioChanged(handler)` | `Action<bool>?` | `null` |
| `RadioSize` | -- | `float` | `18f` |
| `BorderWidth` | -- | `float` | `2f` |
| `CircleColor` | -- | `Color` | `rgb(200,200,200)` |
| `CheckedColor` | -- | `Color` | `rgb(66,135,245)` |
| `DotColor` | -- | `Color` | `rgb(255,255,255)` |

Clicking an already-checked radio button does nothing. The group scope is the entire element tree (walks up to the root, then searches all descendants).

**Example:**

```csharp
var options = Flex.Column(gap: 6).Children(
    Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(
        RadioButton.New("size", true).OnRadioChanged(v => { if (v) SetSize("small"); }),
        Text.New("Small")
    ),
    Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(
        RadioButton.New("size").OnRadioChanged(v => { if (v) SetSize("medium"); }),
        Text.New("Medium")
    ),
    Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(
        RadioButton.New("size").OnRadioChanged(v => { if (v) SetSize("large"); }),
        Text.New("Large")
    )
);
```

---

## 6. ScrollViewElement

A scrollable container. Extends `BoxElement`. Clips overflowing children and provides scrollbar rendering.

**Builders:**

```csharp
ScrollView.New()          // Default: vertical scroll
ScrollView.Vertical()     // Same as New() -- vertical scroll
ScrollView.Horizontal()   // Horizontal scroll (row direction, X scrollbar shown, Y hidden)
```

**Properties (in addition to BoxElement):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `ScrollOffsetX` | -- | `float` | `0` |
| `ScrollOffsetY` | -- | `float` | `0` |
| `ScrollSpeed` | `.ScrollSpeed(40f)` | `float` | `40f` |
| `VerticalWheelScrollsSideways` | -- | `bool` | `false`; `true` from `ScrollView.Horizontal()` |
| `ShowScrollbarX` | -- | `bool` | `false` |
| `ShowScrollbarY` | -- | `bool` | `true` |
| `ScrollbarColor` | -- | `Color` | `rgba(128,128,128,100)` |
| `ScrollbarThumbColor` | -- | `Color` | from the theme: 3 to 1 on its page and on the track |
| `ScrollbarWidth` | -- | `float` | `6f` |
| `UserScrolled` | -- | `Action?` | `null` |
| `ContentWidth` | -- | `float` | (read-only) |
| `ContentHeight` | -- | `float` | (read-only) |

Scroll offset is automatically clamped to the valid range based on content size.

**An offset set before layout is kept.** Setting `ScrollOffsetX` or `ScrollOffsetY` before the
view has a size, or content, to clamp against on that axis (before its first layout, as on the
build that makes it, or with no content laid out yet) keeps the offset as given (not below 0),
and reading it back gives it. The layout pass applies it once the view and its content have a
size, clamped to the content then. Until plan 17's round 10 it clamped to 0 at once, so a view
made with an offset opened at the start: Vesper's Brief, made again on the way back from
another view, can now be made where it was left, and its columns made for that offset in the
same build. A later setting (or `ScrollBy`, from the offset kept) replaces it; the user's scroll
(the wheel, the scrollbar, the autoscroll, a virtual list's keys) moves what is on screen and
drops it; a reveal asked for after it is applied from it (below). Applying it is a scroll from
code and calls no `UserScrolled`. A patch keeps the live view's offset, kept or applied, as it
always has. A `VirtualListElement` knows its rows' height before its layout, so there an offset
waits for the viewport only, and lands where it did before (clamped to the rows at once, and to
the rows less the viewport at the layout).

**Interaction features:**

- Mouse wheel scrolling
- Scrollbar thumb drag
- Track click
- Middle-click autoscroll (`ScrollBy(dx, dy)` from the frame loop; `CanAutoScroll` says whether there is anywhere to go)
- The arrow, page, Home and End keys: with the focus in it, for a key nothing used, and as a Tab stop of its own when it has more than it shows and nothing in it takes the focus ([FOCUS.md](FOCUS.md#scrolling-with-the-keys))

**Nesting.** A scroll view takes the wheel axes it can move on and hands the rest to the
scroll views around it, so nested views work for both axes and a list at the end of its
range hands the next gesture to the page. A gesture stays with the view it started on
while the events keep coming, Shift turns a vertical wheel sideways, and a wheel over an
overlay is the overlay's. A horizontal view (`VerticalWheelScrollsSideways`) turns a
vertical wheel it cannot use into sideways motion, as Windows' list view does — but only
when no scroll view around it can still move that way, so a strip inside a scrolling page
never traps the wheel. An app's own `ScrollEvent` handler on a scroll view runs after
the view's, and sees what was used through `ConsumedX`/`ConsumedY`. The rules, and how to
take part from your own code, are in
[LAYOUT.md — Nesting scroll views](LAYOUT.md#nesting-scroll-views). A *virtualized* list
still cannot scroll sideways itself; wide lists use a pan (below and there).

**Reveal before layout.** `ScrollRangeIntoView(top, height)` scrolls the minimum
distance to show a band of content, and needs the viewport height to do it. Called
before the view has been laid out (from `OnAfterBuild`, say — that runs before the
layout pass), it holds the request and applies it when the extent is next computed,
so a reveal asked for on the same frame the content appeared is not lost. It is applied
after an offset set before layout, from it: an offset put back, then the cursor's row
revealed, moves the least distance from where it was put back. `ScrollIntoView(child)`
and `ScrollRangeIntoViewHorizontal(left, width)` are the element and sideways forms; the
sideways one does nothing before the view has a width (it holds no request).

**`UserScrolled`: the user moved the view.** Called after the user's input moved the offset:
the wheel, the scrollbar (a track click, each move of a thumb drag), the autoscroll (the middle
button held, a selection held past the edge) and a virtual list's own scroll keys. Once per
move that changed the offset, after the view has moved, so the listener reads where it went from
`ScrollOffsetX`/`ScrollOffsetY` and may build its owner again from inside the call. Sideways
motion handed to a `SidewaysScroller` moves the app's pan, not the offset, and calls nothing.
`ScrollEvent` stays the wheel's, and its handlers run as before; for a wheel notch,
`UserScrolled` comes as the view's own handler finishes, before an app's handler on the view.
The scrollbar and the autoscroll raise no `ScrollEvent`, so a view that made what it shows
again only on the wheel's event showed blank columns after a track click or a drag (Vesper's
Brief, until plan 17's round 10).

**A scroll from code raises nothing.** Setting `ScrollOffsetX`/`ScrollOffsetY`, `ScrollBy` or
a reveal (including one assistive technology asks for) moves the view and tells no handler and
no `UserScrolled`. A view that makes only what is in view, picked from the offset (Vesper's
Brief columns), listens to `UserScrolled` for the user's scrolls, and sets a scroll it is about
to make *before* its build and picks from that: a build that makes what the old offset shows
and then scrolls (from `OnAfterBuild`) leaves what it scrolled to unmade, with nothing to build
it until the next key.

**`ScrollSidewaysWith(ISidewaysScroller)`.** Set when the horizontal offset is owned by
something other than the view's own `ScrollOffsetX` (a `HorizontalPan`). The wheel's
sideways motion (a trackpad swipe, Shift+wheel) and `ScrollBy`'s `dx` go there instead,
and autoscroll asks it whether sideways travel is possible. A panned list without this
cannot be scrolled sideways by anything but its scrollbar.

**Example:**

```csharp
var list = ScrollView.Vertical()
    .Height(400f)
    .ScrollSpeed(60f)
    .Children(
        Flex.Column(gap: 4).Children(
            Enumerable.Range(0, 100)
                .Select(i => Text.New($"Item {i}").Padding(new Thickness(4, 8, 4, 8)))
                .ToArray()
        )
    );
```

---

## 7. CanvasElement

A custom drawing surface. Extends `BoxElement`, so it inherits backgrounds, borders, and corner radius. The `Draw` callback receives an `ICanvasDrawingContext` with coordinates relative to the element's content box.

**Builders:**

```csharp
Canvas.New(draw)   // With draw callback
Canvas.New()       // Without draw callback (set Draw property later)
```

**Properties (in addition to BoxElement):**

| Property | Type |
|---|---|
| `Draw` | `Action<ICanvasDrawingContext>?` |
| `TextSource` | `IAccessibleTextSource?`: the text a screen reader reads on the canvas (below) |

**ICanvasDrawingContext methods:**

| Method | Description |
|---|---|
| `Bounds` | The drawing area (`Rect`, read-only) |
| `DrawRect(rect, fill)` | Filled rectangle |
| `DrawLine(from, to, color, strokeWidth)` | Line between two points |
| `DrawCircle(center, radius, fill)` | Filled circle |
| `DrawCircleStroke(center, radius, color, strokeWidth)` | Circle outline |
| `DrawRoundedRect(rect, radius, fill)` | Filled rounded rectangle |
| `DrawRoundedRectStroke(rect, radius, color, strokeWidth)` | Rounded rectangle outline |
| `DrawText(text, position, color, fontSize)` | Text at a given position |
| `DrawText(text, position, color, fontSize, halo, haloWidth)` | Text over a halo — its glyph outlines stroked `haloWidth` wide in `halo` — legible on any background (labels over photographs and dark images) |
| `MeasureText(text, fontSize)` | Advance width of `text` in the font `DrawText` uses, for placing and separating labels |
| `DrawImage(source, dest, sourceRect, sampling)` | A rectangle of an image (in its own pixels) over `dest`, resampled per `ImageSampling` (`Nearest`, `Linear`, `Cubic`, or `Default`); frame sources are cut too |
| `FillPolygon(points, fill)` / `DrawPolyline(points, color, width)` | Antialiased polygon fill and open polyline |
| `PushClip(rect)` / `PushTransform(matrix)` / `Pop()` | Clip and transform until the matching `Pop`; the matrix is in canvas coordinates |
| `DrawTextLine(text, origin, style, spans)` | One line of text, never wrapped, top-left at `origin`, through the label pipeline: shaping, font fallback, the style's face, colour spans, backgrounds and decorations; returns its advance width |
| `FillPath(path, fill)` | A `CanvasPath` filled by its `FillRule`, antialiased, every subpath closed |
| `FillPath(path, gradient, box)` | The same with a `Gradient`, laid over `box` (the path's `Bounds` when null) as a gradient background is over its box |
| `StrokePath(path, color, stroke)` | A path's outline drawn as a `StrokeStyle` says: width, caps, joins, dashes |
| `DrawLine(from, to, color, stroke)` | A straight line with a `StrokeStyle`: dashed, capped, and snapped when horizontal or vertical (below) |
| `FillRect(rect, gradient)` | A rectangle filled with a `Gradient` |

A clip or transform the callback leaves open is undone when it returns (`PopAll`), so it never
leaks into the elements painted after the canvas.

**Paths.** A `CanvasPath` (`HultUI.Core.Rendering`) is lines and curves: `MoveTo`, `LineTo`,
`QuadTo`, `CubicTo`, SVG's `ArcTo` (end point, radii, rotation, large-arc and clockwise flags),
`Close`, and whole shapes (`AddRect`, `AddRoundedRect`, `AddEllipse`, `AddPolyline`). It is plain
managed data; the renderer keeps a native copy of a path drawn unchanged from one frame to the
next until it next changes, so build a path when its data changes, not in the callback. A path
rebuilt every frame should be one object, `Clear()`ed and refilled: it allocates nothing once its
lists have grown. Its geometry answers hit tests in the canvas's own coordinates, which a
canvas's pointer events already arrive in: `Contains(point)` (by the fill rule),
`DistanceTo(point)` (to the outline: "within 4 px of this edge"), `Length`, `PointAt(fraction)`
(a label along an edge) and `Bounds` (tight round the curves, not their control points).

A `StrokeStyle(width)` carries `Cap` (`Butt`, `Round`, `Square`), `Join` (`Miter`, `Round`,
`Bevel`), `MiterLimit` (4), and `Dashes` (on, off, … in canvas units) with a `DashOffset`, as SVG
reads them; `StrokeStyle.Dashed(width, on, off)` and `StrokeStyle.Dotted(width)` make the usual
two. The dash array is not copied: keep the style, not one made in each draw.

```csharp
// An area chart's series, built when its data changes: the line, and the band under it fading out.
var line = new CanvasPath();
var band = new CanvasPath();
var bandFill = Gradient.Vertical(new Color(36, 99, 235, 120), new Color(36, 99, 235, 0));
var lineStroke = new StrokeStyle(2) { Join = LineJoin.Round, Cap = LineCap.Round };
var grid = StrokeStyle.Dashed(1, 4, 4);

void Rebuild(ReadOnlySpan<Point> points, float baseline)
{
    line.Clear();
    line.AddPolyline(points);
    band.Clear();
    band.AddPolyline(points)
        .LineTo(new Point(points[^1].X, baseline))
        .LineTo(new Point(points[0].X, baseline))
        .Close();
}

var chart = Canvas.New(ctx =>
{
    for (float y = 0; y < ctx.Bounds.Height; y += 40)
        ctx.DrawLine(new Point(0, y), new Point(ctx.Bounds.Width, y), new Color(0, 0, 0, 40), grid);
    ctx.FillPath(band, bandFill);
    ctx.StrokePath(line, new Color(36, 99, 235), lineStroke);
});
```

A context that cannot draw paths (one that only records or measures) gets defaults: a path's
fill and stroke become `FillPolygon` and `DrawPolyline` of its flattened outline, a styled line a
plain one, and a gradient fill nothing. The renderer draws them all.

**`Draw` runs only when the canvas is drawn.** That is in a frame that draws, and only while
the canvas's box meets the visible area of the scroll view or clipping box around it; a box of
no size meets nothing. Work that must follow the canvas's size goes in `.OnLayoutChanged`
(Events, above), not in `Draw`.

**Text lines.** `DrawTextLine` is how a document too large to lay out is drawn: a file viewer, a
log, a hex dump, each visible line one call. It draws as a label does, through the same shaping,
fallback, caches and span painter (`TextSpan` colours, backgrounds for a selection or a search
hit, decorations), and it never wraps: what a line is, is the app's to say. The line runs
rightward from `origin` whatever the style's alignment or direction, and the advance width it
returns, trailing blanks included, places the next piece after it. Keep each visible line's string between frames: layouts
are cached by content, so a redraw of the same strings shapes nothing, and a scroll through a huge
file does not grow the caches. Keep a call under 4,096 characters. Measure the cell and the line
height with `TextMeasure.MeasureFont(style)` (`FontMetrics`), clip a panned line with `PushClip`
or a clipping parent box, and set size-dependent state (how many lines fit) in `.OnLayoutChanged`,
not in the callback. A context that does not implement it draws the text through `DrawText`.

**Text for a screen reader.** `TextSource` (`IAccessibleTextSource?`) is the text a screen reader
reads and moves through on the canvas, by character, word and line (UIA's Text pattern, AT-SPI's
Text), with its caret and selection. With `.AccessibleRole(AccessibilityRole.Document)` the canvas
reads as the terminal does. The bridges read it on their own threads, so it returns immutable
`AccessibleText` snapshots; give its geometry in window coordinates (`WindowContentBox` is the
canvas's origin there). Call `NotifyTextSourceChanged()` when the text, the caret or the selection
changes; a rebuild that hands the canvas a different source object tells it without a call.

**Showing an image under your own zoom, pan and rotation.** `DrawImage` with a source
rectangle is the zoom and pan, `PushTransform` around it the rotation or mirror, and the
sampling decides what a magnified pixel looks like: `Nearest` keeps it a hard-edged square
(what someone inspecting single pixels wants), `Cubic` is the smooth choice for a
picture fitted to its view. Fed from a `PixelFrameSink` in `PixelFormat.Gray8`, a monochrome
image uploads one byte a pixel when its grey levels change.

```csharp
var view = Canvas.New(ctx =>
{
    var b = ctx.Bounds;
    ctx.PushClip(new Rect(0, 0, b.Width, b.Height));
    ctx.PushTransform(Matrix3x2.CreateRotation(MathF.PI / 2, new Vector2(b.Width / 2, b.Height / 2)));
    ctx.DrawImage(sink, new Rect(0, 0, b.Width, b.Height), new Rect(0, 0, 512, 512), ImageSampling.Cubic);
    ctx.Pop();
    ctx.Pop();
});
```

**Example:**

```csharp
var chart = Canvas.New(ctx =>
{
    float w = ctx.Bounds.Width;
    float h = ctx.Bounds.Height;

    // Draw axes
    ctx.DrawLine(new Point(0, h), new Point(w, h), new Color(0, 0, 0, 255), 1f);
    ctx.DrawLine(new Point(0, 0), new Point(0, h), new Color(0, 0, 0, 255), 1f);

    // Draw a data point
    ctx.DrawCircle(new Point(w * 0.5f, h * 0.3f), 6f, new Color(66, 135, 245, 255));

    // Draw a label
    ctx.DrawText("50%", new Point(w * 0.5f + 10, h * 0.3f - 8), new Color(0, 0, 0, 255), 12f);
})
.Size(400f, 200f)
.Background(new Color(250, 250, 250, 255));
```

**Pixel snapping.** Coordinates are in DIPs and the renderer decides what lands on a
device pixel. The rule is CSS's: snap the *edges* of a shape onto the device grid, then
derive its size from the snapped edges — never round position and size independently,
or two shapes sharing a coordinate can round apart and open a one-pixel seam. Knowing
which operations snap tells you what a custom drawing can rely on:

| Operation | Snapped? |
|---|---|
| Borders (`DrawBorder`, the stroke of a rounded rect) | yes, edges and thickness; drawn **inside** the border box, not straddling its edge |
| Solid fills (`DrawRect`, backgrounds, gradients) | yes; a rect asked for at all becomes at least one device pixel, so a 0.3-DIP caret cannot vanish, while a zero-size rect stays empty |
| `DrawLine` (the render context's) | **only when axis-aligned**; diagonals keep raw coordinates, because nearly every diagonal in the framework is a hand-drawn glyph (a checkbox tick, a chevron) that snapping would kink. A canvas's plain `DrawLine(from, to, color, width)` is never snapped |
| A canvas's styled `DrawLine(from, to, color, stroke)` | **only when axis-aligned**, as the render context's, so a chart's dashed grid line stays crisp; and only while the canvas is moved and scaled by the display scale alone: under a rotation or a zoom the snap would land off the grid, so the line keeps its coordinates |
| Arcs and rounded corners | no — snapping a curve steps it |
| `FillPolygon`, `DrawPolyline`, `FillPath`, `StrokePath` | no — antialiased along their slopes and curves; a caller that wants a crisp edge places its points on the grid itself |
| Images drawn at their own size, one image pixel to one device pixel: pixel frames (`IPixelImageSource`: a video frame drawn from its pixels rather than a GL texture, Reel's seek-bar stills, a WebView's CPU frames), GPU frames (`IGpuImageSource`: a video through GL or Vulkan's interop, a WebView's GPU frames) and still bitmaps (`SkiaImageSource`, whole, a crop from a sheet, or faded: an icon rasterized at its box times the display scale, a poster fetched at its card's size) | yes, while the canvas only moves and scales evenly: the image's first pixel goes to the nearest whole device pixel, so it is copied, not blended. Drawn at any other size, or under a rotation, a skew or an uneven scale, it stays where layout put it. A source made at the size it is drawn times `DisplayScale` gets this for free |
| Text, shadows | no — text keeps subpixel positioning, shadows are blurred |

Two consequences worth knowing. A snapped fill's size is *position-dependent*: a 1-DIP
rule at 1.5× is one device pixel at one `y` and two at another, which is correct — a
position-independent size is what opens seams. A line is the exception and keeps a
constant weight, since it has a width rather than two edges. And a fill drawn out to
the same edge as a border is pulled back by half the stroke width, because two
antialiased curves on one boundary blend rather than cover, and the fill showed through
at rounded corners. A custom control that draws its own frame and fill should do the
same.

Everything above is invisible at scale 1.0. A pixel test for renderer geometry that only
runs at 100% is a false green; the headless driver takes `--scale` for this reason.

---

## 8. ImageElement

Displays an image from an `IImageSource`. The source is provided by the platform backend. The `Fit` property controls how the image is scaled within the element's content box.

| The picture | Its source, in `HultUI.Rendering.Skia` |
|---|---|
| A file you did not choose: one a user picked, an attachment, an address in a document | `SkiaImages.FromFile`, `FromBytes`: one of the three below, by what the file holds |
| A photo or a screenshot: PNG, JPEG, WebP, BMP, ICO | `SkiaImageSource` |
| A GIF or a WebP that moves | `SkiaAnimatedImageSource` |
| An SVG file | `SkiaSvgImageSource` |
| Pixels your program makes as it goes | `PixelFrameSink`, or an `IPixelImageSource` of your own |

They can be made on any thread, and throw `InvalidOperationException` for a file they cannot read.

**Builder:**

```csharp
Image.New()            // No source yet
Image.New(source)      // With an IImageSource
```

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `Source` | `.ImageSource(source)` | `IImageSource?` | `null` |
| `Fit` | `.ImageFit(fit)` | `ImageFit` | `ImageFit.Contain` |

**ImageFit values:**

| Value | Behavior |
|---|---|
| `Contain` | Scale uniformly to fit entirely within the box (may letterbox) |
| `Cover` | Scale uniformly to cover the box entirely (may crop) |
| `Fill` | Stretch to fill the box exactly (may distort) |
| `ScaleDown` | Like `Contain`, but never scales up beyond intrinsic size |
| `None` | Render at intrinsic size, no scaling |

If the source is `null` or not yet loaded, the element renders nothing. The intrinsic size of the image is used for layout measurement when no explicit width/height is set.

**Example:**

```csharp
var avatar = Image.New(avatarSource)
    .Size(48f, 48f)
    .ImageFit(ImageFit.Cover);

var banner = Image.New(bannerSource)
    .Width(Dimension.Percent(100))
    .Height(200f)
    .ImageFit(ImageFit.Cover);
```

**Still images.** `SkiaImageSource` is the Skia renderer's source for a picture that does not
change: `FromFile`, `FromBytes`, `FromPixels`, or `new SkiaImageSource(bitmap)` for an
`SKBitmap` you decoded or drew yourself. The source takes the bitmap over. It marks it
immutable so the image it draws shares the bitmap's pixels instead of copying them (a copy
would hold a 3840×2400 photo twice, 35 MB more), and it disposes the bitmap when it is
disposed. Finish drawing into the bitmap before you hand it over, and do not change or
dispose it afterwards: hand over a `Copy()` if you want to keep drawing.

```csharp
var bitmap = new SKBitmap(64, 64);
using (var canvas = new SKCanvas(bitmap))
    canvas.Clear(SKColors.Teal);                  // all drawing first
var source = new SkiaImageSource(bitmap);          // then hand it over
var picture = Image.New(source).Size(32f, 32f);   // dispose `source`, not `bitmap`, when done
```

**Decode at the size you draw.** A still image costs its decoded pixels, four bytes each,
whatever size it is drawn at. Decode it, or ask a server for it, at the device pixels its box
covers: the layout size times `Window.DisplayScale`. A fixed "twice the layout size" holds
four times the pixels it draws at 100 % (a 168 × 252 poster: 677 KB instead of 169 KB), and
drawing it smaller also makes Skia build a mipmap chain for it. For `ImageFit.Cover`, size it
by the side that decides the fit (the height, for a picture wider than its box), so it still
has a pixel for every pixel drawn. `DisplayScale` changes when
the window moves to a monitor with another scale, which arrives as `Window.Resized`: ask
again at the new size then, key any cache by the size asked for, and drop what was decoded
for the old scale once the new pictures are in. Aperture's `PosterCache` does all three. A
picture whose box follows the window (a backdrop across a page) passes through every width
while the window is dragged: round its size up to a step (Aperture uses 128 device pixels),
so it is asked for again only when the window passes one, keep drawing the old picture until
the new one is in, and then drop the old one.

**Dispose a picture on the UI thread.** Decode wherever you like, but an element that holds
a source can draw it on any frame, and only the UI thread draws. Disposed on another thread,
its native image can be freed in the middle of a draw. A cache that lets pictures go where a
download lands, on the thread pool, should hand them to the UI thread instead: Aperture's
`PosterCache` keeps what its count cap pushes out until the UI thread next asks it for a
picture, and disposes them then.

**Pictures that move.** `SkiaAnimatedImageSource` plays a GIF or an animated WebP wherever it is drawn: in an image, on a
canvas, in a rich text document.

```csharp
var source = SkiaAnimatedImageSource.FromFile("waves.gif");
Image.New(source).AccessibleName("Waves at night"),
Button.New(source.IsPlaying ? "Pause" : "Play").OnClick(_ =>
{
    if (source.IsPlaying) source.Pause(); else source.Play();
    MarkDirty();                                   // the button's text
})
```

- **Give it a way to pause.** What moves for more than five seconds needs one (WCAG 2.2.2).
- **For a user who asked the desktop for less motion** it shows its first frame, and plays once you call `Play()`. The button above
  says "Play" then. See [ANIMATIONS.md](ANIMATIONS.md#less-motion).
- **Out of view it stands still** and costs nothing: scrolled away, in a minimized window, or in no tree. It goes on from there.
- **It plays as often as the file says.** Set `Plays` for another number, null for ever. `Ended` is raised after the last.
  `Restart()` goes to the start, and `CurrentFrame` to any frame.
- **It holds two or three frames, not all of them**, and decodes the next one on the thread pool.

`SkiaImageSource` shows the first frame of the same file, for a list of thumbnails for example.

**SVG files.** `SkiaSvgImageSource` draws an SVG file sharp at every size and on every monitor: it is made into pixels at the device
pixels its box covers, again when that changes. In a PDF it stays shapes. Its text is drawn in your app's fonts.

```csharp
var logo = SkiaSvgImageSource.FromFile("logo.svg");           // .svgz too; or FromBytes, FromText
Image.New(logo).Height(32f),                                  // as wide as the drawing is then
Image.New(logo.WithColor(theme.TextColor)).Size(20f, 20f),    // what the file calls currentColor
Image.New(logo.Tinted(theme.Primary)).Size(20f, 20f),         // all of it in one colour
```

- **Keep the source, and ask for the colour each time you build.** `WithColor` and `Tinted` give the same source for the same colour,
  with what it has drawn. Disposing the one that was read from the file disposes those too.
- **Without a size it is as large as the file says**: its `width` and `height`, else its `viewBox`.
- **What is drawn:** shapes, paths, text (on a path too), style sheets in the file, gradients, patterns, clips, masks, markers,
  filters, blend modes, `use` and `symbol`, and PNG, JPEG and SVG pictures inside the file.
- **What is not:** scripts, animation, HTML (`foreignObject`), vertical writing, and anything from another file or address.
  Nothing else is read and nothing is fetched, so a file from someone you don't know tells nobody that it was opened.
- **A file made to be slow is cut short**: what goes past a limit is left out. Still, the worst that was found held the UI thread for about a
  second at the first draw. The 15,441 icons, flags and logos it was tried on took at most 43 ms each to read and draw.

For Phosphor's icons and file types see [ICONS.md](ICONS.md).

**Changing pixels.** A source whose pixels change over time — a video frame, a
camera, a software-rendered view — implements `IPixelImageSource`, and the renderer
draws its current bytes without copying. `PixelFrameSink` is the ready-made one: a
ring of three pinned buffers the producer writes through a `Span<byte>`, from any
thread.

```csharp
var sink = new PixelFrameSink();
var view = Image.New(sink).Width(640f).Height(360f);

// Producer thread. FramePublished fires here; marshal before touching the tree.
sink.FramePublished += _ => Application.InvokeOnMainThread(() => view.MarkPaintDirty());

using (var frame = sink.BeginWrite(640, 360, PixelFormat.Bgrx8888))
{
    frame.Pixels.Fill(0x40);   // rows are frame.Stride bytes apart
    frame.Publish();
}
```

Mark the element layout-dirty too when the frame size changes, since it is the
intrinsic size. The renderer holds a frame from the draw until the frame is
flushed and only then hands it back, so a producer never overwrites what is being
uploaded; with three slots it never has to wait for it either. A GPU renderer uploads a
frame once per `Version` and draws that texture until the next, so a still frame repainted
behind a moving pointer or a tooltip costs no upload; a producer that changes published
pixels must therefore publish a new version (the sink does on every `Publish`). The `x` formats
(`Rgbx8888`, `Bgrx8888`) are opaque with the fourth byte ignored, which is what a
decoder emitting `rgb0`/`bgr0` needs. `Gray8` is one byte a pixel, opaque grey — a
monochrome image after its grey-level mapping — and its rows are `width` bytes, not
`width * 4` (`PixelFormats.BytesPerPixel` says which). Under the headless host the render log
records `version=N` for every frame drawn.

---

## 9. ToggleSwitchElement

An on/off switch: a pill-shaped track with a knob that slides to the on side. Same
contract as a checkbox (click or Space toggles, `OnChanged` reports the new state),
but the knob animates across the track and the element reads as a **switch** to
assistive technology, so a reader says "switch, on" rather than "check box, checked".

**Builder:**

```csharp
ToggleSwitch.New()                    // Off
ToggleSwitch.New(true, "Wi-Fi")       // On, with a label to the right
```

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `IsOn` | -- | `bool` | `false` |
| `OnChanged` | `.OnToggled(handler)` | `Action<bool>?` | `null` |
| `IsEnabled` | `.Enabled(bool)` | `bool` | `true` |
| `Label` | -- | `string?` | `null` |
| `TrackWidth` / `TrackHeight` / `KnobSize` | -- | `float` | `40` / `20` / `14` |
| `TransitionSeconds` | -- | `float` | `0.15` (zero snaps) |
| `KnobPosition` | -- | `float` (read-only) | where the knob is drawn, 0..1 |

Colours (`OnTrackColor`, `OffTrackColor`, `OffBorderColor`, `OnKnobColor`,
`OffKnobColor`) and sizes come from `Theme.ToggleSwitch` (`ToggleSwitchTheme`),
which derives from the palette: the on track is `Primary`, the off state is an
outlined `SurfaceVariant`. Override per app with
`Theme.Dark.With(new ToggleSwitchTheme { TrackWidth = 48f })`.

A disabled switch (`.Enabled(false)`, [Enabled](#enabled)) is drawn at `ToggleSwitchTheme.DisabledOpacity`.
`IsOn` can still be set from code.

The knob position is a single number the element owns. Setting `IsOn` on a mounted
element tweens it; on an unmounted one (the incoming twin of a rebuild, or an
element not yet shown) it snaps, so a rebuild that patches `IsOn` onto the live
element slides the knob from wherever it currently is.

**Example:**

```csharp
ToggleSwitch.New(settings.DarkMode, "Dark mode")
    .OnToggled(on => settings.DarkMode = on);
```

---

## 10. ProgressBarElement

A horizontal progress bar: a track with a fill that grows from the left to the
fraction `Value` is of `Minimum`..`Maximum`. It stretches to the width it is
offered, so it sits in a column the way a divider does; give it a `Width` to fix
it. Labels, percentages and captions are the app's to compose around it.

**Builder:**

```csharp
ProgressBar.New(0.68)                 // 68 % of the default 0..1 range
ProgressBar.New(340, max: 500)        // 340 of 500
ProgressBar.New().Indeterminate()     // activity with no known fraction
```

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `Value` | `.Value(v)` | `double` (clamped) | `0` |
| `Minimum` / `Maximum` | `.Range(min, max)` | `double` | `0` / `1` |
| `IsIndeterminate` | `.Indeterminate(bool = true)` | `bool` | `false` |
| `Fraction` | -- | `double` (read-only) | `0..1` |
| `Height` | -- | `float` | `4` |
| `CornerRadius` | -- | `float?` | `null` (a pill) |
| `SweepPosition` | -- | `float` (read-only) | where the indeterminate segment is |

`TrackColor`, `FillColor`, `Height` and `CornerRadius` come from
`Theme.ProgressBar` (`ProgressBarTheme`): the fill is `Primary` on a
`ControlBorder`-coloured track. A value set on the element itself wins over the theme, so
two bars in one panel can be coloured apart.

The palette's track is half as thick as the bar, centred behind the fill. Track and fill both stand
out from the page, so they are close to each other in lightness, and the thickness tells them apart
for someone who does not see the difference in colour. A track with a colour of your own, on the
element or in the theme, is as thick as the bar; `ProgressBarTheme.TrackHeight` sets either.

The indeterminate sweep is a looping tween that runs only while the element is
mounted and stops the moment it leaves the tree or `IsIndeterminate` clears, so an
idle window with a finished bar renders nothing. For a user who asked the desktop for
less motion the segment stands in the middle of the track and fades slowly down and up
([ANIMATIONS.md](ANIMATIONS.md#less-motion)).

**Accessibility:** reads as a **progress bar** with a read-only range value; set
`AccessibleName` to say what is progressing.

**Example:**

```csharp
Flex.Column(gap: 6).Children(
    Text.New($"Downloading update — {pct}%").FontSize(12f),
    ProgressBar.New(pct, max: 100));
```

---

## 11. SpinnerElement

A busy indicator: a ring of dots with the leading one at full colour and a fading
tail, turning for as long as the element is on screen. Drop it in a row beside the
label of whatever is waiting.

**Builder:**

```csharp
Spinner.New()          // the theme's size (16)
Spinner.New(24f)       // a fixed size
```

**Properties (in addition to common):**

| Property | Type | Default |
|---|---|---|
| `Size` | `float` | theme `16` |
| `Color` | `Color` | theme `Primary` |
| `DotCount` | `int` | `8` |
| `PeriodSeconds` | `float` | `0.9` |
| `TailAlpha` | `float` | `0.15` |
| `Phase` | `float` (read-only) | where the leading dot is, 0..1 of a turn, or of a pulse |

All of these come from `Theme.Spinner` (`SpinnerTheme`); a size passed to the
builder wins over the theme's.

The turn is a looping tween that starts from the element's first paint and stops
itself as soon as the element is no longer hanging off a hosted root, so a rebuild
that stops asking for the spinner stops the tween and nothing has to be serviced
after a build. `Element.IsHosted` is the check it uses.

For a user who asked the desktop for less motion it does not turn: the whole ring fades slowly
down and up, once in two seconds whatever `PeriodSeconds` says
([ANIMATIONS.md](ANIMATIONS.md#less-motion)).

**Accessibility:** reads as an indeterminate **progress bar** named "Loading"; set
`AccessibleName` to say what is being waited for. The name is announced once the spinner has
turned for a second, so a short wait is silent.

**Example:**

```csharp
Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(
    Spinner.New(14f),
    Text.New("Fetching…").FontSize(12.5f));
```

---

## 12. NumericUpDownElement

A number field with step buttons: the value on the left, an up/down strip on the
right. The range is enforced by the element, so callers stop clamping at every
site. Up/Down and the wheel step by `Step`, PageUp/PageDown by `LargeStep`,
Home/End go to the bounds, a held button repeats after a short delay, and typing
replaces the value on Enter (or blur) after parsing; Escape reverts an edit.

**Builder:**

```csharp
NumericUpDown.New(12, min: 6, max: 72)                 // integers, step 1
NumericUpDown.New(1.5, 0, 10, step: 0.5)               // shows one decimal
NumericUpDown.New(12).Format(v => $"{v:0.#} pt")       // custom display; typing parses a plain number
```

**The number is written as the user's culture writes it**: "1,5" in Sweden. A point or a comma typed is
the decimal separator in every culture, since a keypad has only one of them. `Culture` pins one for a
field whose number belongs to a format, such as a scale in a config file. A `Formatter` decides for itself.

**Properties (in addition to common):**

| Property | Fluent | Type | Default |
|---|---|---|---|
| `Value` | `.Value(v)` | `double` (clamped, snapped) | `0` |
| `Minimum` / `Maximum` | `.Range(min, max)` | `double` | `0` / `100` |
| `Step` | `.Step(s)` | `double` | `1` |
| `LargeStep` | `.LargeStep(s)` | `double?` | ten steps |
| `Formatter` | `.Format(fn)` | `Func<double, string>?` | as many decimals as the step |
| `Culture` | `.Culture(c)` | `CultureInfo` | the current culture |
| `OnChanged` | `.OnValueChanged(h)` / `.Changed(h)` | `Action<double>?` | `null` |
| `ReadOnly` | `.ReadOnly()` | `bool` | `false`; the buttons, keys and wheel do nothing |
| `DisplayText` / `IsEditing` | -- | read-only | what the field shows; whether a typed edit is pending |

The box reuses `Theme.Dropdown` (like the date and time pickers) so a form row
shares one shape; the strip comes from `Theme.NumericUpDown`
(`NumericUpDownTheme`: `ButtonWidth`, chevron colour and stroke, pressed fill,
`RepeatDelaySeconds`, `RepeatIntervalSeconds`).

**One field that should not share the shape** — a compact stepper in a tight row, a
wide picker — takes a `DropdownStyle` through `.Style(...)`: every knob of
`DropdownTheme` made nullable (`Background`, `BorderColor`, `TextColor`,
`PlaceholderTextColor`, `ChevronColor`, `CornerRadius`, `BorderWidth`,
`FocusBorderWidth`, `Padding`, `FontSize`, `MinWidth`, `ChevronGap`, `ChevronShape`,
`ChevronStrokeWidth`, `PopupGap`), laid over the theme by `DropdownTheme.Resolve`. The
same `.Style(...)` exists on `DropdownElement`, `DatePickerElement`,
`TimePickerElement` and `ColorPickerElement`, so one declared style reshapes any field in the family. Declare it
once as a static; it is compared by reference.

```csharp
static readonly DropdownStyle Compact = new() { Padding = new Thickness(2, 6), FontSize = 11f, MinWidth = 48f };
NumericUpDown.New(count, 1, 9).Style(Compact)
```

`OnChanged` runs for user gestures only — buttons, keys, wheel, typing and
assistive technology — never for assigning `Value`.

**Accessibility:** reads as a **spin button** with a writable range value.

**Example:**

```csharp
NumericUpDown.New(settings.FontSize, 6, 72)
    .Format(v => $"{v:0.#} pt")
    .OnValueChanged(v => settings.FontSize = v);
```

---

## 13. PaneSplitter and SplitterHandleElement

The draggable border between a fixed-size pane and whatever fills the rest of a row
or column. It is a **model plus a handle**, not a container: `PaneSplitter` holds
the pane's size as app state and reports it as it moves (the way `HorizontalPan` holds
its offset), and the owner rebuilds the pane at that size. A size written onto an
element would be overwritten by the next build. (A `HorizontalPan` moves its own cells and
re-applies the offset in each `Cell` it makes, so its owner builds nothing for a step.)

```csharp
// Once, in the component:
_split = new PaneSplitter(MarkDirty, Persist, min: 180, max: 600, initial: 260);
_split.AttachDrag(root);   // on an ancestor: a drag ends with the pointer off the handle

// In Build():
Flex.Row().AlignItems(AlignItems.Stretch).Children(
    fileList.Width(_split.Size).FlexShrink(0),
    _split.Handle(),
    diff.FlexGrow(1));
```

| Member | Meaning |
|---|---|
| `Size` | the pane's width (side by side) or height (stacked), always within `min..max` |
| `Handle()` / `Handle(hover, grabbed)` | the grip, themed or with explicit tints |
| `AttachDrag(root)` | hears the move and release on an ancestor; passive, so an idle window does not repaint per pointer move, and asks for moves only while dragging, so an idle one makes no move event either |
| `Restore(size)` | set from remembered settings; no callback |
| `IsDragging` | true while the border follows the pointer, dragged or picked up |
| `IsPickedUp` | true from the click that picks the border up to the one that places it |
| `SplitterAxis.Vertical` (constructor) | stacked panes: the handle is a horizontal strip dragged up and down |

`onChanged` follows a drag once per frame that may be drawn, at the pointer's latest
position, and the release applies the last one (see "A drag rebuilds once per frame" in
REACTIVITY.md); `onCommitted` runs once per drag (and per key step), so a
settings file is written once rather than sixty times a second. The grab is
remembered as pointer-at-press plus size-at-press, so a splitter dragged past its
minimum does not jump when the pointer comes back.

**A click picks the border up, and the next click places it**, for who cannot hold a button and move
(WCAG 2.5.7); it needs nothing of the app. Between the two the border follows the pointer with no
button held, the handle draws a line along itself, and a screen reader is told. By touch the second
tap says where. A press is a click when it moved less than 5 px, however long it was held.

- **Escape puts the border back**, and so does Android's Back, the window losing the foreground, and
  the handle leaving the window. `onCommitted` does not run then.
- **The placing click does nothing else**: no control under it is pressed, no menu opens, and the
  keyboard focus stays where it is.
- **A key moves on from there**: an arrow key places the border where it is, then moves it a step.

**A pane that is costly to build can follow the drag with no build.** `onChanged` runs on
the press, on each move and on the release; only the moves change the size while
`IsDragging`. Have those give the pane on screen the size, through a `Ref`, and lay out
again; let the press and the release build as before. The press lights the handle (the
handler's element is the one built, so a build is what reaches the live one), and the
release builds what reads the size, from the size the drag left:

```csharp
_split = new PaneSplitter(() =>
{
    if (_split.IsDragging && _paneRef.Current is { IsHosted: true } pane
        && pane.Box.Width != Dimension.Px(_split.Size))   // the press moves nothing
    {
        pane.Width(_split.Size);
        pane.MarkLayoutDirty();
        return;
    }
    MarkDirty();
}, Persist, min: 180, max: 600, initial: 260);
```

Everything else a build reads from the size has to follow the layout too, or be built: the
diff beside Junction's file list reads its new width after the frame (its pan, see
LAYOUT.md), and while its lines wrap at that width the drag builds as before. Meridian's
response pane and Junction's two file lists do this (plan 17 round 10 step 13; a move with a
2,000-line response 38.8 → 2.5 KB, in Junction's Changes 42.0 → 2.4 KB).

**`SplitterHandleElement`** is the grip on screen: the resize cursor, a tint under
the pointer and a stronger one while grabbed, a focus ring, and the keyboard —
arrow keys along the axis move by `SplitterTheme.KeyStep` (Shift: five steps),
Home/End go to the bounds. It draws no line of its own but the one while it is picked up
(`Grabbed` made solid when the app set one, else the focus ring's colour); the pane beside it
already borders that edge. Theme: `Theme.Splitter` (`SplitterTheme`: `Thickness` 6,
`Hover`/`Grabbed` tints defaulting to the primary colour at 18 % and 40 %, `KeyStep`).

**Accessibility:** the handle reads as a **separator** named "Resize"; set
`AccessibleName` to say what it resizes. Its value is the pane's size, between the splitter's
smallest and largest, and a screen reader can set it. A `SplitterHandleElement` an app makes
without a `PaneSplitter` has no value.

---

## 14. ToastHost and ToastElement

Transient notices, bottom-centre: a plain one goes by itself, one with an action stays until it
is answered. `ToastHost` is app state, like `PaneSplitter`: the owner adds `Build()` to its root
on every build and the host calls back to rebuild when a toast appears, changes or goes.
`ToastElement` is the pill it draws.

```csharp
// Once, in the component:
_toasts = new ToastHost(MarkDirty);

// In Build():
if (_toasts.Build() is { } strip) root.AddChild(strip);

// Anywhere:
_toasts.Flash("Copied");
_toasts.Flash("Pushed main", ToastSeverity.Success, action: ("Create merge request", OpenMergeRequest));
_toasts.Flash("Push failed", ToastSeverity.Error, seconds: 4);
```

| Member | Meaning |
|---|---|
| `Flash(message, severity, action, seconds)` | show it for `Seconds`, or with an action for `ActionSeconds`; `seconds` overrides either |
| `Dismiss()` | take down whatever is up now, no fade |
| `Message` / `Severity` / `Action` / `Opacity` | the newest toast's |
| `IsShowing` | whether any toast is up |
| `Seconds` 1.7, `ActionSeconds` null (until answered), `FadeInSeconds`, `FadeOutSeconds`, `BottomMargin` 22, `ZIndex` 50 | the timings and placement |

The clock is a tween, not a task, so it runs on the frame loop's virtual time and a
headless test pumps exactly the seconds it means to. The strip spans the
window's bottom edge and is looked through by the pointer (`Element.IsHitTestVisible
= false`), so a toast over the bottom edge never steals the clicks meant for whatever
sits there; the pill inside it is still clickable.

**How long it stays** (WCAG 2.2.1):

- **A plain toast** stays `Seconds`. The time waits while the pointer is on it, and starts again
  when the pointer leaves.
- **A toast with an action** stays until the user chooses the action or closes it. Give it
  `seconds:` (or the host `ActionSeconds`) only where the action can be reached another way too.
  Then the pointer on it, or the focus in it, holds it.
- **A new plain toast** takes the place of the last plain one without blinking, and shows above one
  with an action that is still up.
- **A new toast with an action** takes the place of whatever is up.

**Clear of the focus** (WCAG 2.4.11). A toast that would hide half or more of the control that has the
focus moves up until it is clear of it, and back down once the focus is elsewhere. It stays where it is
while the focus is in the toast.

**Closing it.** A toast with an action has a close button, and Escape closes it while the focus is in
it. Both buttons are in the Tab order, last in the window. A focus that was in a toast that goes
returns to what had it before. A click or a tap closes a plain toast.

**Swiped away.** A finger drags the pill sideways (`OnPan`, touch only), and it fades as it
goes. Released past 40% of its width, or flicked that way at 600 DIP/s or more, it slides
off and is dismissed, as `Dismiss()`. Released short of that, it slides back and starts its
time again. It does not time out while a finger holds it, and one caught as it fades out
comes back whole. Swiping a toast that has an action does not run the action. The mouse
cannot drag it.

**`ToastElement`** draws the pill from `Theme.Toast` (`ToastTheme`: surface fill,
border, text, the action verb in `LinkColor`, `ErrorColor` for errors, and a green and an amber
for success and warnings). A severity draws a bar at the leading edge and a mark beside the
message: a tick in a disc, an exclamation mark in a triangle, a cross in a disc, so the severity is
not told by colour alone. The colours the app does not set are made to stand out from the pill,
whatever its `Background`; `MarkSize = 0` draws no mark. A message too long for
the window wraps, up to four lines, then ends in "…". The pill stays at least 16 DIP inside
the window's side edges, and the verb stays whole on one line beside the message. In a window too
narrow for that (a long word, or a message that would be cut at four lines) the buttons go under the
message, and in one too low for all four lines there are fewer. A single
word wider than the window, such as a long URL, is not broken and can still run past the edge.

**Accessibility:** a toast is an **alert** named by its message, which is announced as the toast
appears (`Element.Announce`: politely, an error assertively), with the action's label after it. The
action and "Close" are buttons inside the alert, and the mark is an image named by the severity.

---

## 15. VirtualListElement\<T\>

A scroll view that realizes only the rows in and around the viewport. Extends
`ScrollViewElement`. For a list in the thousands it is the difference between a frame
and a freeze; for a few dozen rows a plain `ScrollView` over a `Flex.Column` is simpler.

**Builder:** there is no `VirtualList` builder class — use the element's own factory.

```csharp
var list = VirtualListElement<FileEntry>.New()
    .Items(entries)                 // IReadOnlyList<T>
    .ItemHeight(24f)                // uniform rows (default 40)
    .RenderWith(e => Row(e))        // Func<T, Element>
    .AccessibleItemLabel(e => e.Name)
    .OnActivateItem(Open)           // a reader's Invoke/Select action on a row
    .OnSelectionChanged(ix => _selected = ix)
    .FlexGrow(1);
```

| Fluent | Property | Meaning |
|---|---|---|
| `.Items(list)` | `Items` | the data; any `IReadOnlyList<T>` |
| `.ItemHeight(h)` | `ItemHeight` | one height for every row |
| `.RowHeights(Func<T,int,float>)` | `ItemHeightFor` | per-row heights (the extension is not called `ItemHeightFor`: that name would bind to invoking the delegate) |
| `.RenderWith(Func<T,Element>)` | `ItemTemplate` | builds a row; called for every realized row on every pass |
| `.RenderWith(Func<T,bool,Element>)` | `ItemRowTemplate` | builds a row from its item and whether it is selected, and nothing else; the list keeps a realized row until one of those changes — see **Rows that show only their item** below |
| `.RenderWithState(Func<T,ListItemState,Element>)` | `ItemStateTemplate` | builds a row from its item and its `ListItemState` (selected, current), and nothing else; kept like item rows, and a cursor move makes only the two rows it moved between — see **Cursor** below |
| `.SelectedIndex(i)`, `.CanSelectMultiple()`, `.OnSelectionChanged(h)` | `SelectedIndex`, `CanSelectMultiple`, `SelectedIndices` | built-in selection, set by the app or by assistive technology |
| `.CurrentIndex(i)` | `CurrentIndex` | the current item, the keyboard's cursor (-1 for none); not the selection, and the list never moves it — see **Cursor** below |
| — | `ScrollIndexIntoView(i, alignment)` | scrolls an item into view by its index: in rows, `Nearest` (the least scroll) by default, or with its top, middle or bottom at the viewport's (`ScrollAlignment`); in columns, its column by the least scroll sideways, whatever the alignment |
| `.OnActivateItem(h)` | `OnItemActivate` | called when assistive technology invokes or selects a row through the accessibility bridge; pointer and keyboard activation are the row template's own `OnClick` / `On<KeyDownEvent>` handlers |
| `.KeyboardScroll(bool)` | `KeyboardScrollEnabled` | arrows / PageUp / PageDown / Home / End (in columns: Left / Right a column, pages sideways) for a list you made focusable; one that takes no focus and has no cursor scrolls by them as any scroll view does ([FOCUS.md](FOCUS.md#scrolling-with-the-keys)) |
| `.Flow(ListFlow.Columns, width)` | `Flow`, `ColumnWidth`, `RowsPerColumn` | items in columns that scroll sideways — see **Sideways: columns and wide rows** below |
| `.RowWidth(w)` | `RowWidth` | rows at least `w` wide, scrolled sideways by the list itself |
| `.Header(element)` | `Header`, `HeaderHeight` | a header the list owns: at the top of the viewport, as wide as a row, moved sideways with the rows (row flow only) — see **Sideways: columns and wide rows** below |
| `.SidewaysKeys(keys)` | `SidewaysKeys` | Left / Right (`SidewaysKeys.Arrows`) or Shift+Left / Right (`ShiftArrows`) move wide rows sideways a wheel notch; apart from `KeyboardScroll` — see **Keys and a finger across** below |
| `.PansSideways()` | `PansSideways` | a finger moves wide rows sideways, one way a swipe — see **Keys and a finger across** below |
| — | `ItemRect(i)`, `IndexAfter(i, move)` | where an item sits, in either flow; where a cursor move (`ListMove`) lands |
| — | `RowsAreComposite` | one item is a row of controls (a wrap grid), so the realized rows answer to assistive tech rather than one node per item — see **A row that is not one thing** below |
| — | `InvalidateHeights()`, `InvalidateRows()` | after a change the list cannot see; with `ItemRowTemplate`, whenever anything a row shows besides its item and selected state changes (the items' accessible labels stay: a label that reads other state is a new delegate, see **Item labels a list keeps** below) |
| — | `InvalidateRow(index)` | `InvalidateRows()` for one item: its row (if realized) and, unlike `InvalidateRows()`, its kept label are made again, every other row is kept — for something only a row or two show that moves (see **State that only some rows show** below) |
| `.SelectionHighlight(fill, radius, ring, width)`, `.SelectionHighlight(RowHighlight?)` | `SelectionHighlight` | the list draws the selection itself, under each selected row on screen, and makes its rows unselected, so a selection move makes no row; a `RowHighlight` with `BorderThickness` draws a ring whose width differs by side (an accent on one edge) — see **A selection the list draws** below |
| `.HoverHighlight(fill, radius, rows)` | `HoverHighlight`, `HoverRowFor` | the list draws a tint under the unselected row the pointer is on, so rows it keeps need no hover of their own; with `rows`, only under the rows it is true for (not a header) — same section |
| `.SelectionOverlay(element)` | `SelectionOverlay` | the list holds one element over the selected row, against its end, for what only that row shows — same section |
| `.StickyRows(Func<T,int,bool>)` | `StickyRowFor` | the rows held at the top while the rows after them scroll under them, each until the next pushes it off — see **Rows held at the top** below |

**How rows live.** With the one-argument template, the visible window plus a row or two of
overscan is rebuilt on every patch — the template is re-invoked, so a rebuild of the owning
component always shows current data with no reference tricks. A row with a `Key` is retained across passes and
patched instead of replaced, which is what keeps focus, a caret or a scroll offset alive
inside it; key rows that hold state. Rows are force-sized to their height and
`FlexShrink(0)`, so a template that wants a different height must say so through
`RowHeights`. A row's margins are laid out inside its place, as a column lays out a child's:
the row is as tall as its place less its top and bottom margins and as wide as the list less
its side margins, set in by them. The place — what `ItemHeight` or `RowHeights` gives, and what
scrolling, reveals and a reader's item bounds go by — keeps its height, so the margins add
nothing to the list's length, and a press in a margin reaches no row. A list whose rows need an
inset gives them margins instead of a box around each: the command palette's rows carry the
list's padding this way (its first row the top, its last the bottom), which saved a box and its
style per row made. (Until plan 17 round 7 step 5 a row's margins were dropped: it filled its
place.) A row inherits text style from the list like any other child: a `.FontSize()`,
`.TextColor()` or `.Cursor()` set above the list reaches every row that does not set its own.
(Until 2026-10-12 a row from the one-argument template was resolved under the theme's
defaults while it was made, and the next style pass resolved it again under the list,
which changed its font size and laid out every box and icon of every row a second time:
Junction's Branches walk laid out 255 elements a key, now 34.)

**Rows that show only their item.** Making every visible row again on every rebuild is
what lets a row show anything, and it is most of what a key walk costs: in a list whose
owner rebuilds on each selection move (Junction's History), twenty rows are made to change
the look of two. `.RenderWith((item, selected) => Row(item, selected))` is the promise that
a row shows its item and whether it is selected, and nothing else. The list then keeps a
realized row across rebuilds while the item at its index is still equal to the one it was
made from (`EqualityComparer<T>.Default`: the same object for a class, equal values for a
record or struct — a reload that reads the same data keeps its rows) and its selected
state (`SelectedIndex`, or the multi-selection with `CanSelectMultiple`) is unchanged. A
selection move makes two rows; a rebuild that changes neither makes none. A kept row is
the same element, so it keeps its hover, its focus and its layout.

```csharp
var list = VirtualListElement<Commit>.New()
    .Items(commits)
    .SelectedIndex(selected)                       // what `selected` below follows
    .RenderWith((c, selected) => CommitRow(c, selected));
```

The contract has a second half. Anything else a row shows — data that arrives later for an
unchanged item (counts, a CI status), a setting, the window width, a hover or focus tint
the owner draws itself, a value captured from the build — is invisible to the list, and the
kept rows go on showing what they showed when they were made, until they scroll out and back
in. When such a thing changes, call `InvalidateRows()` on the mounted list (through its ref,
at the top of the owner's build or after it): every row is made again from the latest
template. A convenient shape is a tuple of what the rows read, compared with the last build's:

```csharp
var shape = (stats, compact, Nocturne.Theme);   // what the rows show besides the commit
if (shape != _rowShape) { _listRef.Current?.InvalidateRows(); _rowShape = shape; }
```

Switching `Application.Theme` to another `Theme` object makes the rows again by itself, and so
does a change of the window's display scale (a move to a screen at another scale); a theme
changed in place does not. The scale matters because a glyph cut for it
(`Phosphor.Draw(…, scale)`, an app's own icon cache) is retired when the cache is invalidated
for the new scale and freed at the next invalidation: a kept row holding one drew a freed
raster, and Junction's branch rows lost every icon after a move to 150 % and back, until the
list made its rows again on a scale change. The window tells the list before its `Resized`
event, so an owner that moves its cache to the new scale there has the rows made with the new
glyphs. Handlers in a kept row are the ones it was made with, so
they should read live state (`SelectionContains(c.Hash)`) rather than a value the build
captured. A row whose index another item takes is not lost: it follows its item (below). The
one-argument template keeps its behaviour exactly; nothing changes for a list that does not opt
in. On the perf suite's selection walk the opt-in makes 3 rows per step instead of 19 and
allocates 26 KB instead of 97.

**Rows follow their item.** A row the list lets go of because another item now stands at its
index goes back, as it is, to the index where an equal item stands in the same selected state,
before the template is asked for that index. An insertion above the rows, a removal or a filter
moves the rows it shifts and makes only the rows that come into the window. A moved row is the
same element, so a field in it keeps the focus, and a reader hears it under its new item. So
**keep the index out of the item** unless the row shows it: an item that carries its index is
equal at no other index, and every row a change moves is made again. A row that shows something
of its place carries only that, and only while it shows it: Vesper's Detail rows carry whether
the zebra tint falls on them while the tint is on (`PaneRowItem.Odd`), not their index. Two rows
are still made again: a row under the pointer, unless the focus is in it (moved, it would take
its hover tint away from the pointer until the pointer moves), and every row a patch moves when
its build told the list `InvalidateRow` (what that tells follows a place, see below). On the
perf suite `virtual/filter 1,000 item rows, rows follow their item` makes 3 rows a step instead
of 19 and allocates 14.8 KB instead of 76.6, and `virtual/insert above 1,000 item rows, rows
follow their item` makes 1 row instead of 20 (7.1 KB instead of 80.5); their `rows carry their
place` twins still make every row that moved. Vesper's Detail type-to-find, once its items
dropped the index (headless, 400 files, NativeAOT): 195.7 → 102.9 KB a key, rows made 26.5 → 9.3.

**State that only some rows show.** A second highlight beside the selection (the open file
under a tree's cursor, the branches picked for a comparison), a folder's open state: these
change one or two rows at a time, and in the shape every change would make every row on
screen again. Put them in the item instead. The item can be a small record struct — the
row's model and those flags — made per index by an `IReadOnlyList<T>` view over the rows,
so the list compares the rows on screen and makes again exactly those whose flags moved,
with nothing allocated per row and no list built per rebuild:

```csharp
internal readonly record struct FileRowItem(TreeNode<string> Node, bool Open, bool Cursor, bool Expanded);

sealed class FileRowItems(App app, List<TreeNode<string>> rows) : IReadOnlyList<FileRowItem>
{
    public int Count => rows.Count;
    public FileRowItem this[int i] => new(rows[i], rows[i].Path == app.OpenPath,
        rows[i].Path == app.CursorPath, app.Tree.IsExpanded(rows[i]));
    // GetEnumerator: yield this[i] for each i
}
```

The model objects themselves have to be kept between rebuilds for the comparison to hold:
nodes made again by every build (a tree flattened from a fresh filter) are new objects at
every index, and every row is made again. Keep them while what they come from is the same.
Junction's Files tree, moved from a scroll view of every row onto a virtual list this way,
makes 2.3 rows a key in a search of 2,300 files (28 MB a key before, 0.28 MB now). Vesper's
Detail rows carry their mark, their cut-for-a-move state and a folder's measured size in the
item (`PaneRowItem`) rather than in the rows' shape: Insert makes the row it marked and the row
the cursor reached instead of all 30 on screen, 191 → 42 KB a key (headless, 400 files).

When the items are records the list is handed as they come (a folder's entries straight from
the loader) and the highlight is one value that moves, the app can instead tell the list the
rows it moved between: `InvalidateRow(index)` makes that one row again (and lets go of its kept
label), and keeps every other. Call it for the row the highlight left and the row it reached,
through the list's ref, before the rebuild patches the list — the same place `InvalidateRows()`
goes. In a build that calls it, the rows the patch moves are made again instead of following their
item: the indices it names are the new items', the rows it would move the old items':

```csharp
if (partner != _partnerWas && _listRef.Current is { } list)
{
    list.InvalidateRow(IndexOf(rows, _partnerWas));   // -1, or past the items, does nothing
    list.InvalidateRow(IndexOf(rows, partner));
}
_partnerWas = partner;
```

Vesper rings the file the other pane's cursor would be compared with, and in two folders of the
same names that ring moves with every key; in the shape it made every row of the pane again.
With `InvalidateRow` a key makes about 3.5 rows across both panes instead of 31.6 (same-name
walk, headless: 427 → 259 KB a key). The perf suite pins it: `virtual/partner walk beside 1,000 item
rows, every row told` makes 23 rows a step and allocates 105 KB, `… two rows told` makes 6 and
allocates 39 KB.

**A selection the list draws.** On item rows a selection move still makes two rows, the one
the selection left and the one it reached, when often all that changes in them is their
background. `.SelectionHighlight(fill, cornerRadius, ringColor, ringWidth)` has the list draw
the selection itself: a box at each selected row's border box (every selected row on screen
with `CanSelectMultiple`), under the row and before it is drawn, through the same call a box
makes for its own background and uniform border (`RowHighlight`), so it snaps and rounds the
same way. The rows are then made unselected — the template is asked with `selected = false` —
and a selection move makes no row at all: the list only draws the highlight somewhere else.

```csharp
var list = VirtualListElement<Tag>.New()
    .Items(tags)
    .SelectedIndex(caret)
    .SelectionHighlight(Nocturne.Neutral900, Nocturne.RadiusRow)   // what the rows' background was
    .RenderWith((t, _) => TagRow(t));                               // no background of its own
```

The pixels are the same as rows that drew it when the highlight is the fill, radius and ring the
row drew and the row's own background becomes transparent (a row with a ring keeps a transparent
border of the ring's width, so its contents stay where they were). A ring on some sides only — a
selected row marked by an accent on one edge — is the highlight's `BorderThickness`, a width per
side as a box's `.BorderWidth(Thickness)` takes it, drawn as a box draws such a border (the fill,
then the border on its own):

```csharp
list.SelectionHighlight(new RowHighlight(fill, new CornerRadius(3), accent)
{
    BorderThickness = new Thickness(2, 0, 0, 0),   // what the selected row's .BorderWidth(…) was: the top edge
});
```

Meridian's endpoint map draws its selected row this way (its rows keep a transparent 2 px top
border) and its hover tint with `.HoverHighlight(…, rows:)`, headings left out: a click makes no
row (2 → 0) and allocates 13.6 KB instead of 22.1 at 600 endpoints, with the same pixels.

It fits only a selection that
is a background. A row that shows its selection any other way cannot show it any more: a bolder
label or an icon's colour. Such a list keeps the selection in its rows. Assistive technology
reads the list's selection, not the rows', so it is told the same either way. On composite rows
(`RowsAreComposite`), which a reader reads as they are, a row made unselected would say it is not
selected: the list tells each row that says whether it is (its `AccessibleSelected` is set — make
it `false`) whether its item is, as it realizes, keeps or moves the row and as the selection moves.
A reader hears the same selected row and the same IsSelected changes as when the rows said it
themselves. The command palette's rows are such buttons.

Two more things a row would have to be told its selection for move to the list. A row that tints
under the pointer and leaves the tint off its selected row would keep the tint over the highlight,
since a kept row never learns it became selected: `.HoverHighlight(fill)` has the list draw the
tint, under the row the pointer is on (`Element.IsHovered`, what a row's own `.OnHover` sees) and
only if that row is not selected. The pixels are a row's own, and a row with a fill of its own
covers the tint. A row that took no tint of its own (a held section header, whose fill the tint
would go over, or a "No changes" line) is left out with `rows`: Junction's Changes list passes
`.HoverHighlight(Nocturne.Neutral900, Nocturne.RadiusRow, rows: (item, _) => item.Kind is …)`.
Something only the selected row has goes in `.SelectionOverlay(element)`: one
element the list holds over the selected row (`SelectedIndex`), at the row's end and as tall as it,
over the rows and under the scroll bars, scrolled and clipped as they are. A move only moves it, with
no layout. Hand back the element on screen from a build, or a new one, which is patched into it.

```csharp
list.SelectionHighlight(onPick ? Nocturne.Accent900 : Nocturne.Neutral900)
    .HoverHighlight(Nocturne.Neutral900)
    .SelectionOverlay(Kept(_affordancePart, shape, () => BuildAffordance(tint), "affordance"))
    .RenderWith((c, _) => HistoryRow(c));   // no selection, no hover, no affordance
```

The overlay leaves the row's flow, so that row lays out as the others do and a long subject runs
under it: give it the highlight's fill (Junction's History fades the subject out over 24 px before
the words, which leaves a difference of 1 in 255 on that strip over a short subject). It takes no
pointer, so a press on it is a press on the row: give the row's click what it should do. Items of a
list with item rows have no children in the accessibility tree, so it adds nothing a reader hears;
say what it says in the row's label if it matters. On composite rows it is read after them. It is
out of the tree while no row is selected. Junction's History took all three: a key makes no row (2 →
0) and allocates 16 KB instead of 40; a row that stays under the pointer as the caret passes
keeps its tint afterwards, which a row made again by the move lost until the pointer next moved.
Another highlight from a rebuild (a theme's colour) is
drawn on the next frame and makes no row; turning it on or off makes the selected rows again.
`.SelectionHighlight(null)` leaves the selection to the rows. On the perf suite's walk a step
makes 1 row instead of 3 and allocates 16 KB instead of 25 (`virtual/selection walk 1,000 item
rows, the list draws the highlight`); Junction's Tags table, whose caret's tint is the list's,
makes 1.5 elements a key instead of 45.5 and allocates 41 KB a key instead of 87. The highlight
can change colour with what is under it: a plain key in Junction's Branches moves the caret and the
branch picked together, so the list draws the pick's tint on a picked row and the caret's on any
other, the row's item says only whether it draws a pick of its own, away from the caret, and a key
makes no row (93 → 47 KB a key). A list can take it only while nothing else paints the selected row: Vesper's Detail panes let the list draw
the cursor (an accent fill and a 1 px ring, square-cornered) and go back to rows that draw it
while the zebra tint is on or a drag hovers a folder in the pane, either of which would paint over
the list's box; each is in the rows' shape, so the switch makes the rows again (Detail Down 35 →
23 KB a key). Something that needs the selected row's place — a menu opened under it — works it out
from the list (`ScreenContentBox`, `ItemHeight`, `ScrollOffsetY`), since no row is made selected.

When the list is then the only thing that shows the selection, a move need not rebuild its owner
at all: set `SelectedIndex` on the mounted list through its ref, and scroll the row into view
(`ScrollRangeIntoView`), as the command palette's Down does. The next build hands the list the same
index. A Down in Junction's palette made 32 elements and allocated 32 KB a key with its rows drawing
the choice, each in a box of its own; 14 elements and 15 KB with the list drawing it and the card
built again; and 3.9 elements (the rows scrolled in) and 3.7 KB with neither (plan 17, round 7,
step 5). When one panel beside the list shows the selection too, make that panel a part with a
signal of its own and write the signal with the move: only the panel builds (REACTIVITY.md, "Keep
what a key does not change in a child component"; Meridian's History, 52.1 → 21.6 KB a key).

**Rows held at the top.** `.StickyRows((item, index) => item.IsHeader)` says which rows are a
section's header in one list of rows. The list keeps the last sticky row at or above the first row
on screen realized, however far up it stands, and holds it at the top of the list until the next
sticky row reaches it and pushes it off, which is what `Sticky()` does for a header in a column of
its own (LAYOUT.md "Sticky"), for rows that are not elements. The pixels are the same at every
offset, a fractional one and a push-off among them.

```csharp
var list = VirtualListElement<Row>.New()
    .Items(rows)
    .RowHeights((r, _) => r.IsHeader ? HeaderHeight : RowHeight)
    .RenderWith((r, _) => MakeRow(r))
    .StickyRows((r, _) => r.IsHeader);
```

The function is asked once per row per invalidation, as `RowHeights` is, reads the item and the
index, and a list without it pays for none of this. Give the row a background, or what scrolls under
it shows through. The held row is a row like the others: told from the items, kept on item rows
while its item is, one row beside the ones on screen, so a rebuild makes it no more often. It moves
as a sticky element moves, when it is drawn, hit and read, never in layout, and
`ScreenBorderBox` says where it is, so a press, a popover and a focus ring find it there.
`.SelectionHighlight` and `.HoverHighlight` go on its background, under its content, where it is
drawn; a selected row going by under it stays under it, and `.SelectionOverlay` goes with a selected
held row, over it. `ScrollRangeIntoView` leaves a row clear of the row held at the top, by the row
heights, so the header of a section nothing has realized yet counts, and it does not scroll a sticky
row back off itself. A reader finds the held row where it is drawn: with `RowsAreComposite` it stands
in the tree before the rows on screen, and otherwise its item's node is moved there. With
`RowsAreComposite` a reader also counts a row among its section's rows, the ones between its header
and the next, and a header in no set, as a native list with groups counts its items: Junction's
Changes rows read "f01.txt, modified, 1 added, 1 removed 1 of 64" under an empty Staged section,
where they were counted among every row, the two headers too ("3 of 66"). Give a section's header a
sticky row for that, not a row like the others.

The rows below the held one are what they always were: a list without it reads the same on the perf
suite, and with it a wheel through 1,000 rows in sections costs 0.198 ms against its twin's 0.189 and
20.3 KB against 19.9, a key walk 0.203 ms against 0.195 and 12.3 KB against 11.8 (NativeAOT;
`virtual/wheel 1,000 rows in sections`, `virtual/section walk 1,000 item rows`, each with and without
`, sticky rows`). Junction's Changes list moved onto it from a scroll view of a column per section:
a key with 300 changed files allocates 317 KB instead of 3,078 and holds 571 elements instead of
3,160. What a scroll view gave and a list does not is the rows off screen: a reader and Tab reach
only the ones on screen, and the held row.

**An editor in a row.** A field or a rich text editor in a row holds its own text, caret and undo,
and an editor of fixed height leaves the row's height alone, so a key in it needs no row made and
no build. Make the row again only when something else in it shows the change: a `RichTextToolbar`
says so with `IsStale`, true when a build would make other buttons than the last one made. Wire an
editor's `SelectionChanged` through `IsStale` wherever it sits, not straight to a rebuild: one that
grows with its text (`AutoHeight`) lays itself out again without one.

```csharp
.OnDocumentChanged(d => { _doc = d; Edited(); })
.OnSelectionChanged(Edited)

void Edited()
{
    if (_bar.IsStale) { _list.Current?.InvalidateRow(CardRow); Rebuild(); }
}
```

The row that holds the keyboard focus is read through its elements, under its item's node, so a
reader reaches a control in a row with nothing set: see **A row that holds the focus** below.
Junction's review composer made its row again on every key, and built a tree with a reader
listening; kept: 150.4 → 2.0 KB a key, 206.7 → 2.0 with UIA, 1 tree a key → 0, the key's time −16 %
and −20 % (headless, JIT; NativeAOT −20 % both). The suite pins it:
`a11y/type in a rich text editor inside a VirtualList row, bridge on`, and its UIA twin.

**Item labels a list keeps.** The items' accessible labels have a contract of their own. The
accessibility tree asks for every item's label each time it is built — with a reader
listening, after every structural change and every scroll — so an item-rows list keeps each
item's label while the item is equal to
the one it was made from and `AccessibleItemLabel` is the same delegate. A label reads its item
and nothing else: the rows made again (`InvalidateRows()`, another theme, another display
scale) keep the labels, and new `Items` or another delegate let them all go. Pass a label that
reads only its item as a lambda that captures nothing, or keep the delegate in a field. A label
that reads other state is a new delegate when that state changes, which makes every label again
and tells a reader those that changed at the next frame, whether or not a row is made again:

```csharp
if (day != _rowsDay)              // a send is named by its time against today: "yesterday 23:59"
{
    _rowsDay = day;
    _listRef.Current?.InvalidateRows();   // the rows show the time too
    _itemLabel = null;                    // a new delegate below: the labels are made again
}
list.AccessibleItemLabel(_itemLabel ??= item => RowName(item.Entry, Now));
```

That is Meridian's history; Vesper's find results do the same when the folder their places are
told relative to moves. A lambda that captures the build's state is a new delegate every build
and keeps nothing. Until plan 17 round 13 `InvalidateRows()` let the labels go with the rows:
with a reader listening, Junction's History made its 1,000 labels again (217 KB) at each of the
four row-shape changes its start brings as its loads land, and again at every later one (a
stats page, the window crossing the compact width, a theme). On the walk with a recording bridge listening, keeping the labels takes a
step from 274 to 112 KB.
A reader hears an item's new label whether its row is on screen or not: a patch that finds another
item where a label was kept, or none (past the items' new end), asks the frame's in-place walk,
which names that item again, or tells it gone, with no tree built. The check is one comparison per
kept label and makes nothing; with no reader no label is kept. Until plan 17 round 11 an item
changed off screen kept its old name (Meridian's map said "seen 1×" for an endpoint seen again)
until something else walked or built the tree. Items added past the end are told the same way: a
patch that brings more items than the labels kept, the first new one with no row (below the
window), asks the walk, which makes their nodes; the labels kept grow to the items' number, so a
list served on demand (over 200 items on UIA, 2,000 on AT-SPI; no walk asks for its labels) asks once,
not at every patch. Until plan 17
round 12 a page appended below the window (Junction's History, Aperture's library) left a
reader's list at its old length (200 items where a build made 201) until something else walked.

**A scroll view of rows becomes a list.** A `ScrollView` over a padded `Flex.Column` of rows and
headings can move onto a list with the same pixels (Meridian's Discovery map, plan 17 round 10
step 11). What to carry over:

- **The column's padding and gaps are the rows' margins**: the first row takes the top padding,
  the last the bottom, every row the sides and a gap as its bottom margin, and `RowHeights` gives
  each row its height plus its margins. On the list itself the padding would hold the rows in
  while scrolled.
- **A heading's height is its text's**, as layout measures it: `TextMeasure.Measure(text,
  TextMeasure.StyleFor(size, family)).Height`, kept per text and display scale.
- **`.FlexGrow(1)` on the list.** A scroll view took its box's height by shrinking to it from its
  content's; a list measures no children (a parent measures it as a leaf, LAYOUT.md "A virtual
  list is sized by its parent"), and with nothing to shrink from it stays 0 tall.
- **What the rows' labels said goes in the item's.** A reader walked to a row's child labels; an
  item has none, so what only they said (Meridian's "seen 4× · 200") goes in the item label.

Two things change for good. A wheel notch makes the rows it brings in (Meridian: 1.5 rows,
7.4 KB a notch) where the scroll view moved the ones it had (0.1 KB). The row under a still pointer
takes its hover in the scroll's own frame in both (see "Hover follows a scroll under a still
pointer" above).

**Sideways: columns and wide rows.** By default the content width is the viewport's and a
wide row clips. Two settings make a list scroll sideways with its own `ScrollOffsetX`:

- `.Flow(ListFlow.Columns, columnWidth)` lays the items out in columns, a file manager's Brief
  view: every item is `ItemHeight` tall and `ColumnWidth` wide, a column holds `RowsPerColumn`
  of them (as many as fit the height, less the horizontal bar's room when the columns overflow),
  and the next column follows to the right. The list never scrolls vertically; a wheel notch,
  the vertical one included, moves a column, and middle-click autoscroll moves it sideways. Only
  the columns the viewport shows are realized. Give the list its size from its parent (a
  `.FlexGrow(1)` in a column, a fixed height): its cells never size it. Columns refuse
  `RowHeights`, whose unequal heights have no stable place in a column.
- `.RowWidth(w)` keeps row flow and lays every row out at least `w` wide (and at the viewport's
  width when that is wider); the content is `max(viewport, w)` wide.

**A header that scrolls with the rows.** `.Header(element)` gives a row-flow list a header of its
own: it stands at the top of the viewport at any vertical offset, is laid out as wide as a row
(`max(viewport, RowWidth)`), and moves sideways by the list's own `ScrollOffsetX`. One offset moves
both, so they cannot come apart, whatever scrolls the list: the wheel, a bar, a reveal, the
setters, a screen reader's Scroll pattern. A header kept in step by the app from `UserScrolled`
came apart on all but the first two, because `UserScrolled` is the user's input only. The rows
start below the header (`HeaderHeight`): `ItemRect`, the reveals and a page move count it, and the
vertical bar runs beside the rows only. The rows are cut off below the header, so a header with no
fill of its own never shows a row through it, and the pointer over the header band reaches the
header. A list with no items still shows it. A rebuild's new header is patched into the one on
screen, as a keyed row is, so a column head keeps its focus. Tab reaches the header's controls
before the list's, and a reveal of one of them scrolls only sideways. A screen reader meets the
header's nodes before the list's, as the list's siblings: the list's own children are its items.
Column flow refuses a header (and a header refuses column flow).

**Room for the bars.** The bars are drawn over the content, and take a press in a band 12 px wide
(`HitWidth`), wider than the 6 px they show at rest. So content that scrolls both ways reserves that
band at its ends: the last row ends above the horizontal bar, and the end of a wide row is left of
the vertical one. A bar that is not shown takes no room: a list that only scrolls down gets none at
the bottom. Columns size their rows per column to stay clear of the band, not the bar at rest. Any
`ScrollView` that scrolls down and across reserves the same, so `ContentWidth` and `ContentHeight` include it.

**Frozen leading columns.** A block holding a row's leading cells, `.Sticky(top: null, left: 0)`,
stays at the left while the rest of the row scrolls under it; the same block in the header stays
over it. The list is the nearest scroll view of both, and each block's row (or the header's row)
bounds it. Pass `top: null`: `.Sticky()` alone sets `top: 0` as well, which says nothing here,
since the row leaves the block no room to move down.

```csharp
Element Line(Element[] leading, Element[] rest, Color fill) =>
    Flex.Row().Children([
        Flex.Row().Sticky(top: null, left: 0).Background(fill).Children(leading),
        .. rest]);

list.RowWidth(columnsWidth)
    .Header(Line(headLeading, headRest, theme.Surface))
    .RenderWith(f => Line(Leading(f), Rest(f), theme.Background))
    .SelectionHighlight(selected).HoverHighlight(hover);
```

A `TableView` does all of this for a column marked `Frozen` (see **Frozen columns** under TableView).

- **Give the block a fill.** The cells scrolled under it are hidden only by it. Its fill is the
  row's own (striped rows give each block its stripe).
- **The list's highlights reach it.** `SelectionHighlight` and `HoverHighlight` are drawn under
  the rows, which the block's fill would cover. The list draws them again on a sticky block inside
  a row, clipped to the block, after its fill and before its cells. So the selected row, and the row
  under the pointer wherever on the row the pointer is, show the tint across the block too. A block
  with no fill shows them as they are under it.
- **A row that tints itself** (`.OnHover` on the row, a selected row's own background) does not
  reach the block: the block's own `.OnHover` fires only while the pointer is on the block. Use the
  list's highlights.
- Hit tests and assistive technology place the block where it is drawn, as for any sticky element.

**Keys and a finger across.** The wheel with Shift, a touchpad's sideways swipe and the bar move
wide rows across. Two opt-ins add the rest:

- `.SidewaysKeys(SidewaysKeys.ShiftArrows)` moves them a wheel notch (`ScrollSpeed`) a press with
  Shift+Left / Right, for rows that take the plain arrows (a tree folds and unfolds with them);
  `SidewaysKeys.Arrows` uses Left / Right alone. It works apart from `KeyboardScroll`. The key
  reaches the list from anything in it that holds the focus, the header included, after the row: a
  row that handles it keeps it. A press that moves nothing (the rows fit, or are at that end) goes
  on to whoever is around the list. In a D-pad window the plain arrows on a row move the focus.
- `.PansSideways()` lets a finger move them across. Off by default, so a list whose rows are a
  little too wide stays put across under a finger. On, a swipe moves the rows one way, down or
  across, whichever it starts along: a swipe down a table does not drift sideways
  ([GESTURES.md §3](design/GESTURES.md)). A list whose `OverflowX` is `Scroll` follows the finger
  both ways instead, as any two-way `ScrollView` does. A list in columns pans sideways without
  either: that is the only way it scrolls.

Rows only: a list in columns moves sideways with its own keys (`KeyboardScroll`).

The cursor's keys stay the app's: `IndexAfter(index, ListMove.Right)` says where a move lands for the
flow and size (in columns Left and Right move a column, a page is every whole column shown), and
`ItemRect(index)` where an item sits, for a reveal (`ScrollIndexIntoView` uses it) or a hit test.
Assistive technology gets each item's own bounds: its cell in columns, its row in rows, across the whole row
when rows are wider than the list. A list that pans a cell
beside fixed gutters (a diff's line numbers) still uses a `HorizontalPan` and a negative-margin
cell — see [LAYOUT.md — Nesting scroll views](LAYOUT.md#nesting-scroll-views). A pan step moves
the cells on screen and builds nothing, so keep the offset out of what the rows are made from.

**Revealing a row.** `ScrollRangeIntoView(top, height)` works from `OnAfterBuild`, before
layout, because the virtual list clamps against the rows it holds *now* rather than the
extent the last layout left behind; a request made in the same frame the list grew is
honoured, not clamped back to 0. `ScrollIndexIntoView(index)` does the same by the row's
index, from its own offset and height (with `RowHeights` too); call it after `Items` is set.
In columns it reveals the item's column by the least scroll sideways and ignores the alignment;
it counts the rows per column the new items make, so a reveal in the frame the columns start to
overflow (and the bar takes a row) still lands on the item's column. Asked before the list has a
size, the reveal is held until layout gives it one.

**Cursor.** A file manager walks a list with a cursor and selects, or marks, apart from it.
`CurrentIndex` is that cursor: the row a cursor is drawn on, and, while the list has the
keyboard, the item a screen reader's focus is on. The list never moves it; the app does, with
its own keys, on the mounted list:

```csharp
var list = VirtualListElement<Entry>.New()
    .Items(tab.Rows)
    .ItemHeight(RowHeight)
    .CurrentIndex(tab.Cursor)
    .RenderWithState((e, s) => FileRow(e, s.IsCurrent, s.IsSelected))
    .AccessibleItemLabel(FileLabel)
    .WithRef(_listRef);
list.IsFocusable = true;    // the list itself takes keyboard focus; key handlers above it still get keys by bubbling

// A key that only moves the cursor needs no rebuild: the list makes the two rows again and moves
// the reader's focus to the new row. Keep the app's own cursor too: the build's value wins on
// every rebuild.
tab.Cursor = next;
_listRef.Current!.CurrentIndex = next;
_listRef.Current!.ScrollIndexIntoView(next);
```

Rows show the cursor only with `.RenderWithState`; rows from the other templates show it when
the owner rebuilds them. A reader follows the cursor while the list holds keyboard focus, or
its focusable ancestor does and `.TakesAncestorFocus()` is set: the cursor is the list node's
current item, as the selection is when no cursor is set (`CurrentIndex` -1). Setting
`CurrentIndex` allocates nothing, and a move builds no accessibility tree: the window marks the
list's current item on the tree it last built and tells the reader, as for a selection move.
Composite rows (`RowsAreComposite`) have no item nodes: there the reader's focus is the cursor's
row itself (see **A row that is not one thing** below).

**Very long lists.** A list of a million items costs the rows on screen: give it an
`IReadOnlyList<T>` that makes each item when it is read, and mounting it allocates well under
a megabyte (`VirtualListMillionTests`). Its end is reachable and drawn where the list ends.
What does not survive the length is precision. Positions are `float`, which holds every whole
pixel only up to 2^24, about 16.7 million logical px: 700,000 rows of 24 px. Past that, at
1.0 the rows still tile exactly, but at a fractional scale they do not (at 1.25, rows of
24 px come out 28 and 32 device px tall instead of 30; at 1.5, 32 and 40 instead of 36), and
a 1 px line inside a row, such as a border, is not drawn at all, at any scale. A list whose
rows draw thin lines has to stay under that length.

**Accessibility.** The list is announced as a `List`; `AccessibleItemLabel` names each
row without realizing it, so a reader can walk 20,000 items that were never built.

**Items that are drawn, not built.** `IAccessibleItemSource` is not only for lists that
virtualize: a container that paints its own rows — the context menu does — implements it so
those rows reach assistive tech at all. `ItemBounds(i)` places them when they are not a
uniform height (a menu with separators in it), `ItemIsToggled(i)` says which of them is
the choice in force, and `ItemIsEnabled(i)` which of them are dimmed and do nothing (a reader
says so; the default is enabled). The items are list items, or menu items when the container's role is
`Menu`: a context menu and a menu bar's menu are read as a menu, a dropdown's open list as a
list.

**A ref points at the element you just built.** `WithRef` sets `Current` immediately, and
reconciliation repoints it at the live element afterwards — so inside one `Build()`, a ref
registered earlier in that same build refers to an element whose layout has not run, and
reading `.Layout` from it gives zeros. Read a ref's geometry **before** building the new
tree (the top of `Build()`), where it still points at the frame that was laid out. The video
scrubber's preview learned this the hard way: it was positioned in the corner every time,
because the track it measured was the track it had just created.

**Part of an image.** `ImageElement.SourceRect` draws one rectangle of the source — in the
image's own pixels — over the whole element, which is how a frame is taken from a sprite
sheet. It is also the element's intrinsic size, so a sheet of twenty frames measures as one
frame. `IRenderContext.DrawImage(source, dest, sourceRect)` is the draw underneath; a
context with no pixels to cut from falls back to drawing the whole image. The headless
recorder records the rectangle (`source=` in the log) and passes it on; until 2026-10-04 it
took that fallback, so a recorded session drew the whole sheet squashed into the frame's box.

**A slider cut into pieces.** `SliderElement.Segments` takes values inside the range where
the track is split, with `SegmentGap` between the pieces — a video scrubber divided by its
chapter marks, so a chapter is something you can see and aim at. Marks outside the range and
duplicates are ignored, and no marks is the single continuous track it has always been.
`ShowHoverFill` paints the track up to the pointer in `SliderTheme.HoverFillColor` (the fill
colour at just under half opacity by default), which is how a scrubber says "release here and
this is where you land". It is off by default: on an ordinary slider a second fill reads as a
second value.

**Pointing at a slider.** `SliderElement.OnHoverValue` reports the value under the pointer
as it crosses the track, and null when it leaves — including while dragging, since the thumb
is under the pointer either way. Hovering never changes the value; that still takes a press,
a drag or a key. The video scrubber's preview is what this exists for. `OnHoverValue`, and
`OnValueChanged` during a drag, follow the pointer once per frame that may be drawn, at its
latest position; the release applies the last value at once (see "A drag rebuilds once per
frame" in REACTIVITY.md).

**Marking the current choice.** Set `ContextMenuItem.IsChecked` rather than writing a mark
into `Label`. `true` draws the theme's `CheckGlyph` in the icon column, `false` reserves the
column while the item is off (so turning it on shifts nothing), and `null` — the default —
means the item is not a choice. A label that begins `"• "` is read out as punctuation, and
the spaces its unchecked siblings need in order to line up are read out with them; a checked
state is announced as a state and exposed through UIA's Toggle pattern and AT-SPI's `checked`.

**The shortcut at an item's right.** `ContextMenuItem.Chord` takes the shortcut itself
(`Chord = new(KeyCode.S, KeyModifiers.Ctrl)`) and shows it in the app's language. `ShortcutHint` is
text of your own and wins over it. Both are only shown, and read out after the label: the app's key
handler does the work, best from the same `KeyChord` ([Shortcuts](FOCUS.md#shortcuts-keychord-and-shortcutmap)).

**Menus from the keyboard.** The Menu key and Shift+F10 open the focused element's context menu
(its own, or its nearest ancestor's) when no handler took the key, under
`Element.ContextMenuAnchor` — the element's box, a list's keyboard row, or a text field's caret — with the first item
highlighted. In a focused list the keyboard row comes first: the row of `CurrentIndex`, else of
`SelectedIndex`, scrolled in when it is off screen, opens the menu a right-click on it opens (the
row's own, never one of an element inside it), and the list scrolls back when nothing opens (see
FOCUS.md, "Menus take keys, not focus"). `Window.ContextMenuKeys` sets the keys (empty turns this off), and
`Window.OpenContextMenu(element)` opens a menu the same way from a command of the app's own.
`ContextMenuItem.UseMnemonic` makes an `&` in `Label` mark its mnemonic (`"&Rename…"`, `&&` for an
ampersand), underlined once the menu is used from the keyboard; it is opt-in because a label that
comes from data (a file name) means its ampersands. An open menu takes its keys without taking the
focus:

| Key | Does |
|---|---|
| ↑ ↓ | Previous, next enabled item, round the ends |
| Home / End | First / last enabled item |
| PageUp / PageDown | A page up or down, one row less than the menu shows, in a menu taller than the window; else as Home / End |
| → | Opens the highlighted item's submenu on its first item; on a leaf, hands → to the owner (a menu bar's next menu) |
| ← | Closes the innermost submenu; in the root menu hands ← to the owner |
| Esc | Closes the innermost submenu, else the menu |
| Enter, keypad Enter | Runs the highlighted item; a submenu opens on its first item |
| Space | Part of the type-ahead text while typing ahead; otherwise as Enter |
| A character, without Ctrl or Super | Mnemonic, else type-ahead. Always the menu's, matched or not |
| Alt with a character | The mnemonic only; when no item has it, the key goes on (a menu bar's Alt+letter) |
| Backspace | Takes the last character off the type-ahead text |
| Tab, Shift+Tab, Menu, Shift+F10 | Taken; nothing happens |
| Anything else (function keys; Ctrl and Super chords of other keys) | Goes on to the focused element |

A character with no type-ahead going on is a mnemonic first: one item with it runs, several take
the highlight in turn, none starts type-ahead. Type-ahead highlights the first item whose label
starts with the text typed, and runs nothing; a run of one character walks the items starting with
it, and a pause of a second starts a new run. Menus, dropdown lists and popovers close when the
window loses the foreground.

**A menu taller than the window** — a context menu, a menu bar's menu, a dropdown's open list —
is as tall as the window and scrolls: by the wheel, a finger, and the bar inside its right edge,
and to each item a key moves to. A dropdown's list is cut to the room above or below its control,
whichever is more, so the control stays in sight, and opens scrolled to the choice. The dropdown
takes PageUp, PageDown, type-ahead and Backspace as a menu does. A menu that fits is laid out and
drawn as before, to the pixel. They ran past the window's edge, the rows out there reached only
by the keyboard and never seen.

**A row that is not one thing.** Drive a wrap grid through the list — one item per *row*
of cards — and that model inverts: the list would publish one node per row, named after
all the cards in it, and every card's own name, role and automation id would vanish from
the tree. `RowsAreComposite = true` says the rows carry real controls, so the builder
walks the realized rows instead of synthesizing item nodes. The trade is that off-screen
rows are not in the tree; they enter it as they realize, the way a scroll view's content
does. With a reader listening the tree asks the list for its rows before they are drawn, so
a mount's rows are in that frame's tree, and a change's or a scroll's reach the reader with the
layout refresh: in that frame, or within 100 ms of the last one. Nothing is needed from the
app, and with no reader only drawing realizes a row. Aperture's poster grid is the case this
exists for.

The cursor still reaches a reader. While the list holds the keyboard focus (or its focusable
ancestor does, with `.TakesAncestorFocus()`), the reader's focus is the row the cursor is on
(`CurrentIndex`, else `SelectedIndex`): one focus event a move, on the row's own node. A move
builds no tree; the window marks the row on the list's node where the tree already has it. A row
the move scrolls into view has no node yet, so the reader stays where it was until the layout
refresh brings the row in, up to 100 ms later, and the event goes out then. A row is read by its
own name, or, when it has none, by its texts one after the other (`file1.txt 1 KB`). When those
texts read badly, give the row an `AccessibleName`: Junction names its folder rows `src, 3 files`,
not `src 3 +12 −3`. If the rows are built on every move, make the name once per item, not once
per build. A row with no node of its own (a box with no role) leaves the reader's focus on the
list. The place in the set a bridge reports is the row's item among all the list's items, on screen
or not ("41 of 64"), or among its section's when the list has sticky rows ("Rows held at the top"
below). Aperture's cards are still read as cards:
its rows are plain boxes, so the reader's focus stays where its own roving focus puts it.

**A row that holds the focus.** A list of items can still have a control in a row: a comment being
written among a diff's lines, a name being edited in place. Nothing needs setting. The row that
holds the keyboard focus is read through its elements, under its item's node, for as long as it
holds it, and every other row stays its item, so a reader keeps the whole list and gets the controls
of the row it is in. Tab and a click reach it as they reach any control. Reach for
`RowsAreComposite` when the rows *are* controls, not when one of them holds some: it turns each row
into its elements for every row on screen, and takes the rows off screen out of the tree. Junction's
review measured both. Rows that have to be read without the focus in them need `RowsAreComposite`,
or an item label that says what they hold.

---

## 16. TextAreaElement

A multi-line text editor, for prose that wraps and for [code](#editing-code). Not a `BoxElement`: it draws its own box from
`Theme.TextInput`, exactly as `TextInputElement` does (see "The theme owns the box"
above — there is no `DrawsChrome` here, so a bordered area is a text area inside a
bordered `Box`).

**Builder:**

```csharp
TextArea.New()                     // empty
TextArea.New("initial text")       // pre-filled; caret at the end
    .PlaceholderText("Notes…")
    .OnTextChanged(t => _notes = t)
    .ReadOnly()                    // selectable and scrollable, not editable
    .Spans(highlightSpans)         // IReadOnlyList<TextSpan>, colour and decoration per range
    .Highlights(findMatches)       // IReadOnlyList<TextHighlight>, a background per range
    .GrowsWithContent();           // as tall as its wrapped text; the page scrolls, not the area

TextArea.New(script)               // for code: see "Editing code"
    .FontFamily(FontFamilies.Monospace)
    .TabIndents().KeepsIndent()    // Tab and Shift+Tab indent, and Enter keeps the indent
    .WordWrap(false)               // a long line is one row, and scrolls sideways
    .LineNumbers();                // .LineNumbers(first: 120) for a part of a file
```

`.MaxLength(...)`, `.SpellCheck(...)` and `.Style(...)` are a text input's. Everything else is a property.

**Growing with its text.** By default an area is the size layout gives it and scrolls its
rows inside that — an editor pane. `GrowsWithContent` makes it measure as its wrapped rows
(one at least) at the width it is offered, so a field in a flowing document — a report
section, a notes box — pushes what follows down as lines are typed, and the scroll view
around the page does the scrolling. An explicit height or a flex grow still wins.

| Property | Type | Notes |
|---|---|---|
| `Text` | `string` | setting it collapses the selection to a caret, and a different value forgets the undo history |
| `CursorPosition` | `int` | UTF-16 offset |
| `SelectionStart`, `SelectionEnd`, `HasSelection`, `SelectedText` | read-only | document-order; `Select(anchor, caret)` sets a range from code |
| `CanUndo`, `CanRedo` | read-only | false while `ReadOnly` |
| `ReadOnly` | `bool` | as [a text input's](#3-textinputelement), without a caret |
| `MaxLength` | `int?` | as a text input's; a line break counts as one |
| `SpellCheck`, `SpellCheckWords` | `bool`, `IReadOnlySet<string>?` | as [a text input's](#3-textinputelement); only the lines on screen are checked |
| `TabIndents`, `Indent`, `KeepsIndent` | `bool`, `string?`, `bool` | Tab and Enter for text whose indents mean something; see **Editing code** |
| `WordWrap` | `bool` | true by default; see **Lines that do not wrap** |
| `LineNumbers`, `FirstLineNumber`, `LineNumberColor` | `bool`, `int`, `Color` | see **Line numbers** |
| `Spans` | `IReadOnlyList<TextSpan>?` | syntax colouring. Sorted by start, may overlap (a tint over a token). Indexed when first drawn and kept by reference: hand a new list to change them, and the same list each build when they have not changed |
| `Highlights` | `IReadOnlyList<TextHighlight>?` | backgrounds over the spans, such as find matches (`TextHighlight(Start, Length, Background)`); see **Find matches are highlights** below. Sorted by start, may overlap; kept by reference as the spans are |
| `ScrollOffsetY`, `ScrollOffsetX`, `ScrollSpeed`, `Scrollbar*` | | `ScrollOffsetX` is 0 while the area wraps. Both bars look as `Scrollbar*` says |
| `TextChanged` | `Action<string>?` | |

Undo and redo work as in `TextInputElement` — Ctrl+Z, Ctrl+Y / Ctrl+Shift+Z, `Undo()`,
`Redo()`, the right-click menu — and a line break typed with Enter counts as typing, so a new
line's first word starts a step of its own. A read-only area ignores both keys and has no Undo
in its menu.

**Wrapping.** Every hard line wraps at the width the text has, unless `WordWrap` is false. The
wrapped rows are cached against the text, the width and the font
they wrapped with, so a resize or another font size re-wraps with nothing for you to do,
and a rebuild that hands the area the text it already shows wraps nothing. While it wraps there
is never anything to the right to scroll to: `ScrollBy` ignores `dx`, and autoscroll is vertical.

### Editing code

`TabIndents` and `KeepsIndent` are for text whose indents mean something: code, JSON, a script, a
Markdown source. Both are off by default, and each works without the other.

| Key | With `TabIndents` |
|---|---|
| Tab | with a caret, or a part of a line selected: spaces to the next step from the line's start, or a tab. With more than one line selected, or all of a line's text: a step put in at the start of each of them, which stay selected |
| Shift+Tab | a step taken out of the caret's line, or of each line the selection touches. With none left to take it does nothing |
| Backspace | with only spaces before the caret on its line: back to the step before |

With `KeepsIndent`, Enter starts the new line with the indent of the line it was pressed on. Spaces after the caret go,
so that what moves down starts at the indent, and a line that had nothing but its indent is left empty.

**What a step is.** `Indent` is one tab or some spaces: `.TabIndents("\t")`, `.TabIndents("  ")`. Left null, it is what the text
itself is indented with, read at each Tab: a tab if more of its lines start with one than with spaces, or else the step its lines are
most often indented by, or else four spaces. Where the area shows a part of something, ask the whole of it, as Junction
does for a conflict: `.TabIndents(TextIndent.Of(wholeFile))`.

**The keyboard can still leave the area**, in two ways:

- **Escape, then Tab or Shift+Tab**, moves the focus. Escape is not used up: a dialog round the area still closes at it.
- **Ctrl+M** gives Tab back to the window until the focus has left, or until it is pressed again. This is the way out where Escape
  closes what the area is in. It is in the area's context menu as "Tab moves the focus", with a check mark, and a screen reader says
  "Tab indents. Ctrl+M, then Tab, leaves the field" after the field's own description.

A read-only area leaves Tab to the window whatever these say.

Brackets and quotes are not closed for the user, and Home goes to the line's start, not to its first character.

### Lines that do not wrap

With `.WordWrap(false)` a hard line is one row, however long. The area scrolls sideways by a bar along its bottom, Shift and the
wheel, a touchpad, a finger, the middle button, and with the caret. The last row scrolls clear of the bar. An area that also
`GrowsWithContent` has the bar's height from the start, so a line typed past the edge moves nothing below. In a read-only
area ← and → scroll. With a finger, a sideways drag scrolls where a line goes on past the edge, and moves the caret in an area whose lines all fit.

**Give it a monospace face.** There a line longer than 2,048 characters of printable ASCII is placed by its count, and only what shows of it
is drawn: a key typed in a line of 200,000 takes under a millisecond. In another face, or with other characters on the line, all of the
line is laid out again for each key in it: 3 to 6 ms for 20,000 characters, and 25 to 50 ms for 200,000. Lines of
ordinary length cost the same in any face.

### Line numbers

`.LineNumbers()` puts each line's number left of it, in the area's own font. A line that wraps has one number, at its first row. The
column has room for two digits at least, and is wider from line 100. The text has what is left of the width.

- **A click on a number selects its line**, with its line break. A drag from it goes on by whole lines, and Shift+click
  selects from where the selection starts. Tab then indents them.
- **The colour** is `LineNumberColor`: `TextInputStyle.LineNumber`, `TextInputTheme.LineNumberColor`, or else the placeholder's. The
  caret's line has its number in the text's colour while the area has the focus.
- **They are not text.** They are not copied, found or counted in an offset, and a screen reader does not read them.
- **`FirstLineNumber`** is for a part of something longer. Leave the numbers out where they would not be the ones the user
  knows: Junction's conflict editor has none, as the lines its text becomes depend on the conflicts above it.

### Long documents, positions and highlights

**Long documents open faster in a monospace face.** To wrap, the area needs to know which
lines fit, and it measures each line it has no width for — every line, when a document
opens. In a face the renderer proves monospace for printable ASCII (`FontFamilies.Monospace`
on every platform, and any face whose 95 printable ASCII characters all advance alike, kern
no pair and join none), a line of those characters that fits with a character to spare is
taken as fitting without being measured. A 19,000-line JSON response opens in a tenth of the
time, with 86 % fewer bytes, and keeps 4 MB less afterwards. Give logs, JSON, source code and
other machine text a monospace face; letter spacing, a tab or any character outside printable
ASCII on a line measures that line as before, and the rows are the same either way.

**Revealing a position.** Two calls:

```csharp
area.ScrollLineIntoView(line);      // a logical line index
area.ScrollOffsetIntoView(offset);  // a character offset — prefer this
```

Both scroll only if the target is off screen, and both resolve through the wrap cache to
the true visual row. In an area that does not wrap, the offset form scrolls sideways to it too. Prefer the offset form for anything that already holds an offset
(a search hit, a selection): when the whole body is one logical line — minified JSON, a
long log line — every hit is on line 0 and the line form has nothing to say.

**Find matches are highlights.** `Highlights` is a layer of backgrounds over `Spans`, in the
same whole-text offsets: `TextHighlight(Start, Length, Background)`. Hand the area your syntax
spans once and keep handing it the same list; hand a find step's matches to `Highlights`:

```csharp
area.Spans = syntaxSpans;                       // the same list on every build
area.Highlights = search.HasHits ? tints : null; // a new list when the matches or the current one move
```

A highlight is only a background: it never changes the colour of the text under it, its
shaping or its wrapping, so another list draws the area again and lays nothing out, and the
same list again costs nothing. The area draws each row's highlights with its spans, after the
selection's fill and under the text, in start order with the spans' own backgrounds (a span
first where both start together). Readers are not told about them; they are not text
attributes.

Until round 6 of plan 17, Meridian and Junction merged their find tints into a copy of every
syntax span and sorted it, on every find key and every Enter: 1.5 MB a key over a 2,000-line
JSON response, 14 MB over a 19,000-line one, 7 MB over a 6,000-line source file, with a gen-2
collection every four to six keys. With the layer: 132, 730 and 145 KB a key, Enter 65, 172
and 80 KB, no gen-2; a key takes 25–76 % less time, an Enter 43–89 %. Keep the list between builds
while the query, its options, the current match and the text stay the same, as
`TextSearch.Decorate`'s callers do for rows.

**Reconciliation** keeps the caret and selection when the incoming text is the same
string, so a rebuild mid-edit is safe; a rebuild that *replaces* the element (a changed
`Key`, a changed type, a swapped parent) loses them, which is the usual reason a field
"keeps only its first character".

---

## 17. Date and time pickers

Three elements in `HultUI.Core.Elements`, builders in `HultUI.Core.Builders`:

```csharp
MonthCalendar.New(selected: today)             // CalendarElement — the month grid
    .Selected(d => _date = d);

DatePicker.New(value: _date)                   // DatePickerElement — a field that opens the grid
    .Changed(d => _date = d);                  // Action<DateOnly?>; null when cleared

TimePicker.New(value: _time)                   // TimePickerElement — a segmented spinner
    .Changed(t => _time = t);                  // Action<TimeOnly?>
```

**The builder is `MonthCalendar`, not `Calendar`.** `System.Globalization.Calendar`
owns that name, and every file that formats a date imports that namespace, so a builder
called `Calendar` would be ambiguous in exactly the files that want one.

`Selected`, `Changed` and the fields' `ReadOnly()` are the only fluent members; the rest are properties on
the element. A read-only field opens no calendar and has no part to step or type in. **Setting `Value` (or `SelectedDate`) from code never raises the callback** —
callbacks are for the user's own gestures.

| Element | Properties |
|---|---|
| `CalendarElement` | `SelectedDate`, `DisplayMonth`, `FocusedDate`, `Today`, `MinDate`, `MaxDate`, `FirstDayOfWeek`, `Culture`, `MonthFormat` (`"MMMM yyyy"`); `ShiftMonths(n)`, `SelectDate(d)`, `DateAt(row, col)` |
| `DatePickerElement` | `Value`, `Format` (`"d"`), `Placeholder`, `Culture`, `MinDate`, `MaxDate`, `Today`, `FirstDayOfWeek`, `AllowClear`, `AllowTyping`; `IsOpen`, `Calendar`, `DisplayText`, `OpenPopup()`, `ClosePopup()`; with typing `ActiveSegment`, `Step(±1)`, `MoveSegment(±1)`, `FocusSegment(s)`, `TypeDigit(n)` |
| `TimePickerElement` | `Value`, `ShowSeconds`, `Use12Hour`, `MinuteStep`, `Culture`, `AllowClear`; `ActiveSegment`, `Step(±1)`, `MoveSegment(±1)`, `FocusSegment(s)`, `TypeDigit(n)`, `Clear()` |

Both fields draw the closed face from `Theme.Dropdown`, and both take a per-field
`DropdownStyle` through `.Style(...)` — the same one a dropdown or a number field takes,
see [NumericUpDownElement](#12-numericupdownelement) — for a picker that should not share
the form's shape.

Design calls that are settled:

- **The calendar draws itself** rather than composing 42 child boxes: a hover highlight
  would otherwise cost 42 allocations, and flex is the wrong tool for equal cells.
- **Six rows, always.** Sizing to the month makes the popup change height as you page,
  so the day under the pointer becomes a different day.
- **The time picker is a segmented spinner, not a dropdown of times.** A list is either
  1,440 rows or cannot express 14:37.
- **On a phone the time field asks for the digits keyboard** (`TextInputKind.Number`, as a
  number field does): a tap brings it up, its digits type as a hardware keyboard's do, and its
  Backspace clears. A finger has no Up, Down, A or P, so a tap on the AM/PM segment the field
  is on already swings it; a mouse click only puts the keyboard there, as before.
  docs/design/SOFT-KEYBOARD.md §12.
- **A date can be typed the same way, if asked for.** With `AllowTyping` the date field's
  year, month and day are segments in the order its format puts them (the culture's short
  date by default): a press on one puts the keyboard there, digits type and move on, Up and
  Down step it, and the calendar opens from the chevron, Alt+Down or F4. Off by default,
  where any press opens the calendar; a format with a month or day by name is never typed.
- **The open calendar follows its field**, as a dropdown's open list follows its control: it is
  an anchored overlay (§24), placed under the field every frame, so a resize of the window or a
  scroll of the page under it keeps it there. It opens where it always did, under the field and
  moved in from the window's edges, and closes if a rebuild takes the field away. A press on the
  field only closes it, except on a typed date's part, which it closes and then picks.
- **The time picker keeps its value to the second whatever it shows**, and drops the
  seconds only as `Value` is read: `New(14:30:15)` then `ShowSeconds = true` shows
  14:30:15, in whichever order a build sets them.
- **`Today` and `Culture` can be pinned.** Left alone they are the clock's day and the current
  culture. Pinned, a rendered picker can be compared with a baseline that does not expire and does
  not depend on the developer's country.
- **The culture decides the time field's form**: 12 or 24 hours, "." or ":" between them, and AM/PM
  before the hour in Korean. `Use12Hour` set by the app wins. Typing starts at the hour wherever
  AM/PM is.
- **`FirstDayOfWeek` is that of the control's `Culture`** unless the app sets it.

**Themes.** `Theme.Calendar` (`CalendarTheme`) themes the month grid only. Both fields
borrow **`Theme.Dropdown`** for their box, so a form does not grow three differently
shaped controls; `Theme.TimeField` (`TimeFieldTheme`) adds only what a segmented field
needs (active segment, separators, horizontal padding).

**A field whose width follows its value must `MarkLayoutDirty`.** `DatePickerElement`
measures a *sample* date so a numeric format never resizes, but a long format
("Monday, 15 September") has no widest case, so the live value is measured too and a
repaint alone would clip it. Its `Value` setter marks layout for that reason; the time
picker's digits are fixed-width, so its `Value` only repaints. Copy the distinction in
any custom field whose text changes its width.

---

## 18. ButtonElement

A push button. Extends `BoxElement`; focusable, activates on Enter or Space, sets the
pointer cursor, and is a `Button` to assistive technology before anything subscribes to
its click. Its whole look comes from the theme and is re-imposed on every style pass —
**style the theme or give the element a `Style`, not its box**. Focus shows through the
window's focus visual, which the theme keeps to keyboard focus by
default, so a click leaves no ring behind.

**Builder:**

```csharp
Button.New("Save")                                   // Primary
Button.New("Cancel", ButtonVariant.Secondary)
Button.New("Delete", ButtonVariant.Danger)
Button.New("More…", ButtonVariant.Ghost)
    .OnClick(_ => ...)
    .Variant(ButtonVariant.Secondary)                // fluent form
Button.New(ButtonVariant.Ghost)                      // empty: add a glyph and a label
    .Children(Icon(...), Text.New("Fetch"))
Button.New("Start").Enabled(false).Tooltip("Nothing older to squash into")
```

**Variant is meaning, style is shape.** The variant picks the colours from the palette;
a `ButtonStyle` names whatever it wants different — colours or geometry — and leaves the
rest to the layers beneath it. Each knob resolves in this order: the element's own
`.Style(...)`, the theme's style for its variant (`ButtonTheme.Secondary`, …), the
shared values on `ButtonTheme`, then the palette. A reusable look is therefore a style
declared once and applied per element:

```csharp
// once, in the app's UI helpers
static readonly ButtonStyle IconButton = new()
{
    Size = 28f, Padding = new Thickness(0), Circular = true,
};

// at every use site: secondary colours, round geometry, nothing restated
Button.New(ButtonVariant.Secondary).Style(Ui.IconButton).Children(Icon(Icons.Plus))
```

Hand the same style instance each build (a static), not a fresh one: `Style` compares by
reference, and a new object every rebuild is a style pass every rebuild.

A `ButtonStyle` carries nullable `Background`, `HoverBackground`, `PressedBackground`,
`Border`, `HoverBorder`, `Text`, `Padding`, `CornerRadius`, `BorderWidth`, `FontSize`,
`FontWeight`, `Size` (a fixed square), `MinWidth`, `MinHeight` and `Circular`. A size the
style does not name is left to the app — `.Width(Dimension.Percent(100))` on a button
survives the style pass — while padding, radius, font and border width are always the
theme's. `Circular` with a `Size` sets the radius up front, so the focus ring follows it;
without one, the radius is taken from the laid-out box at paint time.

**Hover and pressed are interaction styles**, the same mechanism as `.OnHover` and
`.OnPressed`, so `.Transition(TransitionProperty.Background, 90f)` on a button fades them
and an app's own `.OnHover` layers over them rather than fighting them. A theme change
mid-hover keeps the button lit, in the new colours.

**Disabled** (`.Enabled(false)`) as any element is ([Enabled](#enabled)), at `ButtonTheme.DisabledOpacity`. It
stays under the pointer, so a tooltip can say why, and a reader says the tooltip after it.

**Tooltips** (any element, `.Tooltip("Sends the commits")`): shown below the element after
`TooltipTheme.ShowDelay` (0.5 s), or above it where the window has no room below. The rules are WCAG
1.4.13's:

- **The pointer or the keyboard opens it.** Resting on the element does, and so does a key that moves
  the focus to it or into it. A focus the app moves (`Focus()`) or a click does not.
- **It stays** while the pointer or that focus does, and while the pointer is on the tooltip itself,
  which it can reach across the gap. Clicks go through it to what is underneath.
- **Escape closes it**, and only it: a dialog or a menu takes the next Escape.
- **A popup closes it.** A menu, a dropdown's list, a popover or a dialog that opens closes the tooltip
  that is open or about to open. While it shows, the element it was opened from has no tooltip, and while
  a menu shows nothing has. So the first Escape is the popup's. A chart's own tooltip does the same.
- **A screen reader says it** as the element's description, unless `AccessibleDescription` is set or it
  only repeats the name. An element with no name at all is named by it.

A control that draws what it explains shows its own with `IOverlayHost.ShowTooltip`, as the charts do;
Escape closes that too, and what it says is the control's to put in its accessible name or description.

**Mnemonics** (`UseMnemonic`): `&` in `Label` marks the letter, `&&` is an ampersand. The label
child shows `DisplayLabel` ("&Apply" shows "Apply"), which is also the accessible name, and
`Mnemonic` is the letter, lower case ('a'); `Label` keeps the `&`. The letter is underlined only
while Alt is held, as a menu bar's titles are (`AltGr`, which types, shows nothing), and not
after a click or after the window loses the foreground with Alt down. A label child given spans
of its own (styled runs) keeps them and shows no underline. Choosing the control with Alt and
the letter is the app's: a dialog matches the key against `Mnemonic`, as an app routes its
`MenuBar`. A label that comes from data leaves it off, so its ampersands stay ampersands. A button
whose first child is not a text (a glyph) has no label to mark.

| Variant | Fill | Border | Label | For |
|---|---|---|---|---|
| `Primary` | `Primary` | none | `PrimaryText` | the one action a view is for |
| `Secondary` | none | `ControlBorder` | `TextColor` | every other button in a row of them |
| `Danger` | `Danger` | none | `DangerText` | deletes and discards |
| `Ghost` | none | none | `LinkColor` | toolbar and inline actions |

Under the pointer a filled variant darkens (`HoverDarken`, `PressedDarken`), or lightens by as much
where its text is dark and a darker fill would take the contrast away; an unfilled
one takes a wash of its own label colour (`HoverTint`, `PressedTint`), which reads as
"the same button, lit" on any ground. Where the label would not read on that wash, in a palette with
little contrast, the wash is a darker colour (lighter on a light theme).

**`ButtonTheme`** carries what every variant shares — `CornerRadius`, `Padding`,
`FontSize`, `FontWeight`, **`BorderWidth`**, `DisabledOpacity` — and one `ButtonStyle`
per variant (`Primary`, `Secondary`, `Danger`, `Ghost`). Null on a variant's style means
"what the theme and palette say", so a one-knob override keeps the rest, and a variant
can be reshaped as well as recoloured:

```csharp
app.Theme = Theme.Dark.With(new ButtonTheme
{
    BorderWidth = new Thickness(1.5f),
    Secondary = new ButtonStyle { Border = brand, Text = brand },
    Ghost = new ButtonStyle { Padding = new Thickness(3, 4, 3, 4) },   // tighter inline actions
});
```

**The border width is shared by every variant, and a variant with no visible border
carries it transparent.** Layout reads the width regardless of colour and a fully
transparent border is not drawn, so a button that changes variant — a tab going
active, a toggle going primary — never moves its neighbours. The same idea as
[Outline](LAYOUT.md#12-outline-not-a-conditional-border), applied inside one control.

`Label` reads and writes the text child. `ResolvedBackground`, `ResolvedBorder`,
`ResolvedText` and the hover/pressed pair expose what the theme resolved to, for tests.

The framework's own `Dialog.Confirm` and `Dialog.Alert` build their actions from this
element — cancel is `Secondary`, the confirming action `Primary`, and a destructive one
`Danger` — so a themed app's dialogs match its buttons without any work. Buttons you give no text say
"Cancel" and "OK" in the app's [language](LOCALIZATION.md).

---

## 19. FindBar and FindBarElement

Find in the text on screen: a field over a `TextSearch`, its match count, the match-case and
regular-expression chips, and previous / next / close — plus the keys and the after-build work
that make them behave. App state, like `ToastHost`: one per searchable view.

```csharp
// Once, in the component:
_find = new FindBar(MarkDirty)
{
    Placeholder = "Find in file…",
    Body = () => _bodyRef.Current,          // gets the keyboard back on close; a reveal waits for it
    Reveal = RevealCurrentMatch,            // scroll _find.Search.Current into view
    Selection = SelectionInBody,            // Ctrl+F searches for it, starting at it
    LetterKeys = true,                      // n / p walk the matches when no field has the keyboard
    Moved = MatchMoved,                     // a step: re-tint where the match left and reached
};
_find.Search.Bind(lines.Length, lanes: 1, (line, _) => lines[line]);   // when the text changes

// The view's key handler, before its own shortcuts:
if (_find.HandleKey(e)) { e.StopPropagation = true; return; }

// In Build():
if (_find.IsOpen) column.AddChild(_find.Build());

// In OnAfterBuild():
_find.Service();
```

| Member | Meaning |
|---|---|
| `Search` | the `TextSearch` — tint row views' lines with `Search.Decorate`, a `TextArea` body with its `Highlights`; rebind with `Search.Bind` |
| `IsOpen`, `Open()`, `Close()`, `Next()`, `Previous()` | what the keys and buttons do |
| `HandleKey(e)` | Ctrl+F, Escape, Enter / Shift+Enter, Alt+C, Alt+R, and `n` / `p` with `LetterKeys` |
| `Service()` | focus the field, give the body the keyboard back, reveal the current match, and put the count right when the build bound the search after it built the bar |
| `RevealCurrent()` | ask for a reveal at the next `Service` without rebuilding |
| `Moved` | runs instead of `onChanged` after a step that moved only the current match: the step builds nothing |
| `Body`, `Reveal`, `Selection`, `Opening` | the owner's hooks |
| `RevealAfterLayout` (true) | false when `Reveal` defers itself (`ScrollRangeIntoView`) and can land on the same frame |
| `Placeholder`, `FieldWidth` 280, `FieldHeight` 30, `Icon` | the field and the glyphs |

**One build a step.** `onChanged` runs once for each step — a key, a button, opening, closing —
however much of the search the step changed: the search the bar makes tells the owner through
the bar, which holds it for the step's own notice. Until round 5 of plan 17 a step let the search
call `onChanged` and then called it again, two builds for every Enter or F3 and three for Ctrl+F
over a selection, the first before the step had asked for its reveal (Vesper's reader, find Enter:
two builds a step → one). Don't make the bar's `TextSearch` call `MarkDirty` itself too.

**Bind in the build; the count follows.** An owner may build the bar first and bind the search
to the text in the same build, further down, where the body is made: Junction's diff, Meridian's
response body. The bar then holds the count of the text before, and the search's change on the
bind asks for a build from inside one, which is dropped (REACTIVITY.md, Lifecycle hooks). `Service`
sees that the search moved since the bar was built and writes the count, and its colour, into the
bar on screen, with no build. Until round 11 of plan 17 a new file in Junction, or a switch
between pretty and raw or between tabs in Meridian, showed the last text's "n of m" until
something else built.

**Keep the current match out of the rows' shape.** A body on item rows tints its matches with
`Search.Decorate`, the current one in a colour of its own. What every row shows — the query, its
options, the number of matches — belongs in the shape that makes every row again
(`InvalidateRows()`, see **Rows that show only their item**); the current match does not: only
two rows show that it moved. Tell the list the line it left and the line it reached, at the top
of the build, as `InvalidateRow` is told any highlight that moves:

```csharp
var s = _find.Search;
var hit = s.Index >= 0 && s.Index < s.Hits.Count ? (s.Index, s.Hits[s.Index].Line) : (-1, -1);
if (hit != _hitWas && _listRef.Current is { } list)
{
    list.InvalidateRow(_hitWas.Line);   // -1 does nothing
    list.InvalidateRow(hit.Line);
}
_hitWas = hit;
```

The index and the line, not the line alone: two matches on one line move the tint within it.
Vesper's reader had the index in its shape, so every Enter, F3 or `n` made every row on screen
again: on a 3,000-line file 35 rows and 330 KB an Enter, 2.5 rows and 69 KB now, with the bar's
own rebuild made view-only (an owner with kept parts gives the bar the rebuild that leaves them:
nothing a part shows moves with a find step, and a full one built Vesper's title bar and command
line again on every Enter). Headless, JIT; NativeAOT 326 → 68 KB (plan 17, round 6). Junction's
diff the same: 36 rows and 468 KB an Enter, 3 rows and 108 KB now.

**A step builds nothing.** With `Moved` set, a step that moves only the current match — Enter,
Shift+Enter, `n`, `p`, the arrows — runs `Moved` instead of `onChanged`. Of the bar it changes
the count alone, which the bar writes into the label on screen, as the reconciler would after a
build; then it runs `Service`, as the owner's `OnAfterBuild` would, and the match is revealed. The
owner's view is not built at all. `Moved` does on the body as it is what the owner's build does
when it sees the match move, and leaves the field that build compares where the rows show it:

```csharp
private void MatchMoved()
{
    var s = _find.Search;
    var hit = s.Index >= 0 && s.Index < s.Hits.Count ? (s.Index, s.Hits[s.Index].Line) : (-1, -1);
    if (hit != _hitWas && _listRef.Current is { } list)
    {
        list.InvalidateRow(_hitWas.Line);
        list.InvalidateRow(hit.Line);
    }
    _hitWas = hit;
}
// A TextArea body: area.Highlights = Tints(), the same list the next build hands it.
```

Without `Moved` a step builds the owner as any other change does; a switch, typing, opening and
closing always do, because they move every match or the bar itself. An Enter, headless app
walks, NativeAOT (JIT agrees within 2 KB): Junction's diff on a 3,000-line file 88 → 31.5 KB,
Meridian's 2,000-line response 60 → 12.6 KB, Vesper's reader on 3,000 lines 69 → 21 KB, with no
build; a typed character unchanged (plan 17, round 7). A `Part` of its own for the bar was
measured first and declined: its build alone is 16 KB a step (see DECISIONS.md).

**A TextArea body takes the matches as highlights.** One `TextArea` over a whole document
(Meridian's response, Junction's Files view) has one span list for the document, so the matches
go to its `Highlights`, in the document's offsets, and the spans stay the list they were:

```csharp
var tints = new TextHighlight[s.Hits.Count];
for (int i = 0; i < tints.Length; i++)
{
    var h = s.Hits[i];
    tints[i] = new TextHighlight(lineStarts[h.Line] + h.Start, h.Length, i == s.Index ? currentTint : hitTint);
}
area.Spans = syntax;          // untouched by the search
area.Highlights = tints;      // kept while query, options, Index and Hits.Count stay the same
```

Work the line starts out once per document, not per build. Merging the tints into the spans
instead copies and sorts every span of the document on every key (see **Find matches are
highlights** under TextAreaElement).

`new FindBar(search, onChanged)` puts a bar over a search something else owns — a terminal
searches its own scrollback. That search tells its owner through its own callback, which the bar
cannot hold back, so give it one that does not rebuild what `onChanged` rebuilds (the terminal's
repaints and raises an event). The bar handles its own keys while its field has the keyboard, so
an owner with nothing else to route can skip `HandleKey`; routing it as well is harmless.
Ctrl+F on an open bar puts the keyboard back in the field with the query selected whole. Keys
match the letter on the key (`LayoutKey`), as the text fields' shortcuts do.

**Reveal timing.** `OnAfterBuild` runs before layout, so by default the reveal goes through the
window's post-frame callback, once the body is in the tree — a ref keeps pointing at an
unmounted body, and a reveal spent on that is lost.

**Looks** come from `Theme.FindBar` (`FindBarTheme`): fill, divider, padding, gap, the field's
`TextInputStyle` and face, the count's face, size and colours (an error, or "no matches", in
`StatusErrorColor`), the chips' `ButtonStyle` off and on, and the buttons' `ButtonStyle`. Null
colours come from the palette. `Icon` draws the magnifier and the three button glyphs from the
app's icon set; unset, or null for a glyph, the buttons show ↑ ↓ × and there is no magnifier.
In a window too narrow for one row, with the field at its least, the buttons go on a row under the field.
`FindBarElement` is the row: it applies the theme to its parts each style pass, finding them by
their automation ids — `find-input`, `find-status`, `find-case`, `find-regex`, `find-prev`,
`find-next`, `find-close` — which tests can use too.

**The count** (`FindBar.Status`): "3 of 41"; "20,000+" when the scan stopped at
`TextSearch.MaxHits`; the pattern's error when it does not compile or ran too long; "no matches".

**Accessibility:** the count is announced where the user is: once typing in the field pauses for half
a second, and at once for a step to the next or previous match. "no matches" and a pattern's error are
announced the same way. This comes from `Service()`, so an owner that skips it says nothing.

---

## 20. CommandPalette

A query field over everything the app can do, narrowed as the person types and run with Enter
or a click — a modal dialog near the top of the window. It replaced three apps' own palettes.

```csharp
_palette = new CommandPalette(Commands)
{
    ToggleKeys = shortcuts["palette"].Keys,      // the key that opened it closes it
    GroupStyle = PaletteGroupStyle.Trailing,     // a kind tag after the title (Leading: a column)
    SearchIcon = () => Icon(Icons.MagnifyingGlass),
    Footer = "Repositories · Branches · Actions",
};
if (shortcuts.Matches("palette", e)) _palette.Toggle(window);

IEnumerable<PaletteCommand> Commands() =>
[
    new("Push", DoPush) { Keys = shortcuts.Keys("push") },
    new("Checkout tidy", () => Checkout("tidy")) { Group = "Branch", Detail = "feature/cleanup" },
];
```

| `PaletteCommand` | |
|---|---|
| `Title`, `Run` | the row and what choosing it does — the palette closes first |
| `Group` | kind or category: a tag, a column, or nothing (`GroupStyle`); searched |
| `Detail` | a second line — a path, a count, where it leads; searched |
| `Keys` | the key chip; read it from the app's `ShortcutMap` so it cannot go stale |
| `Icon`, `Keywords` | a leading element (built per row), and words it is found by but does not show |

- **The list is taken when it opens**, so a provider can count things or ask a repository; it
  is not called per keystroke.
- **Matching** is `FuzzyMatch.Score` (subsequence, "gtr" finds "Go to Runner") on the title,
  then on the group, detail and keywords, ranked after every title match. Ties go to the shorter
  title, then list order. `CommandPalette.Filter` is the same ranking, for tests.
- **Keys:** ↑ ↓ and Page Up/Down move, Enter runs, Esc or a click outside closes, and so does
  any of `ToggleKeys` — the dialog is modal, so the app's handler never sees them. The chosen row
  is kept in view. `MaxRows` (100) rows show; the rest are counted.
- **State:** `IsOpen`, `Query` (settable), `Matches`, `SelectedIndex`, `Move`, `Run`, `Close`,
  and `Closed`, raised however it closes — at once, not a frame later.
- **Accessibility:** one dialog named `AccessibleName` ("Command palette"); rows are buttons
  named "Title (Group)", and the chosen one is selected. Automation ids: `palette`,
  `palette-card`, `palette-input`, `palette-row-N`, `palette-no-match`.
- **The list is virtual:** only the rows on screen are elements, so a keystroke over a long list
  costs what a short one does. The others are not in the accessibility tree and have no
  `palette-row-N` until they are scrolled to, and the same goes for the "n more" line under them.
  A test that reaches for row 40 moves the choice to it first. `Icon` is built for rows as they
  come on screen, not for every match.

**Looks** come from `Theme.CommandPalette` (`CommandPaletteTheme`): width, maximum height, offset
from the top, scrim, card, rules, row heights (one line and two), colours of the chosen and
hovered rows, the title, detail and group. The chosen row has a ring as well as its fill
(`SelectedBorder`, null for the theme's `FocusRing`, and `SelectedBorderWidth`). The card fits a
short list and scrolls a long one.
It shows through `Dialog.Show` with `DialogOptions.TopOffset`, which any dialog can use to sit
under the top edge rather than in the middle.

## 21. Kbd and KbdElement

`Kbd.New("Ctrl+P")` is a key chip — the keys in a small outlined box — for anywhere a key is
named. Its look is `Theme.Kbd` (`KbdTheme`): fill (transparent for an outline only), outline,
text colour and face, size, padding and radius; null colours come from the palette. For a
`KeyChord`, give its `ToDisplayString()`, which names the keys in the app's language.

## 22. MenuBar

A row of menus across the top of a window — File, Edit, View — whose dropdowns are context
menus (`ContextMenuItem`: separators, disabled and danger items, check marks, icons, shortcut
hints, submenus at any depth: → opens one, ← closes it, and a flyout with no room on the right
opens on its parent's left).

```csharp
_menus = new MenuBar(
[
    new("&File", [new() { Label = "Open…", ShortcutHint = keys.Keys("open"), Action = Open }]),
    new("&View", () => [new() { Label = "Word wrap", IsChecked = _wrap, Action = ToggleWrap }]),
]);
titleBar.AddChild(_menus.Mount());
// On the element given to SetRoot, where keys land when nothing has the focus:
host.On<KeyDownEvent>(e => { if (_menus.HandleKey(e)) e.StopPropagation = true; });
host.On<KeyUpEvent>(e => _menus.HandleKeyUp(e));
```

- **Titles:** `&` marks the Alt letter (`&&` is an ampersand). Items given as a function are
  asked for on every open, so checks and disabled states follow the app.
- **Pointer:** a press opens a menu, another closes it; while one is open, moving to another
  title opens that one. Labels are not hit-testable, so a bar inside a `WindowDrag()` title bar
  opens rather than dragging the window.
- **Keyboard (the Windows model):** F10, or Alt pressed and let go alone, gives the bar the keys:
  ← → between titles, ↓ ↑ Enter Space open, a title's letter opens it, Esc / F10 / Alt leave.
  Alt+letter opens a menu from anywhere. In an open menu ← → move to the neighbouring menu when
  there is no submenu to close or open; Esc goes back to the titles. Mnemonics are underlined
  while Alt is held or the bar has the keys. Focus returns to what had it. Right Alt reported
  as AltGr is ignored.
- **State:** `OpenIndex`, `HighlightIndex`, `IsActive`, `Open(i)`, `Close()`, `Menus` (settable).
- **Accessibility:** roles `MenuBar` and `MenuItem` (new; UIA MenuBar/MenuItem, AT-SPI
  menu bar/menu item); a title reports `Expanded` while its menu is open. Automation ids
  `menubar-N`.

**Looks** come from `Theme.MenuBar` (`MenuBarTheme`): fill, divider, height, padding, title
padding and radius, font size, text colour, hover and open fills. The menus take
`ContextMenuTheme`. The title the keyboard is on has a ring in the theme's `FocusRing`, and so has
the item it is on in an open menu (`ContextMenuTheme.FocusRingColor`); the pointer gets a fill alone.

**For other menu owners:** `IOverlayHost.OpenMenu(items, position, MenuRequest)` opens a context
menu that reports why it closed (`MenuCloseReason`: Chosen, Escape, Dismissed, Replaced) and
hands back ← → (`Navigate`) when it has no use for them; `HighlightFirst` starts on the first
item for a menu opened from the keyboard. `CloseMenu()` closes it.

## 23. Expander

A header that shows and hides a body below it: a chevron, a title, optionally actions at the
end of the header, and the content. Click the header, or Enter or Space on it, and the body
slides open while the chevron turns.

```csharp
// Keeps its own state, across rebuilds too:
Expander.New("Advanced options", Flex.Column(gap: 8).Children(followLinks, hidden, pattern))

// The app's state, a body built only while open, and an action that does not toggle:
Expander.New("Recent searches", () => BuildRecent())
    .Expanded(_recentOpen).OnExpandedChanged(v => _recentOpen = v)
    .Actions(Button.New("Clear").OnClick(_ => ClearRecent()))
```

- **State:** left alone, the element keeps it — a rebuild does not close an expander the user
  opened (`DefaultExpanded()` starts it open). `Expanded(bool)` hands it to the app, as
  `Tabs.Selected` does: every build says open or closed, so pair it with `OnExpandedChanged`,
  which reports the user's toggles either way. `IsExpanded` sets it from code without a report.
- **Body:** a closed body is out of the tree — not laid out, not reached by Tab, not read. Given
  as an element it is kept while closed and still patched by rebuilds, so whatever lives in the
  element (a text box's undo history, a scroll offset) is there when it opens again. Given as a
  function it is built only while open and dropped on closing. A body that closes with the
  keyboard in it hands the keyboard to the header.
- **Header:** `Header(element)` shows any element in place of the title text (an icon and a
  second line); the title still names it. `Actions(...)` go at the end of the header row and do
  not toggle it.
- **Motion:** the body's height and the chevron's turn move together over
  `TransitionSeconds`; a reversal mid-way takes the share of the time left. Off screen, or at
  zero seconds, it snaps. `Progress` (0–1) says how far open it is drawn.
- **Accessibility:** the header is a button with the expanded state (UIA ExpandCollapse;
  AT-SPI expandable/expanded). Showing only the title it is named by that text, which is then
  not read again inside it; with a header of the app's or actions, by the title. An
  `AutomationId` set on the expander is the header's.

**Looks** come from `Theme.Expander` (`ExpanderTheme`). The default is a disclosure: the chevron
before the title (right when closed, down when open), a hover fill, the body lined up under the
title. `Chevron = Trailing` puts it at the far end (down, then up); `Border`, `HeaderBackground`
and `BodyBackground` make it a card whose header and body share the border and are joined by a
rule, the header giving up its bottom corners while open — the Fluent sample's is one.

## 24. Popover

A card of any content that opens next to the element it belongs to — a filter panel under a
toolbar button, recent folders under a caret — and closes on a press outside it or Esc. Not
modal: the rest of the window stays live.

```csharp
_filters = new Popover(() => Flex.Column(gap: 8).Children(query, onlyMine, applyButton))
{
    Placement = PopoverPlacement.Below, Alignment = PopoverAlignment.End,
};
// In the build: toggle from the anchor's click, and say whether it is open.
Button.New("Filters").OnClick(e => _filters.Toggle(e.CurrentTarget)).AccessibleExpanded(_filters.IsOpen)
```

- **Content:** the function is asked when it opens, on `Refresh()`, and whenever reactive state
  it reads changes; the result is patched into the open card, so focus and what is typed stay.
  A row that has done its work calls `Close()`.
- **Placement:** `Placement` (Below, Above, Right, Left) and `Alignment` (Start, Center, End),
  a theme gap from the anchor. It flips to the other side when it does not fit there and fits
  better on the other; slides along to stay in the window; is placed again every frame, so it
  follows an anchor that scrolls or a window that resizes; and closes if a rebuild drops its
  anchor (key the anchor if its siblings can come and go — by position, a removed sibling
  before it hands its element to the next one). `ActualPlacement` says which side it took.
- **Closing:** a press outside closes it and goes on to whatever was pressed; a press on its
  own anchor only closes it, so the toggle does not reopen it. Opened from a dialog, a press
  elsewhere in the dialog counts as outside, as it does for a context menu or a dropdown's list
  opened there. The window losing the foreground (`Window.Deactivated`) or a press on a custom
  title bar or edge closes it, as it closes every light-dismiss overlay; a standard title bar on
  Windows tells the window nothing, and `Window.DismissPopups()` is for that. Esc closes it.
  `Closed` runs however it closed.
- **Keyboard:** opening moves the keyboard to its first control (the card itself when it has
  none), Tab stays inside, and closing with the keyboard inside hands it back to the anchor.
  `ArrowKeys = true` lets ↑ ↓ walk the controls, for a list of rows. With nothing focusable in
  it, the card holds the keyboard, so a key handler on the content never sees a key.
- **Size:** at most the window less the theme's margin. Content with no room there scrolls in the card
  ("Popups in a small window", below).
- **Accessibility:** the card is a dialog named by `AccessibleName`, else by its anchor; the
  anchor reports expanded while it is open. While it scrolls it is a scroll view to a reader too.

**Looks** come from `Theme.Popover` (`PopoverTheme`): fill, border, corner radius, padding,
shadows, the gap to the anchor and the margin kept from the window's edges.

**Under it**, for other anchored surfaces: `IOverlayHost.ShowAnchoredOverlay(content, anchor,
place, …)` places an overlay with `place(contentSize, windowSize)` every frame, and swallows a
press on the anchor that closes it. `ShowOverlay(content, x, y, …)` puts one at a point and keeps
it in the window, from that point, on opening and at each new size. Either kind is laid out again
in the frame of a resize, so nothing an overlay does needs `Window.Resized`: a dialog's scrim
and a palette have their new layout there, as a fresh open at that size would.
`Element.WindowBorderBox` / `WindowContentBox` say where an
element is in the window, overlay or not — what anything placed in the window against it wants
(another overlay, the focus ring, a synthesized click). `ScreenBorderBox` stays in the space the
element's own pointer events arrive in, which inside an overlay is the overlay's; dropdowns, date
pickers and tooltips used it to place their popups, so inside a popover they opened as far off as
the popover is from the window's corner.

### Popups in a small window

No popup is larger than the window less 8 at each side, or less the system's bars where they take
more. One that has room is laid out, drawn and placed as if there were no limit. Text at 200 %
halves the window (the desktop's text size, or `Window.UserScale`), so this is what WCAG 1.4.4 and 1.4.10 ask of a popup. A popup
that is open when the window changes size is fitted again, and gets its own size back when there is
room.

| Popup | In a window too small for it |
|---|---|
| Menu, submenu, dropdown | Scrolls. Labels end in "…" before the shortcut or the arrow |
| Combo box, completions | The list is cut to the room beside the field, so the field stays in sight, down to three rows |
| `Popover` | Scrolls in its card |
| `Dialog.Confirm`, `Dialog.Alert`, a web page's dialogs | The text scrolls, the buttons stay in view |
| `Dialog.Show` | See below |
| `CommandPalette` | Moves up, then shows fewer rows. Under 260 wide a row leaves its group out |
| Date picker | Narrower days, then it scrolls. The day the keyboard is on stays in view |
| Tooltip | Wraps, and ends in "…" where all of its lines do not fit |
| Bar over a finger's selection | Goes on more rows than one |
| An app's own overlay (`ShowOverlay`, `ShowAnchoredOverlay`) | Its `MaxWidth` and `MaxHeight` are held to the room |

**In a dialog of your own**, a `ScrollView`, a list or a text area shrinks first, so what is round it stays in
view. Put what can grow in one, and give the rest `FlexShrink(0)`:

```csharp
Flex.Column(gap: 12).Padding(20).Children(
    Text.New("Changes").FlexShrink(0),
    ScrollView.Vertical().Height(240).Children(changes),   // shrinks first, and scrolls
    buttons.FlexShrink(0));                                 // always in view
```

A dialog with nothing in it that scrolls keeps its height, and scrolls as a whole, its buttons with it. So does
one whose list would have less than 32 left. A part with a `Width` of its own that is wider than the
dialog is made as narrow as it.

**Reaching the rest.** The wheel and a finger scroll a popup. So do the arrows, Page Up, Page Down, Home and End
when the control with the focus has no use for them: with the focus on a dialog's button, Down scrolls the text
above it. What the keyboard moves to is scrolled into view, also when the popup opens and when the window shrinks.

## 25. TableView (columns over a virtual list)

The stateful half of a table, like `TreeView<T>`: columns, which are shown and how wide, and
how the rows sort. It builds the header and lays each row's cells on the header's grid; the app
keeps the list, the selection, and anything else its rows do.

```csharp
_files = new TableView<FileRow>(
[
    new() { Id = "name", Header = "Name", Fill = 1, CanHide = false, Text = f => f.Name,
            Compare = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) },
    new() { Id = "size", Header = "Size", Width = 90, Align = ColumnAlign.End, Text = f => Size(f),
            Compare = (a, b) => a.Size.CompareTo(b.Size), FirstSort = SortDirection.Descending },
], MarkDirty) { Group = f => f.IsDir ? 0 : 1, StateChanged = () => Save(_files.State) };

// In the build: the rows, with the header as the list's own.
_files.List(rows).FlexGrow(1)
```

`List(rows)` is `Body(rows)` with `.Header(Header())` and `.RowWidth(ColumnsWidth)`: the visible
columns' widths added up, a fill column at its `MinWidth`. A list narrower than that scrolls
sideways, header and rows together; a wider one gives the rest to the fill columns. `Header()` above
`Body(rows)` in a column is the same table for a list that never scrolls sideways.

**Frozen columns.** A column marked `Frozen = true` stays at the table's start while the others
scroll sideways under it, in the header and every row: a file list's name, a ledger's date. Each
frozen cell is sticky at the total width of the visible frozen columns before it, so a resize or a
hidden frozen column moves the ones after it. Frozen cells are filled with
`TableTheme.FrozenBackground` (the palette's background unless set; the header lays its own fill
over it), so the cells scrolled under them are hidden, and a rule in the divider colour ends the
last one, from the header to the last row. The list's `SelectionHighlight` and `HoverHighlight`
reach them (see **Frozen leading columns** under VirtualListElement). The table refuses a frozen
column after one that is not, or one with `Fill`. In a table that never scrolls sideways they stay
where they are.

- **Columns** (`TableColumn<T>`): `Id` (names it in saved state), `Header`, a `Text` or a `Cell`
  element, `Width` or `Fill` (a share of what the fixed columns leave), `MinWidth`/`MaxWidth`,
  `Align` (end for numbers), `Compare` (sortable when set), `FirstSort`, `Resizable`, `CanHide`,
  `HiddenByDefault`, `Frozen`. Header and rows share one set of grid tracks — never `auto`, which would
  size each row on its own — so a cell cannot drift from its header.
- **Sorting:** a press on a sortable header (or Enter/Space on it) sorts by it, again the other
  way. `Sort(items)` is stable and memoized on the list's identity. `Group` pins rows whatever the
  direction (a file list's ".." and folders). An app that sorts its own rows (Vesper keeps a sort
  per tab) calls `SetSort` to tell the header, and passes `sort: false` to `Body`.
- **Sorting by the app:** with `SortMode = TableSortMode.External` the table never sorts — `Sort`
  and `Body` return the rows as given — and a column sorts when it has a `Compare` or says
  `CanSort`. A press on a sortable header (pointer, Enter or Space, an assistive invoke) raises
  `SortRequested` with the column, the modifiers and `Suggested`, the keys the table would have
  sorted by (the column, the other way round when it is the first key, else its `FirstSort`; with
  Shift, the keys with the column added after them or turned round where it is one), and changes
  nothing. The app sorts its rows wherever it likes, then calls `SetSortKeys` with the keys they
  are in, which the header shows: it always describes the rows' order, never a pending one. With
  several keys each sorted header draws its place (1, 2, 3) after its chevron. `Restore` leaves
  the sort alone (the app sets the keys); `SetSort` and `ClearSort` set one key or none. The
  built-in sort stays single-key: several keys there throw.

  ```csharp
  _files = new TableView<FileRow>(
  [
      new() { Id = "name", Header = "Name", Fill = 1, CanHide = false, CanSort = true, Text = f => f.Name },
      new() { Id = "size", Header = "Size", Width = 90, Align = ColumnAlign.End, CanSort = true,
              FirstSort = SortDirection.Descending, Text = f => Size(f) },
  ], MarkDirty)
  {
      SortMode = TableSortMode.External,
      SortRequested = request => _ = ResortAsync(request.Suggested),
  };

  async Task ResortAsync(IReadOnlyList<TableSortKey> keys)
  {
      int version = ++_sortVersion;
      var sorted = await Task.Run(() => _listing.SortedBy(keys));   // the app's own keys, off the UI thread
      if (version != _sortVersion) return;                          // a newer request won
      _rows = sorted;
      _files.SetSortKeys(keys);                                     // the header now says what the rows are
      MarkDirty();
  }
  ```
- **Widths:** drag the grip at a column's edge, or click it to pick the edge up and click again to
  place it (Escape puts it back, as for a splitter, §13); a double click puts its own width back.
  Ctrl+Left and Ctrl+Right on the focused header make its column 20 px narrower or wider, and a
  screen reader hears the width. `SetWidth` and `FitWidth` do it from code. Columns
  before the fill resize from their end edge, columns after it from their start edge — the fixed
  columns after a fill are pinned to the table's end, so their end edge cannot follow a drag.
- **A header's context menu** (right click, long press, Menu or Shift+F10): "Wider", "Narrower" and
  "Fit to content" for a fixed column that is `Resizable`, then the columns that can be hidden,
  checked when shown. "Fit to content" is as wide as the header and the cells on screen need, within
  `MinWidth` and `MaxWidth`.
- **State:** `State` (sort, dragged widths, hidden and shown columns) for a settings file;
  `Restore` puts it back and skips columns that no longer exist; `StateChanged` runs when a click
  or a drag settles, not on every move.
- **Keyboard:** the headers that sort, resize or have a menu are Tab stops unless `HeadersTakeFocus`
  is off — off for a list that owns Tab itself, which then offers sorting, widths and hiding another
  way. Enter or Space on a header sorts by it; in External mode Shift+Enter or Shift+Space asks for
  it as the next key.
- **Accessibility:** headers have the new `ColumnHeader` role (UIA header item, AT-SPI table column
  header), invokable, named with their sort ("Size, sorted descending"; with several keys "Name,
  sorted ascending, sort key 1 of 2"). The pressed header announces the new sort ("Sorted by Size,
  descending"), in External mode once the app has answered. `Body` names each row by
  `RowLabel` ("a.txt, Size 100 B"), which is what a reader says as the keyboard moves.
- **Rows and cells to a screen reader:** the list `Body` and `List` give is a `Table` of `Row`s, and a
  reader can walk the cells of a row: Narrator's Ctrl+Alt+arrows, NVDA's object keys, Orca's table keys. A cell says its
  column's `Text`, its header, and its place. A column with only a `Cell` says the texts in the cell,
  and only for a row on screen, so give it a `Text` too: it is not drawn when there is a `Cell`. The cells are made when a reader
  asks, so a long table costs no more for them. A row label of your own (`AccessibleItemLabel` on the list) should name every
  column whose text changes while it is shown: on Linux a cell's new text is told as its row's name changes.
  The keyboard still moves by row, as you make it. TalkBack hears the
  number of rows and columns, and each row as one stop. Give the list an `AccessibleName` ("Files"). Setting
  `.AccessibleRole(AccessibilityRole.List)` makes it a plain list again, and so does `RowsAreComposite`.

**Looks** come from `Theme.Table` (`TableTheme`): header height, fill, hover, text colour, size,
weight and letter spacing; the divider; cell padding (header and rows alike, so they line up);
the sort mark; the grip's width; the frozen columns' fill.

## 26. Tabs

A strip of tab headers and the open tab's panel. Three looks (`TabStyle.Underline`, `Pill`,
`Enclosed`) and four placements of the strip (`TabPlacement.Top`, `Bottom`, `Left`, `Right`).

```csharp
Tabs.New().Style(TabStyle.Underline)
    .Tab("Changes", () => ChangesView(), badge: count.ToString())
    .Tab("History", () => HistoryView(), keepAlive: true)
    .Tab("README.md", () => Preview(), onClose: () => CloseReadme())

// The app's state: every build says which tab is open.
Tabs.New().Selected(_tab).OnTabChanged(i => _tab = i)
    .Tab("General", () => General())
    .Tab("Advanced", () => Advanced())
```

- **State:** left alone, the element keeps the open tab across rebuilds. `Selected(index)` hands
  it to the app, as `Expander.Expanded` does: every build says which tab is open, so pair it with
  `OnTabChanged`, which reports the user's choices either way.
- **Panels:** a tab's function is called when the tab opens, and again on each rebuild while it
  is open; what it returns patches the panel showing, as a child in any build is patched, so a
  text box in it keeps its focus and undo history. A panel that is not showing is dropped, unless
  the tab is `keepAlive`: that panel is kept while hidden and shown again as it was.
- **Which tab is which:** across a rebuild a tab is known by its `TabItem.Key` when it has one
  (unique in the strip; a second tab with the same key throws); otherwise by its label, or, when
  no tab came or went, by its place, so a tab renamed with a "•" for unsaved changes is still
  itself. Its header, its kept panel and the selection go with it: the open tab stays open when tabs close
  around it, and when it closes, the tab now in its place opens. A panel is only ever patched
  from its own tab's function. Give tabs whose label changes with what they show (a folder's
  name) a key: a keyed tab keeps its header and kept panel through a rename in the same build in
  which another tab closes, and two tabs with one label never swap panels.
- **What a tab shows:** `TabItem.Icon` draws artwork before the label, asked for in the colour
  the label is drawn in (the open tab's and the others' differ), the same shape as
  `ContextMenuItem.Icon`; `Tooltip` is the header's tooltip; `IsItalic` and `IsBold` slant or
  embolden the label (a name the user gave the tab; the tab to stand out); `AccessibleName` is
  what a reader says instead of the label and badge (say there what an icon means);
  `ContextMenu` is the tab's own menu, opened by a right-click on its header, or by the
  context-menu keys while it has the keyboard, and asked for when it opens. Where tabs can be
  moved, the moves come after its items.
- **Closing:** a closable tab (`OnClose`) closes on its "×", on Delete and on a middle click (a
  middle press and release over its header, not dragged). `ShowCloseButtons(false)` leaves the
  "×" off; Delete and the middle click still close.
- **The strip:** `HideStripWhenSingle()` hides it while there is one tab or none (the panel
  stays as it is; the keyboard on a header that goes goes to the panel). `OnNewTab(handler)` ends
  the strip with a "+" button named "New tab". The strip's look then moves to a bar around the
  strip and the button; the `TabList` still holds the headers only, so find it by role, not as
  the element's first child.
- **Moving tabs:** `OnTabMoved((from, to) => …)` lets the user drag a header along the strip
  (a mark shows where it would go) and move the tab with the keyboard on it with
  Ctrl+Shift+PageUp and Ctrl+Shift+PageDown. The handler is asked to move the tab at `from` so
  it ends up at `to`; the app moves it in its list and rebuilds, as for `OnClose`, and the
  header, the kept panel, the selection and the keyboard go with it. `DragGroup(group, drop => …)`
  lets keyed tabs be dragged between strips naming the same group: a tab dropped here arrives as
  a `TabDrop(Key, FromIndex, ToIndex)`, and the app moves it from one list to the other.
- **Moving without a drag:** every move a drag can make is in the tab's context menu too, and calls
  the same handlers. "Move left" and "Move right" ("Move up" and "Move down" for a strip at the
  side) with `OnTabMoved`; one "Move to …" for each other strip of the group on screen, which puts
  the tab last there and takes the keyboard along. **Give each strip of a group an
  `AccessibleName`**: the item says "Move to Archive". Without one it says "Move to the tabs with"
  and that strip's open tab.
- **More tabs than fit:** `StripOverflow(TabStripOverflow.Scroll)` shrinks the tabs to their
  label's minimum, then scrolls the strip: the wheel, and while it overflows ‹ › (a sideways
  strip) step it by a tab and ▾ lists every tab; a tab dragged near either end scrolls it. The
  open tab is brought into view when it changes, moves, or the strip's room changes size, and
  only then, so a rebuild leaves a strip the user scrolled where it is. The buttons come and go
  a frame after the strip starts or stops overflowing. `LabelWidth(min, max)` keeps labels on one
  line between those widths, cut with an ellipsis (48 and 200 in a scrolling strip until set).
  `ShowTabList()`, on the live element (hold it with a `Ref`), opens the list as a menu, the open
  tab checked, from the keyboard on its first entry; the menu's type-ahead finds a tab by name.
- **Keyboard** (the ARIA tab pattern): Tab stops at the open tab only. The arrow keys along the
  strip (Left/Right, or Up/Down for a strip at the side) move to the next tab, round the ends,
  and open it; Home and End go to the first and last. Enter or Space opens a tab that has focus
  without being open. Delete closes a closable tab. Ctrl+Shift+PageUp/PageDown move the tab
  when the strip has `OnTabMoved`. Other keys with Ctrl, Alt or Super held are left for the app's
  shortcuts. When the tab with the keyboard closes, the keyboard on its header
  or in its panel, the open tab's header takes it.
- **Elements:** the strip, the headers and the panel's host are kept, not rebuilt: a switch
  restyles two headers and swaps the panel.
- **Accessibility:** an automation id given to the element is the strip's. The strip is a
  `TabList`, each header a `Tab` with `AccessibleSelected`, named from its label and badge (a tab with a "×" or an icon by those outright, so neither is
  read; the close button is "Close <label>") or from `TabItem.AccessibleName`, and the panel a
  `TabPanel` named after the open tab. UIA's SelectionItem `Select` opens a tab. A tab moved
  within the strip, by key or by drag, is announced ("docs, tab 3 of 5"), since a reorder sends
  no signal to AT-SPI.

---

## 27. Part (a kept piece of a build)

`Part` is not an element but a `Component` (`HultUI.Core.Components`): a piece of an owner's build
that the owner keeps between its builds, such as a title bar, a rail or a toolbar. The owner makes
it once and places it from every build; a key that changes only the view beside it costs the view
alone. The reasoning and the traps are in [REACTIVITY.md](REACTIVITY.md), "Keep what a key does not
change in a child component".

```csharp
private readonly PartGroup _parts = new();
private Part? _rail;
private Part RailPart => _rail ??= new Part(_parts, () => BuildRail().FlexGrow(1));   // made once

public override Element Build()
{
    var view = BuildView();
    view.Key = "view";
    return Flex.Row(gap: 0).FlexGrow(1).Children(RailPart.Place().FlexShrink(0), view);
}

// A rebuild builds the parts too, unless the path says it changes nothing they show.
private new void MarkDirty() { _parts.Invalidate(); base.MarkDirty(); }
private void MarkViewDirty() => base.MarkDirty();
```

- **`new Part(group, build, own, afterBuild)`:** `build` makes the elements. `group`, a `PartGroup`
  the owner's parts share, is what a full rebuild moves. `own` is an optional `Signal<int>` of this
  part alone: writing it rebuilds the part with no build of the owner, for a change only the part
  shows. `afterBuild` runs after each of its builds but the first, for work that waits for its
  elements, such as a field taking the keyboard.
- **`Place(stale)`:** returns the part's `ComponentHost`, built again first when the group or its
  own signal moved since it last built, or when `stale` says so: what the owner compared, for
  something a view-only rebuild can move. It builds there and then, inside the owner's build,
  before the owner's `OnAfterBuild`. Call it from `Build()`, where the part's root used to be built.
- **The host is the flex item.** Give it what the root had (`FlexShrink(0)` for a fixed bar), and
  give a root that must fill it `FlexGrow(1)`. It carries a key of its own, so key the owner's other
  children: a keyed list puts a kept host back with nothing marked.
- **A part that hears a signal builds on its own.** Anything else it reads needs
  `PartGroup.Invalidate()`, so keep that the default: every rebuild, and only the paths that change
  nothing a part shows opt out. A rebuild a loader asks for comes through a signal, with neither
  `MarkDirty` nor `Rerender`: if what lands can move a plain field a part reads, have `Build()`
  invalidate the group unless the path asked for a view-only build.
- **`Builds`:** on `Part` and on `PartGroup` (of all its parts), for tests.
- **`Mount()`** is a `Component`'s: it hands back the host without the check. A part mounted, not
  placed, hears a full rebuild only through a signal it reads, as Junction's chrome does.

## 28. KeptElements (elements a build hands back)

`KeptElements<TState>` is not an element but a helper (`HultUI.Core.Components`): the elements an
owner's build made, by key, with the state each was made from, so that the next build can hand back
the live element of each one it would make from the same state. The reconciler puts such an element
back where it was, untouched. A cursor key on a page of cards then makes the two cards it moved
between, not every card on the page. The reasoning and the traps are in
[REACTIVITY.md](REACTIVITY.md), "Hand back the elements a key does not change".

```csharp
private readonly record struct CardState(MediaItem Item, bool Cursor, IImageSource? Picture);
private readonly KeptElements<CardState> _cards = new();

private Element Shelf(IReadOnlyList<MediaItem> items)
{
    _cards.Begin(_builds);   // the owner's count of its builds
    var row = Flex.Row(gap: 16);
    for (int i = 0; i < items.Count; i++)
    {
        var state = new CardState(items[i], i == _cursor, Picture(items[i]));
        if (_cards.TryKeep(items[i].Id, state, out var kept)) row.AddChild(kept);
        else row.AddChild(_cards.Made(items[i].Id, state, Card(items[i], state)));
    }
    return row;
}
```

- **`Begin(build)`:** starts a build of these elements, numbered by the owner's count of its builds.
  Only what the build numbered one less made or handed back can be handed back: an element a build
  left out was removed or patched into something else, and an owner build that made none of them
  (another view) may have done that to all. Elements a virtual list makes in a frame skip it, and
  give each a place instead.
- **`TryKeep(key, state, out element, place)`:** the live element made for the key with an equal
  state, still in the window, and with a `place` a child of the parent keyed so: a row a virtual
  list makes again while the rows around it stay. Add it where the new one would go.
- **`Made(key, state, element)`:** remembers an element just made and returns it to add. It sets the
  element's key, so key its siblings too (all of a row's cards go through the helper), and attaches
  a ref that follows the element to the live one it is patched into.
- **`Live(key)`:** the element in the window for a key, as the latest build left it, for a change
  the owner makes to the live element with no build (Aperture's Home moves the cursor's ring this
  way). Check first that no build of the owner has run since that one without making these elements.
- **`Clear()`** forgets them all, for a change to something every element shows that no state
  holds. **`Count`** is how many it holds; those that left the window go as the count doubles.
- **The elements are held weakly:** one is handed back only while the window holds it, so a view
  that left is not kept alive by the helper. A `Ref` or a list of the owner's own still is: see
  [REACTIVITY.md](REACTIVITY.md), "A ref into a view keeps the whole view".
- **The state is what the element shows and does:** its item, the cursor on it, its picture as the
  cache has it, and a setting every element shows (or `Clear()` when it moves). Its handlers are the
  old build's, so what they capture belongs in the state too.

---

## 29. ScrollbarElement

A scrollbar standing on its own over a logical range of up to `long.MaxValue` units: the bar beside
a document too large to lay out, drawn a screen at a time on a `CanvasElement`, whose position is a
byte offset or a row index rather than a pixel offset. A `ScrollViewElement` keeps its offset in
`float`, exact to about 16.7 M px; this bar keeps the app's own unit, exact at 50 GB of bytes or
3 G rows. It looks and behaves like `ScrollViewElement`'s bars: the same colours, widths, hover
widening and pill ends, a drag, a track click that centres the thumb under the pointer, and the
wheel.

**Builders:**

```csharp
Scrollbar.Vertical(value, contentLength, viewportLength)
Scrollbar.Horizontal(value, contentLength, viewportLength)
ScrollbarElement.New(ScrollbarAxis.Vertical)   // the lengths and value set later
```

**Properties:**

| Property | Type | Description |
|---|---|---|
| `Axis` | `ScrollbarAxis` | `Vertical` (the default) or `Horizontal` |
| `ContentLength` | `long` | The whole document; negative is 0 |
| `ViewportLength` | `long` | How much of it shows; negative is 0 |
| `MaxValue` | `long` | `ContentLength - ViewportLength`, at least 0 (read-only) |
| `Value` | `long` | The first unit shown, clamped to [0, `MaxValue`] |
| `SmallChange` | `long` | An arrow key's step, at least 1; a wheel notch moves three (default 1) |
| `LargeChange` | `long` | Page Up/Down's step; 0, the default, is `ViewportLength` |
| `OnChanged` | `Action<long>?` | Called with the new value on a user gesture (drag, track, wheel, keys, assistive technology), never when a build sets `Value` |
| `IsDragging` | `bool` | Whether the thumb is being dragged (read-only) |
| `TrackColor`, `ThumbColor`, `TrackHoverColor` | `Color`, `Color`, `Color?` | As `ScrollViewElement`'s `Scrollbar*` colours |
| `BarWidth`, `BarRadius` | `float` | The resting width (6) and the corner radius (-1: half the drawn width, a pill) |
| `ExpandOnHover`, `ExpandedBarWidth`, `ExpandDuration` | `bool`, `float`, `float` | The widening under the pointer: on, to 12, over 0.12 s |

The element is as wide (or, horizontal, as tall) as the expanded bar, so there is something to
reach for at rest, and stretches along its axis in a flex container. With nothing to scroll
(`MaxValue` 0) it draws nothing.

**The value is controlled**, as a slider's is: a build sets `Value`, a gesture sets it and calls
`OnChanged`, and the owner writes it back on its next build. A rebuild during a drag keeps the
dragged value, so a build with an older `Value` does not throw the thumb back. A drag follows the
pointer once a frame. Every fraction is worked out in `double`, so the thumb is placed to well
under a pixel for any range and a drag to the end reads back `MaxValue` exactly. One pixel of a
1,000 px track over 50 GB is about 50 MB: the pointer does the coarse positioning, and the wheel,
the keys and the app's own Go to do the fine.

**Keyboard.** Not focusable by default, as platform scrollbars are not: the document it scrolls
owns the keyboard. Set `IsFocusable` and it takes the arrows of its axis (`SmallChange`), Page
Up/Down (`LargeChange`) and Home/End.

**Accessibility.** Its role is `AccessibilityRole.ScrollBar` (UIA's ScrollBar control, AT-SPI's
scroll bar) with a range value: a reader hears the position and can set it, which calls
`OnChanged`.

**Example:** a document of `LineCount` lines that the component reads on demand.

```csharp
protected override Element Build()
{
    var style = TextMeasure.StyleFor(13f, FontFamilies.Monospace) with { TextColor = Fg };
    float lineHeight = MathF.Ceiling(TextMeasure.MeasureFont(style)?.LineHeight ?? 16f);
    long visible = Math.Max(1, (long)(ViewportHeight / lineHeight));

    // The canvas's size is known after layout: Draw is no after-layout hook.
    var canvas = Canvas.New(ctx =>
        {
            for (int row = 0; row * lineHeight < ctx.Bounds.Height; row++)
            {
                var line = _document.LineText(TopLine + row);    // the app's cache of decoded strings
                if (line is null)
                    break;

                ctx.DrawTextLine(line.Text, new Point(-_panX, row * lineHeight), style, line.Spans);
            }
        })
        .FlexGrow(1)
        .OnLayoutChanged(e => { if (e.SizeChanged) ViewportHeight = e.Box.Height; })   // a [Reactive] float
        .AccessibleRole(AccessibilityRole.Document)
        .AccessibleName(_document.Name)
        .WithRef(_canvasRef);
    canvas.IsFocusable = true;
    canvas.TextSource = _visibleText;                             // the app's IAccessibleTextSource
    canvas.On<KeyDownEvent>(OnKey);
    canvas.On<ScrollEvent>(OnWheel);

    var bar = Scrollbar.Vertical(TopLine, _document.LineCount, visible);
    bar.SmallChange = 1;
    bar.OnChanged = v => TopLine = v;

    // The clipping box keeps a panned line inside the text column.
    var body = Box.New().FlexGrow(1).OverflowX(Overflow.Hidden).OverflowY(Overflow.Hidden).Children(canvas);
    return Flex.Row().FlexGrow(1).Children(body, bar);
}
```

`Scrollbar` here is the builder in `HultUI.Core.Builders`. An assembly that sees HultUI.Core's
internals and imports `HultUI.Core.Elements` too finds the internal painter of the same name
there; it names the builder with an alias (`using ScrollbarBuilder = HultUI.Core.Builders.Scrollbar;`).

## 30. ComboBox

An editable combo box: a text field with a list under it. The list shows the field's `History`,
filtered by what is typed, or the completions its `CompletionSource` found. It follows the W3C
combobox pattern: focus stays in the field, Up and Down move through the open list, Enter takes
the highlighted entry and Escape closes the list. `ComboBoxElement` is a `TextInputElement`, not a
box around one, so `Select`, `InsertText`, `AtomicRuns`, the clipboard, the input method, readers'
text and every TextInput builder work on it unchanged. A reader sees a `ComboBox` that is
expanded while its list is open, and on Windows a writable Value, as a text input's.

**Builders:**

```csharp
ComboBox.New(text)
    .History(recentFolders)          // newest first
    .CompleteWith(source)            // Func<CompletionRequest, CancellationToken, Task<CompletionResult>>
```

`CompleteWith` is not named `CompletionSource`: the property is a delegate, and
`el.CompletionSource(fn)` would invoke it.

**Properties and methods:**

| Member | Type | Default | Description |
|---|---|---|---|
| `History` | `IReadOnlyList<string>` | empty | Earlier values, newest first. Compared by reference: a new list re-filters an open history list |
| `HistoryFilter` | `ComboFilter` | `Contains` | `None`, `StartsWith` or `Contains`, ignoring case. An empty or wholly selected value shows every entry |
| `OpenKeys` | `IReadOnlyList<KeyChord>` | Alt+Down, F4 | Open and close the history list |
| `CompletionSource` | delegate | null | Finds completions for the text and caret (below) |
| `TabCompletes` | `bool` | true | Whether Tab completes; false leaves Tab to focus traversal |
| `BusyDelay` | `TimeSpan` | 350 ms | How long a request runs before the drop button shows a spinner |
| `CompletionFailed` | `Action<Exception>?` | null | Told what a source threw (other than a cancellation) |
| `ShowsDropButton` | `bool` | true | A chevron at the field's end that toggles the history, shown while `History` is not empty |
| `MaxVisibleRows` | `int` | 10 | Rows shown before the list scrolls |
| `OpenList`, `IsOpen` | `ComboListKind`, `bool` | | `None`, `History` or `Completions` |
| `IsCompleting`, `IsBusy` | `bool` | | A request is pending; and for longer than `BusyDelay` |
| `HighlightedIndex`, `HighlightedText` | `int`, `string?` | -1, null | The highlighted row, and what accepting it inserts |
| `OpenHistory()` | `bool` | | Opens the filtered history; false, opening nothing, when no entry matches |
| `CompleteAsync()` | `Task` | | What Tab does (below), without the key |
| `AcceptHighlighted()` | `bool` | | Takes the highlighted row; false when none is |
| `Close()`, `CancelCompletion()` | | | Close the list; cancel a pending request |

**Keys** (none while an input method composes):

| List | Key | What it does |
|---|---|---|
| closed | an `OpenKeys` chord | opens the history list |
| closed | Tab | completes (below), or moves on |
| closed | Escape | cancels a pending request, and goes on to the app |
| closed | anything else, Up and Down included | goes on, as from a TextInput |
| open | Up, Down | move the highlight, wrapping |
| open | PageUp, PageDown | move it by `MaxVisibleRows − 1` |
| open | Enter, Tab | take the highlighted row |
| open | Escape, an `OpenKeys` chord | close the list |
| open | anything else (Home, End, Shift+Enter…) | goes on to the field and the app |

The keys the open list takes stop there; a second Escape reaches the app. Taking a history entry
replaces the whole value with the caret at its end; taking a completion replaces the range its
answer was made for. Neither submits: Enter with the list closed is the app's. Typing re-filters
an open history list (closing it when nothing matches) and closes a completion list. A press on a
row takes it; a press outside, the focus leaving the field or the window losing the foreground
closes the list.

**Tab completion.** Tab completes when `TabCompletes`, a source is set, nothing is selected, the
caret is at the end and the value is not empty; otherwise it moves on. Then:

- The previous Tab left this very text and caret with several items: the completion list opens.
- The answer for this text and caret is known: no items, or one already there, and Tab moves
  on; one item replaces [`ReplaceStart`, caret); several put their longest common (ordinal) prefix there when it is
  longer than the range, and the next Tab lists them.
- Nothing is known and nothing is pending: Tab stays in the field and the source is asked. The
  answer is applied when it comes, if the text and caret have not changed. A late "no items"
  changes nothing, and the next Tab moves on.
- A request is pending: Tab moves on, and the focus leaving cancels the request. A source that
  hangs (a dead mount) cannot keep Tab in the field.

A completion is one undo step and raises `TextChanged`, as typing does.

**Threading.** The source is awaited on the UI thread, and the combo never starts a thread or a pool
task: the source decides where its work runs, and its answer comes back on the UI thread. Its token
is cancelled when the text changes, on Escape, when the focus leaves, when the field goes away and
when another request starts. An answer to a stale request is ignored. An exception other than
cancellation counts as no items and goes to `CompletionFailed`.

```csharp
var folder = ComboBox.New(currentPath)
    .History(recentFolders)
    .CompleteWith(async (request, ct) =>
    {
        var names = await folders.ListAsync(DirectoryOf(request.Text), ct);   // the app's own I/O
        int start = request.Text.LastIndexOf('/') + 1;
        string typed = request.Text[start..request.Caret];
        return new CompletionResult(start, names
            .Where(n => n.StartsWith(typed, StringComparison.Ordinal))
            .Select(n => new CompletionItem(n + "/")).ToList());
    });
folder.OnKeyDown(e => { if (e.Key == KeyCode.Enter) Navigate(folder.Text); });
```

A `CompletionItem` has the `Text` that goes into the field, and may have a `Label` (the row's text,
`Text` by default) and a `Detail` drawn muted at the row's end. Rows are drawn through the field's
`AtomicRuns`, so an entry holding an undecodable byte shows its escape, never a lone surrogate.
Each highlight is announced to a reader, as the focus stays in the field.

## 31. Field

A form's field: a label over a control, and under it what is wrong and a hint. What is drawn and what a screen reader is
told come from the same call, so they cannot differ.

```csharp
Field.New("Email address", TextInput.New(Email).OnTextChanged(v => Email = v).MaxLength(254))
    .Required()
    .Hint("Used only to sign in")
    .Error(emailError),             // "Enter an address with an @.", or null

// With something beside the control: the row, and the ref to the control the label is for.
Field.New("Folder", Flex.Row(gap: 8).Children(
    TextInput.New(Folder).FlexGrow(1).WithRef(_folder), Button.New("Browse…")), _folder),

// Several controls under one label are a group with that name.
Field.New("Size", Flex.Column(gap: 8).Children(small, medium, large)).Required(),

// A check box says its own label.
Field.New(Checkbox.New(Terms, "I accept the terms").OnCheckedChanged(v => Terms = v)).Required().Error(termsError),
```

| Call | Drawn | Told to a screen reader |
|---|---|---|
| label | Over the control. A press on it focuses the control; a click on it clicks a check box, a radio button or a switch | The control's name |
| `.Required(bool = true)` | A star after the label | "required" |
| `.Error(string?)` | An outline round the control, a sign and the message. Null or empty: nothing | "invalid", and the message |
| `.Hint(string?)` | Under the control, below an error | The control's description, unless it has one of its own (`AccessibleDescription`) |

- **It checks nothing.** Your app decides what is wrong and when to say it: once a field has been left
  (`input.On<BlurEvent>(...)`), or when the form is sent, not at the first letter.
- **A new error is announced** ("Email address: Enter an address with an @.") when the user has been in the control and
  the focus is elsewhere. While the control has the focus the reader says it itself.
- **`Field.FocusFirstError(root)`** is for a form that could not be sent: it focuses the first element in `root` with an
  error, or the first in a group with one, and scrolls it into view. The reader says that field and its error, and the
  others are not announced: it says each as the user gets there. It looks at the start of the next frame, so a handler
  can set its errors and call it at once.

  ```csharp
  Button.New("Send").OnClick(_ => { Check(); Field.FocusFirstError(_form.Current); })
  ```

- **The outline is outside the control's border**, 1.5 px, so the border still shows the focus. Leave as much room in a
  scroll view that begins at the field's edge, or it is cut there. A check box, a slider and a group have no outline.
- **The look** is `Theme.Field` (`FieldTheme`): sizes, the gap, the label's weight, the outline's width and the colours.
  Null colours come from the palette; the error's is `Theme.ErrorColor`.
- For a layout of your own use `LabelFor`, `AccessibleRequired` and `AccessibleError` (Common Properties,
  "Accessibility"), and draw the rest yourself.

---

## 32. Colour pickers

Two elements in `HultUI.Core.Elements`, builders in `HultUI.Core.Builders`:

```csharp
ColorPicker.New(_accent)                       // ColorPickerElement: a field that opens the panel
    .Changed(c => _accent = c)                 // Action<Color>, with every colour on the way

ColorPanel.New(_accent)                        // ColorPanelElement: the same panel, in place
    .AllowAlpha()                              // with a strip for the opacity; both have it
    .Changed(c => _accent = c)
```

The panel is a square of one hue's shades (grey to full colour across, black to bright up), a strip of hues, one of opacity with
`AllowAlpha`, and the colour as text to read, copy or type.

| Element | Properties |
|---|---|
| `ColorPickerElement` | `Value`, `AllowAlpha`, `ReadOnly`, `Style`, `OnValueChanged`; `IsOpen`, `Panel`, `DisplayText`, `OpenPopup()`, `ClosePopup()` |
| `ColorPanelElement` | `Value`, `AllowAlpha`, `OnValueChanged` |

- **The colour is live.** The callback runs with each colour the user passes, at most once a frame while dragging, so what the
  colour is for changes as they look. Enter or a press outside closes the panel and keeps the colour. Escape puts back the one there
  was when it opened, and tells that too. If each colour is dear to use, keep the last one and use it when the user is done.
- **Setting `Value` from code never raises the callback.**
- **`Value` is opaque unless `AllowAlpha` is set**, whatever the alpha of the colour it was given.
- **A grey keeps its hue.** Grey has no hue and black no saturation, so the panel holds what the user chose beside the
  colour: dragged down to black and up again, the thumb comes back to where it was. An app that builds again with each colour
  does not lose it.
- **Text**: `#RRGGBB`, with `AllowAlpha` also `#RRGGBBAA`, with or without the `#`. Six or eight digits are taken as they are typed. The
  short `#RGB` is taken with Enter or as the focus leaves, since it is also how a long one begins. What is no colour goes back to the
  one there is. `Color.TryFromHex` and `Color.ToHex` read and write the same text.
- **Size**: the panel is 240 wide unless it is given a width, and the square is two thirds as high as it is wide.

**Keyboard.** In the square Left and Right change the saturation and Up and Down the brightness, by 1 % or with Shift by 10 %;
Page Up and Page Down the brightness by 10 %; Home and End go to the left and the right edge. The strips are sliders. On a D-pad the
square is two sliders one above the other: Left and Right change one, Up and Down go to the other and on
(`docs/design/DPAD-FOCUS.md` §4).

**Accessibility.** The field is a combo box with the colour as its value; name it with `.AccessibleName(...)` or put it in a
[Field](#31-field). The panel it opens is a dialog with that name. The square is two sliders, Saturation and Brightness, in per cent,
since no platform has a slider with two values. Give a panel in place an `AccessibleName` of its own.

**Themes.** The field borrows `Theme.Dropdown`, as the date and time fields do, and takes a `DropdownStyle` through `.Style(...)`.
The panel's text field, borders and focus rings are the theme's; its colours are what it is about, and the same in every theme.

There is no palette of ready-made colours and no dropper to pick one from the screen.
