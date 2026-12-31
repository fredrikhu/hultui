# Right-to-left layout — design

**Status (2026-12-31): kept for later, not built.** The user chose to build it when an app needs Hebrew or Arabic (§9). The choices in
§3 are recommendations, not yet approved.

Hebrew and Arabic *text* is done: it is ordered, edited and selected correctly (docs/plans/14-bidi.md). The
*interface* round it still runs from the left. An app translated to Hebrew or Arabic needs the mirror image: the sidebar on
the right, the scrollbar on the left, "back" pointing right. This note is about that.

**In short:**

- **Apps would not have to change their layout code.** `Left` in the layout API comes to mean "the side a line starts on". Four apps,
  untouched, came out mirrored in a throwaway build (§7).
- **So waiting costs less than we thought.** We took it for a change to the whole layout API, which gets harder with every
  app. It is an addition. What grows with time is the number of controls that draw themselves.
- **Most of the work is in our own controls,** not in the layout engine (§6).
- **Decided: the design is kept, and built when an app has Hebrew or Arabic users in sight** (§9).

## 1. What exists

- `TextDirection` (`Ltr`, `Rtl`, `Auto`) is inherited and says how a paragraph is ordered. `TextAlign.Start` and `End` follow the
  paragraph; `TextAlign.Left` and `Right` are the sides of the screen.
- `LayoutEngine` has no direction. A row starts at the left, a grid's first column is the left one, and `Thickness`,
  `PositionStyle.Left`/`Right` and `CornerRadius` name sides of the screen.
- Each box keeps where it is in the window (`Layout.AbsoluteX`). Drawing, hit testing, popups and accessibility all read it.
- Controls draw their parts at an offset from their own left edge: a checkbox's mark, a slider's track, a dropdown's arrow.

How much code names a side (counted 2026-12-31 on 1e16f7f):

| | `src` | `apps` | `samples` |
|---|---|---|---|
| Padding, margin or border with different left and right | 19 | 92 | 22 |
| `Position.Left`/`Right`, `Sticky(left/right)` | 19 | 44 | 9 |
| Corner radius per corner | 12 | 7 | 1 |
| `TextAlign.Left`/`Right` | 15 | 12 | 5 |

All 92 in the apps were read. Nearly all are dividers, tree indents, accent bars and room for a scrollbar, which should all mirror. The
exceptions are the code cells of a diff and what lies over a video.

## 2. What others do

| Toolkit | Names of the sides | What does not mirror by itself |
|---|---|---|
| [WPF](https://learn.microsoft.com/dotnet/api/system.windows.frameworkelement.flowdirection), [WinUI](https://learn.microsoft.com/en-us/WINDOWS/APPS/design/globalizing/adjust-layout-and-fonts--and-support-rtl) | `Left` mirrors | images; the app sets the direction, it is not taken from the culture |
| [React Native](https://reactnative.dev/blog/2016/08/19/right-to-left-support-for-react-native-apps) | `left` mirrors | images, gestures |
| [Flutter](https://api.flutter.dev/flutter/painting/EdgeInsetsDirectional-class.html), CSS | `left` stays; `start`/`end` beside it | everything written with `left` |
| [Compose](https://kotlinlang.org/docs/multiplatform/compose-rtl.html) | `start`/`end` | `absolutePadding` and `absoluteOffset`, which say so |
| [Qt Quick](https://doc.qt.io/qt-6/qtquick-positioning-righttoleft.html) | anchors and rows mirror | `x`, icons without `mirror: true` |

[Material](https://m1.material.io/usability/bidirectionality.html) and
[Apple](https://developer.apple.com/design/human-interface-guidelines/right-to-left.md) agree on what mirrors: order, alignment, sliders,
progress, calendars, back and forward. Not: checkmarks, logos, photos, clocks, media controls, charts.

## 3. The design

### 3.1 `Left` means the side a line starts on

In a right-to-left layout `Thickness.Left`, `Position.Left`, the left corners and the left border are on the right. In a
left-to-right layout nothing changes, and since there is no other kind today, nothing can break.

The other way is new `Start` and `End` names beside `Left` and `Right`, as Flutter and CSS have. It can say "the true left", but every
app has to rewrite its one-sided values to get anything, and one forgotten value is one wrong gap. What we lose is the
true left, and a left-to-right island (§3.3) gives it back.

### 3.2 The layout engine mirrors, not the painter

WPF draws the whole window through a mirroring transform and then turns text and pictures back. Here the engine places boxes
from the right instead, so `AbsoluteX` stays where the box is on screen. Drawing, hit testing, popups and screen readers
then need no mirroring of their own, and text and pictures are never turned. The price is that a control that draws its
own parts has to place them itself (§3.6).

### 3.3 `LayoutDirection`

```csharp
// Once, at start-up. Not taken from the culture by itself: the app knows whether it is translated.
app.LayoutDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
    ? LayoutDirection.Rtl : LayoutDirection.Ltr;

// An island: code reads from the left in every language.
diff.LayoutDirection(LayoutDirection.Ltr);
```

It is inherited, like the font. A popup takes the direction of the element it opened from, and the app's when it has none.

An island has two directions round it, so each side needs a rule:

| | Goes by |
|---|---|
| Padding, border, corners, order of children | the element's own direction |
| Margin, `Position.Left`/`Right`, `AlignSelf` | its parent's direction |

Islands out of the box: code and diffs, the terminal, charts, diagrams, the media player's timeline, web pages, DevTools.

### 3.4 Text without a Hebrew or Arabic letter keeps its order

Setting `TextDirection.Rtl` on everything turns "2.4 MB" into "MB 2.4" and "/home/user" into "home/user/". `Auto`, which goes by the
first letter, gets a Hebrew sentence that begins with a product name wrong.

So text in a right-to-left layout is right-to-left **if it has any right-to-left letter**, and otherwise keeps its own order.
Either way it lines up on the right. Sizes, paths, dates and file names come out right without the app marking them, and
they stay on the fast path for plain text. An explicit `TextDirection` still wins. `TextAlign.Left` and `Right` stay sides of the screen.

### 3.5 Scrolling

- `ScrollOffsetX` stays 0 or more and is the distance from the start. The sign is applied in one place that drawing, hit testing
  and accessibility read. About 30 places read the offset directly today.
- The vertical scrollbar is on the left. The horizontal one starts at the right.

### 3.6 Controls that draw themselves

One helper mirrors a part inside its box, `FromStart(box, part)`. About 35 elements need it. An app's own drawn controls
get the same helper.

- **Icons** are not mirrored unless they say so. `ImageElement` gets a flag, and the icon set raises it for arrows and carets that
  point left or right.
- **`Transform` and `TranslateBy` stay physical.** An app that slides something sideways turns the sign itself. One sample does: the Fluent
  sample's home-made toggle.

### 3.7 Keys and the pointer

- **Left and Right follow the screen.** In a right-to-left layout Left raises a slider, opens a tree node and a submenu, and goes to the next
  tab. In text they already do.
- **Dragging a splitter** goes through `PaneSplitter`, so its sign is turned in one place and apps keep the pane widths they have.
- **Screen readers** read in the order of the tree, which does not change, and get their rectangles from `AbsoluteX`.

## 4. What an app does

1. Set the direction at start-up.
2. Mark what always reads from the left, if it is not one of ours.
3. Look at positions worked out from the pointer. `Position.Left = pointer.X` puts the box on the wrong side. There are two in the apps
   (Junction's repository menu, Meridian's request menu) and two in our video player.
4. Look at its own `Render` code and sideways `TranslateBy`.

## 5. Not part of it

- Translating anything, or Arabic and Hebrew names for our own strings (`HultUIStrings` already lets an app give them).
- Vertical text.
- Mirroring the system's own title bar. A window that draws its own mirrors with the rest.
- Taking the direction from the system by itself.

## 6. The work

| Stage | What | Size (an estimate) |
|---|---|---|
| 1 | `LayoutDirection`, the engine, the text rule, the icon flag | M |
| 2 | Scroll views, scrollbars, virtual lists, tables with held columns, sideways panning | M |
| 3 | The ~35 elements that draw themselves, and their arrow keys | L |
| 4 | Menus, submenus, dropdowns, tooltips, the command palette | M |
| 5 | Text field, text area, rich text editor: caret, bullets, quote bars | M |
| 6 | Islands, a look through every app, docs | M |

An app can use it from stage 5: before that a mirrored window has menus and fields that look broken. Left-to-right apps are unaffected
throughout, so each stage can be merged on its own.

**How it is tested.** A right-to-left layout must be the exact mirror image of the left-to-right one: a box at `x` is at
`width - x - its own width`. That turns every layout we have into a test. Random trees check the engine, and each app's screens are
compared box by box.

## 7. What was tried

A throwaway build with the engine, the text rule, scrolling, and seven controls (checkbox, radio button, toggle, slider, progress
bar, dropdown, scrollbar). It is not in the repository. About 170 lines were added in `src`.

| Question | Answer |
|---|---|
| Do apps mirror without a change? | The Fluent sample, Junction, Vesper Commander and Aperture did, by eye. Compared box by box on three screens (the Fluent gallery, Junction's commits, a screen in Hebrew), all 529 boxes are exact mirror images |
| Does the engine mirror everything? | 20,000 random trees of rows, columns, wrapping, grids and absolute boxes: 505,078 boxes, none off by more than 0.0003 |
| Is a kept layout still right after a change of direction? | On another 20,000 random trees with changes, the same as a fresh layout |
| Does sideways scrolling mirror, for the pointer too? | Yes, at four offsets in one view |
| Does left-to-right change? | No. The Core tests pass. In the Headless and Skia tests the only failures are 12 that are known to fail in that container on main |
| Does left-to-right cost anything? | The 247 counts of the performance gate (allocations, shaping, builds, draws) are the same. Time was not measured |

The random trees found two mistakes that whoever builds it should know of:

- **A box can be narrower than its padding.** Its content box then stops at zero width, and mirroring inside that is off. Mirror
  between the real edges.
- **An island's margin belongs to its parent's direction.** When the parent turns, the island's own style is unchanged, so its layout
  was kept with the margin on the old side. A change of direction has to lay out all children again.

Seen wrong and left so: the scrollbars of virtual lists on the right, bullets and quote bars in the rich text editor, a menu's shortcut over its
label, the colour picker's field, the lines in a table's header, and Junction's diff, which has to be an island. All are in stages 2 to 6.

With everything right-to-left, 383 of 4,614 Headless tests fail. The 34 looked at mostly click or measure a
fixed place on the left. The rest were not looked at.

## 8. What gets harder with time

- **Each new control that draws itself** is one more to go through in stage 3.
- **Each app that works positions out from the pointer** is one more to look at.
- **The layout API does not get harder.** That was the reason to hurry, and it does not hold.

## 9. When to build it

**The question was: build it now, keep the design, or drop it? The user chose to keep it (2026-12-31).**

- **Keep it, and build when a Hebrew or Arabic app is in sight (recommended, and chosen).** Nothing in the repository asks for it today.
  [LAYOUT.md](../LAYOUT.md#1-box-model) says that `Left` will mean the start side, so that new code is written that way.
- **Build it now.** Right if you expect such users within the coming months, or want a 1.0 that has it. Stages 1 to 6, each its own
  pull request.
- **Drop it.** Right if there will never be such users. The note in `docs/DECISIONS.md` then says declined.

The choices in §3 can wait until it is built. The two worth a second look then are §3.1 (`Left` mirrors, rather than new names) and §3.4
(text without a Hebrew or Arabic letter keeps its order).
