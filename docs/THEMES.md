# Themes

`HultUI.Themes` ships a set of named colour schemes — Gruvbox, Nord, Dracula, Solarized,
Tokyo Night, Catppuccin, Everforest, Rosé Pine — plus the tonal-ramp maths that turns a
handful of seed colours into the scales an app styles against. Junction and Vesper Commander
both offer the whole set; the project references nothing but `HultUI.Core`, so a palette can
be read without depending on how anything draws.

## The shape of a theme

A `NamedTheme` is about a dozen values, not forty:

| Field | What it is |
|---|---|
| `Id` | Stable key, persisted in settings. **Never rename one** — a renamed id reads back as "unknown" and silently drops the user to the default. |
| `Name`, `Blurb` | What the picker shows. |
| `IsDark` | Whether the ground is darker than the text. Decides which way every ramp runs, so it is not cosmetic. |
| `Bg`, `Surface`, `Text` | The ground, the raised bars and menus, the primary text. |
| `Neutral` | The mid-tone the grey ramp is spun from. |
| `Accent`, `Accent2` | Primary and secondary accents. |
| `Red`, `Green`, `Amber` | Deletions, additions, search hits — the three that carry meaning. |
| `SyntaxTheme` | Which TextMateSharp theme colours code. |

The published schemes are terminal and editor palettes: sixteen flat colours, no ramps. The
ramps are generated, which is why a scheme reads as itself here without matching any
particular editor's rendering of it pixel for pixel.

## A scheme as the app's theme

```csharp
app.Theme = ThemeCatalog.Nord.ToTheme();
SyntaxHighlighter.SetTheme(ThemeCatalog.Nord.SyntaxTheme, ThemeCatalog.Nord.Bg);   // an app that colours code
```

`ToTheme()` gives the `Theme` the framework's controls draw with, and every scheme in the catalogue
meets WCAG 2.2 AA with it. A seed is drawn as published where it has the contrast its place needs,
and is moved toward black or white where it has not. In the catalogue the ground, the surface, the
text, the accent as a fill and the red are never moved. These are:

| `Theme` | From | Moved for |
|---|---|---|
| `Secondary` | `Neutral` | 4.5 to 1, as it is text here. Nine of the 11 have it fainter |
| `LinkColor`, `ErrorColor` | `Accent`, `Red` | 4.5 to 1 as text; the theme works them out |
| `FocusRing` | `Accent` | 3 to 1. Gruvbox Light and both Solarized need it |
| `ToastTheme.Success`, `Warning` | `Green`, `Amber` | 3 to 1 on the surface |

`SurfaceVariant`, the fill under the pointer, is the surface with 5 % of the text colour in it, not a
step of the neutral ramp: `Neutral800` sits near the ground, and in a light scheme it cannot be seen
there. `Border` is the surface with 16 % of the text.

In Solarized Dark the quieter text is as light as the body text: the scheme's body text has only just
4.5 to 1 on a hovered row, so nothing fainter can have it.

Lay the app's own control themes over it as over a built-in one (`.With(new ButtonTheme { … })`). A
`NamedTheme` of the app's own gets the same treatment, so its seeds need no checking first. Each call
makes a new theme: call it when the scheme is chosen, not in a build.

## Ramp numbering is relative to the background

This is the part that is easy to get wrong.

**Step 100 is always the step furthest from the app's background, and step 900 the one
closest to it.** On a dark theme that runs light → dark. On a light theme it runs dark →
light.

That inversion is what lets a call site mean one thing everywhere:

- `Neutral900` is the hover tint that barely lifts off the ground.
- `Neutral300` is text you can read.
- `Accent900` backs a selected row and `Accent200` is the label on it.

Number a light theme's ramp the other way and every one of those flips — the selected row
comes out near-black with near-black text on it. `ThemeCatalogTests` pins the direction, the
monotonicity, and the `Accent200`-on-`Accent900` contrast for every scheme in the catalogue.

The neutral ramp's last two steps are pulled toward the theme's own ground
(`Ramp.GenerateNeutral`), because those steps are hover and zebra tints: they have to sit a
hair off the background the app actually paints, and a generic hue at 20% lightness lands
somewhere else entirely on a ground of `#1d2021`.

## How an app with a design of its own adopts it

`ToTheme()` is enough for an app that takes the framework's look. Junction and Vesper have a design
system, with more colours than a `Theme` has, and do it like this.

Each app keeps a colour register — `Junction.Theme.Nocturne`, `VesperCommander.Theme.Nocturne`
— that every view reads. It is a facade over a `Palette` resolved for the active theme.

**Every member is a property, and that is load-bearing.** A `static readonly Color` freezes at
type-init, so a colour captured that way keeps the startup theme for the life of the process.
The same goes for arrays built out of the register (`LanePalette`, `Swatches.All`): they are
`=>` properties for exactly this reason.

The app's own design system is not generated. Nocturne's ramps were drawn by hand in the
design handoff, so `Palette.NocturneDefault` is a literal transcription and `Palette.For`
returns it directly for that id; everything else goes through the generator. `ThemeTests` in
both app test projects pins the default palette channel-for-channel, which is what keeps
"switchable" from quietly meaning "slightly different".

## Switching at runtime

`Nocturne.Use(id)` swaps the palette and points `SyntaxHighlighter` at the matching code
theme. Three things must follow it, and none of them happen inside:

1. **Invalidate the icon cache.** Glyphs are rasterized in the colour they were asked for
   (`Ui.InvalidateIconCache()` in Junction, `Icons.InvalidateCache()` in Vesper).
2. **Reassign `Application.Theme`** from `ToHultTheme()`. The framework's built-in widgets —
   text fields, context menus, checkboxes — read their own copy, and `StyleResolver`
   re-applies it every style pass.
3. **Drop cached syntax spans.** A span is a plain colour once handed out; nothing about it
   says which theme produced it, so every tokenized diff, preview and viewer keeps the old
   palette until it is re-tokenized. Two schemes with one `SyntaxTheme` need it too: their
   comments are fitted to different grounds.

Then rebuild.

## Following the desktop's light or dark setting

`Application.DesktopColorScheme` is the desktop's preference — `Light`, `Dark` or
`NoPreference` — read through SDL (on Linux the XDG desktop portal's
`org.freedesktop.appearance` `color-scheme`, on Windows the system's app mode), and
`Application.DesktopSettingsChanged` is raised on the UI thread when it changes. Read it before the
first frame, so the app starts in the right theme, and follow the event:

```csharp
void FollowDesktop() => app.Theme = Theme.For(app.DesktopColorScheme, app.DesktopContrast);
FollowDesktop();
app.DesktopSettingsChanged += FollowDesktop;
```

HultUI reports the preference and never changes `Application.Theme` itself; NoPreference means the
desktop says nothing (no portal, no session bus). An app with its own palettes does the three steps
of "Switching at runtime" in the handler.

## Following the desktop's contrast setting

`Application.DesktopContrast` says whether the user asked the desktop for more contrast (`IsHigh`),
and on Windows with which colours (`Colors`). `Theme.For(scheme, contrast)` gives the theme for both
answers:

| The desktop says | `Theme.For` gives |
|---|---|
| the usual contrast | `Theme.Light` or `Theme.Dark` |
| more contrast, and no colours (GNOME, Android 14 and later) | `Theme.HighContrastLight` or `Theme.HighContrastDark` |
| a Windows contrast theme | a theme made from the user's own colours, whatever the scheme |

- **The two high-contrast themes** have 7 to 1 for text on every ground (WCAG's AAA), and draw every
  outline and divider in full.
- **A Windows contrast theme** is colours the user chose, and often made. The theme uses them for what
  Windows' settings page says they are for: background, text, hyperlinks, selected text, button text.
  Two more follow from them. What the pointer is over is a mix of the background and the text. The focus
  ring is the selection's colour, moved until it stands out from the background. It has no red: a
  dangerous button has the selection's colours, and an error's text has the text's.
- **An app with a scheme of its own** uses it at the usual contrast only:

  ```csharp
  app.Theme = app.DesktopContrast.IsHigh
      ? Theme.For(app.DesktopColorScheme, app.DesktopContrast)
      : ThemeCatalog.Nord.ToTheme();
  ```

- **Colours an app draws itself** come from `app.Theme` too, or they stay as they were. A user who
  asked for more contrast needs them most.

Where it is read: Windows' contrast theme; on Linux the settings portal's `contrast`, or GNOME's
`high-contrast`, which comes through the same portal; on Android 14 and later the contrast setting, where
anything above the standard counts. High-contrast text on older Androids is not read.

## The desktop's text size

A user who asked the desktop for larger text gets it in every HultUI app, with nothing for the app to do. It
is "Text size" on Windows, the font size on Android, and "Large text" or the scaling factor on GNOME.
`Application.DesktopTextScale` says what they asked for: 1 is the usual, 1.5 half as large again.

**Everything grows, not the text alone:** rows, buttons, icons and spacing keep their proportions, so no text
is cut by a row of a fixed height. It is the zoom of `Window.UserScale`, in a factor of its own.

- **A window opens larger**, with as much in it as the app asked for, up to the size of its screen. One that
  is placed (`Window.Placement`) keeps the size it was saved with.
- **An open window keeps its size** when the setting changes, and has less room inside: 800 × 600 becomes
  400 × 300 units at 200 %. `Window.Resized` is raised, as when the user drags its edge.
- **`Window.SetMinimumSize` grows with the text**, and never past the screen. An open window smaller than its
  new minimum grows to it.
- **The app's own zoom is multiplied.** `Window.UserScale` holds what the app set, and never changes with the
  desktop. The two together stay between 0.5 and 3.

**Look at your app at 200 %.** On a 1080p screen that leaves about 960 × 520 units, on a phone 200 wide. A
headless test opens it like that ([HEADLESS.md](HEADLESS.md)):

```csharp
using var session = HeadlessSession.Create(1200, 800, options: new HeadlessOptions
{
    TextScale = 2f,
    Monitors = HeadlessMonitors.Row((1920, 1080)),
});
```

**An app can say no**, for example until its layout can take it:

```csharp
app.FollowsDesktopTextScale = false;
```

Set it before the first frame, or the windows open at one size and draw at another. `DesktopTextScale` still
says what the user asked for.

**On X11 the factor stays 1:** GNOME puts the text size into the display's scale there, for all apps, so a
window already has it. **A WinForms host** keeps its control's size, and what is in the control grows.

## Colouring code and diffs

`HultUI.Syntax` turns text into coloured spans with VS Code's TextMate grammars, in the code
theme above. `SyntaxHighlighter.TokenizeLines(path, text)` gives one span list per line, for
views that draw a row per line, and `SpansForText(path, text)` one list for a `Text` or
`TextArea` that holds the whole text. The file's extension picks the grammar, and
`CanHighlight(path)` says up front whether one exists. Tokenize on a worker: the first call
loads the grammars, and a large file takes the low hundreds of milliseconds.

Code themes set comments back from the code, and each was made for its own ground: on the ground of
nine of the 11 schemes, comments had less than 4.5 to 1 (Nord and Everforest 2.1, Solarized Light 2.5). So
`SetTheme(name, background)` takes the ground the code is drawn on, and a comment too faint there is
moved toward black or white until it has 4.5 to 1. The other colours stay the theme's, also those
under 4.5 to 1 (Solarized Light's strings and keywords have about 3), and on a diff's tinted rows a comment has
3 to 4.5 to 1. `SetTheme(name)` alone changes nothing.

A diff shows a few lines of two versions of a file, and `TokenizeDiff` colours only those. A
line's colour depends on the lines above it (a block comment opened 900 lines up), so each
version is walked from its first line to its last shown one, and the lines both versions start
with are walked once. So are the stretches they share between hunks: an old line with the text of
a new one that started in the same state takes that line's colours and state without a tokenize
(a five-hunk diff of an 8,000-line file walked 13,626 lines, now 7,453). Lines are `LineRange`s, numbered from 1 with both ends included, in rising
order and not overlapping; anything else throws `ArgumentException`.

```csharp
// The lines a diff shows of each version, as its hunk headers number them.
LineRange[] oldShown = [new(40, 46)];
LineRange[] newShown = [new(40, 49), new(120, 126)];

TokenizedDiff diff = await Task.Run(() => SyntaxHighlighter.TokenizeDiff("src/Parser.cs",
    oldText, oldShown, newText, newShown, SyntaxHighlighter.DefaultMaxLines, cancel.Token));

// Line 42 of the new version; null when that version has nothing coloured.
IReadOnlyList<TextSpan>? spans = diff.New is { Length: >= 42 } lines ? lines[41] : null;
```

`Old` and `New` are null for a version with no text (a file added or deleted), nothing shown,
or a text too long to colour (more than `maxLines` lines or two million characters); both are
null when the extension has no grammar. A version's array ends at its last shown line and holds
spans only for the lines shown. Junction's diff runs on this:
`apps/Junction/JunctionApp.Highlight.cs`.

A call cancelled part-way is not wasted when you keep the two texts. Call again with the same
string instances, the same lines shown and the same clock, and the walk goes on from where it
stopped, with the spans one uncancelled call gives (`LinesWalked` counts this call's lines). A
theme change, other lines or other strings, even of the same characters, start from line 1. The
walk is kept only as long as its texts: read the file again for each call and nothing is kept.
Besides its spans, a kept walk holds 9 bytes a line of the new version. Junction keeps the texts of the files a key cancelled, up to 16 MB, so a reader who pages
through big files and comes back finds the walk part done and reads nothing again. A working-tree
diff's colours are keyed by the data generation, which every save in the repository moves; Junction
hashes the texts it reads at the new generation and, when they are the ones it coloured, takes the
colours it has (or the kept texts, whose walk then goes on) instead of walking the file again.

## The framework's own controls

Each built-in control reads its knobs from a `Theme` extension (`Theme.Button`,
`Theme.TextInput`, …) and re-applies them on **every** style pass, so a colour or border
set on the element itself does not stick — see "The theme owns the box" in
[ELEMENTS.md](ELEMENTS.md#3-textinputelement). Override the extension instead:

```csharp
app.Theme = Theme.Dark
    .With(new ButtonTheme { Secondary = new() { Border = brand } })
    .With(new DropdownTheme { BorderWidth = 1.5f });
```

### Colours the theme works out

`Theme.Light` and `Theme.Dark` meet WCAG 2.2 AA: 4.5 to 1 between text and what it stands on, 3 to 1
for what tells a control from the page. An app that sets a palette of its own (`new Theme { Primary =
…, Background = … }`) gets the same for the colours below, which are worked out from the palette
unless it sets them. A colour the app sets is drawn as it is, whatever its contrast.

| `Theme` | For | When not set |
|---|---|---|
| `ControlBorder` | the outline of a text field, dropdown, check box, radio button or secondary button; the unfilled part of a slider or progress bar; and a scrollbar's thumb, moved on until it has 3 to 1 on its track too | `Border`, moved toward `Secondary` until it has 3 to 1 on `Background`, `Surface` and `SurfaceVariant` |
| `LinkColor` | text that acts: links, ghost buttons, the active tab and its line | `Primary`, moved toward black or white until it has 4.5 to 1 there |
| `ErrorColor` | text that says what is wrong, a menu's destructive item | `Danger`, likewise |
| `FocusRing` | the ring on the row of a menu, list or palette the keyboard is on | blue, with 3 to 1 there |
| `PrimaryText`, `SecondaryText`, `DangerText` | text on those three fills | white, or black where white has less than 4.5 to 1 and black has more |

`Border` is a hairline that decorates: dividers, the edges of cards and popups. It is faint on
purpose, so use `ControlBorder` for the outline of a control of your own that nothing else marks
as one. `Primary` and `Danger` are fills: use `LinkColor` and `ErrorColor` for text.

**Fills under text** are worked out too. Selected text lies on `Primary`, see-through; a button with
no fill is washed with its label's colour under the pointer; the command palette's chosen row has a
faint `Primary`. On a palette with little contrast such a fill takes the text under 4.5 to 1, and is
then made darker (lighter on a light theme) until the text reads. A selection turns solid as well, so
that it is still seen. `Theme.Light` needs it for the palette's row, and `Theme.Dark` nowhere. A fill the
app sets, such as `TextInputTheme.SelectionColor`, stays as it is.

Menus take the palette too (`ContextMenuTheme.CreateDefault`), and so do tooltips on a dark theme;
on a light one a tooltip stays a dark bubble.

`ColorContrast` holds the arithmetic, for a control or a palette of your own: `Ratio(color,
background)`, `TextOn(background)`, and `Readable(color, ratio, backgrounds…)`, which is how the
colours above are moved. It costs a few powers a call: work a colour out once for a theme (in your
extension's `CreateDefault`), not in `ApplyTheme`, which runs in every style pass.
`ThemeContrastTests` holds the pairs that must pass. A colour added to `Theme` or to one of its
control themes fails it until the table says what the colour has to be told from, or why nothing.

### Borders

Where a colour is nullable, null means "the palette's answer", so an override of one
knob keeps the rest. A border is the most common thing to want, and every control that
draws one exposes it:

| Extension | Colour | Width | Notes |
|---|---|---|---|
| `ButtonTheme` | per variant `ButtonStyle`: `Border`, `HoverBorder` | `BorderWidth` (all variants; a `ButtonStyle` may override) | see [ButtonElement](ELEMENTS.md#18-buttonelement) |
| `TextInputTheme` | `BorderColor`, `FocusBorderColor`, `UnderlineColor` | `BorderWidth`, `UnderlineThickness` | shared by `TextArea`; a per-field `TextInputStyle` layers over it, see [TextInputElement](ELEMENTS.md#3-textinputelement) |
| `DropdownTheme` | `BorderColor` | `BorderWidth`, `FocusBorderWidth` | also the box of `DatePicker`, `TimePicker`, `NumericUpDown`, `ColorPicker`, `MultiSelect`; a per-field `DropdownStyle` layers over it, see [NumericUpDownElement](ELEMENTS.md#12-numericupdownelement) |
| `CheckboxTheme`, `RadioButtonTheme` | `BorderColor` | `BorderWidth` (null keeps the element's 2px) | |
| `ToggleSwitchTheme` | `OffBorder` | `OffBorderWidth` | the off state is outlined, the on state filled |
| `SliderTheme` | `ThumbBorderColor` | `ThumbBorderWidth` | `RangeSlider` too |
| `SegmentedTheme` | `BorderColor` (the strip), `SelectedBorderColor` (the chosen segment) | `BorderWidth`, `SelectedBorderWidth` | a per-switch `SegmentedStyle` layers over it, see [Segmented](ELEMENTS.md#34-segmented) |
| `ContextMenuTheme` | `BorderColor` | `BorderWidth` | the open list of a dropdown too; `FocusRingColor` and `FocusRingWidth` are the ring on the keyboard's row |
| `CalendarTheme` | `BorderColor` | `BorderWidth` | the open calendar of a date picker |
| `ToastTheme` | `Border` | `BorderWidth` | `Success`, `Warning` and `Error` colour the bar and the mark |
| `TooltipTheme` | `BorderColor` (null: none) | `BorderWidth` | |

`ProgressBarTheme`, `SpinnerTheme` and `SplitterTheme` draw no border. `FocusVisualTheme`
is the two-ring focus indicator, not a border, and is drawn outside the control.

**Writing a control's text style from the theme.** A control whose text takes its colour,
size or weight from the theme — `ButtonElement`, `ToastElement`, the text fields — writes it
into its own `Inherited` style in `ApplyTheme`, and its children read it from there.
`StyleResolver` calls `ApplyTheme` *before* it resolves the element's inherited style, so
those writes count in the same pass. (Until 2026-09-30 it was the other way round: a
button's label drew in its parent's colour and size until something else re-dirtied the
button, and the button tests never saw it because they called `ApplyTheme` directly and
read the button, not the label. Test what the child resolves.) `ApplyTheme` must not read
`ResolvedInherited` — it is not this pass's yet.

A control that writes a *part's* inherited style (a child it made itself) marks that part
for style, `part.MarkStyleDirty()`, as `ExpanderElement`, `ToastElement` and `TabsElement` do.
Since plan 17 round 4 the style pass goes into an element's children only where they are
marked or where what they inherit changed: a rebuild marks the elements it patched, not
what is under them, and a part nothing patched (a control's own children, the rows a list
keeps, a child component) is left as it was — Junction's History walk resolves 59 elements a
key, down from 331. A write that depends only on the theme (`KbdElement`'s label size) needs
no mark: a theme switch marks the whole tree.

**Marking layout from the theme.** `ApplyTheme` runs on every style pass that reaches the
element: each theme switch, and each rebuild that patches it. Mark layout there only when a
size the element measures with changed — compare the new value with the one it had, as
`CheckboxElement`, `NumericUpDownElement` and `CalendarElement` do — or a light/dark switch
lays out every such control and everything up to the root (the perf suite's
`theme/light-dark switch` laid out 78 elements and allocated 8.7 KB a switch for this; it
lays out none and allocates nothing since plan 17 round 3). A size written into a
*part's* box or flex style (`Box.Padding`, `MinHeight`, `Flex.Gap`) marks nothing by itself:
mark that part's layout, not only the control's, or the part keeps its old box (an
expander's header did). The same holds for the control's *own* box: `ButtonElement`,
`KbdElement`, `TextInputElement`, `TextAreaElement`, `RichTextEditorElement`, `MenuBarElement`
and the table's header, cells and grips write their padding, border and size in `ApplyTheme`,
compare each with the value it had, and mark layout when one changed — a theme switch, or a
`Style` or `Variant` set on the live control; `CheckboxElement`, `RadioButtonElement` and
`ToggleSwitchElement` write their sizes through setters that compare and mark. They no longer
get that layout from a rebuild: since plan 17 round 4 a rebuild patches them against a twin
themed the way the style pass will theme them (`PatchThemesTwin`), and one that changes nothing
lays nothing out (Junction's Commit view: elements laid out per key 17.7 → 1.1, measurements
1,274 → 85; since round 5 Meridian's URL typing beside its 24,005-line response 10 → 0 and
364 → 0, and Junction's summary typing beside its description and two checkboxes 10 → 0 and
373 → 0). A rich text editor as tall as its document also marks layout when the theme hands it
another `RichTextTheme`, whose heading sizes and spacing it measures. A third-party control's patch
still lays it out every time, so for one the rule above is about theme switches only. A
framework control that opts in has an `ApplyTheme` that touches only itself and its own
children, since the patch runs it on the twin too.

## Adding a scheme

Add a `NamedTheme` to `ThemeCatalog` and put it in `All`. Transcribe the scheme's published
ground, surface, foreground, accents and red/green/amber; pick the nearest bundled
TextMateSharp theme for `SyntaxTheme`. A code theme colours as it does in VS Code: Dark+,
Light+ and High Contrast Light include another theme file (dark_vs, light_vs), and
`SyntaxHighlighter` merges the two into one list of rules as VS Code does, where TextMateSharp
alone would let the theme's broader rules beat the included file's narrower ones (a JSON key
teal instead of light blue; see DECISIONS.md, round 11). The catalogue tests run against every entry
automatically — they will tell you if the text does not clear 4.5:1 on the ground or the
surface, if `IsDark` disagrees with the ground, or if two of the semantic colours collided.
