# TalkBack bridge — design note

**Status (2026-11-26): approved by the user, all four recommendations in §6 taken. Built the same
day, and checked with TalkBack on the emulator; §8 and §9 say what is built, what the emulator
showed, and what is left; §10 is the TextInput decision, taken and built.** It adds no public API. Plan 20, phase 6 (`docs/plans/20-mobile-support.md` §2.9). Required
before any Android release beyond the user's own devices: the desktop apps hold that bar
(`docs/ACCESSIBILITY-PLAN.md`).

## 1. Today

- **The tree is platform-neutral.** Each frame that changed something builds or patches an
  `AccessibilityNode` snapshot, diffs it (`TreeDiff`), and hands the bridge the changes
  (`IAccessibilityBridge`: `ApplyChanges`, `NotifyFocusChanged`, `NotifyChangesApplied`,
  property changes made in place, `Announce`). Snapshots are immutable, so another thread may read
  them.
- **Two bridges**, UIA (`HultUI.Platform.Accessibility.Windows`) and AT-SPI
  (`HultUI.Platform.Accessibility.Linux`), about 8,200 lines together.
  `AccessibilityBridgeFactory` (`src/HultUI/AccessibilityBridgeFactory.cs`) gives the Null bridge
  on any other OS, so on Android TalkBack sees one opaque surface today.
- **Actions from assistive technology** arrive on its own thread and are queued on the
  `AccessibilityActionRouter`, which the frame drains on the UI thread. On Android the provider
  runs on Android's main thread, which is not HultUI's UI thread (SDL's), so the same router
  serves it unchanged.
- **Thirty-four roles** (`AccessibilityRole`), from `Button` to `ScrollBar`, plus states, values,
  ranges, text and selection, collection counts for lists whose items are served on demand, and
  live announcements.
- **Owner slots.** An `ElementId` is a `ulong` that packs an owner slot
  (`AccessibleOwnerSlots.cs`). Android's virtual view IDs are `int`s.

## 2. The shape: one virtual view per node, on SDL's surface

Android's model for a view that draws its own content is an `AccessibilityNodeProvider`: the view
exposes a tree of virtual views, each an `AccessibilityNodeInfo` made on request.

- **The provider is reached without subclassing SDL's `SDLSurface`.** `View.AccessibilityDelegate`
  has `getAccessibilityNodeProvider(host)`, so `HultUIActivity` sets a delegate on the surface.
- **Explore by touch.** With TalkBack on, a finger's touches arrive as hover events. The bridge
  listens with an `OnHoverListener` on the surface, hit-tests the snapshot (the UIA bridge's
  `ElementProviderFromPoint` does the same), moves accessibility focus to the node under the
  finger and sends `TYPE_VIEW_HOVER_ENTER`. TalkBack's double tap then performs `ACTION_CLICK`
  on the focused node. **To check first on the emulator:** that SDL's surface does not consume
  those hover events before the listener sees them.
- **Swipe navigation** walks the virtual tree in child order. The snapshot's order is reading
  order already, as UIA and AT-SPI read it.
- **IDs.** A per-window map from `ElementId` to a small `int`, made as nodes are first exposed and
  dropped when the diff removes them. Never reused while TalkBack may still hold one.
- **Bounds.** Layout units × the display density, plus the surface's place on screen
  (`getLocationOnScreen`), into `setBoundsInScreen`. Scrolled content uses the window boxes the
  hit test already uses.

## 3. The mapping

| HultUI | Android |
|---|---|
| role | `className` (`android.widget.Button`, `EditText`, `CheckBox`, `Switch`, `SeekBar`, `ProgressBar`, `ImageView`, `ListView`, `TabWidget` …), and `roleDescription` where no class fits (link, tab, tree item, menu item) |
| name, description, value | `contentDescription` or `text`; `hintText`; `stateDescription` |
| toggled, selected, expanded, enabled, focusable, focused | `checkable`/`checked`, `selected`, the expand and collapse actions, `enabled`, `focusable`/`focused` |
| password | `password` |
| range | `RangeInfo`, `ACTION_SET_PROGRESS` |
| list counts, served items | `CollectionInfo` and `CollectionItemInfo` |
| heading, or a level on any role | `heading` (Android has no levels) |
| text and its selection | `text`, `textSelection`, `ACTION_SET_TEXT`, `ACTION_SET_SELECTION`, the movement-granularity actions |
| invoke, toggle | `ACTION_CLICK` |
| a scroll view, a list | `ACTION_SCROLL_FORWARD`/`BACKWARD` and the directional scroll actions, through the scroller's existing scroll |
| dialog | a pane title on its root node, `TYPE_WINDOW_STATE_CHANGED` when it opens |

**Events**, posted to Android's main thread from the bridge's calls on HultUI's:
- `ApplyChanges` → `TYPE_WINDOW_CONTENT_CHANGED` with `CONTENT_CHANGE_TYPE_SUBTREE` on the
  smallest changed parent, coalesced to one per frame per subtree, as the UIA bridge coalesces
- property changes → `TYPE_WINDOW_CONTENT_CHANGED` with the matching change type (text, state,
  content description), or `TYPE_VIEW_SELECTED` / `TYPE_VIEW_TEXT_SELECTION_CHANGED`
- `NotifyFocusChanged` → `TYPE_VIEW_FOCUSED` on the node, which TalkBack follows with its own focus
- `Announce` → a live region on the source node (polite or assertive), not
  `announceForAccessibility`, which recent Android versions discourage (§6 asks)

## 4. Where it lives, and testing

- **A mapper, platform-neutral and tested on the desktop.** It turns a snapshot and a diff into
  plain records: the virtual tree, each node's class, text, states, actions and bounds, and the
  events to send. It runs in the ordinary test projects against fake snapshots, as the AT-SPI
  bridge's objects, states and text are tested in `HultUI.Platform.Accessibility.Linux.Tests`.
- **A thin Android layer** turns the records into `AccessibilityNodeInfo`s and events, and the
  provider's `performAction` into router actions. It is checked on the emulator and the phone with
  TalkBack on, and with `uiautomator dump`, which reads the same tree TalkBack does.
- **The factory** returns the Android bridge on Android; `HultUIActivity` gives it the surface.

## 5. Public API

None. The bridge plugs in through the existing factory and the activity. Apps describe their
elements as they do for UIA and AT-SPI.

## 6. Decisions for the user

1. **Where the bridge lives:** its own `HultUI.Platform.Accessibility.Android` package, as the
   plan named it and as the other two are (recommended), or inside `HultUI.Platform.Android`.
2. **Announcements as live regions** (recommended), or `announceForAccessibility` while it works.
3. **The mapper-plus-thin-layer split**, with the mapper tested on the desktop and the layer only
   on devices (recommended).
4. **Order of work:** the Fluent sample first, then Aperture's main views (recommended, the plan's
   exit criteria), or Aperture first.

## 7. Size

L, about four to six weeks:
- the mapper and its tests: about two weeks
- the Android layer, explore by touch, actions and events: about two weeks
- the Fluent sample and Aperture on a device with TalkBack, and fixes: the rest

## 8. Built (2026-11-26)

**The package.** `HultUI.Platform.Accessibility.Android` always targets net11.0: the bridge
(`AndroidAccessibilityBridge`) and the mapper (`AndroidNodeMapper`), in HultUI.slnx and tested by
`tests/HultUI.Platform.Accessibility.Android.Tests` (46 tests, each rule also checked by a negative
control). With `HultUIAndroid=true` it targets net11.0-android too and adds the Android layer
(`Android/`): the node provider, explore by touch and the events. `HultUI.Platform.Android`'s reference
asks for that target, but a restore does not see a reference's properties, so an Android build passes
`-p:HultUIAndroid=true` itself (docs/ANDROID.md).

**How it plugs in, all internal.** `AccessibilityBridgeFactory.Platform`, which `HultUIActivity` sets:
each window gets a router and a bridge on SDL's surface. `IAccessibilityEditActions` in Core carries
what `IAccessibilityActionHost` does not (a field's value, a reader's scroll); the router implements it.
The differ now hands a value change its previous node, which TalkBack's text-changed event needs.

**Built as §2 and §3 say, with these differences:**
- **The window's root is the host's one child**, not the host itself: a root scroll view keeps its
  scroll actions.
- **What is left out**, as Android leaves out what is not important for accessibility: a scrollbar
  standing on its own, an image with no name, and what is inside a control that has a name, unless it
  is a control itself (ARIA's presentational children). A hidden node's shown descendants take its
  place.
- **Focusable only for controls**, and never the host: TalkBack makes a focusable node one stop and
  reads every label inside it as part of it.
- **Expanded state** is said by TalkBack from the expand or collapse action before Android 16
  (`setExpandedState` from 16).
- **The announcer** is a node of its own (id 0) that is in no node's children, with the last
  announcement as its text, a live region, over the announcing node.
- **The provider's map from element to node** is made on Android's main thread the first time it asks
  after a tree came, never on the UI thread, whose share is the diff's events.

**On the emulator** (`spikes/AndroidHello/scripts/talkback-check.ps1`), with TalkBack 15:
- §2's check holds: the surface's hover listener gets explore-by-touch before SDL.
- A finger on a control says it ("Tap me. Button", "alpha bravo charlie. Edit box", "collapsed. First
  choice. Drop down list"). Swipes go in reading order. A double tap clicks through the router.
  Swiping past a list's last visible row makes TalkBack call ShowOnScreen and then ScrollForward. A
  two-finger drag reaches HultUI as a pan, with its fling. A double tap on a field gives it the focus
  and the keyboard. An announcement is spoken ("Counted 1").
- The Fluent sample reads cleanly once the three fixes below were in: "collapsed. File. Menu item. In
  Menu bar", "Minimize. Button", "Edit box. Find a setting", "selected. Home".
- **Found and fixed:** SDL's surface is focusable, so TalkBack read the whole window as one item from
  a finger on a heading; named buttons were read with their icon and label after the name ("Home.
  Unlabelled. Image. Home"); the expanded state was said twice ("collapsed. Collapsed.").
- **Testing traps.** `adb shell input` injects past TalkBack's touch explorer (a tap is a plain click),
  and the emulator console's `event send` drops the positions. Touches written to the touchscreen
  device work (adb root, a google_apis image), with a pressure set (the device has no BTN_TOUCH, and
  pressure 0 is a hover), each press as one write: a `sendevent` per event is too slow for a double
  tap. Such a write leaves Gboard in its hardware-keyboard mode until a reboot, so the keyboard check
  runs first. TalkBack's verbose log, set in its preferences while it is stopped, puts what it says
  in logcat. On the emulator the touch, keyboard and TalkBack checks all pass with the bridge in.

**Left** (all but the last two built the same day: §9):
- ~~**Text by character, word and line.**~~ Built (§9), but for a TextInput.
- ~~**Lists over 2,000 items**~~ Built (§9).
- ~~**Long press**, `ACTION_DISMISS` for dialogs and menus.~~ Built (§9).
- ~~**A list that takes an element's focus** (`AccessibilityNode.FocusHolder`).~~ Built (§9).
- **The phone**, by hand: no root there, so the script cannot drive it.
  - **The basics are checked on a Galaxy S25** (2026-11-27, the spike's default screen): explore,
    swipe, click, announcement, field and keyboard, scrolling.
  - **Two faults were found and fixed there:**
    - The focus box was not drawn until something else redrew the window. The surface's view is
      now invalidated as the focus moves.
    - A drop-down's open list was swiped past. Opening it from an assistive tool focuses it, and
      the window gives the open list the reader's focus.
    - Plan 20, phase 6, has the details.
  - **Aperture's main views, the a11y sample and the Fluent sample are checked there too**
    (2026-11-27), §11.
- ~~A text field that has only a placeholder has no accessible name, so TalkBack says "Edit box"
  alone.~~ Done the same day, on the user's word, for every platform: a text field with no other
  name is named by its placeholder, as browsers do (docs/ELEMENTS.md), so TalkBack says it as the
  hint.
- English role words ("Link", "Tab", "Menu item") until HultUI's spoken words are localized; TalkBack's
  own words (button, check box, collapsed) follow the phone's language already.

## 9. The rest of phase 6 (2026-11-26)

All internal; no public API. Each part has its desktop tests, each checked by breaking the part, and
`spikes/AndroidHello/scripts/talkback-a11y-check.ps1` checks them with TalkBack on the emulator
(the spike's `-e sample a11y`; 13 of 13 pass, and `talkback-check.ps1` still 8 of 8).

**Lists over 2,000 items.** The items on screen are the list's virtual children, as a RecyclerView's
are: each a node made when TalkBack asks, from the list's node (where the item is, whether it is
selected) and the list (its label, and whether it is a choice that is on, opens something or can be
used), as UI Automation and AT-SPI read an item served on demand. A binary search finds the first
item on screen. A finger finds an item and a double tap runs it through the router. Their ids go
with the list or with the list's end. TalkBack says "Item 2. 3 of 3000. In list. 3000 items", and
swiping past the last item on screen scrolls the list and reads on.

**A list that holds its pane's focus** (`AccessibilityNode.FocusHolder`, Vesper's pane and its file
list). TalkBack is told the focus is on the list's cursor, and told again when the cursor moves. The
bridge finds the list in the holder's subtree, when the focus moves and then once a frame while
that holder has the focus.

**Text by character, word, line and paragraph.**
- **Which units.** A label or a button offers characters, words and paragraphs (its drawn lines are
  not in the tree). A field that offers its text (TextArea, the rich text editor) offers lines too,
  plus `ACTION_SET_SELECTION`.
- **The cursor.** The bridge keeps where TalkBack is in the text, as a TextView keeps its
  accessibility cursor. Each move is told as a traversal event, which TalkBack speaks.
- **In a field, the caret goes too,** through the router's new internal `SetSelection` (Core
  `IAccessibilityEditActions`). The three editors got an internal `SetSelectionFromAssistiveTool`.
  The rich text editor turns offsets in its reader's text (a `'\n'` between blocks, a picture as its
  words) back into document positions.
- **A caret moved elsewhere** (typed, tapped) starts the moves from there. So does a change of the
  text.
- **Found on the emulator:** TalkBack 15 moves through a field it is only reading by itself ("handled
  by Talkback") and leaves the caret. It calls the field's actions once the field has the input
  focus, as Android's EditText has it.
- **A TextInput too,** since the user's OK the same day (§10): it offers its text on every platform.
- **Each move said once.** A move was spoken twice ("e. e"): the traversal, then the caret-moved event
  the move caused a frame later. The bridge now leaves a caret where TalkBack's own move put it
  untold, and tells one the app or the user moved.

**Long press.** A finger's long press means something where a long-press handler or a context menu
is on the element or above it.
- **The node bit, Android only.** The tree marks such nodes (`AccessibilityNode.OffersLongPress`),
  and a list's items take their list's. Only while a bridge asks for it: the TalkBack bridge turns
  `AccessibilityTreeBuilder.MarksLongPress` on, process-wide, so no desktop build walks up for it.
- **TalkBack's hint.** The node offers `ACTION_LONG_CLICK`, so TalkBack adds "Double-tap and hold to
  long press".
- **Found on the emulator:** TalkBack does not use that action for its double tap held. Android
  passes the held press on to the app, at TalkBack's focus, and HultUI's own touch long press handles
  it (phase 3).
- **So a touch long press with a reader on** opens the menu with its first item current, as from the
  keyboard. TalkBack's focus goes into the menu: "Rename. Menu item. 1 of 2. In Menu. 2 items". The
  menu is an overlay at the tree's end, and was reached before only by swiping past the rest of the
  page.
- **The action itself** (from TalkBack's actions menu) goes through the router: the handler on the
  way up, else the context menu from the keyboard's place.

**Dismiss.** A dialog or a menu offers `ACTION_DISMISS` (and is dismissable). The router's `Dismiss`
closes an open context menu, or sends Escape where the keyboard is, as Back's second step does.
Checked on the desktop only: TalkBack calls it from its actions menu, which the script cannot open.

**A dialog's title.** Found on the emulator: as a dialog opened, the window put the focus on its
Cancel button, and TalkBack said only "Cancel. Button". The pane title told as the pane appeared
was never spoken. The dialog's node now has its name as its container title too (Android 14 and
later). TalkBack says it as its focus goes in, "Cancel. Button. In Delete the file?", and "Out of
Delete the file?" as the dialog closes. The dialog's message is a label to swipe to.

**Aperture's main views,** read through the bridge on the desktop
(`tests/Aperture.Tests/ApertureAppHostTests.TalkBack.cs`). The bridge is installed as the window's
own, over the tests' fake library. Home, a library's grid, a detail page and search each read with
every stop saying something, for example "Resume Soldrift, 1972, part-watched, 1 h 49 m left" and
"Play Stonereach". What the reading shows for Aperture's phone build (phase 5's app changes):
- **A separator dot** between the server's name and the app's name ("·") is a stop of its own.
- **The window's caption buttons** (Minimize, Maximize, Close) are read; a phone has none.
- **Keyboard shortcuts are part of the names:** "Home (1)", "Search (/)", "Back (Esc)", "Refresh (F5)".
- **A sort button says its state in its name** ("A–Z (on)"), not as a toggled state.

**Seen and left:**
- **No diff tells a change of the long-press bit.** A context menu added to an element that is
  already shown takes a new tree to reach TalkBack.
- **The phone, by hand,** and **Aperture's main views on a device**, which wait for Aperture's
  Android build (phase 5).

## 10. A TextInput's text for a reader (decided and built 2026-11-26)

**The question.** A TextInput's node carried its text as a value only, on every platform. So
TalkBack could not read it by character, nor know where its caret was, and a desktop reader got no
text pattern for it either. A text source, as TextArea has, would fix all three. But NVDA, Narrator
and Orca would then read a single-line field through the text pattern too, as they read a native
edit control. **The user said yes.**

**Built** (`TextInputElement.Accessibility.cs`):
- **A versioned text source**, as the text area's: the tree takes a version (the string, the caret,
  the anchor), and the differ and the window's patch for a keystroke or a caret move compare
  versions. No tree is built for either.
- **Caret moves are told where they are made:** keys, the pointer and its drag, the touch handles,
  a word chosen by touch, a reader's selection, `CursorPosition`, `SelectAll`.
- **The value is told as well as the text** (`AccessibleTextVersion.TellsValue`), as a browser tells
  an `<input>`'s value: a one-line value is short. Each keystroke now has:
  - **UI Automation:** a ValueValue change, TextChanged and TextSelectionChanged.
  - **AT-SPI:** accessible-value, text-changed and text-caret-moved. The object keeps its value.
- **A masked field offered no text,** as before: its value is bullets. The mask going on or off tells
  no text change, which would have told the secret as deleted or inserted. Since 2026-12-07 (plan 17
  round 21) it offers its bullets as its text, so a desktop reader learns where its caret is
  (ACCESSIBILITY-PLAN.md, *Who offers it*). TalkBack still gets no granularity, no selection action
  and no text-changed event for it; its node now carries the caret's offset among the bullets, and a
  caret move is told as a selection change, as a native password field tells it.

**Checked:**
- **Desktop:** in the headless tests for UI Automation, AT-SPI and the window's patch, each part
  failing its test without it.
- **Emulator:** TalkBack reads a one-line field by character, and its caret moves
  (`talkback-a11y-check.ps1`, 13 of 13).
- **Not checked:** a real desktop reader (NVDA, Narrator, Orca). The UI Automation and AT-SPI events
  are what a native edit raises, but no one has listened yet.

## 11. Aperture on the phone (2026-11-27)

The user went through Aperture's main views with TalkBack on a Galaxy S25, in three rounds, and
everything found is fixed and checked again there. The phone runs Google's TalkBack
(`com.google.android.marvin.talkback`), with its log at Verbose: its "Speaking fragment" and
"Unlabelled" lines in logcat are what settled the last two faults.

**The bridge:**
- **A content change carries no words** (`AndroidNodeMapper.EventWords`), as a native View fills only
  its click, focus, hover, selection and text events. A live region's still does (an alert, the
  announcer), as its words are what changed. With the name in it, TalkBack spoke the name for a
  toggle's change: a double tap on Favourites said "Favourites", not "On".
- **A toggle is a switch,** `android.widget.Switch`, with its state in words ("On", "Off") as its
  state description, as Android's own Switch has it. As a ToggleButton with the checked flag
  TalkBack read "Favourites. Switch", neither on nor off. Now: "Off. Favourites. Switch".
- **A toggle that TalkBack is on and that changes is told as clicked,** after the change, as a native
  switch sends its click once it has toggled. TalkBack 15 says the new state with the click or
  without it; the click is there for readers that go by it.
- **A scroll tells the node TalkBack is on as changed,** so Android reads its bounds again and the
  focus box moves with it. It stayed where the node had been.
- **An empty field's events carry its hint**, as TextView's getTextForAccessibility gives it.
- **SDL's keyboard view is hidden from TalkBack** (`AndroidAccessibility.LayoutDelegate`). SDL
  focuses `org.libsdl.app.SDLDummyEdit` as text input starts, for the keyboard to type into; it draws
  nothing and has no name. Android's focus event for it reached TalkBack 6 ms before the field's,
  TalkBack put its focus there, and some times it said "Unlabelled" as the Search page opened. SDL's
  layout now drops the view's first event and hides it then (not important, not visible to TalkBack,
  refusing its focus); it keeps the input focus, which the keyboard needs.

**The framework:**
- **`Element.AccessibilityHidden`** (public, the user's OK): a subtree left out of what assistive
  technology is told, as `aria-hidden` does (docs/ELEMENTS.md).
- **The router clicks at the element's middle** (`AccessibilityActionRouter.ClickOn`), not at (0, 0),
  and its expand of an element with no expanded state focuses it, then clicks it.
- **A context menu opened from an assistive tool beside its element** starts on its checked item
  (`ContextMenuElement.MoveToChoice`), and the reader's focus goes back to the element as it closes:
  Aperture's Genre and View chips sent TalkBack to the title bar's wordmark after a choice.

**Aperture:**
- The rail says which view is open (selected); page and shelf titles are headings.
- A film's Back is read first and returns to the card it was opened from; it is named "Back", with
  "(Esc)" only where there is a keyboard; the player's arrow is "Back" too.
- Runtimes are spoken words ("1 hour 47 minutes"), not "1 h 47 m".
- The filter chips are toggles that say their state, keyed so a filter turning on keeps each chip's
  element; Clear filters comes in on the side away from where the chips are held, so the chip just
  turned on stays put (it pushed Favourites partly out of view on the phone).
- While the player is open, the title bar and the page under it are hidden from readers.
- The "·" in the title bar is hidden from readers.

**The a11y sample on the phone** (§9's checks, by hand, the same day):
- **They work there:** text by character in both fields (TalkBack's swipe up and down moves the
  caret and says the character), the dialog with its title, the long press's menu, the
  3,000-item list (swiping past the last item scrolls a page, as Android's own lists do), and the
  announcement ("Counted 1", "Counted 2").
- **A menu's current item said "Selected"**, before Rename and again after a swipe to Delete and
  back: the menu's cursor was told as selected. A menu item is no longer told as selected
  (Android's own menus mark none). A menu item that is on or off is now checkable, so TalkBack says
  "checked"; "Selected" had been the only word for Aperture's chosen genre.
- **The sample's list drew white text on the light page**; it uses the theme's colour now.
- **The keyboard did not come back** after Back for the same field, with TalkBack or without:
  SOFT-KEYBOARD.md §10, with the rest of what the phone showed of touch editing.
- "Keyboard hidden", said twice as the keyboard goes, is the keyboard's own announcement (SwiftKey)
  and TalkBack's window change, not the app's.

**The Fluent sample on the phone** (the exit criterion's other app, two rounds the same day). Fixed
in the bridge, each with its test in `SpokenStateTests`:
- **A check box and a radio button say "Checked" or "Not checked"** as their state description, as
  Android's compound buttons do from 11, so TalkBack says the new state when one is toggled; it gave
  only its sound. A chosen radio button is no longer also "Selected".
- **A column header has no role word of ours**: TalkBack says "column header" for a collection's
  header item itself, and said it twice.
- **A named alert covers its text**, as a named control does: each InfoBar was read twice. A scroll
  under a focused alert tells the host its subtree changed instead of the alert (`FocusedMoved`):
  told itself, a live region is spoken again, and "Could not connect" was read once more as
  TalkBack's swipe scrolled on.
- **A description is read after the name**, in the content description TalkBack reads in place of
  the text: TalkBack reads no hint of a button, and the Related settings cards were only titles.
- **The node TalkBack is on says what happened to it**: "Expanded" or "Collapsed" as it opens or
  closes, "Selected" as it is picked. TalkBack says neither of a change by itself; an expanded state
  description was read twice on focus ("collapsed. Collapsed.").
- **A disabled control is a stop**, read as disabled, as Android's are: a finger on the rich text
  toolbar's disabled Redo put TalkBack's focus on the whole toolbar.

In the framework: `RichTextToolbar` built before its editor (a page's first build) asks to be built
again once laid out; it stayed all disabled until the editor's selection moved, and TalkBack read it
as one stop of disabled names. Its buttons that are no toggles say what they did ("Horizontal rule
inserted", "Undone"). In the sample: its toggle switch says on or off (`AccessibleToggled`; it was
"off" either way, and TalkBack could not toggle it), accent swatches say which is chosen, titles are
headings, and a gallery button announces the count.

**Checked:** each change has its desktop test, each failing without its change (the in-place
refresh of a hidden subtree, `MatchChild`, has none that reaches it). On the emulator, Google
TalkBack 15 says "Off. Favourites. Switch", then "On" after a double tap, and "Editing. Edit box.
Search" as Search opens, and typing still reaches the field. The phone is the only check for the
keyboard view: the emulator never lost that race.

## A form's fields (2026-12-22, plan 25 step 1.5b)

- **The error** is the node's `setError` with `setContentInvalid`, and a change of it an event with
  `CONTENT_CHANGE_TYPE_ERROR` and `CONTENT_CHANGE_TYPE_CONTENT_INVALID` (API 34; undefined before).
- **Required** is `setFieldRequired` from API 36, which TalkBack adds to the state. Before, "Required" is the
  last word of our state description. Android 10 has no state description: nothing is said there.
- **The label's words are the field's hint**, as its name was before, and the label is not set with
  `setLabeledBy`: TalkBack would add "for Age" to a field it has just called "Age" (its public source,
  github.com/google/talkback, of 2026-03-18).

**Heard** on the API 35 emulator with `spikes/AndroidHello/scripts/talkback-fields-check.ps1` (`-e sample fields`):

| | TalkBack says |
|---|---|
| A required field with a label and a description | "Required. Edit box. Age, In years." |
| A letter typed in it makes it wrong | "x. Invalid input Enter only digits." |
| Back at the field | "Required. Editing. x. Edit box. Error: Enter only digits.. Age, In years." |
| A required check box, wrong until checked | "Not checked, Required. Terms. Check box. Error: Accept the terms." |
| The same, checked | "Checked, Required. Terms. Check box" |

Not heard: `setFieldRequired`, which needs an Android 16 image.

## Links in a text (2026-12-23, plan 25 step 2.3)

- **Each link is a virtual view** under its text's, with a click, the class of a plain view and the role
  description "Link". A text with links is not focusable to TalkBack, which would else read text and links
  as one stop.
- **A finger is on a link where its words are.** A link that wraps has a box a line, and what is beside them is
  the text's (`AccessibilityNode.Covers`).
- **The keyboard's Tab** sends `TYPE_VIEW_FOCUSED` from the link. The bridge tells a move at once, before the
  frame that patches the tree, so the window writes the link into the text's node first. Without that
  TalkBack read the whole text, then the link.

**Heard** on the API 35 emulator with `spikes/AndroidHello/scripts/talkback-links-check.ps1` (`-e sample links`):

| | TalkBack says |
|---|---|
| A finger on a link | "terms of use. Link. Double-tap to activate" |
| On the second line of one that wraps | "what we wrote in the privacy policy. Link" |
| Beside its first line | "You accept the terms of use, and what we wrote in the privacy policy, by signing up." |
| Tab, from link to link | "terms of use. Link", "what we wrote in the privacy policy. Link" |

A double tap opens the link, and so does Enter.

## The language of text (2026-12-24, plan 25 step 3.4)

- **A `LocaleSpan` on the text, the content description, the hint and the error** says the language: the element's
  (`.Language("fr")`), or else the app's (`Strings.Language`). With neither the words are plain, and TalkBack uses
  the voice the user chose.
- **What a field holds has only the element's**, since the user may have written it.
- **TalkBack's own words stay in the phone's language.** It says "Bonne nuit" with a French voice and "Edit box" with
  its own.

**Heard** on the API 35 emulator with `spikes/AndroidHello/scripts/talkback-language-check.ps1` (`-e sample language`,
an app that says it is in English). TalkBack logs the language it gives its speech engine:

| | Language |
|---|---|
| A text | en |
| A text in French | fr |
| A field that says no language | none: the user's voice |
| A field in French | fr |

The French itself could not be heard there: the speech engine of that image crashes as it loads its French voice
(Google's `libtts_android.so`).

## A table (2026-12-25, plan 25 step 3.2)

- **A row is one stop,** with each cell after its column's title. A cell is no stop of its own.
- **The table is a grid** with its number of rows and columns, and a row says its place in it.
- **Fixed: a row chosen by a double tap says "Selected"** also where rows are served on demand (over 2,000 items). It was
  chosen in silence there, in a list as in a table: such a row has no node, and the choice is told as a change of the
  list's.

**Heard** on the API 35 emulator with `spikes/AndroidHello/scripts/talkback-table-check.ps1` (`-e sample table`, 40 rows,
and `table-long`, 3,000 rows):

| | TalkBack says |
|---|---|
| A finger on a row | "File 3, Size 22 KB, Kind Picture. Row 3. In grid Files. 3000 rows. 3 columns" |
| A swipe to the next | "File 4, Size 29 KB, Kind Text. Row 4" |
| A double tap on a row | "Selected" |
| Back on that row | "selected. File 3, Size 22 KB, Kind Picture. Row 3" |
| Swipes past the last row in sight | the list scrolls, and the next row is read |
| A double tap on the Size header | "Size, sorted ascending", "Sorted by Size, ascending" |
| Back on that header | "Size, sorted ascending. Heading" |

- **A scroll with two fingers** that takes TalkBack's row off the screen moves TalkBack to the first row in sight, as in
  Android's Settings. Once in eight such drags TalkBack went to the page's title some seconds later. Why is not known.
- **By a keyboard:** Tab says "Files", and the arrow keys, Home and End say the row they go to ("selected. File 2, Size
  15 KB, Kind Text. Row 2"). TalkBack's log has more words before those; each is cut off within 50 ms.
- **Not heard:** a phone.

## A choice (2026-12-25)

- **What TalkBack is on, chosen, says "Selected" and nothing else.** Its name came with it, before or after, as TalkBack
  says the name of a `TYPE_VIEW_SELECTED` event's source. That event is no longer sent for it.
- **Another one that is chosen says its name,** with that event: a search field keeps the keyboard while its arrow keys
  choose in the list below it.
- **A row that a sort moves was not chosen,** and says nothing. TalkBack said its name before how the table was sorted. The
  bridge knows it by its words, which changed together with its state: an item's id is its place in the list.
- **The focus on a list or a table with nothing chosen says its name.** Tab into one was silent.
- **Not told:** in a list of over 2,000 items, a choice made from elsewhere, such as from a search field.

**Heard** on the API 35 emulator with `spikes/AndroidHello/scripts/talkback-selected-check.ps1` (`-e sample selected`, and
both tables by keyboard):

| | TalkBack says |
|---|---|
| A double tap on a tab or a swatch | "Selected" |
| A double tap on a button that chooses the swatch Green | "Green" |
| Down, in a field over a list | "Paris" |
| Tab into a table with no row chosen | "Files" |
