# Accessibility Bridge Implementation Plan

Status: **ready to implement** — picked up where session ended due to token budget.
Decisions below are confirmed by Fredrik; proceed without re-asking.

## Goal

Make Windows Inspector, Accessibility Insights, Narrator, Orca (Linux), and
Accerciser see HultUI apps as proper accessible UIs instead of opaque Skia
surfaces. Implement the Windows UIAutomation bridge and the Linux AT-SPI2 bridge.
macOS (NSAccessibility) is deferred.

## Current state (as of 2026-04-22)

- `src/HultUI.Core/Accessibility/` has `IAccessibilityBridge`, `AccessibilityNode`,
  `AccessibilityRole`, `AccessibilityTreeBuilder`, `NullAccessibilityBridge`.
- `AccessibilityTreeBuilder.Build` is **not invoked from `src/`** yet — only in
  tests. Integration point is open.
- `DirtyFlags.Children` (see `src/HultUI.Core/Elements/DirtyFlags.cs:9`) is
  already propagated when children mutate — reuse as the structural-change
  trigger for the bridge.
- `FocusManager.FocusChanged` already fires on focus moves
  (`src/HultUI.Core/Events/FocusManager.cs:29`), and `Window` already subscribes
  (`src/HultUI/Window.cs:96`). Add bridge forwarding alongside the existing
  `OnFocusChanged` handler.
- SDL3 window exposes HWND via
  `SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_HWND_POINTER, ...)`.
- Projects target `net10.0`, `HultUI` is `IsAotCompatible=true` — expose UIA
  providers as hand-built native COM objects (see `NativeProvider.cs`); avoid
  `ComWrappers`/runtime COM, which UIAutomationCore rejects on .NET 10.

## Confirmed decisions

1. **Linux D-Bus library:** add `Tmds.DBus.Protocol` as a dependency of
   `HultUI.Platform.Accessibility.Linux`. MIT, AOT-compatible, ~100KB.
2. **`ITextProvider` (UIA text pattern):** deferred at first; text inputs expose
   their value through `IValueProvider`. **Built 2026-10-04** as the terminal's seam
   A1 (below, *Text and announcements*): any element can offer text a reader moves
   through by character, word and line. `TextArea` offers it since 2026-10-24 (plan 17
   round 4). Single-line text inputs offer it since 2026-11-26 (plan 20 phase 6, on the
   user's word; docs/design/TALKBACK.md §10). They keep their value pattern and their value
   changes, as a browser's `<input>` does. Since 2026-12-07 (plan 17 round 21, the user's word on
   question 86) they also say where their caret, a selection and each character are, so a
   magnifier or a caret tracker can follow the caret (below, *Who offers it*). A masked field
   offers its bullets as its text, never the value, with the same boxes; before, it offered no
   text and so no caret place.
3. **Project layout:** separate per-platform projects
   (`HultUI.Platform.Accessibility.Windows`, `.Linux`), matching the existing
   `HultUI.Platform.SDL3` pattern. No `#if` shared project.

## Work breakdown

### Step 1 — Shared core (start here)

Files to add in `src/HultUI.Core/Accessibility/`:

- **Extend `AccessibilityNode`** with fields the bridges need:
  - `Parent` back-reference (mutable internal setter, set when added as child)
  - `IsFocusable`, `IsFocused`, `IsEnabled`
  - `IsToggled` (nullable `bool?` — null for non-toggleable)
  - `Value` (string? — for TextInput, Slider later)
  - Already has: `ElementId`, `Role`, `Name`, `Description`, `BoundingRect`, `Children`.
- **`AccessibilityTreeDiffer.cs`** — compares prev/next tree, produces a
  `TreeDiff` with `Added`, `Removed`, `Reordered`, `PropertyChanged(node, prop)`
  lists. Key nodes by `ElementId` so wrappers can be reused across rebuilds.
  A rebuild is a whole new tree, so what it leaves besides the tree is garbage on
  every change a reader can see. A node takes its children as one array of the
  exact length (leaves share the empty one), and the differ pairs children by
  position while their ids agree, indexing by id only from the first difference:
  building costs the node and 8 bytes in its parent's array, and diffing an
  unchanged tree allocates only the `TreeDiff` (was 230 and 40 bytes a node). The
  node is 80 bytes: the fields few nodes set (description, value, automation id,
  scroll offset, native content, text and its source) live in an object of their
  own that only those nodes get (was 136 bytes, those fields in every node).
  What an element itself rarely sets is one object too, `AccessibleSemantics`
  (2026-12-22, plan 25 steps 1.5a and 1.5b: the description, the heading level, required,
  the error and the field a text labels): it never changes once made, so a node holds the
  element's own and a build copies nothing. Only a label and its field have one of their own,
  with the other's id in place of the ref, which would keep the page alive in a client's hands.
- **Evolve `IAccessibilityBridge`** from `Update(root)` to:
  - `bool IsActive { get; }` — cheap "is anyone listening" check, polled per frame
  - `void ApplyChanges(TreeDiff diff)`
  - `void NotifyFocusChanged(AccessibilityNode? focused)` (keep)
  - `void NotifyPropertyChanged(AccessibilityNode node, string propertyName)` (keep)
  - Keep `NullAccessibilityBridge` as the default no-op.
- **`IElementPropertyObserver` hook on `Element`** — single-subscriber callback
  that bridges use to hear about per-element property changes (checkbox toggled,
  text value changed, etc.). Elements like `CheckboxElement.OnChanged`,
  `TextInputElement` value setters, `RadioButtonElement.IsChecked` setter fire
  this after their existing work.

### Step 2 — Window integration

In `src/HultUI/Window.cs`:

- Add `IAccessibilityBridge _accessibilityBridge = NullAccessibilityBridge.Instance;`
- Factory resolves real bridge lazily: on first frame where
  `AccessibilityBridgeFactory.ShouldActivate()` returns true, construct the
  platform bridge. On Windows this polls `UiaClientsAreListening()`; on Linux
  it checks the AT-SPI bus for registered assistive techs.
- After `_layoutEngine.PerformLayout(...)` in `RenderFrame` (around line 169),
  add:
  ```
  if (_accessibilityBridge.IsActive && _root.DirtyFlags.HasFlag(DirtyFlags.Children))
  {
      var newTree = AccessibilityTreeBuilder.Build(_root);
      var diff = AccessibilityTreeDiffer.Diff(_previousA11yTree, newTree);
      _accessibilityBridge.ApplyChanges(diff);
      _previousA11yTree = newTree;
  }
  ```
- In `OnFocusChanged` (line 99), also call
  `_accessibilityBridge.NotifyFocusChanged(FindNode(element))`.

### Step 3 — Windows UIA bridge

New project: `src/HultUI.Platform.Accessibility.Windows/`.

- TFM `net10.0`, `AllowUnsafeBlocks`, Windows-only (`<IsPackable>false</IsPackable>`,
  `<SupportedOSPlatform>windows</SupportedOSPlatform>`).
- References: `HultUI.Core`, `HultUI.Platform.SDL3` (for HWND access).

Files:

- **`UiaInterop.cs`** — P/Invokes: `UiaReturnRawElementProvider`,
  `UiaHostProviderFromHwnd`, `UiaRaiseAutomationEvent`,
  `UiaRaiseAutomationPropertyChangedEvent`, `UiaRaiseStructureChangedEvent`,
  `UiaClientsAreListening`, `UiaDisconnectProvider`. Constants for
  `UIA_*ControlTypeId`, `UIA_*PropertyId`, `UIA_*PatternId`,
  `StructureChangeType`, `NavigateDirection`.
- **`NativeProvider.cs`** — exposes the managed provider logic to UIA as
  hand-built **native** COM objects (unmanaged memory + a tear-off per interface,
  each with a vtable of `[UnmanagedCallersOnly]` thunks). This replaced a
  `StrategyBasedComWrappers` + `[GeneratedComInterface]` approach: on released
  .NET 10, handing such a CCW to `UiaReturnRawElementProvider` access-violates
  inside UIAutomationCore before it even calls the provider. A native object is
  marshalled/called correctly, keeps the assembly AOT-friendly, and needs no
  Windows-Desktop/WPF dependency. The managed side implements the plain
  `INative*` interfaces defined in this file.
- **`UiaComInterfaces.cs`** — shared blittable structs (`UiaRect`). The provider
  interface GUIDs live in `NativeProvider.cs`.
- **`UiaFragmentRoot.cs`** — one per window. Implements all three provider
  interfaces. `ElementProviderFromPoint` walks the node tree doing point-in-rect,
  returning the deepest hit. `GetFocus` returns the currently focused wrapper.
- **`UiaFragment.cs`** — per `AccessibilityNode`, cached by `ElementId`. Maps:
  - `Role` → `UIA_ControlTypePropertyId`
  - `Name` → `UIA_NamePropertyId`
  - `Description` → `UIA_HelpTextPropertyId`
  - `BoundingRect` → `UIA_BoundingRectanglePropertyId` (convert to screen coords
    via `ClientToScreen` on the HWND)
  - `IsFocusable` → `UIA_IsKeyboardFocusablePropertyId`
  - `IsFocused` → `UIA_HasKeyboardFocusPropertyId`
  - `IsEnabled` → `UIA_IsEnabledPropertyId`
  - `GetPatternProvider(patternId)` dispatches to pattern impls based on role.
- **`WindowsAccessibilityBridge.cs`** — the `IAccessibilityBridge` impl.
  - Polls `UiaClientsAreListening()` for `IsActive`, behind the window's gate since plan 17 round 16:
    nothing is built or raised until a client asks for the window's root (see "The gate on Windows").
  - Subclasses the window procedure (`SetWindowLongPtrW(GWLP_WNDPROC)`) and, on
    `WM_GETOBJECT` with `lParam == UiaRootObjectId`, returns
    `UiaReturnRawElementProvider(hwnd, wParam, lParam, nativeRoot)`'s LRESULT.
    `WM_GETOBJECT` is a *sent* message, so it must be serviced from the window
    procedure — SDL's `SDL_SetWindowsMessageHook` only runs in the message pump
    and never sees it, so the earlier hook-based approach never connected the
    provider (and, when it occasionally did, crashed — see `NativeProvider.cs`).
  - `ApplyChanges(diff)` updates the per-`ElementId` wrapper cache and, when
    `HULTUI_UIA_EVENTS=1`, raises the corresponding bulk structure-changed /
    property-changed events. Events are opt-in for now; the passive tree served
    on `WM_GETOBJECT` already lets an AT navigate and read on demand.
  - `NotifyFocusChanged`: `UiaRaiseAutomationEvent(wrapper, UIA_AutomationFocusChangedEventId)`.
  - Cache `UiaFragment` wrappers keyed by `ElementId` so COM identity is stable.
- **Pattern impls** (same file or separate):
  - `InvokeProviderImpl` — calls a `ClickEvent` dispatch on the element for
    Button role.
  - `ToggleProviderImpl` — reads/writes `CheckboxElement.IsChecked`.
  - `SelectionItemProviderImpl` — for `RadioButtonElement.Select()`.
  - `ValueProviderImpl` — for `TextInputElement`/`TextAreaElement` value
    get/set (set routes through the element's text-mutation path so IME and
    events behave correctly).

Wrapper caching is load-bearing: UIA clients compare provider identity across
calls. Key wrappers off `AccessibilityNode.ElementId`, reuse across rebuilds.
Every rebuild is a new tree, though, and a node reaches its whole tree through
`Parent` and `Children`: after each diff the bridge points every surviving
wrapper at its node in the new tree (one lookup per node, nothing allocated) and
drops the wrappers of elements the new tree lacks. A wrapper left on an old node
kept that tree alive and answered sibling navigation from it (500 checkbox rows
held 201 trees, 34 MB, after 200 toggles). An element that moves to another
parent (a box that gains a name takes its children) is in the same diff's
additions and removals; the bridge keeps its wrapper, where it used to drop it
after adding it, and on AT-SPI sends it no cache-remove, which libatspi takes
for a dispose.

A list's item node gets its UIA wrapper when something first asks for it (plan 17 round 12 step 3):
a client's navigation, a hit test, a lookup by its id, an event it raises (a selection move, a new
label of an item a client was given). The wrapper is made from the item's node in the list's node (an item's id is its list and its
place), under a lock the apply holds while it changes the map and moves the wrappers to the new tree,
so a client's thread makes it from the tree before an apply or after it; from then on it is moved with
the tree and let go with its item as any other. Elements' nodes keep theirs from the diff that adds
them, and the providers an apply lets go are told to UI Automation after it has let go of the lock.
The diff's searches for the parents to raise on (and AT-SPI's for its boundary children) keep their
sets of ids per thread. Junction's commit file walk with a reader, a real window on NativeAOT (633 diff
rows a file): 633 wrappers made and let go a key → 3, the bridge 116.1 → 0.6 KB a key, the UI thread
980.0 → 864.4 KB a key at a 33 ms key pace; the same raises (4 structure events and a Name a key, 65
provider calls and 65 QueryInterface calls, 18–20 µs a raise). What a key still costs with a reader is
the walk, 287 KB: the next file's rows as nodes, their labels and the app's row records.

An item node no client was given tells no rename on UIA (plan 17 round 19 step 10; the user's choice,
question 80). A list keyed by place whose contents change in place (Vesper's list as a folder is
entered, Junction's History as a commit lands) renames its item nodes, and each Name change made the
item's wrapper and native object only to raise it; a reader-like client's listeners then made about
80 provider calls and 90 QueryInterface calls on the UI thread for it. So an item node with no native
object yet (none was handed to a client: no navigation, hit test, focus or other event reached it) is
told nothing and gets nothing made; one a client has, and the reader's focus whatever provider it
holds (it may have the item served on demand from before the list had item nodes), are told as
before. A client that asks for such an item later reads its new name. A client listening for Name
changes on the window's subtree no longer hears renames of rows it never got, as it never heard them
of a list served on demand. Real window, the 4K at 150 % (120 Hz), NativeAOT Vesper with our FlaUI
client asking, a move between folders of 151 and 191 entries, 20 a launch, two launches a side:
reader-like client, the move's frame min 5.91–5.95 → 1.61–1.63 ms (median 6.3–6.5 → 1.8 ms; the a11y
block 5.4 → 0.7 ms; 12,384 → 834 provider calls and 13,824 → 924 QueryInterface calls on the UI
thread); focus-only 2.81–2.91 → 1.31–1.35 ms (a11y 2.0 → 0.4 ms; 3,713 → 263 calls); the Name raises
153–154 → 3–4 a move, and the objects kept after them 262 wrappers and 160 native objects → 112 and
10. The client heard the same 21 focus events, and the same HasKeyboardFocus, IsSelected, bounds and
structure events. AT-SPI is unchanged: its clients keep a copy of each item they read.

A focus move rebuilds no tree. The window marks it on the applied tree in place
(`IsFocused` on the node that had the focus and on the one that has it) and hands
the bridge both nodes (`NotifyFocusChanged(focused, previous)`): the UIA wrappers
take the new state and raise HasKeyboardFocus for both, then the focus event; the
AT-SPI bridge's objects take it and send state-changed:focused. The next
rebuild's diff then has nothing to say about the move. Before, both kept the
state of the last rebuild until the next one, which reported the move late.

The window finds the two nodes down their elements' ancestors from the root, as a
patch finds its nodes (`FindNodeDown`): it looks only at the children of the nodes
on the way. Where that finds none (an element taken out, moved, or given a node of
its own or an ancestor's since the tree was built), one walk of the whole tree looks
for it. Until plan 17's round 10 that walk was all there was: with the focused
controls after a long list in the tree's order (Meridian's request pane after its
endpoint map) it went past nearly every node, 6,072 of 6,073 with the map at 2,000
endpoints. A focus that waited for its node and an announcement's source are found
the same way. An element of an overlay closed since the last frame is found down from
that overlay's part, still in the tree until the frame takes it out (the focus leaving
a closing palette's field); one of an overlay opened since has no node yet, and no walk
looks for it (a palette's field taking the focus as the palette opens walked every node
of the window).

**The reader's focus is a list's or a menu's current item (2026-11-15).** Narrator and NVDA
speak focus moves only. A key in a list or a menu moves its selection, and the element focus
stays on the list, or on whatever had it while a menu is open, so with the bridges raising only
the selection's changes, no reader said anything as the arrows walked Vesper's file list,
Junction's History, the Fluent sample's View menu or Junction's commit menu and its "Quick
rebase" submenu (the user's live check, 2026-11-15; File Explorer, the control, read normally).
The rule now, as a WPF list box's item has the keyboard focus:

- The node that **holds** the focus is the focused element's, or, while a context menu or a menu
  bar's menu is open and takes the keys, the menu's (the submenu's once an entry of its own is
  highlighted: → or the pointer in it). The window tells the bridge the holder
  (`NotifyFocusChanged`), the menu once its part is in the tree, the element again when the menus
  close (`Window.UpdateA11yMenuFocus`); an element focus move while a menu holds is told then.
- A container whose items are its choices carries its **current item**
  (`AccessibilityNode.CurrentItem`): a list or a menu over an `IAccessibleItemSource` that
  publishes item nodes (`CurrentIndex`, by default `SelectedIndex`: a single-select list's
  selection, a menu's highlighted entry, a multi-select `VirtualListElement`'s cursor, which is its
  `SelectedIndex`), served on demand or not; and a menu bar (`MenuBarElement.CurrentTitle`, the
  title the keyboard is on, open menu or not). No diff carries it: the builder sets it, and the
  selection patch, the in-place refresh and the menu bar's patch (`MenuBarElement` tells
  `AccessibilityProperties.CurrentItem`) write it on the applied node in place.
- **A link in a text** is told the same way (2026-12-23, plan 25 step 2.3): a label, a rich text editor and a
  terminal publish a `Link` node for each link through `IAccessibleContentSource`, named by its text, with an
  Invoke (UI Automation), an action (AT-SPI) or a click (TalkBack) that follows it. A link that wraps has a box
  a line (`AccessibilityNode.Parts`), so a point beside its lines is the text's. The element holds the
  keyboard focus, and the link the keyboard is on is its current item (docs/FOCUS.md, "Links in text").
  **Limit:** a row of a plain `VirtualList` is one node with no children, so a reader comes to the links in it
  only when the row's label has the focus. Rows it should find links in need `RowsAreComposite`, or the
  link offered outside the list.
- The reader's **focus target** (`AccessibilityFocus.TargetOf`) is the holder's current item when it
  has one; else the current item of a list that takes the holder's focus
  (`VirtualListElement.TakesAncestorFocus`: the nearest focusable element above the list, named on
  the list's node as `FocusHolder`; Vesper's Detail list for its pane); else the holder. With no
  current item the container itself has it, as before.
- A list of **composite rows** (`RowsAreComposite`: no item nodes, its realized rows walked as the
  list node's children) carries a **current row** instead (`AccessibilityNode.CurrentRow`, an index
  into those children, behind its own flag so nothing that reads a current item changes): the row
  of `CurrentIndex`, else `SelectedIndex` (plan 17 round 21, question 91). The builder and the
  in-place refresh set it whenever the children change. A cursor move (`VirtualListElement` tells
  `CurrentItem`, or `IsSelected` where the selection is the cursor) is marked at the end of the
  accessibility phase (`Window.PatchA11yCurrentRows`), after the frame's walk or build. A row that is
  not in the tree yet (made again, or scrolled in and not realized) leaves the focus where it is
  until the refresh that brings the row in moves it, so the event goes out on a node a reader can
  read. A row with no node of its own (a box with no role, as Aperture's and Vesper's rows of tiles)
  leaves the focus on the list. A row with no name is named by its texts in order, as a button is;
  an app names a row whose texts read badly (Junction's folder rows: "src, 3 files").
- **UIA:** GetFocus answers the target (the item node's wrapper, or a `UiaVirtualItem` for an item
  served on demand); HasKeyboardFocus is true on the target only, so the holder answers false while
  an item stands for it; items answer IsKeyboardFocusable true. When the target moves the bridge
  raises HasKeyboardFocus false on the old one, true on the new, then the focus event on the new one.
  It reads the target when the holder changes and once at the end of each accessibility phase that
  applied anything (`IAccessibilityBridge.NotifyChangesApplied`), after the frame's events: an
  item's SelectionItem.IsSelected goes out before the focus moves to it, and a frame that opens a
  menu moves the focus once, to the menu's entry.
- **AT-SPI:** the same target; `state-changed:focused` 0 on the old target and 1 on the new one, the
  item's object says focused (and keeps it across applies, the holder's object does not), items are
  focusable. Orca reads each item so, in a list, a dropdown and a calendar (2026-12-25,
  docs/plans/24-reader-vm.md, 10).
- **A reader that attaches late hears the next move, on both bridges.** A tree built from nothing (a
  UIA client's first ask; a Linux reader that starts, or `org.a11y.Status` turning on, after the app
  had the focus) marks the focused node, and the bridge takes it as the holder, as the client takes
  the tree, with no event: Orca, as it starts, looks for the focused object in the active window
  itself. Until plan 17's round 17 the AT-SPI bridge cleared the holder there and waited for the
  window's next move, which a key in the list that had the focus never is: a cursor walk sent no
  focused state, and a selection move only its selected states, until the user tabbed away
  (`A11yAtSpiLateAttachTests`).
- A real element inside an open row (`OpenRow`) holds the focus itself, and is the target, as before.
- **Apps:** Junction's History list holds the focus while nothing else does (named "History", a Tab
  stop with no ring, as Meridian's History), and since plan 17's round 20 so does each view's list: the
  Files tree ("Files"), the Commit tree ("Files changed"), the Changes list ("Changes"), the Branches
  and Tags tables, each named. The tables' caret item is the reader's focus, as History's; in the
  trees and the Changes list, which have composite rows, it is the caret's row (since round 21: the
  reader was told only the list, and nothing on a key). Vesper's Detail list takes its pane's focus.
- **Cost:** nothing when no client listens. Per key: the patch compares one int per list
  (`ItemSelectionChanges`), writes it in place, and the bridge reads the holder's node and one or
  two dictionary entries; no walk, nothing allocated but the events and, for an item served on
  demand, the provider each event gets (as the selection's events already made). Building a tree:
  one flag test per node for the follower map (UIA's rebase, AT-SPI's walk), and the current item on
  each list node, in the fields it had. A composite list's key: a lookup of the list's node and a scan
  of its realized rows, no tree; with UIA two raises more a key (HasKeyboardFocus, the focus event),
  0.3 KB a Files key (10.9 → 11.2 KB), and nothing with no client (Junction, round 21 step 10).
- **Checked by a real client:** `HultUI.UiTests.ReaderFocusTests` registers a focus handler
  (`IUIAutomation.AddFocusChangedEventHandler`, FlaUI) in the test process: a focused list's
  selection move reaches it as the item, by name, with HasKeyboardFocus true, from a window that is
  never the foreground.
- **After the first listening round (2026-11-16, Narrator and NVDA on the `fixed` build):**
  - *One focus event a move.* The bridges take the holder when the window tells it
    (`TellA11yFocus`) and tell assistive technology at the end of the next accessibility phase,
    after its changes: F10 and Alt with a letter focused the bar, then its title a frame later, and
    the bar's event was read last ("Menu bar menu bar"). (A click that focuses and selects was not told
    with its selection by this: the press focuses, the release selects; see the second round.)
  - *A menu's entries are no SelectionItems* (Narrator said "selected" on each), as a Win32 or a
    WinUI menu's are not; a menu has no Selection pattern; on AT-SPI they are neither selectable nor
    selected. Lists keep theirs.
  - *The holder is no focus stop while its item has the focus:* it answers IsKeyboardFocusable false
    then (a menu bar's titles and a list's items true), as Vesper's file list and a context menu, which
    the readers walked item by item, are no focus stops; Narrator said "History list" and "Menu bar"
    again on every move in the two that were. The events, the ancestors and the runtime ids were the
    same in both (`TheFocussAncestors_AreTheSameProviders…`); this is the difference left, and the next
    listening round decides it. NVDA saying the window again on a Tab between Vesper's panes is the
    window's title changing with the active pane.
  - *A window that comes to the front* tells the reader's focus again
    (`IAccessibilityBridge.NotifyWindowActivated`, from `Window.RaiseActivated`), once per activation.
    With nothing focused in it the window's root is told, since 2026-12-25: such a window was silent at
    launch, by Alt+Tab and back from the tray, where a native one says its title
    (`docs/plans/24-reader-vm.md`, "A window with nothing focused"). On Windows a new
    window with nothing focused is told once the client that first met it has asked for nothing for 200 ms, at
    most a second after its first ask (`Window.A11yRootAsked`, `TellA11yActivation`): sooner, neither reader got
    the event. An activation up to three seconds before that first ask is told after it.
    The root also answers the window's title as its Name (`IUiaHostBridge.WindowTitle`), though Windows' provider
    for the window gives a client the same name: Narrator asks the root itself as it reads the focused element's
    ancestors, and without an answer it says the element only (`docs/plans/24-reader-vm.md`, §7.12).
  - *Positions:* item nodes, served items, menu entries (separators excluded) and menu bar titles
    answer PositionInSet and SizeOfSet; any other list item, menu item, tree item, tab or radio button
    its place among its parent's children with its role (the Fluent sample's five navigation items,
    which UI Automation counted as 6, 5 or 7). A row of a list of composite rows answers its item's
    place among the list's items, or, in a list with sticky rows, among its section's, a sticky row
    (a section's header) in no set (plan 17 round 22, steps 10 and 24).
  - *A new listing* relabels a list's items in place (an item's id is its place): a frame that takes the
    focus off an item tells no rename of it, so entering a folder in Vesper reads the new cursor only.
- **After the second listening round (2026-11-16, on e6474ef9):**
  - *A press holds the move until the release.* A click on the Fluent sample's "Personalization" read
    "Personalization, not selected, 2 of 5" (NVDA) and nothing on the release that selected it: the
    focus moves on the press, the app selects on the click, and neither reader speaks a SelectionItem
    IsSelected change. A focus move made by a pointer press is now told at the end of the frame its
    release is handled in, after the click's changes (`Window.BeginA11yPressHold` /
    `EndA11yPressHold`, in `TellA11yFocus`): one focus event, on the item, selected. Explorer selects
    on the press, which is why it reads "selected" there. Until the release the bridge has heard
    nothing, so UIA's GetFocus and HasKeyboardFocus answer the element the focus left (the applied tree
    marks the move at once, as for any move). The hold covers every tell of the press, an open menu
    closed by it included (the menu's closing tells the element then), and the latest one is told. It
    ends at the release whichever path takes it (a captured press, a text drag), at a drag's start, at
    a key, at another press that moves the focus, when the window comes to the front again (a release that went
    elsewhere), when no client listens any more, and after `Window.A11yPressHoldMaxMs` (1 s, asked for
    as an idle deadline) at the latest. Keyboard and programmatic moves are told as before. AT-SPI
    follows from the window: `state-changed:focused` at the release, after `state-changed:selected`.
    Cost: a reference compare and the listening query on a press that moves the focus, a field compare
    per tell; nothing allocated.
  - *A menu bar gives the keyboard back to nothing when nothing had it.* F10, Right, Right, Escape read
    "Menu bar menu bar" on Escape: with nothing focused before F10 (a click on the page clears the
    focus) the bar kept the focus, its node with no current title the reader's target. It clears the
    focus then (`MenuBar.Deactivate`): no focus event, HasKeyboardFocus false on the title, GetFocus
    answers the window, as before F10; with an element focused before, the element is told again, as
    it was (the Fluent sample's Home item, focused by a click: checked through the bridge and a real
    client).
  - *Vesper's Enter into a folder* tells one focus event, on the new folder's parent row, read "Parent
    folder", 1 of N, selected, whether the rows land in the same frame or a few later
    (`EnterFolderReaderFocusTests`); a folder that misses the 50 ms a navigation waits moves the pane
    over its waiting block and tells the pane, then the row when its rows land.
  - *App tests hear the real bridge:* `HultUI.Headless.HeadlessUiaReader` installs the Windows bridge on
    a hidden window of its own for a headless session, keeps every event it raises, and answers
    GetFocus, Name, IsSelected, HasKeyboardFocus and the place of an item as a client would.
- **Left:** a dropdown's open list keeps the focus on the dropdown; Vesper's Brief and Thumbnails
  views and its Synchronize rows mark their cursor with `AccessibleSelected` on elements the pane
  holds, which no rule above makes the target.

A move of a list's selection rebuilds no tree either (2026-10-11). The frame marks
`IsSelected` on the item nodes it changed, in the applied tree, and hands the bridge
those changes (`ApplyPatchedProperties`): the UIA wrappers take the new state and raise
SelectionItem.IsSelected, the AT-SPI objects take it and send state-changed:selected,
as a diff would have. A frame that rebuilds anyway tells the move in its diff; a list
whose node is not there yet, or whose items changed in number, is rebuilt. What else
the move changed (a scroll) is told by the coalesced layout refresh, as before.

A move of the caret or the selection in text made on request (the rich text editor's,
below) rebuilds no tree either (2026-10-24, plan 17 round 4). The editor asked for a
rebuild on every caret move while a reader listened: each arrow key built and diffed the
whole tree, 79 KB a key beside 300 rows, and the AT-SPI bridge made the whole document's
text, its lines and its boxes to read the caret from it, 475 KB a key at 5,000 blocks.
The frame takes the editor's new version of its text (`AccessibleTextVersion`, which
holds the caret's and the selection's offsets), puts it on the applied tree's node in
place and hands the bridges the move (`ApplyPatchedProperties`, a `TextSelection` change
whose previous node is a stand-in carrying the old version): UIA raises
Text_TextSelectionChanged, AT-SPI sends text-caret-moved and text-selection-changed,
reading the offsets from the versions. Now 1.0–1.2 KB a key on both, no tree built.

A keystroke in such a text rebuilds no tree either (2026-11-01, plan 17 round 6 step 11b):
the rich text editor's and the text area's. Each built and diffed the whole tree: 86.1 KB a
key in a 20-block editor beside 300 rows. The frame puts the new version on the node as for
a caret move and hands the bridges what the diff would have listed, the text first, then
the caret, each with the stand-in as the previous node: UIA raises Text_TextChanged and
Text_TextSelectionChanged, AT-SPI sends text-changed from the versions' characters and
text-caret-moved, from the published objects. Now 8.3 KB a key on both, no tree built.

A change of a leaf's own properties rebuilds no tree either (2026-10-24, plan 17 round 4):
a text input's value (a password field's bullets, never its text), a toggle (a check box,
a switch, `AccessibleToggled`), a range (a slider, a progress bar, a number field, a
playing video's scrubber, at its coalesced refresh), and a name, a description or an
expanded state. A leaf is an element with no children whose node has none. The frame
finds the leaf's node down its ancestors (each semantic one's node is a child of the one
above), makes the node again from the element with the applied node's box and offscreen
state, compares the two as the differ does, puts the new node in its place in its parent's
children (one reference write; a reader on another thread finds the old node or the new,
each whole) and hands the bridges the changes (`ApplyPatchedProperties`), in tree order
with any list selection or caret move of the same frame. The UIA wrapper takes the new
node and raises what a diff raises (ValueValue, ToggleState, RangeValue, Name, HelpText,
ExpandCollapseState); the AT-SPI object sets its name, description, value, range, checked
or expanded field (settable for these since this change) and sends the signal a diff
sends. Ranges waiting for their refresh are told by a leaf's patch, as by the rebuild it
stands for. Each change rebuilt and diffed the whole tree for one node: a keystroke beside
200 rows was 53 KB with UIA, a check box's click among 500 rows 87 KB; now about 1 KB each.

A leaf that offers text is patched the same way for its name, description, toggle or expanded
state (2026-12-05, plan 17 round 20): a text input, a text area or the rich text editor named by
its placeholder, a canvas or a terminal with a text source renamed. Its node is made again with
its text as a build takes it (the version its source has now, or the text it makes), so a
keystroke or a caret move in the same frame is told with the name, in a diff's order, by that one
node; a newer version that tells nothing (a layout, read-only) goes on the applied node in place.
Another text source or a version of another kind still rebuilds. The AT-SPI object takes the name
in place, as any leaf's. A placeholder change built and diffed the whole tree for one name.

Anything else rebuilds, as before: a role, an enabled state, a radio button's or a tab's
selection, a masked field revealed, an element with children (a button whose name is its
text), a box that becomes a node or stops being one, a leaf whose node is not in the tree
(inside a list that publishes its items, text a button takes for its name), a name,
description or expanded state under an ancestor named from its content (a button or tab
with no name of its own), more than 32 leaves in a frame, or a leaf's change while a focus
move waits for its node. A label's change marks layout: its name is patched, and the bounds
it moved (its own and its neighbours') are told by the coalesced layout refresh, as every
move is — or by its leading edge at once, when no refresh came in the last 100 ms. Two
consequences, both of the coalescing: a reader asking within 100 ms reads the old bounds, and a
node removed within the wait never had its new bounds told.

A change of the window's size has no leading edge (plan 17 round 12 step 3; the user's yes to question
47). While the size keeps changing — a live resize, a size a frame — the layout refresh and the open
overlays' wait until it has rested 100 ms (`Window._lastA11ySizeMs`), and tell the bounds once; a
single change (a maximize, a snap) is told 100 ms after it. A refresh every 100 ms of a drag raised a
BoundingRectangle change for every element that moved, each answered on the UI thread by 13 provider
calls and 13 QueryInterface calls (10–15 µs a raise in a real window). Real windows on NativeAOT, a
drag of 60 steps a frame (16 ms) apart and back, before → after: layout and structure walks Vesper
12 → 3, Junction 11 → 3, Meridian 11 → 1; BoundingRectangle raises 1,645 → 428, 599 → 181, 319 → 29;
provider calls (and as many QIs) 21,619 → 5,798, 8,567 → 3,133, 4,147 → 377; time in the raises 19.8 →
5.4, 9.9 → 2.8, 5.6 → 0.4 ms; bytes and frames the same. The walks left are the drag's structure changes
(rows coming into view, Junction's 33 structure events), told at once as before. Since plan 17 round 21
step 5 they no longer tell the boxes of the nodes they keep: while the size moves (within 100 ms of the
last change), a walk tells the nodes it adds, removes or makes again, each made with the box it has now,
and leaves every kept node's move to the refresh made at rest, which tells each of them once
(`AccessibilityTreeBuilder.LayoutRefresh.HoldMoves`). Each walk told every node it moved, about 106–139
a walk. Vesper's drag 540 physical px narrower and back in 24 steps each way, real window on NativeAOT
with a UIA client, before → after: BoundingRectangle raises 1,272 → 354, all events 1,316 → 398,
provider calls on the UI thread 93,320 → 26,028 (and QIs 103,798 → 28,932); headless 24 steps of 15 px,
532 → 110 narrowing, 536 → 115 widening. A resize in steps 100 ms apart rests at every step and is told
at every step, as before (Vesper 13 → 11.5 walks, 1,596 → 1,524 raises). A reader asking during the drag
reads the bounds told before it, and is told those the size came to rest at.

A dialog's backdrop is no button (2026-10-27, plan 17 round 6; the user approved what a reader
hears). A box with a click is inferred to be a button, named from its content, but not a box
one of whose children has the role `Dialog` (`AccessibilityTreeBuilder.InferRole`): that box is
the dialog's backdrop, and its click closes the dialog. It gets no role and no name, so a backdrop
in the app's own tree (Meridian's Options) is no node and the dialog is its parent's child, and
`Dialog.Show`'s scrim, which as the root of its overlay always has a node, is an unnamed UIA Pane
(AT-SPI panel) holding the dialog, with no Invoke. The dialog's own role, name and node are as
they were (no bridge exposes a modal state). Before, a reader heard every dialog and every command
palette inside a button named after all of their text (2,182 characters over 2,000 commands),
whose name changed with every keystroke; and a name change inside it was under an ancestor named
from its content, so it was never patched: a label ticking in a dialog every 50 ms over 1,000 rows
built the window's tree on every tick (UIA 283.9 → 1.4 KB a tick, AT-SPI 1,081 → 400, trees 40 →
0 in 40), and any label change in Meridian's Options did too (UIA 260.3 → 1.1 KB, AT-SPI 1,058 →
1.3; the in-place layout refresh failed there on "a node with children changed"). A palette
keystroke raises one Name change (the "… more" line's), not two: UIA 454.2 → 441.2 KB a key over
2,000 commands. A reader closes a dialog with Escape, or with a control of its own; the click
outside still closes it, and hit-testing is the element tree's, which this does not touch. The
rule looks at the backdrop's children only, which is where `Dialog.Show` puts its panel and where
Meridian puts its card. A backdrop whose card has no role is still a button named after the whole
card, so an app gives its cards the Dialog role. Vesper's cards have it since round 6, step 5 (each
named by its title, in `CommanderApp.Backdrop`): a copy's progress tick built the window's whole
tree before, and is patched now (ten ticks 50 ms apart: 10 trees → 0). Meridian's prompt ("New key",
"Secret …", "Import OpenAPI", "Discover an API") has it since round 6, step 7a, named by its title
(`BuildDialog`): a text change in it built the whole tree and is patched now (1 tree a change → 0).
Typing in its field built none before either; what changed there is what a reader hears, a dialog
where it heard two buttons reading the card. Junction's twelve cards (on nine backdrops: the
confirm and prompt, Options, the merge-request panel and its create card, to-dos, the repository
modal, the rebase card and the reword card over it, and the four panels of `PanelCard`) have it
since round 6, step 10b, each named by its title: a character in a card's field over 1,000 rows
with UIA 462 → 336 KB (−27 %), trees 1.3 a key → 0.05 (the field's first character, which brings
the footer's button to life).

A menu an app draws with elements (round 6, step 10b; the user approved what a reader hears).
`AccessibilityRole.Menu` is new: UIA's Menu control type, AT-SPI's menu. A box with a click is no
button when a child has that role, as when one has `Dialog`, so Junction's `BuildPopover` and
Meridian's are a Menu of MenuItems, where a reader heard the layer and the card as two buttons
named after every row, and each row as a button. An entry directly in a Menu is selected while the
pointer is on it (`Element.IsMenuEntry`, `IsHovered`, unless it sets `AccessibleSelected`): UIA
SelectionItem.IsSelected, its menu the selection container, and AT-SPI `state-changed:selected`,
patched into the applied tree with no tree built (`A11yPatchKind.Selected`), since the menu is in
the window's own tree and a move would otherwise build all of it, 1,000 rows of History beside it.
A MenuItem with no menu of its own now has Invoke on UIA and the click action on AT-SPI, which it
had neither of: a menu bar's title, which expands, keeps ExpandCollapse and gets the click only on
AT-SPI. Hover is all the selection these two menus have: they take no keyboard, as they did not
before, and Escape and a click outside close them as they did (Escape only in Junction, where
the window's key handler does it). A context menu, a menu bar's menu and a dropdown's list publish
virtual items instead, which every bridge read as a List of ListItems until round 7 (below).

A context menu and a menu bar's menu are a Menu of MenuItems (round 7, step 13; the user approved
it on 2026-11-02, question 2). `ContextMenuElement` has the role `Menu`, and the items it publishes
take their role from it (`AccessibilityTreeBuilder.ItemRoleOf`): UIA Menu (50009) and MenuItem
(50011), AT-SPI menu (33) and menu item (35), served on demand past 200 items on UIA and 2,000 on AT-SPI as well. A
dropdown's popup sets `List` again, as a combo box's list is a list, and is read as before. Only
the roles changed: each item keeps Invoke and SelectionItem on UIA (and Toggle for a choice in
force), the click action and the selectable state on AT-SPI, and the menu keeps the list's
Selection, Scroll and ItemContainer patterns as its items' selection container. A submenu's parent
item expands (ExpandCollapse, from the expanded state item nodes carry since the app-support merge) and has no Invoke, as a menu bar's title; every other entry keeps Invoke. The selection moves as it did
(round 5): the keys and the pointer select an item, told as UIA's SelectionItem.IsSelected change
and AT-SPI's `state-changed:selected`, patched with no tree built. The keyboard focus stays where
it was when the menu opened, since the items are not focusable; since 2026-11-15 the open menu holds
the reader's focus and its highlighted entry has it (the focus event, AT-SPI `focused`; "The
reader's focus is a list's or a menu's current item", above). The recording bridge's streams for a context-menu, a menu-bar and a dropdown
walk differ in the roles and control types alone, the dropdown's in nothing.

**Live reader check (still to do).** NVDA and Narrator follow a menu by focus, and these items move
by selection, so what a reader says has to be heard. In the Fluent sample (its MenuBar and a
Dropdown) and Vesper Commander or Junction (a right-click on a file), with Narrator, then NVDA,
then Orca on Linux:

1. Alt (or F10), then Down on the first title: the menu opens on its first item. Expected: "menu",
   then the item's name and shortcut, "menu item", and its place ("1 of 6") where the reader counts
   it; no "list".
2. Down, Down, Up: each move says the newly selected item, "menu item", its place, and "checked" or
   "not checked" on a choice. A separator is skipped and not counted.
3. Right: the next title's menu opens on its first item, said as in 1.
4. Enter on an item runs it; Escape closes the menu and the reader goes back to the title.
5. A right-click on a file opens its context menu; Down says the first item as in 1. Shift+F10 or
   the Menu key on a commit in Junction's History opens the commit's menu on its first item, said
   as in 1; Escape says the commit again. Opening Junction's Branches (5) or Tags (6) says the caret's
   branch or tag; Shift+F10 opens its menu as in 1, and Escape says it again. Opening Files (7),
   Commit (3) or Changes (4) says "Files", "Files changed" or "Changes"; Shift+F10 in Files and
   Changes opens the cursor's or caret's row's menu as in 1, Escape says the list's name, and in
   Commit it opens nothing (its rows have no menu).
6. A dropdown (the Fluent sample's "Never / When plugged in / Always"), opened with Down, Enter or
   a click: "list", then its value, "list item", as before this step.

The check ran on 2026-11-15 with Narrator and NVDA: neither said anything on a move in a menu
or a list (both follow focus only), and "Menu bar" was all Alt+V gave. The fix is the reader's
focus on the current item (above); the same steps are to be heard again, with Orca on Linux.

A disabled item is read as disabled (plan 17 round 8, step 2; the user approved it on 2026-11-03,
question 11). Until then every item node was made enabled, so a reader offered a dimmed "Paste" as
one to run. `IAccessibleItemSource.ItemIsEnabled(index)` (a default member: true, so no source has
to change) says whether an item can be used, and `ContextMenuElement` answers it from
`ContextMenuItem.IsDisabled`: a context menu's, a menu bar's menu's and a dropdown's popup's entry
alike, though a dropdown's values are never disabled today. The item node carries it, so UIA's
IsEnabled is false and AT-SPI leaves out the enabled and sensitive states; an item served on demand
reads it from its list, as its label is read. A change of it is patched by the in-place walk, as a
change of an item's label, toggle or selection is, and told as UIA's IsEnabled property change and
AT-SPI's `state-changed:enabled` and `state-changed:sensitive`.

A dialog with nothing focusable in it takes the focus itself (round 6, step 5): the panel, not a
Tab stop, so a reader is told the focus is on the dialog, named by its title. It was on the scrim,
which since the scrim stopped being a button is a pane with no name.

What holds the keyboard focus has to be a node, or a reader is told the focus is on nothing (plan 17
round 9, step 15, fixed in the apps). A focusable box with no role or name is no node
(`AccessibilityTreeBuilder.IsSemantic`), and the bridges are told a focus move only between nodes.
Vesper's pane, the Tab stop that holds the focus while the cursor walks, was such a box: every Tab and
click told nothing. It is a group (UIA Group, AT-SPI panel) named after its side and its folder,
"Left pane, Downloads", with the pane's content under it. Its name changes with the folder, so a
navigation with a reader built the tree where it was walked in place (a node with children whose own
name changed, which the walk did not take): 60 files, Enter and Backspace, 0 → 1 tree and +20 KB a
navigation with UIA (209 → 230 KB), the same on AT-SPI; nothing without a reader, and no cursor key
builds one (0 trees a key in Detail, Brief and Thumbnails, as before). Since plan 17 round 10 step 10
the walk takes it (below), and a navigation builds no tree again. Tab, which Vesper takes to
switch panes, moved the active pane but left the focus on the one it left, so a reader was told
nothing; the focus goes with it now, and a reader is told the pane it reached, then (in Detail) its
cursor's item, selected, with no tree built: a Tab without a reader 71.60 → 71.68 KB.

In Brief and Thumbnails a cursor key told a reader nothing (step 15): a Brief cell was a box with no
role or name, so no node, and a thumbnail tile was in a row of a list that publishes its rows as
items, one item named by all the files on it. Since step 15b each cell and tile is an item
(`ListItem`) named after its entry ("f003.txt", "docs, folder", "Parent folder"), and the cursor's is
selected, set with the ring (`ShowCursor`, which the ring's `Restyle` runs when a key moves it with
no build); the thumbnail list's rows are composite (`RowsAreComposite`), so its tiles are read as
they are; and the window marks an item's selected state on its node with no tree (below). A reader
is told on every cursor key the item left, not selected, and the item reached, selected, and on Tab
the pane, then its cursor's item, as in Detail. 60 files, 40 keys: 0 trees a key in Detail, Brief and
Thumbnails with the tree, UIA and AT-SPI readers, as before; KB a key the same (Brief 2.21 / 2.33 /
2.21 / 2.33 → 2.49 off / tree / UIA / AT-SPI, Thumbnails 1.97 / 2.06 / 1.85 / 1.81 → 1.96). The
name is what these views show, the entry's name and a folder said to be one: not the size and date,
which they do not show, nor a mark, which the colour shows. A mark in the name renames the item, a
node with children, and the tree is built for that with a reader: tried, 0 → 1 tree and +26–34 KB a
mark (Space), where a mark is walked in place with no tree now, as before (in Thumbnails 6 KB less
than before, with no row labels to make). Detail's row says the mark. The cost is a navigation's,
with a reader only: each cell is a node over its icon and name, and the tiles and their parts are
nodes where a row was one (+34 and +95 nodes a navigation): Brief 237 → 250 KB with UIA (254 → 270
AT-SPI), Thumbnails 262 → 294 (265 → 313); without a reader a navigation is within 0.5 KB. Thumbnail
rows off screen are not in the tree, as in any composite list; they come in as they realize.

Synchronize (F9) told a reader nothing of its cursor either: each row is a button named by what it
shows ("f003.txt 11 B 11-10 06:38 → 11-10 04:38 4 B f003.txt"), a role inferred from its click, and the
cursor was only its fill and ring. Since plan 17 round 10 step 7 a cursor key there builds nothing and
moves the ring on the live rows, as in Brief; each row sets its role (`Button`, as the window marks a
selected state in place only for a role the app set) and says whether it is the cursor's
(`AccessibleSelected`), set with the ring. A reader is told on every cursor key the row left, not
selected, and the row reached, selected, with no tree; the tree is the one it was, every node and name,
with the selected state added.

Focus that goes nowhere is the other half: an element holding the focus goes, and nothing takes it.
Meridian's prompt and question (cards in its own tree, not `Dialog.Show`, which gives the focus back
itself) took it into their field or button and let it go with the card: Escape out of "New request"
left no focused element, and a reader was told the focus on nothing. They give it back as they close
(`ReturnFocusToModalOpener`): to what held it when the card opened, while the card's field still has
it, so a reader is told one move, the field to the "New request" button; a submit gives it back
before its action runs, so an action that focuses something of its own wins. 0 trees, as before;
66.07 → 66.10 KB an open or Escape without a reader. The Request tab's "reveal (5 s)" button goes
as the values show, with the focus its press gave it; the response's tabs are focusable now (no Tab
stop, no ring, `TabIndex` −1), so a click focuses them as it does a button, and the reveal hands the
focus to the Request tab: a reader is told the button, then the tab, where it was told the button,
then nothing. 0 trees; 75.6 → 76.1 KB the click without a reader, one probe step (the focus moves
to the button and back to the tab, where the button's removal only dropped it). Meridian's History
walks its rows from the app's key handler, whatever holds the focus, and opened with nothing
focused: a reader heard the rows' selection move in a list it was not in. The list (named "History")
takes the focus when the view opens and is a Tab stop; it takes no key itself, so the keys are as
they were, and draws no ring. A reader is told the list on opening, then each key's two rows as
before, with the focus on their list: 0 trees a key (300 sends, 16.08 → 16.10 KB a key without a
reader, 16.55 → 16.57 with UIA), the opening 645.7 → 646.1 KB.

The coalesced layout refresh builds no tree either where a build would make the same nodes
(2026-10-26, plan 17 round 5). A node keeps its box where it sits in the content of the scroll
views above it (`UnscrolledRect`: the element's box less a sticky shift or an overlay's origin),
and its box on screen (`BoundingRect`) is that less the offsets of the scroll views above it, read
up its parents, summed from the root down as the builder sums them: the same value as before, and
a scroll is one scroll view's offset. When the refresh comes due, the window walks the elements
against the applied tree by the builder's own rules (`AccessibilityTreeBuilder.TryRefreshInPlace`:
the nodes it would make, flattened where it flattens, a list's items, described content). Where
every node is the one a build would put there, it writes what changed in place — a box moved in its
content, an offscreen state, a scroll view's offset and geometry, a text's new version, a leaf made
again for its own properties as a leaf's patch makes it — and hands the bridges the changes the
build's diff would have reported, in its order (`ApplyPatchedProperties`; a scroll's previous node
is a stand-in carrying the old offset). A list's selection, a caret or a leaf told since is in that,
and a list's item labels are compared as the diff compares them. A wheel turn over 1,000 rows built
and diffed 3,001 nodes (43 KB); a reader walking a list at its own pace, a ticking elapsed label and
a label's edit beside 1,000 rows built one tree each (79–174 KB); now 0.2–8 KB, the same events.
Since 2026-11-03 (plan 17 round 7 step 7) the walk also takes children added, gone or moved, and a
frame whose elements' children changed (rows a key made again, a row scrolled in, a node added) is
refreshed by it too, where it built the whole tree at once. A node's children are paired as the
differ pairs them: by position while the ids agree, then by id (`AccessibilityTreeBuilder.ChildWalk`,
with the applied children not found yet in a dictionary the refresh keeps). A child the applied tree
does not have is built as a build builds it, and only that subtree; an applied child the elements no
longer have is removed; children that stay in another order mark the parent reordered. Items added
to or gone from a list's end (an item's id is its place), and the focused row an item holds, are
taken the same way. Items added past the end with no row (below the window) change no element, so an
item-rows patch asks for the walk itself when the list has more items than labels it kept for a
reader and the first new one has no row (plan 17 round 12 step 3, a bug fix the user approved,
question 48): 1 or 3 items appended to a 200-item list were not told (the reader's tree 200 items, a
build 201 or 203, no walk after 360 ms); now in the patch's frame, by 1 walk and no tree. The labels
kept grow to the items' number, so a list served on demand asks once per append. The labels kept stay
when the rows are made again (`InvalidateRows`, another theme or scale; plan 17 round 13 step 5 (a), the user's
choice, question 52): a label reads its item alone, and one that reads other state comes as a new delegate when
that state changes, which lets the labels go and asks for the walk. Junction's History made its 1,000 labels again
at each of its start's four row-shape changes. The refresh hands the bridge `ApplyChanges` with the diff a build would make, in
its order: the nodes added, each subtree in order; the nodes removed, deepest first, the top one's
parent a stand-in that keeps the children it had (`AccessibilityNode.ChildrenStandIn`), where AT-SPI
reads the child's old index for its `children-changed:remove`; the parents reordered; the property
changes. Each changed node's new children go in with one reference write of a new array
(`ReplaceChildren`), before the leaves made again, whose index is their place among the new children;
the old array is never written again. The bridges take the diff as they take a build's: UIA rebases
its wrappers on the same tree, AT-SPI's objects stay and the new ones are cached. Junction's Changes at
300 files, Down with UIA: 155.6 → 116.6 KB a key and 1.55 → 0 trees; the wheel at 120 ms a notch 51.3 →
25.9 KB; Aperture's library Down 286.1 → 260.4, the same nodes added and removed and the same AT-SPI
signals. A test switch, `Window.AccessibilityBuildsEveryRefresh`, makes every refresh build the tree,
for tests that hold a refresh made in place to a build.
Since plan 17 round 10 step 10 the walk also takes a node with children whose own properties changed
(Vesper's pane, named after its folder; a tab named by its label, with a close button in it): it makes
the node again and carries the applied node's children over to it, the same nodes
(`AccessibilityNode.CarryChildrenOf`), walks them under it as under the node it replaces, and puts it in
that node's place, the children taking it as their parent just before (`AdoptChildren`); a child
removed has the old node for its parent, as a diff has it. The bridges key their objects by id, so the
node's UIA wrapper and AT-SPI object take the new node and tell the change a build's diff tells. The
window's property observer sends a change of the name or the description of an element with children
to that walk, in the frame (`_a11yWalkDue`), where it built the tree. KB a navigation with a reader
(Enter into a folder of 5 files, Backspace out), tree / UIA / AT-SPI, 1 → 0 trees, the same events in
the same order: Detail 1,000 files (2,105 nodes) 453.0 / 542.0 / 675.7 → 322.6 / 411.6 / 556.9, Brief
453.1 / 492.5 / 537.0 → 336.2 / 375.6 / 420.3, Thumbnails 356.7 / 374.4 / 393.1 → 249.9 / 267.6 /
286.2; at 60 files 8–12 % less. Junction's Commit button, named by its label with a count of what is
staged and with its icon a node of its own, 2 → 0 trees a stage or unstage of one file (670 → 623 KB
with the tree). A rename alone walks the tree and builds nothing: 3,005 nodes, 0 KB. A node made
again is walked as any node is: a leaf that has children now (Vesper's path button in an archive,
whose icon is a node there, and so is its text) gets them built as a build builds them, and a node
whose name now takes the text inside it, with no other node under it, loses its children as a diff
removes them; each failed the walk, which a renamed pane then reached on every descent into an
archive.
Since plan 17 round 13 step 5 (c) the observer sends that walk a box's click handlers coming or going
too (`AccessibilityProperties.ClickHandlers`, internal): a box with no role of its own is a button
while it has one (`InferRole`), so its first click handler added in a window, or the last one a
rebuild's patch drops, adds its node, removes it or makes it again, and nothing on screen changes.
The walk's frame is asked for and draws nothing; a button's, a scroll view's or a list's role stays,
and asks for none (`ClickDecidesRole`). Such a change was told only when something else walked or
built the tree: in MiddleClickAutoScrollTests, rows given a click handler after mount reached the
reader at the scroll's layout refresh five frames on, and the frame a hover move drew before round 13
step 2 only hid that from the staleness audit (it walked nothing).
Where a build would make other nodes than a walk can, it builds the tree, as before: a described
node or a list's item with children whose own properties changed, a list whose items cross the number
they are served on demand from (the bridge's: 200 on UIA, 2,000 on AT-SPI), described content in another number,
the root's own node, or a change no diff tells (whether a node is focusable, another text source). An
overlay opened or closed in the walk's frame is no such change since plan 17 round 14 step 7: its part
is put in under the root node or taken out first, and the walk takes the tree with the parts there are
now; the part's nodes go in the walk's diff after the walk's own, as in a build's, and when the walk
then cannot be made in place, the root node gets its children back and the tree is built. A node's selected state, selected or not before and after, is no
such change: the walk writes it in place and tells it, children or not. A frame something else asks
a tree of (a property no patch takes, the first frame a reader is there) builds it too. A composite
list's own selection move was such a property, and a kept composite row whose `AccessibleSelected`
changes (the suite's composite walk, 1.0 tree a key). Since round 7 step 8b the first asks nothing
(the list's node has no selected state: its rows tell it, made again or told), and the second is
marked on the applied tree and told as a menu entry's is (`TryPatchA11y`); Junction's Changes caret
walk builds no tree for either.

Which selected states are marked on the applied tree with no build (the window's property observer,
`Window.AccessibilityObserverAdapter`; plan 17 round 9 step 15b and round 10 step 1): a menu's entry
(`IsMenuEntry`); a row directly in a composite list (its parent says `RowsAreComposite`); an item, an
element whose `Role` is `ListItem`, wherever it is: a cell of a grid a view lays out with boxes
(Vesper's Brief: columns of cells in a scroll view), a tile in a composite list's row (its
Thumbnails); and a button, an element whose `Role` is `Button`, wherever it is: one of a set the user
picks from that a click moves the selection between on the same elements (Meridian's Discovery map:
endpoint rows, which a detail pane follows). The role is the one the app set (`Element.Role`), not one
the builder infers: a `ButtonElement` or a box with a click handler and no role of its own still
builds the tree. Each must say selected or not before and after (`AccessibleSelected` set both
times: one that starts or stops saying it builds the tree), and its node must be in the applied tree
where its ancestors say (else the tree is built, as for any patch). The layout cannot tell a grid or
a set of rows from any other boxes, so the role the app gave is what says it is one of a set. Its
selected state goes on its own node and nothing else a build makes reads it, so the mark is what the
build's diff would report. What else the same change did is told on its own path: a leaf's new name
patched with the mark, a label's or the children's change by the in-place walk, which then writes the
mark itself (above); either way in tree order, as the diff lists them. Any other element's selected
state — a tab (its panel follows), a radio button, a role the app did not set — still builds the
tree, which also tells what came with it. Vesper's Brief, 60 files, with UIA: a cursor key 36 KB and
a tree with that change alone, 2.2 KB and none with the rule. Meridian's map, a click with UIA (JIT,
headless): 60 endpoints (253 nodes) 92.7 → 58.4 KB, 600 (1,873) 343.9 → 81.8 KB, 2,000 (6,073)
973.9 → 121.1 KB, a tree a click → none, against 58.1 / 81.5 / 120.8 KB with no reader; a reader is
told the same events in the same order.

Threading: UIA may call provider methods from worker threads. Either marshal
to the UI thread, or snapshot values onto the wrapper at construction/diff
time (preferred — matches the design above and avoids cross-thread element
access). Since 2026-10-24 (plan 17 round 4) every read a client makes answers
from the element's node in the applied tree, which never changes once applied (a leaf
whose own properties changed gets a new node, put in place of the old one, above) but for
what a layout refresh writes in place since 2026-10-26: a box, under a version a reader on
another thread checks so it reads the old box or the new, whole; an offscreen state; a scroll
view's offset, viewport and content size, replaced as one object; and since 2026-11-03 a node's
children, replaced as one array (a node removed keeps its parent and its own children, so a client
holding it reads a node that is no longer listed, whole):
properties and patterns alike — a text input's value, a toggle, a range, a list
item's selected state, a list's selection, a scroll view's percents (the node
carries its viewport and content size, `AccessibilityNode.ScrollExtent`). Pattern
reads went to the host (`IUiaHostBridge`), which found the element with a walk
of the live element tree on the client's thread, unsynchronized with the UI
thread (on a 1,533-element page a check box's toggle visited 1,532 elements),
and answered what the element was now, not what the events had told: the
RangeValue pattern and its Value property disagreed until the range's coalesced
refresh, and a switch's Toggle pattern said indeterminate. A scroll refresh's
percent event read the scroll view the same way on the UI thread. The host's
read members stay, unused.

### Step 4 — Linux AT-SPI2 bridge

New project: `src/HultUI.Platform.Accessibility.Linux/`.

- TFM `net10.0`. Reference `HultUI.Core`.
- `PackageReference Include="Tmds.DBus.Protocol" Version="0.21.2"` (or current).

Files:

- **`AtSpiConstants.cs`** — interface names (`org.a11y.atspi.Accessible`,
  `Component`, `Application`, `Action`, `Value`, `EditableText`), role enum
  mapping (AT-SPI uses its own `Role` enum — map from `AccessibilityRole`).
- **`AtSpiBus.cs`** — connects to the AT-SPI bus. AT-SPI has two buses: call
  `org.a11y.Bus.GetAddress` on the session bus to discover the a11y bus
  address, then connect to that bus. Implement as a `Connection` from
  `Tmds.DBus.Protocol`.
- **`AtSpiObject.cs`** — base for exported D-Bus objects. Each
  `AccessibilityNode` exports at `/org/a11y/atspi/accessible/<id>`.
- **`AtSpiAccessible.cs`** — implements the `Accessible`, `Component`,
  `Action` interfaces for a node. Navigation via parent/child queries returns
  object paths; clients fetch them lazily.
- **`AtSpiApplication.cs`** — root object at
  `/org/a11y/atspi/accessible/root` implementing the `Application` interface.
  Registers with the AT-SPI registry via
  `org.a11y.atspi.Socket.Embed`. Its one child is the window
  (`/org/a11y/atspi/accessible/window`, role `frame`, 2026-12-25): the window's title is its name, it has
  the state `active` while the window is in front, and `window:Activate` and `window:Deactivate` go out from it. The
  node tree's root is this object, so the controls are its children. Orca looks for an active window
  there at every key; without one it forgets the focus and says no change in the focused control.
- **`LinuxAccessibilityBridge.cs`** — the `IAccessibilityBridge` impl.
  - `IsActive` returns true once registration with the AT-SPI registry
    succeeds **and** `org.a11y.Status` says assistive technology is on
    (`IsEnabled` or `ScreenReaderEnabled`, which Orca and accerciser set; the
    bridge watches the property — subscribed before its first read since 2026-10-24, so a
    change between the two is not lost, and the first read goes through the same one-at-a-time
    reader as the changes'), as Qt does (2026-10-10, plan 17). The bus is
    reachable in every GNOME and KDE session, and an active bridge rebuilt the
    tree and sent AT-SPI every change with no reader running: a keystroke in a
    603-node form cost 385 KB against 3.2 KB with no bridge. When the status
    turns on, the window builds the tree afresh and the bridge publishes all of
    it (a cache-add per object, a cache-remove for anything published before that
    went while it was off) and takes the focus the tree marks, with no signal
    (2026-11-19); when it turns off, nothing is built or sent.
    `HULTUI_ACCESSIBILITY=1` (`AccessibilityClients.Force`) turns it on for a
    client that never sets the status — a plain pyatspi script, `samples/AtSpiVerify`.
  - `ApplyChanges(diff)`:
    - Added → export new `AtSpiAccessible` on the bus, emit
      `children-changed::add` signal on parent.
    - Removed → unexport, emit `children-changed::remove`.
    - PropertyChanged → emit `PropertyChange` signal (AT-SPI marshals specific
      property-name strings like `"accessible-name"`, `"accessible-value"`).
    - **Order (2026-10-12, plan 17).** A caching client (libatspi, under Orca) puts a cache-add's
      object at its index in the parent's cached children *in place of* what is there (growing
      the list past its end), and a `children-changed:add` takes the child out and puts it back at
      its index. So a frame sends its cache-removes and `children-changed:remove` first, then one
      `children-changed:add` per added object in the order of its parent's children, then the
      cache-adds, which find each object in its place. A run of added objects that ends the
      parent's children gets one signal, for its first (a bulk append stays one signal). Before,
      the cache-adds came first with one signal per parent, and an object added anywhere but at
      the end took a sibling's place: `[A, B, C]` with X after A read `[A, X, C]` in a live pyatspi
      client; with X and Y, `[A, X, Y]`. `AtSpiClientCache` in the Linux bridge tests models those
      rules.
    - **Reorders (2026-10-13, plan 17 round 4).** For each parent in `diff.Reordered`, one
      `children-changed:add` per child that is not where a caching client's list has it, in the
      order of the parent's children, each naming its index (the client's list is the previous
      snapshot's children less those that left the parent); added children of that parent are put
      the same way, and a run of added children that ends its children keeps one signal. `[A, B, C]`
      reversed is two signals, a swap one, a rotation two, at most one per child but the last.
      Before, a reorder sent nothing and libatspi kept the old order: all seven shapes checked live
      in WSL (reverse, swap, rotate, last to front, and a reverse with an insert, a removal or an
      append) read the old order; now all 17 insert and reorder cases match. UIA raises
      `ChildrenReordered` on the parent, as it did.
    - **Geometry from the node (2026-10-26, plan 17 round 5).** An object reads its box and its
      offscreen state from its node when a client asks (`AtSpiAccessible.Node`; GetExtents,
      Contains and the state set read the box once, as it is now). A layout refresh made in place
      (above) moves boxes, scrolls views and takes nodes out of view in the applied tree and sends
      nothing for a move or a scroll, so its patch keeps every object and points a leaf's object at
      the node made again for it. The objects were made again for every node on every refresh to
      copy the geometry: 772 KB a wheel turn over 1,000 rows, 301 KB a key of a reader's walk
      beside details, 518 KB a label's edit beside 1,000 rows; now 0.2, 0.8 and 0.4 KB.
    - **Objects kept by element (2026-11-02, plan 17 round 6 step 15).** The bridge keeps its
      objects in a concurrent map by element, as the UIA bridge keeps its wrappers, instead of
      making every object again on every apply (about 265 bytes a node). An apply walks the new
      tree once, points each object at its node and takes what changed
      (`AtSpiAccessible.Refresh`: what `From` would make, written only where it differs), makes
      objects only for new nodes, keeps a parent's list of children while its children are the
      same elements, and lets go of the objects of nodes that went (those the diff removed, then
      any the walk did not reach): such an object answers nothing (UnknownObject) and drops its
      node, which reaches its whole old tree. What the signals are worked out from is noted before
      the objects take the new tree (a reordered parent's old children, an expanded state before,
      a served list's children before), so the signals are the same: the same stream, byte for
      byte, over the perf suite's 190 scenes, and over seven test suites (1,054 app tests compared
      with their temporary folders, ports and boxes masked) wherever the window handed the bridge the
      same changes; a live pyatspi client's cache read the same in all 39 steps. The bus thread reads each
      property whole: a string, an array (replaced, never written over) or one word; a parent's
      children read while a reorder is applied are the old list or the new. AT-SPI apply, headless:
      a dialog's label tick over 3,006 nodes 797 → 0.2 KB, a palette key 816 → 11.4 KB, a list
      filtered below 1,000 rows 843 → 2.5 KB, a row added to 1,000 rows 808 → 25 KB (the parent's
      list of 3,000 children, made again). What is still made per node is the object of a node
      that is new: a kept tab's page coming back (900 nodes) costs 290 KB, as its nodes left the
      tree with the page. Time: the walk costs less than the objects it no longer makes on the
      large trees (palette key −6…−8 %, filtered list −9…−12 %, added row −5…−8 %, dialog tick
      flat); a kept tab's page coming back is +2.5 % on NativeAOT (its 900 objects go into and out
      of the concurrent map).
  - `NotifyFocusChanged` → emit `StateChanged::focused` true/false signals on
    the old/new nodes, and `window:activate` if needed on the root.

### Step 5 — Platform dispatch

- Factory in new file `src/HultUI/AccessibilityBridgeFactory.cs`:
  - On `OperatingSystem.IsWindows()` → return `WindowsAccessibilityBridge`.
  - On `OperatingSystem.IsLinux()` → return `LinuxAccessibilityBridge`.
  - Else → `NullAccessibilityBridge.Instance`.
- `HultUI.csproj` gains conditional `ProjectReference` for each platform
  assembly guarded by `$(RuntimeIdentifier)` / `$([MSBuild]::IsOSPlatform(...))`
  so AOT publishing doesn't drag in the wrong one. (If this gets messy, just
  reference both unconditionally — each has `SupportedOSPlatform` and the JIT
  will skip loading the other.)

## Test strategy

- **Unit tests for diffing** — `AccessibilityTreeDifferTests` in
  `tests/HultUI.Core.Tests/Accessibility/`. Add/remove/reorder/property-change
  cases. Table-driven. `AccessibilityTreeDifferModelTests` diffs thousands of
  random tree pairs and compares every entry with the differ as it was before
  it paired children by position, kept in the test as the model; bridges raise
  events in diff order, so the order is part of what must not change.
- **Tree builder tests** already exist — extend for new node fields
  (`IsFocusable`, `IsToggled`, `Value`).
- **Manual verification**:
  - Windows: run `HultUI.Samples.TodoList` or `HelloWorld`, open
    `Inspect.exe` (Windows SDK) or Accessibility Insights for Windows, verify
    tree shows elements, names, roles. Toggle a checkbox via the tool.
  - Linux: run a sample, open `accerciser`, verify tree. Run `orca` and
    alt-tab in — it should announce the window title and focused control.

## Virtualized lists

A `VirtualListElement` only materializes on-screen rows as elements, so the a11y
tree would otherwise expose just those. `IAccessibleItemSource` (implemented by
the list) lets the accessibility layer expose every item as a `ListItem` under a
`List` (a `Row` under a `Table`, for a `TableView`), with labels from item data (`AccessibleItemLabel`), scroll-adjusted
positions, and activation (`OnActivateItem`) — so assistive tech can read,
navigate, and act on the whole list at any size. Built in increments, all done:

- **Increment 1 (done):** expose all items — read & navigate. Eagerly materializes
  each item as a `ListItem` node.
- **Increment 2 (done):** activation — a `ListItem` exposes the UIA Invoke
  pattern; its synthetic id routes back through `IAccessibleItemSource.ActivateItem(index)`.
- **Increment 3 (done):** on-demand provisioning for large lists. Above
  the bridge's number of items (below) a list is marked
  `IsVirtualItemContainer` and emits no child nodes; the bridge synthesizes a
  fresh `UiaVirtualItem` per navigation result (identity via the stable
  `VirtualItemId` runtime id, so no caching), resolving name/count/selection
  from the list itself, which the list's node carries (`AccessibilityNode.ItemSource`,
  2026-10-24; it went through `IUiaHostBridge`, which first found the list with a
  walk of the element tree), and bounds from the node's viewport and scroll at
  the item height. Nothing is built eagerly and scrolling recomputes
  bounds on demand rather than re-emitting per-item events — verified with a
  100k-item list (navigate, hit-test, invoke all instant). The cap is now just a
  fast-path switch, not a ceiling.
- **Increment 4 (done, plan 17 round 5 step 14: d385bc89, 65a62779, f8ee170c): told and served
  the same on both bridges.**
  Until then a list over 2,000 items told a screen reader nothing when its selection moved
  (40 moves over 3,000 items: 0 events on either bridge, where 1,500 items raised 80), and
  AT-SPI could not reach its items at all (the list's object had no children). Now the list's
  node carries its items' number and the selected indices (`AccessibilityNode.Served`, read
  whole on any thread), and a change of either is the node's own:
  `AccessibilityProperties.ItemSelection` and `ItemCount`, with the node as it was for the
  change's previous node. Both are patched in place like an item node's `IsSelected` (no tree
  is built for a move: 0 trees per 40 moves, as before), told by the layout refresh made in
  place, or reported by the differ between two trees.
- **Increment 5 (done, plan 17 round 16 step 3; the user's question 64 (a), Windows only): the number
  is the bridge's.** UI Automation serves a list over **200** items on demand
  (`WindowsAccessibilityBridge.MaxEagerVirtualItems`); AT-SPI keeps **2,000**
  (`LinuxAccessibilityBridge.MaxEagerVirtualItems`). Orca reads a list of 3,000 served on demand as it does a
  short one (2026-12-25); a lower number for AT-SPI has not been measured since;
  any other bridge has the builder's 2,000 (`AccessibilityTreeBuilder.MaxEagerVirtualItems`). A bridge
  says its number through the internal `IEagerItemsLimit` (no API: `IAccessibilityBridge` is public); the
  window reads it as the bridge is put in (`AccessibilityTreeBuilder.MaxEagerVirtualItemsOf`) and builds,
  patches and refreshes in place by it, overlays' parts (menus, a dropdown's popup) too. A bridge that
  wraps another one (`HeadlessUiaReader`, the perf suite's rigs, the tests' `Active` wrappers) says the
  other one's. Why UIA: a client asks for an item when it reads it, so an item nobody asks for costs
  nothing, where an item node is built, diffed and told on every change; and a list keyed by index whose
  contents change in place renamed every item to the desktop's listener, each Name change about 13
  provider calls. Real windows, NativeAOT, with this desk's listener (ac6ae140 → the change, UI-thread
  bytes): Junction's start 2,212.3 → 1,835.7 KB; Commit → History 600.0 → 270.2 KB; a ref move with
  History shown 1,314.7 → 598.8 KB, 1,002 → 3 Name raises, 13,186 → 199 provider calls, 1,086 → 86
  wrappers kept; Vesper's start in a 1,000-file folder 951.5 → 603.5 KB, a move between two 1,000-file
  folders 504.7 → 293.7 KB (the first 1,029.0 → 334.6), 1,003 → 3 raises, 13,052 → 52 calls; its viewer
  opened 1,664.1 → 1,041.4 KB. A key move in Vesper's list of 1,000 files costs 1.2 KB more (17.4 → 29.7
  KB for 10): each of its events gets a provider made for it. AT-SPI stays: its clients keep a copy of each item they read, so a rename has to
  be told, and a served item's is not (below).

What a reader hears of a list served on demand that a list of item nodes told otherwise (UIA):

- **A rename of the item the reader's focus is on** (History's row 0 when a commit lands under it,
  Vesper's list relabelled in place as a folder is entered): one Name property change on the item, with
  its new name, and no focus event, as an item node's rename told. The bridge keeps the name of the
  reader's focus while it is a list's item and reads it again at the end of each accessibility phase
  that applied something (`NotifyChangesApplied`): one label read a frame, while the focus is on such an
  item, without keeping it (`IAccessibleItemSource.PeekItemLabel`, internal: on the UI thread a list on
  item rows keeps the labels it gives, in an array as long as the list, 24 KB at every switch back to
  Junction's History, 480 KB for 20,000 items). It tells it when the item is served now or was then: a list that crossed 200 has new item nodes,
  or none, and no diff tells the rename. A move tells no rename of the item it leaves: the focus event
  carries the new item's name. Checked by a real client: `ReaderFocusTests` (a property handler hears it
  once; the focus handler hears no move).
- **A rename of any other item** is not told; a client reads its name when it asks, as before. A
  list of item nodes tells it only of an item a client was given (round 19 step 10, above).
- **A list crossing 200 items** builds its tree whole once (item nodes on one side, none on the other);
  the reader's focus stays on its current item by the same id, with no focus event.
- **A row that holds the focus** (an inline editor) gives a list over 200 item nodes while it is open:
  a crossing as the row opens and as it closes.
- Menus and a dropdown's popup over 200 entries are served on demand too, and read as before (the
  focus event on the highlighted entry, no SelectionItem on a menu's).

What a screen reader gets for a list of 3,000 items:

| | UI Automation | AT-SPI |
|---|---|---|
| The list's children | `UiaVirtualItem`s, made per navigation result, as before | `ChildCount` 3,000 (was 0); `GetChildAtIndex` makes an item's object the first time it is asked for and keeps it while the list serves its items; the bridge still publishes the list's object alone (2 objects for the window) |
| An item's name, check state | read from the list when asked | the same |
| An item's selected state, the list's number of items | from the list's node: what the events told | the same |
| An item's box, offscreen | from the list's viewport and scroll (`AccessibilityNode.TryGetServedItemBox`), where its node would be | the same, in device pixels |
| A move of the selection | `SelectionItem.IsSelected` on the item that had it and the one that has it, in item order: the same 80 events on the same items as 1,500 items | `state-changed:selected` on the two items, in item order: the same 80 signals as 1,500 items |
| Items added or removed | `ChildrenBulkAdded` / `ChildrenBulkRemoved` on the list, as for item nodes | one `children-changed` for the first item that came or went, a `cache-remove` for each item object a client may hold past the new end (made for it, named in a signal, or every one after `GetChildren`), and the list's `cache-add` again, which sizes a caching client's list of its children (libatspi's rule, seen live in round 3) |
| An item a client holds after it went | `UIA_E_ELEMENTNOTAVAILABLE`; after the list shrank to 200 items or fewer, it answers from its item's node (the same runtime id) | disposed by the `cache-remove`; its path is unknown |
| Crossing the bridge's number either way (UIA 200, AT-SPI 2,000) | item nodes added or removed under the list, as before; the reader's focus stays on its item | the items keep their paths and objects: no `cache-remove` for an item that is still there |

Where it differs from a list of item nodes:

- **A relabelled item is not told**, but for the one the reader's focus is on, on UIA (above). Its
  name is read when asked. A UIA client reads it live anyway; an AT-SPI client that already fetched
  it keeps its copy until it asks again (an item node's change sends `accessible-name`). Telling it
  would mean keeping a label per item a client holds and comparing them on every refresh.
- **UIA raises no `ElementSelected` / `ElementAddedToSelection` events**, and neither does the
  item-node path: both raise the `IsSelected` property changes only.
- **No `manages-descendants` state** on the list's AT-SPI object. With it, libatspi would
  stop keeping a list of the list's children and Orca would expect
  `active-descendant-changed`, which neither path sends; left out so a reader treats 3,000
  items as it treats 1,500. Heard with Orca (2026-12-25): "Lines, List with 3000 items, Line 3", and each move at
  once. Its one cost there: when a window comes to the front with nothing focused in it, Orca walks the whole tree for
  the focus, 3.4 s with 3,000 rows. The keys pressed meanwhile are said after it. AT-SPI's Collection interface
  would answer that in one call; the bridge has none.

The cost of telling (Release probe, 40 moves over 3,000 items, KB per move; recording
bridge / UIA / AT-SPI): 4.01 / 4.01 / 4.01 → 4.68 / 5.04 / 5.42, where 1,500 items
cost 4.43 / 4.79 / 5.24. O(1) a move: the list's node, a stand-in for it, the selected
index, one event per item that changed; nothing for the items nobody asked for. In the perf
suite's walks over 3,000 item rows: 24.4 → 24.7 KB/op with the recording bridge, 24.8 with
UIA, no row slower.

The refinements once listed here are built: the UIA `Scroll` pattern, `ItemContainer`'s
`FindItemByProperty` and the container-level `Selection` pattern, whose selection is the node's.

## Patterns & properties supported

Elements expose these to UIA today (property/pattern → how to opt in):

- **AutomationId** — `AutomationId("id")` (stable test selectors).
- **IsEnabled** — `Enabled(false)` on any element disables it and everything inside it (2026-12-23, plan 25
  step 2.1): UIA IsEnabled, AT-SPI enabled and sensitive, Android's enabled, on each node in it, the items
  of a list and the nodes of a web page included. The action router refuses a reader's invoke, toggle, select,
  expand and set-value there. A WebView2 page's own UIA tree belongs to the browser's window, and is not marked.
  `AccessibleEnabled(false)` marks one element unavailable (a button an app builds from a box, drawn
  disabled; 2026-11-16) and refuses the same actions on it. As `aria-disabled` it changes nothing else: focus,
  pointer and keys stay.
- **Read-only** (2026-12-23, plan 25 step 2.1) — `ReadOnly()` on a text field, text area, rich text editor,
  combo box, number, date or time field: UIA ValueIsReadOnly (and the Value and RangeValue patterns'), AT-SPI state
  `read-only`, no `SetText` on Android. A change raises the property or the state once. An editable field has AT-SPI's
  `editable`, which no field had before: Orca takes a text without it for a read-only one. A field's
  text pattern stays, so its text can be read and selected.
- **Name / HelpText / ControlType / IsEnabled / bounds** — from role + name. `Role`,
  `AccessibleName`, `AccessibleDescription`, `AccessibleExpanded`, `AutomationId`, `Name` (the
  name's fallback) and a check box's, radio button's or switch's `Label` tell the window when they
  change (2026-10-12, plan 17), as a toggle does, and the next frame tells the reader: UIA Name,
  HelpText, ExpandCollapseState; AT-SPI accessible-name, accessible-description,
  state-changed:expanded. A component's rebuild patches these onto the elements it keeps, and
  patching a box, a text or a canvas marks no layout, so a rebuild that changed only one of them
  was told nothing (Aperture's "Quality: …" box, VideoPlayer's Play/Pause). An `AutomationId`
  change raises no event; the tree that carries it is applied, so UIA answers the new id.
  A role change (a group that becomes a dialog) is a `Role` property change in the diff, first
  among the node's: UIA raises ControlType and LocalizedControlType property changes, AT-SPI sends
  `property-change:accessible-role` (not for the application's own object). The differ never
  compared roles before, and a caching AT-SPI client kept reading "panel" (seen live in WSL).
  A button's `IsEnabled` tells the window too (2026-10-13, plan 17 round 4): UIA IsEnabled, AT-SPI
  `state-changed:enabled` and `state-changed:sensitive`. It marked only the button's style, so set on
  the live button (a `Ref` write) it was never told — a caching AT-SPI client kept it enabled (seen
  live in WSL) — and through its owner's rebuild only when the layout refresh its patch brought came
  due.
- **A button named from its texts** has none without them, and falls back to its tooltip (2026-12-22;
  before, a tooltip reached no reader): an icon-only button names itself (`AccessibleName`), since a
  tooltip often explains more than a name should. Elsewhere a tooltip is the description
  (`AccessibilityTreeBuilder.ResolveDescription`). One that drops its label in a narrow window
  names itself as the labelled one reads, its count included, or a reader hears a button named ''
  there and every resize across the breakpoint renames it (Junction's compact chrome: eleven Name
  raises a crossing in the Commit view until plan 17 round 15 step 9).
- **Headings** (2026-12-22, plan 25 step 1.5a) — `Heading(level)`, 1 to 9: UIA HeadingLevel (80051 to
  80059; every other node answers 80050, none, as WinUI's do) on a Text control, AT-SPI role `heading`
  with the object attribute `level`, Android's heading flag. The role alone is level 2 (ARIA's
  default). A change is a HeadingLevel property change on UIA and `attributes-changed:level` on AT-SPI,
  0 when the level is gone (on an empty value libatspi 2.60 tells a client that caches attributes none of
  them again; seen live). A heading in the rich text
  editor is no node but a run of its text: UIA's StyleId attribute (70001 to 70009, Normal 70012, and the
  "mixed" value over several), as Word has it, and AT-SPI's `paragraph-style` with the style's name, as
  LibreOffice has it. Android's editor is one node, so its headings are not told there.
- **How rich text looks** (2026-12-28, docs/plans/16 stage 5) — the font, its size in points and weight,
  italic, underline, strikethrough, the colours, the alignment and the kind of paragraph, as they are drawn:

  | | UIA attribute | AT-SPI attribute |
  |---|---|---|
  | Font, size, weight | FontName, FontSize, FontWeight | `family-name`, `size`, `weight` |
  | Italic | IsItalic | `style`: `italic` or `normal` |
  | Lines | UnderlineStyle, StrikethroughStyle: 1 or 0 | `underline`: `single` or `none`; `strikethrough`: `true` or `false` |
  | Colours | ForegroundColor, BackgroundColor | `fg-color`, `bg-color`: `r,g,b` |
  | Alignment | HorizontalTextAlignment | `justification` |
  | Kind of paragraph | StyleId and StyleName | `paragraph-style`, but for a plain one |

  UIA's Format unit is a run of one format, and a heading is always one of its own. AT-SPI's names and
  values are GTK's. Any other text (a label, a text area, the terminal) has no attributes of its own.
- **A form's fields** (2026-12-22, plan 25 step 1.5b) — `LabelFor(ref)`, `AccessibleRequired`,
  `AccessibleError`. The label's words are the field's name on every platform. The rest:

  | | UIA | AT-SPI | Android |
  |---|---|---|---|
  | Label | LabeledBy, on the field | relations `labelled-by` and `label-for` | none: TalkBack would say the words twice |
  | Required | IsRequiredForForm | state `required` | `setFieldRequired` from API 36, "Required" in the state description from 30 |
  | Invalid | IsDataValidForForm false | state `invalid-entry` | `setContentInvalid` |
  | Message | HelpText, before the description | the description, before the element's own | `setError` |

  Every UIA node answers IsRequiredForForm and IsDataValidForForm, as WinUI's do. The message is in HelpText
  and not behind DescribedBy, which NVDA does not read (plan 24, 7.4), and needs no element of its own that
  way; so AT-SPI gets no `error-message` relation, which has to point at one. A change raises the property,
  the state or Android's error change once; the HelpText once also when the description changed with it, since
  NVDA reads out each on the focused field. A label's new words are its field's Name change. A change on a
  field alone makes its one node again; a label's walks the elements in place, and builds no tree.
  Not covered: a required or invalid field in a web page on Linux, which `CefAccessibleTree` does not map.
  `Field.New(label, control)` (2026-12-23, step 2.2) draws all of it and sets it. Its message is a text of its own for a
  reader that walks the page, and the control's `Error`. A new one is announced when the control has been left; on the
  focused control NVDA and TalkBack read the change themselves.
- **Acting through a pattern** (2026-10-22) — every pattern below that changes something
  queues the change for the UI thread (`AccessibilityActionRouter`) and makes it through the
  element's own handler, as the pointer, a key or a paste would: the same events, the same
  refusals (a disabled button stops its own click, a read-only text area refuses a paste). So a
  test or a script can drive the app without sending input: press, toggle, set a field, open a
  dropdown and pick from it, open a submenu, scroll a row into view. An overlay shown or closed
  (a menu, a dropdown's list, a popover) rebuilds the tree on the next frame; it marked only
  paint dirty, so a menu opened by a key or from code never reached UIA.
- **Invoke** — buttons, column headers, menu items, links and list items (routes to
  click/activation).
- **Toggle** — checkboxes, switches and toggling buttons (`AccessibleToggled`), by a click;
  ToggleState is the tree's (a switch answered indeterminate, and its Toggle did nothing).
- **ScrollItem** — anything a scroll view or a list holds, and the items of a large list:
  `ScrollIntoView` scrolls each view holding it, innermost first (a list item into its list,
  then the list into its views), the least distance that shows it.
- **Value** — text inputs and text areas. `SetValue` replaces the value as a paste over Ctrl+A
  does: one edit Ctrl+Z takes back, told through `TextChanged`; a read-only text area or rich
  text editor says `IsReadOnly` and refuses it with `UIA_E_ELEMENTNOTENABLED`. A change of it is told as a UIA ValueValue property change and an
  AT-SPI `accessible-value` signal, as Chromium tells an `<input>`'s. Not for a node that also
  offers text (below: the rich text editor, the terminal) (2026-10-10): its change is told as a text
  change only (UIA `Text_TextChanged`, AT-SPI `text-changed`), and its value is read on request
  (the ValueValue property and the Value pattern). A rich text keystroke raised a ValueValue change
  carrying the whole document (749,017 characters, ~1.5 MB as a BSTR) and an `accessible-value`
  with it over D-Bus. Chromium raises no text in a contenteditable's ValueValue change (Blink does
  not send the value of a non-atomic text field, `ax_object.cc`; `ax_platform_node_win.cc` answers
  ValueValue only from that value, `browser_accessibility_manager_win.cc` raises it for
  `VALUE_IN_TEXT_FIELD_CHANGED`), and on Linux sends `accessible-value` only for a range value
  (`ax_platform_node_auralinux.cc`, `OnValueChanged`). A multi-line `TextArea` offers text too
  since 2026-10-24 (below), and its keystroke is a text change: it raised a UIA ValueValue and
  an AT-SPI accessible-value carrying its whole text on every keystroke (121,744 characters at
  2,000 lines), the rule the user approved for it in plan 17's round 3.
- **IsPassword** — a `TextInputElement` with `Masked` set (2026-10-05). Never the text: any
  process in the session can ask UIA for it, not only a screen reader. On UIA, since
  2026-12-18, its value answers as a Win32 password edit's (ES_PASSWORD) does: a ValueValue that
  is not supported (UIA's reserved value) and an empty string from the value pattern, and a
  keystroke told as a text change and a ValueValue change with no value, no caret move
  (question 99 (a); from 2026-12-07 it gave the bullets as value). Its text pattern is a WPF
  PasswordBox's: the bullets only, one a character, with their caret boxes, so NVDA's Backspace
  reads the one it deletes and says it ("circle"), as for a PasswordBox; with no text pattern, as
  a Win32 edit has none (round 22 step 10), it said nothing (round 22 step 24). On
  Linux the node takes AT-SPI's `password text` role (40) and its bullets as text and value, as
  GTK's password entry gives its invisible characters, and masking or revealing a field sends
  a `property-change:accessible-role` signal; nothing the bridges read holds the value.
- **SelectionItem** (`IsSelected` + `Select`) — list items (`VirtualListElement.SelectedIndex`).
  Each item node carries its selected state (2026-10-10), and setting `SelectedIndex` tells the
  window, so a move is an IsSelected change on the item that had the selection and the one
  that has it (UIA property events, AT-SPI `state-changed:selected`), marked on the applied
  tree without a rebuild (2026-10-11, see the focus move above). Before, a move that
  scrolled nothing changed no node and no reader was told.
- **ExpandCollapse** — any element with `AccessibleExpanded` set (an expander, a popover's
  anchor, a dropdown, a date picker) and a menu item with a submenu
  (`IAccessibleItemSource.ItemIsExpanded`/`SetItemExpanded`). Expand/Collapse go through
  `IAccessibilityActionHost.ExpandCollapseElement`: a dropdown or a date picker opens and closes
  as Enter and Escape do (they open on a press, not a click, so the click the pattern used to
  send did nothing), a submenu through its menu, anything else by its click. A dropdown's open
  list is a list: its rows offer Invoke and SelectionItem, which commit the row. A change raises the
  ExpandCollapseState property event (2026-10-05), and on Linux the node carries AT-SPI's
  `expandable` state, plus `expanded` while open, with a `state-changed:expanded` signal —
  before that, Orca read every expandable node as a plain button. A node that stops being
  expandable (`AccessibleExpanded` back to null) or starts sends `state-changed:expandable` as well
  (2026-10-25, plan 17 round 5), and `expanded` only when that bit changes: only `expanded` was
  sent, so a caching client (libatspi) kept "expandable" for good (seen live in WSL).
- **An editable combo box** (`ComboBoxElement`, 2026-12-07) — role `ComboBox` (UIA ComboBox,
  AT-SPI combo box) with `AccessibleExpanded` true while its list is open, kept true across a
  rebuild. It is a text field: its text is offered as a text input's, and on Windows it offers a
  writable Value whatever its value (a dropdown keeps its read-only one), from the node's one-line
  text (`AccessibleTextVersion.TellsValue`). Expand opens its history, Collapse closes the list.
  The open list is a `List` of `ListItem`s whose selected item is the highlighted row. The focus
  stays in the field and HultUI has no active-descendant support, so each highlight is also
  announced (polite) while a reader listens; the spinner of a slow completion is not announced.
- **Table column headers** — role `ColumnHeader` (UIA HeaderItem, AT-SPI table column header),
  Invoke/click sorts (`TableView<T>`, 2026-10-05); in External mode it asks the app, the name
  follows the app's answer (several keys: "sort key 1 of 2"), and the answer is announced once
  (2026-11-22).
- **Tables** (plan 25, step 3.2, 2026-12-24) — the list a `TableView` makes has role `Table`, its items role
  `Row`. Its columns are one object on its semantics (`AccessibleColumns`), which every bridge makes the cells from
  when a client asks; the tree has no node for a cell, except in the row that holds the focus, whose elements have nodes
  anyway.
  - **UIA:** DataGrid (Grid, Table) > DataItem > Text (GridItem, TableItem, ScrollItem), as WPF's `ListView` with
    columns has. The headers are the header cells' own nodes, beside the list. Row and cell providers are made for
    each ask, with a runtime id of the row's id and the column's own number.
  - **AT-SPI:** table (Table) > table row > table cell (TableCell), at the path `<row's id>_<column's number>`. A client
    keeps what it reads, so the bridge remembers the cells it gave (`_cells`), takes them back when they go, and
    publishes the rows a client holds again when the columns change, as libatspi sizes a row's list of children by that.
  - **Android:** `GridView` with `CollectionInfo` of rows and columns; a row is one item across all the columns.
  - **Changes:** another set of columns is `AccessibilityProperties.Columns` on the table. A width is no change:
    a cell's box is worked out when it is asked for.
- **Tabs** — per W3C Core-AAM 1.1 (2026-10-05). Role `TabList` is the strip: UIA `Tab`,
  AT-SPI `page tab list`. Role `Tab` is one tab: UIA `TabItem`, AT-SPI `page tab`; it is
  named from its content, as a button is. Role `TabPanel` is the content shown for a tab:
  UIA `Pane`, AT-SPI `scroll pane`. (`Tab` used to be UIA's strip type and `TabPanel`
  AT-SPI's tab list.) `TabsElement` uses all three: each header is a tab with
  `AccessibleSelected` set, and the panel is named after the tab it shows. Its headers are kept
  across a switch, so a reader is told the selection moved rather than the tabs being replaced,
  and they are keyboard-reachable the ARIA way: Tab stops at the open tab, arrows move and open
  (2026-10-05). A tab moved within its strip, by key or by drag, announces its new place
  ("docs, tab 3 of 5"), because a reorder of children sends no AT-SPI signal and a caching
  client keeps the old order.
- **Selected** — `Element.AccessibleSelected` (`null` = not selectable) for one of a set —
  a tab; a `RadioButtonElement` is selected when checked. The node's `IsSelected` gives UIA
  the SelectionItem pattern (a tab's container is its strip; `Select` clicks the element, a
  radio too, which clears the rest of its group)
  and its IsSelected property and change event, and AT-SPI the `selectable` and `selected`
  states. AT-SPI's `selected` used to come from `IsToggled`, which no radio or tab carried,
  so neither was ever announced as selected.
- **IsOffscreen** — nodes (and virtual items) clipped out of the visible viewport,
  from the scroll-adjusted bounds vs. the window ∩ ancestor scroll viewports ∩ the content
  boxes of ancestors that hide their overflow.
- **Bounds cut to what is drawn** (2026-12-18, plan 17 round 22) — a node's box is cut to the
  content box of every ancestor that hides its overflow on either axis, as drawing and the
  pointer's hit test cut its element, up to the nearest scroll view above (whose content moves
  under them): the builder's walks keep the cut beside their `Place`, changed only where an
  element hides its overflow or a scroll view starts, and the build, the refresh in place and
  the open row's patch all cut the same way. A box without a node that neither scrolls nor hides
  its overflow still ends the refresh's `MatchChild` in a plain call to its children: work after
  that call (putting the cut back) cost the refresh of a 1,000-row tree 3–6 %. A node such a box hides entirely has a box of
  no size at the box's edge and is offscreen. A scroll view's viewport cuts nothing, as before:
  a row scrolled out keeps its whole box and is offscreen. Every
  bridge reads the cut box (UIA's BoundingRectangle and ElementFromPoint, AT-SPI's extents,
  Android's bounds and hit test). A panned line's box (`HorizontalPan`) is its cell's width plus
  what there is to pan, so its rectangle ran past its cell by the offset on the left and by
  what was left on the right: a reader's highlight covered the line numbers and the next
  column, a click at its centre missed the line, and a point on a line number found the line.
- **Scroll** — scroll views and virtualized lists; read scroll percent/view size
  and programmatically scroll (`SetScrollPercent`, `Scroll` by line/page). A scroll
  is the scroll view's own change (2026-10-08): the differ compares a node's bounds
  within its scroll views (each scroll view node carries its `ScrollOffset`), so a
  node that only scrolled is not reported, and the scroll view reports
  `ScrollPosition`. UIA raises a `VerticalScrollPercent` or `HorizontalScrollPercent`
  property change on it, as Chromium does for a scroller
  (`ui/accessibility/platform/browser_accessibility_manager_win.cc`,
  `SCROLL_VERTICAL_POSITION_CHANGED`), where it raised a `BoundingRectangle` change
  for every node on screen (133 per rebuild over 1,000 rows). A node that moved or
  resized within the view still raises its bounds change. AT-SPI sends nothing for a
  scroll, before and after, as Chromium (`browser_accessibility_manager_auralinux.cc`
  ignores both scroll events) and GTK do. Bounds, the offscreen state and the Scroll
  pattern's percents and view sizes are read from the current tree when a client asks.
- **RangeValue** — `SliderElement` (and anything implementing `IRangeValueElement`);
  read/set the value and its bounds. Each node carries its range (`AccessibilityNode.Range`,
  2026-10-10), so a move is a `RangeValue` change: UIA raises a RangeValue.Value property change
  with the value (Minimum, Maximum, SmallChange and LargeChange when those change), as Chromium does
  for `RANGE_VALUE_CHANGED` and its min/max/step events (`browser_accessibility_manager_win.cc`),
  and AT-SPI offers `org.a11y.atspi.Value` (MinimumValue, MaximumValue, MinimumIncrement,
  CurrentValue, settable, and Text) on a slider, a progress bar and a number field, with a
  `property-change:accessible-value` signal carrying the number, as GTK 4 does
  (`gtkatspicontext.c`) and Chromium does only for a range value (`ax_platform_node_auralinux.cc`,
  `OnValueChanged`). A number field's text change and its number change tell AT-SPI once, with the
  number. Before, a slider or a progress bar that moved told nothing on either platform, and AT-SPI
  had no Value interface: a keyboard user moving VideoPlayer's Seek slider heard nothing.
  A `ScrollbarElement` (2026-11-21) is a range value too, with the `ScrollBar` role: UIA's
  ScrollBar control type with the RangeValue pattern, AT-SPI's scroll bar (48) with Value; its
  value is the scroll position, in the app's unit.
  The RangeValue pattern answers from the node, as the RangeValue properties do (2026-10-24):
  it read the live slider, ahead of what was told.
  A range can move on every frame — a drag, a download, a playing video, a key held down — and
  each refresh rebuilt the whole tree, so the window tells a range's change on the leading edge,
  then at most every 250 ms, then once with the value it came to rest at (`Window.A11yRangeCoalesceMs`).
  Since 2026-10-24 a refresh patches the range's node in place (above) instead of rebuilding.
  250 ms is how often Chromium moves a playing video's scrubber (`html_media_element.cc`,
  `kMaxTimeupdateEventFrequency`; `media_controls_impl.cc` leaves its aria-valuetext alone on
  `timeupdate`). A progress bar moved every frame for two seconds is told 8–10 times, not 120.

Not yet wired (candidates): container-level `Selection` (needs a SAFEARRAY of
providers), a UIA `ItemContainer` on virtualized lists.

## Text and announcements (built 2026-10-04, the terminal's seams A1 and A2)

- **Text (A1).** An element offers `AccessibleText` through the internal
  `Element.AccessibleTextSource`: the text, its lines, a caret, a selection, the
  visible part, and where each character is (`AccessibleTextGeometry`). The node carries
  the snapshot the tree was built with, and the source, which the bridges read on their
  own threads between rebuilds. The differ compares snapshots and tells `Text` (with the
  previous node, so a bridge can describe the change) and `TextSelection`.
  - **Made when asked (2026-10-10).** A source whose text is costly to make on every rebuild
    (`IVersionedAccessibleTextSource`: the rich text editor's) gives the tree an
    `AccessibleTextVersion` instead, which the differ compares without making the text, and the
    node's `Text` and `Value` are made from it on the first ask. The bridges read a node with a
    source through the source, its value on request (UIA's ValueValue property), so nothing makes
    the text unless a reader asks or AT-SPI needs it to describe a change. A reader reading makes
    each next version's text from the layout as it is taken; when only the caret or the selection
    moved since a version whose text was made (the same document, width, theme, scroll, read-only
    state and blocks on screen), the new text is that one's with the new caret and selection,
    sharing its text, the tables of its lines and paragraphs and its geometry (2026-10-24, plan 17
    round 4): a caret move in a 5,000-block document made 474 KB of text each time, now 1.3 KB.
  - **Lines and paragraphs (2026-10-07).** A paragraph is a `'\n'`-separated run. A line
    is a paragraph unless the element says where its text wraps (`lineStarts`), and then
    it is a line as drawn, which is what a word processor's reader means by one.
  - **Windows:** the text pattern, `ITextProvider2` and `ITextRangeProvider`, as native
    vtables like the other patterns. Units: character (a surrogate pair whole), word (a
    run with the blanks after it), line, paragraph; format (but in a rich text, see
    How rich text looks) and page take the next larger one, as UIA asks. Ranges never move onto the
    empty end. `Select` (2026-12-22, plan 25 step 1.5a) selects the range in a field, or
    places the caret at an empty one, read-only fields and selectable labels included, through the router as
    TalkBack's does (`IUiaHostBridge.SetSelection`); a password, a disabled field, a
    terminal and a canvas refuse it (`UIA_E_INVALIDOPERATION`). Text changes raise
    `Text_TextChanged`, caret and selection moves `Text_TextSelectionChanged`.
  - **Linux:** `org.a11y.atspi.Text`, its answers in `AtSpiText` (plain functions,
    tested without a bus), and `TextChanged` insert/delete, `TextCaretMoved` and
    `TextSelectionChanged` signals. A sentence is a line; a paragraph granularity is a
    paragraph. A client sets the caret and the selection too (2026-12-22): `SetCaretOffset`,
    `AddSelection`, `SetSelection` and `RemoveSelection`, in an enabled field, read-only or
    not, and in a selectable label, through the router as TalkBack's does (`IAccessibilityEditActions.SetSelection`); a
    password, a disabled field, a terminal and a canvas answer false. One selection at a time,
    by GTK's rules: a second is not added, and an index that names none is refused; removing
    it leaves the caret where it is. The answer waits until the UI thread has selected (one
    frame; the bus thread does not wait), because Orca reads the text back at once: its cut
    from braille copies the selection it just made, and flat review says whether the caret
    moved. Orca's source has it call all four (`ax_text.py`), for braille routing, cut and
    panning, say all, flat review and its own selection commands. Checked with a pyatspi
    client (`samples/AtSpiVerify/atspi_selection.py`), not with Orca itself. Offsets are in
    characters (code points), as AT-SPI means them, in every answer, setter and signal
    (2026-12-23); the text and the rest of the framework count UTF-16 units, and `AtSpiText`
    turns one into the other from a list of the text's surrogate pairs
    (`AccessibleText.SurrogatePairs`), empty for most texts, found once a text and kept while
    only the caret or the selection moves.
  - **Who offers it:** the terminal, and the rich text editor (docs/plans/16, stage 5):
    its blocks as paragraphs, its drawn lines as lines, a picture as its words, a table's
    cells in reading order, made on the UI thread from its layout. Its boxes follow
    scrolling without a new snapshot. Checked from outside with Windows' own UI Automation
    client on the Fluent sample: lines, paragraphs, words, boxes, a point to a word, and
    the caret. And `TextArea` (2026-10-24, plan 17 round 4): its rows as lines, its
    `'\n'`-separated runs as paragraphs, its caret and selection, each character's box from
    where the area draws its caret, for the rows on screen and one either side (the rest
    spaced at the average width there; one ask of the render context a row, `IRenderContext.TextCaretXs`, since round 5: asked a character at a time, a keystroke with a reader reading cost 704 KB at 2,000 lines, now 309). Made on request from a version, as the editor's: the
    string by identity, the caret, the anchor, the rows and the part on screen; a keystroke
    is a text change (UIA `Text_TextChanged`, AT-SPI `text-changed` with what was inserted
    and removed, from the strings the versions hold, no tables made for it), never a value
    change; a keystroke and a caret move are patches with no tree built; a caret move was never told before; its
    read-only switch reaches the text a reader reads. In both, a character's box runs
    between its two caret places, so where the direction changes a box can span a run.
    And a canvas, through `CanvasElement.TextSource` (2026-11-21): an app that draws
    a document itself (a file viewer too large to lay out) hands it the visible text as
    immutable snapshots, with the Document role, and calls `NotifyTextSourceChanged`.
    And single-line text inputs (2026-11-26, plan 20 phase 6): the value as one line, its caret
    and selection. Their boxes since 2026-12-07 (plan 17 round 21): the x of each character
    boundary of the value as shown (one `TextCaretXs` ask, the same x the field draws its caret
    at), placed where the line is in the window less the field's scroll. The array is made on
    the UI thread only once a reader has asked where something is: that first ask answers no
    boxes and has it made (posted from a bridge's thread), and while a reader keeps asking, each
    next version's is made as the version is taken, with the scroll the frame will give the
    caret, so a box read as a keystroke is told is where the frame then draws it. A field no
    reader asks makes none (no client, or one that only listens: 0 bytes more a key, 8 bytes a
    version for the version's link to the field); one that asks pays 4(n+1) bytes a version
    (about 0.35 KB a keystroke at 68 characters) and nothing a caret move. An empty range is
    the caret's place, of no width; a range is one box from its leftmost to its rightmost
    boundary. A masked field's text is its bullets and its version holds the length, not the
    string; the mask going on or off is a version of another kind, so it tells no text change.
    And selectable labels (2026-12-31), as WinUI's `TextBlock` with `IsTextSelectionEnabled` and GTK's label are: the
    label keeps its role and its name, and has a read-only text beside them, with its caret and selection. A plain label
    offers none. Its lines are the paragraph it draws and hit-tests with, so a line to a reader is a line on screen; one never drawn
    (scrolled out of view) is laid out on the UI thread once a reader asks for its text. Boxes: a line's own numbers are read on any
    thread; the x of each character is asked of the shaper on the UI thread, a line at a time, once a reader has asked about that
    line, and that first ask is answered with the characters spread evenly over it. A move of the selection is a patch, with no tree
    built. New words tell the name and the text. AT-SPI has the state `selectable-text` on it; TalkBack is told its
    selection and may set it. A selection a reader makes gives the label the keyboard focus, as the mouse's does, so Ctrl+C copies it. In a
    `TextSelectionGroup` each label tells its own part, and has the caret (-1 otherwise) only while the loose end is in it.
- **Announcements (A2).** `Element.Announce(text, politeness)`: a UIA notification
  (`UiaRaiseNotificationEvent`, activity `HultUI.Announcement`; polite is
  `NotificationProcessing_All`, assertive `ImportantAll`), an AT-SPI 2.46
  `Object:Announcement`. Given to the bridge after the frame's tree is applied, from the
  element's node; nothing is kept while no reader listens; an element not in a window
  yet says it once a window takes it. Toasts announce their message (an error
  assertively); the terminal announces new output. An announcement builds no tree (plan 17
  round 21 step 5): the frame it asks for tells it from the node in the applied tree, and an
  element with no node there yet (one announcing as it mounts) has the elements walked in place
  first. Each built and diffed the whole window's tree: headless with a UIA reader, a toast
  beside 500 labels 434 → 395 KB, a tab moved in its strip 42 → 28 KB; Junction's own toast in a
  real window, a11y phase 14.1 → 1.2 KB, the same notification heard.
- **Found on the way:** the Windows bridge never told `AccessibilityClients` that a reader
  listened (only the Linux bridge did), so content that describes itself only while one
  listens never did on Windows; it reports from `UiaClientsAreListening` now (since plan 17
  round 16, once a client has asked for the root of one of the app's windows). The Linux
  bridge advertised `org.a11y.atspi.Value` for every string value, with no handler behind
  it; AT-SPI's Value is a number, and it is no longer advertised. (Since 2026-10-10 it is, for a
  range, with its properties answered: see RangeValue above.)

## The gate on Windows (plan 17 round 16, built 2026-11-18)

`UiaClientsAreListening()` says yes on any desktop with a UI Automation client, and this desk always
has one that takes events and never asks for a window's root (0 root asks in 16 launches of
Junction and Vesper). For it every window built its tree, kept it up to date and raised every
change, about 13 provider calls an event: a ref move in Junction with History shown was 55 % bridge
bytes. The user decided to gate it (plan 17 questions 50 and 66).

- **A window's gate.** The bridge builds nothing and raises nothing until a client asks for the
  window's root (`WM_GETOBJECT` with `UiaRootObjectId`), however many clients listen. Each window has
  its own; it opens at the first ask and never closes (`WindowsAccessibilityBridge.RootAsked`).
- **The tree is built inside the ask** (`UiaHostBridge.RootRequested`), before the bridge answers, by
  a frame that has nothing to draw: it runs to the accessibility phase and stops, so the client's
  first reads find the tree. Not inside a frame of the window (a wait in a draw can let the message
  in), nor while the window has something to draw (a resize step, dirt) or a reconcile runs: then
  the loop wakes and the next frame builds it. The focus the tree marks is taken as the client takes
  the tree, with no focus event.
- **"A client listens" waits for it too** (question 66 (a)). `AccessibilityClients` is told a client
  listens while UI Automation says one does and the root of one of the process's windows has been
  asked for; it is told nobody listens when the last such window closes. What reads it starts at that
  ask:
  - the terminal arms its settle timers on the next screen change, and takes the place it announces
    output from as the ask's tree takes it, at the screen as it is (`TerminalElement.AccessibleTextSource`):
    the next output is read out, nothing from before. Not from `AccessibilityClients.ActiveChanged`: a
    static event holds the element after its window has gone (`Window.Dispose` does not unmount, so
    `IsHosted` stays true), and in the perf suite every terminal a scenario left behind read its screen
    at each change of `Force`, 33 KB an op on the rich-text and text-area caret rows;
  - a text area's and the rich text editor's caret and text-version tells;
  - a web view's page tree (`WebViewController`: CEF on Linux; WebView2 has no switch, and Chromium
    builds its own tree when UI Automation asks its windows, which it does as a client walks into the
    web view's node, joined under ours by provider repositioning). The page is not loaded again.
- **Who asks.** A reader asks for the root of the window it reads: the foreground's as it comes to
  the front, or one it is pointed at. A client that registers only a focus-changed handler (as
  Magnifier's follow-focus, the touch keyboard's text-field check and Voice Access do, all through
  UI Automation's focus events and the foreground window's tree) makes UI Automation ask for the
  root on its behalf: 3 asks as it registers while the window exists, 4 as the window appears when
  it registered first (real window, our own out-of-process FlaUI client, 2026-11-18). It heard the
  same focus events before and after the gate. What gets nothing is a client that never makes UI
  Automation ask, as this desk's own listener: 0 asks in every launch.
- **Tests.** `A11yGateOnClientTests` (Headless): nothing before the ask; the tree built inside it;
  an ask inside a frame or with a frame to draw built by the next frame; a gate per window that never
  closes; `AccessibilityClients` from the first ask until the last window asked for closes. A test
  that puts a bare `WindowsAccessibilityBridge` in a window asks first (`TestHwnd.AskForRoot`,
  `tests/Shared/UiaGateWindow.cs` for the WebView and Terminal tests). `HeadlessUiaReader` and the
  perf suite's `UiaRig` answer `IsActive` themselves, so the gate is not in their way: the suite's
  UIA rows still measure the bridge.
- **Kill switches** as before: `HULTUI_A11Y=0` (no bridge), `HULTUI_UIA_EVENTS=0` (no events). The
  gate has none.

## Disconnects off the UI thread (plan 17 round 18, built 2026-11-22)

With a UI Automation client asking, each `UiaDisconnectProvider` took 0.56–0.73 ms on the UI thread (the
first of a session 3.5–4.0 ms), whether or not the client held the object, and 5–11 µs on a thread of
its own; headless runs never show it. Junction's palette closed with 13–14 in one frame.

- **Where.** An apply hands the providers it let go to one thread for the process (MTA; the providers
  are free-threaded), which tells UI Automation each is gone (`UiaDisconnectProvider`) and cuts it from
  its wrapper, in order. The UI thread never waits for it.
- **What a client sees.** An element's patterns answer UIA_E_ELEMENTNOTAVAILABLE as soon as the apply
  lets it go (`IElementBound`); the element itself answers it a moment later, once its provider is
  told gone.
- **Order.** A provider made again for an element whose old one is not told yet (the thread a frame or
  more behind) has the old one told first, on the thread that makes it (`TellFirst`). A window's
  `Dispose` tells what the thread has not taken, and waits for the one it is telling, before
  `UiaReturnRawElementProvider(hwnd, 0, 0, 0)`.
- **Items served on demand (plan 17 round 19).** An item node and the item served in its place share one
  runtime id (`VirtualItemId`), and UI Automation knows an element by it: an item node's provider told
  gone after something was raised on the served item took the served one with it. A list that crosses
  from 200 items or fewer to more lets its item nodes go and, in the same frame, raises its items'
  changes and the focus event on items served in their place; a client could not read the element of
  the focus event it was given (COMException UIA_E_ELEMENTNOTAVAILABLE). Vesper, a 3-entry folder into
  one of 1,001 with a reader-like client: the focus event lost in 4 of 12 crossings. Now:
  - a raise on a served item whose item node's provider is not told yet is **held**: handed to the
    thread behind the tells, which raises it once everything handed before it is done; while one is
    held, every raise after it is held too, so the client hears the same events in the order the UI
    thread made them, after the tells, as when the tells ran on the UI thread. A raise that waits for
    nothing goes out on the UI thread at once (Junction's palette close: 13–14 tells, no raise held);
  - a served item handed to a client (a navigation, its focus, a hit test) has that item node's
    provider told first, on the client's thread, or waits for the thread to tell it;
  - `Dispose` runs what is left in order, held raises too, before the window's providers go.

  Real window (NativeAOT Vesper, the same crossing, 12 a side): the focus event a client could not
  read 4 of 12 → 0 with a reader-like client, 7 of 12 → 0 with a focus-only one; 0 tells on the UI
  thread; with raises held (8 of 12) the crossing frame's accessibility work on the UI thread went
  from 1.55 to 1.13 M cycles (median, reader-like), the held raises 0.24–0.57 M cycles on the thread.
- **Tests.** `HeadlessUiaReader.Disconnected` and `Clear` wait for the thread. A test that sets a bare
  bridge's `ProviderDisconnected` (called on the thread that told) calls `FlushDisconnects` before it
  reads, and before it reads what a held provider answers; `FlushDisconnects` waits for held raises
  too. `Raised` is told of each raise on the UI thread as it is made, in order; `RaisedToUia` as UI
  Automation is told it, on the thread that tells it.

## Out of scope (follow-ups)

- `EditableText` for AT-SPI. (~~The text pattern on single-line text inputs~~: done
  2026-11-26, plan 20 phase 6.)
- macOS `NSAccessibility`.
- UIA `LiveRegion` (`Element.Announce` covers what live regions were wanted for).
- ~~Accessibility for overlays, tooltips, context menus.~~ **Done 2026-09-22.** The
  window's snapshot now includes every hit-testable overlay — context menus, dropdown
  lists, dialogs — built with the overlay's own origin, since overlay content is positioned
  at render time and its element boxes are otherwise relative to the overlay rather than
  the window. A context menu publishes its entries as virtual items (`IAccessibleItemSource`,
  the contract virtualized lists use), because it draws them rather than building an element
  each; separators are left out, and an entry's shortcut is part of its name. Tooltips stay
  out on purpose: they belong to the element they describe, and a sibling node would be read
  twice. **Extended 2026-09-23:** an entry that marks the current choice sets
  `ContextMenuItem.IsChecked`, which the menu reports through `IAccessibleItemSource.ItemIsToggled`
  — so the mark is a state rather than a bullet inside the name. Any node with a toggle state
  now offers UIA's Toggle pattern whatever its role, and `Window.FindElement` searches open
  overlays, without which every accessibility action aimed at a menu or dialog was a silent
  no-op. **Fixed 2026-10-24 (plan 17 round 4):** opening or closing an overlay builds the tree in
  the next frame. Nothing the frame looked at said it changed, so an overlay reached a reader only
  when something else rebuilt the tree — usually the control's own expanded state (a dropdown's, a
  date picker's), until a leaf's expanded state was patched without a rebuild, and never for a plain
  overlay. **Fixed 2026-10-25 (plan 17 round 5):** changes inside an open overlay reach a reader. An
  overlay's tree is a root of its own, so no flag of its elements reaches the window's root, and it
  was styled, laid out and placed while it was drawn, after the accessibility phase: a component that
  changed its children in an open dialog or command palette, a label that moved others in a menu, a
  popover that followed its anchor, a check box toggled or a field typed into in a dialog were told
  only when something else rebuilt the tree, often the close. Now the window styles, lays out and
  places its overlays before the phase (`PrepareOverlays`; still outside the style and layout timers)
  and reads what changed in the ones a reader sees: a change of children builds that overlay's part
  of the tree again in that frame, a layout change, a move or a scroll inside on the coalesced layout
  refresh, as in the main tree; only the part is built (`TryRebuildOverlays`), diffed against the
  applied part and put in its place among the root node's children, and the rest of the applied tree
  stays (a command palette's keystroke built the whole window's tree for the palette's few hundred
  nodes). A frame that rebuilds anyway builds it whole, as before. Each such overlay's
  content has the window's observer while it is open, so a leaf's own change inside is patched as in
  the main tree, its node found down from the overlay's node, a child of the root node after the
  root's own children. Tooltips stay out of both. A context menu, a menu bar's menu and a dropdown's
  list tell a move of their selection (the arrow keys, Home and End, the pointer): the two items'
  selected state is patched with no rebuild, as a list's (UIA SelectionItem.IsSelected, AT-SPI
  `state-changed:selected`); it only marked the paint before, and a reader walking a menu heard
  nothing. Their items have their places from the menu's measure, before its first frame is drawn
  (the tree is built in that frame, before the drawing, and gave every item a zero-height box for as
  long as the menu was open); a drawing context that measures text otherwise moves them once, and
  tells their bounds. **A virtual list in an overlay (2026-10-30, plan 17 round 6 step 9):** a list
  realizes its rows as it is drawn, after the phase, and the flags that say so end with the frame, so
  with a reader listening the window realizes them in `PrepareOverlays` when the overlay's part is
  stale, and a change of its rows builds the part in that frame. The command palette's result list
  is such a list: its rows stay buttons with the names they had (`RowsAreComposite`, in a container
  that says it is a scroll view), and those not scrolled to, with the "n more" line under them, leave
  the tree, as in every other virtual list (the user's decision, 2026-10-27). The chosen row is now
  told as selected, which it never was: `AccessibleSelected`, so UIA SelectionItem and AT-SPI's
  selectable and selected states. Selecting a row from assistive technology clicks it, as for a tab,
  and a click runs the command. A selected state changing inside an overlay builds that overlay's
  part of the tree, in that frame; it built the window's whole tree. **An overlay opening or closing
  (2026-11-14, plan 17 round 14 step 7)** builds only its part. Each built the whole window's tree:
  over Junction's History (1,114 nodes) a context menu's 14 nodes and the palette's 55 cost about
  100 KB each way. An overlay opened since the last frame (`OverlayEntry.A11yOpened`) has its part
  built and put after the other parts under the root node, and one closed has its part taken out:
  one new array of the root node's children (`SwapOverlayParts`). The diff lists what a build's would,
  in its order: what the frame's patches found first (a dropdown's expanded state, kept back from
  `TryPatchA11y` for it), the open parts' own changes, the new part's nodes, the closed part's nodes
  last under a stand-in for the root node as it was; the bridges take it as a build's diff. A frame
  that walks the elements (a layout refresh due, children changed) swaps the parts first and walks the
  tree with them; a popover's anchor, a button with its label, says it is expanded through that walk
  now (an expanded state of an element with children built the tree). A frame something else asks a
  tree of builds it, as before; so does an overlay closed and opened again with the same content. A
  menu's entry whose flyout opens or closes says so in its menu's part, built again in that frame
  (`PinContextMenuItem`): only the whole tree's build had told it. The focus moving into an opening
  palette's field is told once the part is in, as when the tree was built for it, and the focus
  leaving a closing one finds the field's node in the part still there. Real windows, NativeAOT, the
  machine's own UIA listener, before → after, a11y bytes and the UI thread's frame bytes (bridge off
  in brackets): Junction's History, a row's context menu opening 102.3 → 8.6 and 213.4 → 119.8 KB
  (113.8), closing 99.9 → 0.8 and 100.8 → 1.8 (1.0); the palette opening 117.0 → 16.3 and 267.7 →
  166.1 (150.7), closing 101.4 → 1.4 and 101.7 → 1.7 (0.2). Vesper (a folder of 18 entries): the palette
  34.6 → 17.1 and 18.7 → 1.6, the recent-folders popover 22.4 → 5.6 and 17.2 → 0.4, a tab's context menu
  21.1 → 1.7 and 16.9 → 0.4. Meridian's palette 17.9 → 11.3 and 8.0 → 1.4. Whole trees 1 → 0 for each
  opening and each closing. Meridian's menus and pickers and Junction's own menus and cards are drawn
  in the app's tree and walked, as before. The UIA bridge still points each wrapper at its node in the
  tree after such a diff (one lookup a node, nothing made). **A composite list in the
  window's own tree (2026-10-31, plan 17 round 6 step 9b):** the same gap outside overlays, where
  nothing came back for it: the tree of a mount had none of a `RowsAreComposite` list's rows, and a
  change was told a key late or not at all (Junction's Commit list 28 nodes short on opening,
  Aperture's library 168 cards, the Files list two rows behind at rest). The walks that read the tree,
  the build and the layout refresh made in place, now ask a scroll view for what it draws as they
  reach it (`ScrollViewElement.RealizeForAccessibility`), and a composite list realizes its rows
  there; drawing then finds them made. So a mount's rows are in that frame's tree, and a change's or
  a scroll's come with the coalesced layout refresh: in the frame of the change, or within its
  100 ms when one came just before. That schedule is kept on purpose: a tree per key or per notch
  would undo round 5's refresh, and the backoff's count did not move (18 trees per 120 notches in
  Junction, 8–9 in Aperture). Junction's Changes list at 300 files, composite since step 11, is on the
  same clock: one tree per 100 ms of scrolling, 20 per 120 notches at a notch a frame. Its walk of three
  notches every two frames reads as a tree every third step, and it is not the list: on composite rows
  every refresh in a scroll finds other rows. Since 2026-11-03 (plan 17 round 7 step 7) those refreshes
  build no tree: the walk takes the rows scrolled in and out, building only the new rows' nodes (18 →
  0 trees per 120 notches; 21.5 → 17.7 KB a notch with UIA). A list out of view, which no drawing reaches, gets its rows for a
  reader too. Only the walks ask, so with no reader listening nothing but drawing realizes a row.
  **The row that holds the focus (2026-11-01, plan 17 round 6 step 11b):** a list that publishes one
  node per item has no nodes for what its rows hold, so a control in a row could take the keyboard
  with the reader told nothing: the focus was on no node. Junction's review composer is such a row,
  and what was typed there could not be reached. That row is now read through its elements, under
  its item's node, for as long as it holds the focus, and the items stay as they were. There is one
  such row at most, and it needs nothing from the app: every control in an item row is reached this
  way, with Tab or a click, whichever list it is in. A focus move into a row patches its nodes in
  under its item and tells the focus then, as for an element that just appeared; a move out takes
  them away again; a move inside it changes neither (2026-12-18, plan 17 round 22 step 17: each built
  the whole tree, a click on a line of Vesper's reader 22.5 KB against 9.8, on a code line of
  Junction's Commit diff 460 against 444; a frame that walks or builds the tree anyway, an overlay
  come or gone, and a list served on demand still build it). A change in the row is patched under the item
  (the window's way down the ancestors goes through the item's node, a child of the list's at the
  item's index), and the layout refresh walks the row in place. Every other row still builds nothing
  for what changes in it. A list over the limit its items are served on demand from has item nodes
  while a row is open, since the row has to hang under one: one tree of up to its whole length as the
  row opens, and again as it closes. An item's node now stands where its row is drawn in a list of
  rows of more than one height too (`ItemBounds`); they all stacked at the fixed height, and a reader's
  highlight and UIA's hit test went by that.
- `IRawElementProviderAdviseEvents` event filtering (minor perf opt).
- List/ListItem AT-SPI role codes (Linux bridge currently maps them to Panel).

## Pick-up checklist

When resuming:

1. Skim this file and `src/HultUI.Core/Accessibility/*.cs` to reload context.
2. Start with **Step 1 (shared core)** — changes are small, fully testable
   without any platform work.
3. Do **Step 2 (Window integration)** with a stubbed `IsActive => false` so
   nothing fires yet; run samples to confirm no regressions.
4. Pick **Windows or Linux** for Step 3/4 — they're independent. Windows has
   a faster verification loop (`Inspect.exe` is tight); Linux needs a running
   DE with AT-SPI enabled.
5. Move `Platform accessibility bridges (AT-SPI2, UIAutomation, NSAccessibility)`
   out of the `## Deferred` section of `TODO.md` as work starts.
