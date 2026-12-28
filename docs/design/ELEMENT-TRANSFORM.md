# Finishing the element transform — design note

**Status (2026-12-19): built (plan 23 step 3), branch `claude/plan-23-element-transform`.**
Approved by the user with the recommended answers (§7). §1–§6 are the design as approved; §8 says
what was built, where it differs from the design, and what is left.

**Plan 23 assumed Core had no element transform. It has one.** `Element.Transform`
(`Transform2D`, commit b39d1904) already scales, rotates and moves an element and its subtree, and
drawing, hit testing and pointer positions follow it. What a zoomable diagram needs is the rest of
the framework to follow it too. This note is about that, so the plan's step 3 shrinks from L to M.

## 1. What exists

- **`Transform2D`** (`src/HultUI.Core/Primitives/Transform2D.cs`): rotation in degrees, scale X
  and Y, then a translation. Rotation and scale pivot on the element's centre.
- **Fluent:** `.Transform(t)`, `.Rotate(deg)`, `.Scale(s)`, `.Scale(x, y)`, `.TranslateBy(dx, dy)`
  (`ElementExtensions.cs`).
- **Drawing** (`ElementRenderer`): the matrix is concatenated before the element draws, and
  culling is turned off for the whole subtree because the screen-aligned cull rectangle no longer
  bounds it. Opacity groups and `TreePaintBounds` map through it.
- **Hit testing** (`HitTester`): the point is mapped back through every ancestor's inverse.
- **Pointer positions:** `LocalPosition` is in the element's own layout units, transforms undone
  (ELEMENTS.md, "Positions inside a transformed subtree"); `HitTester.ToElementSpace` does the same
  for any point.
- **Animation:** `Lerp.Transform` interpolates two transforms, so `Animate.Value(a, b,
  Lerp.Transform, t => el.Transform = t)` tweens one.
- **Focus rings** are drawn by each element's own outline inside its transform, so they follow it.

## 2. What does not follow it (read from the code, 2026-12-18)

| Where | What happens under a transform | Who notices |
|---|---|---|
| `Element.ScreenBorderBox`, `ScreenContentBox`, `WindowBorderBox` | Scroll offsets and sticky shifts only: the box is where the element would be unscaled | a dropdown or popover opened from a node in a zoomed diagram opens at the wrong place and size; headless clicks and `LayoutProbe` aim at the wrong point |
| `FocusTraversal` directional moves | Reads `WindowBorderBox`, so it compares unscaled boxes | arrow keys between diagram nodes pick the wrong neighbour |
| `AccessibilityTreeBuilder` | No reference to `Transform` at all: nodes report layout boxes | a screen reader's highlight, UIA's bounding rectangle and clickable point, and "offscreen" are wrong for every node in a zoomed view |
| `ElementRenderer` culling | Off for the whole subtree under any transform | a diagram zoomed in on 20 of its 500 nodes draws all 500 every frame |
| Reveal (Tab scrolls the focus into view, PR #85) | Walks up to scroll views and computes in layout space | Tab to a node off-screen in a panned diagram does not bring it into view |

## 3. The changes

### 3.1 One accumulated transform per element

`Element` gets an internal `ScreenTransform`: the product of every ancestor's transform and its
own, or null when there are none (almost always). It is computed by walking up, as
`StickyShiftWithAncestors` is, and costs one null check per ancestor when nothing is transformed.

- `ScreenBorderBox` and `ScreenContentBox` map their box through it when it is not null. With a
  rotation the result is the rotated box's axis-aligned bounds.
- `WindowBorderBox` follows, being built on `ScreenBorderBox`, so popovers, dropdowns, tooltips,
  the command palette, `FocusTraversal` and the headless driver need no change of their own.

### 3.2 The accessibility walk

Plan 17 kept the walk's `Place` to four floats copied per element, and put overflow clipping in a
thread-static (`t_cut`) that only changes where an element hides its overflow. A transform follows
the same pattern:

- a thread-static `t_transform` (a `Matrix3x2?`), set on entering an element with a transform and
  restored on leaving it;
- `Place.Kept(box)` maps the box through it when it is set, before the cut;
- `Place` stays four floats, so an element without a transform copies what it copies today.

**Three paths must give the same rectangles** (plan 17's session pointed this out, 2026-12-18):

- the full build (`AccessibilityTreeBuilder.cs`);
- the refresh after layout (`AccessibilityTreeBuilder.Refresh.cs`, `MatchChild` and friends);
- the patch of a composite list's open rows when focus moves into one (`Window.TryPatchA11yOpenRows`,
  `BuildOpenRow` and `RowsPlace` in the builder, 3ba2405f).

Each enters a transformed element through `Inside` today, so setting and restoring `t_transform`
there covers all three. A test builds a scaled subtree each way and compares the rectangles.

The perf suite's accessibility scenarios must show no change (§5).

### 3.3 Culling through scale and translation

A transform with no rotation keeps a rectangle a rectangle, so the cull rectangle can be mapped
back through its inverse and culling stays on. Only a rotation (anything with `RotationDegrees !=
0`) turns culling off for the subtree, as now. A diagram's camera never rotates.

### 3.4 Reveal

A new interface, for an element that brings its descendants into view in its own way:

```csharp
public interface IRevealHost
{
    /// Brings <paramref name="box"/>, in this element's own layout space, into view. True when handled.
    bool Reveal(Element target, Rect box);
}
```

The reveal walk (focus moves, `ScrollRangeIntoView` for assistive technology's
`ScrollIntoView`) asks the nearest ancestor that implements it before the scroll views above it.
`DiagramSurface` implements it by panning its camera (DIAGRAMS.md §4). Nothing else in Core needs
it.

### 3.5 Not changed

`Transform2D`'s shape, the fluent calls and the centre pivot. The diagram camera computes the
translation that makes "scale about the centre, then move" equal "scale about the pointer"; no
second pivot is needed in Core.

## 4. Text and images under scale

Skia scales glyph outlines, so text stays sharp at any scale on both the raster and GPU surfaces.
Two things to measure in the build, at 0.25×, 0.5×, 0.8× and 2.5×:

- the glyph cache: a continuously animating scale must not create a new cache entry per frame;
- images: plan 17's whole-pixel rule (`FrameOnWholePixels`) applies only while the canvas "moves
  and scales evenly" at its own size. Under a camera scale it does not apply, which is right.

## 5. Tests and the perf gate

- **Headless tests** (docs/HEADLESS.md), each at 1.0 and 1.5 window scale:
  - a popover opened from a button inside `.Scale(0.5f)` opens below the drawn button;
  - `ScreenBorderBox` of a scaled, a scaled-and-moved and a rotated element;
  - arrow-key focus moves between four buttons in a scaled 2 × 2 grid;
  - the accessibility tree's bounding rectangles inside a scaled subtree (and an offscreen node);
  - culling: with the frame tracer, a scaled-up subtree of 200 boxes draws only the visible ones;
    a rotated one still draws all;
  - Tab to a button an `IRevealHost` keeps out of view calls its `Reveal`.
- **Perf gate:** a perf-suite capture before and after, compared with `--compare`. Scenes without
  a transform (all of today's scenarios) must not move. Plan 17's allocation tests must stay at
  zero.

## 6. Size

**M.** Six places, each small, and the accessibility walk is the delicate one. The perf gate is
the main cost.

## 7. Decisions (the user, 2026-12-19)

1. **Rotated boxes:** `ScreenBorderBox` reports the axis-aligned bounds of the rotated rectangle,
   as browsers' `getBoundingClientRect` does.
2. **`IRevealHost`,** not a focus watcher in `DiagramSurface`, so reveal for assistive technology
   works too.
3. **`ScreenTransform` stays internal.** It can be made public later if an app needs to place
   things over a zoomed view itself.

## 8. As built (2026-12-19)

**`Element.ScreenTransform`** (internal) is the whole map from layout space to screen, not only the
product of transforms: walking up from the element, its own transform, then its sticky shift, then
its parent's scroll offset when the parent is a scroll view, as drawing applies them. Null when no
element on the way has a transform, so untransformed elements keep their old path. A scroll view
inside a scaled subtree needs this: its offset is drawn scaled. `HasTransform` caches
"has a non-identity transform"; `TransformMatrix` is the element's own matrix about its centre.

- **Boxes:** `ScreenBorderBox` and `ScreenContentBox` map the layout box through it (the
  axis-aligned bounds of the four corners), so `WindowBorderBox`, popovers, `FocusTraversal` and
  the headless driver follow with no change of their own.
- **Pointer:** `PointerToLayout` inverts it, so `LocalPosition` and a text field's caret click
  are right inside a transformed subtree, with scroll views in it too. `LocalPosition` no longer
  calls `HitTester.ToElementSpace`, which undoes transforms alone.
- **The setter** marks paint dirty and tells readers the bounding rectangle changed (on the
  coalesced layout refresh, only while a bridge listens).

**Accessibility walk.** A thread-static `t_frame` holds the screen matrix and the scroll offsets
above the innermost transform; `Place` stays four floats. It is entered where an element's own
box first needs it — `BuildChild`, `MatchChild` (split into `MatchFramed` and `MatchPlaced`, so
the untransformed path is the old body), `RowsPlace` and the roots — not in `Inside` as §3.2
planned: `Inside` places only the children, and the transformed element's own node needs its
transform too. Inside a frame a node's `UnscrolledRect` is its drawn box plus the scroll above
it, so `BoundingRect = UnscrolledRect − ScrollAbove()` holds as before. A content source's items
(`IAccessibleContentSource`) are scaled per axis by the matrix's column lengths.

**Culling stays on under rotation too**, unlike §3.3: the cull rectangle is taken back through the
inverse and its axis-aligned bounds used. That is a superset of what is visible, so a rotated
subtree draws a few boxes near the corners it need not, and never misses one. Only a matrix that
cannot be inverted (a zero scale) turns culling off.

**Hit testing** needed nothing but the cached flag: the point meets the parent's clip in the
parent's space before the transform is undone, which already cuts a zoomed node off where its
box around it cuts it.

**Reveal.** `IRevealHost` is in Core (`src/HultUI.Core/Elements/IRevealHost.cs`).
`Window.RevealInScrollViews` (focus moves) and `AccessibilityActionRouter.ScrollElementIntoView`
(a reader's ScrollIntoView) map the target's box through each transform on the way up and ask the
nearest host; a host that returns true is then revealed by the scroll views above it. The reader's
walk still ignores sticky shifts, as before.

**§4 measured.** 240 frames of 30 dense text rows from 0.5× to 4×, turning: 3,630 blobs on the
first frame and none after (the context keys blobs by text and font, not the matrix), and Skia's
glyph cache at 1,872 of its 2,048 KiB budget
(`BlobWorkingSetTests.TextUnderAnAnimatingScale_MakesNoBlobsAfterItsFirstFrame`). Images: no
change, as §4 said.

**Tests.**

- `tests/HultUI.Headless.Tests/ElementTransformTests.cs` (17): `ScreenBorderBox` scaled, scaled
  and moved, rotated; the driver's click and the caret; a popover from a half-scale button;
  arrow keys across a scaled, moved grid; a zoomed node cut by its clip; culling scaled and
  rotated; reader rectangles and offscreen in a scrolled, scaled view; an open-row patch in a
  scaled list; Tab and a reader's ScrollIntoView asking an `IRevealHost`; Tab into a scaled
  subtree in a scroll view. Those with window scale run at 1.0 and 1.5.
- `A11yLayoutRefreshInPlaceTests`: scenes "a scaled subtree in a scroll view" and "a rotated
  subtree" check the refresh against a build, on the recording, AT-SPI and UIA bridges.

**Perf gate.** Passed 2026-12-20: `scripts/perf/step-ab.ps1` against 9c53d7b2, 2 pairs, Jit.
Neither pair has a row slower or faster past ±10 % (min and median), and no shaper calls moved.
Pair 1's two allocation moves (the rich text editor in a VirtualList row, 2.0→2.9 and
2.4→3.3 KB) show up in the before-vs-before A/A too, so they are noise. `paint/tiles transform +
opacity` stays flat (min 0.949→0.961 ms, median 0.995→0.985 ms). Captures:
`samples/HultUI.Samples.PerfSuite/captures/2026-12-20-36fcaa62-element-transform-*.json`.
The full Core (5,513), Skia (563) and Headless (2,658) suites pass in Release.

**Known limits.**

- A list that serves its items to readers on demand (past `MaxEagerVirtualItems`, 2,000) places
  them by unscaled offsets from its node's viewport (`AccessibilityNode.TryGetServedItemBox`), so
  under a scale those items' boxes are off. Realized rows and eager lists are right.
- Content-source items under a rotation or mirror are placed by scale alone: approximate.
- Under a transform, scrolling a scroll view inside it changes its descendants' `UnscrolledRect`
  (the scroll is drawn scaled); the refresh walks that view's subtree, so readers stay right.
- Popovers and the like open against the axis-aligned bounds of a rotated anchor.
