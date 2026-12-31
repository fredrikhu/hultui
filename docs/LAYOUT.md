# Layout Guide

HultUI uses a flexbox layout engine. Every element has three style objects that
control layout: `Box` (sizing, spacing, overflow), `Flex` (direction, alignment,
grow/shrink), and `Position` (absolute positioning). Builder extension methods
provide a fluent API on top of these.

> For tabular layouts where cells in different rows must align to the same
> column boundaries (data grids, property inspectors, settings forms), see
> [`GRID.md`](GRID.md).

```csharp
using HultUI.Core.Builders;    // Flex, Box, Text, ElementExtensions
using HultUI.Core.Layout;      // FlexDirection, JustifyContent, AlignItems, AlignSelf,
                                // AlignContent, FlexWrap, Overflow, PositionType
using HultUI.Core.Primitives;  // Thickness, Dimension, Color
```

---

## 1. Box Model

Every element has **Padding**, **BorderWidth**, and **Margin**, all represented
by the `Thickness` struct. Thickness has three constructors:

```csharp
new Thickness(8)              // uniform: all sides 8
new Thickness(4, 12)          // vertical 4, horizontal 12
new Thickness(4, 12, 8, 12)  // top, right, bottom, left
```

Set them through the `Box` style object or through builder extension methods:

```csharp
// Direct property access
var card = Box.New();
card.Box.Padding = new Thickness(16);
card.Box.BorderWidth = new Thickness(1);
card.Box.Margin = new Thickness(0, 0, 12, 0); // bottom margin only

// Builder pattern (uniform shorthand)
var card = Box.New()
    .Padding(16)
    .Margin(8);

// Builder pattern (Thickness overload)
var card = Box.New()
    .Padding(new Thickness(12, 16))
    .Margin(new Thickness(0, 0, 12, 0));
```

The layout engine computes the final size as:
**Margin > Border > Padding > Content**.

**Write `Left` for the side a line starts on.** HultUI lays out from the left only today. If right-to-left layout is built
([its design](design/RIGHT-TO-LEFT.md)), `Left` in spacing, borders, corners and `Position` will be on the right in a Hebrew or
Arabic window, so an indent, an accent bar or a badge written that way mirrors by itself. What must stay on one side of the screen
in every language, such as the parts of a code view, will say so with a direction of its own.

---

## 2. Flex Containers

Use `Flex.Row()` and `Flex.Column()` to create flex containers. The default
direction for a plain `BoxElement` is `Column`.

> **A bare `Box.New()` is a column, so its axes are the reverse of the rows
> around it.** Inside a `Box`, `JustifyContent` is *vertical* (the main axis)
> and `AlignItems` is *horizontal* (the cross axis, default `Stretch`). Most
> cells in an app are `Flex.Row`, where the two are the other way round, so
> `AlignItems.Center` reads from habit as "centre this vertically" — in a `Box`
> it centres the text horizontally instead, and every line of a text column
> comes out centred in its cell. To centre a child vertically in a `Box`, use
> `JustifyContent.Center` and leave `AlignItems` at `Stretch`, so a text child
> fills the cell and clips at the cell's edge rather than at the width of its
> own text. A cheap test that catches it without pixels: assert the text's
> border box starts at the cell's content box `X`.

```csharp
// Horizontal row with 8px gap between children
var toolbar = Flex.Row(gap: 8).Children(
    Text.New("File"),
    Text.New("Edit"),
    Text.New("View")
);

// Vertical column with 12px gap
var list = Flex.Column(gap: 12).Children(
    Text.New("Item 1"),
    Text.New("Item 2"),
    Text.New("Item 3")
);
```

You can also set direction explicitly on any element:

```csharp
var container = Box.New()
    .FlexDirection(FlexDirection.RowReverse);
```

Available directions: `Row`, `RowReverse`, `Column`, `ColumnReverse`.

---

## 3. Main Axis Distribution (JustifyContent)

`JustifyContent` controls how children are distributed along the main axis
(horizontal for rows, vertical for columns). The default is `FlexStart`.

```csharp
// Center children horizontally in a row
var centered = Flex.Row()
    .JustifyContent(JustifyContent.Center)
    .Children(
        Text.New("A"),
        Text.New("B")
    );

// Push children to opposite ends
var spaced = Flex.Row()
    .JustifyContent(JustifyContent.SpaceBetween)
    .Children(
        Text.New("Left"),
        Text.New("Right")
    );
```

All values:

| Value | Behavior |
|---|---|
| `FlexStart` | Pack children toward the start (default) |
| `FlexEnd` | Pack children toward the end |
| `Center` | Center children along the main axis |
| `SpaceBetween` | Equal space between children, none at edges |
| `SpaceAround` | Equal space around each child (half-size at edges) |
| `SpaceEvenly` | Equal space between all children and edges |

> **`JustifyContent` distributes free space in the container's own main size,
> so a container sized by its content has none.** A column with no height that
> its parent doesn't stretch — say a `Flex.Column` inside a
> `Flex.Row().Height(32).AlignItems(AlignItems.Center)` — is exactly as tall as
> its children, and `JustifyContent.Center` on it changes nothing; the row's
> `AlignItems` is what centres it. To centre within a size, give the container
> that size: a `Height`, a stretch from its parent, or a `MinHeight` (an auto
> container justifies within its min and max). A scroll view justifies within
> its viewport, so content that fits is centred and content that overflows
> starts at the top. Until 2026-10-05 an auto-sized container justified against
> the space its parent offered and then grew to where its last child ended —
> 24.6px tall around 17.3px of text, with the text at the bottom.

---

## 4. Cross Axis Alignment (AlignItems)

`AlignItems` controls how children are aligned on the cross axis (vertical for
rows, horizontal for columns). The default is `Stretch`.

```csharp
// Vertically center children in a row
var row = Flex.Row(gap: 8)
    .AlignItems(AlignItems.Center)
    .Children(
        Text.New("Small").FontSize(12),
        Text.New("Large").FontSize(24)
    );
```

All values:

| Value | Behavior |
|---|---|
| `Stretch` | Stretch children to fill the cross axis (default) |
| `FlexStart` | Align children to the start of the cross axis |
| `FlexEnd` | Align children to the end of the cross axis |
| `Center` | Center children on the cross axis |
| `Baseline` | Align children along their text baseline (rows only — see below) |

> **A nowrap container aligns its children within its own cross size — min and
> max included.** A `Flex.Row().MinHeight(48).AlignItems(AlignItems.Center)`
> centres its children in the 48px even where nothing stretches it, and a
> `Flex.Column().MinWidth(320)` card stretches its children to 320 (CSS Flexbox
> §9.4 step 8). A `MaxHeight` likewise caps how far `Stretch` stretches them.
> Until 2026-10-05, where the parent didn't force the cross size, the line was
> only as big as the children: they sat along the top (or start) of a box its
> min had made bigger, centred or not.

**Baseline.** In a row, the children set to `Baseline` are placed so the first line of
text in each sits on one baseline — a big number beside its small unit, a label beside the
text in a field, text beside an icon:

```csharp
Flex.Row(gap: 6).AlignItems(AlignItems.Baseline).Children(
    Text.New("42").FontSize(32),
    Text.New("items").FontSize(12));
```

- **Where a child's baseline is.** Text, and controls that draw text (text fields and
  areas, checkbox/radio/toggle labels, dropdowns, number, date and time fields), report
  where they really draw their first line. A container uses its first child's — or, when a
  row inside it aligns by baseline, that row's shared one. Anything else (a box, an image,
  an icon) gets one at the bottom of its border box, as in CSS, so text beside an icon
  sits on the icon's bottom edge.
- **The row grows** when that alignment pushes something below the tallest child: text
  sitting on an icon's bottom hangs its descenders under it, and the row is tall enough to
  hold them. The measure pass knows this, so a parent sizing the row gets the real height.
- **The group sits at the top of the row**; in a row taller than the group (a fixed
  height, or a min height), the space is left below it.
- **In a column it is `FlexStart`**, as CSS does: a column has no baseline across its line.
  Grid items are not baseline-aligned yet (they start-align), and a grid container
  reports no baseline of its own, so it is treated like a box.

---

## 5. Individual Alignment (AlignSelf)

`AlignSelf` overrides the parent's `AlignItems` for a single child. The default
is `Auto`, which inherits the parent's `AlignItems` value.

```csharp
var row = Flex.Row()
    .AlignItems(AlignItems.FlexStart)
    .Height(100)
    .Children(
        Text.New("Top-aligned"),
        Text.New("I stretch").AlignSelf(AlignSelf.Stretch),
        Text.New("Bottom").AlignSelf(AlignSelf.FlexEnd)
    );
```

All values: `Auto`, `FlexStart`, `FlexEnd`, `Center`, `Stretch`, `Baseline`.

---

## 6. Flex Grow and Shrink

`FlexGrow` controls how remaining space is distributed among children. The
default is `0` (do not grow). `FlexShrink` controls how children shrink when
space is insufficient. The default is `1` (allow shrinking). `FlexBasis` sets
the initial size before growing or shrinking.

```csharp
// Sidebar + main content layout
var layout = Flex.Row().Children(
    Box.New().Width(200).FlexShrink(0),          // fixed 200px sidebar
    Box.New().FlexGrow(1)                         // main fills remaining space
);

// Three equal-width columns
var columns = Flex.Row(gap: 16).Children(
    Box.New().FlexGrow(1).FlexBasis(0),
    Box.New().FlexGrow(1).FlexBasis(0),
    Box.New().FlexGrow(1).FlexBasis(0)
);

// 1:2 ratio
var ratio = Flex.Row(gap: 8).Children(
    Box.New().FlexGrow(1),
    Box.New().FlexGrow(2)
);
```

Use `.FlexShrink(0)` on elements that must keep their declared size:

```csharp
var icon = Box.New()
    .Size(24, 24)
    .FlexShrink(0);  // never compress the icon
```

**`FlexShrink(0)` does not stop a label from wrapping.** A child in a tight row is
*measured* under the leftover width before shrink is resolved, and a text element that
may wrap does so during that measurement. A `FlexShrink(0)` parent then faithfully keeps
the wrapped size — narrow and tall — because as far as shrink is concerned nothing was
compressed. A chip, badge or tag that must stay on one line needs both:

```csharp
Flex.Row().FlexShrink(0).Children(
    Text.New(label).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
```

The diagnosis, when a label wraps that should not: dump the ancestor chain with widths
and `FlexShrink` per level — a wrapped label's box is about as wide as the wrapped text,
not the intrinsic single line.

**A one-line label that truncates starts from the room it is offered.** A label with
`MaxLines(1)` (clipped, or with `TextOverflow.Ellipsis`), sized from its text and placed
directly in a row, has a flex base size of its untruncated width capped at the row's
width — CSS's max-content width, clamped — and then grows and shrinks like any other item.
Its untruncated width is measured once and kept until its text or style changes, so a
resize truncates it once a step, at the width it ends up with. Two consequences:

- The base is the room itself, not the truncated text, which ends short of the room by
  up to one character. A row of truncating labels shares its shrink by those bases.
- In a row with no room at all, the label's base is 0 (plus its padding): it is not
  measured as an ellipsis that is wider than the row.

A label inside a wrapper box is measured truncated at the room the wrapper offers it, as
any content is; only the label directly in the row starts from its own width.

**And it can shrink to nothing.** A one-line label that truncates has no width below which
its text breaks — it shows less of it — so its automatic minimum size is 0 (plus its
padding), as CSS gives an item with `overflow: hidden`. When a row must shrink it, it
truncates further instead of stopping at its widest word and drawing the rest over its
neighbours, and a box holding it can shrink past it too: unlike CSS, a wrapper needs no
`MinWidth(0)` for that. A label narrower than its ellipsis draws nothing. To keep a width:

```csharp
Text.New(name).MaxLines(1).TextOverflow(TextOverflow.Ellipsis)
    .MinWidth(Dimension.Px(40));    // truncates, but no narrower than 40px
Text.New("Send").MaxLines(1).FlexShrink(0);   // never truncated by the row
```

A label that wraps (no `MaxLines`, or more than one) keeps its widest word as its floor, and
down a column a one-line label keeps its line's height.

**A button's label keeps its words whole everywhere,** not only in a line that overflows: it is measured
no narrower than its widest word, so a button offered a pixel too little is that pixel too wide, where
it was "Ico" over "n". Other text breaks a word too long for its line, as a path or an address has to.

**A one-line text field shrinks to its empty width, whatever it holds.** A `TextInput` with no
set width is as wide as its value (at least 120 px plus its padding), and a row shrinks it no
narrower than its empty width, as a browser's `<input>` sizes by its `size`, not its value. Its
text then scrolls to the caret inside it. Before 2026-12-13 its floor was its value's width, so a
long value held a row past its container unless the field had `MinWidth(0)`. An edit that changes
the value's width lays the field out again; at a set width, or below its empty width, it does not.

**A margin counts in an item's share of the shrink.** When a row lacks room, each item that
shrinks gives up a share weighted by its `FlexShrink` times its outer size, margins included,
where CSS weighs the flex basis alone. A margin on an item that shrinks therefore makes it give
up more than the same item beside an empty box of the margin's width. An empty column (a cell
with nothing to draw) goes as a margin on a neighbour that does not shrink, or stays a fixed
box. Junction's diff rows found it (plan 17 round 18 step 14): a removed line's empty number
column as the sign's margin had the 16 px sign give up 2.7 px of a row's shortfall where it had
given up 0.8, and the code moved 1.9 px left; on the other number, which never shrinks, the
frames are byte-identical.

The related trap in the other direction is in `TODO.md`'s durable notes: **`FlexGrow(1)`
alone does not mean "take the leftover space"**, because the default `auto` basis sizes
the item to its own content first. `FlexBasis(0)` is what says "start from nothing".

**An item whose content would grow into the room still starts from its content** (2026-11-17).
A row item of auto basis and width that holds a growing child — a row with a spacer, or a
column holding one — was measured at all the room the row offered, so its base was that room:
it came out as wide as the row and pushed a sibling past the end, or squeezed one to nothing.
Its base is now its max-content width, as in CSS, where growing never runs while a box is sized
from its content. So:

```csharp
// "x" sits at the left, "y" right after it: the inner row is as wide as "x".
Flex.Row().Children(
    Flex.Row().FlexShrink(0).Children(Flex.Row().FlexGrow(1), Text.New("x")),
    Text.New("y"))
```

- The item still grows wherever it is given room: stretched in a column, as the root, given a
  `Width`, or growing itself (`FlexGrow(1)` on the item, the usual title-bar right group).
- Two growing items of auto basis now share the free room from their content, not evenly; give
  them `FlexBasis(0)` for an even split.
- The max-content width is worked out without measuring at a width, from labels' lines, empty
  boxes and set widths. Content it cannot tell that way (a scroll view, a grid, a percentage, a
  control that draws its own content) keeps the measurement made before: two panes holding lists
  still split evenly.
- Rows only. A column of auto height with a growing child still fills the height offered.

---

## 7. Wrapping

By default, flex children stay on one line (`NoWrap`). Enable wrapping so
children flow onto new lines when they run out of space.

```csharp
var tags = Flex.Row(gap: 8)
    .FlexWrap(FlexWrap.Wrap)
    .Children(
        Text.New("C#"),
        Text.New("Flexbox"),
        Text.New("Cross-platform"),
        Text.New("Performance")
    );
```

Available values: `NoWrap`, `Wrap`, `WrapReverse`.

When wrapping is enabled, `AlignContent` controls how the wrapped lines are
distributed on the cross axis:

```csharp
var grid = Flex.Row(gap: 8).Height(240)
    .FlexWrap(FlexWrap.Wrap)
    .AlignContent(AlignContent.Center)
    .Children(/* ... */);
```

`AlignContent` values: `FlexStart`, `FlexEnd`, `Center`, `Stretch`,
`SpaceBetween`, `SpaceAround`.

> **`AlignContent` works in the container's own cross size, as `JustifyContent`
> does on the main axis (§3).** A wrapping row with no height that its parent
> doesn't stretch is exactly as tall as its lines and gaps, so no value moves or
> stretches them; give it a `Height`, a stretch, or a `MinHeight` to align them
> in. A nowrap container has one line and `AlignContent` does nothing there, as
> in CSS — use `AlignItems`. `Stretch` shares out what is left after the lines
> *and the gaps between them*. Until 2026-10-05 a content-sized container aligned
> its lines against the space it was offered and then grew to where they ended,
> and `Stretch` grew them to fill that space — in a vertical scroll view, to half
> of `float.MaxValue`.

---

## 8. Fixed and Percentage Sizes

Set explicit sizes with pixel values or percentages. Pixel values can be passed
directly as `float` thanks to an implicit conversion on `Dimension`. Use
`Dimension.Percent()` for percentage-based sizing. The default for both `Width`
and `Height` is `Dimension.Auto`.

```csharp
// Fixed pixel size
var avatar = Box.New().Size(48, 48);

// Percentage width
var half = Box.New().Width(Dimension.Percent(50));

// Mixed
var sidebar = Box.New()
    .Width(300)
    .Height(Dimension.Percent(100));
```

Constrain sizes with `MinWidth`, `MaxWidth`, `MinHeight`, `MaxHeight`:

```csharp
var responsive = Box.New()
    .Width(Dimension.Percent(100))
    .MaxWidth(960)
    .MinHeight(400);
```

The constraint defaults are `Dimension.None` (unconstrained).

A min or max binds the box **and what is laid out inside it**: a column with `MaxWidth(720)`
in a 1400-wide parent is 720 wide, and its children are laid out across 720; text with a
`MaxWidth` wraps at it and is as tall as its wrapped lines. The same holds for a size the
parent forces — a stretched flex item, a scroll view's content — and on both axes.

### Aspect ratio

`AspectRatio(width, height)` (or `AspectRatio(ratio)`, width over height) keeps a box's border
box at a shape: the side left auto follows the one that is known.

```csharp
// A poster as wide as its column, as tall as 2:3 makes it.
Flex.Column(gap: 6).Children(Box.New().AspectRatio(2, 3).Children(artwork), caption)

// A thumbnail 90 tall, as wide as 16:9 makes it.
Box.New().Height(90).AspectRatio(16, 9)

// Three tiles sharing a row, each as tall as it is wide.
Flex.Row(gap: 8).Children(tile.FlexGrow(1).FlexBasis(0).AspectRatio(1), …)
```

- **One side known, the other auto:** the other follows — whether the known side was given,
  stretched by the parent, flexed, or set by a grid cell — within its own min and max.
- **Both known:** the ratio is ignored.
- **Neither:** the width comes from the content, the height from that.
- **Width wins.** A parent stretches a ratio box across, never down: a row does not stretch its
  height, a grid cell gives it its width and puts it at the top. In a column a ratio box of auto
  width and height takes the room the column has, as a block does — nested columns included.
  Given a height, the height decides.
- **In a column that runs short** it keeps its shape and overflows rather than squash: the height
  its width makes is its floor when the column shrinks (as CSS's transferred minimum). A box's
  content can make that floor taller; a picture's (an `Image` or a video given a width, or
  stretched across) cannot: its floor is the height its width makes, never its pixel height, so
  a still made at the display's pixels (1.5 or 2 times its box) stays as tall as its box. That
  floor is for a ratio box that is itself the shrinking item; one inside a wrapper is not seen
  from the wrapper's floor.
- **Pictures** have a shape of their own. An `Image` given only a width is as tall as the picture
  is at that width, and given only a height as wide — as an HTML image is. Given both, or
  neither (stretched across a column), it lays out as it always did and its `Fit` draws it.
  A box's own `AspectRatio` takes precedence.

A virtual list still needs its row heights before it lays the rows out, so a grid of ratio tiles
in a `VirtualListElement` computes its row stride from the cell width as before.

---

## 9. Gap

Gap adds spacing between children without affecting the outer edges. Set it
through the `Flex.Row()`/`Flex.Column()` constructor or the `.Gap()` extension.

```csharp
// Via constructor
var row = Flex.Row(gap: 12).Children(/* ... */);

// Via extension method
var column = Flex.Column()
    .Gap(16)
    .Children(/* ... */);
```

For different horizontal and vertical gaps (useful with wrapping), set `RowGap`
and `ColumnGap` directly on the flex style:

```csharp
var grid = Flex.Row()
    .FlexWrap(FlexWrap.Wrap);
grid.Flex.RowGap = 16;     // vertical gap between wrapped lines
grid.Flex.ColumnGap = 8;   // horizontal gap between items in a line
```

When `RowGap` or `ColumnGap` is `0`, the uniform `Gap` value is used as the
fallback.

---

## 10. Absolute Positioning

Set `Position.Type` to `Absolute` to remove an element from the normal flow. It
is positioned relative to its nearest ancestor that has clipping (overflow
hidden/scroll) or the root. Use `Position.Top`, `Right`, `Bottom`, `Left` to
set offsets. Control stacking order with `Position.ZIndex`.

```csharp
var container = Box.New()
    .Size(Dimension.Percent(100), Dimension.Percent(100));

// Badge in top-right corner
var badge = Box.New().Size(20, 20);
badge.Position.Type = PositionType.Absolute;
badge.Position.Top = 4;
badge.Position.Right = 4;
badge.Position.ZIndex = 10;

container.Children(badge);
```

Position offsets accept `Dimension` values, so percentages work too:

```csharp
var centered = Box.New().Size(200, 100);
centered.Position.Type = PositionType.Absolute;
centered.Position.Top = Dimension.Percent(50);
centered.Position.Left = Dimension.Percent(50);
```

The default position type is `Relative`, which keeps the element in normal flow.

`ZIndex` orders an element among its siblings only: higher is painted later and hit first,
and equal values keep their order in the list. A parent works the order out once and keeps it
until its children change or one of them gets a new `ZIndex` or position type, so a raised
panel or a sticky header costs nothing per frame. Setting `ZIndex` on an element already
shown needs only `MarkPaintDirty()`; the parent sorts again on the next frame.

### Sticky

`Sticky()` (`PositionType.Sticky`) keeps an element in the flow but holds it against an edge
of the nearest scroll view while that has scrolled past it — a section header that stays in
sight while its section scrolls under it.

```csharp
ScrollView.Vertical().Children(Flex.Column(gap: 0).Children(
    sections.Select(s => Flex.Column(gap: 0).Children(
        Text.New(s.Title).Background(Theme.Surface).Sticky(),   // held at the top
        s.Rows))));

footer.Sticky(top: null, bottom: 0);   // held at the bottom until its place scrolls into view
```

- **The inset** is `Top` (or `Bottom`, `Left`, `Right`): how far from the viewport's edge it is
  held. `Sticky(top: 8)` holds it 8 below the top.
- **It never leaves its parent's box,** so give each section its own container: when a section's
  end reaches the header, the header goes with it and the next one takes over. A sticky element
  that is the scroll view's own child is held across everything that scrolls, and a later one
  is drawn over an earlier one.
- **Revealing keeps clear of it:** `ScrollIntoView` and `ScrollRangeIntoView` leave a revealed row
  below a header held at the top, rather than under it.
- **It is drawn over what scrolls under it** — after its siblings at its `ZIndex` — so give it a
  background, or the rows show through.
- **Layout does not move it.** The shift is worked out from the scroll offset whenever it is drawn,
  hit, read by a screen reader or measured (`ScreenBorderBox`), so a popover or tooltip anchored
  to a stuck header opens where the header is.
- Outside a scroll view it stays where it is. Rows of a `VirtualListElement` are not sections, and
  a row off screen is not an element: a virtual list holds its headers with `.StickyRows(…)`
  (ELEMENTS.md, "Rows held at the top"), which keeps the header it holds realized and bounds it by
  the next one.

---

## 11. Overflow

Overflow controls whether content that exceeds an element's bounds is visible,
clipped, or scrollable. Set independently for each axis.

```csharp
// Clip overflow on both axes
var clipped = Box.New().Size(200, 100);
clipped.Box.OverflowX = Overflow.Hidden;
clipped.Box.OverflowY = Overflow.Hidden;
```

Available values: `Visible` (default), `Hidden`, `Scroll`.

`Overflow.Scroll` tells the layout engine to give children unlimited space on
that axis, enabling scrollable content.

### ScrollViewElement

For scrollable regions, use `ScrollViewElement` directly. It sets
`OverflowX = Hidden` and `OverflowY = Scroll` by default, handles scroll
events, and renders scrollbars.

```csharp
var list = ScrollViewElement.New()
    .Width(Dimension.Percent(100))
    .FlexGrow(1)
    .Children(
        Flex.Column(gap: 4).Children(
            Text.New("Row 1"),
            Text.New("Row 2"),
            Text.New("Row 3")
            // ... many more rows
        )
    );
```

**`FlexGrow` on the content inside one grows nothing.** The scroll view measures its child
against an unbounded height — that is what makes scrolling possible — and there is no free
space to grow into there, as in CSS for an indefinite main size. A growing item down the
scrolling axis keeps its content's size, or its basis where that is more: `FlexBasis(0)` does
not make it 0 (2026-12-04). Until then it took all of the unbounded space, near
`float.MaxValue`, and a scroll view that had to shrink to fit came out 0 px tall. A container
with a set height inside the scroll view is bounded again, and its items grow in it. To fill
the viewport, give `FlexGrow(1)` to the *scroll view*:

```csharp
var scroll = ScrollView.Vertical().FlexGrow(1);      // the viewport grows
scroll.AddChild(Flex.Column(gap: 24).Padding(24));   // the content does not
```

Configure scrollbar appearance:

```csharp
var scroll = ScrollViewElement.New();
scroll.ScrollSpeed = 60f;
scroll.ScrollbarWidth = 8f;
scroll.ScrollbarColor = new Color(128, 128, 128, 80);
scroll.ScrollbarThumbColor = new Color(128, 128, 128, 200);
scroll.ShowScrollbarX = true;  // enable horizontal scrollbar
```

### A virtual list is sized by its parent, never by its rows

A parent measures a `VirtualListElement` as a leaf: its own width and height (set, min, max),
padding and border, and nothing of the rows it has realized, which are only the ones its
viewport shows. So size it from outside: in a column give it `FlexGrow(1)` or a height, and let
the column stretch it across or give it a width. A box sized from its content around a list (a
dialog card, a popup, an item in a row aligned to the start) is as big as its other children:
give the list a height there, as the command palette and Vesper's Find do, and a width or a
width-setting parent if the rows should decide nothing.

Until 2026-11-19 a parent measured the list through its realized rows, as a column: a box sized
from its content took the widest row, and the spacer above the rows (as tall as the rows
scrolled past), at the first layout after they were made, so its size moved as rows scrolled
in. It also laid every visible row out again at each width a flex ancestor measured the list at
(Junction's diff lines at four widths a resize step, three never drawn), though the list lays
its rows out at its own width.

### Nesting scroll views

**The wheel is shared out along the path.** A scroll view takes the axes it can move on
and leaves the rest to the scroll views around it, so a horizontal strip inside a vertical
page scrolls sideways and lets the vertical wheel through to the page, and a list at the end
of its range hands the next gesture to the page. A *gesture* — one spin of the wheel, a
swipe and its inertia — stays with the scroller its first event moved, for as long as the
events keep coming (less than 300 ms apart) and the pointer stays over it: a flick that
reaches the end of a list stops there rather than carrying on with the page, and a page
being scrolled is not taken over by a list that arrives under the pointer. Browsers do the
same and call it latching. Shift turns a vertical wheel sideways. A wheel over an overlay
belongs to the overlay.

A **horizontal** view (`ScrollView.Horizontal()`, or `VerticalWheelScrollsSideways` set)
also turns a plain vertical wheel sideways — a list in Windows' list mode moves through its
columns that way, and a mouse without a tilt wheel has no other way there short of Shift. It
defers to the page: while a scroll view around it can still move the way the wheel turned,
the wheel is the page's, so a strip on its way past keeps the page scrolling. Only when
nothing around can — the strip fills its pane, or the page is already at its end — does the
strip take it.

To take part from your own code — something that scrolls or changes a value on the wheel —
follow the same three steps the built-in elements do:

```csharp
el.On<ScrollEvent>(e =>
{
    var self = e.CurrentTarget;               // never the captured element: a rebuild detaches it
    if (!e.IsFor(self)) return;               // a gesture that belongs to another scroller
    float dy = e.RemainingDeltaY;             // 0 once something nearer the pointer used it
    if (dy == 0) return;
    bool moved = MyScroll(dy);
    e.Consume(self, movedX: false, movedY: moved);   // what you used; the rest goes on
});
```

Don't set `StopPropagation` on a wheel event: in this framework it also ends the element's
remaining handlers, which is what used to keep an app's own wheel handler on a scroll view
from ever running.

A `VirtualListElement` scrolls sideways itself in two cases: rows wider than the viewport
(`.RowWidth(w)`), and items laid out in columns (`.Flow(ListFlow.Columns, width)`, a file
manager's Brief view); see [ELEMENTS.md — Sideways: columns and wide rows](ELEMENTS.md). A
header that must scroll sideways with wide rows is the list's own (`.Header(element)`), moved by
the same offset, never one kept in step from `UserScrolled`, which only the user's input raises. What
the list cannot do on its own is pan one cell of a row while fixed gutters beside it stay put.

The pattern for that, used by the wide lists in the apps that pan beside gutters (a
side-by-side diff, a file viewer): keep **one vertical scroll view**, hold the horizontal offset as app state
in a `HorizontalPan`, and apply it as **margins on the content inside a cell with
`OverflowX(Overflow.Hidden)`**, which is what `HorizontalPan.Cell(content)` builds: left
`-Offset`, right `Offset - MaxOffset`. Cross-axis stretch computes the forced width as
`crossSize - margin.Horizontal`, so the content is as wide as the cell plus `MaxOffset` at
every offset, and the left margin shifts it: text genuinely arrives from the right rather
than leaving a hole, and a long line runs to the cell's edge under any right padding of the
content's own. Fixed columns beside the cell (line-number gutters) stay frozen, and several
cells sharing one pan stay aligned.

```csharp
_pan = new HorizontalPan(MarkDirty);                      // once; runs only when no cell is in a tree
_pan.ContentWidth = HorizontalPan.MeasureWidest(lines, fontSize, fontFamily);

// per row, inside the vertical list:
_pan.Cell(Text.New(line).MaxLines(1).TextOverflow(TextOverflow.Clip))

// on the list:
list.ScrollSidewaysWith(_pan);                             // the wheel's and autoscroll's sideways motion
list.On<KeyDownEvent>(e => _pan.HandleKey(e));
```

**A step moves the cells; it does not build.** Whatever moves the offset or `MaxOffset` (a key,
the wheel, the scrollbar, the autoscroll, `PanTo`, `Reset`, or a `ViewportWidth` or
`ContentWidth`) gives the content of every cell `Cell` made that is still in a tree its new
margins and lays it out again, and the scrollbar's thumb follows. The `onChanged` callback runs
only when no cell is in a tree, for an owner that places its content from `Offset` itself. So
**keep the offset out of anything a row is made from**: a row-shape key or a cache that holds
`Offset` makes every row again on each step, which is the cost the pan exists to avoid. Until
plan 17 round 21 a step called `onChanged`, the owner built, and the rows on screen were made
again at the new offset: about 250 KB a step in Junction's diff and 300 KB in Vesper
Commander's reader, against 5–14 KB to move the cells (headless).

**A step changes no width.** The content keeps the cell's width plus `MaxOffset`, so a step's
layout finds its text measured and drawn at that width already: nothing is shaped or laid out
again, and a step costs about 0.1 KB. Until plan 17 round 22 the content was the cell's width
plus the offset, and every line on screen was laid out again at each step: 4–51 KB headless,
24–66 KB in real windows on long lines. The price is that every row draws its whole line, which
the cell clips: up to five times the glyphs a frame on lines of 800–1,700 characters. In a real
window a pan frame on such lines cost about the same or less (median 0.85–1.33 ms a frame
against 0.96–1.79 ms before); a CPU raster (headless) pays up to 0.9 ms more for 34,000
glyphs. A panned label's box runs past the cell's right edge by `MaxOffset - Offset`, as it
runs past the left edge by `Offset`; its accessible rectangle is cut to the cell, which hides
the rest, so a reader's highlight and click stay on what is drawn.

`ScrollSidewaysWith` is what makes the list's sideways axis the pan's: a trackpad's
sideways swipe, Shift+wheel and middle-click autoscroll all go there. Keys are still the
app's to route. `_pan.Scrollbar(track, thumb, border)` builds a draggable bar under the
list. (`_pan.HandleScroll(e)` exists for a pan whose content is not a scroll view's.)

**Give the pan its viewport after the layout, not only in `Build()`.** `ViewportWidth` is a
laid-out width, and a build runs before the layout of its frame: a width read there is the
frame before's, the window's at the first build, and a window resize or a pane beside it
dragged lays out again with no build at all. Junction's diff set it only in its build, and
the sideways wheel stopped short of the end of the longest line (361 of 963 px at the start)
with a thumb the size it was built at. Read the width from the laid-out element after the
frame (`Window.RequestPostFrameCallback`, asked for after a build and on `Window.Resized`)
and assign it then: with the scrollbar on screen, its thumb takes the new size and place with
no build. Or listen with `.OnLayoutChanged` on the element whose width it is: the handler
hears the width after the layout of the frame that changed it, and what it assigns is laid
out before that frame is drawn (ELEMENTS.md, Events). Build again only for what the build itself shows: the scrollbar coming or going
(`CanPan`). An `Offset` a wider viewport clamps (or a narrower one gives back) moves the cells
with no build. Decide "the scrollbar is on screen" from what your last build chose, not from
`ScrollbarElement`: a build that drops the scrollbar reconciles the next sibling into its place,
and the old element stays in the tree (Vesper Commander read it so until plan 17 round 21, and
kept a narrowed view with no scrollbar). Vesper Commander's unwrapped reader and compare view also set it
only in the build until plan 17 round 21: widened with a line at its far right, the view kept
its offset, the line's end short of the column's with empty space after it, and narrowed again
after a build, the pan stopped short of the line's end. A build from a handler of
`LayoutChangedEvent` runs at once and is laid out in the same frame, so even that correction
draws one frame, though it lays out the old cells at the new width first.

A width read after the frame reaches the screen a frame late, though: that frame drew the old
thumb, and the follow draws a second one. Junction's diff drew every size change twice that
way (plan 17 round 12). Where you know how the width moves before the layout — a column that
takes the window's slack moves by what the window gained or lost — give the pan that width in
the `Window.Resized` handler as well, from the width the column was last laid out at and the
window's width then (Junction's `LeadDiffWidth`), and keep the read after the frame as the
check: it finds nothing to move when the guess was right, and corrects it a frame later when
it was not. The same goes for anything a build measures at a laid-out width, such as
wrapped rows whose heights a virtual list is handed: give the build the led width, or each
size change builds and draws twice and its first frame shows the old width's heights (Vesper
Commander's wrapped viewer and diff until plan 17 round 13, `LeadBodyWidth`, which since round
21 also leads the unwrapped views' pan, `LeadPanWidth`). A pane
splitter beside such a column leads it the same way, by what the pane beside it gave up.
Then build only what reads the width: a resize that crosses no breakpoint and changes no scale
builds the view that measures at it, not the chrome around it, and one that leaves the width
alone builds nothing (Junction's wrapped diff until plan 17 round 14, `LeadWrappedDiffWidth`:
two builds and two frames a step, the chrome in one, down to one view build and one frame).

**A width that no row reads keeps the rows.** A wrapped line reads no width but the column it
is laid out in, so a width change moves how tall such rows are and nothing they show. Keep the
rows on screen (no `InvalidateRows`) and give the list the new heights: a new `RowHeights`
delegate from a build, or `InvalidateHeights` when the arrays the delegate reads were measured
again. The list forces each kept row to its new height. When nothing else a build makes reads
the width either, measure the heights in the `Window.Resized` handler at the led width and build
nothing: a height-only step then measures nothing at all. Vesper Commander's wrapped reader and
compare view built the whole window and made every row on screen again on each step until plan
17 round 15 (`FitWrappedRowsInPlace`): 281 → 24 KB a 4 px step of the reader over a
1,000-line file, 62 → 2 KB a height-only step, with byte-identical frames. Junction's wrapped diff
and a review's cards built the view on each step of a resize, and of a drag of the file list's
splitter beside them, until plan 17 round 16 (`FitWrappedDiffInPlace`): 105 → 48 KB a 6 px step of
a Commit view, 164 → 126 KB of a Changes view. Check the lead in the
list's `.OnLayoutChanged`, not after the frame: the handler hears the width the frame laid the
list out at, measures again when the lead was wrong and calls `InvalidateHeights`, and that frame
draws the right heights. A check after the frame drew the wrong ones and built again. A row that carries
the width it was made at must be given the new one, or a kept row lays out unlike a new one:
Junction's wrapped code labels have the code width as their flex basis, and with the old basis a
shrinking label stops at its min-content width, so a line of one unbreakable token stayed as wide
as the old column (`RebaseCodeLabels`, plan 17 round 15: 279 → 153 KB a 4 px step of a Commit
view).

**Measure at a width once the element has one.** A build that makes a new list cannot read the
list's width: it has no box yet, and what is at hand is a guess, the window's width or the box an
earlier list had somewhere else. Rows measured at a guess are measured again at the width laid out,
and the frame between draws the guessed heights. Leave them unmeasured in that build and measure
them in the list's `.OnLayoutChanged`, which hears the first box after the frame's layout and
before it is drawn: a virtual list makes its rows when it is drawn, so none is made at a wrong
height. Hold a reveal asked for meanwhile (a row's top needs the heights above it) until the
handler has measured. A list that replaces one in the same place (the next file of a commit) can
read the width of the one it replaces. Junction's first wrapped Commit view measured its rows at
the window's 1,318 px, drew them, then built and measured again at the 808 px laid out (plan 17
round 16: 7 builds, 3 frames, 401 line measures → 3, 2 and 201). Add the handler only where a
width is measured: the first listener turns the framework's layout watching on for the rest of the
process, a check for each box a layout writes and each element a build removes.

---

**A rounded box clips round.** `Overflow.Hidden` on a box with a corner radius cuts its
children to the rounded shape, the way `overflow: hidden` does with a `border-radius` — so
an image inside a circular avatar is a circle, and artwork filling a rounded card follows
the card's corners instead of squaring them off. Without `Hidden` nothing is clipped at
all, rounded or not.

## 12. Outline, not a conditional border

A common bug: selecting a tab or a swatch makes its neighbours shift, because the
selected state adds a border and the border takes space. Reaching for `box-sizing:
border-box` does not help, and HultUI is already border-box: a declared `Width()` *is*
the border box and padding and border eat inward. That only helps an element with a
declared size. With no declared width, both box models give `content + padding +
border`, so a border added in one state still grows the box and shoves every sibling
along.

Use **`Outline(width, color, offset)`** instead: a ring drawn outside the border box that
layout never reads. `offset: -width` puts it exactly where the border would have been;
use that where elements touch, since a ring at offset 0 is painted over by the next
sibling.

```csharp
Box.New()
    .Outline(selected ? 2f : 0f, accent, offset: -2f)   // width 0 draws nothing
```

When a size *is* declared, border-box fixes the outer size but the content box still
shrinks by the border width, so the text inside still moves. The complete fix for that
half is a transparent border in the unselected state: layout reads `BorderWidth`
regardless of colour, and a fully transparent border is not drawn.

When testing that a state change is layout-neutral, the fixture must be
**content-sized**: with declared widths, border-box hides exactly the problem the test
exists to catch.

---

## Putting It Together

A typical layout combining several concepts:

```csharp
var app = Flex.Column().Size(Dimension.Percent(100), Dimension.Percent(100)).Children(

    // Header
    Flex.Row(gap: 12)
        .Padding(new Thickness(8, 16))
        .AlignItems(AlignItems.Center)
        .Background(new Color(30, 30, 30))
        .Children(
            Text.New("HultUI App").FontSize(18).FontWeight(FontWeight.Bold),
            Box.New().FlexGrow(1),  // spacer
            Text.New("Settings")
        ),

    // Body: sidebar + content
    Flex.Row().FlexGrow(1).Children(

        // Sidebar
        Flex.Column(gap: 8)
            .Width(220)
            .FlexShrink(0)
            .Padding(12)
            .Children(
                Text.New("Home"),
                Text.New("Projects"),
                Text.New("Settings")
            ),

        // Scrollable content area
        ScrollViewElement.New()
            .FlexGrow(1)
            .Padding(16)
            .Children(
                Flex.Column(gap: 12).Children(
                    Text.New("Welcome").FontSize(24),
                    Text.New("Content goes here.")
                )
            )
    )
);
```
