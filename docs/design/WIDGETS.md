# Home-screen widgets — design note

**Status (2026-12-13): approved by the user, and built.** §13 says what the build found and where
it differs from the note. Checked through the spike's `ChecklistWidget` on the API 35 and API 29
emulators (Debug and Release) and the S25 (One UI, Release), then through the checklist app (plan
21 §4.2, `samples/HultUI.Samples.Checklist`) on the same three, and on the Tab S4 (One UI 2,
Android 10) on 2026-12-15: plan 22 §4 has its results. The
app guide is [`docs/WIDGETS.md`](../WIDGETS.md). Plan 21 §3. It builds on the
widgets spike: `spikes/AndroidHello/README.md`, "Home-screen widgets", run on the API 35 and API 29
emulators (Pixel launcher) and the S25 (One UI). Each Android rule below that says "the spike"
was seen there. Calls the spike didn't try were marked **not tried**. The build tried them all
(§5.9).

**The user's decisions (2026-12-13): every recommendation in §12 is taken:**
- Android's own views, with images HultUI may draw
- the code split as notifications are, with no new package
- the app lists sizes and Android picks among them
- background actions: `Widgets.Pressed` with the app running, `OnAction` with it closed
- colours as roles, with an app's accent from overriding HultUI's colour resources
- no scrolling lists, configuration, per-instance content or generated previews in the first build
- the names as written

## 1. What it is for

A widget is an app's live view on the launcher's home screen: a few lines of the app's data, a
tick or a button that works without opening the app, and a tap that opens it. Android only.

Organizer, the real user, would show "Today": the first task, today's habits with ticks, and
tonight's "In bed now". Organizer has its own repository and session; it is read here, never
edited. Development and checks run on HultUI's own checklist app (plan 21 §4.2), which is
Organizer in miniature.

## 2. The choice: native views

The widget is made of Android's own views (`RemoteViews`), from a small vocabulary that HultUI maps
to them. It isn't a picture HultUI draws (plan 21 §3.1, B). The spike settled it:
- **Native views worked on both launchers.** Text, a button, a check box, an image and a tree per
  size were all there. Every part was found and pressed in the launcher's own view tree.
- **They follow the phone.** On Android 12 and later the system's colours and corner radius follow
  the wallpaper and dark mode with no update from the app, on One UI too.
- **Each part is in the accessibility tree TalkBack reads**, with its text or description: the
  title, the count, "Add one", the check box, "A poster". The spike found them there; TalkBack
  itself wasn't run.
- **A picture would fight the launcher.** One UI scales a widget by about 0.83 (§6.3), so a picture
  would be blurred or letterboxed. Before Android 12 a picture also gets one tap area for the
  whole widget.

What a picture is good for stays available: **an image inside the widget can be drawn by HultUI**.
A chart drawn with Skia in a receiver's cold process took 18 to 47 ms, then 0 ms (§6.5).

## 3. The API

Three parts, split as notifications are:
- **The content** (`HultUI.Core.Widgets`): plain `net11.0`. An app's shared core builds the widget
  and tests it headless.
- **`Widgets`** (in `HultUI`): updating, pinning, and the events a running app gets. It does
  nothing off Android, so shared code calls it freely.
- **`HultUIWidget<T>`** (in `HultUI.Platform.Android`): the receiver an app's Android head
  declares, one line.

```csharp
// net11.0, in the app's shared core
public sealed class TodayWidget : WidgetContent
{
    // The trees to make, in dp. Android 12 and later pick the largest that fits as the widget is
    // resized, without asking the app; HultUI picks the same way before 12.
    public override IReadOnlyList<WidgetSize> Sizes => [new(110, 50), new(160, 100), new(160, 190)];

    // From what the app saved, never the network: a receiver has seconds.
    public override WidgetNode Build(WidgetSize size)
    {
        var today = TodayFile.Read();
        return Widget.Column(
                Widget.Text("Today").Style(WidgetTextStyle.Title),
                Widget.Column(today.Items.Take(size.Height >= 190 ? 4 : 1).Select(item =>
                    Widget.Check(item.Title, item.Done, WidgetAction.Background("toggle", item.Id)))))
            .OnTap(WidgetAction.Open("today"));
    }

    // A background action with no HultUI app running in the process (§5.3). HultUI updates the
    // widget when the task ends.
    public override Task OnAction(WidgetPress press) => TodayFile.Toggle(press.Argument!);
}

// net11.0-android, in the app's Android head
[BroadcastReceiver(Label = "Today", Exported = false)]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/today_widget")]
public sealed class TodayWidgetReceiver : HultUIWidget<TodayWidget>;

// Anywhere, after the data changes:
Widgets.Update<TodayWidget>();

// In the running app, on the UI thread, each held until a handler subscribes:
Widgets.Pressed += press => ...;   // a background action, with the app running
Widgets.Opened += press => ...;    // a tap that opened the app
```

### 3.1 The content

```csharp
namespace HultUI.Core.Widgets;

public abstract class WidgetContent
{
    public abstract IReadOnlyList<WidgetSize> Sizes { get; }
    public abstract WidgetNode Build(WidgetSize size);
    public virtual Task OnAction(WidgetPress press) => Task.CompletedTask;
}

public readonly record struct WidgetSize(float Width, float Height);   // dp

public static class Widget
{
    public static WidgetNode Column(params IEnumerable<WidgetNode> children);
    public static WidgetNode Row(params IEnumerable<WidgetNode> children);
    public static WidgetNode Stack(params IEnumerable<WidgetNode> children);   // on top of each other
    public static WidgetText Text(string text);
    public static WidgetNode Button(string label, WidgetAction action);
    public static WidgetNode Check(string label, bool isChecked, WidgetAction action);
    public static WidgetNode Image(WidgetImage image, WidgetImageSize size);
    public static WidgetNode Progress(double value);                         // 0 to 1
    public static WidgetNode Spacer();                                       // takes the room left
}
```

**Every node** takes:
- `.Padding(dp)`
- `.Background(WidgetColor)`
- `.OnTap(WidgetAction)`
- `.Description(string)`, for TalkBack

**Columns, rows and stacks** also take `.Align(WidgetAlign)`.

**A text** takes:
- `.Style(WidgetTextStyle)`: `Title`, `Body` or `Caption`
- `.Color(WidgetColor)`
- `.MaxLines(1 or 2)`

**The types:**
- **`WidgetColor`:** a role (§5.5). A background is `Surface` or `Accent`. A text is `OnSurface`,
  `Muted`, `Accent` or `OnAccent`. Any other pairing throws.
- **`WidgetImage`:** `WidgetImage.FromEncoded(byte[])`, a PNG or JPEG. A picture drawn with
  HultUI's renderer gets there through `SKImage.Encode`.
- **`WidgetImageSize`:** `Icon` (24 dp), `Thumbnail` (48 dp) or `Poster` (64 × 96 dp).

**The tree is plain records**, so a test can build it and look at it without Android.

### 3.2 Actions and presses

```csharp
public sealed record WidgetAction
{
    public static WidgetAction Background(string name, string? argument = null);  // runs without opening the app
    public static WidgetAction Open(string name, string? argument = null);        // opens the app
}

public sealed record WidgetPress(Type Widget, string Name, string? Argument, bool? Checked);
```

- **A name** follows the notification button id rule: 1–32 characters from `A–Z a–z 0–9 . - _`.
- **An argument** is free text, up to 256 characters.
- **`Checked`** is the check box's new state, for a press on a `Check`. It is null for anything
  else.
- **`Widget`** is the `WidgetContent` type, so an app with two widgets can tell them apart.

### 3.3 `Widgets`

```csharp
public static class Widgets
{
    public static void Update<T>() where T : WidgetContent, new();  // every placed instance of T
    public static bool RequestPin<T>() where T : WidgetContent, new(); // false where the launcher can't
    public static event Action<WidgetPress>? Pressed;
    public static event Action<WidgetPress>? Opened;
}
```

Off Android, `Update` and `RequestPin` do nothing (`RequestPin` returns false), and the events never
fire.

## 4. The mapping

HultUI wraps the app's top node in a root of its own. The root is a `FrameLayout` with
`@android:id/background`, which the launcher clips to its corner radius on Android 12 and later. It
has the `Surface` background and 12 dp of padding.

**Each node is one small layout of HultUI's** (`hultui_widget_*.xml`), nested with `addView`. Views
can't be made in code, and `RemoteViews` allows only a list of view classes. Whatever a layout
can't change from code is a variant of that layout: a text's colour role, an image's size, a
spacer's direction. Variants are used on every Android level, not only where they're needed. That
keeps one path, and it's the one the spike tried.

| Node | View | How it's set | Spike |
|---|---|---|---|
| Column, Row | `LinearLayout` | `removeAllViews`, then `addView` per child (§6.1); alignment by `setGravity` | nesting, removal: tried; alignment: built |
| Stack | `FrameLayout` | as Column. Aligned, each child goes in a cell as big as the stack, whose gravity places it (§13) | built |
| Text | `TextView` | one layout per style and text colour (3 × 4 = 12); `setTextViewText`; `setMaxLines` | text: tried; max lines: built |
| Button | `Button` | label; `setOnClickPendingIntent`; a background per role | tried |
| Check, Android 12+ | `CheckBox` | `setCompoundButtonChecked`; `setOnCheckedChangeResponse`, whose intent is mutable so Android can add the new state | tried |
| Check, Android 10–11 | `TextView` | a drawn box beside the label, a tap that toggles, "ticked" or "not ticked" for TalkBack, said again after a press (§13.2) | tried |
| Image | `ImageView` | one layout per size; `setImageViewBitmap`, scaled to the view's pixels | poster: tried |
| Progress | `ProgressBar` | `setProgressBar` | built |
| Spacer | `FrameLayout`, weight 1 | a row and a column variant | built |

**The mapper is `net11.0` and internal**, in `HultUI`. It turns a tree, a size and an Android level
into a list of operations (inflate this layout, set this text, add this child, empty this
container). `HultUI.Platform.Android` replays that list onto `RemoteViews`. That's the TalkBack
bridge's split: the mapping is tested on the desktop, and a thin Android layer replays it.

**Why a layout per colour:** a colour named in a layout resolves in the launcher, so it follows
dark mode. A colour set from code is fixed until the app's next update.

**The mapper checks the tree:**
- **At most nine nested rows, columns and stacks**, the app's top node counted. Android refuses
  the tenth under HultUI's root with `Too many nested views` (§6.4). The mapper throws first, with
  the node's path, so a headless test finds it. An aligned stack counts twice, for its cells.
- **Names and arguments** follow §3.2.
- **Colour pairings** follow §3.1.

## 5. Android

### 5.1 The receiver

`HultUIWidget<T>` is an `AppWidgetProvider`. It handles:
- **`APPWIDGET_UPDATE`**, and **HultUI's own update** (§5.4): it builds T's trees and calls
  `updateAppWidget` for each placed instance.
- **`APPWIDGET_UPDATE_OPTIONS`** (a resize): before Android 12 it builds the portrait and
  landscape pair again (§5.2). From 12 the size map already covers it, so it does nothing. Android
  starts the process for this broadcast either way (§6.6).
- **A press** (§5.3).

**Not exported.** The spike showed that an unexported receiver still gets the system's updates
and its own pending intents. Other apps can't send it fake presses.

**The cold path costs little.** From the process's start to `updateAppWidget`, Release:
- 93 ms on the API 35 emulator
- 74 ms on the API 29 emulator
- 115 ms on the S25

Building the trees takes 10 ms of that, cold. Android gives a receiver 10 s.

### 5.2 Sizes

- **Android 12 and later:** one tree per size in `Sizes`, in one `RemoteViews` size map. The
  launcher picks the largest that fits, and picks again as the widget is resized, without the app.
- **Android 10 and 11:** the launcher reports a range (min and max width and height in dp).
  HultUI makes a landscape tree (max width × min height) and a portrait tree (min width × max
  height). It uses the same rule to choose each: the largest size in `Sizes` that fits, or the
  smallest.

**Choose by dp, never by cells** (§6.3). A 2 × 2 was 172 × 224 dp, 130 × 198 dp and 176 × 194 dp
on the three launchers.

### 5.3 Where a press goes

**A background action**, `WidgetAction.Background`, is a broadcast to the receiver. The receiver:
1. **With a HultUI application running in this process:** posts the press to the UI thread through
   `Widgets.Pressed`, held until a handler subscribes, as a notification button's press is. The app
   does its usual work and calls `Widgets.Update<T>()`.
2. **With none:** calls `GoAsync()`, then `T.OnAction(press)`. It finishes when the task ends, or
   after 8 seconds, as the notification button hook does (NOTIFICATION-BUTTONS.md §5.3). Then
   HultUI updates every placed instance of T. An exception is logged with the widget and the
   action's name.

The receiver's time handling (`GoAsync`, the 8 s cut-off, the logging) becomes one internal helper
that buttons and widgets share.

**An `Open` action** starts the app's launch activity with HultUI's extras. `HultUIActivity` reads
them where it reads a notification tap: in `OnCreate`, only on a first delivery (`IsFirstDelivery`,
NOTIFICATION-BUTTONS.md §14), and in `OnNewIntent`. It then raises `Widgets.Opened`, held until a
handler subscribes, and brings the window forward.

**Each pending intent has a data URI of its own**, `hultui-widget:<widget>/<id>/<name>/<argument>`,
so Android doesn't merge two buttons' intents. Each is immutable, except a check box's.

**A tick shows at once on Android 12 and later**: the launcher flips the `CheckBox` itself before
the app's update confirms it. Before 12 the drawn box changes when the update arrives, about 100 ms
later if the app was closed.

### 5.4 Updating

`Widgets.Update<T>()` sends HultUI's update broadcast (`org.hultui.widget.UPDATE`, with T's name)
to each widget provider in the app's package (`getInstalledProvidersForPackage`). The receiver
whose content is T updates; the others ignore it. This works from any process, and HultUI needs no
table of which receiver shows which content. `RequestPin<T>` finds T's provider among the same list.
**How it maps the provider's Java class to its .NET type is settled in the build**, with an
explicit `Name` on the receiver as the fallback.

**Every update sends the whole tree.** HultUI doesn't use partial updates, so every container is
emptied first (§6.1).

### 5.5 Colours and corners

The roles are colour resources in HultUI's package:
- **Android 12 and later:** the system's dynamic colours (`system_neutral1_*`, `system_accent1_*`).
  They follow the wallpaper and dark mode, through the launcher, with no update.
- **Android 10 and 11:** fixed light values, with `-night` values for dark mode.

Corners are `system_app_widget_background_radius` from Android 12, and 16 dp before.

**An app's own accent** comes from overriding HultUI's colour resources in its own `Resources`
(`hultui_widget_accent` and the rest, with its own `-night` and `-v31` values). Android lets an app's
resource win over a library's, so it needs no API, and it follows dark mode on every level.

### 5.6 Images

`WidgetImage.FromEncoded` is decoded on Android, scaled down to its view's size in pixels (dp ×
density), and set as a bitmap. Android refuses an update whose bitmaps add up to more than 1.5 × the
screen's bytes. It throws `IllegalArgumentException` in the app: 15.5 MB at 1080 × 2400, 20 MB on the
S25. A poster at its view's size is about 0.2 MB. HultUI logs a refusal with the widget's name and
the bytes it sent. Binder's 1 MB limit didn't apply: the launcher showed bitmaps up to 12 MB.

The cap counts the bitmaps of every tree in the size map. HultUI decodes each image once and gives
every tree the same `Bitmap`.

### 5.7 The app's part of the manifest

Each widget needs an `appwidget-provider` XML in the app's `Resources/xml`, because Android reads
it as a resource of the app's. HultUI can't make it. `docs/WIDGETS.md` gives the template that
the spike used:
- **Sizes:** `minWidth`/`minHeight`, `minResize*`/`maxResize*`, and `targetCellWidth`/`Height` (12+).
- **`resizeMode`** horizontal and vertical.
- **`widgetCategory`** `home_screen`.
- **`updatePeriodMillis`** 0. The app updates the widget when its data changes. A refresh while
  closed is the app's own job, through `JobScheduler`.
- **`initialLayout`**: HultUI's `@layout/hultui_widget_loading`.
- **`previewLayout`** (12+): the app's own static layout for the picker. The Pixel launcher's pin
  dialog shows it.
- **`description`**

**Android 10 places a pinned widget at its minimum size** and ignores `targetCell*` (§6.2). So the
smallest tree is the one an Android 10 user sees first, and it must be useful on its own.

### 5.8 What Android sets and HultUI can't change

- **One UI scales the widget** to its cell (§6.3). Text set in sp comes out smaller there than on a
  Pixel.
- **A resize starts the app's process** (§6.6).
- **The shell may not send `APPWIDGET_UPDATE`**, which Android protects. Checks send HultUI's own
  update instead (§8).
- **Android TV's launchers have no widgets.**

### 5.9 Not tried in the spike

The build checked these first. **Each worked, so no fallback was needed** (results in §13.1). The
list as it stood, each with its fallback:
- **A generic receiver base.** .NET for Android may not make a Java class for a subclass of a
  generic `BroadcastReceiver`. Fallback: a plain `HultUIWidget` base with an abstract `Content`
  property, and the receiver's `Name` set by hand.
- **Finding T's provider** for `RequestPin<T>`, from the Java class names Android lists. Fallback:
  an explicit `Name` on the receiver, which `Widgets` is told.
- **An app's colours winning over HultUI's.** Fallback: `WidgetColor` roles read from the app's
  own resources by name.
- **One `Bitmap` across the size map's trees**, sent once. Fallback: a smaller limit per image.
- **Stack, Spacer, Progress, alignment and max lines.** Each is a view method `RemoteViews` allows;
  a node that fails is left out of the first build.

## 6. What the spike found that shapes this

1. **A launcher reuses the views of a tree with the same layout** and replays the new tree's
   actions on them (`RemoteViews.reapply`). An `addView` alone appended a second set of children
   under the first, which stayed on top: the count never changed on screen. The mapper empties
   every container before filling it.
2. **Android 10 pins at the minimum size** (2 × 1 there), ignoring `targetCell*`.
3. **Sizes differ by launcher.** A 2 × 2 was 172 × 224 dp (Pixel launcher, API 35) and 130 × 198 dp
   in portrait (Pixel launcher, API 29). On One UI the launcher reports 176 × 194 dp, lays the
   tree out at that size, and draws it at 147 × 162 dp. Android 12's Pixel launcher reports each
   size twice; One UI reports one.
4. **Nesting stops at the tenth container** under the root. Android refuses it in the app when the
   update is sent, not at `addView`: on a phone with no widget placed, nothing was sent and
   nothing was refused.
5. **Images:** Android caps an update's bitmaps at 1.5 × the screen's bytes, and Binder never
   limited them. Skia in a cold receiver took 18 to 47 ms for its first image.
6. **A resize starts the app's process** for `APPWIDGET_UPDATE_OPTIONS`, even with the size map.
   At about 100 ms that's cheap.

7. **Debug installs need MSBuild's install target.** `adb install` of a Debug APK leaves the
   assemblies out (fast deployment), and CoreCLR fails to load `System.Private.CoreLib`. Use
   `dotnet build -t:Install -p:AdbTarget="-s <serial>"`, or a Release APK.

## 7. Headless

`HeadlessWidgets`, in `HultUI.Headless`, is the platform for tests, as `HeadlessNotifier` is for
notifications:
- **`Updates`:** the content types `Widgets.Update` was called for, in order.
- **`Press(WidgetPress)`:** raises `Widgets.Pressed` on the UI thread, as a background action with
  the app running.
- **`Open(WidgetPress)`:** raises `Widgets.Opened`.
- **`Map<T>(WidgetSize, androidLevel)`:** the mapper's operation list for T at that size. A test
  then sees what Android would get, including the depth check, without a device.

A test of the content alone builds it: `new TodayWidget().Build(new(160, 190))`, then looks at the
tree.

## 8. Tests and checks

**Desktop:**
- **The mapper:** for each node, each size, and Android 12 against 10, the operation list. The
  tests cover:
  - every container emptied before it's filled
  - the check box's two forms
  - the depth limit
  - the size choice before 12
  - the names
- **`Widgets`:** with no platform, nothing happens and `RequestPin` is false.
- **`HeadlessWidgets`:** presses and opens are held until a handler subscribes, and arrive on the
  UI thread.

**Android:** the checklist app's widget, with a script grown from the spike's `widget-check.ps1`.
It:
- **adds the widget** through the launcher's pin dialog. The button reads "Add to home screen"
  (Pixel, 12+), "Add automatically" (Pixel, 10) or "Add" (One UI). On One UI it waits 5 s before
  the first tap, because One UI dropped a tap made sooner.
- **finds the widget's home page.**
- **presses it in the launcher** with uiautomator.
- **times cold and warm updates**, through the app's own update action.
- **puts the device's night mode back** after its dark and light screenshots.

Its checks:
- A tick with the process gone: the item is done in the file, and the reminder is cancelled.
- A tick with the app open: the app's screen changes at once.
- Done in the shade with the process gone: the widget ticks it.
- A tap that opens the app, and the app sees which item.
- Each size's tree on screen, and the smallest on Android 10.

Run on the API 35 and API 29 emulators, the S25 and the Tab S4.

## 9. What Organizer would change

Organizer isn't edited here. Its own session would, once this is merged:
1. **`TodayWidget : WidgetContent` in Organizer.App** builds from the saved data: the first task,
   today's habits with ticks, and "In bed now" in the evening, in two or three sizes.
2. **After every change**, next to the re-plan, `Widgets.Update<TodayWidget>()`.
3. **The Android head** gets the receiver (one line), `Resources/xml/today_widget.xml` and a
   preview layout.
4. **`Widgets.Pressed`** runs what the notification buttons run (NOTIFICATION-BUTTONS.md §10): a
   habit's log, a task's completion, `LogBedtime`. **`OnAction`** runs the same with the app
   closed. It has the same question about writing to the store from a receiver that the buttons
   note's §10.3 raises.
5. **Settings** get "Add to home screen", through `Widgets.RequestPin<TodayWidget>()`.
6. **Tests:** the widget's tree for a day's data in Organizer.App.Tests, and `HeadlessWidgets.Press`.

## 10. Not covered by this note

- **Scrolling lists** (`RemoteCollectionItems` from 12, a `RemoteViewsService` before). The first
  build shows as many rows as the size holds.
- **A configuration activity** (per-widget settings), and **different content per instance**.
  Every instance of a widget shows the same tree.
- **Generated previews** (`setWidgetPreview`, Android 15), which HultUI could make from the same
  tree.
- **Per-node custom colours.** Roles only, plus an app-wide override (§5.5).
- **Animations, lock-screen widgets, Android TV.**
- **Desktop widgets.** The Windows widgets board needs a packaged app with a widget provider in
  its own format; Linux desktops have no common widget host.
- **The look HultUI draws** (§2), except an image inside the widget.

## 11. Size

About **fourteen days**:
- **The content, `Widgets`, the mapper and their tests:** about three days.
- **The Android layer:** about five days:
  - the receiver
  - the layouts and colour resources
  - the size map and the pre-12 pair
  - presses, sharing the hook helper
  - images
  - updating and pinning
- **The checklist app:** about four and a half days. Its notification half moved here from Part A,
  plus its widget, the script, and the four devices.
- **Docs:** about one day: `docs/WIDGETS.md`, with the manifest template.
- **Organizer's hand-over (§9):** about half a day.

## 12. Questions for the user

Answered on 2026-12-13: the recommendation on each.

1. **Native views (§2).** Android's own views in the phone's colours, with images HultUI may draw
   (recommended: the spike showed it works on both launchers)? Or the app's own look, drawn by
   HultUI as one picture?
2. **Where it lives (§3).** Split as notifications are: the content in `HultUI.Core`, `Widgets` and
   the mapper in `HultUI`, the fake in `HultUI.Headless`, the Android layer in
   `HultUI.Platform.Android` (recommended: one pattern, no new package)? Or a package of its own,
   as the TalkBack bridge is?
3. **Sizes (§5.2).** The app lists a few sizes and Android picks among them (recommended: resizing
   needs no app work)? Or HultUI builds for the launcher's exact sizes after every resize?
4. **Background actions (§5.3).** With the app running, `Widgets.Pressed` on the UI thread; with it
   closed, `OnAction` in the receiver, then HultUI updates the widget (recommended: as notification
   buttons do)? Or always `OnAction`, even with the app running?
5. **Colours (§5.5).** Roles only, with an app's accent from overriding HultUI's colour resources
   (recommended: no API, and it follows dark mode on every level)? Or a `WidgetColor.Custom(light,
   dark)` per node in the first build?
6. **The first build's scope (§10).** Without scrolling lists, configuration, per-instance content
   and generated previews (recommended)?
7. **Names:**
   - `WidgetContent`, `WidgetNode`, `WidgetSize`
   - `Widget.Column` / `Row` / `Stack` / `Text` / `Button` / `Check` / `Image` / `Progress` /
     `Spacer`
   - `WidgetAction.Background` / `Open`, `WidgetPress`
   - `WidgetColor`, `WidgetTextStyle`, `WidgetImage`, `WidgetImageSize`, `WidgetAlign`
   - `Widgets.Update` / `RequestPin` / `Pressed` / `Opened`
   - `HultUIWidget<T>`, `HeadlessWidgets`

## 13. What the build found (2026-12-13)

Built as §3 to §8 say, except where §13.2 says otherwise. The files:
- **Content:** `src/HultUI.Core/Widgets/` (`WidgetContent`, `WidgetNode`, `Widget`).
- **Mapper and `Widgets`:** `src/HultUI/WidgetMapper.cs`, `src/HultUI/Widgets.cs`.
- **Headless:** `src/HultUI.Headless/HeadlessWidgets.cs`.
- **Android:** `src/HultUI.Platform.Android/AndroidWidgets.cs` (`HultUIWidget<T>`), `ReceiverWork.cs`
  (shared with the notification buttons), and 33 layouts, 4 drawables and the colour resources
  under `Resources/`.
- **Tests:** `tests/HultUI.Core.Tests/Widgets/WidgetTests.cs` (11),
  `tests/HultUI.Headless.Tests/WidgetMapperTests.cs` and `WidgetsTests.cs` (30 with theory cases).
- **The spike's widget:** `spikes/AndroidHello/ChecklistWidget.cs`, three sizes, every kind of node.
  Its sizes are 110 × 65, 120 × 110 and 120 × 235 dp (§13.4).

### 13.1 The calls §5.9 listed

- **A generic receiver base works.** .NET for Android makes a Java class for the generic base, and
  `OnReceive` there runs with `T` resolved. `HultUIWidget<T>` is the design's base, with no `Name`
  needed.
- **Finding T's provider works** with no `Name`. HultUI lists the package's providers and asks the
  runtime's type manager for each class's .NET type
  (`JniRuntime.CurrentRuntime.TypeManager.GetType`), then looks for `HultUIWidget<T>` in its base
  types. It worked for generated (`crc64…`) names and explicit ones, in Debug and in Release
  (trimmed).
- **An app's colour wins over HultUI's only with the same qualifiers.** Android picks a resource by
  its configuration first, and the app's beats the library's only within one. The spike's rose
  accent in `values-v31` showed on API 35. In dark mode HultUI's `values-night-v31` accent showed,
  because the spike didn't override that one. So an app overrides each of `values`,
  `values-night`, `values-v31` and `values-night-v31` that it wants to change. `docs/WIDGETS.md`
  says so.
- **One `Bitmap` across the size map counts once.** On the API 35 emulator (cap 15,552,000 bytes):
  three trees sharing a 1448 px bitmap (12.6 MB) were taken, and three copies (37.7 MB) refused.
- **Stack, Spacer, Progress, alignment and max lines** all render on API 35 and API 29, light and
  dark.

### 13.2 Where the build differs from the note

- **`Widgets.Update<T>()` updates directly**, with no broadcast (§5.4). It builds T's trees in the
  calling process and calls `updateAppWidget` for each placed instance. That's simpler and works
  from any of the app's processes, as the broadcast would have.
- **A press runs `OnAction` when nothing subscribes to `Widgets.Pressed`**, even with the app
  running (§5.3). The note held the press until a handler subscribed. But an app that never
  subscribes, or doesn't yet, would hold it for ever and the widget wouldn't change. Now: with a
  running app and a handler, `Widgets.Pressed`; otherwise `OnAction`, then an update.
- **The pending intents' data URIs** are `hultui-widget://press/<name>?a=<argument>&c=<0|1>` for a
  background action and `hultui-widget://open/<name>?a=<argument>&w=<content type>` for an open
  (§5.3). A background press is an explicit broadcast to the widget's own receiver, so the
  receiver's class tells widgets apart. The widget id isn't needed, because every instance shows the
  same tree.
- **An aligned stack puts each child in a cell** (`hultui_widget_stack_cell`, a `LinearLayout` as big
  as the stack) and sets the cell's gravity. A `FrameLayout`'s children can't be placed from
  code, and a `RelativeLayout`'s gravity moves all the children as one group. The emulator showed
  that: a caption stayed in a poster's corner. The cell is one more level, so an aligned stack
  counts twice toward the nine.
- **Containers have three fit variants**: plain (fills the width, wraps the height), `_wrap` (inside
  a row) and `_fill` (the root's child). A button and a check box have an 8 dp margin at the end, so
  a row of them doesn't touch.
- **`IWidgetPlatform.Update` takes a factory** (`Func<WidgetContent>`), so the platform makes the
  content only when there are instances to build for.
- **Whether the receiver is exported is the app's choice.** The checks keep the spike's receiver
  exported, because the shell couldn't reach an unexported one with `am broadcast -n`, even in a
  Debug build (API 35 emulator). It still got the launcher's updates and its own pending intents.
- **After a press on a drawn check box, the screen reader says the box's new text** (added
  2026-12-17). The Tab S4 found that it said nothing after a double tap (plan 22 §4, item 6). The
  update replaces the row it had focused. Android before 12 can't keep a row across updates:
  `addView` inflates a new child each time, and children with a stable id came in 12. So a press
  remembers the box's action. The next update of that content, within 10 seconds, finds the box in
  its new tree and sends its description ("Walk, ticked") as an accessibility announcement, if a
  screen reader is on. Android dispatches an announcement from any app, in front or not. From 12
  the launcher flips a real check box, which the screen reader hears itself. On the Tab S4, One UI
  2's Voice Assistant said "21:00 Read, ticked" after a double tap with the checklist app closed,
  and "12:30 Walk, ticked" with it running. Each came about 20 ms after the app's update.

### 13.3 What the emulators showed

On the API 35 emulator (Pixel launcher, size map), Debug and Release:
- **Pinning through `Widgets.RequestPin`**: found the provider, showed the dialog, and drew the
  first tree 51 ms after "Add to home screen".
- **Presses:**
  - +1 with the app running and not listening: `OnAction`, then an update in 6 ms
  - with the process gone: `OnAction` cold, then an update in 98 ms (Debug) or 21 ms (Release, a
    tick)
  - with the "widgets" sample listening: `Widgets.Pressed` on the UI thread, then the app's update
    in 7 ms
  - a tick: `Checked` true, read from `RemoteViews.ExtraChecked`
- **Opening:** a tap on the title opened the app and raised `Widgets.Opened`, with the app running
  and with it closed. Cold, the press was held until the app's handler subscribed.

On the API 29 emulator (Pixel launcher, the portrait and landscape pair), Debug:
- **"Add automatically"** placed it at 2 × 1, which showed the smallest tree.
- **A resize** to 2 × 3 made Android send the new range. HultUI built both trees again (35 ms), and
  the launcher showed the large one.
- **The drawn check box** ticked and unticked. The press carried `c=1` or `c=0`, and TalkBack's text
  became "Read, ticked" or "Read, not ticked".
- **+1, a tick and an open with the process gone** all worked, through `OnAction` and a held
  `Widgets.Opened`.
- **The `values-v31` accent wasn't used**, as expected: Android 10 took HultUI's own blue.

On the S25 (One UI, Android 17), Release:
- **"Add" in One UI's dialog** placed it at 2 × 2, which One UI reports as 176 × 194 dp. The first
  tree took 21 ms.
- **Presses:**
  - +1 with the app running and not listening: `OnAction`, then an update in 7 ms
  - +1 and a tick with the process gone: `OnAction` cold, then an update in 38 to 40 ms
  - with the "widgets" sample listening: `Widgets.Pressed` on the UI thread, then the app's update
    in 11 ms
- **Opening:** a tap on the title with the process gone started the app, which came to the front
  and got `Widgets.Opened`.
- **A resize** to 2 × 3 showed the large tree from the size map, with no call to the app.
- **Light and dark** followed the phone's mode with no update, and the `values-v31` accent showed in
  light mode.
- **An aligned stack** centred its caption on the picture.

Three traps:
- **Android 15 masks a stopped app's widgets** with its icon after a reinstall, until the app is
  started once. A check starts the app before it looks at the widget.
- **`am force-stop` puts the app in the stopped state**, so no broadcast reaches it, presses
  included. A check closes the app with `am kill` after pressing Home.
- **Android rebuilds an activity from its task's first intent.** After the process ended, a launch
  brought the old task back with the switches it was first started with. The new intent still
  arrived, so `Widgets.Opened` was raised. A check that needs a fresh start uses
  `am start --activity-clear-task`.

### 13.4 A size must hold its tree

The app's `Sizes` say how much room each tree needs, and Android shows the largest that fits.
HultUI can't measure a `RemoteViews` tree, so it trusts them. A tree taller than its size is cut
off at the bottom. The spike's large tree claimed 120 × 190 dp but needed about 233 dp on One UI
(221 dp on the Pixel launcher, whose text is a little shorter). One UI's 2 × 2 is 194 dp tall, so
it chose that tree and cut off its last row.

Heights measured on One UI, for an app sizing its trees:
- the root's padding: 24 dp (12 dp top and bottom)
- a title line: 22 dp; a body line: 19 dp
- a button, or a check box with its label: 40 dp
- a thumbnail: 48 dp

`docs/WIDGETS.md` gives these, and tells apps to check each tree on One UI. A headless check of
a tree's height against its size could find this in a test. It would be new API, so it waits for
a decision.
