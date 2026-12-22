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
| `HultUI.Diagrams` | `DiagramStrings` | What a screen reader is told of a diagram and of each node's edges |

`HultUIStrings` has the rest: the terminal's name, and the words the Windows, Linux and Android bridges add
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

Three things keep the words they were made with:

- **A menu, a dialog's own buttons, a popover's name and a phone's edit bar that are open.** They have the new
  words the next time they open.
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

## What is not in the table yet

- **The names of keys** in menus and tooltips ("Ctrl+C", "Esc").
- **Units and numbers in charts and in the player** ("1.24 µs", "0.5×"). A chart's axis formats its values:
  give it a `Culture` or a format of your own.
- **Exception messages, logs and DevTools** stay English. They are for developers. So does a reason that
  comes from outside HultUI, such as the one a media backend gives for a file it cannot play.

Dates and times follow the `Culture` of the control, which is the current culture by default. An app
built with `InvariantGlobalization` has no culture data, but can still translate the text. See
[Native AOT](NATIVE-AOT.md).

## Test that nothing is left out

HultUI's own test derives a table that puts every string between « and », shows every control in it and
fails on any text without the marks (`tests/HultUI.Headless.Tests/StringsTests.cs`, with the marked table in
`tests/Shared`; each package has such a test). The same works for an
app: use a marked table for its strings and ours in a [headless test](HEADLESS.md), and look for text
without marks in the accessibility tree.
