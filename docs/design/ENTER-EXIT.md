# Enter and exit animations — design note

**Status (2026-12-24): built (plan 25, step 3.1, item A6).** The plan's A6 was approved with its
recommended answer: *only the picture stays*. This note says how, and what was left out.

## 1. The problem, checked in the code

`Element.RemoveChild` and `ReplaceChildren` take an element out of the tree in the middle of a build,
and `Window.RemoveOverlayAt` takes an overlay out of the window. Nothing is left to draw in the next
frame, so nothing can fade out. Three places went round it, each its own way:

| Where | How |
|---|---|
| `ToastHost` | keeps the toast in its list, fades the slot with a tween, and only then rebuilds without it |
| `ExpanderElement` | keeps its content as a child until its own height tween has ended |
| `DiagramSurfaceElement` | keeps leaving nodes as children that are out of hit testing and the accessibility tree |

They stay as they are. Each animates something a fade does not cover (a stack that closes up, a
height, an edge that follows its node), and two of them need the element to stay in the tree.

## 2. The API

```csharp
Card(item).Enter(Motion.Fade(0.12f)).Exit(Motion.Fade(0.12f))
```

- `Motion` (`HultUI.Core.Animation`), a small value: `Motion.Fade(seconds)`. `default` is none.
- `Element.Enter`, `Element.Exit`, and a fluent method for each.

Nothing else is public. A slide or a scale would be another factory on `Motion`.

## 3. The rules

1. **The element that joins or leaves decides, not what is inside it.** Removing a page does not play
   the exit of every card on it, and showing a page does not fade in each card. A component with
   no motion of its own has that of the root it built.
2. **Enter** plays when the element joins a parent that a window shows already, or is shown as an
   overlay. The window's first tree and a new root just appear. The element works from the first frame:
   it takes presses and the focus, and a reader sees it. Only its picture fades.
3. **Exit** plays when the element is taken from a parent that a window shows, or its overlay closes.
   A move is no exit.
4. **A removal is a removal.** The element is unmounted and out of the tree at once: the focus, hit
   testing, layout, the accessibility tree and component lifecycles are as they were without an exit.
5. **Reduced motion** keeps no picture and starts no fade.
6. **Rows of a list and other children an element makes itself** (`ManagesOwnChildren`) play neither: a
   scroll takes rows away and brings them in all the time. What is inside a row does.

## 4. How the picture is kept

`LeavingPicture` holds the detached subtree and is on a list of its **parent**. The renderer draws it
with the parent's children, so the parent's scroll offset, clip, transform and opacity group apply to it.

- **Where.** Its last place in the parent. Layout boxes are absolute, so the picture is moved by
  as much as the parent has moved since. A resize or a change above moves it along; a scroll does too.
- **Above or below.** Over its siblings, which have moved into its place: under them, the first opaque
  one would hide the fade. A sibling with a higher `ZIndex` stays above it, and so does an absolute or
  sticky one that comes last (a button floating over a page that is swapped).
- **How faint.** A level of its own, multiplied into what the renderer paints at. `Element.Opacity` is
  the app's: a rebuild writes it, and hover styles restore it.
- **What it needs.** Layout boxes, resolved styles and children, all of which an unmounted element
  keeps. Text comes from the window's text cache. An image whose source the app has disposed draws nothing.
- **What it must not do.** Drawing has side effects: a list makes rows, a spinner starts to turn.
  `LeavingPicture.Drawing` is set while one is drawn, and those ask it.
- **When its drawing throws**, the picture is dropped and the frame drawn again. The app has let go
  of the element and may have disposed what it draws, so this is not reported as an error.

### Letting go

The picture is dropped, and with it every reference to the subtree, when:

- the animation ends;
- the parent is unmounted, or leaves the window without that (`SetRoot`, its overlay closing);
- the window closes: the window keeps a list, as tweens belong to the application;
- the element comes back (§5).

### Culling

A parent may shrink to nothing when its last child leaves, and a scroll view skips what has no box in
view. The parents of a picture are marked, and a marked one is not skipped while any picture is alive. The
mark is read only for an element about to be skipped.

## 5. Coming back

- **The same element**, or **one with the same key and of the same type under the same parent**: the
  old picture goes, and the new element's enter starts from the level the old one had. With no enter it is
  whole at once.
- **No key, or another type**: both play, a cross-fade.
- **Removed in the middle of its enter**: it leaves from the level it had reached, in that share of the time.

## 6. Overlays

An overlay's content has no parent and is not unmounted when it closes, which stays so. The window keeps the
picture (`Window.Leaving.cs`) and draws it at its last place, in the order the overlays opened in. A
closed overlay is out of `_overlays`, so the keyboard, the pointer and readers have no part of it.

- **Its components build nothing while it leaves.** They are alive, and a choice in a popover usually changes
  what the popover shows: it would change, or empty, as it fades. What was asked for meanwhile is built when
  the picture goes.
- **Nothing in it is hosted** (`Element.IsHosted`) while it leaves. A video starts to listen when it is painted, and
  would hand the window its frame rate again and keep the display awake, with nothing to take them back.
- **An empty field that had the focus** is drawn as if it still had it. Its placeholder would come up as it fades.
- **Framework popups** leave with `Motion.Fade(0.12f)`: dialogs (the command palette too), popovers, menus
  and their flyouts, and the lists of dropdowns, combo boxes and date pickers. Tooltips do not.
- **A dialog fades in parts**: the scrim in a fainter colour, the panel as a group of its own size. As one
  group it would be the window's size, 18 to 32 MB on GL (`Dialog.FadeIn`).
- **A menu that opens drops the menus that are leaving**, so moving along a menu bar never shows two.
- **`Window.CloseOverlays` keeps no picture**: it is for a lock screen.
- **A resize drops them**: they were laid out for the old size.

## 7. What it costs when nothing uses it

- **No room.** The settings and the state are in one block, made only for an element that has them. It took the place
  of a field that held announcements made before a window took the element.
- **One read of that field** where an element is drawn, joins, leaves or is patched. No allocation.

## 8. Left out

- **Keeping the element in the tree** with inert flags, and **siblings that wait** for its space: rejected in the plan.
- **A sticky element inside** what leaves is drawn at its place in the flow: it no longer has a scroll view.
- **Pictures inside pictures**: when a parent leaves with an exit of its own, what was already leaving in it goes at once.
