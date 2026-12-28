# Soft keyboard and touch text editing — design note

**Status (2026-11-26): approved by the user, all six recommendations in §6 taken. Built and
headless-tested: §2 and §3 (§8), §4 (§9). Checked on the emulator
(`spikes/AndroidHello/scripts/keyboard-check.ps1`); not yet on the phone.** Plan 20, phase 4
(`docs/plans/20-mobile-support.md` §2.4). It builds on the [gestures note](GESTURES.md):
long press, pan, and `PointerCancel`.

The phone user expects three things of a text field:
- the right keyboard: digits for a number, `@` for an email, no autocorrect in a URL
- the field stays in view above the keyboard, and the content under the keyboard can still be
  scrolled to
- text is selected and edited by touch: a long press selects a word, handles drag its ends, and
  a bar offers Cut, Copy, Paste and Select all

## 1. Today

- **The keyboard shows and hides already.** Focus on a `TextInput`, `TextArea`, rich text
  editor or `ITextServicesClient` calls `ITextInputHost.StartTextInput`
  (`Window.OnFocusChanged`); focus elsewhere calls `StopTextInput`. On Android
  `SDL_StartTextInput` is what shows the soft keyboard, so the spike's field typed
  (`spikes/AndroidHello/README.md`).
- **`TextInputKind` has `Text` and `Password`** (`src/HultUI.Core/Platform/TextInputKind.cs`). A
  `TextInput` asks for `Password` when `Masked`, else `Text` (`TextInputElement.InputKind`,
  internal). The text area and the editor ask for plain text input, with no kind.
  `SDL3Window.StartTextInput` passes `Password` to SDL as
  `SDL_TEXTINPUT_TYPE_TEXT_PASSWORD_HIDDEN` through `SDL_StartTextInputWithProperties`.
- **SDL 3's text-input properties** (as the SDL3-CS binding lists them):
  - `SDL_PROP_TEXTINPUT_TYPE_NUMBER`: text, name, email, username, hidden and visible passwords,
    number, hidden and visible number passwords
  - `SDL_PROP_TEXTINPUT_CAPITALIZATION_NUMBER`: none, sentences, words, letters
  - `SDL_PROP_TEXTINPUT_AUTOCORRECT_BOOLEAN` and `SDL_PROP_TEXTINPUT_MULTILINE_BOOLEAN`
  - `SDL_PROP_TEXTINPUT_ANDROID_INPUTTYPE_NUMBER`, Android's own `InputType` bits, which
    override the rest there
  - none for the IME's action (Android's `imeOptions`: Search, Go, Next, Done on the return key)
- **The keyboard covers the content.** The activity is edge-to-edge (target SDK 35 enforces it),
  so Android no longer resizes the window for the keyboard (`adjustResize`). The keyboard's
  height is the `ime()` inset. `HultUIActivity`'s insets listener reads only
  `systemBars() | displayCutout()` into `Window.SafeArea` (`docs/design/ANDROID-PLATFORM.md` §3).
  The soft keyboard is not part of the safe area (`docs/ANDROID.md`).
- **Touch text editing does not exist.** Since phase 3 a finger places the caret and scrolls;
  it never drag-selects, because that would stop a finger on a field from scrolling the page
  (`GESTURES.md` §2). A long press opens the field's own context menu (Cut, Copy, Paste), the
  gestures note's rule for any element with one. A double tap selects the word, as a double
  click does.

## 2. Input kinds

New `TextInputKind` members, each mapped to SDL's properties, with the capitalization and
autocorrect a phone gives such a field:

| Kind | SDL type | Android `InputType` override | Capitalize | Autocorrect |
|---|---|---|---|---|
| `Text` | text | — | sentences | on |
| `Password` | hidden password | — | none | off |
| `Number` | number | `NUMBER` | — | — |
| `Decimal` | number | `NUMBER \| NUMBER_FLAG_DECIMAL \| NUMBER_FLAG_SIGNED` | — | — |
| `Phone` | text | `PHONE` | — | — |
| `Email` | email | — | none | off |
| `Url` | text | `TEXT \| TEXT_VARIATION_URI` | none | off |
| `Username` | username | — | none | off |
| `Name` | name | — | words | off |
| `Search` | text | — | none | on |

- **Multiline is not a kind.** The text area and the rich text editor always ask for it
  (`SDL_PROP_TEXTINPUT_MULTILINE_BOOLEAN`), so Enter makes a new line rather than closing the
  keyboard. A `TextInput` never does.
- **`NumericUpDown`** asks for `Number` (or `Decimal` when it has decimal places); so does the
  time field, `TimePicker`, for its digits (since §12).
- **A `TextInput` says its kind** through a new property; `Masked` still wins and makes it
  `Password`.
- **The desktop** ignores every kind but `Password`, as today.
- **The return key's label** (Search, Go, Next, Done) has no SDL property. It would need a Java
  shim that replaces SDL's input connection. Enter still arrives as `KeyCode.Return` with any
  label, so §6 recommends leaving it out of this phase.

## 3. The keyboard's area

The keyboard is the `ime()` inset, read in the same listener as the safe area and passed to the
window as its own value. Two shapes were considered:

- **A. Fold it into `Window.SafeArea`.** No new API: the root shrinks above the keyboard, and
  `SafeAreaChanged` fires. But an app that pads itself by the safe area (a full-bleed background
  with `LaysOutInSafeArea = false`) would then pad by the keyboard too, and every platform keeps
  the two apart (Android's `systemBars()` and `ime()`, iOS's safe area and keyboard frame,
  Flutter's `padding` and `viewInsets`).
- **B. A value of its own (recommended).**
  - `Window.KeyboardInset` (layout units, the keyboard's height over the window's bottom edge,
    0 when hidden) and `KeyboardInsetChanged`.
  - `Window.LaysOutAboveKeyboard`, default true: the root is laid out in the safe area less the
    keyboard, as `adjustResize` did. An app that animates its own bottom bar sets it false and
    reads the inset.
  - Overlays (menus, dialogs, the edit bar of §4) stay above the keyboard either way.

**The focused field is kept in view.** When the inset grows, or focus moves while it is up,
the window scrolls the focused element into view in its nearest scroll view, in the area above
the keyboard (`ScrollViewElement.ScrollIntoView`, which exists). No API.

**The keyboard animates in** over about 250 ms. Android reports the inset per frame through
`WindowInsetsAnimation`; the window takes only the end value, so a show is one layout, not
fifteen. What is drawn under the rising keyboard for those frames is the old layout, as most apps
do.

**To check on the emulator first:** that edge-to-edge with the activity's default soft-input mode
delivers `ime()` insets to the listener. If it does not, the manifest's `windowSoftInputMode`
gets `adjustResize`, which on API 30+ still dispatches the inset without resizing.

## 4. Touch text editing

For `TextInput`, `TextArea` and the rich text editor, through one internal interface the three
implement (caret and selection rectangles, select the word at a point, move one end of the
selection, the edit items), so the window draws the handles and the bar once.

- **A tap** places the caret, as now. It also shows the **insertion handle** under the caret for
  a few seconds, which drags the caret. A tap on the handle shows the bar with Paste and Select all.
- **A long press on text selects the word under the finger** and shows the **two selection
  handles** and the **edit bar**. This replaces the context menu on text elements (§6 asks). The
  bar's items are the context menu's items, the same list (`BuildContextMenuItems`), laid out as
  a horizontal bar above the selection, or below it when there is no room.
- **Dragging a handle** moves its end of the selection, by character; Android snaps to words while
  a handle moves outwards, and so does this. A handle dragged to the field's edge scrolls the field
  (the existing `TickSelectionEdgeScroll`). The handles are overlays above the text, sized for a
  finger (about 22 DIP), in the theme's primary colour.
- **A pan still scrolls.** A finger that moves on the text without a handle scrolls the page, or
  the text area itself (`IPanScrollable`), and leaves the selection as it is.
- **The bar and handles go** on a tap elsewhere, typing, focus moving, or scrolling (they return
  when the scroll ends, as on Android).
- **No magnifier** in this phase. Android's `Magnifier` widget magnifies a `View`; SDL draws into a
  `SurfaceView`, which needs checking, and HultUI could draw its own from the frame later.
- **The mouse is unchanged.** All of this is for touch pointers only.

## 5. Public API (approved 2026-11-26; as built, one name changed: §8)

```csharp
// HultUI.Core.Platform
public enum TextInputKind
{
    Text, Password,                                       // as today
    Number, Decimal, Phone, Email, Url, Username, Name, Search,
}

// TextInputElement, beside Masked; the builder beside .Masked()
public TextInputKind Kind { get; set; }                    // default Text; Masked makes it Password
public static TextInputElement Kind(this TextInputElement input, TextInputKind kind);

// HultUI.Window, beside SafeArea (shape B of §3)
public float KeyboardInset { get; }                        // layout units; 0 with no soft keyboard
public event Action? KeyboardInsetChanged;
public bool LaysOutAboveKeyboard { get; set; } = true;
```

`ITextInputHost.StartTextInput(TextInputKind)` already exists; it gains a `multiline` overload
with a default, so existing hosts compile. The headless driver records the kind
(`TextInputHost.Kind`) and gets `HeadlessWindow.SetKeyboardInset(float)`, as it has
`SetSafeArea`. Everything in §4 is internal.

## 6. Decisions for the user

1. **The keyboard's area:** shape B, a `KeyboardInset` of its own with the root laid out above
   it by default (recommended), or shape A, folded into the safe area.
2. **The kinds:** the ten in §5 (recommended), or fewer to start (`Number`, `Email`, `Url`).
3. **Return-key labels:** leave them out for now (recommended), or a Java shim over SDL's input
   connection.
4. **Long press on text** selects the word with handles and the edit bar, in place of the
   context menu (recommended, as Android and iOS do), or keeps opening the menu.
5. **No magnifier** in this phase (recommended).
6. **The API in §5, with these names.**

## 7. Tests, and size

**Headless:**
- each kind reaches the host; `Masked` overrides `Kind`; the text area asks for multiline
- a keyboard inset shrinks the root by default, not with `LaysOutAboveKeyboard = false`, and fires
  `KeyboardInsetChanged` once
- the focused field below the keyboard's top is scrolled above it
- a long press on a word selects it and shows the handles and the bar; Copy from the bar copies it
- a handle drag extends the selection, by word outwards; to the edge, the field scrolls
- a pan on a field scrolls the page and keeps the selection
- the mouse's selection and context menu unchanged: the existing suites

**Device:**
- the numeric keyboard for a number field, `@` for email, on the emulator and the phone
- the field above the keyboard in Aperture's login and search
- select, copy and paste a word by touch (the plan's exit criteria)

**Size:** M–L.
- kinds and the keyboard inset: about a week
- touch editing (the interface on three controls, handles, the bar): two to three weeks
- device checks and tuning: the rest

## 8. As built: kinds and the keyboard's area (2026-11-26)

**One name changed from §5.** The property is `TextInputElement.InputKind`, not `Kind`, and the
builder is `.Kind(...)` as proposed. A property and an extension method of one name cannot both
be reached: `input.Kind(...)` binds to the property and fails (CS1955), the reason
`Masked`'s builder is `.Password()` and `Placeholder`'s is `.PlaceholderText()`.

**Kinds:**
- `SDL3Window.StartTextInput(kind, multiline)` always passes SDL's properties: the type,
  capitalization, correction and lines of §2's table, plus Android's `InputType` for `Number`,
  `Decimal`, `Phone` and `Url` (`SDL3Window.TextInputProperties`). SDL's Java hands the type to
  the keyboard as `EditorInfo.inputType`; its `imeOptions` are fixed at no-extract and
  no-fullscreen, which confirms §2: there is no return-key label without a shim.
- **Finding: the lines must always be said.** SDL takes a field to be multiline unless told
  (`SDL_PROP_TEXTINPUT_MULTILINE_BOOLEAN` defaults to true while `SDL_HINT_RETURN_KEY_HIDES_IME`
  is unset), so before this a one-line `TextInput` on Android showed a new-line key.
- A switch of kind on Android starts input again without stopping it first: SDL hands the
  keyboard the new type on any start, and a stop hides the keyboard for a frame. The desktop
  still stops first, for Windows' input method.
- A number field (`NumericUpDown`) asks for `Number`, or `Decimal` when its step has a fraction
  or its range goes below zero (an internal `Element.WantedInputKind`). A terminal or a web view
  asks for `Text`.

**The keyboard's area:**
- `HultUIActivity`'s insets listener reads the `ime()` inset beside the bars, and SDL3Window
  reads it as the safe area is read (`ISafeAreaSource.KeyboardInset`, on the same event).
- `Window.RootArea` takes the larger of the safe area's bottom and the keyboard from the bottom:
  both are measured from the window's edge, so a keyboard over the gesture bar includes it.
- Overlays are laid out in the height above the keyboard and kept there, so a dialog is centred
  above it and a menu never opens under it.
- The focused field is scrolled above the keyboard after the layout of the frame the keyboard
  grew in, or the frame after focus moved while it was up: each scroll view it is in, innermost
  first, with the part of the view under the keyboard taken out of its viewport. With the root
  above the keyboard (the default) no view is under it, and that is a plain scroll into view.
  With no keyboard nothing scrolls: the desktop is unchanged.

**Tests:**
- `SoftKeyboardTests` (26): every kind to the host as one line; `Masked` over the kind; a kind
  switch while focused; a rebuild patches the kind; the text area and the editor ask for lines;
  the number field's kinds; the inset told once, the root above it, `LaysOutAboveKeyboard` off;
  the keyboard and the gesture bar; the field revealed when the keyboard comes, on focus moving,
  and with the root under the keyboard; no scroll with no keyboard; a dialog and a menu above it.
- `TextInputPropertiesTests` (11, SDL3): §2's table, and every kind has its own entry.
- Each rule checked with a negative control: the covered part of the view, the overlay height
  with the menu clamp, the kind's patch, the area's lines, and the reveal itself.

**On the emulator** (`spikes/AndroidHello/scripts/keyboard-check.ps1`, README "The soft keyboard
on the emulator"): the listener gets the `ime()` inset (336 DIP, and 292 for the digits), a
one-line field is `0x1c001`, a number field `0x2`, Back clears the inset. Two findings:
- **§3's fallback was needed, for another reason.** The default soft-input mode (adjust-pan) moved
  the window down by the status bar when the keyboard came up, to reveal SDL's hidden edit view at
  the window's corner: drawn and touched 49 DIP below HultUI's layout. `HultUIActivity` sets
  adjust-resize, which on an edge-to-edge window neither resizes nor pans.
- **A switch of kind with the keyboard up did not reach it.** SDL sends Java a type only when it
  shows the keyboard, which it skips while shown, and SDL's Java only stores the type. So
  `SDL3Window.TextInputSwitched` hands HultUI.Platform.Android the type SDL would have made
  (`SDL3Window.AndroidInputType`, pinned to the emulator's values in `TextInputPropertiesTests`),
  which it gives SDL's `showTextInput` before restarting the keyboard's input. Android does not
  stop input first on a switch (the desktop still does, for Windows).

Still to check on the phone: each keyboard, and the field kept in view in Aperture's login and
search.

## 9. As built: touch text editing (2026-11-26)

**Shape.** An internal `ITouchTextEditing` on `TextInputElement`, `TextAreaElement` and
`RichTextEditorElement` (the selection's caret boxes, the word at a point, a handle's drag, the
menu), and `Window.TouchText.cs`, which draws the handles above the overlays and keeps the bar.
No public API.

**As §4 says:**
- A tap shows the insertion handle for 4 s; a tap on it shows the bar with Paste and Select All;
  a drag of it moves the caret.
- A long press on text selects the word, with two handles and the bar, in place of the context
  menu. An `OnLongPress` handler on the path still comes first. A double tap does the same (its
  second press selects the word, as a double click does).
- A handle's drag moves its end by character, never onto the other end. The finger holds the
  handle below the line; the offset from the finger to the caret's middle is kept for the drag.
- The handles and the bar go on a tap elsewhere, a key or typed text, the mouse, the wheel, the
  focus leaving, or the selection they showed going (cut, typed over).
- The handles are 22 DIP across, in the theme's primary colour, and are not drawn where their
  caret is scrolled out of the field or a scroll view around it.

**Different from §4:**
- **The bar shows Cut, Copy, Paste and Select All**, the enabled ones, not the whole context
  menu: the rich text editor's menu has a link's and a table's items. When the menu holds more,
  the bar ends with "⋯", which opens the whole menu. Undo and Redo are left to the keyboard.
- **A scroll keeps the handles**, following the text, rather than hiding them until it ends; the
  bar goes while it scrolls and comes back.
- **No word snapping** while a handle moves outwards: by character both ways, for now.
- **A handle at the field's edge** scrolls the text input and the text area by their own caret
  reveal, a step per move, not `TickSelectionEdgeScroll` (which serves labels in a scroll view).
- **Finding: a finger on empty space no longer clears the focus at the press.** A press there
  may be a scroll starting, and clearing the focus dropped the field's keyboard and its
  selection under any scroll of the page. The focus is cleared when the finger lifts as a tap,
  so a tap there still does what a click does. (Since §13, only if the tap's own click left the
  focus where the press found it.)

**Tests:** `TouchTextEditingTests` (25): the long press, the handles' place and colour, the double
tap, Copy, Select All and Cut from the bar, the bar above the selection and below it with no
room, each handle's drag, a handle never collapsing the selection, the insertion handle's tap,
drag and timeout, a tap elsewhere, typing (with a selection and without), the mouse, a pan on
the page, the text area and the editor, a scrolled page, an `OnLongPress` handler around a field,
and the focus under a tap and a scroll on empty space. Each rule checked with a negative control.

**Found in passing, not fixed here:** a mouse click on a text area inside a scrolled page puts
the caret on the wrong line: the area reads the window's point as its layout's. The touch path
maps the finger through the area's drawn place and is right.

## 10. On the Galaxy S25 (2026-11-27)

The user tried the fields by hand on the phone (Android 17, SwiftKey), with TalkBack and without.
Four faults, each fixed, tested (each test failing without its fix) and checked again there:
- **The keyboard did not come back** for the field it was put away from. From Android 16, Back
  goes to the keyboard's own back callback, past the app, so SDL is never told the keyboard went
  (its `onKeyPreIme` sees no Back) and keeps input on; a start for a field of the same kind then
  changed nothing. Only a field of another kind and back brought it. The window now notes the
  keyboard's inset falling to 0 under a focused field, and its next start stops input first;
  a press on the focused field, or a reader's click on it, asks again
  (`Window.ResolveTextInput`). `SDL3Window.StartTextInput` also reads SDL's own state, for
  Android 15 and earlier, where SDL is told and stops input itself. The emulator (Android 15)
  shows only the second.
- **A long press past the text's end selected the last word**, so nothing could be pasted after
  it. Off the text (right of a line that ends the text or a paragraph, or below the last line) it
  now puts the caret there and shows the bar for Paste, as an EditText does; on a word it selects
  the word.
- **A finger's drag on a field selected**, as a mouse's does. A finger's press no longer starts a
  selection drag; a mostly sideways drag on the focused field moves the caret, as Android's
  cursor drag from anywhere (from 11), and an upright one scrolls. The window claims the finger
  for it before any scroller (`Window.Gestures.cs`, `TryClaim`).
- **The finger that made a long press's selection did nothing more** while still down. It now
  grows the selection a whole word at a time, either way (`ITouchTextEditing.TouchExtendSelectionTo`,
  on the controls' own word-drag anchor); past the text it moves the caret. The bar goes while the
  selection changes and comes back at the lift.

**Tests:** `TouchTextEditingTests` (32 now) and `SoftKeyboardTests` (the keyboard put away, by the
inset and by SDL's stop).

**Found the same day in the Fluent sample:** a read-only text area or editor brought the keyboard up
as it took the focus (the Markdown box). It takes no typing, so it asks for no input now and puts away
a keyboard another field had up; it still copies (`Window.ResolveTextInput`).

## 11. The keyboard's copy of the field (2026-12-13)

**Status: built, headless-tested, checked on the emulator (Gboard) and on the S25 with SwiftKey
(§13). The new public member `ITextInputHost.SyncTextInput` waits for the user's OK (§5, §6).**

**The fault.** Organizer's command bar on the Galaxy S25 (Android 17): a value the app put in the
field (an example tapped) was unknown to the keyboard. A held Backspace deleted it a letter at a
time, where the phone's keyboard deletes whole words, and nothing was suggested for its words.

**The cause,** in SDL 3.5.0's Java as ppy.SDL3-CS 2026.1002.1 ships it:
- **The copy starts empty.** `SDLInputConnection` keeps the keyboard's text in an `EditText` of its
  own, which starts empty and holds only what the keyboard typed. Nothing writes the field into
  it, and `SDLDummyEdit` sets no `initialSelStart`/`initialSelEnd`.
- **So the keyboard sends keys.** A keyboard deletes a word with `deleteSurroundingText` only when
  it sees text before the caret. With none, it sends `KEYCODE_DEL`, one letter each.
- **SDL's word delete leaves the copy behind.** Its `deleteSurroundingText(before, 0)` sends that
  many backspaces and does not edit the copy.
- **Found beyond the report: SDL's diff assumes the caret is at the copy's end.** `updateText`
  compares the copy with what it last sent, from the start, and sends the change as backspaces
  and then text at the app's caret. Writing the field into the copy alone would have broken every
  edit away from the end: a word picked up mid-text for correction would have gone out as
  backspaces at the end. So the copy's changes now go to HultUI as the edits they are.

**What HultUI tells the keyboard** (`ITextInputHost.SyncTextInput(string? text, int selectionStart,
int selectionEnd)`, a default no-op; `selectionStart` is the anchor and `selectionEnd` the caret,
in UTF-16 offsets, as Android's):
- **When:** at input start (`Window.ResolveTextInput`), and once a pass whenever the focused field's
  text or selection differs from what the keyboard last had (`Window.UpdateTextInputSync`, called
  from the application's loop). That covers a value the app sets, undo, cut and paste, a tap or a
  drag that moves the caret, the arrow keys and Select All.
- **Not echoed:** the keyboard's own edits update what the window last told, so they cause no sync
  back. Text a desktop input method or a hardware keyboard typed (`TextInputInput`) counts as the
  keyboard's own; a start after such typing tells the copy again.
- **Which fields:** `TextInputElement` and `TextAreaElement` (internal `IInputMethodText`). Null text,
  so the keyboard keeps SDL's own empty copy, for: a masked field (below), a `TextInput` with atomic
  runs (its shown text is not its value), a read-only text area, the rich text editor, the terminal,
  the web view, and after input stops. **The rich text editor is left out:** its model holds runs
  and embeds, and a plain-text copy would need a mapping both ways for every edit; it keeps SDL's
  path, as before.
- **Masked fields are never handed over, and a field once masked never is, even revealed.** A
  keyboard learns what it is given (suggestions, its personal dictionary, a cloud sync), and any
  keyboard, a third party's too, can read a connection's copy. A reveal switches to the text
  keyboard, which would learn it then. This matches what HultUI does on Windows, where a password
  field detaches the input method (`SDL3Window.KeepInputMethodOut`). The cost: in a password field a held
  Backspace still deletes a letter at a time, which keyboards do there anyway, as they offer no
  words for a password. The copy's `EditText` also has no autofill type (AUTOFILL.md §8), so a
  synced value never reaches an autofill session either.

**What the keyboard sends back.** `HultUIInputConnection` (Java, in SDL's package) sends each change
of its copy as one edit: [start, end) of the text it was told, replaced by the text, and the
selection after it, with the told text's length and Java hash. The window applies an edit only to
the field's current text (length and hash match); otherwise it drops the edit and tells the copy
again (`Window.HandleInputMethodEdit`). Also:
- **Typed text reaches the app as before:** the inserted text goes through `OnTextInput` handlers
  first (`TextInputEvent`, internal `IsInputMethodEdit`); a handler that stops it drops the edit.
- **Undo groups as for keys:** typing as typing, a delete ending at the caret as Backspace's, one
  starting there as Delete's (`TextUndoHistory.KindOfInputMethodEdit`).
- **A control character is not inserted.** SDL drops text that starts with one; Enter reaches a field
  as the Return key, which the connection sends for a typed new line, as SDL does.
- **Order:** edits go through SDL's queue (a registered event type, `SDL3Window.PostInputMethodEdit`),
  behind the keys SDL sent before them. Each sync carries the number of the last edit the window took;
  the keyboard view ignores a sync made before an edit still on its way. That edit, applied, makes the
  field equal the copy; dropped, the window tells the copy again.

**In the keyboard view** (`HultUIKeyboardView`, on Android's UI thread): the same text with another
selection moves the copy's selection and tells the keyboard (`InputMethodManager.updateSelection`),
as an `EditText` does for a tap. Other text, or a field handed over where the last was not, restarts
input. A new connection starts from the field: its copy, `initialSelStart`/`initialSelEnd`,
`initialCapsMode` and, from Android 11, `setInitialSurroundingText`. The connection batches edits,
makes the word delete in its copy (never splitting a surrogate pair), reports the keyboard's
`setSelection`, `setComposingRegion`, `finishComposingText` and code-point deletes, and tells the
keyboard the selection and composing span after each change. A delete key (a hardware keyboard, or a
keyboard that sends keys) goes to HultUI as SDL sends it, and the copy deletes the same, so it needs
no new connection each key.

**Cost.** Each edit takes a few passes over the field's text on each side (the diff, the hash, the
copy), where SDL's own diff took one; a sync, a caret move too, hands the whole text to Java. Nothing
for a one-line field. In a text area of a megabyte it would be milliseconds a key; if that matters, a
sync of the selection alone, when the text is the copy's already, is the next step.

**Composition does not change.** SDL on Android never sent a composing word as one (it committed it),
so HultUI never underlined it there. With the copy, the composing word is in the field as text, as
before.

**Checks:**
- **Headless:** `KeyboardCopyTests` (20), each rule with a negative control: the syncs at focus, for a
  value the app sets, a click, the arrow keys and a selection, undo and paste; none for typed text;
  typing while the keyboard was down; a password; the rich text editor; the keyboard's word delete,
  correction, caret keys and new line; an edit on text the app replaced; the text area.
- **Emulator** (`hultui35`, Gboard), the spike: Gboard suggests the word at the caret as soon as the
  field is tapped; its swipe left from Backspace deletes whole words, in one edit, at the end and
  after a Cut moved the caret; typing and a picked suggestion mid-text land where the caret is;
  the number field and back; one new line in the text area; a 64-key burst intact.
  `keyboard-check.ps1` 5/5, `touch-check.ps1` 6/6, `password-burst-check.ps1` 6/6. **Negative
  control:** with the sync hook unset, Gboard takes the field for empty (capitals, no suggestions)
  and its swipe deletes nothing.
- **Left for the S25:** Gboard deletes a letter at a time on a held Backspace whatever it knows (its own
  behaviour), and its autocorrect on space is off on this emulator image. The phone's keyboard's
  word delete, the caret mid-title, and a command run then a new word typed need the phone.

## 12. SwiftKey, and the time field (2026-12-13)

**Status: built, headless-tested, checked on the emulator with Gboard and on the S25 with SwiftKey
(§13).**

Two more faults on the Galaxy S25: SwiftKey offered no suggestions and took no swipe typing, and a
time field (`TimePicker`) could not be set.

**SwiftKey: three things a keyboard reads, two of them missing before §11.**
- **SDL told every corrected field it completes itself.** SDL's `Android_ShowScreenKeyboard` adds
  `TYPE_TEXT_FLAG_AUTO_COMPLETE` wherever it adds auto-correct: a one-line field was `0x1c001`.
  Android defines the flag as the app showing its own completions, with the keyboard showing no
  candidates of its own. Gboard shows them anyway; a keyboard that honours the flag shows none,
  and swipe typing needs the candidates. Now `SDL3Window.StartTextInput` always gives SDL Android's
  own input type (`SDL_PROP_TEXTINPUT_ANDROID_INPUTTYPE_NUMBER`), made by `AndroidInputType`: SDL's
  bits less that flag. A one-line field is `0xc001`, a text area `0x2c001`, a search field `0x8001`.
  A focus move between kinds and AndroidAutofill's field type use the same bits.
- **No caret, no text** (fixed in §11): SDL left `initialSelStart` at -1, which tells a keyboard it
  does not know the caret, and its copy was empty.
- **No extracted text.** `BaseInputConnection.getExtractedText` returns null, where an `EditText`
  returns the text and keeps a keyboard that asks (`GET_EXTRACTED_TEXT_MONITOR`) up to date. Gboard
  reads it (below); whether SwiftKey does is not known. `HultUIInputConnection` now returns
  the copy for a field handed over, and tells a keyboard that asked of each change of the text or
  selection (`InputMethodManager.updateExtractedText`). Gboard asks, with monitoring, as a swipe from
  Backspace starts (seen with a probe on the emulator, since removed), and its deletes still land right.

**Which of the three SwiftKey needed is not known**; all three are what an `EditText` gives. The
input type is the likeliest: a keyboard told not to show candidates offers no suggestions and no swipe.

**The time field never asked for the keyboard.** A phone shows its keyboard only for an element
that arms text input (`Element.WantsTextInput`). `NumericUpDown` does; `TimePicker` did not, so a
tap focused it and brought no keyboard: its digits, arrows, A and P never came.
Now it asks for `Number`. The digits keyboard's keys reach it as digit keys (SDL sends a key for
each ASCII character typed, or the keyboard sends the key itself), as a hardware keyboard's do,
and its Backspace clears the field (`AllowClear`). A phone's digits keyboard has no A or P, and a
finger no Up or Down: a tap with a finger or a pen on the AM/PM segment the field is on already
swings it. A mouse click only selects the segment, as before. On the desktop the field now arms
text input too, as a number field does: a letter typed into it is typing, not a shortcut
(`Element.TakesTypedText`), and an input method is armed while it has the focus.

**Not changed:** `DatePicker` with `AllowTyping` still asks for no keyboard. On a phone its
segments take no digits, but its calendar opens from the chevron.

**Checks:**
- **Headless:** `TimePickerTests` (3 new): the field asks for `Number` on one line; a tapped field
  takes 14:30 from four digit keys; a finger's tap on the AM/PM segment it is on swings it, and a
  mouse click does not. `TextInputPropertiesTests`: the bits of each kind, and no kind with
  auto-complete. Each with a negative control: no text input, no tap swing, the swing for a mouse
  too, auto-complete back.
- **Emulator** (`hultui35`, Gboard, the spike's two time fields, logged as `time:` and `time12:`):
  a tap on the hours brings the digits keyboard (`0x2`); its keys 1, 4, 3, 0 give 14:30. The
  12-hour field: 3, 4, 5 give 03:45 AM, a tap on AM/PM 15:45, another 03:45; Backspace empties it.
  The text field reports `0xc001` with the caret at 19, Gboard suggests the word at the caret, its
  swipe from Backspace deletes every word in one edit, and typing capitalizes the new sentence.
  `keyboard-check.ps1` 5/5, `touch-check.ps1` 6/6, `password-burst-check.ps1` 6/6.
- **Left for the S25:** SwiftKey's suggestions and swipe typing, with the release that has §11 and §12.
  Done in §13.

## 13. On the Galaxy S25, and a tap that took the focus back (2026-12-13)

The spike with §11 and §12 on the S25 (Android 17, SwiftKey as its keyboard), from the spike's own
log and the system's. The spike gained a command bar like Organizer's for it: an Example box that
sets a long sentence and focuses the field, and Enter that logs the command and empties the field,
in a row with the box and no `MinWidth(0)`.

**Confirmed:**
- **SwiftKey knows text it did not type:** for the app's "alpha bravo charlie" it offered Charlie,
  picked as one edit.
- **Swipe typing:** whole words arrived as one edit each ("test", "hej"), as a swipe sends them (the
  log does not tell a swipe from a picked suggestion; the user tried swipes).
- **A held Backspace deletes words, mid-text:** with the caret after "corner" in the example, it
  took "corner", "the", "at", a word a step, and a word typed then landed there.
- **A command run, then typing:** SwiftKey's next-word suggestions chained in the emptied field.
- **Autocorrect on space** ("misnderstood" to "misunderstood"); the composing word reached the field
  at each step. HultUI draws no underline for it on Android, as before §11.
- **The time fields:** 1, 2, 3, 5 gave 12:35; in the 12-hour field 1, 0, 3, 9 gave 10:39 AM, a tap on
  AM/PM 22:39, another 10:39. Focus from a time field to the text field changed digits to letters.
- No errors in the app's log.

**Found: a finger's tap on Example dropped the keyboard.** The system log showed SDL hiding it
(`SDLActivity$SDLCommandHandler`, a stop from HultUI) 8 ms after the click. A finger on nothing
focusable clears the focus when it lifts as a tap (§9). The click comes first, at the release: the
Example box focused the field, then the release cleared that focus, input stopped, and the keyboard
went. A mouse clears the focus at the press, before the click, so the desktop never had it. Now the
press keeps the element it found focused (`Window._touchTapClearsFocusOf`), and the release clears
the focus only if that element still has it. `TouchTextEditingTests.ATapOnABoxThatFocusesAField_LeavesTheFocusThere_AndTheKeyboardUp`,
with its negative control; the tap on empty space still clears the focus.

**Rechecked on the S25 with the fix:** a tap on Example moved the focus to the command field and the
keyboard stayed up (the system restarted input for the new field and hid nothing until the user's
Back), and Backspace in a time field emptied it.

**Noise, not a fault:** the app's log has Android's `E/SpannableStringBuilder: SPAN_EXCLUSIVE_EXCLUSIVE
spans cannot have a zero length` at keyboard edits (66 in the first run) and once per new connection.
Android logs it when a zero-length composing span is set on the copy, likely the keyboard's empty
composing region, and leaves the span out; every edit in those runs landed as typed.

## 14. A scroll that started on a field brought its keyboard up (2026-12-14)

**Found by the user on a phone:** a swipe to scroll the page that happened to start on a text field
showed the keyboard. Android does not: a view takes the focus at a tap's `ACTION_UP`, and a scroll
view that takes the gesture past the touch slop sends the field `ACTION_CANCEL`, so neither the
focus nor the keyboard comes. The window focused the field at the finger's press, as at a mouse's,
and the focus starts text input.

**Now a finger's press holds its focus move** (`Window._touchPressFocus`, Window.TouchText.cs): to the
focusable element it found, or off everything when it found none. That replaces §9's and §13's
`_touchTapClearsFocusOf`, which held only the clearing.
- **A tap makes the move at its release, before the click**, the order a mouse press has; so a
  click that focuses a field (§13's Example box) still moves the focus after it.
- **A long press, or a press a handler captured,** makes a move to an element at once, as before:
  no scroll comes of either. A long press on nothing focusable still keeps the focus (§9).
- **A scroll, a pan, a slide past the slop or a cancel** drops it. A sideways drag on the focused
  field still moves its caret; one on a field without the focus scrolls, or does nothing.
- **The move is made only while the focus is where the press found it:** a `PointerDown` handler
  that moved it keeps its move, which came after the mouse's.
- **A press on the focused field asks for its keyboard again** (Back put it away) at the tap, not at
  the press: a scroll from there leaves the keyboard down.

**Controls that focused themselves on a press** did it again inside the window's rule: the time
picker and the number box, which want the digits keyboard, the slider, the calendar and the date
picker's typed date. They call `Element.FocusOnPress(evt)` now, which leaves a finger's focus to the
window. The slider takes the focus as its sideways drag starts (`PanStart`). The terminal captures
the finger on its press, so it keeps focusing there.

**Tests:** `TouchTextEditingTests`, "The focus, under a finger on something focusable" and
"Controls that focused themselves at a press": a scroll from an unfocused field, from another
field, from a button and from the focused field (no second start); a tap focuses at the release;
a press handler's move kept; a long press and a capture focus at once; a scroll from each of the
four controls leaves the field's text keyboard; a tap still focuses each; a slider's sideways drag
focuses it. Negative controls: focusing at the press again fails the five field and button tests
and the four controls' scroll tests; the guard and the long-press move removed fail theirs; the
slider's `PanStart` focus removed fails its drag test.

**Left alone, found in passing:** a finger's press still acts at once in a few controls, so a scroll
that starts on one changes it: the time picker swings AM/PM on a press of the segment it is on, the
number box steps (and repeats) on a press of its buttons, the date picker opens its calendar, and a
text field moves its caret to the press. Android does each at the tap. (Done the same day: §15.)

## 15. Controls that acted at a finger's press (2026-12-14)

**§14's leftovers:** a scroll swipe that started on one of these controls changed it. The time picker
swung AM/PM on a press of the segment it was on; the number box stepped, and started its repeat, on a
press of its buttons; the date picker opened its calendar (which then took the page's scroll); a text
field, a text area or the rich text editor moved its caret to the press, and the window told the
keyboard's copy (§11) so; the rich text editor also ticked a task's box. Android acts at the tap's
`ACTION_UP`, and a scroll that takes the gesture sends `ACTION_CANCEL`; the window already does the
same (`PointerCancelEvent` when a gesture claims the finger, a click only within the touch slop).

**Now a finger's press notes what it found, and the tap does it.** The mouse and the pen act at the
press, as before.
- **Time picker** (`_tapSegment`): the segment under the press is picked, or AM/PM swung, at the
  `ClickEvent`.
- **Date picker** (`_tapX`): the calendar opens (or the typed date's part is picked) at the
  `ClickEvent`. The press that closed the calendar does that alone, at the press, as before: the
  window dismisses the overlay on any press outside it, a finger's included.
- **Number box** (`_tapStep`): the tap steps once. A finger held still past the repeat's delay
  (`RepeatDelaySeconds`, 0.4 s) is no scroll: the step it waited with is made then, and the repeat
  goes on as a mouse's does; the lift steps no more. A scroll that claims the finger cancels the
  press, and the wait with it. A long press is not needed: the number box has no long-press
  meaning, and the timer is the repeat's own.
- **Text input, text area, rich text editor** (`_touchPress`): at a release within the touch slop of
  the press (`PointerState.WithinTouchSlop`, the click's own rule), what the mouse's press does, at
  the press's point, with its click count: the caret, the word of a double tap, the block of a triple
  one, a task's box, a link followed (read-only, or Ctrl). Not at the `ClickEvent`: a click handler
  would be the text input's ninth, which doubles its handler array. The long press is the window's
  (§4) and needed nothing.
- **The sideways caret drag** (§9, Window.TouchText.cs `BeginTouchCaretDrag`) relied on the press
  having collapsed a selection under the finger; with a selection it moved the selection's end.
  `ITouchTextEditing.TouchBeginCaretDrag` collapses it now, and the caret alone follows the finger.

**Tests:** `TouchTextEditingTests`, "Controls that acted at a press": a scroll from the AM/PM segment
leaves the time, and a tap still swings it; a scroll from the number box's button steps nothing, and
a tap steps once with no repeat; a held finger steps and repeats, and its lift steps no more; a scroll
from the date picker leaves its calendar closed, a tap opens it and a second tap closes it; for each
of the three text controls a scroll from the focused text leaves its caret and the keyboard's copy,
a tap places the caret (and tells the copy), and a double tap takes the word; a scroll from a task's
box leaves it, and a tap ticks it; a sideways drag on a field with a selection moves the caret alone.
Negative controls: acting at the press again fails the seven scroll tests at their check after the
swipe (and the hold test, which steps at once); a tap that does nothing fails the seven tap checks
and the two older tap tests (`ATap_PlacesTheCaret…`, `ADoubleTap_SelectsTheWord…`); the drag's
begin put back fails the sideways test; the held press's own step removed fails the hold test at
the lift.

**Then the rest, the same day:** four more controls acted at a finger's press. The month calendar
picked a day, or turned the month at its arrows (in the date picker's popup a picked day commits and
closes); the dropdown opened its list; the combo box's chevron opened its history; a context menu ran
an item. A scroll that started on one of the first three did the same; a menu does not scroll, but a
finger that landed on the wrong item could not slide off it.
- **Month calendar** (`_tapStep`, `_tapDate`): the arrow or the day under the press turns the month
  or is picked at the `ClickEvent`.
- **Dropdown** (`_tapToggles`) and **the combo box's chevron** (`_chevronTap`): the list opens (or
  closes) at the `ClickEvent`. The combo box is a text input, so this is its twelfth handler; it
  fits, as the text input's eight and the combo box's own three already need an array of sixteen.
- **Menu item** (`ContextMenuElement._fingerIndex`), and so a dropdown's list item: the press
  highlights the item, and it runs at the lift if the finger is still on that item, wherever it went
  between (Android's rule for a pressed view), not only within the touch slop. A submenu's parent
  opens its flyout at the lift too.

**`LocalPosition` and a scrolled page, found on the way:** the calendar's tap test failed after the
page scrolled, and so did a mouse's click there. `PointerEvent.LocalPosition` measured the window
point against the element's unscrolled layout box, so every control that reads it was off by the
scroll of the scroll views above it: the calendar read a press a scroll's height away, and a number
box's down button stepped up. It goes through `Element.PointerToLayout` now, as the text controls and
the combo box's chevron already did. Its readers are the calendar, the date picker, the number box,
the slider, the time picker and the scrollbar; only the calendar and the number box read Y, so a
sideways scroll was needed to show it in the others.

**Tests:** `TouchTextEditingTests`, after the date picker's: a scroll from a calendar's day picks
nothing, and a tap picks it; a scroll from its next-month arrow turns nothing, and a tap turns it; a
scroll from the combo box's chevron leaves its list shut, and a tap opens it; a scroll from the
dropdown leaves it shut, a tap opens it, a finger that slides off an item picks nothing, and a tap on
it picks it; a finger that slides off a context menu's item runs nothing, and a tap runs it.
`TransformedLocalPositionTests`: in a scrolled page `LocalPosition` takes the scroll back, and a
number box's down button steps down. Negative controls: the old `LocalPosition` fails the two
scrolled-page tests and both calendar taps; acting at the press again fails all five at their check
after the swipe or the slide; a tap (or lift) that does nothing fails all five at their tap; the menu
running at the press again fails the dropdown's slide and the menu's slide.

**The mouse, checked (2026-12-15):** `TouchTextEditingTests`, `TheMouse_…AtThePress`, one for each of
the four: a mouse press, before its release, turns the calendar's month and picks its day, opens the
combo box's list from its chevron, opens the dropdown and picks its item, and runs a menu's item; the
release then does no more. Negative controls: the four acting at the release for the mouse as for a
finger fails all four at their first check before the release; the calendar's day and the menu item
alone doing so fails the calendar's day, the dropdown's item and the menu.

**The mouse and the pen choose at the release too (2026-12-22, plan 25 step 0.6).** WCAG 2.5.2: a press
on the wrong item can be taken back by letting go elsewhere. The calendar's day and arrows, a menu's and
a dropdown's item and a combo box's row now act at the release, on the spot that was pressed, for every
pointer (`_pressedStep`, `_pressedDate`, `ContextMenuElement._pressedIndex`). Opening a list stays at a
mouse's press: another press shuts it. The tests are `TheMouse_…AtTheRelease`.
