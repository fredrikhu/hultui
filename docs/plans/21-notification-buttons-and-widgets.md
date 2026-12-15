# Notification buttons and home-screen widgets

**Status (2026-12-13): notification buttons built** (`docs/design/NOTIFICATION-BUTTONS.md`, its
§14 says what was checked), merged in PR #64. **Widgets
spike run on the emulators** (§3.4 step 1; `spikes/AndroidHello/README.md`, "Home-screen widgets"):
the native-views design works on the Pixel launcher and One UI (S25); the Tab S4 isn't measured.
**Widgets design note approved** (`docs/design/WIDGETS.md`), and **the widgets built** (§3.4
steps 3 and 4): checked on the API 35 and API 29 emulators and the S25 through the spike's
`ChecklistWidget`; WIDGETS.md §13 says what the build found (merged in PR #65). **The checklist app built**
(§4.2, §3.4 step 5; `samples/HultUI.Samples.Checklist/README.md`): its 40 device checks pass on the
API 35 and API 29 emulators and the S25 (merged in PR #66). **The app guide written**
(`docs/WIDGETS.md`, step 6). Left: the Tab S4 and Organizer's hand-over (step 7). The Tab S4 and
the other checks that need real devices are in plan 22
(`docs/plans/22-device-checks-notifications-widgets.md`). Two Android features:
- **Buttons on system notifications**, the ones in the shade you pull down from the top
  ("Snooze", "Mark done", "Pause"). Not Android's `Toast` pop-ups, which have no buttons, and not
  HultUI's in-app `ToastHost`.
- **Home-screen widgets**: an app's live view on the launcher's home screen, with taps and
  buttons.

Each adds public API, so each gets a design note the user OKs before it is built (plan 20 §6,
decision 4). This plan says what the notes must settle, the order, and the size.

**The user's answers so far (2026-12-13):**
- **Not media controls.**
- **Development runs on test apps of HultUI's own** (§4), not on a real app.
- **Organizer is the real user** (`..\organizer`, its own repository, with its own session). It is
  read here for its needs (§4.3) and never edited from this repository.

## 1. What exists today

- **`Notifications.Default`** (docs/design/NOTIFICATIONS.md, PR #59, 387fbe58): show, schedule,
  cancel by tag, permission, and `Activated(tag)` for a tap on the body. Windows (raw WinRT
  toasts plus a COM activator), Linux (D-Bus), Android (`AndroidNotifier`, `NotificationStore`,
  `AlarmReceiver`, `RestoreReceiver`, `HultUIInitializer`). §9 of that note left buttons out.
- **The one button in the repo is app code**: Aperture's `DownloadService` builds its own
  notification with a Pause action (`Notification.Action`, a service intent). It doesn't go
  through `INotifier`.
- **Organizer already runs on `INotifier`.** In this repository only
  `samples/HultUI.Samples.Notifications` calls it. Organizer, in its own repository, schedules its
  reminders through it:
  - `NotifierReminders` schedules each planned nudge with its key as the tag.
  - `OrganizerApplication` sets `AndroidNotifications.BeforeShowing` to drop a reminder that no
    longer applies.
  - `Activated` opens the nudge's page.
  - A tap on the bedtime notification logs that moment as the night's bedtime. That is a button's
    job done by opening the app.
- **No widget code anywhere.** HultUI draws with Skia into SDL's surface; a launcher can't host
  that surface. A widget is a `RemoteViews` tree of plain Android views that the launcher
  inflates in its own process.
- **`HultUI.Platform.Android`** already ships resources (`Resources/drawable`), Java source, and
  receivers and a provider that .NET merges into every app's manifest (NOTIFICATIONS.md §12,
  item 8). It uses no AndroidX, and this plan adds none.

## 2. Part A: buttons on notifications

**The design note is `docs/design/NOTIFICATION-BUTTONS.md`**, approved by the user on
2026-12-13 with every recommendation taken. It settles this section's points. Where they differ, the note wins: `OpensApp` defaults to
false, `Dismisses` is gone (every press removes the notification, as Windows forces), and the
hook is `ButtonPressedWhileClosed`, called only when no app runs in the process.

### 2.1 The API (first sketch; the note has the current one)

```csharp
public sealed record SystemNotification(string Tag, string Title, string Body)
{
    /// <summary>At most three: Android's limit, kept everywhere.</summary>
    public IReadOnlyList<NotificationButton> Buttons { get; init; } = [];
}

public sealed record NotificationButton(string Id, string Label)
{
    /// <summary>True: the press opens the app, then raises ButtonPressed there.
    /// False: the press runs without opening the app (§2.3).</summary>
    public bool OpensApp { get; init; } = true;

    /// <summary>The press also removes the notification. Android doesn't do that by itself.</summary>
    public bool Dismisses { get; init; } = true;

    /// <summary>Android 12 and later: the phone asks to be unlocked first, when locked.</summary>
    public bool NeedsUnlock { get; init; }
}

public interface INotifier
{
    // … as today, plus:
    /// <summary>A button was pressed: its tag and id, on HultUI's UI thread. Held until a handler
    /// subscribes, as Activated is.</summary>
    event Action<NotificationButtonPress>? ButtonPressed;
}

public sealed record NotificationButtonPress(string Tag, string ButtonId);
```

**Rules for all platforms**, added to `NotifierBase` so they are tested once:
- **At most three buttons.** Android shows three. Windows takes five; Linux servers vary.
- **A button id is at most 32 characters**, unique within its notification. The id `default` is
  refused, because Linux uses that key for the body.
- **`Activated` stays the body tap.** A new event, not a change to `Activated`, so the existing
  handlers keep working. The other shape is `Activated(NotificationClick)` with a nullable button
  id, which breaks the sample and Organizer's handler (question 1).
- **Scheduled notifications keep their buttons.** That changes Android's JSON list and the Windows
  scheduled toast's XML.

### 2.2 Per platform

| | Foreground button (`OpensApp`) | Background button | Work |
|---|---|---|---|
| **Android** | An activity `PendingIntent`, as the body tap uses, with the tag and button id as extras and a data URI per (tag, button). It has to be an activity intent: from Android 12, a receiver can't start an activity after a notification tap (the "trampoline" rule). | A broadcast to a new `org.hultui.notifications.ButtonReceiver` (fixed Java name, not exported). §2.3 says what it runs. | Most |
| **Windows** | `<actions><action content="…" arguments="…" activationType="foreground"/>`. The arguments carry the button id and the tag; COM's `Activate` gets them, as it gets the body's `launch` argument today. | `activationType="background"`. An unpackaged app has no background task, so COM starts the exe if it is closed, and the app's window opens (question 3). | Small |
| **Linux** | Action keys after `default` in the `Notify` actions array; `ActionInvoked(id, key)` maps back to (tag, button). Only while the app runs, as with body clicks. Only when the server lists `actions`. | Same as foreground: the app is running or the press reaches nothing. | Small |
| **Headless** | `HeadlessNotifier.Press(tag, buttonId)`, raised on the session's UI thread. | Same. | Small |

**Windows encoding:** the body's `launch` argument stays the raw tag, so toasts scheduled by
today's build still work after an update. A button's argument gets a reserved prefix, such as
`hultui-button:<id>:<tag>`; a tag that starts with that prefix throws.

### 2.3 Background buttons on Android: the hard part

A "Mark done" or "Snooze" press should not open the app. Android delivers it to a receiver, in a
process that may have no activity and no `HultUI.Application`, so there is no UI thread to raise
`ButtonPressed` on. The receiver:
1. **Removes the notification** when `Dismisses` is set.
2. **App running in this process:** posts `ButtonPressed` to the UI thread, as a tap does.
3. **App not running:** calls a hook that the app sets in its `[Application]` subclass, as
   `AndroidNotifications.BeforeShowing` is set today:
   ```csharp
   public static Func<Context, NotificationButtonPress, Task>? ButtonPressedWhileClosed { get; set; }
   ```
   The receiver holds the broadcast open with `GoAsync()` and waits for the task. Android ends a
   receiver after about 10 s, so the design note sets a cut-off below that. A hook that needs the
   network or more time starts a job (`JobScheduler`, a platform API) instead.
4. **No hook set:** the press is logged as dropped. Android 12 and later don't let the receiver
   open the app instead.

The alternative is **no background buttons on Android**: every button opens the app. That's
simpler and fits Windows and Linux better, but loses the main reason buttons exist on a phone
(question 2).

### 2.4 Tests and checks

- **`NotificationTests`** on the fake: the button limit, the id rules, a press raised on the UI
  thread, a press held until a handler subscribes, and buttons kept on a scheduled notification.
- **`WindowsNotifierTests`:** the toast XML's `<actions>` and escaping, and a button press through
  `CoCreateInstance` plus `Activate`, as the body click test does now.
- **`LinuxNotifierTests`:** the actions array, and `ActionInvoked` with a button key, on the
  private bus.
- **Android:** extend `samples/…/scripts/android-check.ps1` on the API 35 and API 29 emulators:
  - a foreground press with the app closed and with it running
  - a background press with the process gone, which runs the hook, seen in logcat
  - a scheduled notification's buttons after a reboot
  - a locked-screen press with `NeedsUnlock`

  Press with `uiautomator dump` plus the button's bounds. The S25 is checked by hand.
- **The test apps** (§4): the Notifications sample for each platform's buttons, and the
  checklist app for a background press with the app closed.

### 2.5 Size

About **seven days**: the API, rules and fake (1); Windows (1); Linux (0.5); Android, including
the receiver, the hook, the list's new fields and the emulator runs (2.5); the Notifications
sample, the checklist app's notification half (§4) and the docs (2).

## 3. Part B: home-screen widgets

### 3.1 The choice: native views or a HultUI-drawn picture

| | **A. Native views** (recommended) | **B. A picture HultUI draws** |
|---|---|---|
| How | A small C# vocabulary (column, row, stack, text, image, button, check box, progress) mapped to `RemoteViews` built from a few layout XMLs in `HultUI.Platform.Android`. Jetpack Glance does the same for Compose. | The widget is laid out and drawn with HultUI elements into a Skia raster bitmap in the receiver's process. One `ImageView`, with click areas placed over it. |
| Looks like | The launcher's other widgets. Follows the phone's colours (Material You, Android 12+) and dark mode by itself. | The app, exactly. |
| Sizes | The launcher lays it out. Android 12+ picks among layouts by size. | The launcher reports only a range of sizes, so the picture is scaled or letterboxed. Every size, theme, wallpaper colour or font-size change needs a new picture. |
| Text and TalkBack | Real text views: crisp, font size follows settings, TalkBack reads each item. | One picture: TalkBack hears only its description. |
| Buttons | A `PendingIntent` per view; real check boxes from Android 12. | Click areas: placed by code only from Android 12, so on the Tab S4 (Android 10) one tap area for the whole widget. |
| Cost per update | Build a small tree. | Start Skia, load fonts, lay out and draw. A bitmap that big also risks Binder's 1 MB transaction limit. |
| Reuse | A new vocabulary: HultUI's own elements don't carry over. | The app's own elements. |

**Recommended: A**, with images (posters, charts) as bitmaps inside it. HultUI can draw a chart
into a bitmap with Skia where an app needs one, so B's one strength stays available for a single
image without becoming the whole widget.

### 3.2 Shape of the API (for the design note)

The content model is plain `net11.0`, so an app's shared core (Organizer.App, the checklist test
app's core) can build and test its widget headless. The Android layer replays it onto
`RemoteViews`. That's the TalkBack bridge's split: a mapper tested on the desktop, plus a thin
Android layer (TALKBACK.md).

```csharp
// net11.0: the content, and the mapping to a list of RemoteViews operations
var content = Widget.Column(
        Widget.Text("Today").Style(WidgetText.Title),
        Widget.Column(items.Take(size.Rows - 1).Select(item =>
            Widget.Check(item.Title, item.Done, WidgetAction.InBackground("toggle", item.Id)))))
    .Padding(12).Background(WidgetColor.Surface)
    .OnTap(WidgetAction.Open("today"));

// net11.0-android, in the app's Android head
[BroadcastReceiver(Label = "Today", Exported = true)]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/today_widget")]
public sealed class TodayWidget : HultUIWidget
{
    // From what the app saved, never the network: a receiver has seconds.
    protected override WidgetNode Build(Context context, WidgetSize size) => …;
    // A background action, as a background notification button is (§2.3).
    protected override Task OnAction(Context context, WidgetAction action, int widgetId) => …;
}

// From the running app, when its data changes:
Widgets.Update<TodayWidget>(context);
```

A foreground action opens the app and raises a `Widgets.Opened(action)` event on the UI thread,
held until a handler subscribes, as notification taps are.

### 3.3 What the design note must settle

- **The vocabulary.** What `RemoteViews` allows: `FrameLayout`, `LinearLayout`, `TextView`,
  `ImageView`, `Button`, `ProgressBar`, and from Android 12 `CheckBox` and `Switch`. Views can't be
  made in code, so HultUI ships one layout XML per kind and nests them with `addView`. Properties
  a layout can't change from code (weights, ellipsizing) become layout variants. `RemoteViews`
  limits how deep views nest; the mapper checks.
- **Colours.** Named roles (`Surface`, `OnSurface`, `Accent`, `OnAccent`, `Muted`) as colour
  resources in the package: Android 12+ maps them to the system's dynamic colours, and Android 10
  and 11 to fixed light and `-night` values. A resource, not a colour number, lets the launcher
  follow dark mode and the wallpaper without a new update. The app's own accent is an option
  (question 5).
- **Sizes.** Android 12+: one tree per size the launcher lists (`OPTION_APPWIDGET_SIZES`), in one
  `RemoteViews` map. Android 10 and 11: a portrait tree and a landscape tree, from the min and max
  sizes in `OnAppWidgetOptionsChanged`. `WidgetSize` gives the app DIP and grid cells.
- **Data when the app is closed.** The app saves a snapshot when its data changes (the running app
  calls `Widgets.Update`), and `Build` reads it. A periodic refresh while closed is the app's own
  job through `JobScheduler`, with a network condition. `updatePeriodMillis` fires at most every
  30 minutes, so it isn't the main path.
- **Images.** Downscaled to the cell size before they go in, because bitmaps travel through Binder.
  If posters still hit the limit, the other route is a content URI that the launcher reads from
  a provider in the package.
- **Lists.** A scrolling list needs `RemoteViewsService` on Android 10 and 11, or
  `RemoteCollectionItems` from 12. Recommended for the first build: **no scrolling**, just as many
  rows as the size holds. Scrolling lists come later.
- **The manifest's part.** Each widget needs its `appwidget-provider` XML in the app's
  `Resources/xml` (sizes, resize mode, description, preview), because Android reads it as a
  resource. HultUI's docs give a template. The preview: a PNG before Android 12, a layout from 12,
  and a generated preview from Android 15 (`setWidgetPreview`), which HultUI can make from the
  same tree.
- **Pinning.** `Widgets.RequestPin<T>()` (`requestPinAppWidget`, Android 8+) for an "Add to home
  screen" button in the app.
- **Out of the first build:** a configuration activity (per-widget settings), several instances
  with different content, scrolling lists, and Android TV, whose launchers have no widgets.

### 3.4 Steps

1. **Spike (about 2 days)** in `spikes/AndroidHello`, before the note. One widget, hand-built in
   C#: nested `addView` trees, a button, a poster bitmap, Android 12 sizes. Measure:
   - the cold time from the update broadcast to `updateAppWidget`, with CoreCLR starting in a
     process with no activity, on the Tab S4 (the slowest device) and the S25
   - the bitmap size at which Binder fails
   - how One UI's launcher (S25, Tab S4) and the Pixel launcher (emulator) differ

   The report decides whether the note goes ahead as written. **Run 2026-12-13 on the API 35 and
   API 29 emulators and the S25:** it goes ahead, with six changes. They cover:
   - emptying a container before adding to it
   - choosing a tree by dp (One UI also scales the widget by about 0.83)
   - Android 10 pinning at the minimum size
   - a resize starting the process
   - the shell not being allowed to send updates
   - colours confirmed

   Cold update in Release, after the process started:
   - 93 ms on API 35
   - 74 ms on API 29
   - 115 ms on the S25

   Android caps bitmaps at 1.5 × the screen's bytes, and Binder never limited them. Nesting stops
   at ten containers. The Tab S4 is still to run.
2. **Design note `docs/design/WIDGETS.md` (about 1 day).** The user OKs it. **Drafted
   2026-12-13** with the spike's changes, and **approved** the same day: the recommendation on each
   of its §12 questions.
3. **The model and the mapper (about 3 days):** `net11.0`, with tests that the operation list is
   right for each node, size and Android level, as the TalkBack mapper's tests do. **Built
   2026-12-13.**
4. **The Android layer (about 5 days):** `HultUIWidget`, the layout XMLs and colour resources,
   sizes, actions (foreground and background, sharing the hook from §2.3), images, `Widgets.Update`
   and `RequestPin`. **Built 2026-12-13**, checked on the API 35 and API 29 emulators (Debug and
   Release) with the spike's `ChecklistWidget`. The notification buttons' check passed again after
   the hook moved into the shared helper. **Checked on the S25** the same day (Release): pinning,
presses with the app closed, running and listening, opening, a resize, light and dark. The Tab S4
comes with step 5.
5. **The checklist app's widget and device checks (about 3 days, §4.2):** the API 35 and API 29
   emulators, the S25 and the Tab S4. A script puts the widget on the home screen through
   `RequestPin` and a tap on the system's Add dialog. `uiautomator dump` reads the widget's text
   views in the launcher's tree, so the checks can assert on text. **Built 2026-12-13**
   (`samples/HultUI.Samples.Checklist/scripts/android-check.ps1`): all 40 checks pass on the API 35
   and API 29 emulators and the S25 (Debug). The Tab S4 isn't checked.
6. **Docs (about 1 day):** `docs/WIDGETS.md`, an app's guide, with the manifest template.
   **Written 2026-12-13.**
7. **Organizer's hand-over (about half a day):** what Organizer would change, as NOTIFICATIONS.md
   §8 was. Organizer's own session builds its widget.

About **three and a half weeks** in all.

## 4. Test apps, and what Organizer needs

Both features are built and checked on two test apps of HultUI's own. Neither touches Organizer.

### 4.1 The Notifications sample, extended

`samples/HultUI.Samples.Notifications` already has a button for each call, a `--run` mode that
scripts drive, and checks for Windows (`windows-check.ps1`) and Android (`android-check.ps1`,
through `spikes/AndroidHello -e sample notifications`). It gets:
- a "Show with buttons" button, and a log line for each press
- `--run` words for buttons
- press steps in both scripts

It covers each platform's buttons: the rules, Windows' COM path, Linux's actions, and Android's
foreground and background presses.

### 4.2 A new checklist app

`samples/HultUI.Samples.Checklist` is Organizer in miniature, with no server. **Built 2026-12-13**;
its README says what is where and how each check ran.
- **A list of items**, each with an optional time, kept in a file in the app's data folder. A
  process with no activity reads and writes the same file, as Organizer's receivers do.
- **A reminder for each timed item**, with buttons: Done and "Snooze 10 min" in the background,
  and Open.
- **A "Today" widget**: the items with ticks, and a tap opens the app. Two sizes.
- **A desktop head** (Windows, Linux) for the notification half, and **an Android head with its
  own package id** (`org.hultui.samples.checklist`). It installs beside Organizer and Aperture on
  the S25, and the widget picker lists it under its own name.
- **A `net11.0` core** with headless tests: `HeadlessNotifier.Press` and the widget's tree.

**Why a new app.** A widget needs its receiver and an XML resource in the app's own manifest.
`spikes/AndroidHello` hosts many samples under one package, and `HultUI.Samples.TodoList` keeps
nothing on disk and has no times.

**The checks that need both features at once:**
- Done in the shade with the process gone: the item is done in the file, the widget ticks it, and
  the app shows it at the next open.
- A tick on the widget with the process gone: that item's reminder is cancelled.
- Both with the app open: the app's screen changes at once.

It was built after both features, in one go: Part A's notification checks ran through
`spikes/AndroidHello` instead.

### 4.3 What Organizer would use (its session decides)

From Organizer's `NudgePlanner` keys and pages, the buttons that fit:

| Nudge (tag) | Buttons | How they run |
|---|---|---|
| Task due (`task:{id}:{date}`), and a snoozed one | Done, Snooze | Background. Organizer already has `TaskItem.SnoozedUntil` and plans a snoozed reminder from it. |
| Habit cue (`habit:{id}:{day}`) | Done, Skip today | Background |
| Bedtime (`bed:{id}:{night}`) | In bed now | Background: logs the moment of the press, which the body tap does today by opening the app |
| Morning digest, evening check-in, weekly review | None | The tap opens the page, as now |

**What a background press needs on Organizer's side**, which is Organizer's work, not HultUI's:
- **A write with the app closed.** `AndroidReminders.OpenStore` opens the saved data read-only
  today ("nothing here talks to the server"). A press would change the data there, keep the change
  for the next sync, and re-plan.
- **The same change with the app open:** `ButtonPressed` on the UI thread, through the same path
  as a tick on Today.
- **The widget.** "Today" fits: the first task, today's habits with ticks, and tonight's "In bed
  now". After every change, `Widgets.Update`.
- **On the desktop**, the toasts get the same buttons. A background press with the app closed
  opens it there (question 3).

## 5. Order

1. **Notification buttons:** the design note (`docs/design/NOTIFICATION-BUTTONS.md`), then the build, with the
   Notifications sample extended and the checklist app's notification half. It's smaller, it
   extends code that already runs, and §2.3's background hook is reused by widget actions.
   **Built 2026-12-13**, with the hook checked through `spikes/AndroidHello`; the checklist app
   moved to step 2.
2. **Widgets:** the spike, then the note, then the build, with the checklist app's widget.
3. **Organizer adopts each in its own session**, from a hand-over section that this repository
   writes.

## 6. Questions for the user

Answered on 2026-12-13: not media controls; test apps for development; Organizer is the real
user. Still open:
1. **The event:** a new `ButtonPressed` event (recommended), or change `Activated` to carry an
   optional button id (a breaking change, and Organizer's `OnNotificationClicked` would change)?
2. **Background buttons on Android:** the `[Application]` hook (recommended), or every button opens
   the app? Organizer's Done, Snooze and In bed now are background presses.
3. **Windows, background press with the app closed:** the app opens as usual for now
   (recommended), or HultUI learns to start an app without its window (more work)?
4. **Replies** (a text field in the notification): later (recommended), or in this round?
5. **The widget's look:** native views in the phone's own colours (recommended), with the app's
   accent as an option? Or the app's own look, drawn by HultUI (§3.1, B)?
6. **Spike first** for widgets (recommended), or straight to the note?
7. **The test apps:** the Notifications sample extended plus a new checklist app (recommended), or
   the checklist app alone?
