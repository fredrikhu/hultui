# Home-screen widgets

A widget is an app's live view on Android's home screen: a few lines of the app's data, ticks and
buttons that work without opening the app, and a tap that opens it. HultUI builds it from
Android's own views, so it follows the phone's colours, dark mode and corner radius. It works on
Android 10 and later; on other platforms every call does nothing, so shared code can call it
freely. The design and its reasons are in [`design/WIDGETS.md`](design/WIDGETS.md). The sample is
`samples/HultUI.Samples.Checklist`, whose "Today" widget works alongside its reminders' buttons.

A widget has three parts:
- **The content** (`HultUI.Core.Widgets`), in the app's shared `net11.0` core: the trees to show,
  and what a press does with the app closed. Tests build it headless.
- **`Widgets`** (in `HultUI`): updating, pinning, and the events the running app gets.
- **The receiver** (`HultUIWidget<T>`, in `HultUI.Platform.Android`): one line in the app's Android
  head, with an XML file that describes the widget to Android.

```csharp
// In the app's shared core:
public sealed class TodayWidget : WidgetContent
{
    // The trees to make, in dp. Android shows the largest that fits.
    public override IReadOnlyList<WidgetSize> Sizes => [new(110, 65), new(110, 190)];

    public override WidgetNode Build(WidgetSize size)
    {
        var items = TodayFile.Read();   // what the app saved, never the network
        WidgetNode body = size.Height < 190
            ? Widget.Text($"{items.Count(i => i.Done)} of {items.Count} done").Color(WidgetColor.Muted)
            : Widget.Column(items.Take(3).Select(i =>
                Widget.Check(i.Title, i.Done, WidgetAction.Background("toggle", i.Id))));
        return Widget.Column(Widget.Text("Today").Style(WidgetTextStyle.Title), body)
            .OnTap(WidgetAction.Open("today"));
    }

    // A tick with no app running to take it. HultUI updates the widget when the task ends.
    public override Task OnAction(WidgetPress press) => TodayFile.SetDone(press.Argument!, press.Checked == true);
}

// After every change the widget shows, anywhere in the app:
Widgets.Update<TodayWidget>();

// In the running app, on the UI thread:
Widgets.Pressed += press => Today.SetDone(press.Argument!, press.Checked == true);   // calls Update itself
Widgets.Opened += press => ShowPage(press.Name);
```

```csharp
// In the app's Android head:
[BroadcastReceiver(Label = "Today", Exported = false)]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/today_widget")]
public sealed class TodayWidgetReceiver : HultUIWidget<TodayWidget>;
```

## What a widget is made of

| Part | What it shows |
|---|---|
| `Widget.Column(…)`, `Widget.Row(…)` | Children one under another, or side by side |
| `Widget.Stack(…)` | Children on top of each other, the last on top |
| `Widget.Text(text)` | A line of text, or two |
| `Widget.Button(label, action)` | A button |
| `Widget.Check(label, isChecked, action)` | A check box with its label |
| `Widget.Image(image, size)` | A PNG or JPEG: `Icon` (24 dp), `Thumbnail` (48 dp) or `Poster` (64 × 96 dp), cropped to fill |
| `Widget.Progress(value)` | A bar filled from 0 to 1 |
| `Widget.Spacer()` | Takes the room left in its row or column |

**Every part** takes `.Padding(dp)`, `.Background(color)`, `.OnTap(action)` and `.Description(text)`
for TalkBack. **Columns, rows and stacks** take `.Align(WidgetAlign.Start | Center | End)`, which
places the children across the container's direction. **A text** takes:
- `.Style(...)`: `Title` (16 sp, bold), `Body` (14 sp, the default) or `Caption` (12 sp)
- `.Color(...)`: `OnSurface` (the default), `Muted`, `Accent` or `OnAccent`
- `.MaxLines(1 or 2)`: one line by default; longer text ends in an ellipsis

HultUI puts the app's top part inside a root of its own. The root has the `Surface` background and
12 dp of padding, and the launcher rounds its corners. The tree is plain records, so a test can
build it and look at it without Android.

## The rules

- **Build from what the app saved.** HultUI makes the content afresh for every update, with its
  parameterless constructor, in whichever process Android starts. Keep no state in it. With the
  app closed, Android starts the process for the update alone and gives it a few seconds, so never
  wait on the network.
- **Call `Widgets.Update<T>()` after every change the widget shows.** It builds the trees on the
  caller's thread and gives them to the launcher, which takes a few milliseconds. It works from any
  of the app's processes, and does nothing where no widget of `T` is placed.
- **Every update sends the whole tree,** and every placed widget of `T` shows the same tree.
- **Failures are logged, not thrown.** An update that fails or that Android refuses goes to logcat
  under the tag `HultUI`, and the widget keeps its last tree. A widget that couldn't update must not
  take the app down.
- **HultUI checks the tree** and throws `ArgumentException`, which a headless test sees through
  `HeadlessWidgets.Map` (see [Testing](#testing)):
  - **1 to 16 sizes**, each above 0 in both directions, none listed twice.
  - **At most nine nested columns, rows and stacks**, the top part counted. Android refuses the
    tenth. A stack with `.Align` counts twice, because HultUI puts each child in a cell of its own.
  - **An action's name** is 1 to 32 characters from `A–Z a–z 0–9 . - _`. **Its argument** is free
    text, up to 256 characters.
  - **A background** is `Surface` or `Accent`. **A text's colour** is `OnSurface`, `Muted`, `Accent`
    or `OnAccent`.

## Sizes

`Sizes` lists the trees to make, in dp. Android shows the largest that fits the widget's room, or
the smallest where none fits:
- **Android 12 and later** get one tree per size and pick again as the widget is resized, without
  asking the app.
- **Android 10 and 11** report a range. HultUI makes a portrait tree (the smallest width by the
  largest height) and a landscape tree (the largest width by the smallest height), picked the same
  way. A resize sends the new range, and HultUI builds both again.
- **One UI 2 (Samsung, Android 10) reports one size, not a range.** It sends the new size when the
  device turns, and again when the theme changes, so the app is called (and started, if closed)
  each time. HultUI builds the trees again then, in about 20 ms on a Galaxy Tab S4.

**Choose by dp, never by grid cells.** The same 2 × 2 widget measured:

| Launcher | 2 × 2 reported |
|---|---|
| Pixel launcher, Android 15 | 172 × 224 dp |
| Pixel launcher, Android 10, portrait | 130 × 198 dp |
| One UI (Galaxy S25) | 176 × 194 dp |

**Android 10 places a pinned widget at its minimum size** and ignores the provider's target cells.
So the smallest tree is the one an Android 10 user sees first, and it must be useful on its own.
On a Galaxy Tab S4 (One UI 2) that was 2 × 1 at 198 × 148 dp. Resized by hand to 311 × 322 dp in
portrait, the same widget is 491 × 180 dp in landscape: a tree that needs 190 dp of height shows
on that tablet only in portrait.

**A size must hold its tree.** HultUI can't measure Android's views, so it trusts `Sizes`. A tree
taller than its size is cut off at the bottom. These heights were measured on One UI, whose text
runs a little taller than the Pixel launcher's:

| Part | Height |
|---|---|
| The root's padding | 24 dp (12 dp top and bottom) |
| A `Title` line | 22 dp |
| A `Body` line | 19 dp |
| A button, or a check box with its label | 40 dp |
| A `Thumbnail` image | 48 dp |

For example, a title and three check boxes need 24 + 22 + 3 × 40 = 166 dp, so a size of 190 dp holds
them. Check each tree on a One UI phone before trusting it.

## Presses

An action says what a tap does:
- **`WidgetAction.Background(name, argument)`** runs without opening the app.
- **`WidgetAction.Open(name, argument)`** opens the app.

Where a press goes:

| Action | The app running, with a `Pressed` handler | Otherwise |
|---|---|---|
| `Background` | `Widgets.Pressed`, on the UI thread | `OnAction` in the receiver, then HultUI updates the widget |
| `Open` | The app comes forward and gets `Widgets.Opened` | The app starts and gets `Widgets.Opened` |

**A press is a `WidgetPress`**:
- `Widget`: the content type, so an app with two widgets can tell them apart
- `Name` and `Argument`: from the action
- `Checked`: a check box's new state, and null for any other part

The rules:
- **In a `Pressed` handler, the app does its usual work and calls `Widgets.Update<T>()` itself.**
- **`OnAction` runs with no HultUI app in the process to take the press**, on Android's main thread,
  in a receiver. HultUI ends the receiver when the task completes, or after 8 seconds. Work still
  running then may be lost when Android stops the process. Start a job (`JobScheduler`) for the
  network or anything longer. An exception is logged.
- **Keep the two paths on one piece of code.** The handler and `OnAction` should call the same
  method on the app's saved data, as the sample's `ChecklistActions.Handle` does. That code is what
  tests cover. If that code calls `Widgets.Update<T>()`, turn the call off in `OnAction`, which HultUI
  follows with an update of its own: the sample passes `updateWidget: false` there.
- **`Opened` is raised once the app is in front, and held until a handler subscribes,** so a tap that
  started the app still arrives. Subscribe at startup. The app needs nothing else: `HultUIActivity`
  reads the tap.
- **A tick shows at once on Android 12 and later,** because the launcher flips the check box before
  the app's update arrives. Before 12, HultUI draws the box, which changes when the update arrives
  (about 100 ms after the tap with the app closed). TalkBack hears "ticked" or "not ticked" when it
  reaches the row. Before 12 the update replaces the row TalkBack had focused, so HultUI has it say
  the row's new text ("Walk, ticked") after the update that follows a press. The app needs nothing
  for this, as long as it updates the widget within 10 seconds of the press.

## Pinning

`Widgets.RequestPin<T>()` asks the launcher to place a widget of `T`, through the launcher's own
dialog. It returns false where the launcher can't do that, and off Android. Use it for a settings
page's "Add to home screen". The person can also add the widget from the launcher's widget list,
where it shows under the app's name.

The dialog's button reads "Add to home screen" (Pixel launcher, Android 12 and later), "Add
automatically" (Pixel launcher, Android 10) or "Add" (One UI). The launcher puts the widget on the
first home page with room.

## Android setup

The app's Android head declares each widget. HultUI's package adds the layouts, colours and the
loading view, and asks for no permissions.

**The receiver** is one class per widget, as at the top of this page. `Exported = false` is
enough: the launcher's updates and the widget's own presses still reach it, and other apps can't
send it fake presses.

**The provider XML** goes in the app's `Resources/xml`, because Android reads it as one of the
app's resources. This one is the sample's `today_widget.xml`:

```xml
<appwidget-provider xmlns:android="http://schemas.android.com/apk/res/android"
    android:minWidth="110dp"
    android:minHeight="65dp"
    android:minResizeWidth="110dp"
    android:minResizeHeight="65dp"
    android:maxResizeWidth="530dp"
    android:maxResizeHeight="450dp"
    android:targetCellWidth="2"
    android:targetCellHeight="2"
    android:resizeMode="horizontal|vertical"
    android:widgetCategory="home_screen"
    android:updatePeriodMillis="0"
    android:initialLayout="@layout/hultui_widget_loading"
    android:previewLayout="@layout/today_widget_preview"
    android:description="@string/today_widget_description" />
```

- **`minWidth`, `minHeight` and `minResize*`** should match the smallest of `Sizes`.
  **`targetCellWidth`/`Height`** are the size Android 12 and later place it at.
- **`updatePeriodMillis` is 0.** The app updates the widget when its data changes. To refresh it
  while the app is closed (a date that turns over at midnight), schedule a job that calls
  `Widgets.Update<T>()`.
- **`initialLayout`** is HultUI's loading view, shown until the first tree arrives.
- **`previewLayout`** (Android 12 and later) is a static layout of the app's own, shown in the
  widget picker and the Pixel launcher's pin dialog. No code runs for it. HultUI's colours and
  background make it look like the widget:

```xml
<LinearLayout xmlns:android="http://schemas.android.com/apk/res/android"
    android:id="@android:id/background"
    android:layout_width="match_parent"
    android:layout_height="match_parent"
    android:background="@drawable/hultui_widget_background"
    android:orientation="vertical"
    android:padding="12dp">
    <TextView
        android:layout_width="match_parent"
        android:layout_height="wrap_content"
        android:text="@string/today_widget_title"
        android:textColor="@color/hultui_widget_on_surface"
        android:textSize="16sp"
        android:textStyle="bold" />
    <TextView
        android:layout_width="match_parent"
        android:layout_height="wrap_content"
        android:text="@string/today_widget_preview"
        android:textColor="@color/hultui_widget_muted"
        android:textSize="14sp" />
</LinearLayout>
```

The strings go in `Resources/values/strings.xml`. The receiver's `Label` is the widget's name in the
picker.

## Colours

A colour is a role, not a value:

| Role | Used for |
|---|---|
| `Surface` | The widget's background |
| `OnSurface` | Text on the surface |
| `Muted` | Quieter text on the surface |
| `Accent` | A background, or text on the surface |
| `OnAccent` | Text on the accent |

On Android 12 and later the roles are the system's colours, which follow the wallpaper and dark
mode through the launcher, with no update from the app. On Android 10 and 11 they are fixed light
and dark values. Corners follow the system's widget radius from Android 12, and are 16 dp before.

**An app's own colours** come from declaring HultUI's colour resources under the same names in the
app's `Resources`. Android uses an app's resource over a library's only when both are in folders
with the same qualifiers. So declare each role you change in each folder that holds it:

| Folder | Holds the colours for |
|---|---|
| `values` | Android 10 and 11, light |
| `values-night` | Android 10 and 11, dark |
| `values-v31` | Android 12 and later, light |
| `values-night-v31` | Android 12 and later, dark |

```xml
<!-- Resources/values-v31/colors.xml: the accent on Android 12 and later, in light mode -->
<resources>
    <color name="hultui_widget_accent">#FFBE185D</color>
</resources>
```

The names are `hultui_widget_surface`, `hultui_widget_on_surface`, `hultui_widget_muted`,
`hultui_widget_accent` and `hultui_widget_on_accent`. An app that declares a fixed colour in
`values-v31` gives up the wallpaper's colour for that role.

## Images

`WidgetImage.FromEncoded(bytes)` takes PNG or JPEG bytes and copies them. Android decodes the image
and scales it down to its view's size in pixels. A picture drawn with HultUI's renderer gets there
through `SKImage.Encode`. Skia in a receiver's cold process took 18 to 47 ms for its first image.

- **Reuse one `WidgetImage` across the sizes.** HultUI decodes it once per update and gives every
  tree the same bitmap.
- **Android caps an update's images** at 1.5 times the screen's bytes, counted across every tree:
  about 15.5 MB at 1080 × 2400, and 20 MB on a Galaxy S25. A poster at its view's size is about
  0.2 MB. Android refuses an update over the cap, and HultUI logs it with the bytes sent.

## What Android does that HultUI can't change

- **One UI scales the widget** to its cell, by about 0.83. It reports 176 × 194 dp for a 2 × 2, lays
  the tree out at that size, and draws it at 147 × 162 dp. Text comes out smaller there than on a
  Pixel.
- **A resize starts the app's process**, even on Android 12 and later, where HultUI has nothing to do
  for it. It takes about 100 ms.
- **A force-stop** stops every broadcast to the app, presses included, until it is opened again.
- **Android 15 shows a stopped app's widgets as its icon** after a reinstall, until the app is started
  once.
- **Android TV's launchers have no widgets.**

Not in this version: scrolling lists, a configuration screen, different content per placed widget,
generated previews, a colour per part, and lock-screen widgets.

## Testing

**The content alone:** build it and look at the tree. The parts are records: `WidgetContainer`
(`Children`), `WidgetText` (`Text`), `WidgetCheck` (`Label`, `IsChecked`, `Action`) and the rest.

```csharp
var tree = (WidgetContainer)new TodayWidget().Build(new(110, 190));
Assert.Equal(3, tree.Children.OfType<WidgetContainer>().Single().Children.Count);
```

**`HeadlessWidgets`**, in `HultUI.Headless`, is the platform for tests, as `HeadlessNotifier` is for
notifications:

```csharp
using var session = HeadlessSession.Create();
using var widgets = new HeadlessWidgets(session);
// ... mount the app, which subscribes to Widgets.Pressed and Widgets.Opened

widgets.Press(new WidgetPress(typeof(TodayWidget), "toggle", "2", Checked: true));
session.PumpFrame();   // Widgets.Pressed runs here
Assert.Equal([typeof(TodayWidget)], widgets.Updates);

// What Android would get, with the same checks, at a size and an Android level:
var view = HeadlessWidgets.Map<TodayWidget>(new(110, 190), androidLevel: 29);
Assert.Contains("Walk, not ticked", view.Texts);
```

- **`Updates`** and **`PinRequests`** list the content types `Update` and `RequestPin` were called
  for, in order. **`CanPin`** sets what `RequestPin` returns.
- **`Press`** and **`Open`** raise `Widgets.Pressed` and `Widgets.Opened` on the session's UI thread at
  its next frame. Unlike Android, `Press` with no handler holds the press (`HeldPresses`) rather than
  running `OnAction`. Test `OnAction`'s shared code directly.
- **`Map<T>`** returns the views Android would get: each view's `Layout`, its `Calls`, its
  `Children`, and the `Texts` and `Depth` of the whole tree. Android 10 and 11 (levels 29 and 30) get
  the drawn check box, whose text says "ticked" or "not ticked".
- **One `HeadlessWidgets` at a time**, because `Widgets` is static. A second one throws until the
  first is disposed. Keep widget tests out of parallel runs, in one xunit collection with
  `DisableParallelization = true`.

**On a device**, `uiautomator dump` reads the widget's views in the launcher's tree, text and check
state included. The sample's `scripts/android-check.ps1` puts the widget on the home screen, presses
it and reads it back. Traps it found:
- **Find the widget's views by their resource ids,** `<package>:id/hultui_widget_*`. Another app's
  widget may show the same text.
- **Close the app with Home and then `am kill`, never `am force-stop`**, which stops presses from
  reaching it.
- **Start it fresh with `am start --activity-clear-task`.** After the process ends, Android rebuilds
  the activity from the intent that first started its task.
- **The shell can't send `APPWIDGET_UPDATE`**, which Android protects, or reach an unexported
  receiver with `am broadcast -n`. Have the app update the widget instead.
- **Install a Debug APK with `dotnet build -t:Install`**, or build it with
  `-p:EmbedAssembliesIntoApk=true`. A plain `adb install` of a Debug build leaves the assemblies
  out.
