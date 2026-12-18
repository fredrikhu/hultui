# Finishing the element transform — design note

**Status (2026-12-18): draft for the user's approval.** Plan 23 §5.2, step 1. Nothing is built.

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

## 7. Questions for the user

1. **Rotated boxes:** report the axis-aligned bounds of the rotated rectangle from
   `ScreenBorderBox` (recommended; what browsers' `getBoundingClientRect` does), or leave rotation
   out of the screen boxes?
2. **`IRevealHost`** as above, or let `DiagramSurface` watch focus changes itself? Recommended: the
   interface. Reveal for assistive technology then works too, which a focus watcher would miss.
3. **`ScreenTransform` internal** (recommended), or public for apps that place things over a
   zoomed view themselves?
