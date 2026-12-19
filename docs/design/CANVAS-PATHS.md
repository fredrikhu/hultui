# Canvas paths, strokes and gradient fills — design note

**Status (2026-12-19): approved by the user, with the recommended answers (§6), and built
(plan 23 step 2). §7 says what the build settled.** Plan 23 §5.1.
Charts (`docs/design/CHARTS.md`) and diagrams (`docs/design/DIAGRAMS.md`) draw with it; any app's
`Canvas.New(...)` callback gets it too.

## 1. What is missing today

`ICanvasDrawingContext` (`src/HultUI.Core/Rendering/ICanvasDrawingContext.cs`) draws rectangles,
rounded rectangles, circles, lines, polylines, polygons, images and text, with a clip and a
transform stack. What a chart or a diagram also needs:

| Need | Today | Example |
|---|---|---|
| A curve through chosen control points | `DrawBezier(from, to)` only: a fixed vertical S between two points | a diagram edge from MSAGL's router, a smoothed line series |
| A closed shape with curves, filled | `FillPolygon` (straight edges) | an area chart's band, a rounded flame-graph frame, an arrowhead with a notch |
| Dashed or dotted lines | none on a canvas (borders have `BorderStyle.Dashed`) | chart grid lines, a "calls" vs "uses" edge, a selection marquee |
| Caps and joins | butt caps on lines, round joins on polylines, fixed | a thick line series ending round, a mitred arrow |
| A gradient fill on a canvas shape | `IRenderContext.DrawGradientRect` exists for elements, not for a canvas | an area chart fading to transparent |
| "Is the pointer on this curve?" | nothing | hovering an edge or a line series |

## 2. The API

All new types go in `HultUI.Core.Rendering` (no dependency is added to Core).

### 2.1 `CanvasPath`

```csharp
public sealed class CanvasPath
{
    public CanvasPath();

    public CanvasPath MoveTo(Point p);
    public CanvasPath LineTo(Point p);
    public CanvasPath QuadTo(Point control, Point end);
    public CanvasPath CubicTo(Point control1, Point control2, Point end);
    /// SVG's elliptical arc: from the current point to end.
    public CanvasPath ArcTo(Point end, float radiusX, float radiusY, float rotationDegrees,
                            bool largeArc, bool clockwise);
    public CanvasPath Close();

    public CanvasPath AddRect(Rect rect);
    public CanvasPath AddRoundedRect(Rect rect, CornerRadius radius);
    public CanvasPath AddEllipse(Rect bounds);
    public CanvasPath AddPolyline(ReadOnlySpan<Point> points, bool close = false);

    public PathFillRule FillRule { get; set; }   // NonZero (default) or EvenOdd
    public bool IsEmpty { get; }
    public Rect Bounds { get; }                  // tight: curves' extremes, not their control points

    public void Clear();                         // keeps its storage, for a path rebuilt each frame

    // Geometry for hit testing (§2.4); work on a flattened copy cached until the next edit.
    public bool Contains(Point p);
    public float DistanceTo(Point p);
    public Point PointAt(float fraction);        // along its length: labels on an edge, animation
    public float Length { get; }
}
```

- **Plain managed data.** A path is a list of commands in Core. The renderer turns it into its own
  native path. Core stays free of Skia, and the headless recorder can record a path as it is.
- **Built once, drawn many times.** The Skia context keeps the native path it made for a
  `CanvasPath`, keyed by the path and an edit counter, so a path rebuilt only when its data changes
  (a diagram edge, a chart's series) is converted once. A path rebuilt every frame should be one
  path object, `Clear()`ed and refilled: no allocation once its list has grown.
- **Coordinates** are the canvas's own, as for every other call.

### 2.2 `StrokeStyle`

```csharp
public enum LineCap : byte { Butt, Round, Square }
public enum LineJoin : byte { Miter, Round, Bevel }

public readonly record struct StrokeStyle(float Width)
{
    public LineCap Cap { get; init; }            // Butt
    public LineJoin Join { get; init; }          // Miter
    public float MiterLimit { get; init; }       // 4, as SVG
    public float[]? Dashes { get; init; }        // on, off, on, off… in canvas units; null = solid
    public float DashOffset { get; init; }

    public static StrokeStyle Dashed(float width, float on, float off);
    public static StrokeStyle Dotted(float width);  // round caps, on = 0, off = 2 × width
}
```

`Dashes` is not copied. Keep one array per style, as with any buffer handed to the renderer.

### 2.3 New members on `ICanvasDrawingContext`

As with the members already after `DrawText`, each has a default, so a context that only records or
measures need not implement it. The Skia context implements all of them.

```csharp
void FillPath(CanvasPath path, Color fill) { }
void FillPath(CanvasPath path, Gradient fill, Rect? box = null) { }      // box: path.Bounds
void StrokePath(CanvasPath path, Color color, in StrokeStyle stroke) { }
void DrawLine(Point from, Point to, Color color, in StrokeStyle stroke)  // dashes, caps
    => DrawLine(from, to, color, stroke.Width);
void FillRect(Rect rect, Gradient fill) { }
```

- **Gradients** reuse `HultUI.Core.Primitives.Gradient` (linear by angle, or radial), laid over
  `box` as an element's gradient background is laid over its box.
- **Pixel snapping:** none for paths, the same rule as for polygons and polylines (ELEMENTS.md §7,
  "Pixel snapping"). An axis-aligned `DrawLine` with a `StrokeStyle` snaps as `DrawLine` does
  today, so a chart's dashed grid line stays one device pixel wide.
- **Zero-width or fully transparent** strokes and fills draw nothing, as today.

### 2.4 Hit testing

`CanvasPath.Contains` (fill rule honoured) and `CanvasPath.DistanceTo` (to the outline) work on a
flattened copy of the path: curves become line segments within 0.25 canvas units, cached until the
next edit. This is what a diagram needs for "the pointer is within 4 px of this edge" and a chart
for "nearest line series". A canvas's pointer events already arrive in its own coordinates
(`LocalPosition`, with element transforms undone, ELEMENTS.md "Positions inside a transformed
subtree"), so no mapping is needed. A spatial index for thousands of shapes is the caller's job
(the diagram package keeps one, DIAGRAMS.md §5).

## 3. What changes where

| Where | Change |
|---|---|
| `HultUI.Core/Rendering` | `CanvasPath`, `PathFillRule`, `StrokeStyle`, `LineCap`, `LineJoin`; the five members above; flattening and the geometry functions |
| `HultUI.Rendering.Skia/SkiaCanvasDrawingContext.cs` | The members: `SKPath` from the commands (through the existing `NativePath` route), `SKPathEffect.CreateDash` for dashes (one effect cached per dash array), `SKShader` gradients as backgrounds make them |
| `HultUI.Headless/Recording/RecordingCanvasContext.cs` | Records the new calls, with the path's commands, so a headless test can assert what a chart drew |
| `docs/ELEMENTS.md` §7 (CanvasElement) | The new calls in the table, an area-chart example, the snapping rule above |

The renderer's `IRenderContext` does not change. Charts and diagrams draw through canvases.

## 4. Tests

- **Golden images** (docs/HEADLESS.md: pinned DejaVu, text as outlines, `HULTUI_UPDATE_GOLDENS`)
  at scale 1.0 and 1.5: a cubic, an arc of each flag combination, both fill rules on a self-crossing shape,
  each cap and join at width 8, dashes with an offset, a linear and a radial path fill.
- **Unit tests** for `Bounds` (an arc's extremes), `Contains` (both rules), `DistanceTo`,
  `PointAt` and `Length` on known shapes; `Clear()` keeps the list's capacity.
- **Allocations:** drawing the same retained path 1,000 times allocates nothing
  (`tests/Shared/Allocations.cs`); a per-frame path that is cleared and refilled allocates nothing
  once warm.
- **Perf suite:** one new scenario, a canvas with 2,000 retained cubic paths (a large diagram's
  edges) drawn while panning, so later work can see the cost.

## 5. Size

**M.** The API is small. The work is in the Skia mapping, arc conversion, flattening and the
golden images at two scales.

## 6. Decisions (the user, 2026-12-19)

1. **One class for building and reading,** not a builder that produces an immutable path. A chart
   rebuilds a series' path when its data changes; a separate builder would allocate a new path
   each time.
2. **`ArcTo` in SVG form** (end point, radii, flags), plus `AddEllipse`. An
   `AddArc(center, radius, start, sweep)` comes later if a pie or gauge chart wants it.
3. **Names as written:** `CanvasPath`, `StrokeStyle`, `FillPath`, `StrokePath`.

## 7. As built (2026-12-19)

The API is as §2 has it. What the build settled, or changed from the text above:

- **When the renderer keeps a native copy.** A path gets one when it is drawn unchanged in a
  later frame than the one it was last changed for (the render context counts frames). "Drawn
  twice unchanged" was not enough: a chart that rebuilds its series each frame and both fills and
  strokes it draws it twice in one frame, and made a copy (88 B) every frame. A path that changes
  between frames is built in the pooled `SKPathBuilder` for each draw and keeps nothing.
- **Commands stay internal.** The renderer and the recorder read a path's commands through Core's
  existing `InternalsVisibleTo` entries; the public API is the drawing calls, as §2.1 has it.
- **Snapping.** A canvas's plain `DrawLine` was never snapped (only the render context's is), and
  stays so. The styled `DrawLine` snaps a horizontal or vertical line as the render context does,
  and only while the canvas is moved and scaled by the display scale alone: under a zoom (a
  diagram) the snap would land off the device grid. ELEMENTS.md §7's table says this now.
- **Length** is measured along the curves (eight-point Gauss–Legendre per cubic): chords of the
  0.25-unit flattened copy ran about 0.6 % short on a circle. `PointAt` still walks the flattened
  copy, so it is within 0.25 units of the curve.
- **`MiterLimit`** defaults to 4 through an initializer; 0 or less (a `default` style) counts as 4.
- **The interface's defaults** are not no-ops for paths: a context that cannot draw curves fills
  and strokes each subpath's flattened outline with `FillPolygon` and `DrawPolyline`. Gradient
  fills default to nothing.
- **A gradient fill on a path** needs its shader where the box is (a path cannot be drawn
  elsewhere and moved into place as a rectangle can), so the render context keeps those shaders by
  position too. `FillRect` with a gradient uses the move-into-place route `DrawGradientRect` uses.
- **Dash effects** are kept by the pattern's values and offset (a copy in the key), so an equal
  pattern in another array finds the same effect.
- **Perf baseline** (perf suite, `paint/canvas 2,000 retained cubic paths, panned`, CPU raster,
  1040×760): 46 ms a frame, all of it Skia stroking, 0 KB allocated a step.
- **A trap found on the way:** a `static ReadOnlySpan<float> X => [ … ]` table allocated an array
  on every call here; a `static readonly float[]` does not.
