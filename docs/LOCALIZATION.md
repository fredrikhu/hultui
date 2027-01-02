# Localization

HultUI shows and says some text by itself: a text field's menu has "Copy", an empty date field says
"Select a date…", and a screen reader hears "Report, tab 2 of 5" when a tab moves. That text is in
English until the app gives a translation.

## Translate the text

Derive from `HultUIStrings`, override what you translate, and hand it to `Strings.Use`:

```csharp
using HultUI.Core.Localization;

sealed class Svenska : HultUIStrings
{
    public override string Cut => "Klipp ut";
    public override string Copy => "Kopiera";
    public override string TabMoved(string tab, int place, int count) => $"{tab}, flik {place} av {count}";
}

Strings.Use(new Svenska());
```

- **A member you leave out stays English.** So does a string that a later version of HultUI adds, until
  you override it.
- **A sentence with a number in it is a method.** It gets the number itself, so the member decides the
  word order, the plural and how the number is written.
- **Each member says where it is used**, in its documentation comment: shown, spoken or both.
- **A member can be asked from any thread and often.** Return a constant, or a string made from the
  arguments.

Call `Strings.Use` before the first window. It needs no resource files and no reflection, so NativeAOT and
trimming need nothing.

## Say what language the app is in

```csharp
Strings.Language = "sv";
```

A screen reader can then speak the app with a Swedish voice, also on an English system. Set it before the
first window, on the UI thread, and again when the app changes language, before `Strings.Use`. It is a language
tag, as in HTML's `lang`: "sv", "pt-BR", "zh-Hant". "sv_SE" throws.

- **Until you set it, nothing is told**, and the reader keeps its own voice. HultUI cannot know what
  language an app's text is in, and a wrong answer gets it read by the wrong voice.
- **It changes no text and no number.** Those are `Strings.Use` and `CultureInfo.CurrentCulture`.

**A part in another language** says so itself, and everything inside it is in that language too:

```csharp
Text.New("Tout est bien qui finit bien.").Language("fr")
```

- **What a field holds is not said to be in the app's language**, since the user wrote it. Give the field a
  `Language` where you know: the answer in a language course, the right side of a translator.
- **It covers the field's name as well.** The label beside it keeps its own.
- **A phrase inside one text** has no language of its own. Make it a text of its own if it matters.

| Reader | What it takes the language from |
|---|---|
| Orca | Each control and text, and what a field holds |
| TalkBack | The same |
| NVDA | Only what a field holds. It keeps its voice for labels and names in a native window, Windows' own apps included |
| Narrator | Each control. It also says the language, "French (France)", before a control that is not in its own |

A reader changes voice only if it has one for the language and its own setting for this is on.

## Languages read from the right

Hebrew, Arabic and others need the interface turned round as well: `app.LayoutDirection = LayoutDirection.Rtl`. See
[Right-to-left layout](RIGHT-TO-LEFT.md).

## The names of keys

A menu, a tooltip or a key chip names keys in the app's language. The names are in `HultUIStrings` too:

```csharp
public override string KeyCtrl => "Strg";
public override string KeyShift => "Umschalt";
public override string KeyDelete => "Entf";
```

- **`KeyChord.ToDisplayString()` is what to show**: "Strg+Umschalt+P". `ShortcutMap.Keys` gives the same.
- **`KeyChord.ToString()` is what to save.** It is the same in every language, and `KeyChord.Parse` reads it
  back.
- **On a Mac the modifiers are the signs a Mac uses**, in every language: "⇧⌘P".
- **Letters, digits, symbols, arrows and F keys** have one name everywhere.
- **A menu item takes the shortcut itself**: `new ContextMenuItem { Label = T.Save, Chord = new(KeyCode.S,
  KeyModifiers.Ctrl) }`. It is only shown. The app's own key handler does the work.

## Numbers, dates and times

These follow `CultureInfo.CurrentCulture`, which .NET takes from the user's system, not the table:

| What | Follows the culture in |
|---|---|
| `NumericUpDown` | The decimal separator and the minus, shown and typed. A point or a comma typed is the separator in every culture |
| `TimePicker` | 12 or 24 hours, what is between the hour and the minute, the words for AM and PM and which side they go |
| `DatePicker`, `MonthCalendar` | The order of the date, the names of months and days, and the first day of the week |
| Charts | Axis values and a flame graph's shares |
| Diagrams, the video player | Counts on edges; speeds ("0,5×") and timing ("0,3 s") |

- **One control in another culture:** set its `Culture`, or for a chart its axis's. `TimePicker.Use12Hour` and
  `FirstDayOfWeek` override that one point.
- **The app's language can differ from the system's.** Set the culture on the UI thread before the first
  window: `CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE")`.
- **Units are the international symbols** ("µs", "MB", "×") in every language, also where a language has its
  own, such as "Mo" in French. `NumberAxis.Linear(value => ...)` writes its values as the app says.
- **`NumericUpDown.Value` is a number**, so what an app saves does not change with the culture.
- **An app built with `InvariantGlobalization` has no culture data**: a decimal point and 24 hours for
  everybody. It can still translate the text. See [Native AOT](NATIVE-AOT.md).

## The other packages

Four packages have a table of their own. Give them all in one call:

```csharp
Strings.Use(new Svenska(), new SvenskMedia(), new SvenskaDiagram());
```

| Package | Table | What is in it |
|---|---|---|
| `HultUI.Media` | `MediaStrings` | The video player's buttons, menus, notices and timing panel, and what its keys do |
| `HultUI.WebView` | `WebViewStrings` | The dialogs a page opens, and why there is no page (`WebViewController.Error`) |
| `HultUI.Charts` | `ChartStrings` | What a screen reader is told of a chart and its points, tooltips, and a series without a name |
| `HultUI.Diagrams` | `DiagramStrings` | What a screen reader is told of a diagram, of each node's edges and of the edge the keys are on, and the names of the zoom and pan buttons |

`HultUIStrings` has the rest: the terminal's name, its menu and selection mode, and the words the Windows, Linux and Android bridges add
to what a reader says.

- **A language's name in a track menu** comes from `MediaStrings.TrackLanguage`, which gets the English
  name and the language's code as the file has it ("sv", "swe"). Return the English name for a language you
  do not translate. With culture data, `new CultureInfo(code).NativeName` gives most languages in their own
  words ("svenska").
- **`MediaTrack.Title` is the same in every language**, so an app can remember a track by it. What a menu
  shows is `DisplayTitle`.
- **A page's own menu and error pages** come from the web engine, in the language of the user's system.
- **The kind of a control** ("button", "check box") comes from the system or the screen reader, in its
  language. HultUI has words only for the kinds Android has none for, such as a link or a tab.

## Change the language while the app runs

Call `Strings.Use` again, on the UI thread. Every window's components build again, and the controls on
screen show the new words. `Strings.Use(new HultUIStrings())` is English again.

To change how numbers, dates and times are written as well, set `CultureInfo.CurrentCulture` first. The
controls on screen follow at the same `Strings.Use`.

Three things keep the words they were made with:

- **A menu, a tooltip, a dialog's own buttons, a popover's name and a phone's edit bar that are open.** They
  have the new words the next time they open.
- **Text the app set on an element outside a component.** The app sets it again.
- **Text the app gave the system**, such as a window's title or a notification. `Strings.Changed` is
  raised after each change: set them again there.

## The app's own text

The app's own text needs nothing from HultUI, but a table of the same kind changes together with ours:

```csharp
abstract class ReelStrings : StringTable
{
    public static ReelStrings Current { get; private set; } = new ReelEnglish();
    protected internal override void Install() => Current = this;

    public abstract string Play { get; }
}

Strings.Use(new Svenska(), new ReelSvenska());
```

`Strings.Use` puts every table in place first and then changes the screen once. A component that reads
`ReelStrings.Current.Play` in `Build` shows the new word.

An app's menus and dialogs can also take their words from HultUI's table, so that "Copy" is the same word
everywhere: `HultUIStrings.Current.Copy`.

## What wins

**Text the app sets always wins** over the table: `Dropdown.Placeholder`, `FindBar.Placeholder`,
`AccessibleName`, or the button texts given to `Dialog.Confirm`. Left unset, each is read from the table
whenever it is shown.

## Find a menu item by what it does

A text control's own menu items are in the app's language, so do not look for one by its label. Each has a
`Command`:

```csharp
var paste = items.Single(item => item.Command == EditCommand.Paste);
```

## What stays English

Exception messages, logs and DevTools stay English. They are for developers. So does a reason that comes
from outside HultUI, such as the one a media backend gives for a file it cannot play.

## Test that nothing is left out

HultUI's own test derives a table that puts every string between « and », shows every control in it and
fails on any text without the marks (`tests/HultUI.Headless.Tests/StringsTests.cs`, with the marked table in
`tests/Shared`; each package has such a test). The same works for an
app: use a marked table for its strings and ours in a [headless test](HEADLESS.md), and look for text
without marks in the accessibility tree.
