# Brand

HultUI's mark is an H with a leaf in its lower counter. "Hult" is Swedish for a small grove, and
the leaf is the grove; the crossbar's top rises a little to the right, so the H itself reads as a
branch. The H's lower counter is the leaf's own outline pushed out by an even gap:
the crossbar's underside follows the leaf's top edge into the right stem, and the stems' inner
edges below it follow the leaf's sides, so the two read as one shape. It sits on the dark rounded
tile the sample apps' icons share.

| | File | For |
|---|---|---|
| <img src="brand/hultui-icon.svg" width="64" height="64" alt="The HultUI icon"> | [`brand/hultui-icon.svg`](brand/hultui-icon.svg) | The icon: the mark on its tile. Every NuGet package carries it at 128 px (`src/icon.png`), and it is this site's favicon and, as `brand/docs-logo.svg` declared at the navbar's 40 px, its logo. |
| <img src="brand/hultui-mark.svg" width="64" height="64" alt="The HultUI mark"> | [`brand/hultui-mark.svg`](brand/hultui-mark.svg) | The mark alone, on a page of its own colour. The gap around the leaf is transparent, so it works on light and dark. |
| <img src="brand/sample-app.svg" width="64" height="64" alt="A sample app's icon"> | [`brand/sample-app.svg`](brand/sample-app.svg) | The family: a sample app (an app made of components) … |
| <img src="brand/tooling.svg" width="64" height="64" alt="A tool's icon"> | [`brand/tooling.svg`](brand/tooling.svg) | … tooling (a command line's prompt) … |
| <img src="brand/utilities.svg" width="64" height="64" alt="A utility's icon"> | [`brand/utilities.svg`](brand/utilities.svg) | … and utilities (stacked layers). |

## Colours

| Colour | Hex | Used for |
|---|---|---|
| Indigo | `#6366F1` | The marks. The default theme's `Primary` (indigo-500). |
| Amber | `#F59E0B` | The one accent in each icon: the leaf, the cursor, one tile, one layer. |
| Navy | `#101B36` | The tile, and the outlines that separate shapes on it. |

## Rules

- One amber thing per icon. It is the accent; two of them compete.
- Keep the tile at 20.5 % corner radius, as the apps' icons have it, so the family stays one family.
- Check a change at 16 and 32 px. Below 32 px the leaf is an amber spot, which is fine; a shape
  that turns to mud is not.

## Changing them

The icons are drawn by `scripts/generate-hultui-icons.py`, not committed as opaque pictures: every
shape is a few numbers there, and the script writes the SVGs here and the package icon's PNG from
the same geometry.

```bash
python scripts/generate-hultui-icons.py                     # docs/brand/*.svg and src/icon.png
python scripts/generate-hultui-icons.py --preview out/      # also 512, 32 and 16 px PNGs of each
```

## Apps in the family

Lattice and Tempo wear the framework's own theme, so their icons are of this family: the tile, the
palette, and one amber thing. Lattice's is a small diagram, a node above two others joined by a
routed edge; Tempo's is a bar chart whose tallest bar is the accent. Both are drawn on a grid of
sixteenths, so their edges land on whole pixels at 16 px. `scripts/generate-lattice-tempo-icons.py`
writes their `.ico` and `.png` files and takes the tile, the colours and the renderer from
`generate-hultui-icons.py`, so a change to the family reaches them the next time it runs.

```bash
python scripts/generate-lattice-tempo-icons.py                  # apps/Lattice/Lattice/Assets, apps/Tempo/Tempo/Assets
python scripts/generate-lattice-tempo-icons.py --preview out/   # also 512, 32 and 16 px PNGs of each
```
