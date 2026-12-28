#!/usr/bin/env python3
"""Regenerates Lattice's and Tempo's app icons.

Both apps wear HultUI's own theme, so their icons are of the framework's family (docs/BRAND.md):
the navy tile, indigo marks and one amber accent. The tile, the palette and the renderer are
taken from scripts/generate-hultui-icons.py, so a change to the family reaches these too.

- Lattice draws architecture diagrams: its mark is one, a node above two others, joined by a
  routed edge that splits on its way down. The accent is one of the two below.
- Tempo shows benchmark results: its mark is a bar chart, and the accent is the tallest bar,
  the one worth looking at.

    python scripts/generate-lattice-tempo-icons.py              writes the files below
    python scripts/generate-lattice-tempo-icons.py --preview D  also writes 512, 32 and 16 px PNGs into D

Writes, for each app, Assets/<app>.png (256 px, the runtime window icon) and Assets/<app>.ico
(16/32/48/64/128/256, for Explorer, the taskbar, the installer wizard and the Linux package's
icons) under apps/<App>/<App>/.

Pure standard library, like the other apps' icon scripts.
"""

import importlib.util
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

_spec = importlib.util.spec_from_file_location("hultui_icons", ROOT / "scripts" / "generate-hultui-icons.py")
family = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(family)

INDIGO, AMBER = family.INDIGO, family.AMBER
in_rounded_rect = family.in_rounded_rect

SIZES = [16, 32, 48, 64, 128, 256]


def lattice_layers():
    """A node above two others, and the edge between them: down from the top node, across,
    and down again into each of the two."""
    # Sixteenths, so the boxes' edges and the edge's crossing land on whole pixels at 16 px.
    node_w, node_h, r = 4 / 16, 3 / 16, 0.045
    top_x0, top_y0 = 6 / 16, 3 / 16
    low_y0 = 10 / 16
    left_x0, right_x0 = 3 / 16, 9 / 16
    pen = 1 / 32                                  # half the edge's width
    bus_y = 7.5 / 16                              # where the edge turns
    left_cx, right_cx = left_x0 + node_w / 2, right_x0 + node_w / 2

    def edge(x, y):
        stem = abs(x - 0.5) <= pen and top_y0 + node_h <= y <= bus_y + pen
        bus = abs(y - bus_y) <= pen and left_cx - pen <= x <= right_cx + pen
        drops = (abs(x - left_cx) <= pen or abs(x - right_cx) <= pen) and bus_y - pen <= y <= low_y0
        return stem or bus or drops

    return [
        family.tile_layer(),
        (INDIGO, edge),
        (INDIGO, lambda x, y: in_rounded_rect(x, y, top_x0, top_y0, top_x0 + node_w, top_y0 + node_h, r)),
        (INDIGO, lambda x, y: in_rounded_rect(x, y, left_x0, low_y0, left_x0 + node_w, low_y0 + node_h, r)),
        (AMBER, lambda x, y: in_rounded_rect(x, y, right_x0, low_y0, right_x0 + node_w, low_y0 + node_h, r)),
    ]


# Tempo's bars, left to right: their heights in sixteenths of the tile, so every edge lands on a
# whole pixel at 16 px (and at every size that is a multiple of it). The tallest is the accent.
BARS = (5 / 16, 9 / 16, 6 / 16)


def tempo_layers():
    """A bar chart on a baseline, the tallest bar amber."""
    bar_w, gap, r = 2 / 16, 2 / 16, 0.028
    base = 12 / 16
    x0 = (1 - len(BARS) * bar_w - (len(BARS) - 1) * gap) / 2
    layers = [family.tile_layer()]
    tallest = BARS.index(max(BARS))
    for i, height in enumerate(BARS):
        left = x0 + i * (bar_w + gap)
        colour = AMBER if i == tallest else INDIGO
        layers.append((colour, lambda x, y, left=left, height=height:
                       in_rounded_rect(x, y, left, base - height, left + bar_w, base, r)))
    return layers


APPS = {
    "lattice": (ROOT / "apps" / "Lattice" / "Lattice" / "Assets", lattice_layers),
    "tempo": (ROOT / "apps" / "Tempo" / "Tempo" / "Assets", tempo_layers),
}


def ico(frames):
    """An ICO holding PNG-compressed frames, as the other apps' icons are."""
    header = struct.pack("<HHH", 0, 1, len(frames))
    offset = 6 + 16 * len(frames)
    entries, blobs = b"", b""
    for size, blob in frames:
        side = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
        blobs += blob
    return header + entries + blobs


def main():
    preview = Path(sys.argv[sys.argv.index("--preview") + 1]) if "--preview" in sys.argv else None
    for name, (out_dir, layers) in APPS.items():
        out_dir.mkdir(parents=True, exist_ok=True)
        frames = [(size, family.png(size, family.render(layers(), size))) for size in SIZES]
        (out_dir / f"{name}.png").write_bytes(dict(frames)[256])
        (out_dir / f"{name}.ico").write_bytes(ico(frames))
        print(f"wrote {out_dir / name}.png and .ico ({', '.join(str(s) for s in SIZES)})")
        if preview:
            preview.mkdir(parents=True, exist_ok=True)
            for size in (512, 32, 16):
                (preview / f"{name}-{size}.png").write_bytes(family.png(size, family.render(layers(), size)))
    if preview:
        print(f"wrote previews to {preview}")


if __name__ == "__main__":
    main()
