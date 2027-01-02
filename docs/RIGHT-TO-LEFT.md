# Right-to-left layout

An app shown in Hebrew, Arabic or another language read from the right needs the mirror image of its interface: the sidebar on the
right, the scrollbar on the left, "back" pointing right. HultUI lays the whole app out so when it is told to.

> **Being built.** Layout, text, pictures, scrolling, lists, tables, the controls, menus and one-line text fields turn today. Not
> yet: `TextArea` and the rich text editor, where the caret and the selection are not where the letters are. Left-to-right apps are
> not affected.

## Turn it on

```csharp
app.LayoutDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
    ? LayoutDirection.Rtl : LayoutDirection.Ltr;
```

Set it as the app starts, and again if the user changes the language: every open window turns in the next frame. HultUI does not
take the direction from the system, since only the app knows whether it is translated.

## `Left` is the side a line starts on

In a right-to-left layout `Left` in `Padding`, `Margin`, `BorderWidth`, `Position` and `CornerRadius` is on the right. A row starts
at the right, and so does a grid's first column. So an app's layout code stays as it is:

```csharp
// An accent bar before the text and an indent: on the left in English, on the right in Hebrew.
row.BorderWidth(new Thickness(0, 0, 0, 3)).Padding(new Thickness(4, 8, 4, 16));
```

| This turns | This does not |
|---|---|
| Rows, wrapping, grid columns, `JustifyContent`, `AlignItems` | `TextAlign.Left` and `Right`: they are sides of the screen. Use `Start` and `End` |
| `Left` and `Right` of padding, margins, borders, corners and `Position` | `Transform`, `TranslateBy`, shadows and gradients |
| The scrollbar's side, and which end sideways scrolling starts from | Pictures, unless they are told to (below) |
| A table's columns, held columns and the way an edge is dragged | `Layout.AbsoluteX` and pointer positions: they say where something is in the window |

## Text

Text with a Hebrew or Arabic letter in it is laid out from the right. Text with none keeps its own order, so "2.4 MB", "/home/user"
and a file name come out right without being marked. Both line up on the right.

Say otherwise for one text with `.TextDirection(TextDirection.Rtl)`, `Ltr` or `Auto` (by the first letter).

## A part that always reads from the left

Code, a chart or a phone keypad reads from the left in every language:

```csharp
keypad.LayoutDirection(LayoutDirection.Ltr);
```

Everything inside it is then laid out from the left. Its own margin, its `Position` and its place in the row still go by the page round
it, so it stands where the page expects it. What opens from an element (a dropdown's list, a popover, a menu bar's menu) has the
element's direction. A dialog and a context menu have the application's: their words are in its language, also on a page of code.

## Menus and popups

A context menu opens towards the left of the pointer, and its submenus on its left. `PopoverPlacement.Left` is the side a line starts
on, and a control's tooltip lines up with that side of it.

The point handed to `Window.OpenContextMenu` and `IOverlayHost.OpenMenu` is the corner the menu starts at: its top right one from right
to left. So a menu button opens its menu at its own start, `FromStart(box, box.X)`, and gives the menu its direction with
`MenuRequest.LayoutDirection`.

## Pictures and icons

A picture is the same in both directions. An arrow is not: it points to where the line goes on. The
[Phosphor icons](ICONS.md) that point along the line (`arrow-left`, `caret-right`, `sign-out`, `sidebar` and so on) turn by themselves. For a picture of
your own:

```csharp
Image.New(back).MirroredWhenRightToLeft();                        // this one
new SkiaImageSource(bitmap) { MirroredWhenRightToLeft = true };   // wherever this source is shown
```

Don't turn check marks, clocks, logos, photos or the buttons that play media.

## Code that works out places itself

These need a look in an app that is to run right to left.

**An element that draws its own parts.** `Render` gets real window coordinates, so place parts from the side the line starts on with
`FromStart`:

```csharp
public override void Render(IRenderContext ctx)
{
    var box = Layout.AbsoluteContentBox;
    // 4 from the start, whichever side that is.
    ctx.DrawRect(FromStart(box, new Rect(box.X + 4, box.Y + 4, 8, 8)), Color.White);
}
```

`IsRightToLeft` says which way the element is laid out. `Layout.Padding`, `Border` and `Margin` are already as on screen.

**A place taken from the pointer.** `Position.Left = e.X` puts the box on the wrong side, since `Left` counts from the start. Turn the
pointer's place first, or open a popup, which takes window coordinates:

```csharp
var page = this.Layout.AbsoluteBorderBox;
marker.Position.Left = Dimension.Px(FromStart(page, e.X) - page.X);
```

**Arrow keys.** Left and Right go the way they point on screen, so in a right-to-left list Left goes *on*. `AlongLine(key)` in an element
gives the key as it would be from left to right. HultUI's own controls do so: Left raises a slider, goes to the next tab and opens a submenu.

**Scrolling.** `ScrollOffsetX` is how far the content is scrolled from its start: 0 or more in both directions. A wheel's or a
finger's `DeltaX` is as on screen. `ScrollEvent.RemainingAlongLine` is what is left of it, counted along the line.

**Something slid sideways** with `TranslateBy` or a `Transform`: turn the sign yourself.

## Check it

Run the app's tests and take its screenshots both ways. In a [headless test](HEADLESS.md):

```csharp
using var session = HeadlessSession.Create(800, 600);
session.Application.LayoutDirection = LayoutDirection.Rtl;
```

Each box should be the mirror image of itself: at `width - x - its own width`. You don't need a translation for that.

## How it works

The layout engine places boxes from the right. Nothing is drawn through a mirror, so text and pictures are never turned, and hit
testing, popups and screen readers see the boxes where they are. The reasons, and what other toolkits do, are in
[the design](design/RIGHT-TO-LEFT.md).
