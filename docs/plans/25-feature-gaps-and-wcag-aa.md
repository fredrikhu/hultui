# Feature gaps and WCAG 2.2 AA

**Status (2026-12-25): built. Approved by the user, with the recommended answer to every question in §9;
3.6 is the last step.** Checked against
dc84d796, which was `origin/main` on 2026-12-22.

Two goals: fill nine feature gaps (part A), and let an app built from HultUI's default controls and
themes meet WCAG 2.2 level AA with no workarounds (part B).

## 0. Summary

- **19 of the 20 findings hold, in whole or in part. A7 is mostly solved:** content has kept its
  minimum size since 2026-08-16 (plan 13), and TODO.md still lists it as deferred. One small fault is left.
- **Checking found 16 more problems (§1.2).** The worst: a toast's action cannot be reached from
  the keyboard, a tooltip's text never reaches a screen reader, a scroll view that holds only text cannot be
  scrolled with keys, and a `Computed` that throws once never updates again.
- **Most items share six foundations (§2):** derived theme colours, one semantics block for the
  bridges, one strings table, desktop preferences, popups that fit, and an accessibility audit
  that apps can run in their own tests.
- **31 steps, one PR each except 2.8, which is two (§7).** Seven need no design and can start at once.
- **Recommended against for now:** popup windows (A3), global hotkeys (A8), macOS support (A9).
- **Nine decisions are yours (§9).** The ones that change most: macOS, the default for the
  desktop's text size, and how long a toast with an action stays.

## 1. How this was checked

### 1.1 Method

Every item was read in the code. Those marked **run** were also run in a headless session, with a
throwaway program outside the repository. Contrast was calculated for 63 colour pairs a theme, and
the checkbox outline, field outline and focus ring were also measured from rendered pixels. All of
the ratios in the task's table came out the same. No real screen reader was used.

### 1.2 Found while checking

| # | Finding | Criterion | Checked | Fixed in |
|---|---|---|---|---|
| N1 | A `ScrollView` with nothing focusable inside cannot be scrolled from the keyboard | 2.1.1 | run | 2.4 |
| N2 | A toast's action is never focusable | 2.1.1 | run | 0.4 |
| N3 | `Tooltip(...)` text is not given to screen readers. `docs/ELEMENTS.md` tells apps to explain a disabled button this way | 1.3.1 | run | 0.3 |
| N4 | Menu items, combo rows and calendar days act on press, so a press cannot be taken back | 2.5.2 | run (menu) | 0.6 |
| N5 | The keyboard's place in a menu shows only as a fill at 1.10:1 (light) or 1.41:1 (dark) | 2.4.7, 1.4.11 | calculated | 1.1 |
| N6 | `Box.OnClick` tells a reader "button" but takes no keyboard focus | 2.1.1 | run | 2.4 |
| N7 | A focusable box, selectable text and a focusable list draw no focus ring unless asked | 2.4.7 | read | 2.4 |
| N8 | Not announced: find results, a sort by the table itself, a spinner (it has no name either), the player's "Buffering" and "Cannot play" | 4.1.3 | read | 0.5 |
| N9 | The terminal keeps Tab and offers no documented way out | 2.1.2 | read | 3.5 |
| N10 | No way to say what language text is in. AT-SPI reports the number culture for every object | 3.1.1, 3.1.2 | read | 3.4 |
| N11 | Tab can land on the video bar's buttons while the bar is hidden | 2.4.7 | read | 3.5 |
| N12 | A toast's severity and a link are told by colour alone | 1.4.1 | read | 1.1, 2.3 |
| N13 | A `Computed` that throws goes silent for good. A failed build removes persistent child components from the screen until the next good one. Exceptions in a reader's actions and in Windows drops are swallowed without a log | – | run, read | 0.2, 1.4 |
| N14 | A button offered slightly less than its label's width breaks inside the word ("Ico/n") | 1.4.4, 1.4.10 | run | 0.7 |
| N15 | On the toolbar and find bar, visible "Tx", "Pic" and "Aa" do not occur in the accessible name | 2.5.3 | read | 0.5 |
| N16 | On macOS, text fields ignore ⌘C and ⌘V, and the system's ICU is never tried | – | read | A9 |

## 2. Shared causes

| Foundation | What it is | Serves |
|---|---|---|
| **F1 Derived colours** | The theme works out a readable outline, link and error colour from the app's own palette. `HultUI.Charts` already does this (`ChartColors.Readable`); the helper moves to Core | B1, B7, A4 (high contrast), N5, N12 |
| **F2 One semantics block** | Label, required, invalid, heading level, language and cell position go through the tree builder, the differ and three bridges together. One property touches about 16 files today, so doing them one at a time costs four times as much | B6, B7, B8, A5, N10 |
| **F3 One strings table** | Built first, so text added by later steps ("required", "Move left") never starts out hardcoded | A2, and every step that adds text |
| **F4 Desktop preferences** | Reduced motion, contrast and text size join light/dark in the existing `IDesktopSettingsSource` | A4, A6, B1 |
| **F5 Popups that fit** | Text at 200 % halves the window: 800 × 600 becomes 400 × 300 units. So A3 is also 1.4.4 and 1.4.10, and must land **before** the desktop's text size is followed | A3, A4, B4, B11 |
| **F6 Accessibility audit** | A call in `HultUI.Headless` that lists unnamed controls, low contrast, small targets and mouse-only controls. It is HultUI's regression net and the tool for what the criteria leave to the app | B1, B6, B10, B11 |

**F6, as built (step 1.6):** `session.Window.AuditAccessibility()`, with seven rules: name, label in name, text
contrast, control contrast, target size, keyboard and window title (`docs/HEADLESS.md`).

- **Contrast** is read from the window drawn three times: without its text, with it in solid colour, and with
  each text in a colour of its own, which says whose a pixel is. Measuring the finished frame would have read
  every thin letter as its blend with the ground.
- **The gallery** has every public element of Core, at rest, hovered, pressed, focused, disabled, chosen and open: 212
  audits in each of the 13 themes, 6 s in all in Release. It lists what it knows is wrong, by step, and
  fails on anything new and on anything listed that is gone.
- **What it found**, with the step that removes it:

  | Finding | Themes | Step |
  |---|---|---|
  | A link in text opens only by the mouse (B3) | all | 2.3, done |
  | A scroll view, and a list that takes no focus, cannot be scrolled from the keyboard (N1) | all | 2.4, done |
  | Selectable text, a focusable box and a focusable list show no focus (N7) | Light, Dark (the two it is checked in) | 2.4, done |
  | A tab's close button is 16 px and inside the tab, which is a target too (B10) | all | 2.6, done |
  | A scrollbar's thumb has 2.57 to 2.96 against the page. Its colour is fixed, not the theme's | Light and six named | 1.7, done |
  | On the chosen day of a calendar the focus is a 1.5 px ring inside the day's own fill, 1.54 (Light) and 1.86 (Dark) from it | Light, Dark | 1.7, done |
  | The link button of the rich text toolbar is the emoji 🔗, of which under a quarter reaches 3. On Windows, 2.28 in Light. Not in the gallery, whose fonts are the same on every system | Light | 1.7, done |

- **Not in the gallery:** `Box.OnClick` without focus (N6). It stays possible after 2.4, and the audit reports it.
- **1.5b removes nothing here:** every built-in control can be named today. What it changes is what an app has to write.
- **Steps 2.6 and 1.1 can rely on it:** a press is measured by asking the window, so larger pointer areas will count, and a
  colour that drops under its limit in any state fails the gallery.

**As built (step 1.7):** the three findings above that had no step.

- **Thumb:** `ControlBorder`, moved on until it has 3 to 1 on the bar's track as well. The audit asked only for the
  page, where `ControlBorder` alone passes, but it has 2.0 to 2.7 on the track, which is all round the thumb under
  the pointer. The audit cannot see a scroll view's own bars, so `ControlContrastTests` measures all six kinds.
- **Calendar:** the ring on the chosen day is 2 px inside the fill, in the day's text colour. At the fill's rim it
  would only have made the day look smaller.
- **Link button:** the word, as "Pic" and "Tbl" beside it. An emoji cannot take the theme's colour, and which font
  draws it differs by system.

## 3. Part A: feature gaps

Classes: **docs** (already possible), **sugar** (convenience over what exists), **new**, **no** (not
worth doing). Sizes are in §7.

### A1. Surviving exceptions

- **Finding: holds (run).** There is no hook anywhere. An exception in a handler or a build leaves the
  loop. Some paths do the opposite and hide it: a reader's action (`AccessibilityActionRouter.cs`,
  an empty `catch`), Windows drag and drop, and frames drawn during a live resize (logged only).
- **Class: new**, plus fixes for N13.
- **Solution, two levels:**
  1. **`Application.UnhandledException`** gets the exception, its source and the element. If the app
     sets `Handled`, the loop goes on. If not, the exception leaves `Run()` as today. The hidden
     paths report here too, but never end the app: with nobody listening they go on as today, and the
     error is written to stderr.
  2. **`ErrorBoundary`** wraps a part of the UI. If that part fails to build, mount or draw, a
     fallback takes its place with a retry, and the rest carries on. The event is raised for these too,
     already marked handled, so one place can log everything.
- **State after a handled error:**

  | Source | What is left |
  |---|---|
  | Event handler | What it wrote before throwing. The rest of the event's route is skipped |
  | Build | The previous content, child components included. The next change tries again |
  | First build or mount | The nearest boundary's fallback, or an empty box |
  | Effect, `Computed` | Still subscribed. The next change runs it again |
  | Posted work, `async void` | That item is dropped, the rest runs in order |
  | Animation step | That tween ends. The others keep their step |
  | Draw | That element is left out until it changes, so it does not fail on every frame |

  The table covers HultUI's state only. A handler that set `saving = true` and then threw leaves it true:
  whether to go on is the app's judgement, which is why it is never the default.
- **Not covered:** a `Task` nobody awaits (`TaskScheduler.UnobservedTaskException` is .NET's hook for it).
- **Rejected:** carrying on by default (hides bugs, and four test classes rely on exceptions coming out);
  a `try` around `Run()` in the app (it cannot tell what failed or what state is left);
  a `try` for every element (cost on hot paths).
- **Existing apps:** no change until they subscribe, apart from the lines on stderr.
  `StackOverflowException` and access violations still end the process.
- **As built (step 1.4a), where it differs or says more:**
  - `event Action<UnhandledExceptionReport>`, with `Exception`, `Source`, `Element` and `Handled`. The sources
    are the table's, plus `AccessibilityAction`, `DragAndDrop` and `LiveResize` for the hidden paths. The
    innermost source wins: a click handler that a reader set off is `EventHandler`, and still never ends the app.
  - With nobody listening nothing is caught at all: each place has an exception filter that is false then.
  - **The app is told when its answer can take effect.** An error inside a build or a frame is held until that
    is over. Told at once, a write to a signal the running build reads was lost, and so was a toast shown while
    a frame was drawn.
  - One element that fails to draw: the frame is drawn again from the start without it. It is tried again when
    it, or something in it, is marked, or its size changes.
  - `OnMount` that throws: an empty box that builds no more until it is put in the tree again.
  - A list's row template counts as a build: that row is empty, and a rebuild tries it again.
  - `CloseRequested` that throws keeps the window open, since it may have been about to ask about unsaved work.
  - An answer that makes the same thing fail for ever leaves `Run()` after 100 rounds.
  - **Found on the way and fixed:** opening a window from `Activated`, or from anything that runs inside a frame,
    ended the app ("Collection was modified"). Effects in an endless loop never ran again once the loop guard
    had stopped them.
  - **Not covered:** the style and layout passes, the accessibility tree and the graphics device leave `Run()`
    as before.
- **As built (step 1.4b), where it differs or says more:**
  - `ErrorBoundary.New(content, fallback)` is an element, and `Error` says why its fallback shows. The content is
    a function, so `new ReportView(id).Mount()` in §5's sketch.
  - **A failed rebuild shows the fallback too**, as the text above says and its table did not. The user chose this
    over keeping the old content, on 2026-12-22.
  - It also takes a list's row, and a tab's page or an expander's body that fails when it is opened by a click.
  - **With nobody listening** the application goes on, and the error is written to stderr.
  - **The parent's build tries the content again**, not only `retry`: it may have another report to show.
  - **The same error is told once until `retry`.** A listener that shows a toast builds the parent, and so the part that
    fails, without end.
  - A fallback that fails goes to the next boundary out, or to the application.
  - What a first build throws goes up to the boundary through the builds it breaks off. The components they had
    made are unmounted; that holds for every failed build now. They went on building off the screen.
  - **Found on the way and fixed:** `RebuildAll` (a change of language, a hot reload) could end in "Collection was
    modified" when a build failed. Step 1.4a's guard against answers without end counted rounds: a listener's signal
    write that made two components fail doubled them each round, and the application hung. It counts errors now.
  - **Not covered:** overlays, which are trees of their own, and a diagram's node template when it runs after an
    animated drill.

### A2. Localization of built-in text

- **Finding: holds (run under sv-SE).** About 290 strings: Core 140, bridges 52, Media 50, Charts 20,
  WebView 16, others under 10. About a third are sentences with numbers in them.
  - **Behaviour depends on labels in one place:** the touch edit bar finds "Cut", "Copy", "Paste" and "Select
    All" by their English text (`ITouchTextEditing.cs`). Translated, it would show only "⋯".
  - **Related:** `KeyChord.ToString()` is both what is shown and what is saved to disk, so it cannot be
    translated as it is. Most hints are typed by hand beside a separately written key test.
- **Class: new** (strings), **sugar** (hints from chords), better default (numbers).
- **Solution:**
  1. **`HultUIStrings`**, a class with a virtual member per string and a method per sentence, English by
     default. Media, WebView, Charts and Diagrams each have their own. An app overrides members and
     calls `Strings.Use(...)`, which also works at run time. It is process-wide, because the
     bridges have no application at hand.
  2. **Menu items get a command id**, and the edit bar matches on that.
  3. **`KeyChord.ToDisplayString()`** uses the strings ("Strg", "⌘"). `ToString()` keeps the saved form.
     `ContextMenuItem.Chord` replaces hand-typed hints.
  4. **`NumericUpDown.Culture`**, the current culture by default. It parses that culture's separator and
     the point. `TimePicker` takes 12 or 24 hours from the culture.
- **Rejected:** `.resx` with satellite assemblies (the trimmed and NativeAOT builds would need extra care,
  each package would carry files per language, and a plural rule is still code); a string-keyed
  dictionary (a typo or a missing key shows only at run time).
- **Existing apps:** in cultures with a decimal comma, number fields show "1,5" instead of "1.5". Time fields
  show AM/PM where the culture does. An app with `InvariantGlobalization` has no culture
  data, so it keeps the point and can still translate the text.
- **NativeAOT: no harm.** The strings are plain virtual methods, with no reflection or resource files. All
  seven apps are NativeAOT and already include culture support; only samples set
  `InvariantGlobalization`, and `docs/NATIVE-AOT.md` shows it without a reason. Measured on
  win-x64: HelloWorld is 5.10 MB with it and 5.31 MB without, and a console probe's first
  culture-aware formatting takes 8 ms once. On Linux .NET then needs `libicu`, which our RPMs already require.
  The doc will present the setting as a choice for apps in one language.
- **As built (step 1.3a), where it differs or says more:**
  - 122 strings: Core's, and the window's own few (the edit bar's "More", the credential stores' names, a Linux
    notification's "Open"). Base class `StringTable`, so an app can have a table of its own in the same
    call.
  - A control's default name ("Loading", "Resize", a dropdown's choice) is no longer written into
    `AccessibleName`. It is `Element.DefaultAccessibleName`, asked when a name is.
  - At run time the components build again and every element is told. Toasts, tabs and lists write their kept
    parts again. An open menu, dialog button, popover name or edit bar keeps its words until it opens again.
  - **Found on the way:** two texts no search for literals finds, because they were enum names shown as they
    are: a toast's severity mark ("Success") and a toolbar button's fallback name.
  - The test makes the marked language from the table's members as it runs, so a new string is in it at once.
    It also fails when a string is never asked for, except nine that need another system.
  - Left to 1.3b: the terminal's name and Android's fallback channel name. Left to 1.3c: names of keys,
    which the test leaves out until then.
- **As built (step 1.3b), where it differs or says more:**
  - Tables: `MediaStrings` (53 strings), `ChartStrings` (18), `WebViewStrings` (18), `DiagramStrings` (3). The bridges' and
    the terminal's 19 are in `HultUIStrings`.
  - **Linux needs only three words** (click, toggle, select). at-spi2-core translates the standard role names in
    the client, by number, so the finding "bridge names are English" does not hold for roles there. Windows
    names control types itself; ours is only a nameless menu bar's "Application". Android needs the states and
    seven roles TalkBack has no words for.
  - **`MediaTrack.Title` could not be translated:** Aperture saves subtitle timing by it, so another language
    would have lost the saved values. It stays, and menus show the new `DisplayTitle`.
  - The player's shortcut titles are functions now, since the map also holds the keys a user chose and
    cannot be made again.
  - The marked language of the tests moved to `tests/Shared`, and each package has a test like Core's. It found one
    string that could never show (an empty flame graph's), now removed.
  - Left to 1.3c, with the names of keys: units, speeds ("0.5×") and how numbers are written.
- **As built (step 1.3c), where it differs or says more:**
  - 31 strings for keys. On a Mac the modifiers are its signs in every language, so they are not strings.
  - **`Chord` is only shown.** `ShortcutHint` stays for a command with several keys and wins over it. The
    framework's own hints (text menus, find bar, formatting toolbar, palette) are chords now, and a test presses
    each one and compares with a click on its button.
  - **Controls ask for the current culture each time** (number, time and date field, calendar). The date field
    and the calendar kept the one they were made with, so they did not follow a change.
  - **The time field needed more than 12 or 24 hours.** 15 cultures put AM/PM first and 12 write "14.30". A
    French Canadian time is "14 h 30": its "h" is a word, and does not mean twelve hours.
  - **A number field needed more than a separator.** The minus is U+2212 in Swedish, and in Hebrew and Arabic
    it follows a direction mark that nobody sees, without which .NET does not read "-5" back.
  - Numbers in the player, flame graphs and diagrams follow the culture. Units stay the
    international symbols.
  - **Found on the way:** bar, line and histogram charts kept their axis and label text when the language changed.
    They write it again now. And RTF export wrote a Swedish minus in its codes for emoji and Chinese
    characters, which a word processor does not read.
  - `FirstDayOfWeek` follows the control's `Culture`. It followed the machine's, so a calendar pinned to
    Swedish began on Sunday on an American computer.

### A3. Popups larger than the window allows

- **Finding: holds, except that menus and dropdowns already scroll (run).** In a 240 × 140 window:

  | Popup | Result |
  |---|---|
  | `Dialog.Confirm` | Fixed at 400 wide and 360 high for a long message. Both buttons are outside the window |
  | Date picker | Fixed at 254 × 248, no scrolling |
  | Context menu | Scrolls, but its width is never cut, so shortcuts and submenu arrows are lost |
  | Popover | Adds no scrolling of its own (read) |
  | Command palette | 560 wide, and starts 90 below the top (read) |

- **Class: better default**, and removal of an option.
- **Solution:** every popup is at most the window less a margin. Menus shorten labels. Popovers, dialogs
  and calendars scroll, with a dialog's buttons kept in view. **`DialogPresentation` is removed**:
  its only other value has never worked.
- **Rejected for now: popups in their own OS windows.** SDL has them, but opening a second window costs 154–178 ms,
  and two windows take 81 MB on OpenGL or 133 MB on Vulkan (`docs/design/HDR.md`). Also,
  losing focus closes our popups, each window is another application to AT-SPI, and Android has no second
  window. Fitting inside the window is needed on Android either way. If you want them later, start with a spike that has to open a menu in under 50 ms.
- **Existing apps:** nothing changes where popups already fit. Code that names `DialogPresentation`
  stops compiling. No app in the repository does.
- **As built (step 2.5), where it differs or says more:**
  - **One cause, one place.** Overlays were laid out against the window's size, and nothing said that they may not
    be larger. All three layouts of an overlay are one now (`Window.LayOutOverlay`), and `PopupFit` holds the
    popup's own `MaxWidth` and `MaxHeight` to the window less 8, or less the safe area. The layout engine is unchanged.
  - A popup with a say in how it fits is an `IFitsWindow` (internal): the scrim of a dialog, a popover's card, a
    menu, a combo box's list, the calendar, a tooltip. One that is too tight is laid out again, up to eight passes. One
    that fits takes one pass, as before.
  - **Scrolling is a box that scrolls only when it must** (`PopupScrollElement`). It lays out as the plain box it
    replaces, so a list in it shrinks first and a dialog's buttons stay in view. A dialog with nothing to shrink scrolls
    as a whole.
  - **The confirm dialog, the alert and a web page's dialogs** share one panel. Under 240 × 180 of room it has half the
    padding, so that both buttons are on one row at 200 × 120.
  - The keys scroll a popup from whatever has the focus in it, so what a dialog says scrolls with the focus on
    its button.
  - A menu that is cut has at least three rows, a combo box's list too, over the control if need be.
  - **Also narrower than their parts, though not overlays:** the find bar lost its close button under about 490
    wide, and a toast with an action ran out of the window under about 270. Both go on two rows there.
  - **The time picker has no popup**, only a field.
  - **Not covered:** a word longer than the popup is wide is cut or has to be scrolled to sideways. At 200 × 120 a long
    toast and a long tooltip lose their last lines. A reader gets all of the text.

### A4. The user's OS preferences

- **Finding: holds.** `Window.UserScale` (0.5 to 3) already scales the whole UI, and Junction offers it as
  a setting, but nothing reads the desktop's text size. No app uses `DesktopColorScheme` either.
- **Class: new.**
- **Solution:** `Application` gains `DesktopReducedMotion`, `DesktopContrast` and `DesktopTextScale`, raised
  through the existing `DesktopSettingsChanged`.

  | | Windows | Linux | Android |
  |---|---|---|---|
  | Reduced motion | `SPI_GETCLIENTAREAANIMATION` | Portal `reduced-motion`, else GNOME's `enable-animations` | Animator duration scale 0 |
  | Contrast | `SPI_GETHIGHCONTRAST` and the system colours | Portal `contrast` | `UiModeManager` (API 34) |
  | Text size | `UISettings.TextScaleFactor` (1 to 2.25) | GNOME's `text-scaling-factor` | `fontScale` |

  - **Reduced motion** is applied in `TweenBuilder.Start()`: framework motion and the property tweens
    (`Animate.Width`, `Opacity`, …) jump to their end and still call `OnComplete`. Timers built on tweens
    (tooltip delay, toast hold, stepper repeat) are marked and unaffected. Spinners pulse slowly instead
    of moving. Charts and Diagrams use the desktop's value unless told otherwise.
  - **Text size** multiplies `UserScale`, so whole controls grow and fixed row heights stay right.
  - **Contrast:** two built-in high-contrast themes, one made from Windows' own system colours, and
    `Theme.For(...)` to choose.
- **Rejected:** scaling only fonts (control themes hold fixed pixel sizes and rows have fixed
  heights, so text would be cut); changing `Application.Theme` automatically (`docs/THEMES.md` says HultUI
  reports and the app decides).
- **Risk:** on X11, GNOME's text size may already be in the display scale. It must not count twice.
- **Existing apps:** users who asked for less motion or larger text get it in every app. Apps with
  layouts that break when narrow will show it (question 2).
- **As built (step 2.8a), where it differs or says more.** Text size is read and reported; step 2.8b applies it.
  - **Reduced motion sits in the tween, not in `TweenBuilder.Start()`.** A tween under way when the user changes the
    setting ends then too. The delay is kept, so a timer written as a delay needs no mark. Only the stepper's
    repeat, which counts time in a `Duration`, is `.Essential()`.
  - **Two tweens that start each other in `OnComplete`** would have run without end inside one frame. One started
    from the end of another jumps too, but completes when it would have.
  - **Endless tweens:** one of an element's property rests at its end value. One of a value alone goes on: it may be
    a clock.
  - **Spinners** pulse once in 2 s, drawn by the same looping tween (`BusyPulse`). The bar and the combo box's
    ring as well.
  - **Themes: three, not two.** `HighContrastLight` and `HighContrastDark` for desktops that name no colours, and
    `Theme.For` makes one from Windows' own. They and Windows' four are in `ThemeContrastTests`,
    `ControlContrastTests` and the audit's gallery, with no new exemption.
  - **Windows** passes the settings on by broadcasts, which reach only a top-level window: a hidden one listens, for
    the SDL and the WinForms host. SDL has no event for them.
  - **Linux** asks only the settings portal, which passes GNOME's keys on too. No portal, no preferences.
  - **Android** reads contrast from API 34 on; above 0 counts as more.
  - **Seen on real systems:** the reader VM (the Settings app: animation effects off and on, text size 150 %, the
    themes Aquatic, Desert and Dusk, and back to none) and the emulator (API 35: animations off and on, contrast up
    and down, font size 1.3). Each reached the running NativeAOT app (a Debug one on Android) at once. With animations off a
    0.4 s fade was drawn at none of the values between its ends, on it was at 25. Linux: faked portal answers on
    a D-Bus of its own; a GNOME desktop is left for the user to look at.
  - **Found, not part of this step, fixed in #136:** Android made the activity again when the system's colours changed,
    by a new wallpaper colour or a contrast change, and SDL then ended the app. .NET for Android's manifest generator
    leaves out the flag that prevents it (`assetsPaths`), so a build step writes it.
  - **X11** has the text size in the window's scale already, so step 2.8b must leave it alone there. Read in
    GNOME's and SDL's sources, not yet seen on a desktop.
- **As built (step 2.8b), where it differs or says more.** `Application.FollowsDesktopTextScale` is the opt-out.
  - **A factor beside `UserScale`, not in it.** Junction saves `UserScale` and reads it back. The two together stay
    between 0.5 and 3.
  - **A new window opens larger**, up to its screen. An open or placed one keeps its size.
  - **The minimum size** follows the text size and is at most the screen. Without that, an app that asks for
    900 x 600 has its edges outside a 1080p screen at 200 %. New for every app, at any text size.
  - **HultUI's own frame on Windows:** SDL added the standard caption's height to the smallest size and to every
    size set, a caption this frame does not have. Taken off, or a minimum as high as the screen was higher than it.
  - **Windows' text size also changes the height of title bars** (31 to 43 pixels at 200 %), a moment after it says
    so. Sizes are therefore set on the window itself, not through SDL, and the minimum is worked out once more.
  - **Windows' value comes from the registry**, not `UISettings`: 0.02 ms against 0.5 to 2.5, before every first
    window.
  - **Seen on real systems:** Vesper Commander in the reader VM while the Settings app went 100, 150, 200 and back to
    100 %, and started at 200 %; the window tests there, on both frames. The emulator (API 35) at font sizes 0.85 to 2.0,
    changed while the app ran and before it started. X11 and Wayland with a window that is not shown.
  - **The apps at 200 % on a 1080p screen** (960 x 520 units): Junction, Vesper, Aperture, Meridian, Reel and Tempo keep
    everything in reach on their first page. **On a phone** 1.3 fits. At 2.0 (206 x 457 units) Aperture's Connect and
    the Checklist's buttons were off the screen: their rows wrap now, and Aperture's sign-in page scrolls.
  - **Aperture's other pages at 1.5 and 2.0** came after, as work of their own: every control on every page, dialog
    and player panel is on the screen or can be scrolled to at 411 x 914, 360 x 780, 274 x 610 and 206 x 457 units,
    and a test walks them. `VideoPlayer` has a third row under 350 units for it. **A phone on its side** at 2.0 has
    457 x 206 units, a small one 390 x 180: a second test has the player and what opens over it within reach there. On
    the other pages some cards are taller than the screen, so one is seen a part at a time.

### A5. Forms

- **Finding: holds, and is wider than stated.** Read-only exists on `TextArea` and `RichTextEditor` only.
  Only `Button` and `ToggleSwitch` can be disabled: no text field, checkbox, radio, slider, dropdown or
  picker can. Five apps have built their own label-and-field helper.
- **Class: new** (state), **sugar** (`Field`).
- **Solution:**
  1. **`Enabled(false)` on any element**, covering everything inside it: no focus, no input, dimmed, and
     told to readers. `AccessibleEnabled` stays for controls an app draws itself.
  2. **`ReadOnly()`** on every text-like control, and **`MaxLength(n)`** on text fields. Both sit in the
     one method all edits pass through (`TextInputElement.Replace`). The limit counts UTF-16 units,
     as HTML does, and never splits a character. A paste is cut to fit.
  3. **`Field.New(label, control)`** draws the label, hint and error, and connects them (B6, B7).
  4. **`Form.FocusFirstError(root)`** for a failed submit.
- **Rejected:** a validation framework (rules belong to the app); input filters (`NumericUpDown`
  and `MaxLength` cover the ordinary cases).
- **Existing apps:** none. The helpers in Aperture, Meridian, Junction, Vesper and Tempo can move to `Field` later.
- **As built (step 2.1), points 1 and 2, where it differs or says more:**
  - **Where it is stopped:** in the dispatcher, focus, hover, the cursor, menus, drags and readers' actions, once for
    all elements. A click on something disabled does nothing at all. Presses and keys go on to the enabled elements above.
    The wheel, a finger and tooltips still work, and so do step 2.4's scroll keys: a disabled view with more than it shows is
    a Tab stop.
  - **A focused element that is disabled keeps the focus** and takes no keys, for a form that is disabled while it saves.
    Tab goes on from its place; it began again at the window's first control, for a disabled button too.
  - **What was under way ends** before the next input or frame: a press, a drag, a composition, and a popup anchored to
    the element.
  - **Dimmed once,** at the outermost disabled element, so nested ones do not fade twice.
  - **`ReadOnly` is on seven fields:** text, area, rich text, combo, number, date and time. A read-only text field keeps
    its caret, which is also how it shows the focus. A read-only text area has none, and has the focus ring (step 2.4).
  - **`MaxLength` is on `TextInput` and `TextArea`.** The rich text editor has none: its content is not one string.
  - **AT-SPI had no `editable` state on any field.** It has it now, beside `read-only`.
  - **Speed:** nothing measurable in 272 scenarios against `main` (median -0.2 %), with one exception: a pane renamed over
    1,000 rows with a reader on takes 3 % longer, 0.02 ms (8 turns each).
  - **Not covered:** a WebView2 page's own UIA tree, which belongs to the browser's window, does not say that a
    disabled view is disabled. The view itself does, and takes no input.
- **As built (step 2.2), points 3 and 4:** see B6 and B7. The call is `Field.FocusFirstError`.

### A6. Exit animations

- **Finding: holds.** Toasts, expanders and diagram nodes each have their own way around it.
- **Class: new.**
- **Solution: only the picture stays.** `.Exit(Motion.Fade(...))` on an element. On removal it is unmounted and
  leaves the tree at once, as today. Its parent keeps the detached subtree in a separate list and
  draws it, at its last place, until the animation ends. Because it is not in the tree, focus, hit testing,
  layout and readers cannot see it. Overlays work the same way, so a dialog gives the keyboard back
  at once and fades after. `.Enter(...)` is the matching half.
- **Rejected:** keeping the element in the tree with inert flags (there is no single such flag, a rebuild
  resets them, and a fading modal would keep the keys); having siblings wait for the space
  (surprising, and an app can animate the height itself).
- **Existing apps:** none until they use it. The framework's dialogs, popovers and menus get a short exit, which
  reduced motion turns off.
- **As built (step 3.1), where it differs or says more** ([design note](../design/ENTER-EXIT.md)):
  - **Only the element that itself joins or leaves plays**, not what is inside it. Rows of a list and the other
    children a control makes itself play none.
  - **A key that comes back** ends its old picture, and its enter goes on from there.
  - **Tooltips have no exit**, and a menu that opens ends the fade of the last one, so a menu bar never shows two.
  - **A closed popup's components build nothing until it has faded.** Closing an overlay unmounts nothing, and a choice
    in a popover would have changed the popover as it went.
  - **`IsHosted` is false for a closed overlay's content while it fades.** A film in it began to listen again with each
    paint, and would have kept the display awake for good.
  - **Toasts, expanders and diagram nodes** keep their own ways: each animates more than a fade.
  - **Speed:** nothing measurable in 35 scenarios against `main` (median +0.1 %, 8 turns each), the same allocations and
    the same size of an element. Opening a popover takes 0.01 ms longer. The perf suite's popup scenarios now wait for
    the last popup to fade, or they would time its picture too: 2 ms a frame for a dialog on the CPU surface.

### A7. Content crushed below its own size

- **Finding: wrong for the main case, already solved.** The minimum-size floor shipped on 2026-08-16. A
  card, button, field and checkbox in a 10 px column all keep their height (**run**), and the skipped
  test named in TODO.md is no longer skipped.
- **Left (run):** the floor is used only when a line overflows. A button offered 60 px when it needs 61.2
  is measured with its label broken inside the word, comes out at 53 × 55 and then "fits".
- **Class: docs**, plus one fix: a button's label is never measured narrower than its widest word.
- **Rejected:** the same rule for all text. Plan 13 chose to break a long word in running text rather than
  overflow, which suits URLs and messages.
- **Existing apps:** the layout audit (`HULTUI_LAYOUT_AUDIT`) lists every box that moves, across all
  suites, before merge.

### A8. Desktop integration

- **Finding: holds.** One more gap underneath: a window cannot be hidden, and `Run()` ends with the last
  window, so an app could not live in the tray even with an icon.
- **Class: new** (tray, progress), **no** (hotkeys).
- **Solution:**
  1. **`Window.Hide()` / `Show()`** and **`Application.ExitMode`** (last window closed, or only on `Quit`).
  2. **`TrayIcon`** over SDL's tray, which the SDL we ship contains. It has `IsSupported`, as
     `Notifications` does. The menu reuses `ContextMenuItem`.
  3. **`Window.Progress`** over SDL's taskbar progress.
- **Platforms:** Windows has all three. On Linux the tray depends on the desktop (GNOME shows none without
  an extension) and progress on the taskbar. Android has neither, and `IsSupported` is false. SDL's
  documentation does not list platforms, so step 3.3 starts by trying each one.
- **Global hotkeys: a documented no.** SDL has none. Windows, X11 and the Wayland portal each need their own
  code, the portal asks the user itself, and no app here needs one. The docs will show the
  `RegisterHotKey` route for Windows-only apps.
- **As built (step 3.3), where it differs or says more.** `docs/design/DESKTOP-INTEGRATION.md` has the whole of it.
  - **`Application.Quit()` is new too**, from any thread. Before it, an app had to close each of its
    windows.
  - **A hidden window counts as open** under both exit modes. It draws nothing, and while every window is hidden
    animations wait as in the background. Menus close, dialogs wait, owned windows go and come with it.
  - **`Raise` shows a hidden window**, so a second start (`SingleInstance`) and a click on a notification bring it back in
    apps written before there was a `Hide`.
  - **The tray menu is a function**, asked each time the menu opens. What its items and `Activated` run is posted work, and
    what they throw goes to `Application.UnhandledException`.
  - **Linux:** HultUI watches for a panel itself (`LinuxTrayPanel`). SDL looks once, and where it finds none it
    closes the D-Bus connection it shares with the rest of SDL. `IsSupported` can therefore change while the app runs.
  - **A tooltip is required.** It is the icon's name to a screen reader, and SDL's Linux tray ends the process without one.
  - **`HultUI.WinForms`** has none of the three: hiding does nothing, and a form has `NotifyIcon`.

### A9. macOS

- **Finding: holds, and the state is worse than described.** CI compiles the framework on macOS but opens no
  window. The commits that mention macOS call it untested. Also missing: ICU (the loader never tries
  `libicucore`, so line breaking and bidirectional text degrade), ⌘ in text fields, a credential
  store, opening links, a web view, and packaging or signing.
- **Class: no, for now.**
- **Recommendation: change the claim.** README.md, GETTING-STARTED.md, THEMES.md and PACKAGING.md will say that
  macOS compiles but is untested and unsupported. Plan 20 already deferred it because there is no Mac to test on.
- **What support would take, in order:** a Mac; ICU, ⌘, `open` and the keychain (S–M); a windowed CI
  smoke test (S); a Metal surface, since macOS OpenGL is deprecated (L); an NSAccessibility bridge, larger
  than the Windows one's first version (L); menu bar, notifications and tray (M); bundling and
  notarization with a paid Apple account (M). Without the bridge, no app can meet WCAG there.

## 4. Part B: WCAG gaps

### B1. Contrast

- **Finding: holds; every ratio in the task is right.** Of 63 pairs, 19 fail in Light and 29 in Dark.
  Failures the task's table does not list:

  | Element | Light | Dark | Needs |
  |---|---|---|---|
  | Field, dropdown, picker and secondary button outline | 1.23 | 1.72 | 3 |
  | Tab, table header or badge text on a hovered row | 4.34 | 4.04 | 4.5 |
  | Link, ghost button and toast action on a raised surface | passes | 3.27 | 4.5 |
  | Error text on a raised surface | passes | 3.89 | 4.5 |
  | Danger menu item under the pointer | 4.41 | 2.14 | 4.5 |
  | Selected calendar day, active time segment | passes | 4.47 | 4.5 |
  | Slider or progress fill against its track | passes | 2.32 | 3 |
  | Slider or progress track against the ground | 1.23 | 1.72 | 3 |
  | Toast success and warning bar | 2.18, 2.05 | passes | 3 |
  | Menu highlight, the only sign of the keyboard's place (N5) | 1.10 | 1.41 | 3 |

- **`HultUI.Themes`: all 11 schemes fail**, with 18 to 39 of the 63 pairs, mapped as Junction maps them. White
  on the accent, the default primary button, is under 4.5 in every scheme and 1.70 in Gruvbox Dark.
  The package has no conversion to `Theme`, so every app writes its own.
- **Also:** `ContextMenuTheme` and `TooltipTheme` ignore the app's palette. A custom dark theme gets white menus.
- **Class: better default.**
- **Solution:**
  1. **New theme colours**, derived when not set: `ControlBorder` (3:1), `LinkColor` and `ErrorColor` (4.5:1
     as text). `PrimaryText` and `DangerText` default to whichever of black and white reads better.
     `Border` stays the decorative hairline.
  2. **New values for Light and Dark**, for example a control outline of `#7C8BA1` in Light and
     `#7A8CA5` in Dark, both over 3:1 on background, surface and hovered surface, and an opaque focus
     ring. Dark's primary moves from `#6366F1` to `#5E60EA`, so white reads at 4.84.
  3. **Menus, lists and the palette** draw a ring on the row the keyboard is on.
  4. **`NamedTheme.ToTheme()`** gives a passing theme for every scheme. The published seed colours stay as they are.
  5. Menus and tooltips take the app's palette. Toasts get an icon for their severity.
- **Test:** every theme against a table of pairs. A colour property missing from the table fails the test, so
  a new colour cannot slip past. The audit (F6) checks rendered pixels in every state.
- **Rejected:** darkening `Border` itself (every divider and card edge would turn heavy); correcting
  colours an app set itself (its explicit choice wins, and the audit reports it).
- **Existing apps:** the outlines of dropdowns, number fields and other controls that took `Border` get
  darker. Colours an app has set stay.
- **As built (step 1.1), where it differs or says more:**
  - The outlines are worked out from the palette in Light and Dark too: `#7E8A9E` and `#818FA3`.
    Dark's danger is `#DC2626`, so white reads on it, and its text form is `ErrorColor`.
  - A slider's or progress bar's fill against its track stays under 3:1. A track with 3:1 to both the
    page and the fill would be almost white on Dark and almost black on Light, louder than the fill.
    A progress bar's track is half as thick as its fill instead, and a slider's thumb shows its value.
  - A tooltip on a light theme stays a dark bubble; on a dark one it takes the palette.
  - An app's own menu theme that names no ring gets the theme's `FocusRing`, moved only where it would not
    show on that menu.
- **As built (step 1.2):**
  - `ToTheme()` keeps every scheme's published ground, surface, text, accent fill and red. The quieter text
    moves in nine of the 11, and the focus ring in three (Gruvbox Light and both Solarized).
  - **Found on the way:** a selection, a pressed button's wash and the command palette's chosen row had a fixed
    strength, so in Everforest selected text had 3.22 and in Solarized Dark 3.23. Step 1.1's table took the
    palette's row for granted: its detail text had 4.20 in Light. `Theme` now works these fills out, for an
    app's own palette too, and the table has them.
  - Junction and Vesper keep their own mapping. Their hover fill, `Neutral800`, cannot be told from the page
    in the two light schemes (1.00 and 1.02): for the audits.

### B2. Keyboard access

- **Finding: holds (run).** More mouse-only functions: the table's show/hide-columns menu, the terminal's links and
  text selection, moving a tab to another strip, highlighting one edge in a diagram, and N1, N2 and N6.
- **Class: better default**, and **sugar** (`Pressable`).
- **Solution:**
  - **Links:** B3. **Tooltips:** B4. **Toasts:** B9.
  - **Table columns:** the header's menu becomes a normal context menu (Menu key, Shift+F10, long
    press) with "Wider", "Narrower", "Fit to content" and the show/hide list. Ctrl+Left and Ctrl+Right
    resize the focused header.
  - **A scroll view that overflows and holds nothing focusable** becomes a Tab stop with arrow, page, Home
    and End keys, as in browsers.
  - **`Pressable(action)`** moves from Aperture to Core: a box that is a button for the mouse, the
    keyboard and readers. An analyzer warns about `Box.OnClick` without it.
  - **Any focusable element** draws the focus ring unless it says otherwise.
  - **Tabs** can move to another strip from the tab's menu (B5). **The terminal** gets a selection mode
    for the keyboard, and its links in the context menu. **In a diagram**, a node selected with the
    keys already highlights its edges; stepping through them one at a time is added.
- **Rejected:** making every `Box.OnClick` focusable. The apps have 225 `.OnClick(` lines. Where a list
  has the focus, each of its rows would become a Tab stop of its own.
- **Existing apps:** some new Tab stops and focus rings, and analyzer warnings to work through.

**As built (step 3.5b): the player's hidden bar, and one diagram edge at a time.**

- **Both findings held (run).** N11: Tab landed on a button of a bar at opacity 0, and the timer hid a bar with the
  keyboard's focus. Only a D-pad was looked after. In a diagram, one edge could only be lit by the pointer.
- **The player.** The focus shows the bar, and a key's or a reader's focus in it holds it. Escape in it goes back to
  the picture. After a click the bar goes as before, and the focus with it. Only `VideoPlayer` changed.
- **The diagram.** Shift and an arrow go through the focused node's edges, Enter follows one, Escape goes back. The
  edge is a link in the node for a reader and has the focus ring along its line. There is one such element at
  a time, and none until a key asks for it.
- **Public API:** `DiagramSurfaceElement.EdgeDescription`, and in `DiagramStrings` `EdgeTo`, `EdgeFrom`, `EdgePlace` and
  `NoEdges`. Lattice uses the first to say the kinds of reference, which its lines show only as dashes.
- **Speed.** A step costs what moving between two nodes costs, the repaint, in a diagram of 300 nodes and 3,900
  edges, with a reader's tree on as well. A diagram at rest costs nothing more.
- **Heard** in NVDA and Narrator, in Lattice: plan 24, 7.6.

**As built (step 2.4): `Pressable`, `HULTUI004`, the ring by default, scroll views as Tab stops.** The table's menu,
tabs, terminal and diagram parts are steps 2.7 and 3.x, links 2.3.

- **The findings held.** N1: a scroll view of text could not be scrolled with keys. N6: a box with `OnClick` is
  called a button and takes no key. N7: a box, a list and a selectable text took the focus with nothing to show it.
- **Scroll views.** Tab works out whether a view is a stop as it walks the tree, so it costs no frame and no walk of its
  own. A view that has the focus keeps it when a button turns up in it. The view's keys come before the app's handlers,
  as an app's list would otherwise move when the user scrolls the text beside it. Not in the plan: a scroll key that
  nothing used scrolls the view around the focus, or a page with one link at its top could not be read on. A list
  with a cursor that the app's keys move is left out. A dialog and a popover open on their first control, not on a text above it
  (found by step 2.5: they opened with the focus nowhere).
- **The ring** was drawn above everything. With a ring on whole lists it ran across an open menu, so it is now drawn
  over the layer that has the focus. It goes round the part that shows, and inside at the window's edge.
  A read-only `TextArea` or `RichTextEditor` has it as well (found by step 2.1): with no caret, only its border changed.
- **`HULTUI004`** warned 149 times at first, among them for rows of lists. It now knows what `RenderWith` returns, also through
  other methods, and the roles of items and tabs. The apps get 113: Junction 46, Vesper Commander 45, Meridian 19, Tempo 2,
  Reel 1, Aperture and Lattice 0. Those are buttons that no key reaches; the apps are not brought to AA in this plan
  (decision 9). The framework and the samples have none. No warning is an error in the repository.
- **Aperture** uses Core's `Pressable`; its own helper is gone. Junction's, Meridian's and Vesper's lists and panes that
  show their cursor turn the ring off.
- **Not done:** the audit does not check that something can be seen of a focus an element shows itself.

**As built (step 3.5a): the terminal by keyboard.** The keys and what each does are in `docs/design/TERMINAL.md`, "Input".

- **The findings held** (run): Tab and every other key went to the program, no key opened a menu, and a link or a
  selection needed the mouse. A right click opened no menu either, not even one the app had set.
- **No app has a terminal in it.** Junction and Vesper Commander start the desktop's own. Only the sample changes.
- **The way out** is Ctrl+Shift+L, announced to readers as the focus comes and shown in the menu. It can be changed.
  A program cannot tell it from Ctrl+L in the usual encoding, so nothing is taken from one.
- **The selection mode** is Ctrl+Shift+M, as in Windows Terminal, with its keys. Tab goes to the links by step 2.3's
  `KeyboardStops`. An app that has either chord above the terminal keeps it.
- **Text stays put.** The plan asked this for the mode. The pointer's selection had the same fault, a resize
  left it on other text, and takes the same way now.
- **The menu keys** are the program's only when it has the whole screen or asked for every key. Menu opens the menu everywhere:
  the terminal never sent it to a program.
- **Blinking** has a switch in the menu and one for the app, and reduced motion turns it off.
- **Both readers were heard** (plan 24, 7.9). Narrator kept the first Tab after new output for itself, with or without this step;
  the terminal's text said it was read-only, and no longer does.
- **There is no read-only terminal** to look after. One whose program has ended can still be read and copied from.
- **Done after the step:** a wide character that has no room at a row's end left a cell that the engine stored as a space, so
  copying had a space too many and a resize dropped a space the program had written. Engine patch 0007 marks the cell
  (`docs/design/TERMINAL.md`, problem 43).

### B3. Links for screen readers

- **Finding: holds (run).** A label with a link is one plain "Label" node. All three bridges already know
  the link role; Core never makes one.
- **Class: new** (behaviour), no new API.
- **Solution:** each `TextLink` becomes a child node with its text, its boxes and an activate action, through the
  existing `IAccessibleContentSource`. Tab moves from link to link inside the label, Enter opens, and a
  ring goes round the link. The pointer turns to a hand over it. A link with no style of its own
  is underlined. The rich text editor and the terminal use the same path.
- **Rejected:** AT-SPI's Hypertext interface and Android's clickable spans first. Child nodes work on all three
  platforms. Add the others only if the reader pass shows a need.
- **Limit:** rows of a plain `VirtualList` publish one node each, so links in them are reached when the row has
  the focus or `RowsAreComposite` is set.
- **Existing apps:** labels with links become Tab stops.
- **As built (step 2.3), where it differs or says more:**
  - **One class serves the three**, `LinkNodes`, for a label, the rich text editor and the terminal. The element
    keeps the focus and steps inside itself; the link the keyboard is on is told as a menu's highlighted entry is.
    A text without links pays for one empty field.
  - **A link that wraps** is one node with a box a line, so a reader's point beside its lines is the text's.
  - **The read-only editor is a stop itself first**, then its links: the arrow keys scroll it, and Tab would
    else jump to a link far down.
  - **An editable editor's links** are nodes a reader opens, not Tab stops. Tab and Enter are the text's there.
    The context menu opens a link by keyboard. The hand shows with Ctrl held.
  - **The terminal** has the nodes only. Its way for the keyboard is 3.5's, which sets `KeyboardStops` and
    gives a key that starts it.
  - **A look of its own** is a colour or a decoration from any span over the link. A bold word in it is none, so
    such a link is underlined too.
  - **Rows of a list:** Junction's log would have got a Tab stop for each visible ticket. Its rows' links are
    for the pointer now, and the keyboard has them in the commit's own view.
  - **The audit** no longer asks 24 px of a link in a text (WCAG's own exception), and reports one that Tab does
    not reach.

### B4. Tooltips

- **Finding: holds (run).** Escape does nothing, and moving onto the tip closes it. It does stay open as long as
  the pointer stays, so "persistent" is met. Its text never reaches a reader (N3).
- **Class: better default.**
- **Solution:** Escape hides it, before a dialog or menu sees the key. The pointer can move onto it and across
  the gap. It opens on keyboard focus after the same delay. Its text is the control's accessible
  description, or its name when it has none. A chart's tooltip closes on Escape too.
- **Settled in 3.6 (left by 0.3):** the pointer can move onto a chart's tooltip, which lies over the next bar.
  It holds the pointer that comes onto it, and it opens out of the way of one that goes from point to point: beside
  the pointer over rows (bars, a flame graph), above or below the point elsewhere.
- **Rejected:** a separate reader node for the tip (it would be read twice, as ACCESSIBILITY-PLAN.md notes).
- **Existing apps:** 168 tooltips in the apps start being read. Where one repeats the name, it is left out.
  A tooltip also shows where the keyboard or a TV remote rests, such as an Aperture poster's title.
- **Found by it:** nothing in a `VirtualList` row knew its window, so a dropdown there never opened and a
  tooltip never showed. Fixed in 0.3.

### B5. Dragging

- **Finding: holds.** Also a toast's swipe and a diagram's pan. Sliders and scrollbars already take a click on
  the track.
- **Class: better default.**
- **Solution:**
  - **Splitter and column edge: click to pick up, click to place.** A click without a drag makes the edge
    follow the pointer until the next click. Escape puts it back.
  - **Columns** also have the header menu from B2.
  - **Tabs:** "Move left", "Move right" and "Move to …" (another strip) in the tab's context menu
    wherever the tab can be dragged.
  - **Toasts:** a close button (B9). **Diagrams:** on-screen zoom and pan buttons, which an app with its
    own can turn off.
  - **App-made `Draggable()`** stays the app's duty. DRAG-AND-DROP.md will show the menu pattern.
- **Rejected:** arrow buttons beside each splitter (permanent clutter for a rare need).
- **Existing apps:** a stray click on a splitter now picks it up. The next click or Escape ends it.
  Lattice gets the diagram buttons unless it turns them off.
- **As built (step 2.7), where it differs or says more:**
  - **A press is a click when it moved less than 5 px**, however long it was held. A time limit would shut out the
    slow hands this is for. The price: a deliberate drag of under 5 px now takes one more click.
  - **The edge goes back**, rather than staying, on Escape, on Android's Back, when the window loses the foreground
    and when the edge leaves the window. The click that would place it can no longer come, or would mean
    something else. The app's `onCommitted` and `StateChanged` do not run.
  - **The placing click belongs to the edge alone.** The window keeps the pointer for the edge past the
    release, as a capture does during a press, so nothing under the click hears it. By touch there
    are no moves between two taps: the second says where.
  - **Shown and told:** a 2 px line along the edge in the focus ring's colour, and "Picked up. Click to place
    it, Escape to put it back", "Placed" and "Put back".
  - **A key on a picked-up edge** places it where it is and goes on from there.
  - **Headers that cannot sort are Tab stops now**, when they can be resized or have a menu. Without that their
    menu had no key. `HeadersTakeFocus = false` still takes all of them out, and the menu then names no keys.
  - **"Fit to content" measures the rows on screen**, not all of them: a table may have a million. A cell whose
    width depends on the column's does not count.
  - **Hiding a column from its own header** hands the keyboard to the header now in its place. Header cells
    have keys, so the focus also stays with its column when another is shown beside it.
  - **"Move to …" is one item per strip**, with the strip's `AccessibleName`, else its open tab's label. Only
    strips on screen that a drag could reach are listed. The tab goes last there, and the keyboard with it.
  - **Diagrams: seven buttons in a row, one Tab stop** with the arrow keys between them; seven stops would stand
    in the way of everybody who tabs past. A pan is a quarter of the view, against 60 px for the keys.
  - **Lattice had only a "Fit" button** of its own, so it has the diagram's. Its own stays in its toolbar.

### B6. Labels

- **Finding: holds (run).** A field under the text "Email address" has no name, and clicking the text does nothing.
  341 lines in the apps and samples set `AccessibleName` by hand.
- **Class: sugar** over a new relation.
- **Solution:** `Field.New("Email address", input)`, or `Text.New(...).LabelFor(ref)` for a layout of your
  own. The field's name **is** the label's text, read when asked, so they cannot drift. A click on the
  label focuses the field. UIA `LabeledBy` and AT-SPI `labelled-by` are set. `GetByLabel` in tests uses the
  link first, and the nearest-label rule (DECISIONS.md) after.
- **Rejected:** guessing the label from its position (wrong guesses are silent, and today's test locator
  shows it: a test passes where a reader hears nothing).
- **Existing apps:** none until used. The audit lists unnamed fields.
- **As built (step 1.5b):**
  - **`Text.New(...).LabelFor(ref)`** is there, with the name and the relation. Its click, `Field.New` and
    `GetByLabel`'s use of the link are step 2.2's.
  - **The ref carries the link**, in both directions: the text knows its ref, and the ref its label. An element
    built without a ref, as most are, is asked nothing, and no element or node is larger. The semantics object, which only
    an element with a description, a level or one of these has, is 56 bytes (was 32). Label and field may
    be built in either order and by different components.
  - **The order of names:** the field's `AccessibleName`, the label, then what the framework works out (a
    placeholder, a check box's own text). A dropdown with a label says its choice as its value.
  - **One label per field**, the last text built for it. A label that is not in the window labels nothing. One
    hidden from readers still gives its words.
  - **Android gets the words and no `setLabeledBy`:** TalkBack would say them twice ("Age, …, for Age").
- **As built (step 2.2):**
  - **`Field` is an element** (`FieldElement`), themed by `Theme.Field`. It also takes a control with something beside it
    (a ref says which), several controls (a group with the label as its name), and one that says its own label (a check box).
  - **A press on any label focuses its field**, `Field`'s or `LabelFor`'s, and a click clicks a check box, a radio button or
    a switch. It does not leave the field first, so nothing is checked in between.
  - **The link stays the same over rebuilds.** A new one per build would tell readers of a changed label each time.
  - **`GetByLabel` follows the link** before it goes by where a text stands.

### B7. Errors and required fields

- **Finding: holds for invalid and required.** A message can be attached today as an accessible description, as
  Meridian does.
- **Class: new.**
- **Solution:** one property each, `Error(text)` and `Required()`, drives both the look and what readers are
  told, so they cannot disagree. The look is an `ErrorColor` outline, an icon and the text. A new error on
  a field that has been left is announced.

  | | UIA | AT-SPI | Android |
  |---|---|---|---|
  | Invalid | `IsDataValidForForm` | `invalid-entry` | `setContentInvalid`, `setError` |
  | Required | `IsRequiredForForm` | `required` | `setFieldRequired` (API 36), else in the state description |
  | Message | `DescribedBy`, `HelpText` | `error-message` relation | `setError` |

- **Rejected:** a red border alone, set by the app (1.4.1, and this is how the two drift apart).
- **Existing apps:** none.
- **As built (step 1.5b), what readers are told; the look, and `Error(text)` and `Required()` that drive both,
  are step 2.2's:**
  - **`AccessibleRequired` and `AccessibleError(text)`**, on every element. One property says that a field is
    invalid and why, so it cannot be invalid without a reason. An empty text is no error.
  - **The message goes out as UIA's HelpText, and not behind `DescribedBy`**, where it differs from the table.
    NVDA reads the first and not the second in WinUI's own fields; Narrator reads both ([24](24-reader-vm.md),
    7.4). HelpText needs no element with the message in it.
  - **The message is in AT-SPI's description**, with no `error-message` relation: that one has to point at an
    object, and an app may show its message anywhere or in a summary. 2.2's `Field` has one and can add it.
  - **The message comes before the description**, where a platform has one text for both.
  - **Required on Android** is `setFieldRequired` from API 36 and "Required" in the state description from
    API 30. Android 10 has neither, and nothing is said there.
  - **A new error while the user types** is said by NVDA, for WinUI's fields and HultUI's (it reads out a changed
    HelpText of the focused field), and by TalkBack ("x. Invalid input Enter only digits."). Narrator says it when
    the focus comes back. HultUI announces nothing more.
  - **Not covered:** a field in a web page on Linux, where the bridge does not carry the two states.
- **As built (step 2.2):**
  - **`Error`, `Required` and `Hint` are calls on the field**, not on every element: a control alone has no place for a
    message. For a layout of one's own there are `AccessibleError` and `AccessibleRequired`.
  - **The outline is outside the control's border**, which goes on showing the focus. Text fields, dropdowns, number, date
    and time fields have one; a check box, a slider and a group have the sign and the message.
  - **A new error is announced** when the control had the focus before and has not now. On the focused one NVDA says the
    changed text itself, and would say it twice.
  - **NVDA did say it twice for a field checked as it is left** (heard in the reader VM): the error came in the frame that
    moves the focus, before the focus event, so NVDA took it for the focused field's. The Windows bridge no longer tells
    the words of what the focus is leaving. Orca was not heard; its bridge still tells them.
  - **`FocusFirstError` is on `Field`, not on a new `Form`** (A5, point 4): an app that uses HultUI.WinForms has
    `System.Windows.Forms.Form` in scope too. It scrolls to the field and shows the focus ring.
  - **No `error-message` relation in AT-SPI:** the description has the message already.

### B8. Headings and tables

- **Finding: holds, and nothing in Core ever sets the heading role.** Android does get heading (without level)
  and list information. A table row is one item, "a.txt, Size 100".
- **Class: sugar** (headings), **new** (tables).
- **Solution, headings:** `Text.New(...).Heading(2)`. It goes out as UIA `HeadingLevel`, AT-SPI's `level`
  attribute and Android's heading flag. Dialog titles and headings in rich text set it themselves.
- **Solution, tables:** `TableView` publishes table, row and cell. UIA gets the Grid, Table, GridItem and TableItem
  patterns; AT-SPI gets Table and TableCell; Android gets real row and column counts. Cells are made
  only for rows on screen or when asked for, as list items over 2,000 are now.
- **Order:** first hear what Narrator and NVDA do with a native WinUI table and headings in the reader VM, and
  match that. NVDA's heading keys may work only in documents.
- **Rejected:** a node for every cell (a million-row table must stay as fast as it is).
- **Existing apps:** apps that use `TableView` are read by cell. The accessible row label stays.
- **As built (step 1.5a), where it differs or says more:**
  - **The block** is `AccessibleSemantics`, an object that never changes once made. It took the place of the
    element's description field, so an element is no larger. One that sets a description or a level has one
    such object (32 bytes). A node holds the element's own object, so a build copies nothing. 1.5b, 3.2 and
    3.4 add their fields there, to its `Same`, and to the differ and the bridges.
  - **`Heading(level)` is on every element**, 1 to 9 (UI Automation's range), not on texts only: a heading is
    often an icon and a text in a row. Such a box is named by its texts.
  - **A heading without a level is level 2**, ARIA's default. Aperture's 13 headings, which have the role
    alone, are that now.
  - **A dialog's title is level 2**, as in the W3C's own example of a modal dialog. WinUI gives nothing to
    match: the title of its `ContentDialog` is no heading.
  - **Rich text goes further than WinUI.** Its `RichEditBox` tells no headings, and both readers read
    "Decisions" as plain text. HultUI tells them as Word does (`StyleId`) and as LibreOffice does
    (`paragraph-style`), the attributes NVDA's and Orca's sources read.
  - **A reader can now place the caret on Windows** (UI Automation's `Select`, in the three text fields).
    Narrator's heading key goes to a heading in the editor by placing the caret there. While that was refused,
    the key was silent at the editor and the page's headings after it could not be reached.
  - **NVDA has no heading keys in a native window**, WinUI's included, and says no level there. Narrator has
    both. What was heard is in [24](24-reader-vm.md), 7.3.
  - **Not covered:** headings in the editor on Android, where the whole editor is one node. Lists and quotes in
    the editor say "Normal", as any other paragraph.
- **As built (step 3.2), where it differs or says more:**
  - **No WinUI table was heard, as Windows has none.** The one in the Community Toolkit is a package. WPF's `ListView` with
    columns and its `DataGrid` were heard, and the tree of Explorer's file list read. The words are in
    [24](24-reader-vm.md), 7.7.
  - **HultUI follows WPF's `ListView`:** the keyboard, the focus and the selection move by row, and the reader's own
    cursor by cell.
  - **A cell is never a node,** also not in a row on screen. A bridge makes it from the row's item and the column when
    it is asked for. The one exception is the row that holds the focus, whose elements have nodes already.
  - **The columns are one object** on the list's semantics block, the same until others are shown or hidden. A resize is
    no change to a reader.
  - **Three public roles,** `Table`, `Row` and `Cell`. The rest is internal: on an element that is not a `TableView`'s list they
    are the name alone.
  - **`RowsAreComposite`, or a role set by the app, gives a plain list,** with no cells.
  - **NVDA has no table keys here,** as in any native table that is not WPF's. Its object keys read the cells.
  - **Speed is that of `main`:** all 276 scenarios of the perf suite, and four new ones for tables with a reader on (a sort of
    1,500 rows and the wheel over a million, on both bridges).
  - **`MenuBar` changed too:** Alt let go after Ctrl+Shift+Alt opened it, which took Narrator out of the table.
  - **Not covered:** a table built by hand from boxes, cells as stops of their own in TalkBack, and
    Orca, whose table was read with pyatspi.

### B9. Timing

- **Finding: holds (run).** With the pointer on it and the focus set in code, the toast went after 4.7 s. A new
  toast also replaces one whose action was not answered.
- **Class: better default.**
- **Solution:** a toast **with** an action stays until it is answered, closed or replaced by another with an
  action. Its action and close are real buttons in the Tab order. A toast **without** one keeps its time,
  and hover or focus pauses it. Plain toasts no longer push out an unanswered one.
- **Rejected:** only pausing on hover and focus (a reader's user may not get there within 4.5 s); a longer
  time (2.2.1 asks for ten times the default or a way to extend).
- **Existing apps:** Junction's action toasts stay up. Aperture gives its own 6 seconds, so its still go,
  for its audit to list. An app can give `seconds:` when the action is also available elsewhere (question 3).

### B10. Target size

- **Finding: holds (run).** Under 24 px by default: checkbox and radio (18, or 21 high with a label), switch
  (20 high), slider (20), stepper buttons (22 × 14), tab close (16), combo arrow, time segments,
  scrollbars (12), splitter (6), column edge (7), flame graph rows (20). Buttons, menus, tabs, calendar
  days and headers pass.
- **Class: better default.**
- **Solution: a larger pointer area without a larger drawing.** Small controls take presses up to 24 × 24
  round their centre, giving way to a neighbour's own box. Nothing moves in any layout. Stepper buttons
  become 24 wide but stay 14 high: typing in the field, which is 29 high, is the equivalent the criterion
  allows. Splitters and column edges get a 24 px press area where nothing else is, and
  columns have the header menu as an equal route.
- **Left to the app:** checkboxes stacked closer than 24 px centre to centre. The docs say so, and the audit reports it.
- **Rejected:** making the controls themselves 24 px (every dense row in every app would grow).
- **Existing apps:** presses just outside a small control now hit it.
- **As built (step 2.6), where it differs or says more:**
  - **An element asks for it:** `Element.ExtendsHitArea`, off by default and public, so an app's own small targets can
    have it. The controls above set it. `HitTester.PointerTarget` is the hit test for presses, hover, the
    cursor and tooltips. The wheel, drops and DevTools still go by what is drawn.
  - **It looks twice.** First what is drawn under the point. Where nothing there takes the pointer, the
    nearest element that asks and has the point in its 24 × 24. It must show at the place nearest to the point, so a clip,
    a scroll view's edge, a popup or a cover ends it.
  - **"Takes the pointer"** is a handler for a pointer event, a menu, a tooltip, a drag, a layer of its own
    (absolute, or a `ZIndex`) or a scroll view's bar. Focus alone does not count, so a scroll view that the
    keyboard can reach still gives way to the splitter beside it.
  - **Readers' hit tests keep the drawn boxes** (UI Automation, TalkBack). A reader draws its frame round the
    element it is told of, and acts on the element, not on the point.
  - **A scroll view's own bars** are no elements. The thumb is grabbed up to 24 px in, over content that takes no
    press. The track is not: a press on blank ground beside it would throw the page to another place. Text
    areas keep 12.
  - **A column's edge** grows over its own header only: 15 px in all. The next header is a target itself.
    The header menu (step 2.7) is the equal route.
  - **A time field** of `HH:mm:ss` is 71.7 px wide on Windows, so three parts of 24 do not fit without a wider field.
    The middle one had 23.6. With an AM/PM after the seconds, minutes and seconds had 22.2 each. Step 3.6 gives the
    colons what is missing, which makes the field wider by under 1 px in the first case and by 5 in the second.
  - **Flame graph rows stay 20.** A narrow frame, and the outer rows, are hit up to 24 × 24. The audit measures
    drawn parts by their boxes and does not see that.
  - **Speed:** nothing measurable where no element asks (1,000 rows: 3.9 µs a move before and after). With a
    checkbox in each of 1,000 rows, a move over blank ground takes 8.4 µs. Nothing is allocated.
  - **By finger on a Galaxy S25 (2026-12-23):** every control on the spike's page (`-e sample targets`) took a press from
    outside its box: 1.2 px beside a checkbox, 3.6 beside a tab's ×, 8 beside a splitter. Of 106 presses none in
    a control's 24 × 24 was lost. The button beside a checkbox kept its 15. On the emulator: `targets-check.ps1`.

### B11. Remaining criteria

§6 has the table.

- **As built (step 3.4), N10:**
  - **`Strings.Language`** is the app's language and **`.Language(tag)`** a part's, on every element, for everything
    inside it. Null is the default: HultUI cannot know what an app is written in. The culture, which AT-SPI sent for
    every object, was the wrong answer for an English app on a Swedish system.
  - **What a field holds is never said to be in the app's language**, only in one given to the field or around it.
  - **On Windows** it is `Culture` on elements and on text ranges. NVDA reads the second alone, so it changes voice
    for what a field holds and not for a label. That is so in every native app. Narrator reads the first. What both
    were heard to say is in [24](24-reader-vm.md), 7.8.
  - **On Linux** it is each object's `Locale` and the text attribute `language`, the two that Orca reads. **On
    Android** the texts carry a `LocaleSpan`.
  - **A table's cells** have the table's language, as a list's items have the list's.
  - **Not covered:** a phrase inside one text, one column of a table, and the glyphs a font has for a language (Han
    characters in Japanese and in Chinese).

- **As built (step 3.6):**
  - **The guide for app developers** is [ACCESSIBILITY.md](../ACCESSIBILITY.md): what the app has to do, how to check it, and
    what the readers do differently.
  - **Found while bringing the table up to date, and fixed:** a toast could cover the control with the focus (2.4.11), the
    pointer could not move onto a chart's tooltip (1.4.13), and the middle of a time field was under 24 px (2.5.8).
  - **The apps say that they are in English** (3.1.1). Aperture says it of a film's description too, whatever
    language the server has it in.
  - **A guard for 1.4.4 and 1.4.10:** every control in the gallery is laid out in a window 320 wide.
  - **Orca can be heard after all**, from its log: `scripts/orca`, and [24](24-reader-vm.md), 10. It found what no tree
    showed. Orca looks for an active window among the application's children, and without one it says nothing of a
    change in the focused control. The Linux bridge has that window now, and a radio button, a time field and a dropdown
    tell their values as Orca reads them.
  - **A calendar told no reader which day the arrow keys were on.** Orca's pass showed it, on every platform. Its days
    are items now, as a list's are.
  - **Two silences on Windows,** found by the last pass in NVDA and Narrator ([24](24-reader-vm.md), 7.11) and fixed: a radio
    button chosen with Space in NVDA, and a time field's new time in Narrator.

## 5. What an app writes

Sketches to approve in outline. By plan 20's rule, the APIs marked † get a design note first.

```csharp
// A1 †
app.UnhandledException += e =>
{
    log.Error(e.Source, e.Exception);
    toasts.Flash("Something went wrong. Your work is saved.", ToastSeverity.Error);
    e.Handled = true;                       // left false, it leaves Run() as today
};
ErrorBoundary.New(() => new ReportView(id), (error, retry) => ReportFailed(error, retry));

// A2 †
sealed class Svenska : HultUIStrings
{
    public override string Cut => "Klipp ut";
    public override string TabMoved(string tab, int place, int count) => $"{tab}, flik {place} av {count}";
}
Strings.Use(new Svenska(), new SvenskaMedia());

// A4
void Follow() => app.Theme = Theme.For(app.DesktopColorScheme, app.DesktopContrast);
app.DesktopSettingsChanged += Follow;       // motion and text size follow without this
app.FollowsDesktopTextScale = false;        // opt out

// A5, B6, B7 †
Field.New("Email address", TextInput.New(_email).MaxLength(254))
    .Required()
    .Hint("Used only to sign in")
    .Error(_emailError);                    // null: no error
Text.New("Quantity").LabelFor(_quantity);   // a layout of your own; _quantity is a Ref
Flex.Column().Enabled(!_saving).Children(...);

// A6 †
Card(item).Enter(Motion.Fade(0.12f)).Exit(Motion.Fade(0.12f));

// A8 †
app.ExitMode = ExitMode.OnQuit;
using var tray = new TrayIcon(icon, "Junction") { Menu = TrayItems, Activated = window.Show };
window.Progress = 0.4;

// B1, B2, B8
app.Theme = ThemeCatalog.Nord.ToTheme();
Box.New().Pressable(Open).Children(...);
Text.New("Reports").Heading(1);

// F6: in the app's own tests
Assert.Empty(session.Window.AuditAccessibility());
```

## 6. B11: all WCAG 2.2 A and AA criteria

W3C's WCAG2ICT (Group Note, 11 December 2025) is the guide for software. It is informative. **Met** means
the framework passes by default; **App** means the app decides and HultUI gives it what it needs; **Gap** names
the item or step that closes it. Once the gaps close, those rows become Met or App.

### Level A

| Criterion | Status | Note |
|---|---|---|
| 1.1.1 Non-text content | App | `AccessibleName` on pictures and icons. The audit lists unnamed ones |
| 1.2.1 Audio-only, video-only | App | The app supplies the alternative |
| 1.2.2 Captions | App | The player shows subtitle tracks |
| 1.2.3 Audio description or alternative | App | The player can switch audio tracks |
| 1.3.1 Info and relationships | App | Lists, tables, dialogs and tooltips tell it by themselves. The app labels its fields and marks its headings: `Field`, `LabelFor`, `Heading` (1.5, 2.2, 3.2) |
| 1.3.2 Meaningful sequence | App | The tree is read in element order |
| 1.3.3 Sensory characteristics | App | Wording |
| 1.4.1 Use of colour | Met | Links are underlined, toasts have a sign, errors an icon and words, chart series their own markers (1.1, 2.2, 2.3) |
| 1.4.2 Audio control | App | The player has pause, mute and volume |
| 2.1.1 Keyboard | Met | Toasts, links, scrolling, drags, diagrams, the terminal's links and selection (0.4, 2.3, 2.4, 2.7, 3.5) |
| 2.1.2 No keyboard trap | Met | Ctrl+Shift+L leaves a terminal, which says so to a reader and in its menu (3.5a) |
| 2.1.4 Character key shortcuts | Met | Built-in ones need the focus or are opt-in; `ShortcutMap` can rebind |
| 2.2.1 Timing adjustable | Met | A toast with an action stays. One without waits for the pointer and the focus (0.4) |
| 2.2.2 Pause, stop, hide | Met | The terminal's blinking has an off switch (3.5a). Reduced motion covers the rest |
| 2.3.1 Three flashes | Met | The fastest blink is about 1 a second. Media content is the app's |
| 2.4.1 Bypass blocks | N/A | Only for sets of programs, which are very rare |
| 2.4.2 Page titled | App | Window title. The default "HultUI Application" is reported by the audit |
| 2.4.3 Focus order | Met | Element order, and `TabIndex` |
| 2.4.4 Link purpose | App | A link is its own node, named by its text (2.3) |
| 2.5.1 Pointer gestures | Met | A toast has a close button (0.4). Nothing uses a multi-finger gesture alone |
| 2.5.2 Pointer cancellation | Met | Menus, lists and calendar days act on release (0.6). What acts on press can be undone: a number field's step by the other button, an opened list by closing it |
| 2.5.3 Label in name | Met | For HultUI's own names (0.5). The audit checks the app's |
| 2.5.4 Motion actuation | N/A | HultUI reads no motion sensor |
| 3.1.1 Language | App | `Strings.Language` (3.4). An app in the system's language passes without it |
| 3.2.1 On focus | Met | |
| 3.2.2 On input | Met | |
| 3.2.6 Consistent help | N/A | Sets of programs only |
| 3.3.1 Error identification | App | `Field.Error`: words, an icon and an outline, and said when it comes (2.2) |
| 3.3.2 Labels or instructions | App | `Field`, with `.Required()` and `.Hint()` (2.2) |
| 3.3.7 Redundant entry | App | |
| 4.1.2 Name, role, value | App | Every control has a role, a state and a value. The app names what shows no text; the audit lists what has no name |

### Level AA

| Criterion | Status | Note |
|---|---|---|
| 1.2.4 Live captions | App | |
| 1.2.5 Audio description | App | |
| 1.3.4 Orientation | Met | The Android host locks none |
| 1.3.5 Input purpose | App | `.Kind(TextInputKind.Email)` and autofill on Android. WCAG2ICT leaves out platforms with no such attribute |
| 1.4.3 Contrast | Met | Light, Dark, the high-contrast themes and all 11 schemes, in every state (1.1, 1.2, 2.8). The audit checks an app's own colours |
| 1.4.4 Resize text | Met | The app follows the desktop's text size (2.8). Every control fits the room that is left (3.6) |
| 1.4.5 Images of text | Met | All text is live text |
| 1.4.10 Reflow | App | Every control and popup fits a window 320 wide, or scrolls in it (2.5, 3.6). The rest is the app's layout |
| 1.4.11 Non-text contrast | Met | Outlines and the keyboard's place (1.1), scroll bars (1.7). A slider shows its value by its thumb, not by its fill |
| 1.4.12 Text spacing | N/A | Applies to markup only. Web views handle their own |
| 1.4.13 Content on hover or focus | Met | Tooltips (0.3) and a chart's (3.6) |
| 2.4.5 Multiple ways | N/A | Sets of programs only |
| 2.4.6 Headings and labels | App | |
| 2.4.7 Focus visible | Met | Everything that takes the focus shows it (1.7, 2.4), and so does the player's bar (3.5b) |
| 2.4.11 Focus not obscured | Met | Tab scrolls into view, clear of sticky headers. A toast moves off the control with the focus (3.6) |
| 2.5.7 Dragging movements | Met | Splitters, columns, tabs and diagrams (2.7). What the app makes `Draggable()` is the app's |
| 2.5.8 Target size | Met | 24 × 24 to the pointer (2.6), each part of a time field too (3.6). Boxes closer than that are the app's, and the audit lists them |
| 3.1.2 Language of parts | App | `.Language(tag)` (3.4). NVDA uses it in fields only |
| 3.2.3 Consistent navigation | N/A | Sets of programs only |
| 3.2.4 Consistent identification | N/A | Sets of programs only |
| 3.3.3 Error suggestion | App | The error text |
| 3.3.4 Error prevention | App | `Dialog.Confirm` |
| 3.3.8 Accessible authentication | Met | Password fields take a paste; Android autofill works |
| 4.1.3 Status messages | Met | Toasts, find results, sorting, loading, the player's notices (0.5). `Announce` for the app's own |

**Totals: 25 met, 23 the app's, 7 not applicable, no gaps.** On 2026-12-22, before phase 0, there were 21 gaps and
9 met.

## 7. Order of work

Size counts changed lines with tests: **S** under 300, **M** 300 to 1,000, **L** over 1,000. Each row is one
PR, except 2.8. The few words phase 0 adds ("Close") move to the strings table in 1.3a.

### Phase 0: quick wins, no dependencies

| Step | What | Items | Size |
|---|---|---|---|
| 0.1 | Stale docs: A7 in TODO.md, macOS claims, `InvariantGlobalization` advice. Remove `DialogPresentation` | A3, A7, A9 | S |
| 0.2 | `Computed` recovers after a throw; a failed build keeps its child components | N13 | S |
| 0.3 | Tooltips: Escape, hover onto, keyboard focus, text to readers | B4, N3 | M |
| 0.4 | Toasts: real buttons, close, stay or pause | B9, N2 | M |
| 0.5 | Names and announcements: find results, sort, spinner, splitter value, dialog message, player notices, toolbar names | N8, N15 | S |
| 0.6 | Menus, combo rows and calendar days act on release | N4 | S |
| 0.7 | A button never breaks a word | A7, N14 | S |

### Phase 1: foundations

| Step | What | Items | Needs | Size |
|---|---|---|---|---|
| 1.1 | Contrast helper, new theme colours, new Light and Dark values, keyboard ring in menus, the pair test | B1, N5, N12 | – | M |
| 1.2 | `NamedTheme.ToTheme()` for all schemes, tested | B1 | 1.1 | S |
| 1.3a | Strings mechanism, Core's text, command ids | A2 | – | M |
| 1.3b | Bridges, Media, WebView, Charts and Diagrams text | A2 | 1.3a | M |
| 1.3c | Shown chords, hints from chords, number and time culture | A2 | 1.3a | M |
| 1.4a | `Application.UnhandledException` at every source | A1, N13 | 0.2 | M |
| 1.4b | `ErrorBoundary` | A1 | 1.4a | M |
| 1.5a | Semantics block, heading levels in all three bridges | B8 | – | M |
| 1.5b | Label relation, required, invalid, message in all three bridges | B6, B7 | 1.5a | M |
| 1.6 | `AuditAccessibility()`, run over a gallery of every control and state | F6 | 1.1 | M |
| 1.7 | The scrollbar's thumb, the focus on a calendar's chosen day, the toolbar's link button | F6 | 1.6 | S |

### Phase 2: behaviour on the foundations

| Step | What | Items | Needs | Size |
|---|---|---|---|---|
| 2.1 | `Enabled`, `ReadOnly`, `MaxLength` on every input | A5 | – | M |
| 2.2 | `Field`, `LabelFor`, `Error`, `Required`, a form sample | A5, B6, B7 | 1.1, 1.3a, 1.5b, 2.1 | M |
| 2.3 | Links: child nodes, keyboard, pointer, underline | B2, B3, N12 | 1.1 | M |
| 2.4 | `Pressable` in Core with its analyzer, focus ring by default, keyboard scrolling | B2, N1, N6, N7 | – | M |
| 2.5 | Every popup fits its window | A3 | – | M |
| 2.6 | 24 px pointer areas | B10 | – | M |
| 2.7 | Pick up and place, column header menu, tab move commands, diagram buttons | B2, B5 | 1.3a | M |
| 2.8 | Desktop preferences read on Windows, Linux and Android; reduced motion; text size; high-contrast themes | A4 | 1.1, 2.5 | L, in two PRs |

### Phase 3: larger or later

| Step | What | Items | Needs | Size |
|---|---|---|---|---|
| 3.1 | Enter and exit animations | A6 | 2.8 | M |
| 3.2 | Tables by row, column and cell | B8 | 1.5a | L |
| 3.3 | Hide and show windows, exit mode, tray, taskbar progress | A8 | – | M |
| 3.4 | `Language(...)` on text, and the UI language to the bridges | N10 | 1.5a | S |
| 3.5 | Terminal: way out, blink switch, links, keyboard selection. The player's hidden bar. One diagram edge at a time by key | B2, N9, N11 | 2.3 | M |
| 3.6 | Full reader pass, an accessibility guide for app developers, the B11 table updated | all | all | M |

**What unlocks most:** 1.1, 1.3a and 1.5b. **What can run side by side:** 1.1, 1.3a, 1.4a and 1.5a touch
different files, except that the first two both edit control elements.

## 8. Verification

### 8.1 Who can run what

| Check | Can I run it? |
|---|---|
| Unit and headless tests, golden images, perf suite | **Yes**, on Windows, and on Fedora through WSL |
| Narrator and NVDA, speech checked as text | **Yes**, in the reader VM (plan 24). It judges words, not how they sound: unclear cases go to you as short clips |
| Windows contrast themes, text size and animation settings | **Yes**, in the same VM |
| TalkBack | **Partly:** the scripts drive it on the emulator. The S25 and Tab S4 need your hands |
| AT-SPI tree, roles, states and events | **Yes**, with pyatspi under WSL |
| **Orca** | **Yes, since 3.6**, checked as text from its own log, on Fedora in WSL (`scripts/orca`). Not by ear, and not on a real desktop |
| Tray, progress and portal settings on GNOME and KDE | **No** real desktop session here. WSLg has neither a tray nor a full portal |
| JAWS, VoiceOver | **No** |

### 8.2 By item

| Item | Automated | Manual |
|---|---|---|
| A1 | One test a source: handled goes on, unhandled leaves `Run()`, and the state matches the table in A1. Dispatch cost in the perf suite | One app with a planted fault |
| A2 | **A made-up language** in which every string is marked: any unmarked text in the gallery fails. Number fields under sv-SE, de-DE and ar-EG | Junction in Swedish |
| A3 | Every popup in 200 × 120, 320 × 256 and 400 × 300: all parts inside, or reachable by scrolling | Phone, landscape |
| A4 | A fake settings source, changed while running. Reduced motion draws no frame between start and end | VM settings; GNOME (yours) |
| A5 | Typing, paste, IME, undo and a reader's `SetValue` against read-only, length and disabled | Form sample with readers |
| A6 | While fading: not in the tree, focus moved, clicks pass through, no node | Look at it |
| A7 | Buttons across a range of widths, plus the layout audit over all suites | – |
| A8 | A fake tray and a hidden-window lifetime test | Windows by me; Linux desktops by you |
| B1 | Pair table for every theme; audit on pixels in every state | Look at both themes |
| B2, B5 | For every control: the function is done once with keys only, once with clicks only | – |
| B3, B6, B7, B8 | The tree, and the UIA, AT-SPI and Android answers for each new property | Narrator, NVDA, Orca, TalkBack |
| B4, B9 | On the virtual clock: Escape, hover, focus, long waits | Narrator, NVDA |
| B10 | Audit measures targets and spacing | Touch on the S25 |
| B11 | The audit covers the criteria that can be measured | 3.6 |

Steps that touch layout, dispatch or the size of an element or accessibility node (0.7, 1.4a, 1.5a, 2.1,
2.6, 3.2) are compared with the perf suite before and after. A node is 80 bytes by design and its flag bits
are used up, so new states go in its rarely-used block.

## 9. Decisions

All nine were decided on 2026-12-22 as recommended.

| # | Question | Recommendation, approved |
|---|---|---|
| 1 | **macOS:** support it, or change the claim? | **Change the claim.** Without a Mac nothing can be tested |
| 2 | **Desktop text size:** follow by default? This departs from "HultUI reports, the app decides" | **Yes**, with an opt-out, once popups fit (2.5) |
| 3 | **Toasts with an action:** stay until answered, or go after a longer time? | **Stay.** An app sets a time where the action is also available elsewhere |
| 4 | **Popup windows:** build now? | **No.** Fit the window first, then decide on a spike |
| 5 | **Outline colour:** derived 3:1 outlines darken controls in existing apps. Default or opt-in? | **Default.** An app's own colours always win |
| 6 | **Reduced motion:** also for an app's own property tweens? | **Yes**, with `.Essential()` to keep one |
| 7 | **Translations:** should HultUI ship languages? | **The mechanism and Swedish**, which you can check. No others yet |
| 8 | **Breaking changes:** `DialogPresentation` goes, menus act on release, new Tab stops. Fine while the packages are previews? | **Yes**, each in CHANGELOG.md |
| 9 | **The apps:** bring Junction and the others to AA in this plan too? | **No.** Run the audit on each and list what it finds; fix them in plans of their own |

## 10. Against the recorded decisions

Nothing here needs a cascade, a dependency in Core, or reflection that NativeAOT rejects. Four points touch
recorded choices:

- **THEMES.md, "HultUI reports the preference":** question 2 departs from it for text size only.
- **ACCESSIBILITY-PLAN.md, `AccessibleEnabled` changes nothing but what readers hear:** kept. `Enabled` is new and real.
- **DECISIONS.md, nearest label in `GetByLabel`:** kept as the fallback behind a real link.
- **Plan 13, long words break in running text:** kept. Only button labels change.
