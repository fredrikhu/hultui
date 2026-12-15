#!/usr/bin/env python3
"""Regenerates HultUI's own icons: the framework mark and its family.

The mark is an H with a leaf in its lower counter. "Hult" is Swedish for a small grove, and the
leaf is the grove; the H's crossbar sweeps down around it at an even distance, so the two read
as one shape. Indigo and amber are the framework's accent colours (Theme's indigo-500 and the
amber it emphasises with), on the dark rounded tile the sample apps' icons share.

The family (sample app, tooling, utilities) is the same tile and palette around other marks, for
whatever HultUI ships beside the framework.

Drawn here rather than committed as opaque binaries, like the apps' icons, so a shape or a
colour is changed by editing this and running it again:

    python scripts/generate-hultui-icons.py              writes the files below
    python scripts/generate-hultui-icons.py --preview D  also writes 512px PNGs of each into D

Writes, into docs/brand/: hultui-icon.svg (the mark on its tile), hultui-mark.svg (the mark
alone), sample-app.svg, tooling.svg, utilities.svg, and docs-logo.svg (the icon at the docs
site's navbar size); and src/icon.png, the
tile at 128px, which every package carries as its nuget.org icon (src/Directory.Build.props).
docs/BRAND.md shows them and says what each is for.

Pure standard library, like the app icons' scripts: every shape is an inside test, rendered by
supersampling into a PNG that zlib and struct write. The SVGs draw the same geometry.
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

# Everything below is in tile units: the tile is the square 0..1.
TILE_RADIUS = 0.205

# --- The H, in its own units: height 1, origin at its top left. --------------------------------
H_WIDTH = 1.028
STEM = 0.305                     # each stem's width
CROSS_TOP = 0.33                 # where the crossbar starts, below the top counter
OUTER_R = 0.075                  # the stems' corners
INNER_R = 0.03                   # the top counter's lower corners
# The leaf: two circular arcs between its tips. A is the upper-left edge, B the lower-right.
LEAF_A = (0.691, 0.884, 0.344)   # centre x, centre y, radius
LEAF_B = (0.320, 0.630, 0.348)
GAP = 0.09                       # the dark outline between the leaf and the crossbar
H_SIZE = 0.617                   # the H's height on the tile


def h_to_tile(size, x0, y0):
    """Maps H units to tile units for an H of the given height with its top left at x0, y0."""
    return lambda x, y: ((x - x0) / size, (y - y0) / size)


def in_rounded_rect(x, y, x0, y0, x1, y1, r):
    if x < x0 or x > x1 or y < y0 or y > y1:
        return False
    cx = min(max(x, x0 + r), x1 - r)
    cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def in_disc(x, y, c):
    return (x - c[0]) ** 2 + (y - c[1]) ** 2 <= c[2] ** 2


def in_h(x, y):
    """The H, without the leaf: two stems and a crossbar whose underside is the leaf's upper
    edge pushed out by GAP, so the space below it, down to the baseline, is open."""
    right = H_WIDTH - STEM
    if in_rounded_rect(x, y, 0, 0, STEM, 1, OUTER_R) or in_rounded_rect(x, y, right, 0, H_WIDTH, 1, OUTER_R):
        return True
    if not (STEM <= x <= right and CROSS_TOP - INNER_R <= y <= 1):
        return False
    # The top counter's lower corners are rounded, so the crossbar's top corners are concave.
    if y < CROSS_TOP:
        left = x < (STEM + right) / 2
        corner_x = STEM + INNER_R if left else right - INNER_R
        beside = x <= corner_x if left else x >= corner_x
        return beside and (x - corner_x) ** 2 + (y - (CROSS_TOP - INNER_R)) ** 2 >= INNER_R ** 2
    return not in_disc(x, y, (LEAF_A[0], LEAF_A[1], LEAF_A[2] + GAP))


def in_leaf(x, y):
    return in_disc(x, y, LEAF_A) and in_disc(x, y, LEAF_B)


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


# --- The icons: each is a list of (colour, inside test) layers, painted in order. ---------------

def tile_layer():
    return (NAVY, lambda x, y: in_rounded_rect(x, y, 0, 0, 1, 1, TILE_RADIUS))


def hultui_layers(on_tile):
    if on_tile:
        size, x0 = H_SIZE, (1 - H_SIZE * H_WIDTH) / 2
        y0 = (1 - H_SIZE) / 2
    else:
        size = 0.9 / H_WIDTH
        x0, y0 = 0.05, (1 - size) / 2
    to_h = h_to_tile(size, x0, y0)
    layers = [tile_layer()] if on_tile else []
    layers.append((INDIGO, lambda x, y: in_h(*to_h(x, y))))
    layers.append((AMBER, lambda x, y: in_leaf(*to_h(x, y))))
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
    offsets = [(i + 0.5) / SAMPLES for i in range(SAMPLES)]
    rows = []
    for py in range(size):
        row = bytearray()
        for px in range(size):
            r = g = b = a = 0.0
            for colour, inside in layers:
                hits = 0
                for oy in offsets:
                    for ox in offsets:
                        if inside((px + ox) / size, (py + oy) / size):
                            hits += 1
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
    if on_tile:
        size, x0, y0 = H_SIZE, (1 - H_SIZE * H_WIDTH) / 2, (1 - H_SIZE) / 2
    else:
        size = 0.9 / H_WIDTH
        x0, y0 = 0.05, (1 - size) / 2

    def x(v):
        return f(x0 + v * size)

    def y(v):
        return f(y0 + v * size)

    def d(v):
        return f(v * size)

    right = H_WIDTH - STEM
    ax, ay, ar = LEAF_A
    bx, by, br = LEAF_B
    # The leaf's tips: where its two circles cross.
    dist = math.hypot(bx - ax, by - ay)
    along = (ar * ar - br * br + dist * dist) / (2 * dist)
    half = math.sqrt(ar * ar - along * along)
    mx, my = ax + along * (bx - ax) / dist, ay + along * (by - ay) / dist
    tips = sorted([(mx + half * (by - ay) / dist, my - half * (bx - ax) / dist),
                   (mx - half * (by - ay) / dist, my + half * (bx - ax) / dist)], key=lambda p: -p[1])
    (lx, ly), (ux, uy) = tips  # lower tip, upper tip
    parts = []
    if on_tile:
        parts.append(svg_tile())
    parts.append(
        '<defs>'
        f'<clipPath id="counter"><rect x="{x(STEM)}" y="{y(CROSS_TOP)}" width="{d(right - STEM)}" height="{d(1.2 - CROSS_TOP)}"/></clipPath>'
        '<mask id="h">'
        f'<rect x="{x(0)}" y="{y(0)}" width="{d(STEM)}" height="{d(1)}" rx="{d(OUTER_R)}" fill="#fff"/>'
        f'<rect x="{x(right)}" y="{y(0)}" width="{d(STEM)}" height="{d(1)}" rx="{d(OUTER_R)}" fill="#fff"/>'
        # The crossbar, across the whole H so it shares no anti-aliased edge with a stem (two
        # half-covered edges in one pixel leave a seam), and stopping above the stems' rounded
        # lower corners: everything between the stems below it is the counter anyway.
        f'<rect x="{x(0)}" y="{y(CROSS_TOP - INNER_R)}" width="{d(H_WIDTH)}" height="{d(0.9 - CROSS_TOP + INNER_R)}" fill="#fff"/>'
        f'<rect x="{x(STEM)}" y="{y(-1)}" width="{d(right - STEM)}" height="{d(1 + CROSS_TOP)}" rx="{d(INNER_R)}" fill="#000"/>'
        f'<circle cx="{x(ax)}" cy="{y(ay)}" r="{d(ar + GAP)}" fill="#000" clip-path="url(#counter)"/>'
        '</mask>'
        '</defs>')
    parts.append(f'<rect x="{x(0)}" y="{y(0)}" width="{d(H_WIDTH)}" height="{d(1)}" fill="{hex_colour(INDIGO)}" mask="url(#h)"/>')
    # Lower tip to upper tip along A (the upper-left edge), back along B.
    parts.append(f'<path d="M{x(lx)} {y(ly)}A{d(ar)} {d(ar)} 0 0 1 {x(ux)} {y(uy)}'
                 f'A{d(br)} {d(br)} 0 0 1 {x(lx)} {y(ly)}Z" fill="{hex_colour(AMBER)}"/>')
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
