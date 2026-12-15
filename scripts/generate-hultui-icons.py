#!/usr/bin/env python3
"""Regenerates HultUI's own icons: the framework mark and its family.

The mark is an H with a leaf in its lower counter. "Hult" is Swedish for a small grove, and the
leaf is the grove; the crossbar's top rises a little to the right, so the H itself reads as a branch. The leaf is a parallelogram with upright sides, two sharp tips and its other
two corners rounded; the H's lower counter is that same outline pushed out by an even gap, so
the crossbar's underside follows the leaf's top edge into the right stem, and the stems' inner
edges below it follow the leaf's sides. Indigo and amber are the framework's accent colours
(Theme's indigo-500 and the amber it emphasises with), on the dark rounded tile the sample apps'
icons share.

The family (sample app, tooling, utilities) is the same tile and palette around other marks, for
whatever HultUI ships beside the framework.

Drawn here rather than committed as opaque binaries, like the apps' icons, so a shape or a
colour is changed by editing this and running it again:

    python scripts/generate-hultui-icons.py              writes the files below
    python scripts/generate-hultui-icons.py --preview D  also writes 512, 32 and 16px PNGs into D

Writes, into docs/brand/: hultui-icon.svg (the mark on its tile), hultui-mark.svg (the mark
alone), sample-app.svg, tooling.svg, utilities.svg, and docs-logo.svg (the icon at the docs
site's navbar size); and src/icon.png, the tile at 128px, which every package carries as its
nuget.org icon (src/Directory.Build.props). docs/BRAND.md shows them and says what each is for.

Pure standard library, like the app icons' scripts. The mark's shapes are outlines of straight
lines and circular arcs, written into the SVGs as paths and filled into the PNGs by
supersampling, so both draw the same geometry.
"""

import math
import struct
import sys
import zlib
from pathlib import Path

NAVY = (0x10, 0x1B, 0x36)       # the tile
INDIGO = (0x63, 0x66, 0xF1)     # Theme's Primary, indigo-500
AMBER = (0xF5, 0x9E, 0x0B)      # the one accent

ROOT = Path(__file__).resolve().parent.parent
BRAND = ROOT / "docs" / "brand"
PACKAGE_ICON = ROOT / "src" / "icon.png"

# Tile units: the tile is the square 0..1.
TILE_RADIUS = 0.205
H_SIZE = 0.617                   # the H's height on the tile
H_TOP = (1 - H_SIZE) / 2          # centred

# --- The H, in its own units: height 1, origin at its top left. --------------------------------
H_WIDTH = 1.028
STEM = 0.305                     # each stem's width, as the top counter shows it
# The top counter's floor, where the crossbar starts. It rises to the right, like a branch.
CROSS_TOP_LEFT, CROSS_TOP_RIGHT = 0.344, 0.319
OUTER_R = 0.085                  # the stems' outer corners, and the top counter's upper ones
INNER_R_LEFT = 0.035             # the top counter's lower corners: the low one
INNER_R_RIGHT = 0.048            # and the high one, which is the wider angle
FOOT_R = 0.07                    # the stems' lower inner corners, where the counter opens

# The leaf: a parallelogram with upright sides from LEAF_LEFT to LEAF_RIGHT, its other two sides
# rising LEAF_SLOPE degrees to the right. Its upper-right and lower-left corners are the tips;
# the other two are rounded by LEAF_R.
LEAF_LEFT, LEAF_RIGHT = 0.358, 0.66
LEAF_TIP_Y = 0.529               # the upper tip, at the top of the right side
LEAF_SIDE = 0.322                # the upright sides' length
LEAF_SLOPE = 24.0
LEAF_R = 0.217
GAP = 0.08                       # the dark outline between the leaf and the H
NOTCH_R = 0.07                   # where the crossbar's underside meets the right stem: a broad shoulder


# --- Outlines: closed paths of lines and arcs, filled by the PNG renderer and written to SVG. --

class Outline:
    def __init__(self, start):
        self.start = start
        self.segments = []       # ("L", end) or ("A", centre, radius, from angle, to angle, end)
        self._end = start

    def line(self, end):
        self.segments.append(("L", end))
        self._end = end
        return self

    def arc(self, centre, radius, end):
        """An arc around centre from the current point to end, the short way round."""
        a0 = math.atan2(self._end[1] - centre[1], self._end[0] - centre[0])
        a1 = math.atan2(end[1] - centre[1], end[0] - centre[0])
        sweep = (a1 - a0 + math.pi) % (2 * math.pi) - math.pi
        self.segments.append(("A", centre, radius, a0, a0 + sweep, end))
        self._end = end
        return self

    def polygon(self):
        pts = [self.start]
        for seg in self.segments:
            if seg[0] == "L":
                pts.append(seg[1])
            else:
                _, (cx, cy), r, a0, a1, _ = seg
                steps = max(2, int(abs(a1 - a0) / math.radians(3)))
                pts += [(cx + r * math.cos(a0 + (a1 - a0) * i / steps),
                         cy + r * math.sin(a0 + (a1 - a0) * i / steps)) for i in range(1, steps + 1)]
        return pts

    def svg(self, to_px):
        """The path's d attribute; to_px maps a point to its SVG coordinates (two strings)."""
        d = "M{} {}".format(*to_px(self.start))
        for seg in self.segments:
            if seg[0] == "L":
                d += "L{} {}".format(*to_px(seg[1]))
            else:
                _, _, r, a0, a1, end = seg
                # Angles grow clockwise on screen (y points down), which is SVG's sweep flag 1.
                d += "A{r} {r} 0 0 {s} {x} {y}".format(r=seg_radius(to_px, r), s=1 if a1 > a0 else 0,
                                                     x=to_px(end)[0], y=to_px(end)[1])
        return d + "Z"


def seg_radius(to_px, r):
    """A length through to_px, which maps points: the distance from (0, 0) to (r, 0)."""
    (x0, _), (x1, _) = to_px((0, 0)), to_px((r, 0))
    return f"{float(x1) - float(x0):.1f}".rstrip("0").rstrip(".")


def rounded_polygon(vertices, radii):
    """A convex polygon's outline with each vertex rounded by its radius (0 keeps it sharp)."""
    n = len(vertices)
    corners = []
    for i in range(n):
        v, prev, nxt = vertices[i], vertices[i - 1], vertices[(i + 1) % n]
        r = radii[i]
        if r == 0:
            corners.append((v, v, None))
            continue
        din = unit(v[0] - prev[0], v[1] - prev[1])
        dout = unit(nxt[0] - v[0], nxt[1] - v[1])
        half = math.acos(max(-1.0, min(1.0, -din[0] * dout[0] - din[1] * dout[1]))) / 2
        t = r / math.tan(half)
        bis = unit(dout[0] - din[0], dout[1] - din[1])
        centre = (v[0] + bis[0] * r / math.sin(half), v[1] + bis[1] * r / math.sin(half))
        corners.append(((v[0] - din[0] * t, v[1] - din[1] * t), (v[0] + dout[0] * t, v[1] + dout[1] * t), (centre, r)))
    path = Outline(corners[0][1])
    for i in range(1, n + 1):
        into, out, rounding = corners[i % n]
        path.line(into)
        if rounding:
            path.arc(rounding[0], rounding[1], out)
    return path


def unit(x, y):
    d = math.hypot(x, y)
    return x / d, y / d


def inside_polygon(pts, x, y):
    hit = False
    j = len(pts) - 1
    for i in range(len(pts)):
        xi, yi = pts[i]
        xj, yj = pts[j]
        if (yi > y) != (yj > y) and x < xi + (y - yi) * (xj - xi) / (yj - yi):
            hit = not hit
        j = i
    return hit


class Shape:
    """An outline's filled inside, with a bounding box for quick rejection."""

    def __init__(self, outline):
        self.outline = outline
        self.pts = outline.polygon()
        self.box = (min(p[0] for p in self.pts), min(p[1] for p in self.pts),
                    max(p[0] for p in self.pts), max(p[1] for p in self.pts))

    def __contains__(self, p):
        x, y = p
        b = self.box
        return b[0] <= x <= b[2] and b[1] <= y <= b[3] and inside_polygon(self.pts, x, y)


# --- The mark's shapes, in H units. ---------------------------------------------------------------

def mark_shapes():
    """The H's parts and the leaf: what is indigo is (stems or crossbar) minus (counters and feet)."""
    right = H_WIDTH - STEM
    rise = math.tan(math.radians(LEAF_SLOPE))
    width = LEAF_RIGHT - LEAF_LEFT
    tip_top = (LEAF_RIGHT, LEAF_TIP_Y)
    tip_bottom = (LEAF_LEFT, LEAF_TIP_Y + width * rise + LEAF_SIDE)
    upper_left = (LEAF_LEFT, LEAF_TIP_Y + width * rise)                # rounded
    lower_right = (LEAF_RIGHT, LEAF_TIP_Y + LEAF_SIDE)                 # rounded
    leaf = rounded_polygon([tip_bottom, upper_left, tip_top, lower_right], [0, LEAF_R, 0, LEAF_R])

    # The lower counter: the leaf's left side, rounded corner and top side, each pushed out by GAP,
    # running down to below the baseline. The top side goes on straight to the right stem.
    cav_left = LEAF_LEFT - GAP
    cav_right = LEAF_RIGHT + GAP
    lift = GAP / math.cos(math.radians(LEAF_SLOPE))                    # the top side, moved out by GAP

    def top_line(x):
        return LEAF_TIP_Y + (LEAF_RIGHT - x) * rise - lift

    lower = rounded_polygon([(cav_left, 1.3), (cav_left, top_line(cav_left)), (cav_right, top_line(cav_right)), (cav_right, 1.3)],
                            [0, LEAF_R + GAP, NOTCH_R, 0])
    counter = rounded_polygon([(STEM, -0.3), (right, -0.3), (right, CROSS_TOP_RIGHT), (STEM, CROSS_TOP_LEFT)],
                              [0, 0, INNER_R_RIGHT, INNER_R_LEFT])
    stem_left = rounded_polygon([(0, 0), (STEM, 0), (STEM, 1), (0, 1)], [OUTER_R, OUTER_R, 0, OUTER_R])
    stem_right = rounded_polygon([(right, 0), (H_WIDTH, 0), (H_WIDTH, 1), (right, 1)], [OUTER_R, OUTER_R, OUTER_R, 0])
    crossbar = rounded_polygon([(STEM, 0), (right, 0), (right, 1), (STEM, 1)], [0, 0, 0, 0])
    # The stems' lower inner corners, rounded where the lower counter meets the baseline.
    foot_left = Outline((cav_left, 1 - FOOT_R)).line((cav_left, 1)).line((cav_left - FOOT_R, 1)) \
        .arc((cav_left - FOOT_R, 1 - FOOT_R), FOOT_R, (cav_left, 1 - FOOT_R))
    foot_right = Outline((cav_right, 1 - FOOT_R)).arc((cav_right + FOOT_R, 1 - FOOT_R), FOOT_R, (cav_right + FOOT_R, 1)) \
        .line((cav_right, 1))
    return {
        "solid": [stem_left, stem_right, crossbar],
        "holes": [counter, lower, foot_left, foot_right],
        "leaf": leaf,
    }


def mark_placement(on_tile):
    """The H's height and top left on the tile, in tile units."""
    if on_tile:
        return H_SIZE, (1 - H_SIZE * H_WIDTH) / 2, H_TOP
    size = 0.9 / H_WIDTH
    return size, 0.05, (1 - size) / 2


# --- Inside tests for the PNG renderer, in tile units. -----------------------------------------

def in_rounded_rect(x, y, x0, y0, x1, y1, r):
    if x < x0 or x > x1 or y < y0 or y > y1:
        return False
    cx = min(max(x, x0 + r), x1 - r)
    cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def capsule(x, y, ax, ay, bx, by, r):
    """Inside a segment drawn with a round-capped pen of radius r."""
    dx, dy = bx - ax, by - ay
    t = max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)))
    return (x - ax - t * dx) ** 2 + (y - ay - t * dy) ** 2 <= r * r


def in_rounded_polygon(x, y, pts, r):
    """Inside a convex polygon whose corners are rounded by r (pts is the shape before rounding:
    it is shrunk by r and then grown back with round corners)."""
    cx = sum(p[0] for p in pts) / len(pts)
    cy = sum(p[1] for p in pts) / len(pts)
    inner = []
    for px, py in pts:
        d = math.hypot(px - cx, py - cy)
        inner.append((px - (px - cx) / d * r * 1.6, py - (py - cy) / d * r * 1.6))
    sign = None
    inside = True
    for i in range(len(inner)):
        ax, ay = inner[i]
        bx, by = inner[(i + 1) % len(inner)]
        cross = (bx - ax) * (y - ay) - (by - ay) * (x - ax)
        if sign is None:
            sign = cross > 0
        elif (cross > 0) != sign:
            inside = False
            break
    if inside:
        return True
    return any(capsule(x, y, *inner[i], *inner[(i + 1) % len(inner)], r) for i in range(len(inner)))


def tile_layer():
    return (NAVY, lambda x, y: in_rounded_rect(x, y, 0, 0, 1, 1, TILE_RADIUS))


def hultui_layers(on_tile):
    shapes = mark_shapes()
    solid = [Shape(o) for o in shapes["solid"]]
    holes = [Shape(o) for o in shapes["holes"]]
    leaf = Shape(shapes["leaf"])
    size, x0, y0 = mark_placement(on_tile)

    def to_h(x, y):
        return (x - x0) / size, (y - y0) / size

    def in_h(x, y):
        p = to_h(x, y)
        return any(p in s for s in solid) and not any(p in h for h in holes)

    layers = [tile_layer()] if on_tile else []
    layers.append((INDIGO, in_h))
    layers.append((AMBER, lambda x, y: to_h(x, y) in leaf))
    return layers


def sample_app_layers():
    """Four tiles in a grid, one of them the accent: an app made of components."""
    side, gap = 0.215, 0.06
    start = (1 - 2 * side - gap) / 2
    layers = [tile_layer()]
    for row in range(2):
        for col in range(2):
            x0 = start + col * (side + gap)
            y0 = start + row * (side + gap)
            colour = AMBER if (row, col) == (1, 1) else INDIGO
            layers.append((colour, lambda x, y, x0=x0, y0=y0: in_rounded_rect(x, y, x0, y0, x0 + side, y0 + side, 0.05)))
    return layers


def tooling_layers():
    """A command line's prompt: a chevron and an amber cursor."""
    pen = 0.052
    layers = [tile_layer()]
    layers.append((INDIGO, lambda x, y: capsule(x, y, 0.27, 0.33, 0.45, 0.5, pen) or capsule(x, y, 0.45, 0.5, 0.27, 0.67, pen)))
    layers.append((AMBER, lambda x, y: in_rounded_rect(x, y, 0.52, 0.615, 0.74, 0.72, 0.052)))
    return layers


# The utilities' layers: one diamond, three times, each a step above the last; the lowest first.
LAYER_TOP, LAYER_STEP = 0.235, 0.115
LAYERS = ((2 * LAYER_STEP, INDIGO), (LAYER_STEP, AMBER), (0.0, INDIGO))


def diamond(dy):
    return [(0.5, LAYER_TOP + dy), (0.76, LAYER_TOP + 0.15 + dy), (0.5, LAYER_TOP + 0.30 + dy), (0.24, LAYER_TOP + 0.15 + dy)]


def utilities_layers():
    """Three stacked layers, the middle one the accent, each set off by a dark outline."""
    r, gap = 0.035, 0.035
    layers = [tile_layer()]
    for dy, colour in LAYERS:
        pts = diamond(dy)
        if dy < LAYERS[0][0]:
            # The outline that separates this layer from the one below.
            layers.append((NAVY, lambda x, y, pts=pts: in_rounded_polygon(x, y, pts, r + gap)))
        layers.append((colour, lambda x, y, pts=pts: in_rounded_polygon(x, y, pts, r)))
    return layers


ICONS = {
    "hultui-icon": lambda: hultui_layers(True),
    "hultui-mark": lambda: hultui_layers(False),
    "sample-app": sample_app_layers,
    "tooling": tooling_layers,
    "utilities": utilities_layers,
}

# --- PNG: supersampled coverage, composited layer by layer. --------------------------------------

SAMPLES = 4


def render(layers, size):
    """Each layer is tested at the pixel grid's corners first; only a pixel whose corners disagree
    is on an edge and gets supersampled, which keeps a 512px preview to seconds."""
    offsets = [(i + 0.5) / SAMPLES for i in range(SAMPLES)]
    grids = [[[inside(gx / size, gy / size) for gx in range(size + 1)] for gy in range(size + 1)]
             for _, inside in layers]
    rows = []
    for py in range(size):
        row = bytearray()
        for px in range(size):
            r = g = b = a = 0.0
            for (colour, inside), grid in zip(layers, grids):
                corners = (grid[py][px], grid[py][px + 1], grid[py + 1][px], grid[py + 1][px + 1])
                if all(corners):
                    cover = 1.0
                elif not any(corners):
                    cover = 0.0
                else:
                    hits = sum(1 for oy in offsets for ox in offsets if inside((px + ox) / size, (py + oy) / size))
                    cover = hits / (SAMPLES * SAMPLES)
                if cover:
                    # "Over", in premultiplied terms.
                    r = colour[0] * cover + r * (1 - cover)
                    g = colour[1] * cover + g * (1 - cover)
                    b = colour[2] * cover + b * (1 - cover)
                    a = cover + a * (1 - cover)
            if a:
                row += bytes((round(r / a), round(g / a), round(b / a), round(a * 255)))
            else:
                row += bytes(4)
        rows.append(bytes(row))
    return rows


def png(size, rows):
    raw = b"".join(b"\x00" + row for row in rows)

    def chunk(tag, data):
        body = tag + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body))

    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9))
            + chunk(b"IEND", b""))


# --- SVG: the same geometry, in a 1024 viewBox. --------------------------------------------------

S = 1024


def f(v):
    return f"{v * S:.1f}".rstrip("0").rstrip(".")


def hex_colour(c):
    return "#%02X%02X%02X" % c


def svg_tile():
    return f'<rect width="{S}" height="{S}" rx="{f(TILE_RADIUS)}" fill="{hex_colour(NAVY)}"/>'


def svg_hultui(on_tile):
    shapes = mark_shapes()
    size, x0, y0 = mark_placement(on_tile)

    def to_px(p):
        return f(x0 + p[0] * size), f(y0 + p[1] * size)

    parts = [svg_tile()] if on_tile else []
    # The H: its solid parts in white in a mask, its holes in black, then one indigo rect through it.
    # The crossbar's rect reaches well into both stems but stops short of their edges and corners,
    # so no two white edges share a pixel (two half-covered edges in one pixel leave a seam).
    top = min(CROSS_TOP_LEFT, CROSS_TOP_RIGHT) - 0.1
    band = [(0.05, top), (H_WIDTH - 0.05, top), (H_WIDTH - 0.05, 0.95), (0.05, 0.95)]
    mask = "".join(f'<path d="{o.svg(to_px)}" fill="#fff"/>' for o in shapes["solid"][:2])
    mask += f'<path d="{rounded_polygon(band, [0, 0, 0, 0]).svg(to_px)}" fill="#fff"/>'
    mask += "".join(f'<path d="{o.svg(to_px)}" fill="#000"/>' for o in shapes["holes"])
    parts.append(f'<defs><mask id="h">{mask}</mask></defs>')
    parts.append(f'<rect x="{to_px((0, 0))[0]}" y="{to_px((0, 0))[1]}" width="{f(H_WIDTH * size)}" height="{f(size)}" '
                 f'fill="{hex_colour(INDIGO)}" mask="url(#h)"/>')
    parts.append(f'<path d="{shapes["leaf"].svg(to_px)}" fill="{hex_colour(AMBER)}"/>')
    return parts


def svg_sample_app():
    side, gap = 0.215, 0.06
    start = (1 - 2 * side - gap) / 2
    parts = [svg_tile()]
    for row in range(2):
        for col in range(2):
            colour = AMBER if (row, col) == (1, 1) else INDIGO
            parts.append(f'<rect x="{f(start + col * (side + gap))}" y="{f(start + row * (side + gap))}" '
                         f'width="{f(side)}" height="{f(side)}" rx="{f(0.05)}" fill="{hex_colour(colour)}"/>')
    return parts


def svg_tooling():
    return [svg_tile(),
            f'<path d="M{f(0.27)} {f(0.33)}L{f(0.45)} {f(0.5)}L{f(0.27)} {f(0.67)}" fill="none" '
            f'stroke="{hex_colour(INDIGO)}" stroke-width="{f(0.104)}" stroke-linecap="round" stroke-linejoin="round"/>',
            f'<rect x="{f(0.52)}" y="{f(0.615)}" width="{f(0.22)}" height="{f(0.105)}" rx="{f(0.052)}" fill="{hex_colour(AMBER)}"/>']


def svg_utilities():
    r, gap = 0.035, 0.035
    parts = [svg_tile()]
    for dy, colour in LAYERS:
        pts = diamond(dy)
        cx, cy = 0.5, pts[1][1]
        # Shrunk as the renderer shrinks it, then stroked round to grow the corners back.
        inner = []
        for px, py in pts:
            dd = math.hypot(px - cx, py - cy)
            inner.append((px - (px - cx) / dd * r * 1.6, py - (py - cy) / dd * r * 1.6))
        path = "M" + "L".join(f"{f(px)} {f(py)}" for px, py in inner) + "Z"
        if dy < LAYERS[0][0]:
            parts.append(f'<path d="{path}" fill="{hex_colour(NAVY)}" stroke="{hex_colour(NAVY)}" '
                         f'stroke-width="{f(2 * (r + gap))}" stroke-linejoin="round"/>')
        parts.append(f'<path d="{path}" fill="{hex_colour(colour)}" stroke="{hex_colour(colour)}" '
                     f'stroke-width="{f(2 * r)}" stroke-linejoin="round"/>')
    return parts


SVGS = {
    "hultui-icon": lambda: svg_hultui(True),
    "hultui-mark": lambda: svg_hultui(False),
    "sample-app": svg_sample_app,
    "tooling": svg_tooling,
    "utilities": svg_utilities,
}

TITLES = {
    "hultui-icon": "HultUI",
    "hultui-mark": "HultUI",
    "sample-app": "HultUI sample app",
    "tooling": "HultUI tooling",
    "utilities": "HultUI utilities",
}


def svg(name, px=S):
    body = "".join(SVGS[name]())
    # A width and height as well as the viewBox, so an <img> of it has a size and a shape of its
    # own: without them a browser falls back to 300x150. The docs site's logo is a copy declared
    # at its size in the navbar, because DocFX's template shows an SVG logo at the size it declares.
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{px}" height="{px}" viewBox="0 0 {S} {S}" role="img">'
            f'<title>{TITLES[name]}</title>{body}</svg>\n')


def main():
    BRAND.mkdir(parents=True, exist_ok=True)
    for name in ICONS:
        (BRAND / f"{name}.svg").write_text(svg(name), encoding="utf-8", newline="\n")
    (BRAND / "docs-logo.svg").write_text(svg("hultui-icon", 40), encoding="utf-8", newline="\n")
    PACKAGE_ICON.write_bytes(png(128, render(ICONS["hultui-icon"](), 128)))
    print(f"wrote {len(ICONS) + 1} SVGs to {BRAND} and {PACKAGE_ICON}")
    if "--preview" in sys.argv:
        out = Path(sys.argv[sys.argv.index("--preview") + 1])
        out.mkdir(parents=True, exist_ok=True)
        for name, layers in ICONS.items():
            for size in (512, 32, 16):
                (out / f"{name}-{size}.png").write_bytes(png(size, render(layers(), size)))
        print(f"wrote previews to {out}")


if __name__ == "__main__":
    main()
