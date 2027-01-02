# Changelog

Changes to HultUI that an app built on it may need to act on: what changed, why, and how to
update the app. Newest first. Internal work that changes nothing an app sees is not listed here.

## Unreleased

### GIFs move

**New.** `SkiaAnimatedImageSource.FromFile("waves.gif")` is a picture that moves, from a GIF or an animated WebP. Give it to an
`Image`, a canvas or a rich text document as any other. It has `Play`, `Pause`, `Restart`, `CurrentFrame`, `Plays` and `Ended`. Out of view it
stands still and costs nothing, and for a user who asked the desktop for less motion it waits for `Play`.

**What to do.** `SkiaImageSource` still shows the first frame, so nothing in your app starts to move by itself. Where you want it to,
use the new source and give it a button to pause it.

**Why.** See `docs/ELEMENTS.md` §8.

### SVG files are drawn

**New.** `SkiaSvgImageSource.FromFile("logo.svg")` draws an SVG file, sharp at every size and on every monitor, and as shapes in a PDF.
`WithColor(color)` says what `currentColor` is, and `Tinted(color)` draws all of it in one colour. It has gradients, patterns, clips, masks,
filters, text and style sheets. Scripts, animation and HTML inside the file are left out, and nothing is read or fetched from elsewhere.

**New.** `SkiaImages.FromFile` and `FromBytes` read a picture whatever it holds: a photo, a GIF that moves or an SVG file. Use it for files
your app did not choose.

**What to do.** Nothing. If your app has an SVG library only to show files, you may not need it any more.

**Why.** See `docs/ELEMENTS.md` §8 and `docs/DECISIONS.md`.

### An app can be laid out from right to left

**New.** `app.LayoutDirection = LayoutDirection.Rtl` lays every window out as its mirror image, for an app shown in Hebrew, Arabic or
another language read from the right. `Left` in padding, margins, borders, corners and `Position` is then the side a line starts on, so an
app's layout code stays as it is. `.LayoutDirection(LayoutDirection.Ltr)` keeps a part of it, such as code, as it was. New beside it:
`Element.IsRightToLeft`, `FromStart` and `AlongLine` for elements that draw and handle keys themselves, `.MirroredWhenRightToLeft()` for a picture that
points along the line, `TextDirection.AnyRtl`, and `ScrollEvent.RemainingAlongLine`.

It is being built. The layout, text, pictures, scrolling, lists and tables turn. Controls that draw their own parts, menus and text fields
do not yet.

**What to do.** Nothing for an app that reads from the left.

**Why.** See `docs/RIGHT-TO-LEFT.md`.

### Text areas for code

**New.** A `TextArea` can be one for code, a script or JSON:

- `.TabIndents()` makes Tab and Shift+Tab indent and outdent the line or the selected lines, and Backspace take a step of an indent. The step is the
  one the text uses, or yours: `.TabIndents("\t")`. `TextIndent.Of(text)` tells what a text is indented with.
- `.KeepsIndent()` starts a new line with the indent of the line before.
- `.WordWrap(false)` keeps a long line on one row. The area scrolls sideways (`ScrollOffsetX`).
- `.LineNumbers()` numbers the lines, from `first:` if the text is a part of something. Their colour is `TextInputTheme.LineNumberColor`, and a click
  on one selects its line.

**What to do.** Nothing for the text areas you have: all of it is off until asked for. In an area with `.TabIndents()` the user leaves the field with
Escape, then Tab, or with Ctrl+M, which the context menu shows and a screen reader says. If you translate HultUI, there are three new strings: `TabMovesFocus`, `TabIndents` and `TabIndentsHelp`.

**Why.** See `docs/ELEMENTS.md`, "Editing code".

### End stays on an empty last line

**Fixed.** In a `TextArea` whose text ends with a line break, End on the last, empty line moved the caret to the end of the line above.

**What to do.** Nothing.

### Tab in a WinForms host reaches the focused element first

**Fixed.** In a `HultUIControl` on a form Tab moved the focus without a key event, so a handler that stops Tab, which works in a window, never ran there.
Tab is now dispatched to the focused element, and moves the focus if nothing stopped it. Ctrl+Tab and Alt+Tab no longer move the focus, as in a window.

**What to do.** A handler for Tab that you wrote for a window runs in the control as well now. If it should not, remove it there.

## 0.2.0 (2027-01-02)

### Text fields can check spelling

**New.** `.SpellCheck()` on a `TextInput`, a `TextArea` or a `RichTextEditor` underlines misspelled words and offers corrections in the field's menu. The
system's own spell-checker is asked, in the user's languages: Windows', or Enchant on Linux where it is installed.
`.SpellCheck(words)` takes words that are right in that field. `Application.SpellChecker` holds the checker. Set an `ISpellChecker` of your
own, or null for none. `WordListSpellChecker` is one for tests. `Application.GetSpellingDictionariesAsync()` tells which languages
are checked, for a setting. NVDA says "spelling error" at a marked word, and Orca "misspelled".

**What to do.** Turn it on for the fields where people write prose. It is off elsewhere. If you translate HultUI, there are three new
strings: `AddToDictionary`, `IgnoreSpelling` and `NoSpellingSuggestions`.

**Why.** See `docs/ELEMENTS.md`, "TextInputElement".

### A right-click in a text field moves the caret

**Changed.** The right button's press in a `TextInput` or a `TextArea` moves the caret to it, unless it is inside the selection, so the menu
is about what was clicked. Paste goes there. It went to where the caret was. The rich text editor did this already.

**What to do.** Nothing.

### The Menu key opens a text field's menu at the caret

**Changed.** The Menu key and Shift+F10 in a `TextInput`, a `TextArea` or a `RichTextEditor` open the menu under the caret, or under what is
selected. It opened under the field's left corner. In a `TextInput` it is still under the field, at the caret's column.

**What to do.** Nothing.

**Why.** The menu starts with the corrections of the word at the caret, and in a tall field the corner is far from it.

### The page follows the caret of a rich text editor that grows

**Fixed.** An editor with `AutoHeight` in a scroll view grew out of sight as text was typed: the page stayed where it was. The
page now scrolls to keep the caret in view, by the least scroll, for typing, the caret keys, a paste, Undo and a find bar's match.
A click, a drag and Select all leave the page where it is. PageUp and PageDown in such an editor move by what is seen of it; they went to
its ends.

**What to do.** Nothing. If you scrolled the page yourself after each edit, you can take that out.

**Why.** See `docs/FOCUS.md`, "Scrolled into view".

### An app can tell that a pasted picture is still being stored

**New.** `RichTextEditorElement.IsAddingImages` is true from the paste until the picture is in the document or has failed. When it
turns false without a picture, `SelectionChanged` is raised, as `DocumentChanged` is with one.

**What to do.** If you set `OnImagePasted` and have a Send or Save button that closes the editor, hold it while `IsAddingImages` is
true: what is sent meanwhile is without the picture.

### Screen readers read selectable labels as text

**New.** A label with `.Selectable()` is a text to a screen reader: read by character, word and line, with what is selected in
it, by the mouse, the keyboard or the reader itself (UI Automation's text pattern, AT-SPI's `Text`, TalkBack's selection). Before, it
was read as a whole, and a selection in it was not told. Labels that are not selectable are as they were.

**Fixed.** In labels that share a `TextSelectionGroup`, a selection made with the keyboard after Tab reached one could not be
copied: Ctrl+C did nothing until the mouse had been pressed in the group.

**What to do.** Nothing.

### A patch never breaks an app

**New.** From 0.2.0 on, HultUI promises what a new version may do to your app. A patch (0.2.1 after 0.2.0) never breaks it. A minor
version (0.3.0) may: each break is listed here as "Breaking", with what to do, and an old name stays for one minor version where it
can. Every change is compared with the last release before it goes in, so a break is never an accident.

**What to do.** Ask for `Version="0.2.*"` in your project file to get fixes as they come.

**Why.** See `docs/STABILITY.md`.

### Project templates

**New.** `dotnet new install HultUI.Templates`, then `dotnet new hultui -n MyApp` makes an app that follows the desktop's light, dark
and high contrast, and `dotnet new hultui-test -n MyApp.Tests` beside it makes headless tests for it. `--aot` makes an app that
publishes as one native executable.

**What to do.** Nothing.

### The documentation has a site

**New.** <https://fredrikhu.github.io/hultui/>: the guides, this changelog and an API reference, with search, for the latest release.

**What to do.** Nothing.

## 0.1.0-preview.4 (2026-12-31)

### A tab in a text is blank, four spaces wide

**Fixed.** Fonts have no glyph for a tab, so one was drawn as the small box of a missing character, one box wide, and code
indented with tabs had boxes in front and hardly any indent. A tab is blank now, `TextMeasure.TabSpaces` (4) spaces wide, in
every text and text field. It is that wide wherever it stands: it does not line up with a column of the line above.

**What to do.** Nothing, unless you worked out the width of a text with tabs from its characters: a tab counts as four spaces.
An app that expands its tabs to spaces itself, to line them up, still can. `HorizontalPan.MeasureWidest` counts them.

### Comments in code read in every colour scheme

**New.** `SyntaxHighlighter.SetTheme(name, background)` takes the ground the code is drawn on, and moves a comment that is
fainter than 4.5 to 1 there toward black or white until it reads. Nord's comments were 2.1 to 1. `SetTheme(name)` colours as before.

**What to do.** Give the ground with the theme: `SyntaxHighlighter.SetTheme(scheme.SyntaxTheme, scheme.Bg)`. Colour the code on
screen again whenever the scheme changes, also between two schemes with the same `SyntaxTheme`: their grounds differ.

### Pictures can be pasted into the rich text editor

**New.** `RichTextEditorElement.ImagePasted` (`.OnImagePasted(store, failed)` in the builder): with it set, Ctrl+V and the menu's
Paste take a picture that was copied as data, such as a screenshot. The app is given the file and answers with the `RichImage` to
put in, once it has saved or uploaded it. The user goes on editing meanwhile, and a line, "Adding picture…", shows where the
picture will be. The document never holds a picture that has no address yet. `RichEditState.InsertImage(image, at, out after)`
puts a picture in at a place and leaves the caret on its text. `RichTextEditorElement.Undo()` and `CanUndo` are what Ctrl+Z does.

**Changed.** On Windows, `IClipboard.HasFormat("image/png")` and `GetData("image/png")` also answer for a picture that is on the
clipboard as a bitmap alone, as Print Screen puts it there.

**Fixed.** A picture, a rule or a table put in at the end of a heading left an empty heading after it. What is typed there is body
text now, as after Enter.

**What to do.** Set `OnImagePasted` where users may paste pictures. Without it nothing is pasted, as before. If your app has its
own Undo button for an editor with pictures, call the editor's `Undo()` rather than `State.Undo()`, so that it can call off a
picture that has not been stored yet. If it translates HultUI, there is one new string, `HultUIStrings.AddingPicture`.

### Screen readers are told how rich text looks

**New.** The rich text editor tells a screen reader the font, its size and weight, italic, underline, strikethrough, the colours, the
alignment and the kind of paragraph of its text, on Windows (UI Automation text attributes) and Linux (AT-SPI text attributes).
Before, it told only where the headings are. On Android nothing changes: TalkBack is given the editor's text without its formatting.

**What to do.** Nothing.

### Hot reload shows more edits

**Fixed.** Under `dotnet watch`, adding a `[Reactive]` property threw a `NullReferenceException` in the components already on
screen. An edit to what makes the elements in a `KeptElements`, or to the function of a `Computed<T>`, was applied and did not
show. An `ErrorBoundary` with no component around it kept its fallback after the code was mended.

**Changed.** `Application.RebuildAll` has such a boundary try its content again. In a Debug build the field that the
`[Reactive]` generator makes is no longer `readonly`.

**What to do.** Nothing. What a save shows, and what needs a restart, is in the new `docs/HOT-RELOAD.md`.

### A line broken at a soft hyphen shows its hyphen

**Fixed.** Text already broke at a soft hyphen (U+00AD) but drew nothing there, so `"inter\u00ADnational"` over two lines read
as two words. The line now ends in a hyphen. The hyphen takes room, so such a line can break one place earlier than before, and
the narrowest width of a text with soft hyphens (its min-content width) can be a hyphen wider.

**What to do.** Nothing. Text without soft hyphens is laid out as before.

### Syntax highlighting without a native library

**Changed.** `HultUI.Syntax` uses TextMateSharp 3, whose regex engine, GregsEx, is managed code. `Onigwrap` and its
`libonigwrap` are gone from an app's output. Most files colour several times faster.

**Fixed.** Comments in XML files are coloured as comments. C++ files, `.h` files among them, are read as C++ rather than C, and
`.gitignore` as an ignore list rather than a diff. HTML tags with a prefix, such as `th:block`, are no longer marked as errors.
CSS and SCSS know newer CSS, such as `color-mix()` and container queries.

**What to do.** Nothing, unless your code used Onigwrap's types through this package: reference `Onigwrap` yourself then. The
first C++ file or `.h` file an app colours now takes about 0.2 s and 150 MB for a moment, off the UI thread, because the
C++ grammar is much bigger than C's; about 16 MB of it stays until the theme changes.

**Why.** Oniguruma, which Onigwrap wraps, ended on 2025-04-24 and gets no more security fixes. See `docs/DECISIONS.md`, "The
highlighter's regex engine is managed".

### Long lines are coloured further

**Changed.** `SyntaxHighlighter` colours a line on its first 20,000 characters, where it stopped at 2,000 (8,000 in JSON and XML). C++,
CUDA and shell scripts still stop at 2,000, and so does a text that can hold them, such as a Markdown file with a C++ fence.

**Faster.** A line in several colours that runs past the edge of its box draws only the colours inside it.

**What to do.** Nothing. A long line has up to ten times as many `TextSpan`s as before: code that walks them all on every frame may want
to skip those off screen.

**Why.** See `docs/DECISIONS.md`, "A long line is coloured on its first 20,000 characters".

### A window can save a PDF

**New.** `Window.SavePdf(path)` writes one page of PDF: the window's content, one element of it, or content made for the page,
which can have a width (A4's unless you give one) and a theme of its own. Text can be searched and copied, and only the
characters the page uses are put in the file. `PdfOptions` has the title, the author and the background.
`SkiaPdf.Page` in `HultUI.Rendering.Skia` does the same for a program that draws with an `IRenderContext` itself.

**What it does not do.** No page breaks and no print dialog: there is one page, however long. Videos and web pages drawn by the
graphics card are left out, and the file has no tags for screen readers.

**What to do.** Nothing. To use it, see `docs/PDF.md`.

### A colour picker

**New.** `ColorPicker.New(color)` is a field that opens a panel with a square of shades, a strip of hues and the colour as text, and
`ColorPanel.New(color)` is that panel in place. `.AllowAlpha()` adds the opacity. The keyboard, touch and screen readers work all of it.

**New.** `Color.ToHex()` writes a colour as `#1E90FF`, or `#1E90FF80` when it is not opaque, and `Color.TryFromHex` reads one that may
be wrong, such as what someone typed.

**Changed.** `Color.FromHex` also takes the short `#19F` and `#19F8`. A text of the right length with something else than digits in it
now throws `ArgumentException`, as one of the wrong length did; it was `FormatException`.

**What to do.** Nothing in most apps. If you have a type of your own named `ColorPicker` or `ColorPanel` in another namespace, a file
that imports both may no longer compile: write `using ColorPicker = MyApp.ColorPicker;` in it. If you catch `FormatException` from
`Color.FromHex`, catch `ArgumentException`, or use `TryFromHex`.

**Why.** See `docs/ELEMENTS.md` §32.

### Tab goes on from the last click

**Changed.** A click on something that takes no focus, a text or an empty spot, takes the focus off everything as before, but the next
Tab goes to the control after the click, and Shift+Tab to the one before it, as in a browser. It went to the window's first control.
Tab also goes on from an element with a negative `TabIndex` that has the focus, from a click inside a pane, a list or a dialog that
takes the focus itself, and from where a focused element was when it left the tree.

**What to do.** Nothing in most apps. If you focused something after a click only so that Tab would not start over, you can take that
out. A test that clicks on nothing and then presses Tab to reach the first control uses `Window.FocusEdge(first: true)` instead.

**Why.** See `docs/FOCUS.md`, "Where Tab goes on from".

### Text with no font family no longer ends the app

**Fixed.** An element laid out before its style was resolved has no font family, and the Skia fonts threw on it in the middle of
the layout, which took the process down. It is laid out in the default family now, until the style reaches it.

**New.** `StyleResolver.UnresolvedAtLayout` is told which element it was, and where on the way up the mark for style stopped, for
an app's log. It gives a text's length, not the text.

**What to do.** Nothing. Set it if you keep a log: an element it names was not marked for style when it joined.

## 0.1.0-preview.3 (2026-12-27)

### HultUI in Godot games

**New package.** `HultUI.Godot` shows a HultUI element tree in a game made with Godot 4.8 or later, .NET edition, on Windows and
Linux: `HultUIControl` over the game's picture, and `HultUIPanel3D` on a mesh in the 3D world. The mouse, touch, the keyboard, the
gamepad and screen readers work it.

**Not tested on AMD graphics cards.** Its drawing on the card is tested on NVIDIA and on Intel's built-in graphics. Where a card
shows something wrong, `HultUIApplicationHost.UseGraphicsCard = false` draws in memory.

**What to do.** Nothing in an app with a window of its own. For a game, see `docs/GODOT.md`.

### Pixel frames without an alpha channel keep their colours on the GPU

**Fixed.** A frame given to a `PixelFrameSink` as `Rgbx8888` or `Bgrx8888` came out white, or in garish colours, in a window
drawn with OpenGL or Vulkan when its fourth byte was not 255. That byte says nothing in these formats, and is ignored now.
The software renderer was right all along.

**What to do.** Nothing. Code that filled the byte with 255 to get round this can stop.

### Skia can draw on the graphics card beside someone else

**New.** `SkiaDirect3DContext`, `SkiaVulkanContext`, `SkiaOpenGLContext` and `SkiaCardRenderSurface` in
`HultUI.Rendering.Skia`, for a program that shows HultUI over a picture it draws itself, such as a game engine. With
Direct3D 12 and Vulkan HultUI paints with that program's device and queue, and the program copies or samples the texture it is
given. With OpenGL it paints in a context of its own, and the program shows the very texture.

**What to do.** Nothing in an app with a window of its own: it draws with OpenGL or Vulkan as before.

**Why.** See `docs/plans/26-game-engines.md`, §4.7.

### A host can ask whether a point is the UI's, and whether the UI used an input

**New.** Two methods on `Window`, for a program that shows HultUI over a picture of its own, such as a game:
`HasUiAt(Point)` says whether a press there is the UI's, and `SendInput(InputEvent)` handles an input and returns
whether the UI used it. A click on empty screen or an Escape nothing closed is then the game's.

**What to do.** Nothing in an app with a window of its own: input from the platform works as before. In content
shown by such a host, set `Handled` on every key a handler acts on, or the host acts on it too.

**Why.** See `docs/design/HOST-INPUT.md`.

### Terminal: a cleared screen no longer keeps parts of what was on it

**Fixed.** When a program switched between 80 and 132 columns, or left the alternate screen with `CSI ? 1047 l`, the rows were
blank but still counted as parts of the old lines. So a wider window or a copy could join two rows that were written apart.
After the column switch, a taller window could also show old text again. Both are gone. `ESC c` (the `reset` command) and
`Terminal.Clear()` in the engine now drop the shell integration marks together with the text.

**Fixed.** Inserting or deleting columns (DECIC and DECDC) right after a full row did nothing. It now changes the last column, as in
xterm, VTE and Windows' console, and leaves no half of a wide character.

**Fixed, on Windows.** Switching autowrap off, or setting a line size, right after a full row now puts the next character
where Windows' console has it: in the last column. Terminals on Linux and macOS, and over SSH, are as before.

**What to do.** Nothing.

**Why.** See problem 53 in `docs/design/TERMINAL.md`.

### Terminal: a long command edited in zsh stays one line

**Fixed.** zsh deletes or inserts whole rows of the screen when an edit moves a long command by just that much, for example
when you paste a row's worth of text or undo it. The terminal then took the command for two lines, so a wider window, a copy
and a search cut it in two. It is one line now, and so is any other line that a program deletes rows from or inserts rows
into. The command itself always ran as it should. Terminals on Windows are as before.

**What to do.** Nothing.

**Why.** See problem 52 in `docs/design/TERMINAL.md`.

### Terminal: text after an erase or a reset is where Windows' console has it, and lines stay apart after a reset

**Fixed, on Windows.** When a program filled a row exactly and then erased, for example to the end of the line, the next
character went to the next row. Windows' console puts it in the last column. The two then disagreed about where the
text was. HultUI now does the same as the console.

**What you can see.** The last character of the full row is erased, as in Windows' console. `grep --color` can cause
it, where a colour changes at the end of a full row. Terminals on Linux and macOS, and over SSH, keep the character, as before.

**Fixed, on every connection.** After `ESC c` (the `reset` command), a wider window or a copy could join two rows that a
program had written apart, because the rows still counted as parts of the lines that were there before the reset.

**What to do.** Nothing.

**Why.** See problem 51 in `docs/design/TERMINAL.md`.

### Windows: after an erase in a wrapped line, a resize no longer puts typed text on another row

**Fixed.** A program can erase the end of a wrapped line, or the screen from the cursor on, as bash does when you shorten
a long command. The terminal then ended the line there, and Windows' console does not. So after a resize the two
had the cursor on different rows, and what was typed next was in the wrong place. The terminal now joins the same rows
as the console, and keeps the same ones in a smaller window. Terminals on Linux and macOS, and over SSH, are as before.

**What you can see.** Text that was on both sides of the erased part is one line in a wider window and in a copy, with
spaces in between, as Windows' console has it.

**What to do.** Nothing.

**Why.** See problem 50 in `docs/design/TERMINAL.md`.

### Terminal: a scroll in a part of the window no longer joins what it took apart

**Fixed.** A program can scroll, insert or delete rows in a part of the screen, as `apt` does above its progress bar. When
that took the middle out of a wrapped line, a wider window, a copy and a search joined the rows that were left, or a blank
row and the text below it. The line now ends where rows went away.

**On Windows, typed text stays on the prompt's row.** Windows' console does join such rows, and tells the shell by row where
to write. The terminal now joins the same ones, so after a resize the cursor is where the shell takes it to be.

**What to do.** Nothing.

**Why.** See problem 49 in `docs/design/TERMINAL.md`.

### Terminal: a resize no longer joins lines that a program wrote apart

**Fixed.** When a program wrote over a line that had wrapped, and went on with a line feed, the next row still counted as
the rest of that line. A wider window joined the two, and a copy or a search ran them together. They are now
lines of their own. Text that wraps by itself still joins, also a long command that you edit in the shell.

**One exception: bash on Windows.** Windows' console ends the line for each row that bash moves down in a long command, with
the End key or with Enter on an upper row, and HultUI has to agree with it about the rows. That command then stays
apart in a wider window, and is copied with a line break in it. PowerShell and cmd are not affected.

**What to do.** Nothing.

**Why.** See problem 48 in `docs/design/TERMINAL.md`.

### Windows: a larger terminal window no longer puts typed text in the old output

**Fixed.** With a full screen of output, a taller or a wider window brought rows back from the scrollback, and what was
typed next landed in the middle of them. The new rows are now empty ones below the prompt, as Windows' console has
them. The older rows are still in the scrollback. Terminals on Linux and macOS, and over SSH, are as before.

**What to do.** Nothing for a terminal on `PtyConnection`. An app with an `ITerminalConnection` of its own over ConPTY
adds `TerminalConnectionTraits.KeepsNoScrollback` to its `Traits`.

**Why.** ConPTY has no scrollback and tells the shell by row where to write. See "Behind ConPTY" in
`docs/design/TERMINAL.md`.

### A calendar's days can be read, and picked with a screen reader

**Fixed.** `MonthCalendar` and the calendar of a `DatePicker` told a screen reader only the chosen date. Nothing said
which day the arrow keys were on, and TalkBack found no day to press. Each day of the month is now an item with its
date in words ("Wednesday, 23 December 2026, today"), then come "Previous month" and "Next month".

**What to do.** Usually nothing. The calendar's role is now `AccessibilityRole.List`, not `Group`: a test that looks it
up by its role needs the new one. A translation gets three new members: `HultUIStrings.CalendarToday`,
`PreviousMonth` and `NextMonth`.

**Why.** WCAG 2.1.1 and 4.1.2. Heard in Orca, NVDA and Narrator.

### Windows: a radio button's choice and a time field's new time are said

**Fixed.** NVDA said nothing when Space chose a radio button, and Narrator nothing when Up or Down changed a
`TimePicker`. Both say the new state or time now.

**What to do.** Nothing in an app. On Windows a time field's UI Automation control type is now Spinner, not Edit: a
UI test that looks it up by its type needs the new one. An element of your own with the role `TextInput` and an
`AccessibleValue`, but no text of its own, is a spinner too, since Narrator reads the changes of nothing else like it.

**Why.** WCAG 4.1.2. NVDA listens for an event of its own for radio buttons, and Narrator reads a text field's changes
from its text, which a time field has none of.

### Linux: Orca says what changes in the control with the focus

**Fixed.** With a HultUI app in front, Orca said nothing when a check box, a switch, a radio button, a slider or a number field
changed. It looks for the active window among the application's children, and the controls were there instead.

- **The application has a window now,** with the window's title and a state that says it is active. The controls are in it.
- **A radio button is "checked"**, as in GTK, where it was "selected". Orca called the chosen one "not selected".
- **A text field has the role `entry`**, where it was `text`. Orca says "required" and "invalid entry" of no other.
- **A time field's time and a dropdown's choice** are read, and so is each change.
- **A letter typed in a field is said once.** The field's name came with the first one.

**What to do.** Nothing in an app. A script of your own that walks the AT-SPI tree finds the controls one level
further down: application, `frame`, controls.

**Why.** Orca's speech was checked for the first time. `scripts/orca/orca.sh` does it without a Linux desktop.

### A toast no longer hides the control that has the focus

**Fixed.** A toast with an action stays until it is answered. Tab went on to controls under it that nobody could
see. The toasts now move up while one of them would hide half or more of the focused control, and back afterwards.

**What to do.** Nothing. A test that looks for a toast at a fixed place should not focus a control under it.

**Why.** WCAG 2.2 AA, 2.4.11 (Focus not obscured).

### The pointer can go onto a chart's tooltip

**Fixed.** A chart's tooltip went away, or changed to the next bar's, as the pointer came to it. It now stays while the
pointer is on it. It opens beside the pointer over bars and flame graphs, and above a point that the pointer is just
below, so it is not in the way of going from one point to the next.

**What to do.** Nothing.

**Why.** WCAG 2.2 AA, 1.4.13 (Content on hover or focus): someone with a magnifier moves the pointer to read all of it.

### A time field with seconds is a little wider

**Fixed.** The middle parts of a time field were 22 to 23.6 px wide to the pointer. The colons now have the room that
is missing: under 1 px in all for `HH:mm:ss` and `hh:mm AM` in the default font on Windows, 5 for `hh:mm:ss AM`.
`HH:mm` is as it was.

**What to do.** Usually nothing. A layout with exactly the old width needs those pixels.

**Why.** WCAG 2.2 AA, 2.5.8 (Target size).

### White space at the end of a line takes no room

**Fixed.** The space after a word no longer counts when HultUI decides whether the word fits on a line. This is
every wrapped text: labels, `RichTextEditor` and `TextArea`, in both directions, and every call that measures one.

- **A word that fits stays on its line.** It went to the next line when its space did not fit as well. A word that
  filled a line alone was cut from its space, and the next line began with it: "Requestable" over " 3 (2013)".
- **A box as wide as its text is as tall as its lines.** Laid out at the width it had measured, a label could wrap
  once more and lie on the control under it.
- **In a `TextArea`**, a space typed at the end of a full row stays on that row, and the caret waits at the edge.
  No row begins with the spaces between two words, however many there are.

**What to do.** Nothing in most apps. Some lines now take one word more, so a text may have fewer lines than before.
Pictures and line counts in an app's own tests can change. An app that made a box a little wider than its text to
keep it from wrapping can stop.

**Why.** Browsers let this space hang past the edge, as CSS says. HultUI left it out of a line's width but counted it
when it broke the line, so the two did not agree. See "White space at a line's end hangs" in `docs/DECISIONS.md`.

### Android: a new wallpaper, theme colour, contrast level or bold text no longer closes the app

**Fixed.** An open app closed when the system's colours changed (a new wallpaper or theme colour, or a contrast
level in Settings), when Settings' bold text was switched, and when the app asked Android for a grammatical
gender. It now keeps running. On Android 10 and 11 a new accent colour or icon shape still closes it: there
Android makes every activity anew, whatever the manifest says.

**What to do.** Nothing for an app that references the `HultUI.Platform.Android` package and has
`ConfigurationChanges = HultUIActivity.ConfigurationChanges`: build it again. The package now has a build step that
completes the manifest, and warning `HULTUI101` says when no activity has the list. An app built against HultUI's
source imports `src/HultUI.Platform.Android/HultUI.Platform.Android.targets` in its project.

**Why.** Android makes the activity anew for a change its manifest does not list, and SDL then quits the process.
.NET for Android leaves `assetsPaths`, `fontWeightAdjustment` and `grammaticalGender` out of the manifest without
a warning, because its generator does not know the names. See `docs/ANDROID.md`.

### Text offsets on Linux count characters

**Fixed.** The offsets, counts and text events a screen reader gets and gives over AT-SPI count characters
(Unicode code points), as AT-SPI means them. They were UTF-16 units, so each emoji before an offset made it one
too high, and a change of one emoji to another could be told as half a character. This is every text HultUI
offers a reader: `TextInput`, `TextArea`, `RichTextEditor`, the terminal and a canvas with a text source.

**What to do.** Nothing in an app: `AccessibleText`, `CursorPosition` and the rest still count UTF-16 units. A
script or a test that reads a HultUI app over AT-SPI (pyatspi) and corrected the offsets itself must stop.

**Why.** Orca adds the lengths of Python strings to these offsets, so after an emoji its braille caret and its
routing keys were beside the character.

### Any element can be disabled, any field read-only, and a text field has a limit

**New.**

- **`.Enabled(false)` on every element** switches it off with everything inside it: no press, key or typing, no Tab stop,
  dimmed, and unavailable to screen readers. A whole form can be disabled at once. `IsEffectivelyEnabled`
  says whether an element is on, itself and all above it.
- **`.ReadOnly()`** on `TextInput`, `ComboBox`, `NumericUpDown`, `DatePicker` and `TimePicker`, as `TextArea` and
  `RichTextEditor` had it: the value can be selected and copied, not changed.
- **`.MaxLength(n)`** on `TextInput` and `TextArea`: the most the user can type or paste, in UTF-16 units as in HTML.
  A paste is cut to fit, never inside a character.

`docs/ELEMENTS.md`, "Enabled" and section 3.

**Changed.**

- **Tab goes on from a focused button that is disabled.** It began again at the window's first control.
- **A press that began while a button was disabled** does not click it if it is enabled before the release.
- **`IsEnabled` no longer writes a button's or a switch's `Cursor` and `IsFocusable`.** The arrow shows over a disabled
  one whatever its `Cursor` is, `IsFocusable` reads false until it is enabled, and what the app set comes back.
- **Screen readers are told that a field is read-only**, and when that changes. On Linux an editable field
  now says that it is editable; Orca takes one that does not for a read-only field.
- **A popup anchored to an element closes when that element is disabled.**

**What to do.** Nothing for most apps. `IsEnabled` and `.Enabled()` moved from `ButtonElement` and `ToggleSwitchElement`
to `Element`: rebuild libraries that use them. An element of your own with an `IsEnabled` of its own now hides the
framework's (warning CS0108): remove yours, or rename it if it means something else. A form that sets `AccessibleEnabled(false)` and drops
the input itself can use `.Enabled(false)`.

**Why.** Only buttons and switches could be disabled, and only two of seven fields made read-only, so each app
built its own (plan 25, step 2.1).

### A screen reader on Linux can place the caret and select

**New.** Orca and other AT-SPI clients can place the caret and select text in a `TextInput`, a `TextArea` and a
`RichTextEditor`, read-only ones too: `SetCaretOffset`, `AddSelection`, `SetSelection` and `RemoveSelection`
work. A password field, a disabled field, a terminal and a canvas still refuse them.

**What to do.** Nothing. A caret or a selection can now move without a key or the pointer on Linux, as on
Windows and Android.

**Why.** HultUI answered no to all four, so in Orca a braille display's routing keys did not move the caret,
reading a whole text did not take the caret along, and its cut and copy from braille copied nothing. See
`docs/ACCESSIBILITY-PLAN.md`, "Text and announcements".

### Links in text work by keyboard and by screen reader

**Changed.** A link in a label (`Text.Links`) and in a read-only `RichTextEditor` opened by a click only.

- **Tab** stops at each link, inside the text, with the focus ring round it. **Enter** opens it. A link out of
  sight is scrolled in. A D-pad's arrows step through them too.
- **Screen readers** find each link as a link, on Windows, Linux and Android, and open it. This goes for an
  editable `RichTextEditor` and the links a program prints in a terminal as well. There, Tab and Enter stay the
  text's and the program's.
- **The pointer** is a hand over a link, in a rich text editor too (with Ctrl held in an editable one).
- **A label's link is underlined** in the text's own colour, unless one of the label's `Spans` gives it a colour
  or a decoration.
- **The accessibility audit** in `HultUI.Headless` reports a link that Tab does not reach, not every link, and
  asks no 24 px of a link in a text.

**What to do.** Look at labels with links in your app:

- **In the rows of a list** that the arrows walk, set `IsFocusable = false` on the label after its links, or each
  visible link is a Tab stop. A click still opens the link. Offer the same link outside the list for the
  keyboard. Junction does this in its log.
- **A link that differs by its colour only** needs an underline as well, in the same `TextSpan`: not everyone sees
  the difference.
- **For a link that shall have no underline**, give it a `TextSpan` with a colour.
- Pictures in an app's own tests that show a link without a look of its own change.

**Why.** A label with a link was one plain text to a reader, and the keyboard could not reach the link at all (WCAG
2.1.1, 4.1.2 and 1.4.1; plan 25, step 2.3). See "Links in text" in `docs/FOCUS.md`.

### Scrollbars, a calendar's focus and the toolbar's link button stand out

**Changed.** Three things the accessibility audit found too faint (WCAG 1.4.11 and 2.4.7):

- **A scrollbar's thumb** takes its colour from the theme: `ControlBorder`, darker (lighter on a dark theme)
  until it has 3 to 1 on the page and on its own track. It was the same see-through grey in every theme. It
  is the bar of `ScrollView`, `VirtualList`, `TextArea`, `RichTextEditor`, `Scrollbar` and a long menu.
- **In a calendar**, the ring on the chosen day is inside the day's fill, in the colour of its text. It was
  blue on indigo, 1.54 to 1 in `Theme.Light`.
- **The link button of `RichTextToolbar`** says "Link" (`HultUIStrings.Link`), where the app gives no icon.
  It was the emoji 🔗, which has its font's colours and not the theme's. The button is a little wider.

**What to do.** Nothing. To keep the old thumb, set `ScrollbarThumbColor` (`ThumbColor` on a `Scrollbar`) to
`new Color(128, 128, 128, 180)`. A colour the app sets is drawn as it is. Pictures in an app's own
tests that show one of the three change.

**Why.** In a light window the thumb had under 3 to 1 on the page and under 2 on its track, and the ring was hard
to see at all (plan 25, step 1.7).

### The keyboard reaches more: scroll views, a focus ring by default, `Pressable`

**New.**

- `Pressable(action)` makes a box a button: a click, Enter or Space runs the action, Tab stops at it, it has
  the focus ring and the hand cursor, and a screen reader is told of a button. `docs/FOCUS.md`, "A box that is
  a button".
- The analyzer `HULTUI004` warns about `OnClick` on a box that the keyboard cannot press. It says nothing of
  a virtual list's rows, of list items, tree items, menu items and tabs, of a box made focusable in the same
  method, or of a handler that only stops the click.

**Changed.**

- **A scroll view with more than it shows and nothing in it to Tab to is a Tab stop.** The arrows, PageUp,
  PageDown, Home and End scroll it. So is a `VirtualList`, unless your own keys move a cursor in it.
  `Focus()` works on it. A dialog and a popover still open on their first control.
- **A scroll key that nothing used** scrolls the view that the focus is in. In a field only PageUp and
  PageDown do so.
- **Every focusable element has the focus ring** while the keyboard is in use: `ShowsFocusVisual` is true
  unless the element says otherwise. The framework's fields, check boxes, sliders and other controls that show
  their focus themselves have it off. A read-only `TextArea` or `RichTextEditor` has it on, as it draws no caret.
- **The ring** goes round the part of the element that shows, stays inside the window, and is under a menu or a
  dialog opened above it.

**What to do.**

- Set `ShowsFocusVisual = false` on an element of yours that shows its focus another way, or it has two marks.
- Set `Handled` on every key event you act on, or a scroll view around the element scrolls as well.
- Name a scroll view that has become a Tab stop (`AccessibleName`), or keep it out with `TabIndex = -1` when
  something else scrolls it.
- Work through the `HULTUI004` warnings: `Pressable` for a button, `On<ClickEvent>` for a box that is none. A
  build that turns warnings into errors stops at them until then; `NoWarn` for `HULTUI004` puts it off.
- Replace a helper of your own that made a box focusable and pressed it with Enter and Space, or leave it: a
  box with both it and `Pressable` runs its action twice.
- A test that counts Tab presses, or a picture with a focused element, may change.

**Why.** Text that only a wheel could scroll, boxes that only a mouse could press, and elements that took the
focus with nothing to show it failed WCAG 2.1.1 and 2.4.7 (plan 25, step 2.4).

### The video player's bar stays for the keyboard, and a diagram's edges can be stepped through

**Fixed: the video player.** Tab went to buttons of a hidden bar, and the bar hid while a button in it had the
keyboard's focus. Now the focus shows the bar, and the bar stays until the focus leaves it. This holds for Tab and
for a screen reader.

- **Escape in the bar** gives the focus back to the picture, and the bar goes after its delay. The app does not get
  this Escape. It gets the next one.
- **After a click in the bar** the bar goes as before, and the focus now goes to the picture with it. The next Space
  plays or pauses. Before, it pressed the hidden button again.
- **On a D-pad and with `AutoHideControls = false`** nothing changes.

**New: diagrams.** Shift and an arrow go through the edges of the focused node, one at a time. Enter follows the edge
to its other end, and Escape goes back to the node. A screen reader hears a link: "To Element, 30", "Edge 1 of 3."
`EdgeDescription` adds what your app knows about the edge. `docs/DIAGRAMS.md`, "Keyboard and screen readers".

**What to do.** In an app with a player, nothing, unless its help says that Escape always leaves the film. In an app
with a diagram, mention the keys in its help, and set `EdgeDescription` if `EdgeStyle` shows something that a reader
should hear. A translation of `DiagramStrings` has four new members: `EdgeTo`, `EdgeFrom`, `EdgePlace` and `NoEdges`.
An app that handled Shift and an arrow above a diagram no longer gets them while a node has the focus.

**Why.** A focus that nobody can see fails WCAG 2.4.7, and an edge that only a pointer can pick out fails 2.1.1
(plan 25, step 3.5b).

### A part of the UI can fail while the rest goes on

**New.** `ErrorBoundary.New(content, fallback)` shows the content, and the fallback instead when something in
it fails to build, mount or draw, now or later. The fallback gets the exception and a `retry`. It works with
nobody listening to `Application.UnhandledException`: the error is then written to stderr. A listener is
told, with `Handled` already true. `docs/ERRORS.md`, "A part that may fail".

**Changed.** Two things for an app that catches what a build or an effect throws, or handles it in
`UnhandledException`:

- The child components a failed `Build` had made are unmounted (`OnUnmount` runs). They went on building off
  the screen at every change of what they read, once more for each failed build.
- An `Effect` or a component whose first run throws out of its constructor or `Mount()` is let go. The effect ran
  again at the next change although nobody could dispose of it, and the component's next `Mount()` returned
  the empty host that had failed. It makes a new one now.

**Fixed.** `Application.RebuildAll`, which a change of language or a hot reload runs too, ended in "Collection was
modified" when a build failed and the listener's answer changed the tree around it.

**What to do.** Nothing. Wrap a part that may fail when you want the rest to live on.

**Why.** Going on after a failed build left the old content or an empty box, with nothing for the user to read or
press (plan 25, step 1.4b).

### Popups fit in a small window

**Fixed.** No popup is larger than the window less a margin of 8. That goes for menus, dropdowns, combo box lists,
popovers, dialogs, the command palette, the date picker, tooltips, the bar over a finger's selection, and the
menus and dialogs of a web page. What has no room scrolls: by the wheel, a finger and the keys. A popup that is open
when the window shrinks is fitted again.

- `Dialog.Confirm` and `Dialog.Alert` keep their buttons in view and scroll the text.
- A menu cuts its labels with "…", so shortcuts and submenu arrows stay visible.
- `FindBar` and a toast with an action go on two rows in a window too narrow for one.

**Changed.** Page Up and Page Down in the command palette move by the rows that are in view.

**What to do.** Nothing where your popups already fit: they look as they did. For a dialog of your own, put what can grow
in a `ScrollView` or a list and give the buttons `FlexShrink(0)`; they stay in view then. An overlay of your own that
is larger than the window is now cut to it: scroll what is in it. A test that takes a date picker's overlay
for a `CalendarElement` finds the calendar as its only child now. See `docs/ELEMENTS.md`, "Popups in a small window".

**Why.** Text at 200 % halves the window (WCAG 1.4.4 and 1.4.10). `Dialog.Confirm` was always 400 wide, and in a small
window both of its buttons were outside (plan 25, step 2.5).

### An app can go on after its code throws

**New.** `Application.UnhandledException` gets every exception that comes out of the app's code: the
exception, what was running (`UnhandledExceptionSource`) and the element it came from. Set `Handled` and
the loop goes on. The previous content stays after a failed build, the rest of the queue runs after failed
posted work, and an element that cannot draw is left out until it changes. `docs/ERRORS.md` has the
whole table.

**Changed.** With nobody listening, two kinds of error that were hidden are written to stderr: what a screen
reader asked for (invoke, set a value), and a drag from another program over the window on Windows. They
still never end the application.

**Fixed.**

- A handler that opened a window from `Window.Activated`, `Resized` or `Moved`, or while a frame was made
  (a button pressed by a screen reader, a post-frame callback), ended the application with "Collection was
  modified".
- Effects that set each other off for ever ended in an exception, and the ones still waiting never ran again
  for an app that caught it.

**What to do.** Nothing. An exception leaves `Run()` as before until the app subscribes and sets `Handled`.

**Why.** One failing click handler ended the whole application, and the app could not tell what had failed
or what state was left (plan 25, step 1.4a).

### Windows: Narrator says the title of a window that comes back with an element focused

**Fixed.** Narrator said only the focused element as a HultUI window came back to the front, or opened with an element
focused: "Back, button". It now says the title first, as for a native window: "Fluent sample window, back, button".
NVDA said both already.

**What to do.** Nothing. `Window.Title` is what a reader says, so keep it set in a window that draws its own caption too.

**Why.** Narrator asks the window's root for its name, and the root left the answer to Windows' own provider for the
window. The root now answers with the title. An app with an `IUiaHostBridge` of its own can answer `WindowTitle`.

### Windows: a window with nothing focused is said when it comes to the front

**Fixed.** NVDA and Narrator said nothing when a window came to the front and no element in it had the focus: as the
app started, by Alt+Tab, and back from the tray. They now say the window's title, as for a native window.

**What to do.** Nothing. A window that focuses an element as it opens is still the better start: the readers then say
the title and that element.

**Why.** The window told UI Automation where the focus was only when an element had it. A new window's title is said a
quarter of a second or so after the window shows: told sooner, while the reader is still meeting the window, it reached
neither reader. Heard in both beside Windows Forms, WPF and plain Win32 windows.

### An app can live in the tray

**Added.**

- `Window.Hide()` and `Show()`: a hidden window stays open, draws nothing and comes back as it was.
- `Application.ExitMode`: with `ExitMode.OnQuit`, `Run()` goes on without a window until `Application.Quit()`, which
  is new too and works from any thread.
- `TrayIcon`: an icon, a tooltip, a click and a menu of `ContextMenuItem` in Windows' notification area or a
  Linux panel. `TrayIcon.IsSupported` says whether this desktop shows one (GNOME does not without an extension).
- `Window.Progress`: 0 to 1 on the window's task bar button.
- `HeadlessSession.TrayIcons`, to read and press the icon in tests.

**Changed.** `Window.Raise` shows a hidden window. `ShowWithoutActivation` holds for every show, not only the first.

**Fixed**, on Windows: a `Window.Placement` holds when the window was minimized from maximized (it stayed maximized),
and a maximized one keeps its size when the window was full screen from maximized (the old size came back).

**What to do.** Nothing. To close to the tray, cancel `CloseRequested` and call `Hide`, but only where
`TrayIcon.IsSupported`. `docs/MULTI-WINDOW.md` has the recipe, and how a Windows-only app registers a global hotkey.

**Why.** `Run()` ended with the last window, so an app could not stay in the tray (plan 25, step 3.3).

### Small controls are easier to hit

**Changed.** A press just outside a small control now hits it. These take the pointer on 24 × 24 px round their
centre, and look and lay out as before: checkbox, radio button, switch, slider, `ScrollbarElement`, a splitter's
handle, a tab's close button and a table column's edge. Hover, the cursor and the tooltip follow.
Other things that take the pointer keep their own box.

- A number field's step buttons and a combo box's arrow are at least 24 px wide to the pointer.
- The thumb of a scroll view's bar can be grabbed up to 24 px in from the edge, where the content takes no press.
- In a flame graph, a frame a few pixels wide is hit up to 12 px from its centre.

**New.** `.ExtendsHitArea()` does the same for a small target of the app's own.

**What to do.** Usually nothing. Keep checkboxes at least 24 px apart from centre to centre: closer ones share the
ground between them, and `AuditAccessibility` reports them. An element of your own that draws something to press
beside a small control must have a handler for a pointer event, or the control takes the press. A test that
clicks just beside a small control to miss it must click further away.

**Why.** WCAG 2.5.8 asks for targets of 24 × 24 px, and most of these were 6 to 20 (plan 25, step 2.6).

### Keys, numbers and times as the user writes them

**New.**

- `KeyChord.ToDisplayString()` writes a shortcut for people: with the keys' names in the app's language, from
  the new `Key…` members of `HultUIStrings` ("Strg+Umschalt+P"), and with a Mac's signs on a Mac ("⇧⌘P").
  `ToString()` stays the form to save.
- `ContextMenuItem.Chord` takes a shortcut and shows it in the app's language, in place of a hand-typed
  `ShortcutHint`.
- `NumericUpDown.Culture` says how a number field writes and reads its number.

**Changed.** These follow the user's culture, and look different where it does not have a decimal point and
24 hours:

- **Number fields use the culture's decimal separator and minus**: "1,5" in Swedish. A point or a comma typed
  is the separator in every culture. `Value` is the same number as before.
- **Time fields have the culture's clock**: AM/PM in the United States, 24 hours in most of Europe. `Use12Hour`
  was false by default everywhere. Where AM/PM comes first, as in Korean, it is drawn first.
- **The first day of the week is that of the control's `Culture`.** It was the current culture's, also when
  `Culture` was set to another.
- The video player's speeds and timing, a flame graph's shares and counts, and the counts on a diagram's
  edges are in the current culture.
- `ShortcutMap.Keys`, `Shortcut.KeysText` and HultUI's own menus and tooltips name keys in the app's
  language. In English on Windows and Linux they are as before.

**Fixed.** `Strings.Use` while the app runs also changes the axes and labels of bar, line and histogram charts on
screen, and number, date and time fields follow a new `CultureInfo.CurrentCulture` with it. RTF from the rich text
editor holds emoji and Chinese text correctly in cultures whose minus is "−", such as Swedish.

**What to do.**

- Set `Use12Hour` where the app wants one form for everybody.
- Set `Culture` to `CultureInfo.InvariantCulture` on a number field that must always have a point.
- Pin the culture in tests that say what a number or time field shows.
- Save shortcuts with `ToString()`, and show them with `ToDisplayString()`.

An app built with `InvariantGlobalization` sees no change.

**Why.** Swedish users saw "1.5" and could not tell whether "1,5" was allowed. Americans got a 24-hour clock,
and a German app showed "Ctrl" where the keyboard says "Strg". See `docs/LOCALIZATION.md` (plan 25, step 1.3c).

### Everything done by dragging can be done by clicks and by keys

**Changed.**

- **A click on a splitter or on a column's edge picks it up.** It follows the pointer with no button held,
  and the next click, wherever it lands, places it. Escape puts it back, as do Android's Back, the window losing
  the foreground and the edge leaving the window. The edge shows a line meanwhile, and a screen reader is told.
  Dragging works as before. `PaneSplitter.IsDragging` is true while picked up too; `IsPickedUp` is new.
- **A table's header menu** opens with the Menu key, Shift+F10 and a long press too, and has "Wider",
  "Narrower" and "Fit to content" above the list of columns. Ctrl+Left and Ctrl+Right resize the focused
  header's column. `TableView.FitWidth(id)` is new.
- **Table headers that cannot sort are Tab stops** when they can be resized or have a menu.
- **A tab that can be dragged has its moves in its context menu**, after the app's own items: "Move left", "Move
  right", and "Move to …" for each other strip of its `DragGroup`. They call `OnTabMoved` and the
  `DragGroup` handler, as a drop does.
- **A diagram has buttons** in its bottom right corner that zoom, fit and pan it. `.Controls(false)` takes
  them away.

**What to do.**

- Turn a diagram's buttons off only if the app has its own for all of it: zoom, fit and pan.
- Give each strip of a `DragGroup` an `AccessibleName`, which "Move to …" says.
- Take "Move left" and the like out of a tab's own `ContextMenu` if the app put them there.
- Tests that count Tab stops in a table, click a splitter to focus it, or compare pictures of a diagram may
  need a change. After such a click, a key places the splitter first, then moves it.
- For what the app itself makes `Draggable()`, see the menu pattern in `docs/DRAG-AND-DROP.md`.

**Why.** Some people cannot hold a button and move the pointer, and nobody can drag with a keyboard (WCAG 2.5.7
and 2.1.1). A column's width, the columns shown and a move to another strip could be reached with a mouse only
(plan 25, step 2.7).

### An accessibility audit for an app's tests

**New.** `AuditAccessibility()` on a headless window lists what fails the parts of WCAG 2.2 AA that can be
measured: controls without a name, or whose name leaves out their text; text, outlines and icons with too
little contrast, measured on pixels; targets under 24 px with another too close; what only the mouse can do;
and a window without a title. `Assert.Empty(session.Window.AuditAccessibility())` is a whole test.
`AuditExemption` leaves out a rule or an element, with the reason.

**What to do.** Nothing: no app changes until its tests call it. Expect findings the first time. Some
are HultUI's own until later steps: links in text and scroll views the keyboard cannot reach, and the
close buttons of tabs.

**Why.** What an app chooses itself, its colours, names and spacing, only its own tests can watch over. See
`docs/HEADLESS.md` (plan 25, step 1.6).

### The desktop's reduced motion and contrast

**New.**

- **Less motion.** For a user who asked the desktop for less motion, tweens go to their end at once, with no
  frame between, and `OnComplete` still runs. Delays keep their time. Spinners and indeterminate progress bars
  stand still and fade slowly. It is read on Windows ("Animation effects"), Linux ("Reduce animation") and
  Android ("Remove animations"), also when it changes while the app runs.
- **`.Essential()`** on a tween keeps its steps for these users too, and `Animate.ReducedMotion` tells an
  animation that is not a tween.
- **More contrast.** `Theme.HighContrastLight` and `Theme.HighContrastDark` are two new themes, and
  `Theme.For(scheme, contrast)` gives the theme the desktop asks for. For a Windows contrast theme it makes one
  from the user's own colours.
- **`Application.DesktopReducedMotion`, `DesktopContrast` and `DesktopTextScale`** hold what the desktop says.
  `DesktopSettingsChanged` is raised for them too, now also in the WinForms host.
- Headless: `HeadlessOptions.ReducedMotion`, `Contrast` and `TextScale`, and `SetReducedMotion()`,
  `SetContrast(…)` and `SetTextScale(…)` on the session.

**Changed.**

- An app's own tweens follow the setting too. Remote desktops and servers often have Windows' animations off.
- `ReducedMotion()` on a flame graph and a diagram takes `bool?`. Not set, they follow the desktop;
  `ReducedMotion(false)` animates for everyone. Code that calls it must be compiled again.
- On Linux an idle app hears of a new light or dark setting at once, not at its window's next event.

**What to do.**

- Write `app.Theme = Theme.For(app.DesktopColorScheme, app.DesktopContrast)`, at the start and in
  `DesktopSettingsChanged`. HultUI never changes the theme itself.
- Look for tweens used as clocks: a `Duration` with a setter that does nothing. Make the wait a `Delay`, or
  add `.Essential()`; it ends at once for these users otherwise.
- For the text size, see the next entry.

**Why.** Motion makes some people ill, and others can read only with strong contrast. They have told their
desktop so, and HultUI did not listen (WCAG 2.3.3 and 1.4.6). See `docs/ANIMATIONS.md` "Less motion" and
`docs/THEMES.md` (plan 25, step 2.8).

### What leaves can fade out: `Enter` and `Exit`

**New.** `Card(item).Enter(Motion.Fade(0.12f)).Exit(Motion.Fade(0.12f))` fades an element in when it joins a parent
that is on screen, and out when it is removed. It works for an overlay's content too. A removal is still a
removal: the element is unmounted and out of the tree at once, and only its picture stays until it has faded. It
cannot be pressed, focused or read, and its siblings have its space already.

**Changed.** Dialogs, the command palette, popovers, menus, and the lists of dropdowns, combo boxes and date pickers
fade out in 0.12 seconds. They went between two frames. The keyboard goes back at once, as before.

- For a user who asked the desktop for less motion nothing fades.
- **`Closed`, `onDismissed` and a dialog's task** come when they did, before the fade.
- **A component in an overlay that fades** builds again when the fade is over, not at once.
- **`Element.IsHosted`** is false for what is in an overlay while it fades. It stayed true after a close, and is
  true again after the fade.

**What to do.**

- Nothing for an app that does not use them. An app that faded its own things out by keeping them in the tree can use
  `Exit` instead.
- A test that compares pictures or draw calls right after a popup has closed must pump 0.12 seconds on, or start
  with `HeadlessOptions.ReducedMotion`.

**Why.** Nothing was left to draw once an element had been removed, so an exit had to be built by hand each time, with
an element that still took presses and was still read. See `docs/ANIMATIONS.md` "Enter and exit" (plan 25,
step 3.1).

### The desktop's text size

**Changed.** Every window follows the text size the user asked the desktop for: "Text size" on Windows, the font
size on Android, "Large text" on GNOME. All of it grows, not the text alone, so no row cuts its text.

- **A new window opens larger**, with as much in it as before, up to the size of its screen.
- **An open window** keeps its size when the setting changes, has less room inside, and raises
  `Window.Resized`.
- **`Window.SetMinimumSize`** grows with the text. At any text size it is now at most the screen the window is
  on, so a minimum larger than a small screen no longer puts the window's edges outside it.
- **HultUI's own frame on Windows** (`WindowStyle.Borderless`): the smallest size is the one the app set. It was a
  title bar's height more.
- **`Window.UserScale`** is the app's own zoom, as before, and is multiplied with the text size. The two
  together stay between 0.5 and 3.
- On X11 nothing changes: the display's scale already holds the text size there.

**New.** `Application.FollowsDesktopTextScale = false` keeps an app's windows as they were.

**What to do.**

- Look at your app at 200 %: `HeadlessOptions.TextScale = 2f`, with the screen in `Monitors`. A layout that
  needs more width than it gets shows it now.
- Take out code that put `DesktopTextScale` into `UserScale`. It would count twice.

**Why.** A user who needs larger text sets it once, and HultUI apps were the ones that did not listen
(WCAG 1.4.4). See `docs/THEMES.md` "The desktop's text size" (plan 25, step 2.8).

### `VideoPlayer`'s bar fits a phone at a large font size

**Fixed.** Under 350 units wide, a phone at a font size of 1.5 or more, the bar's buttons lay over each other. The
bar now has three rows there: the time and the scrubber, what moves the film, then its speed, its tracks and the
full screen. The scrubber gives way down to 48 units, so the film's length stays on the screen. The preview card and
the strip for the subtitles' timing are never wider than the player.

**Fixed.** With the phone on its side at 2.0, the slider that moves the sound or the subtitles in time was off the top
of the screen. A player with less than 230 units over its bar now has a lower strip: the offset beside the title, and
Reset beside the slider. With less than 86 the strip leaves its hint out.

**New.** `VideoPlayer.ControlsHeight` is how much of the player's foot the bar takes: 52, 92 or 132 units in the
default theme. `VideoPlayer.IsTimingOpen` says whether that strip is open over the bar.

**What to do.** If your app lays something over the foot of the picture, place it by `ControlsHeight` and not by a
number of its own. If it lays a title over the head of the picture, a low window may have no room for both: put the
title away while `IsTimingOpen` is true, as Aperture does. A player at least 350 units wide, with 230 or more over
its bar, looks as before.

**Why.** Windows follow the text size now, so a phone 411 units wide has 274 at 1.5 and 206 at 2.0 (WCAG 1.4.10).

### Windows: a window with HultUI's own frame opens at the size asked for

**Fixed.** A window with HultUI's own frame (`WindowStyle.Borderless`) opened a standard title bar's height taller
than the app asked: 400 x 300 opened as 400 x 331 at 100 %. It now opens with 300. So these windows open that
much smaller than before, and their top edge is that much lower. Linux, and windows with the standard frame, are
as they were.

**What to do.**

- Look at the first size of such a window. If its content was fitted to the taller one, ask for about 31 units more
  height.
- Nothing for an app that restores `Window.Placement`: a saved size stays as it was saved.

**Why.** SDL makes room for a standard title bar above the size it is given. This frame has none, and gave that
room to the content.

### Windows: an open window keeps its size when its display's scale changes

**Fixed.** An open window with HultUI's own frame grew at each change of its display's scale: 400 x 300 units became
400 x 375 at 150 % and 400 x 427 back at 100 %. It now stays 400 x 300.

**Fixed.** A window that was maximized, minimized or full screen while the scale changed came back at its old size in
pixels, with either frame: 400 x 300 units were 267 x 200 after a change from 100 to 150 %. It now comes back at
400 x 300. `Window.Placement` gives those bounds meanwhile, so an app that saves them on its way out opens at the right
size next time.

**Fixed.** A window with the standard frame at its minimum size grew when the scale went down: 400 x 300 units became
600 x 450 from 150 to 100 %.

**What to do.** Nothing.

**Why.** SDL sizes the window again at the new scale, and HultUI once more to keep its layout units. Both made room for
a standard title bar. Neither did anything for a window that was not at its own size, and SDL held the size to the
minimum for the scale before.

### Windows: a full screen window keeps covering its display

**Fixed.** With either frame, a full screen window grew past its display when the display's scale changed: 2883 x 1623
pixels on a 1920 x 1080 display at 150 %.

**Fixed.** A full screen window that was minimized and restored did not cover its display as before, whether or not the
scale had changed. With the standard frame it had its title bar and borders back; with HultUI's own it was 7 pixels too
large on each side. HultUI's own frame also had `Window.DisplayScale` at 0.125 when the scale changed while it was minimized.

**What to do.** Nothing.

### Headings with a level

**New.** `Text.New("Sales").Heading(2)` makes the text a heading of level 2 to a screen reader, which says
the level and jumps between headings. It works on any element and changes nothing that is drawn.
`Element.HeadingLevel` is the property, `AccessibilityNode.HeadingLevel` what the bridges tell, and
`AccessibleContentNode.HeadingLevel` the level in content an app describes itself.

**Changed.**

- The title of `Dialog.Confirm` and `Dialog.Alert`, and of a web page's own dialogs, is a heading of level 2.
- Headings in a `RichTextEditor` are told in its text, each with its level. The text unit "format" in UI
  Automation is there a heading or the text between two; it was a word, and still is in other text.
- An element with the role `Heading` and no level is told as level 2. Before, Windows had no level for it.
- A box with the role `Heading` and no name of its own is named by the texts in it, and they are no longer
  nodes of their own, as in a button.
- Headings of a page in the Linux web view have their levels.
- On Windows a screen reader can select text and place the caret in `TextInput`, `TextArea` and
  `RichTextEditor` (UI Automation's `Select`, refused before). Narrator's heading key goes to a heading in the
  editor that way. A host of its own (`IUiaHostBridge`) gets `SetSelection`, which does nothing by default.

**What to do.** Give your page titles and section headers a level: `.Heading(1)`, `.Heading(2)`. Replace
`.AccessibleRole(AccessibilityRole.Heading)` where 2 is the wrong level. A test that finds a dialog's title by
the role `Label` should look for `Heading`.

**Why.** Nothing in HultUI set a heading, and an app that did could not say which level. See
`docs/ELEMENTS.md`, "Accessibility" (plan 25, step 1.5a).

### A form's field in one call

**New.**

- **`Field.New(label, control)`** draws a label over a control, and with `.Required()`, `.Error(message)` and
  `.Hint(text)` a star, an outline with a sign and the message, and a hint. A screen reader is told the same. The look is
  `Theme.Field`.
- **`Field.FocusFirstError(root)`** goes to the first field with an error, for a form that could not be sent.
- **`HultUIStrings.FieldError`** is what is announced when a field the user has left turns out to be wrong.

**Changed.**

- **A press on a text with `LabelFor` focuses its field**, and a click on it clicks a check box, a radio button or a
  switch.
- **`GetByLabel` in tests finds a field by its label** when the field has another `AccessibleName` too. A control that
  a label is tied to is no longer found by another text before it.

**What to do.** Nothing breaks. Replace a label-and-field helper of your own with `Field`. If a label with `LabelFor`
also had a click handler that focused the field, remove the handler. A `HultUIStrings` translation gets one new member.

**Why.** Clicking a label did nothing, and each app drew its own star and message and had to remember to tell readers. See
`docs/ELEMENTS.md`, section 31 (plan 25, step 2.2).

### Tables are read by row, column and cell

**New.** The list that `TableView.Body` and `TableView.List` make is a table to screen readers. They say how many rows
and columns it has, and read a row's cells one by one with the column's header and the place.
`AccessibilityRole` has `Table`, `Row` and `Cell` for it.

**Changed.**

- That list has the role `Table`, not `List`, and its rows are `Row`, not `ListItem`. On Windows they are a data grid and data
  items, on Linux a table and table rows, on Android a grid.
- A row says what it said before, its `RowLabel`, and the keyboard and the selection still move by row.
- A row wider than its list, when a screen reader brings it into view, no longer scrolls the list from one end to the
  other.
- Alt pressed while Ctrl, Shift or the Windows key is down no longer takes the window's `MenuBar` when it is let go.
  Narrator's keys for a table's header and row (Ctrl+Shift+Alt+arrow) moved the focus to the menu bar.
- TalkBack says "Selected" when a double tap chooses a row of a table or a list with over 2,000 items. It said nothing.
- TalkBack says only "Selected" when a double tap chooses a row, a tab or a button of a set. It said the name again too.
- TalkBack says the name of a list or a table that the Tab key goes to when nothing in it is chosen. It said nothing.

**What to do.** A test or a UI Automation script that looks for a table's rows by the role `ListItem`, or for the table
by `List`, should look for `Row` and `Table`. Give a column that has only a `Cell` a `Text` too, so that its
cell can be read when it is not on screen. Give the list an `AccessibleName`. If a table must stay a list,
set `.AccessibleRole(AccessibilityRole.List)`.

**Why.** A row was one long item, and nobody could ask for one column of it. See `docs/ELEMENTS.md`, section 25 (plan 25,
step 3.2).

### Fields say their label, that they are required and what is wrong with them

**New.**

- `Text.New("Email address").LabelFor(ref)` makes a text the label of the element the ref points at. The field's
  name to a screen reader is the label's text, so it is not written twice.
- `AccessibleRequired()` and `AccessibleError(message)` say that a field has to be filled in, and what is wrong
  with it. A screen reader then says "required" and "invalid", and reads the message.
- `AccessibilityNode` has them as `IsRequired`, `Error`, `LabelledBy` and `LabelFor`, for tests and for a bridge
  of your own. `HultUIStrings.StateRequired` is the word for older Android.

**Changed.**

- The accessibility audit no longer reports a dropdown or a picker that has a label.
- On Windows every element answers whether it is required (no) and valid (yes), as WinUI's do.

**What to do.** Nothing breaks. In a form, replace an `AccessibleName` that repeats the label with `LabelFor`, and
an error put in `AccessibleDescription` with `AccessibleError`. They draw nothing: keep showing the star and
the message. A `HultUIStrings` translation gets one new member.

**Why.** A screen reader could not say that a field was required or invalid, and a label named no field. See
`docs/ELEMENTS.md`, "Accessibility" (plan 25, step 1.5b).

### The other packages' text in the app's language

**New.** `MediaStrings`, `WebViewStrings`, `ChartStrings` and `DiagramStrings` hold the text those packages
show and say, as `HultUIStrings` does for Core. Give them in the same call:
`Strings.Use(new Svenska(), new SvenskMedia())`. `HultUIStrings` also has the terminal's name and the words the
Windows, Linux and Android bridges add.

**New.** `MediaTrack.FromMedia(id, name, language)` makes a track from what a file says, and
`MediaTrack.DisplayTitle` is what to show for it. `ShortcutMap.Add` takes the title as a function, read each
time it is shown.

**Changed.** English apps show and say the same words as before, except that a flame graph with one frame or
one level says "1 frame" and "1 level".

- `AccessibleName` of a `TerminalElement` and a `DiagramSurfaceElement` is null until the app sets it (or, for a
  terminal, the program gives a title), not `"Terminal"` and `"Diagram"`. A screen reader still hears those words.

**What to do.** Show `DisplayTitle` where the app lists tracks itself, and go on saving `Title`. A media backend
of your own should make its tracks with `MediaTrack.FromMedia`, or their languages stay English in the
player's menus. Look a terminal up by its role or its automation id, not by `AccessibleName`.

**Why.** With step 1.3a an app in Swedish still had an English video player, and a screen reader heard English
sentences about its charts. See `docs/LOCALIZATION.md`, "The other packages" (plan 25, step 1.3b).

### Screen readers are told what language text is in

**New.** `Strings.Language = "sv"` says what language the app is in, and `.Language("fr")` on any element says that
it and everything inside it is in another. A screen reader can then use a voice for it: UI Automation's
`Culture`, AT-SPI's `Locale` and `language`, and a locale on Android's text.

**Changed.** On Linux every object said it was in the language of the system's number format. It says none until
the app does, and Orca keeps the voice the user chose.

**What to do.** Set `Strings.Language` before the first window, and again when the app changes language. WCAG asks
for it (3.1.1) of an app that can be in another language than the user's system. Mark parts in another language (3.1.2).

**Why.** A Swedish app was read with English sounds on an English system. See `docs/LOCALIZATION.md`, "Say what
language the app is in" (plan 25, step 3.4).

### HultUI's own text in the app's language

**New.** The text HultUI shows and says by itself, in Core's controls and in the window, comes from
`HultUIStrings` in `HultUI.Core.Localization`. Derive from it, override what you translate, and call
`Strings.Use(new Svenska())`: before the first window, or later to change the language while the app
runs. `StringTable` is the base for a table of the app's own, and `Strings.Changed` says that the language
changed.

**New.** `ContextMenuItem.Command` says which editing command (`EditCommand`) an item of a text
control's own menu is.

**Changed.** English apps show and say the same words as before.

- `Dialog.Confirm`'s and `Dialog.Alert`'s button texts are null by default, not `"OK"` and `"Cancel"`; null
  is the table's word.
- `AccessibleName` of a `SpinnerElement` and a `SplitterHandleElement` is null until the app sets it, not
  `"Loading"` and `"Resize"`. A screen reader still hears those words.

**What to do.** Build the app again: one compiled against an earlier version passes the English button
texts itself. Code that finds a text control's menu item by its label ("Copy") should look at `Command`
instead.

**Why.** An app in Swedish had English menus, placeholders and announcements, and could not change them.
The bar over a finger's selection found its items by their English labels, so translating them alone would
have emptied it. See `docs/LOCALIZATION.md` (plan 25, step 1.3a).

### The named colour schemes as themes, and fills that let their text be read

**New.** `NamedTheme.ToTheme()` in `HultUI.Themes` gives the `Theme` for a scheme:
`app.Theme = ThemeCatalog.Nord.ToTheme();`. All 11 schemes meet WCAG 2.2 AA with it. The published
ground, surface, text and accent are kept; the quieter text is lighter or darker in nine of them.

**Changed.** Three fills that lie under text are no longer always the same strength: a selection
(`Primary`, see-through), the wash of a button with no fill under the pointer and pressed, and the
command palette's chosen row. Where the text would have under 4.5 to 1 on one, it is darker (lighter on
a light theme) until the text reads, and a selection is solid as well. The built-in themes keep theirs,
but for the chosen row in `Theme.Light`, which is a little lighter.

**Fixed.** A solid `TextInputTheme.SelectionColor` hid a selected picture in the rich text editor. It is
laid over a picture at half strength at most.

**What to do.** Nothing. An app that maps a scheme onto `Theme` by hand can call `ToTheme()` and lay its
own control themes over it with `With`. To keep a fill as it was, set it:
`TextInputTheme.SelectionColor`, `ButtonStyle.HoverBackground` and `PressedBackground`,
`CommandPaletteTheme.SelectedBackground`. A selectable label's selection follows the theme's palette only.

**Why.** Every app wrote this mapping itself, and with the ones we have white on the accent failed in all
11 schemes. Selected text had 3.2 to 1 in Everforest and Solarized Dark. See `docs/THEMES.md`, "A scheme as
the app's theme" (plan 25, step 1.2).

### Default colours that meet WCAG 2.2 AA

**Changed.** `Theme.Light`, `Theme.Dark` and the controls' defaults have the contrast WCAG 2.2 AA asks
for: 4.5 to 1 for text, 3 to 1 for what tells a control from the page.

- **Outlines are darker** (lighter on a dark theme). Text fields, dropdowns, date, time and number
  fields, check boxes, radio buttons, secondary buttons and the unfilled part of a slider take the new
  `Theme.ControlBorder` instead of `Border`. `Border` itself is as it was, for dividers and cards.
- **Coloured text** (links, ghost buttons, the active tab and its line) takes the new `Theme.LinkColor`
  instead of `Primary`, and an error's text the new `Theme.ErrorColor` instead of `Danger`. Light: links
  as they were, errors `#D12424`. Dark: `#A6A8F3` and `#EE9292`.
- **`PrimaryText`, `SecondaryText` and `DangerText`** are black where the app does not set them and white
  has under 4.5 to 1 on the fill. That is more than yellow and orange: a `Primary` of `#3B82F6` (white
  has 3.7 to 1 on it) or `#14B8A6` gets black button text too. Where a darker fill under the pointer
  would take that text's contrast away, the button gets lighter instead.
- **Values.** Light: `Secondary` is `#5C6B82` (was `#64748B`). Dark: `Primary` is `#5E60EA` (was
  `#6366F1`), `Secondary` `#A3B1C4` (was `#94A3B8`), `Danger` `#DC2626` (was `#EF4444`). `FocusRing` is
  opaque in both.
- **Menus and tooltips follow the palette.** A context menu, a dropdown's list and, on a dark theme, a
  tooltip take the app's own colours. Until now an app with a palette of its own got the light theme's.
- **The row the keyboard is on has a ring** in menus, dropdown lists, the command palette and the menu
  bar. The row under the pointer has only its fill, as before.
- **A toast with a severity has a mark** beside its message, 14 DIP wide, whose shape says what the bar's
  colour says. Its green and amber are darker on a light pill.
- **A progress bar's track** is `ControlBorder` and half as thick as the fill. A track with a colour of
  the app's keeps its full thickness.

**New.** `Theme.ControlBorder`, `LinkColor` and `ErrorColor`, worked out from the palette when not set;
`ColorContrast`, the arithmetic; `ContextMenuTheme.FocusRingColor` and `FocusRingWidth`,
`CommandPaletteTheme.SelectedBorder` and `SelectedBorderWidth`, `ProgressBarTheme.TrackHeight`,
`ToastTheme.MarkSize`.

**Breaking.** `ToastTheme.Success` and `Warning` are `Color?`: null, the default, takes a green and an
amber that stand out from the pill. Setting them is as before; code that reads them gets null when
the app has not set them.

**What to do.** Nothing, to take the new look. A colour the app sets always wins, whatever its contrast:

- To keep the faint outlines: `new Theme { ControlBorder = yourBorder, … }`. To keep white text on
  a brand colour: `PrimaryText = Color.White`. For no ring: `FocusRingColor = Color.Transparent`.
  For no mark on a toast: `MarkSize = 0`.
- An app that draws text in `theme.Primary` or `theme.Danger` should use `LinkColor` and `ErrorColor`.
  This matters most on the dark theme, where both fills got darker so that white reads on them.
- An outline of the app's own round something to type in or press should use `ControlBorder`.
- A `ContextMenuTheme` written only to match a custom palette can go.

**Why.** The default field outline had 1.2 to 1 on white, so a field with nothing typed in it could not
be seen by someone with low vision, and the row the keyboard was on in a menu had 1.1 to 1.
See `docs/THEMES.md`, "Colours the theme works out" (plan 25, step 1.1).

### `DialogPresentation` and `DialogOptions.Presentation` are gone

**Changed.** Both are removed. `Overlay` was the default and the only value that worked; `Window`
threw `NotSupportedException` on every platform.

**What to do.** Delete `Presentation = DialogPresentation.Overlay` where an app sets it. Dialogs show
as they did.

**Why.** A dialog in a window of its own costs 154–178 ms to open, is a separate application to
AT-SPI and cannot exist on Android. Dialogs are to fit the window they are in instead (plan 25, A3).

### macOS is no longer listed as supported

**Changed.** The README and the guides said HultUI runs on macOS. It compiles there, but no window has
been tested on a Mac, and accessibility, notifications and stored credentials do not exist for it. No
code changed.

### A computed or a build that throws recovers with the next change

**Fixed.** After a `Computed` threw once, no effect or component reading it heard of a later change.
After a `Build()` threw, the child components it had already placed were gone from the screen until a
build succeeded. Now the computed's readers get its next value, and a failed build leaves the screen as
it was, child components included.

**What to do.** Nothing. An app that catches the exception and goes on can rely on it. An effect that
catches a throwing computed's exception itself now also runs when the computed starts to throw.

### A terminal shows the focus when its cursor is hidden

**Fixed.** A terminal shows the keyboard focus with its cursor. When the program hides the cursor, as many full-screen
programs do, or the user scrolls away from it, nothing showed it. The window's focus ring now goes round the terminal
then, by the rule of every ring: when the keyboard is in use, not after a click. It comes half a second after the
cursor goes, so a program that hides its cursor to redraw brings none, and goes as soon as the cursor is back.

**What to do.** Nothing in most apps. An app that shows the focus its own way, with a border or a header, sets
`ShowsFocusVisual = false` on its `TerminalElement`. So can one whose terminal is all there is in the window. The ring
is drawn outside the terminal, so leave it 4 pixels beside other controls; at the window's edge it is drawn inside.

**Why.** WCAG 2.4.7. See "Input" in `docs/design/TERMINAL.md`.

### The terminal: all of it by keyboard, a way out of it, and a context menu

**New.**

- **Ctrl+Shift+L leaves a terminal** for the control after it. The program in it has Tab, so there was no way out
  without a mouse. Screen readers announce the key as the focus comes.
- **Ctrl+Shift+M starts a selection mode**: arrows, Ctrl+arrows, Home, End, PageUp and PageDown move through the text and the
  scrollback, Shift selects, Enter copies, Escape ends it. Tab goes from link to link, and Enter opens one.
  From code it is `TerminalElement.SelectionMode`, and `SelectAll()` is new too.
- **A context menu** with these, copy, paste, find and the link under the pointer. It opens on a right click, the Menu
  key and Shift+F10.
- **Blinking can be turned off**, in that menu, with `TerminalController.Blinking` or with `TerminalOptions.Blinking`. The system's
  reduced motion turns it off as well.
- **`TerminalElement.Shortcuts`** lists the terminal's keys. Ctrl+Shift+L and Ctrl+Shift+M can be changed there.

**Changed.**

- **A selection stays on its text when the terminal's width changes.** It stayed on its rows and columns, where other text
  had come. A block selection is dropped by a new width.
- **A right click opens the menu**, and Shift+F10 does at a prompt. A program that tracks the mouse still gets its right
  clicks, and a full-screen program, or one that asked for every key, its Shift+F10.
- **A disabled terminal's cursor** is hollow and does not blink.

**Fixed.** With Narrator on, the program did not get the first Tab after new output, so a shell did not complete. Narrator
took it because the terminal's text said it was read-only.

**What to do.** Nothing in most apps. An app that handles Ctrl+Shift+L, Ctrl+Shift+M or another of these chords in an
ancestor of the terminal keeps it: give the user another key with `TerminalElement.Shortcuts.Rebind("leave", ...)`. An app
that wants no menu sets the terminal's `ContextMenuItems` to null. One that opened its own on a right click sets
it there. A translated app has seven new texts in `HultUIStrings`, from `SelectionMode` to `SelectionModeOff`.

**Why.** WCAG 2.1.1, 2.1.2 and 2.2.2 (plan 25, step 3.5). All the keys are in `docs/design/TERMINAL.md`, "Input".

### The terminal: no extra space where a wide character wraps

**Fixed.** A wide character, such as 東 or an emoji, that has no room in the last column goes to the next row and
leaves a cell empty. That cell counted as a space. Now copied and selected text has no space there, a search finds
text that runs across the place, a screen reader hears no gap, and a resize no longer drops a space that the program
wrote just before such a character.

**What to do.** Nothing. An app that took the extra space out of `SelectedText` itself can stop.

**Why.** The engine could not tell the empty cell from a space. It has a mark of its own now (`docs/design/TERMINAL.md`,
problem 43). On Windows without the `OpenConsole.exe` that `HultUI.Terminal.Pty` ships, the system's own console writes a
real space there, and that one stays.

### Dropdowns, date pickers, popovers and tooltips work in a virtual list's rows

**Fixed.** Inside a row of a `VirtualList`, a click on a dropdown opened nothing, and a tooltip never
showed. The list did not tell a row's children which window they are in.

**What to do.** Nothing.

### Tooltips: Escape, the keyboard and screen readers

**Changed.** An element's tooltip (`.Tooltip(...)`) now follows WCAG 1.4.13:
- Escape closes it, before a dialog, a menu or the app's own handler hears the key.
- The pointer can move onto it without closing it.
- A key that moves the focus to the element opens it, after the same delay.
- It opens above the element when the window has no room below. It used to cover the element.
- A screen reader says it as the element's description, or as the name of an element that has none.

**New.** `IOverlayHost.ShowTooltip` shows a control's own tooltip under the same Escape rule. The charts
use it.

**What to do.** Usually nothing. Look for three things:
- A test that reads an element's `Description`, or counts nodes, may now find the tooltip's text. A
  plain box with a tooltip has a node of its own.
- A test that presses Escape with a tooltip open needs to press it twice.
- An icon button that has a tooltip but no `AccessibleName` was read as "button" and is now read by its
  tooltip. A short `AccessibleName` is still better when the tooltip is a sentence.

**Why.** A tooltip was for the mouse alone, and the guides tell apps to explain a disabled button with
one (plan 25, B4).

### A diagram's highlight goes with the edge under the pointer

**Fixed.** When a new view no longer had the edge under a resting pointer, the diagram went on highlighting it:
every node and edge stayed dimmed until the pointer moved. Now the highlight goes with the edge.

**What to do.** Nothing.

### A button's tooltip no longer opens over the menu it opened

**Fixed.** With a button's tooltip open or about to open, opening its menu, dropdown, popover or dialog left the
tooltip on top. The first Escape closed only the tooltip, and a second one was needed for the menu. Now a popup
that opens closes the tooltip, and the button has none until the popup has closed. This holds for the keyboard and
for the pointer. While a menu is open, no element shows its tooltip. A chart's own tooltip does the same.

**What to do.** Nothing in an app. A test that presses Escape twice to close such a menu needs one press.

**Why.** Tab to `VideoPlayer`'s speed button and Enter showed "Playback speed" over the list of speeds half a second
later.

### Toasts with an action wait for an answer

**Changed.** A toast with an action (`ToastHost.Flash(..., action: ...)`):
- stays until the user chooses the action or closes it. It went after 4.5 s
- has its action and a new close button as real buttons, in the Tab order. The whole pill was the
  button, and no key reached it
- is read as an alert named by its message, with the two buttons inside. It was a button named by the
  action
- keeps its place when a plain toast comes, which shows above it. It was replaced, and its action lost

A plain toast keeps its 1.7 s. The pointer on it now holds it, and a click or a tap closes it.

**Breaking.** `ToastHost.ActionSeconds` is `float?`. Null, the default, is "until answered".

**What to do.**
- Where the action can also be reached another way, and the toast should go by itself, pass `seconds:`
  or set `ActionSeconds`. Its time waits while the pointer or the focus is on it.
- A test that finds the toast as a button named by the action still finds that button. One that looks
  for the message in its description now finds an alert of that name.
- `Message`, `Severity`, `Action` and `Opacity` are the newest toast's: two can be up.
- An app that makes a `ToastElement` itself sets `OnClose` for the close button.

**Why.** Someone who uses the keyboard or a screen reader could not reach the action at all, and
someone slow could not in time (WCAG 2.1.1 and 2.2.1; plan 25, B9).

### Names and announcements that were missing

**Changed.** A screen reader now hears:
- **Find bar:** the count, or "no matches", once typing pauses and at each step.
- **Table:** a sort by a press on a header, where the table sorts its own rows. Only an app's own sort
  was announced.
- **Spinner:** the name "Loading", until the app gives its own. It is announced after a second.
- **Splitter handle:** the pane's size as a value, which the reader can set.
- **`Dialog.Confirm` and `Dialog.Alert`:** the message, as the dialog's description.
- **Video player:** "Buffering" after a second's wait, and "Cannot play" at once.

**Changed names.** A button that shows letters has them in its name, so it can be pressed by saying them:
"Match case (Aa)" in the find bar, and "Heading 1 (H1)", "Clear formatting (Tx)", "Picture (Pic)" and
"Table (Tbl)" on the rich text toolbar. A toolbar with its own icons keeps the plain names. Shortcut keys
are the buttons' descriptions.

**What to do.** Usually nothing. A test that finds one of these buttons by name can use its automation id
instead ("find-case", "richtext-heading1"). An app that announces its own find count or sort can stop.

**Why.** WCAG 2.5.3, 4.1.2 and 4.1.3 (plan 25, step 0.5).

### A button never breaks a word of its label

**Changed.** A button offered slightly less width than its label needs broke inside the word: "Ico" over
"n". It keeps each word whole now, and is as wide as its widest word at least. A label of several words
still wraps between them, one of one line (`MaxLines(1)`) still truncates, and other text still breaks a
word too long for its line.

**What to do.** Look at a button in a very narrow place. It may now reach past that place, where it
showed a broken word. Give it more room, or a label with `MaxLines(1)` and an ellipsis.

**Why.** Larger text made it common (WCAG 1.4.4 and 1.4.10, plan 25 step 0.7).

### Menus, lists of choices and calendars act when the button is released

**Changed.** A menu item, a dropdown's or combo box's choice, and a calendar's day or month arrow act when
the mouse button is released on the item that was pressed. They acted at the press. Letting go elsewhere
chooses nothing, and the list stays open. A finger already worked this way. Opening a list is unchanged.

**What to do.** Usually nothing. A test that sends only `MouseDown` to such an item has to send `MouseUp`
too, or use `Click`.

**Why.** A press on the wrong item could not be taken back (WCAG 2.5.2, plan 25 step 0.6).

## 0.1.0-preview.2 (2026-12-21)

### Accessible rectangles are cut to the boxes that hide their overflow

**Changed.** A node's rectangle (UIA's BoundingRectangle, AT-SPI's extents, Android's bounds) is
what is drawn of its element: its box cut to every box above it, up to the nearest scroll view,
that hides its overflow (`Overflow.Hidden` on either axis), as drawing and the pointer's hit test
cut it. A node such a box hides entirely has a rectangle of no size at the box's edge and is
offscreen. A point given to UIA's ElementFromPoint finds what is drawn there. A scroll view's
viewport cuts nothing, as before: a row scrolled out keeps its rectangle and is offscreen.

**What to do.** Nothing. A headless test that reads `HeadlessElement.Bounds` of a node inside a
box that hides its overflow gets the visible part; `HeadlessElement.Click` still clicks the centre
of the element's own box.

**Why.** A panned line's box (`HorizontalPan.Cell`) is the cell's width plus what there is to
pan, so its rectangle ran past the cell by the offset on the left and by what was left on the
right: in Junction's diff and Vesper Commander's reader and compare view a reader's highlight
covered the line numbers, the other pane and the window's edge, a click at its centre missed
the line, and a point on a line number found the line. Its rectangle is now its cell at every
offset, and a pan step raises no BoundingRectangle change for it (plan 17 round 22).

### Scrubber stills at the card's width: `ScrubPreviewCache.StillWidth`

**New.** `ScrubPreviewCache.StillWidth` is how wide a still is made, at most, in pixels. It is 352
when nothing sets it, the width every still had until now: twice the 176 points `VideoPlayer` draws
the card, sharp up to a display at 200 %. On a display at 100 % that is four times the pixels the
card draws: a 16:9 still is 279 KB and a film's 120 are 33 MB. At 176 they are 69 KB and 8 MB.
`MpvFrameSource` makes each still at this width. A change while the stills are being made applies
to the next one; a wider width also makes the narrower ones again, each shown until its
replacement lands, and a narrower one keeps them.

**What to do.** Nothing, to keep the stills as they were. To save the memory, set it to
`VideoPlayer.PreviewWidth` times `Window.DisplayScale`, and again from `Window.Resized`, which is
how a move to a display at another scale arrives; Reel's ReelApp.Preview.cs does both. A frame
source of your own returns encoded images, which the cache cannot size: have the `decode` you give
the constructor scale them to `StillWidth`. `MpvFrameSource.GrabAsync` returns its BMPs at the
width the cache last asked of it, 352 before it asked any.

### `HorizontalPan`: the panned content keeps its width, so a step only moves it

**What it does now.** `Cell(content)` gives the content two margins: left `-Offset` and right
`Offset - MaxOffset`. The cell's stretch subtracts both, so the content is as wide as the cell
plus `MaxOffset` at every offset; it was the cell plus `Offset`. A pan step moves the content and
changes no width, so no text in it is shaped or laid out again. A `ViewportWidth` or
`ContentWidth` that moves `MaxOffset` moves the cells too, at the same offset: the right margin
follows it.

**What changes on screen.** A line longer than the cell now reaches the cell's right edge at
every offset short of the end. A label with right padding of its own (Junction's code labels
have 10 px) used to end its long lines that much short of the edge, and a label clipped to whole
characters (Vesper Commander's) ended at the last whole one. At the far right nothing changes.
In Junction's unified diff at offset 0, rows with very long lines no longer squeeze the sign
column by up to 1.8 px, so every row's code starts at the same x.

**What to do.** Nothing, unless an app sets the right margin of content it gives `Cell`: the pan
owns both horizontal margins now, as it owned the left. A panned label's box runs past the
cell's right edge by `MaxOffset - Offset`, as it already ran past the left edge by `Offset`; the
cell clips it, and its accessible rectangle is cut to the cell (see above).

**Why.** Each step widened the content, and every line on screen was laid out again at its new
width. Per step, before → after (plan 17 round 22):

- Headless, a key / a sideways wheel notch: Junction's diff 5.0–12.6 / 3.7–51.4 KB → 0.19 /
  0.11 KB; Vesper Commander's reader and compare view 5.5–12.0 / 5.4–32.5 KB → 0.19–0.32 /
  0.11–0.14 KB. Shaper calls a step → 0.
- Real window (NativeAOT, 100 %, 20 keys or 20 notches): Junction's Commit diff 4.8 / 3.8 KB →
  0.11 / 0.07 KB, its split diff on long lines 23.6 / 50.0 KB → 0.11 / 0.07 KB; Vesper
  Commander's reader on a 1 MB markdown file 65.5 / 35.6 KB → 1.1 / 0.11 KB (the 1.1 KB is one
  20 KB allocation of the layout in the first steps).

Every row now draws its whole line, which the cell clips: up to five times the glyphs a frame
on lines of 800–1,700 characters. In a real window a pan frame on such lines cost about the same
or less (median 0.85–1.33 ms against 0.96–1.79 ms); a CPU raster (headless) pays up to 0.9 ms
more for a frame of 34,000 glyphs.

## 0.1.0-preview.1 (2026-12-15)

The first packages on nuget.org.

### A second launch brings its activation token: `Window.Raise(token)`

**New.** `SecondLaunch.ActivationToken` is the token the forwarding launch's launcher gave it
(`XDG_ACTIVATION_TOKEN` on Wayland, `DESKTOP_STARTUP_ID` on X11), and `Window.Raise(token)` raises
with it. On Wayland that is the only way a window in the background may come forward: the
compositor refuses a raise without a token from the person's own action, and the running copy has
none. The single-instance message is version 2; version 1 is still read.

**What to do.** In a `SingleInstance.Listen` handler, raise with the launch's token:
`window.Raise(launch.ActivationToken)`. A launch from a terminal has no token; on Wayland its
window stays where it is. `IPlatformWindow.Raise(string?)` has a default that raises as before,
so a platform window of an app's own needs no change. X11 forwards the token but does not use it yet.

### `TerminalEmulator`: the desktop's terminal on Linux

**New.** `HultUI.Core.Platform.TerminalEmulator.Find(preferred)` finds the terminal to open on
Linux and the BSDs: the app's own choice, then `$TERMINAL`, then the desktop's (Konsole on KDE;
ptyxis, GNOME Console or gnome-terminal on GNOME; …), then any known terminal on `PATH`. Null on
Windows and macOS. `Open(dir)` and `Run(dir, argv)` give a `ProcessStartInfo` with that terminal's
own arguments for the folder and the command — gnome-terminal and ptyxis ignore the launch's
working directory — and `RunShellCommand(dir, line)` runs a typed line in the person's shell and
leaves the window open, as `cmd /k` does.

**What to do.** An app that launches `x-terminal-emulator` or a fixed list itself can use `Find`
instead. Junction's "Open terminal" and Vesper Commander's command line now do.

### `Window.DragFilesOut` works on Wayland

**New.** Dragging files out to other applications, which was Windows only, now works on Linux
under Wayland: a `wl_data_source` offering `text/uri-list`, as file managers do, on SDL's own
connection. `CanDragFilesOut` reports true there; on X11 (and XWayland) it stays false.
`HULTUI_TRACE_DND=1` writes each step of a drag to stderr.

**What to do.** Nothing, if the app already asks `CanDragFilesOut` before the press that starts a
drag — while building its rows, say. On Wayland the compositor starts a drag only for a press it
can name, and HultUI begins recording presses at that first question; a drag started from a press
made before it does not start (it returns `DragEffect.None`). `DragFilesOut` returns at the drop;
`Move` and `Copy` come back as on Windows, and `Link` is never chosen (Wayland has no such action).

### Files on the clipboard: `IClipboard.SetFiles` and `GetFiles`

**New.** `clipboard.SetFiles(paths, cut)` puts files on the system clipboard in the formats the
desktop's file manager uses, and `clipboard.GetFiles()` reads them back — a `ClipboardFileList`
of paths and whether they were cut — whichever app put them there. Both are extension methods on
`IClipboard` (`HultUI.Core.Platform.ClipboardFiles`), so they work with every backend, headless
included.

What goes on the clipboard: on Windows the file list Explorer reads (`text/uri-list`, which the
Windows clipboard turns into `CF_HDROP`) and Explorer's `Preferred DropEffect`; elsewhere
`x-special/gnome-copied-files` (GNOME Files, Nemo, Caja, Thunar), `text/uri-list` with
`application/x-kde-cutselection` on a cut (Dolphin), and the paths as plain text. The new names
are on `ClipboardFormats`.

**What to do.** An app that copies files with `SetData([Uris] = …)` of its own can call
`SetFiles` instead, which adds the cut mark each desktop needs. Vesper Commander did this with
its own Win32 code and an in-process list; it now uses `SetFiles`/`GetFiles`, which is what makes
its copy, cut and paste work with GNOME Files and Dolphin.

### `HorizontalPan`: a pan step moves the cells on screen and no longer calls `onChanged`

**What it does now.** Whatever moves the offset moves the content of the cells on screen, with
no build:

- a pan step: the arrow keys (`HandleKey`), the sideways wheel (`HandleScroll`, or a list's
  `ScrollSidewaysWith(pan)`), a scrollbar drag, the middle-click autoscroll, `PanBy` and `PanTo`;
- `Reset()`;
- a `ViewportWidth` or `ContentWidth` that clamps the offset (a wider column at the far right
  of a line), or gives back an offset it clamped (narrowed again).

The pan keeps the content of each cell `Cell(content)` makes. When the offset moves, it gives
every such content that is still in a tree the new left margin (`-Offset`) and marks it for
layout. The scrollbar's thumb follows on its own, as before. A cell that a list recycled, or a
twin a rebuild patched away, is let go.

**When `onChanged` runs.** Only when the offset moves and no content made by `Cell` is in a
tree: an owner that places its content from `Offset` itself, in its build, still hears of every
step. An owner that uses `Cell` no longer hears of steps at all.

**What a row must not hold.** The offset. Anything an app keeps from build to build to decide
whether its rows are still good (a row-shape key, a cache, a memo) must not include `Offset`. A
row made again is still right, but it costs a build of every row on screen for each step, which
is what this change removes.

**Why.** Every step called `onChanged`, the owner built, and because the offset was part of the
rows' shape, every row on screen was made again at the new offset. Measured on the apps in this
repository (plan 17 round 21, headless, per step, before → after):

- Junction, Commit diff, Right/Left keys: 248.6 KB and 240 elements made → 5.0 KB and none.
- Vesper Commander, reader: 314.6 KB and 317 elements → 6.0 KB and none.
- Vesper Commander, compare view: 537.5 KB and 558 elements → 9.5 KB and none.
- A 4 px window step with the view at the far right of a line (the offset clamps): 250–560 KB
  and a build → 2.4–3.4 KB and no build (36 KB widening Junction's split diff); Junction drew
  two frames a step, now one.

In a real window (NativeAOT, 150 % scale, the mean step of 32 sideways wheel notches or 16
keys): Junction's Commit diff 252 KB and 240 elements → 8 KB and none; Vesper Commander's
reader 296–311 KB and 293 elements → 8 KB (wheel) and 6 KB (keys) and none, 23–28 KB in the
first round after the reader opens.

The frames drawn are the same pixels a full build at the same offset draws.

**How to migrate.** Take the offset out of whatever decides that the rows must be made again.
In Junction's diff the rows are kept while a `DiffRowShape` stays equal.

Before:

```csharp
private readonly record struct DiffRowShape(
    IReadOnlyList<DiffRow> Rows, FileHighlight? Highlight, DiffInteract? Interact, bool Wrap,
    float PanOffset, string CodeFont, float CodeSize, /* … */);

var rowShape = new DiffRowShape(rows, hl, interact, _diffWrap, _diffPan.Offset, CodeFont, DiffCodeSize, /* … */);
```

After:

```csharp
private readonly record struct DiffRowShape(
    IReadOnlyList<DiffRow> Rows, FileHighlight? Highlight, DiffInteract? Interact, bool Wrap,
    string CodeFont, float CodeSize, /* … */);

var rowShape = new DiffRowShape(rows, hl, interact, _diffWrap, CodeFont, DiffCodeSize, /* … */);
```

And drop any check that builds because the offset moved, such as one that compares the offset
with the one the rows were made at after the viewport changes:

```csharp
// Before
_diffPan.ViewportWidth = CodeWidthFor(_diffLaidOutWidth);
if (_diffBarBuilt != _diffPan.CanPan) { MarkDirty(); return true; }
if (_diffPan.Offset != _diffRowShape.PanOffset) { MarkViewDirty(); return true; }

// After: only the scrollbar coming or going needs a build
_diffPan.ViewportWidth = CodeWidthFor(_diffLaidOutWidth);
if (_diffBarBuilt != _diffPan.CanPan) { MarkDirty(); return true; }
```

Vesper Commander's reader did the same with a tuple: `(ViewerWrap, _viewerPan.Offset,
ViewerCodeWidth())` became `(ViewerWrap, ViewerCodeWidth())`.

Two more things to check:

- **Decide whether the scrollbar is on screen from your own build.** Keep a flag where the
  build adds `pan.Scrollbar(...)` (when `CanPan`), and build again when `CanPan` no longer
  matches it. Do not read `pan.ScrollbarElement` for this: a build that drops the scrollbar
  reconciles the next sibling into its place, so the old element stays in the tree. Vesper
  Commander read it that way and kept a narrowed view with no scrollbar.
- **Anything else that shows `Offset`** (a column readout, a header that pans with the rows
  but is not made by `Cell`) is no longer brought up to date by a step. Make it with `Cell` too,
  or update it where the app routes the step (for example, after `pan.HandleKey(e)` returns
  true).

**If an app does not migrate.** It still draws correctly: a step moves the cells on screen, and
the owner does not build for it. But:

- the next build for any other reason (a key elsewhere, a toast) finds the offset in its row
  shape changed and makes every row on screen again, once;
- a check that builds when the offset moves, run after a resize or a layout, still builds;
- whatever the app updated from `onChanged` on a step (other than the cells) stays as it was
  until the next build, because `onChanged` no longer runs while cells are on screen.

### Before this file began

This file began on 2026-12-07. What came before is in the first packages, so an app that began with a package has nothing to
do. An app that was built from an older source tree can find here what may ask something of it. The whole story of each is in
the [release notes](https://github.com/fredrikhu/hultui/blob/main/docs/release-notes/README.md) of its month.

**Changed.**

- **Only Tab and Shift+Tab move the focus** (2026-12-05). Ctrl+Tab, Alt+Tab and Super+Tab did too when nothing handled
  them. An app that wants one of them to move the focus binds it itself.
- **Super is not Ctrl on Windows and Linux** (2026-11-18). A Ctrl shortcut no longer answers to the Windows key, and an app
  can bind `Super+…` apart. Code that asked for Ctrl or Super itself can ask `KeyChord.IsPrimaryHeld`.
- **A picture given one side keeps its shape** (2026-10-05). The other side follows from the picture. Give it both sides
  to have the box as before.
- **`AlignItems.Baseline` lines text up** (2026-10-04). It placed items at the start of the line, as `FlexStart` does.
- **A dialog holds the keyboard** (2026-10-04). Keys and Tab stay in it, and Escape closes it with the default result.
  `DialogOptions.DismissOnEscape = false` keeps it open.
- **The wheel is shared between nested scroll views** (2026-10-04). A scroll view no longer stops the wheel event, so an app's
  own `ScrollEvent` handler on it or around it runs now, and sees what is left of the motion. One that scrolls something follows
  the three steps in [LAYOUT.md](docs/LAYOUT.md#nesting-scroll-views).
- **Borders are drawn inside the box, on whole pixels of the display** (2026-08-31). They were centred on its edge, and
  soft. Pictures that a test compares have to be made again.
- **Scrollbars have round ends and widen under the pointer** (2026-08-30 and 31). `ScrollbarRadius = 0` and
  `ScrollbarExpandOnHover = false` give the old look.
- **Holding the middle button scrolls** (2026-08-27) in a scroll view that has something to scroll.
  `MiddleClickAutoScroll = false` gives the button back to the app.
- **An item that shrinks keeps the room its content needs** (2026-08-16), as in CSS. `MinWidth(0)` or `MinHeight(0)` lets it
  shrink past that.

**New.**

- **Text:** `RichTextEditor` with a toolbar, find, tables, pictures and export as HTML and RTF; `HultUI.RichText.Markdown`;
  `ComboBox`; `FindBar`; undo and redo in text fields; `TextInputElement.Select`, `InsertText` and `AtomicRuns`.
- **Controls:** `TableView`, `Popover`, `Expander`, `MenuBar`, `CommandPalette`, `Kbd`, `Scrollbar`, and pickers for dates and
  times. Tabs have keys, icons and menus, can be moved and dragged between strips, and scroll when they do not fit.
- **Layout:** sticky positioning, `AspectRatio`, `Outline`, and virtual lists that flow into columns.
- **Keyboard:** `ShortcutMap` and `KeyChord`, `&` mnemonics on buttons, check boxes and menus, and context menus opened
  and worked by keys.
- **Desktop:** `Application.DesktopColorScheme`, `Application.SetAppMetadata`, `Window.RequestActivationToken`,
  `Window.Placement`, `SingleInstance`, and `AppFolders` and `JsonFile` for an app's files.
- **Animation and tests:** `Repeat`, `Loop` and `Yoyo` on a tween; `HultUI.Headless` with display-list snapshots and golden images.
