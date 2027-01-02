# Accessibility

How to build an app that people can use with a keyboard, a screen reader, a magnifier, large text or strong
contrast. The measure is WCAG 2.2, level AA. HultUI's controls and default themes meet what they can meet by
themselves. This page is about what is left to your app.

---

## What you get without doing anything

- **The controls** work with the keyboard and have a role, a state and a value for Narrator, NVDA, Orca and
  TalkBack. In a Godot game the readers say a little less: see [GODOT.md](GODOT.md#screen-readers).
- **The focus shows** wherever the keyboard goes, and scrolls into view. A toast moves out of its way.
- **The default themes** have 4.5 to 1 for text and 3 to 1 for outlines and icons, in every state.
- **The desktop's text size** makes the whole app larger, and a request for less motion stops its animations.
- **Every popup fits a small window**, or scrolls in it.
- **Drags of HultUI's own** (splitters, columns, tabs, diagrams) can also be done with clicks and with keys.
- **A tooltip** opens for the focus too, stays while the pointer is on it, and closes with Escape. A screen reader
  gets its text as the control's description.

## What your app has to do

| Do this | How | WCAG |
|---|---|---|
| Name what shows no text | `.AccessibleName("Search")` on an icon button, a picture, a progress bar, a list, a chart | 1.1.1, 4.1.2 |
| Label each field, and say its errors in words | `Field.New("Email address", input).Required().Error(error)` | 1.3.1, 3.3.1, 3.3.2 |
| Mark the headings | `Text.New("Sales").Heading(2)` | 1.3.1, 2.4.6 |
| Title each window | `Window.Title`, with what is open in it: "Budget.xlsx – Sheets" | 2.4.2 |
| Make what is clicked a button | `Button`, or `.Pressable(action)` on a box. `OnClick` on a box is the mouse's alone | 2.1.1 |
| Give each drag of yours another way | A context menu with "Move up", "Move to Done" | 2.1.1, 2.5.7 |
| Never tell something by colour alone | A word, a sign or a shape beside it | 1.4.1 |
| Check the colours you choose | 4.5 to 1 for text, 3 to 1 for large text, icons and outlines | 1.4.3, 1.4.11 |
| Make room for large text | Look at the app with text at 200 % and in a window 320 wide | 1.4.4, 1.4.10 |
| Say what changes elsewhere on the page | `element.Announce("12 results")`, or a toast | 4.1.3 |
| Set no time limit, or let the user extend it | A toast with an action waits by itself | 2.2.1 |
| Ask before what cannot be undone | `Dialog.Confirm` | 3.3.4 |
| Say what language the app is in | `Strings.Language = "en"` | 3.1.1, 3.1.2 |
| Give a video captions, and a description in sound | Subtitle and audio tracks. The player has the menus | 1.2.2, 1.2.5 |

The rest of the page is about the ones that go wrong most often.

### Names

**A control that shows text has its name already.** One that shows only an icon does not:

```csharp
Button.New("×").OnClick(_ => Close()).AccessibleName("Close"),
Image.New(cover).AccessibleName("Cover of " + album.Title),
```

- **Say what it does, not what it looks like:** "Delete", not "Bin".
- **Leave the role out.** A reader adds "button" itself.
- **Keep the visible words in the name.** Someone who controls the computer by voice says what they see. "Send" named
  "Submit form" does not answer to "Send" (2.5.3).
- **A picture that says nothing** gets no name. Text that is only decoration, such as a "·" between two names, gets
  `AccessibilityHidden = true`.
- **Name a list, a table, a chart and a diagram:** "Files", "Sales by month". A reader says it as the user comes to it.
- **Name a row by what tells it from the others.** All of its text is its name until you give it one
  (`AccessibleItemLabel` on a list, `RowLabel` on a table).

More: [Elements, "Accessibility"](ELEMENTS.md#accessibility).

### Forms

Use [`Field`](ELEMENTS.md#31-field). It draws the label, the star, the hint and the error, and tells a screen reader the
same. In a layout of your own, use `LabelFor`, `AccessibleRequired` and `AccessibleError`.

- **A placeholder is no label.** It goes as soon as something is typed.
- **Say how to put it right:** "Enter five digits.", not "Invalid postcode."
- **Check a field once it has been left,** not at the first letter.
- **When a form cannot be sent,** call `Field.FocusFirstError(form)`. The reader says the first wrong field and its
  error.
- **Do not ask twice** for what the user has entered already (3.3.7). Let passwords be pasted (3.3.8): HultUI's fields do.
- **Say what an email address or a phone number is** with `.Kind(...)`, so Android offers the right keyboard and fills it in.

### The keyboard

**Put the mouse away and use the app.** Everything has to work, and you should always see where you are.

- **The order of the focus** is the order of the elements. Change that order rather than setting `TabIndex`.
- **A list is one Tab stop,** with the arrow keys inside it.
- **Send the focus somewhere** when you remove what has it, or open a page: to the page's first heading or field.
- **Keep `ShowsFocusVisual` on,** unless the element shows its focus another way.
- **A shortcut of one letter** needs an off switch, another key, or to work only in the control that has the focus
  (2.1.4). `ShortcutMap` lets the user change it.

More: [Focus and keyboard](FOCUS.md), [Without dragging](DRAG-AND-DROP.md#without-dragging-the-menu-pattern).

**Keys worth telling your users about,** since they do not guess them:

| Where | Keys |
|---|---|
| Anything with a context menu | Menu, or Shift+F10 |
| A table's header | Enter sorts. Ctrl+Left and Ctrl+Right change the column's width, Ctrl+Shift+Left and Ctrl+Shift+Right its place |
| A table with cells that can be edited | F2 edits the selected row. In the cell Enter writes, Escape leaves it as it was, Tab goes to the next one |
| A tab strip | Ctrl+Shift+PageUp and PageDown move the tab. Delete closes it |
| A splitter | The arrow keys. Or a click on it, and a click where it should go |
| A diagram | The arrow keys go between nodes. Shift and an arrow go through a node's edges, Enter follows one, Escape goes back |
| A date field's calendar | The arrow keys go by day and week, PageUp and PageDown by month |
| A terminal | Ctrl+Shift+L leaves it. Ctrl+Shift+M starts a mode for selecting text and opening links |
| A video | Tab shows the bar, Escape leaves it |

**A terminal keeps Tab for the program in it.** Say in the app that Ctrl+Shift+L leaves it, or give it a key of your
own (2.1.2): see [Out of a terminal](FOCUS.md#out-of-a-terminal).

### Colours, contrast and text size

- **Take colours from the theme.** `Theme.For(app.DesktopColorScheme, app.DesktopContrast)` follows the user's choice of
  light, dark and high contrast. A scheme of your own is for the usual contrast only: see
  [Themes](THEMES.md#following-the-desktops-contrast-setting).
- **Do not fade text to make it less important.** That is where contrast is lost most often. Use the theme's
  `Secondary`, which is fainter and still passes.
- **Let text wrap, and let rows grow.** A fixed height cuts large text off. A window that has no room should scroll one way,
  not both.
- **Keep targets 24 × 24,** or that far apart. `.ExtendsHitArea()` gives a small icon that much without drawing it
  larger.

### What happens by itself

- **`Announce` is for what the user would see and a reader would not:** "Saved", "12 files copied". Say it at the end, not
  at every step. `AnnouncementPoliteness.Assertive` interrupts, so keep it for errors.
- **Do not announce what gets the focus.** The reader says that already.
- **A spinner and a progress bar need a name:** what is loading.
- **Nothing should move, blink or play for more than five seconds** beside other content without a way to stop it (2.2.2).
  Animations made with `Animate`, `.Enter` and `.Exit` stop for a user who asked for less motion. One that you draw
  yourself asks `Animate.ReducedMotion`. A program in a terminal may blink its text: the terminal's menu stops that, and
  so does `TerminalOptions.Blinking`.
- **What leaves with `.Exit`** is gone for a screen reader at once, while it still fades.

### Tables, charts and diagrams

- **A table** ([`TableView`](ELEMENTS.md#25-tableview-columns-over-a-virtual-list)): give a column that only has a `Cell` a
  `Text` too. A reader gets the cell's words from it, also for rows that are not on screen.
- **A chart** says each point in words. Give it a name, and its axes titles.
- **A diagram** says a node's edges. If the way a line is drawn means something, say it with `EdgeDescription`.
- **What you draw on a `Canvas`** is a blank to a screen reader. Give it a name, or put the same facts beside it as text.

## Check it

**1. The audit,** in a test. It measures names, contrast, target sizes and what the keyboard cannot reach:

```csharp
Assert.Empty(session.Window.AuditAccessibility());
```

Run it for each page, with each theme, and with menus and dialogs open.
See [Headless testing](HEADLESS.md#accessibility-audit) for what it finds and what it cannot.

**2. The keyboard,** with the mouse out of reach.

**3. Text at 200 %** in Windows' Settings, Accessibility, Text size; and a contrast theme from the page beside it.

**4. A screen reader.** Close your eyes, and do the app's most important task.

| Reader | Start it | Move by |
|---|---|---|
| Narrator (Windows) | Ctrl+Win+Enter | Tab; Caps Lock+arrow keys for what has no focus |
| NVDA (Windows, free) | Ctrl+Alt+N | Tab; NVDA+numpad, or NVDA+Shift+arrow keys on a laptop |
| Orca (Linux) | Alt+Super+S on GNOME | Tab |
| TalkBack (Android) | Both volume keys for three seconds | Swipe right and left, double-tap to press |

**Listen for** a control with no name, a name that says too much, and something that changes while nothing is said.

## What the readers do differently

These are the readers' own choices. They are the same in other native apps, so there is nothing to fix in yours.

- **NVDA has no heading keys** in a native window and does not say a heading's level. Narrator does.
- **NVDA changes its voice for another language** only in what a field holds. Narrator says the language, "French
  (France)", before a control.
- **NVDA's table keys (Ctrl+Alt+arrow keys) do nothing** on a HultUI table. Its object keys read the cells. Narrator's
  Ctrl+Alt+arrow keys work.
- **Narrator does not say a list item's description.** Put what matters in its name.
- **Android 10 cannot say that a field is required.** Put it in the label if that matters.

## What HultUI cannot promise

- **Orca has been checked by its own log** of what it says, on Fedora without a desktop: not by ear, and not on GNOME
  or KDE.
- **JAWS and VoiceOver** have not been tried.
- **Your app is yours to judge.** The defaults leave nothing in the way of WCAG's AA, but only you can say whether the
  app meets it.

W3C explains each criterion in [Understanding WCAG 2.2](https://www.w3.org/WAI/WCAG22/Understanding/), and what they mean for
apps that are not web pages in [WCAG2ICT](https://www.w3.org/TR/wcag2ict-22/).
