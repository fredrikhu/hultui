# Focus and Keyboard Traversal

Focus decides where keys go. HultUI keeps one focused element per window, moves it with
Tab and Shift+Tab, sets it on click, and dispatches every key event to it first. This
page is the contract, and the ways it can silently go wrong. Only a plain Tab or Shift+Tab
moves the focus: Ctrl+Tab, Alt+Tab and Super+Tab reach the focused element like any key,
and one nothing takes does nothing, as in a browser.

```csharp
using HultUI.Core.Events;   // FocusEvent, BlurEvent, KeyDownEvent
```

---

## Making something focusable

Nothing is focusable by default except the framework's own controls, and a scroll view that nothing
in it can scroll ("Scrolling with the keys", below). A box that acts as a button takes one call
(["A box that is a button"](#a-box-that-is-a-button-pressable)); for anything else:

```csharp
var pane = Box.New();
pane.IsFocusable = true;    // Tab can land here, click focuses it
pane.TabIndex = 2;          // order among focusables; see below
pane.On<FocusEvent>(_ => _active = Pane.Left);
pane.On<BlurEvent>(_ => ...);
```

| Member | Meaning |
|---|---|
| `IsFocusable` | may hold focus at all (default `false`). False while the element, or one above it, is disabled |
| `TabIndex` | Tab order. Positive values first, ascending; **`0` sorts after every positive value** (HTML's rule); a negative value is skipped by Tab but can still be focused by click or by `Focus()`, and Tab goes on from its place |
| `Focus()` | focus this element; a silent no-op if it is not focusable |
| `IsFocused` | read-only; true while the element holds focus, focus style or not |
| `Window.FocusedElement` | the current holder, or `null` |
| `Window.MoveFocus(forward, wrap = true)`, `Window.FocusEdge(first)` | programmatic traversal |
| `Window.ClearFocus()` | the only blur — there is no `Element.Blur()` |
| `AcceptsTextInput` | asks for typed text and the input method while the keys go to this element or inside it (default `null`: none); see "Text input follows the keys" |

Equal `TabIndex` values keep document order (pre-order over `Children`), with one
exception: a virtual list's own header (`VirtualListElement.Header`), the list's last
child, comes before the list, where it stands on screen. Traversal
does not look at visibility, opacity or `IsHitTestVisible`: an element that is
focusable and has a non-negative index is in the ring, drawn or not.

`FocusEvent` and `BlurEvent` are dispatched **directly** to the element — they do not
bubble. Read state from them rather than deriving it from clicks: click already focuses
the nearest focusable ancestor of what was hit (or, on a label, its field), so Tab and click share one path and
stay in sync. `FocusEvent.Reason` says how focus arrived — `Next` (Tab), `Previous`
(Shift+Tab), `Pointer` (a press) or `Programmatic` — for an element with a tab order
of its own inside it, such as a web page, which starts at its first stop on `Next`
and its last on `Previous`.

**A finger moves the focus at its tap, not its press**, as Android does: a press may be a
scroll starting, and a field focused at the press brought its keyboard up under every scroll
that started on it. The tap moves the focus at its release, before its click (the order a
mouse press has); a long press, or a press a handler captured, moves it at once; a scroll, a
pan or a slide moves nothing. A control that focuses itself in its `PointerDown` handler
calls `FocusOnPress(evt)`, not `Focus()`, so a finger's press leaves the focus to the window
(docs/design/SOFT-KEYBOARD.md §14).

---

## Where Tab goes on from

From what has the focus. **With nothing focused, from the last click**, as in a browser: a click on a text, a picture
or an empty spot takes the focus off everything, and the next Tab goes to the first control after it, Shift+Tab to the
one before it. Until 2026-12-28 that Tab went to the window's first control.

- **On a box's own ground**, between two controls or beside one, it goes by where the click was: to the control
  that comes next, below or further along the line. Under a box's last control that is the first one after the box.
- **In a text with links**, to the next link.
- **Inside something that takes the focus itself**, a pane, a list or a dialog, Tab goes on from the click in it
  and not from its first control.
- **On an element with a negative `TabIndex`**, a line of code that can be selected say, from that element, however it
  took the focus.
- **A focused element that leaves the tree** leaves its place: after a click on a row's Delete, Tab goes to what came
  after the button. Text that is replaced after a click on it does the same.
- **Once Tab has moved the focus, the click is over.** A focus that code moves does not end it: when a dialog or a menu
  bar gives back none, Tab is where the user clicked.

The order after a click is the document's, whatever the `TabIndex` of what follows. `Window.FocusEdge` starts at an end,
and so does Tab after a new `SetRoot`, or after a `ClearFocus()` with no click since the last Tab. A press on a scroll bar or on a
popup's own ground moves no focus, and no place either.

A click looks once at the children of the box it hit, and Tab finds the place on the walk of the tree that it makes
anyway. Nothing is allocated for it.

---

## A box that is a button: `Pressable`

```csharp
Box.New().Pressable(Open).Children(poster, Text.New("Films"));
chip.Pressable(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));   // under the chip, from a key
```

A click, Enter or Space runs the action; Tab stops at the box; it wears the focus ring and, unless
it has a cursor of its own, the hand; and a screen reader is told of a button, named by the text in
it. A box with only a picture or a glyph needs an `AccessibleName`. `ButtonElement` does the same
and comes with the theme's look: use `Pressable` for a card, a chip or a tile that look does not fit.

- **`OnClick` on a box is the mouse's alone.** It takes no focus, and the analyzer `HULTUI004` warns
  about it. A box that listens to clicks and is no button, as a dialog's backdrop, says so with
  `.On<ClickEvent>(...)`, which the analyzer leaves alone.
- **Not on a list's rows.** Each would be a Tab stop. Let the list have the focus and move a cursor
  through its rows (`CurrentIndex` or `SelectedIndex`), or make the cursor's row the one Tab stop and
  give the others `TabIndex = -1`. The analyzer says nothing of rows made in a list's `RenderWith`.
- **Its own keys only.** Enter on a button inside the box presses that button. Enter with Ctrl, Alt,
  Super or Shift is someone's shortcut and goes on.
- **A key's click** has its `Position` just under the box's bottom left corner, and the key is spent
  (`Handled`, and it stops there).

---

## The focus ring

The window draws the theme's two-ring visual (`Theme.FocusVisual`) around **whatever holds the
focus**. `ShowsFocusVisual = false` turns it off for an element that shows its focus another way: a
border that changes, a cursor of its own, a tint. The framework's fields, check boxes, sliders and
other controls that do so have it off; a read-only `TextArea` or `RichTextEditor`, which draws no caret,
has it on. Until plan 25's step 2.4 an element had to ask for the ring, and
a box, a list or a selectable text made focusable took the focus unseen.

**A terminal has it only while its cursor is off the screen**, because the program hid it or it is scrolled out of
view. Its solid cursor shows the focus otherwise. The ring comes half a second after the cursor goes, so a program
that hides it to redraw brings none ([design/TERMINAL.md](design/TERMINAL.md#input)).

It is drawn over the element's own layer and under what is open above it, so a menu covers the ring of
what it was opened from. Of an element half scrolled out of a scroll view it goes round the half that
shows, and round an element at the window's edge it is drawn inside.

With `KeyboardOnly`, the default, the ring shows only while the keyboard is in use, the rule
browsers use for `:focus-visible`:

- **A pointer press hides it**, so a clicked button does not wear a ring.
- **Any key press shows it**, on whatever has focus and wherever a handler moves focus
  next: Tab, an arrow through a tab strip, Escape closing a dialog. Until 2026-10-05 only
  Tab and Shift+Tab did, so a control whose arrow keys move focus moved it unseen after
  a click.
- **A modifier alone does not, nor a chord with Ctrl, Alt or Super**: Ctrl+C after a click
  stays ringless. Shift counts (Shift+Tab, Shift+arrow).

`KeyboardOnly = false` draws it however focus arrived.

---

## Links in text

The links of a label (`Text.Links`) and of a read-only `RichTextEditor` are Tab stops, though they are
ranges of text and not elements:

- **Tab and Shift+Tab** go from link to link inside the element, in reading order, and out past the last
  one that way. A read-only editor is a stop itself first, for the arrow keys to scroll it, and its links
  come after. After a press in selectable text, Tab goes on from the caret, as in a browser, and after
  one beside the links of any other text, from there.
- **Enter** follows the link the keyboard is on. The key is then `Handled`.
- **The ring** goes round the link, a box a line for one that wraps, and by the rule above: not after a click.
- **A link out of sight is scrolled in**, in the scroll views round the element and in the editor's own.
- **The element holds the focus** the whole time: `Window.FocusedElement` is the label, and no `FocusEvent`
  comes for a step between two links. A reader is told the link has it (see "What a screen reader is told
  has the focus").
- **On a D-pad window** ↓ and → step to the next link, ↑ and ← to the one before, and past the ends the
  focus moves on as usual.

**In a list the arrows walk, keep the rows' links out of Tab's way**, or every visible row's link is a stop
between the list and what follows it. Set `IsFocusable = false` on the label after its links: a click on
the link still follows it, and leaves the focus with the list. Then offer the same link another way for
the keyboard, as Junction does: its log's tickets are links in the commit's own view, which Enter opens.
`TabIndex = -1` leaves the links to a click and `Focus()` alone, as it does any element.

**An editable `RichTextEditor` and a terminal keep Tab and Enter for themselves.** Their links open by
Ctrl+click, by a screen reader and from the context menu. In a terminal's selection mode (Ctrl+Shift+M) Tab and
Enter are the links'.

---

## Out of a terminal

A `TerminalElement` gives Tab to the program in it, which needs it. So it has other keys, which its context menu
shows and a screen reader is told:

- **Ctrl+Shift+L** moves the focus to the next control.
- **Ctrl+Shift+M, then Shift+Tab** goes to the previous one. This starts the selection mode, where Tab and Shift+Tab
  go from link to link on the screen and then out.
- **Your app decides.** Both can be changed (`TerminalElement.Shortcuts.Rebind("leave", ...)`), both are offered to the
  terminal's ancestors first, and an app with a key of its own out of the terminal can go on using it.

All the keys are in [design/TERMINAL.md](design/TERMINAL.md#input).

---

## Out of a text area that indents

A `TextArea` with `.TabIndents()` keeps Tab and Shift+Tab for its text. The keyboard leaves it by:

- **Escape, then Tab or Shift+Tab.** Escape does nothing in the area and is not `Handled`, so it still closes a dialog round it.
- **Ctrl+M, then Tab or Shift+Tab.** Ctrl+M gives Tab back to the window until the focus has left. The context menu shows it and a
  screen reader says it, as no one would guess it.

Turn `TabIndents` on for code and the like only. In a field for prose Tab goes to the next field, and a form with one that does not
is a surprise. See [ELEMENTS.md](ELEMENTS.md#editing-code).

---

## Tab reaches your handler first

On Tab the window dispatches an ordinary bubbling `KeyDownEvent` to the focused
element (or the root when nothing is focused) **before** it moves focus. A handler
that sets `StopPropagation` cancels the default traversal, the way a browser's
`preventDefault` on a Tab keydown does. So an app-level "Tab switches pane" binding
works — as long as it stops propagation; otherwise the pane switches *and* focus moves.

While an element is focused, every key event dispatches to it as target and bubbles up
to the root. Handle keys on the element with `On<KeyDownEvent>` and set
`StopPropagation` when the root must not act on the same key.

**Keys typed into a field still bubble**, so the root sees them — a search box's Up and
Down drive its list that way. Two things say what the field did with one:

- `KeyDownEvent.TargetTakesText` is true when the key went to an element that types text
  (an editable text field, area or rich text editor, a number field, a terminal; not a
  read-only viewer). A key there that types a character (no Ctrl, Alt or Super) matches no
  `KeyChord`, so a one-letter window shortcut does not fire while the user types; Ctrl, Alt
  and Super chords, function keys, Escape and Enter still do. An element armed only by
  `AcceptsTextInput`, such as a list with type-to-search, does not take typed text: its keys
  match chords as before.
- `Handled` is set on the keys a text field or area acted on: its caret's moves,
  Backspace, Delete, Enter in an area, Ctrl+A, the clipboard and undo. They bubble on; a
  handler that would act on the same key checks `e.Handled` and leaves it. A button sets it
  on the Enter or Space that pressed it, and a check box or radio button on its Space (since
  2026-11-21): before, Space on a focused button in Aperture pressed the button and the
  root then played the card under the cursor as well.

A text area leaves Enter with Ctrl or Alt to the app (a send, a submit): it types no
newline, where it typed one before the app's handler sent the text with it.

**A host that shows the window among things of its own, such as a game, asks whether a key was used.**
`Window.SendInput` handles an input and returns that answer; `Window.HasUiAt` says whether a point is the
UI's. Three things to know:

- **Set `Handled` on every key your handler acts on.** A handler that marks nothing leaves the key to the host too,
  so the game acts on it as well.
- **Tab does not wrap there.** Past the last element nothing moves and the key is not used, so the host can go on
  to its own next control. The same goes for an arrow at the edge with `ArrowKeysMoveFocus` on.
- **While the user types,** letters, digits and the caret's keys are used. Escape, Enter, function keys and Ctrl, Alt
  and Super chords are used only when something in the window took them.

The rules are in [design/HOST-INPUT.md](design/HOST-INPUT.md).

---

## Scrolled into view

**What Tab focuses is scrolled into view, on every window**, as a browser does. After the next
layout, in the same frame (so no frame shows it hidden), each scroll view the element is in
scrolls it in, innermost first, by the least scroll: down or up, and across where the content
is wider than the view. A field already in view moves nothing; one taller than the view shows
its top. A list's own header, and an element in a sticky one that is stuck (a toolbar held at
the top of a form), shows where it is held: the view does not scroll for it on that axis.
Until 2026-12-17 only a D-pad window did this, and Tab walked the focus and the caret below
the bottom edge of Organizer's own-food editor, a dialog whose body is a scroll view of fields.

| How the focus arrived | Scrolled into view? |
|---|---|
| Tab, Shift+Tab, `Window.MoveFocus`, `Window.FocusEdge` | Yes, on every window |
| A D-pad's arrow, or anything else on a D-pad window (`ArrowKeysMoveFocus`) | Yes: on a TV the focus is the only cursor |
| A press, mouse or finger | No: the user pressed what they can see, and a jump under the pointer surprises them. A browser's click does not scroll either |
| `Field.FocusFirstError` | Yes, and the ring shows: the user did not choose the field, and it may be out of sight |
| `Element.Focus()` from app code | No (a browser's `focus({ preventScroll: true })`): the app chose the element, and may have chosen the scroll too |
| A popup that scrolls opening, or a window that shrinks round it | Yes, inside the popup: what has the focus stays in view (docs/ELEMENTS.md, "Popups in a small window") |
| An overlay closing and giving the focus back | No: the user is back at the scroll they left, as with a browser's dialog |
| A screen reader's focus request | No: it arrives as `Focus()`. A reader asks for the scroll itself (UIA's ScrollItem, TalkBack's show on screen), which `ScrollElementIntoView` makes |
| Any focus move to a field while a soft keyboard is up | Yes, above the keyboard (docs/design/SOFT-KEYBOARD.md §3) |
| No focus move: typing, or a key that moves the caret, in a rich text editor | The caret, not the editor: see below |

A key's reveal follows the focus to where the move left it, so a focus handler that hands the
focus on is followed. A press before the frame lays out puts the focus on what was pressed, and
the Tab's reveal is dropped. With a soft keyboard up, the keyboard's reveal runs after the
key's, and its viewport, less what the keyboard covers, is the one that holds.

**The caret of a rich text editor is followed.** An editor that is as tall as its text (`AutoHeight`)
leaves the scrolling to the page, so the page keeps the caret in view, as a browser does for a text
field that grows. It is done after the layout of the frame, by the least scroll, in each scroll view
round the editor; with the first or the last line comes the editor's own edge. PageUp and PageDown
move by what is seen of the editor, not by its height.

| What moved the caret | Does the page follow? |
|---|---|
| Typing, an input method's text, a paste, Undo and Redo, a toolbar's or a menu's command, the arrows and the other caret keys | Yes, when the editor has the focus |
| A find bar's match (`RevealSearchMatch`) | Yes, though the bar has the focus |
| A press or a drag, touch handles, Select all, ticking a task's box | No: the user is looking at where they pressed. A drag past the edge still scrolls |
| A picture arriving, pasted or loaded, above the caret | Yes if the caret was in view, so that it stays there; no if the user had scrolled on |
| A document the app hands in | No |

`TextArea` with `GrowsWithContent` does not do this yet: the page shows it when it takes the focus,
and stays there as the text grows.

To show an element the app focused, scroll it in yourself after the frame that laid it out:
`ScrollViewElement.ScrollIntoView(child)` for the view it is in.

**Inside a transform, and a host of its own.** The reveal goes by the drawn box: a scaled or
moved subtree's box is mapped through its `Element.Transform` on the way up, so Tab into a
zoomed-out panel scrolls the page by what the panel draws. An ancestor that shows its
descendants in its own way — a diagram surface that pans its camera — implements `IRevealHost`.
The walk asks the nearest one with the target's drawn box in the host's own layout space; when
`Reveal` returns true, the walk goes on from the host itself, so the scroll views above show
it. A reader's ScrollIntoView (`ScrollElementIntoView`) asks hosts the same way; it ignores
sticky shifts, as it did before.

---

## Scrolling with the keys

**A scroll view that nothing in it can scroll is a Tab stop**, as in browsers: one with more than it
shows and no Tab stop inside. A virtual list is one too. While it has the focus, the arrows scroll by
a wheel notch (`ScrollSpeed`; a list by a row), PageUp and PageDown by a page less that, Home and End
to the ends. A view that scrolls only sideways goes across with the page keys too.

- **They are the view's keys, before your handler's**: the user put the focus there to scroll. At its
  end the view around it goes on, as with the wheel.
- **It comes and goes with the content.** A view that gets a button, or room for all it has, is no
  stop any more; one that has the focus then keeps it until the focus moves. `IsFocusable` stays false. One
  whose content is all disabled is a stop, also when it is disabled with it: the keys scroll it as the wheel does.
- **`TabIndex = -1` keeps a view out**, for one that something else scrolls. Give one that stays a
  stop an `AccessibleName`: a screen reader says it.
- **A list whose cursor your keys move is no stop**: one with a `CurrentIndex` or `SelectedIndex` and a
  key handler on it or above it, as a palette's rows under their field, and one with
  `TakesAncestorFocus`. Nor does the framework scroll a list that you made focusable, unless you
  turned `KeyboardScroll` on.
- **A click does not focus it.** Tab does, and `Focus()` from code. A dialog or a popover opens on its
  first control, not on such a view.

**A scroll key that nothing used scrolls the view the focus is in**, once every handler has had it and
none set `Handled` or `StopPropagation`: an article with one link at its top reads on with PageDown.
In a field only PageUp and PageDown do so, and the arrows, Home and End stay the caret's. Set `Handled`
on a key you act on, or the view scrolls as well.

It costs nothing in a frame. Tab, which walks the tree anyway, finds the views as it passes them.

---

## The D-pad: `Window.ArrowKeysMoveFocus`

On a TV remote there is no Tab. With `Window.ArrowKeysMoveFocus` on, a bare arrow that nothing
used (neither `Handled` nor `StopPropagation`) moves the focus to the nearest focusable element
that way, by Android's `FocusFinder` rule over `WindowBorderBox`, within the scope Tab walks, and
scrolls it into view. It is on by default where a D-pad navigates (an Android TV: no touch screen,
D-pad navigation) and off elsewhere. A window with it on also:
- focuses its scope's first stop when nothing has the focus, and keeps it near where it was when a
  rebuild takes the focused element away
- scrolls whatever takes the focus into view, however it took it (see "Scrolled into view")
- shows the focus ring without a key first
- opens a field's keyboard on OK (Enter), not as the focus reaches it, and does not pass that OK
  to the field as its Enter

What the D-pad reaches is what a reader reaches: nothing in a subtree marked
`AccessibilityHidden` (a page under a sheet), and nothing scrolled out of a scroll view the focus
is not in.

A control keeps the arrows it uses by marking them, as every framework control does. On a D-pad a
slider leaves Up and Down, a closed dropdown or date picker leaves Down (Enter opens it), and a
virtual list with keyboard scrolling leaves the arrows of a focused row inside it to the focus. A
scroll view that has the focus itself scrolls to its end, and there the arrow moves the focus on.
Design and the rule's details: `docs/design/DPAD-FOCUS.md`.

---

## What a key event says

`KeyDownEvent.Key` is a **position**: the key where that letter sits on a US keyboard,
whatever the layout prints on it. The rest says what the key means:

| Member | What it is |
|---|---|
| `Key` | The position (`KeyCode.Y` is QWERTZ's Z key). Keypad keys are `Numpad0`…`NumpadEquals`, with NumLock on or off. |
| `LayoutKey` | The character the key types on the layout, Shift and AltGr applied, Ctrl and Alt ignored: `'z'` for that QWERTZ key. **Match shortcuts against this.** 0 for keys that type nothing, or when the platform did not say. |
| `Modifiers` | Shift, Ctrl, Alt, Super, and the CapsLock and NumLock states. |
| `ModifierKeys` | The same with left and right apart, and `AltGr`. AltGr is not Alt: with it held, `Modifiers` has no Alt, so an Alt+2 shortcut does not fire when a Swede types `@`. |
| `Text` | The text the keystroke typed, which still arrives next as a `TextInputEvent`. Empty for a key that types nothing; null when the platform cannot say. |
| `Digit` | 0–9 for the number row and, with NumLock on, the keypad; null otherwise. |
| `ScanCode` | The physical key as SDL reports it (the USB HID usage), for keys `KeyCode` has no name for. |

A Ctrl+Z binding written as `e.Key == KeyCode.Z` fires on QWERTZ's Y key; write
`e.LayoutKey is 'z' or 'Z'` and fall back to `Key` when `LayoutKey` is 0 (the WinForms
host and synthesized keys give none) — or let `KeyChord` do it, below.

---

## Shortcuts: `KeyChord` and `ShortcutMap`

A `KeyChord` is one shortcut — a key and its modifiers — and `chord.Matches(e)` applies the
rules above so a handler does not have to:

- **The modifiers must be exactly the chord's.** `new KeyChord(KeyCode.C)` is c, not Ctrl+C.
  Switching on `e.Key` alone is the trap this replaces: a view whose `c` checked out a branch
  checked it out on Ctrl+C too. On macOS Super counts as Ctrl, so ⌘ works wherever a chord says
  Ctrl (the text fields' own keys read Ctrl alone, and macOS is not supported); on Linux and
  Windows Super is a modifier of its own and Super+F5 is not Ctrl+F5 (`KeyChord.SuperIsCtrl`). CapsLock and NumLock never count; AltGr is not Alt.
- **A letter is the letter printed on the key** (`LayoutKey`, falling back to the US position).
  **Any other key is a position.** **A digit** is the number row or, with NumLock, the keypad.
- **A character chord**, `KeyChord.Of('+', KeyModifiers.Ctrl)`, is the symbol the layout
  types, Shift ignored — for keys that mean their symbol, as zoom means +. On a Swedish keyboard
  `+` has a key of its own, at the US `-` position: matched by position, Ctrl and + zoomed out.
- **Typing is no shortcut.** A letter, digit, Space or character chord without Ctrl, Alt or Super
  does not match a key typed into an element that types text (`e.TargetTakesText`): the
  user is typing it. The same chord matches when the keyboard is anywhere else.

**Two ways to write one.** `ToString()` is for settings files: the same in every language
(`Ctrl+Shift+P`, `Alt+↑`, `Ctrl+,`, a bare letter as typed: `m`), and `KeyChord.Parse` reads it back,
along with the older spellings settings files hold (`Digit1`, `PgUp`, `cmd+p`). `ToDisplayString()` is
for people: the keys' names in the app's language (`Strg+Umschalt+P`), and on a Mac its signs (`⇧⌘P`).
In English on Windows and Linux the two are the same text, so a mix-up shows only in another language.

A `ShortcutMap` is an app's table of them — id, group, title, chords — and the one thing both
the handlers and the hints read, so a key cannot be shown one way and bound another:

```csharp
var keys = new ShortcutMap();
keys.Add("palette", "Global", "Command palette", new(KeyCode.P, KeyModifiers.Ctrl));
keys.Add("mr.approve", "Merge requests", "Approve", new(KeyCode.A)).Legend("approve");
keys.Add("view", "Global", "Views", digits).Shown("1 – 7");

if (keys.Matches("palette", e)) { TogglePalette(); e.StopPropagation = true; }
button.Tooltip($"Search & commands ({keys.Keys("palette")})");
```

**In a menu**, `ContextMenuItem.Chord` takes one chord and shows it in the app's language. For a command
with several keys, or keys that a user can change, give the map's text: `ShortcutHint = keys.Keys("save")`.
Neither binds the key.

**Checking the command key by hand.** A handler that reads the modifiers itself asks two
different questions. *Is the command key held?* (Ctrl-click, Ctrl with an arrow):
`KeyChord.IsPrimaryHeld(e.Modifiers)`, which is Ctrl, or ⌘ on a Mac. *Is this a plain key?*
(type-to-find, n for next): a mask that keeps Super in it,
`(e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Super)) == 0`, with Alt added where Alt also
disqualifies. Do not answer both with `Ctrl || Super`: it makes Super act as Ctrl on Linux and
Windows. Do not answer both with `IsPrimaryHeld` either: Super+N would then act as N.

The map answers questions; the app still walks its overlays and views in its own order and
asks where it used to compare `e.Key`. `Find(e, group)` returns the first match in table order.
`Legend(group)` gives a panel's key-and-word row.

**In more than one language**, give the title as a function: `keys.Add("save", "File", () => T.Save, ...)`.
It is read each time, so the map and the keys a user chose stay when the language changes. The group is
an id to look up by, not a heading to translate: the app writes the heading.

**Rebinding.** Mark a shortcut `.CanRebind()`. `Rebind(id, chord)` takes the chord from whatever
rebindable shortcut in the group had it (that one goes back to its default, or to none when its
default is the chord) and **refuses** a chord held by a shortcut that is not rebindable — put the
app's fixed keys in the map too, so a command can never land on Ctrl+C. `SaveOverrides()` /
`LoadOverrides()` persist only the changes, as id → chord text; `Clone()` gives an options page a
draft. `KeyChord.From(e)` turns a captured press into a chord, null for a modifier alone.

`VideoPlayer.Shortcuts` is the player overlay's map, for an app's help to name. Its titles are in the
app's language (`MediaStrings`), and its group is always `"Player"`.

---

## Traps

### "The first Tab does nothing"

With `FocusedElement` null and nothing clicked yet, the first Tab lands on the *first* focusable in order —
often the region that already looks active, so nothing visibly changes. If an app
derives its active region from focus, give the active region focus programmatically
when nothing holds it (from `OnAfterBuild`, guarded as below), so the next Tab actually
moves.

### Focusing a detached element kills the keyboard

`Ref<T>.Current` is **never cleared on unmount** — it is only ever assigned — so after
a rebuild drops an element the ref still hands you the dead instance. `Focus()` does
not notice: it needs `IsFocusable` and *a* `FocusManager`, and the manager is stamped
onto every element by the style pass and never removed. Focusing a detached element
therefore **succeeds**. From then on the window routes every key to it, the bubble
path is one element long, and nothing reaches the root's handlers: the whole keyboard
goes dead, with nothing in the log.

It bites in views that *replace* the previous tree rather than layering over it (a
full-window diff, a wizard), where an "auto-focus the active pane" fallback re-focuses
the pane that was just unmounted. Two rules:

1. Before focusing anything held across frames, ask **`Window.IsInTree(element)`**. A
   non-null ref is not proof the element is on screen.
2. A close that swaps back to the old tree **cannot focus in place**: the replacement
   elements are built *after* the handler runs. Record the intent and focus in the next
   `OnAfterBuild`.

### `Window.SetRoot` does not unmount, and does not clear focus

Replacing the root drops the old tree without running `OnUnmounted`, disposing
component effects or clearing focus. `FocusedElement` can still point into the
discarded tree afterwards — the detached-focus trap above by another route. Call
`ClearFocus()` (or focus something in the new tree) when you swap roots, and prefer
rebuilding one component over swapping roots for view changes.

A tree you swap back in is drawn again as a new one is. `SetRoot` marks it for style, layout and
paint, and tells it of a display scale change or font registration it missed while it was away.
Before, a tree drawn earlier came back with nothing marked. The window kept showing the tree it
replaced until an input or a screen reader's frame happened to draw one. The tree also kept the
old window size and theme.

### Blur fires during reconciliation

When a patch removes the focused element, `BlurEvent` fires synchronously from inside
the reconcile. A `MarkDirty()` called from that handler is deferred to the end of the
pass rather than nesting, so it is safe — but it lands a moment later than the call.
For anything that must not run mid-reconcile, defer with
`Application.InvokeOnMainThread(...)`.

### A rebuild that clears `IsFocusable` leaves the element focused

Reconciliation copies `IsFocusable` and `TabIndex` from the new build onto the retained
element without re-validating focus. Flip `IsFocusable` off on the focused element and
it stays the focus holder until something else takes it. Move focus explicitly.

### A disabled element keeps the focus it has

`.Enabled(false)` on the focused element, or on something around it, moves no focus: the element has it back
when it is enabled again, as in a form that is disabled while it saves. Until then its keys go to the elements above
it, it asks for no text input, and Tab goes on from its place. It cannot be focused in the
meantime: `Focus()` and a click do nothing. An element that will not be enabled again should not keep the
focus: call `Focus()` on what comes next.

### Overlays

Clicking non-focusable space in the main tree clears focus; inside an overlay (a
context menu, a popover) it does not, so a popover's field keeps focus while you click
around its own chrome, and Tab goes on from the field. A dialog takes the focus itself then, and Tab goes on
from the click.

An overlay's content has the window's focus manager, as the root does, so `Focus()` works
inside one: call it on a dialog's field after `Dialog.Show` returns, and what is typed goes
there. When an overlay closes holding the focus, the focus goes back to what had it when the
overlay opened, if that is still in the window, and otherwise nowhere: never left on the
overlay's elements, which have gone (the detached-focus trap above). A dialog that fades as it
closes gives it back before it fades: what fades is only its picture. Until 2026-10-04 overlay
content had no focus manager, `Focus()` inside a dialog did nothing, and a dialog's field
took the keyboard only when clicked.

**A modal overlay holds the keyboard** (`ShowOverlay(..., modal: true)`, which is how
`Dialog.Show` presents every dialog). Tab and Shift+Tab cycle through its controls and
never reach the page behind it, and keys go to it even when the focus is somewhere it does
not reach — nothing focused, or a page element focused from code while the dialog is up —
so the page's own shortcuts cannot fire underneath. Any other overlay is a Tab scope once
it holds the focus: Tab from a field in a popover cycles in the popover.

A key that belongs to the whole window whatever holds the keyboard (a "lock now" shortcut)
goes on `Window.PreviewKeyDown`, not on the root: an overlay's content is not under the root,
so a root handler, capture phase included, never sees a key typed in a dialog or a popover.
The preview sees every key first, after DevTools' F11 and F12 only; `StopPropagation` there
ends the key, holds back the text it would type, and keeps a Tab from moving the focus. An
idle timeout listens to `Window.InputActivity`, raised for every key, text, pointer and wheel
input before it is routed, which nothing stops.

A dialog takes the keyboard when it opens: its first control, or the dialog itself when it
has none, also where a long text above the control is a Tab stop — the panel, which a screen reader is told has the focus as a dialog named by its
title (until 2026-10-27 the scrim took it, a pane with no name to a reader); it is not a Tab
stop. Content that wants a particular field focuses it after `Dialog.Show` returns and
wins. **Escape closes it** with the default result (`DialogOptions.DismissOnEscape`, on by
default), after everything inside has had its turn: a dropdown closing its list, or a panel
that answers on Escape and stops it, keeps the key. The panel is announced as a `Dialog` to
screen readers, named by its title for `Confirm` and `Alert`, unless the content set a role
of its own.

---

## Menus take keys, not focus

An open context menu takes ↑ ↓ ← → Home End Enter Space Esc Backspace Tab and typed characters
without moving the focus: `FocusedElement` stays where it was, and nothing blurs. Characters are the
menu's whether they match or not, and their text is not delivered. Function keys, and Ctrl and
Super chords of any other key, still reach the focused element. The keys that open a menu are
`Window.ContextMenuKeys` (Menu and Shift+F10); a handler that stops them keeps them. Assistive
technology's focus follows the menu's highlight.

**In a focused list the keys open the row's menu.** The menu is the one a right-click on the row the
keyboard is on opens: that of the list's `CurrentIndex`, else its `SelectedIndex`. It is the row's own
menu, else the nearest one above the row (the list's among them), never that of an element inside
the row. It opens under the row, on its first item, and the focus stays on the list, so Escape gives
a reader the row's item again. A row off screen is scrolled in first, by the least scroll; when no
menu opens, the list scrolls back. A list with neither index opens what it did: its own menu under
its box, or nothing. Only a list that **holds** the focus is asked. A list whose keys come through a
focused ancestor (`TakesAncestorFocus`, Vesper's pane) or through nothing at all is not asked. To
reach row menus from the keyboard, let the list hold the focus while nothing else does, or handle the
keys yourself, as Vesper and Aperture do.

Junction does the first in every view with a list: History's commits, the Files and Commit trees, the
Changes list, and the Branches and Tags tables. The shown view's list is focused from `OnAfterBuild`
when `FocusedElement` is null, it is in the tree (`Window.IsInTree`), and no panel or dialog of the
app's own is over the view; it is a Tab stop with no ring, and takes no key itself, so the app's own
handler walks it as before. A field, the find bar or the diff that holds the focus keeps it, and a
warm-up of the views not shown builds no list, so it moves nothing. A panel the app draws in its own
tree (not a window overlay) leaves the focus where it was, so a list that held it as the panel opened
still holds it: the app's key handler stops the Menu key and Shift+F10 on it while a panel is open,
or a row's menu would open over the panel for a row behind it. The rows of a plain scroll view
(Junction's Remotes, Reflog, Submodules, Worktrees and merge-request panels) and the blame lines (a
list with no cursor) have no keyboard row, so their menus are still the pointer's: the view is a Tab
stop, which scrolls it. Junction's
sidebar, a plain scroll view too, gives the focus to its rows instead: each is focusable, the
cursor's is the one Tab stop (the others have `TabIndex` -1), its arrows move the focus from row to
row, and the keys open the focused row's own menu under it, as for any focused element.

---

## Text input follows the keys

The window arms the platform's text input (the IME, dead keys, and on SDL the text-input
events at all) for the element the keys go to: the focused element, or a modal overlay's
content while the focus is behind it, or the root with nothing focused. Without it an
element gets key downs only, and **a key that types sends no characters**. What is armed is,
in order:

1. what a framework typing element asks for itself: a `TextInputElement` its `InputKind` (a
   masked one a password), a `TextAreaElement` and the rich text editor several lines of text,
   a `NumericUpDownElement`, the terminal and a web view that takes keys theirs. A request set
   on one of these is ignored, so a password field is never armed as text;
2. else the element's own `AcceptsTextInput`;
3. else the nearest ancestor's `AcceptsTextInput`.

No request means none. A control's own type opts in by overriding the `protected internal`
`WantsTextInput` (it asks for text); any element, a sealed list included, by
`AcceptsTextInput`. Such a control's own request outranks its `AcceptsTextInput`, so one that
needs a password asks with `AcceptsTextInput(TextInputKind.Password)` alone. The window hands a
text box the clipboard as it takes the focus.

```csharp
var list = VirtualListElement<FileRow>.New().Items(rows).RenderWith(Row).FlexGrow(1);
list.IsFocusable = true;

var panel = Flex.Column().Children(list, statusLine)
    .AcceptsTextInput()             // the focused list inside gets text, dead keys and the IME
    .OnTextInput(e =>
    {
        search.Append(e.Text);      // "é", "ß", "你好": what the layout or the input method typed
        JumpToFirstMatch(search.Text);
        e.StopPropagation = true;
    })
    .OnTextEditing(e => statusLine.Content = $"Search: {search.Text}{e.Text}");
// With no TextInputArea, the candidate window opens under the panel, beside its status line.
```

A request covers everything inside it: a focused button inside the panel also arms text
input, and its typed text bubbles to the panel. A container that wants text from one child
only checks `e.Target`, or the request goes on that child. While a request (not a framework
typing element) has armed the input, the input method's candidate window goes to its
`TextInputArea`, a rectangle in its content box, or the whole content box; the window pushes it
as it arms and after each layout. The typing elements place it at their caret.

A read-only field takes no typing, so it arms nothing, whatever its ancestors ask: it is a framework
typing element, and its own answer (none) wins. A disabled one arms nothing either. On a D-pad
(`ArrowKeysMoveFocus`) an element the arrows reach arms nothing until OK opens it (a field)
or a press does; docs/design/DPAD-FOCUS.md §3.

The window owns arming. It runs the rule as the focus moves, as a request or a field's kind
changes, as a modal overlay opens or closes, and as `SetRoot` replaces the tree. A different
request starts input at once; no request stops it at the end of the pass, so focus that leaves
and comes back within one pass (a `ClearFocus()` then `Focus()`) makes no call, and the input
method does not restart. Code that calls `Window.TextInputHost.StartTextInput` or
`StopTextInput` itself is overruled at the next run.

Two things keep a key from doing two jobs on an element that takes text:

- `KeyDownEvent.IsComposing` (and `Window.IsComposing`) is true while the input method shows a
  composition: its Enter commits a candidate and its Escape cancels one, so a list's handler
  that opens a file on Enter checks it first. It ends with the commit or cancel, a stop of text
  input, the keys leaving a text box or typing control, or the window becoming active again.
  Keys are still dispatched while it is true, as a browser's are. An open context menu takes no
  type-ahead or mnemonic from such a key.
- `KeyDownEvent.SuppressText()` drops the text the key typed, for a key a handler uses that also
  types (Space marking a row). The text input right behind the key is dropped when it is the
  key's `Text`, as for a key `Window.PreviewKeyDown` stops; when `Text` is null or empty (an input
  method has the key, the WinForms host, a late character) nothing is dropped. `Handled` and
  `StopPropagation` drop no text.

---

## What a screen reader is told has the focus

Narrator, NVDA and Orca speak **focus moves**, not selection moves. A key that walks a list or a
menu moves its selection while the element focus stays put, so the bridges tell the reader the
focus is on the container's **current item** (`AccessibilityNode.CurrentItem`), as a WPF list
box's item has the keyboard focus:

| What holds the focus | What the reader is told has it |
|---|---|
| A list (or table) over a `VirtualListElement`, item nodes or served on demand | its `SelectedIndex` item (a multi-select list's cursor); the list itself while that is -1 |
| An open context menu or menu bar's menu (it takes the keys; the element focus stays where it was) | its highlighted entry; a submenu's once an entry of its own is highlighted; the menu itself while none is |
| A label, a read-only rich text editor or a terminal in its selection mode, with the keyboard on one of its links | that link; the element itself while it is on none |
| A `MenuBar` with the keys (F10, Alt), no menu open | the title ← and → are on |
| A focusable element above a list built with `.TakesAncestorFocus()` (a pane that walks the list's cursor) | that list's `SelectedIndex` item |
| An element inside a row of a list (the open row) | that element, as everywhere else |

So **give a list the focus**, or mark it `.TakesAncestorFocus()`, when its keys walk the
selection: a view whose arrows move a list from the root's key handler with nothing focused tells
a reader nothing. Meridian's History list takes the focus when its view opens; Junction's view lists
(History, the Files and Commit trees, Changes, Branches, Tags) whenever nothing else holds it
(focused from `OnAfterBuild`; a Tab stop, no ring); Vesper's Detail list takes its pane's. A list
whose rows are composite (`RowsAreComposite`: Junction's trees and Changes list) has no item nodes, so
a reader is told the list itself, by its name, as it takes the focus, and is not told the cursor's
moves. The
current item moves with the selection, patched in place with no tree built; the bridge raises the
focus event once a frame, after the items' selected states. The full rule is in
`docs/ACCESSIBILITY-PLAN.md` ("The reader's focus is a list's or a menu's current item").

**A pointer press that moves the focus is told at its release.** The press focuses; the app acts on
the click. So the reader hears the move at the end of the frame the release is handled in, after
the click's changes ("Personalization, selected", not "not selected"), and until then UI Automation
answers the element the focus left. A drag, a key, the window coming to the front again or a second
without the release tell it sooner. Keyboard and programmatic moves are told in their own frame.
A selection made on the press or on the click is read with the move either way.

**A `MenuBar` gives the keyboard back** to what had it before F10 or Alt, and to nothing when nothing
had it: it keeps no focus of its own, so a reader is never told the bar.

---

## Testing focus

Headlessly, `Tab` is a key like any other: inject it, then read
`Window.FocusedElement` or the a11y snapshot's focused node. Read **live** elements
through the window's tree, not the ones your `Build()` returned — after a rebuild those
are discarded twins, and asserting on them is the detached trap in test form.
