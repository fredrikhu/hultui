# Autofill — design note

**Status (2026-12-03): built on Android, headless-tested (`AutofillTests`), checked on the API 35
emulator with Gboard and a test autofill service (§7), in Debug and in the trimmed Release
build: the fields are offered, the list of logins sits under the field, and a picked login fills
both fields. On a Galaxy S25 (Android 17, SwiftKey, Proton Pass) Proton Pass shows in the
keyboard's strip (§6). Not yet checked: the TV, and the offer to save after the form leaves.
2026-12-12: a burst of keys into a password field lost a third of its characters while the list
showed; fixed and checked on the emulator (§8), not yet on a phone.**

A phone's password manager (Proton Pass, Bitwarden, Google's own) offers a saved login when the
focus is in a sign-in field, under the field or in the keyboard's strip, and offers to save one
that was typed. It does this through Android's autofill framework, which reads an app's views.
A HultUI app has one view, SDL's surface, and draws its fields on it, so before this note
Android saw no field at all: only the surface, and SDL's hidden keyboard view
(`SDLDummyEdit`), which carries no hint. No service offered anything.

## 1. The shape

Each text field is a **virtual view** of SDL's surface, the way a web view shows its page's
fields:
- **The window** (`src/HultUI/Window.Autofill.cs`) follows the focus through text fields and
  tells the platform, on HultUI's UI thread, through `IAutofillPlatform`: entered (with the
  fields around it), exited, a value changed, the focused field moved, the form gone. A fill
  comes back through `Window.ApplyAutofill`.
- **The platform** (`src/HultUI.Platform.Android/AndroidAutofill.cs`) passes each to Android's
  `AutofillManager` on Android's main thread, and keeps the last form it was told so the surface
  can describe it.
- **The surface** (`HultUISurface`, a subclass of SDL's `SDLSurface` made in
  `HultUIActivity.CreateSDLSurface`) answers Android's two questions:
  `onProvideAutofillVirtualStructure` (the fields) and `autofill(SparseArray)` (the values).

The desktop has no system service that fills an app's fields, so `Window.AutofillPlatform` is
null there and the window does nothing.

## 2. The form

When the focus enters a text field, the form is every text field on the same layer (the window's
tree, or the overlay the field is in) that is hosted, enabled, can be hit and has a box, in tree
order. Each is described as an `AutofillField`:
- **an id**, the same for the field's life (a `ConditionalWeakTable`), never 0
- **its kind**, `TextInputElement.RequestedInputKind`: a masked field is `Password`. This gives
  the autofill hint: `Username`, `Password`, `Email`, `Phone` and `Name` map to Android's hints;
  other kinds (a server address, a search) get none, and are still shown, as an `EditText` with
  no hint is
- **its accessible name and placeholder**, which services read when a field has no hint
- **its value and its border box** in window pixels

On Android each becomes an `android.widget.EditText` child with its hint, the keyboard's input
type (`SDL3Window.AndroidInputType`), its place, its focus, and `setDataIsSensitive(true)`.
Android's request to the service then carries no value from the app.

## 3. What is told when

| Event | Window | Android |
|---|---|---|
| focus enters a field | `Entered(form, id)` | `notifyViewEntered(surface, id, screen bounds)` |
| focus leaves it | `Exited(id)` | `notifyViewExited` |
| typed, pasted or filled | `ValueChanged(id, value)`, once per pass | `notifyValueChanged` once the value has stayed the same for 500 ms, or at once before an exit, a move or a commit (§8) |
| the focused field moved | `Moved(field)`, once per pass | while its list shows: `notifyViewExited`, then `notifyViewEntered` at the new bounds |
| every field left the window | `Gone()` | `commit()` |

**Moving the list is exit, then enter, and only while it shows.** The keyboard lays the page out
shorter, so a centred sign-in form moves up after the focus entered it. Android takes a second
`notifyViewEntered` for the view it is already in as the same view and keeps the old bounds: on
the emulator the list of logins sat 410 pixels below the field. Exit then enter moves it, and
with the service's answer in hand Android sends no second request. Before the answer it does:
the first request is cancelled, and the second waits for a keyboard that has already answered
(§6), so on the phone no list came at all. So `AndroidAutofill` listens for Android's
`AutofillCallback`: when a field's list shows (`EVENT_INPUT_SHOWN`, also for the keyboard's
strip) and the field is no longer where Android was told, it moves it then, and a move while
the list shows moves it at once.

**Gone is the form leaving the window**, the page after a sign-in. Committing then is what an
activity's own `EditText`s get when the activity ends: a service whose login was not used, or
that saw new values typed, offers to save them. A field is "in the window" when it is hosted
(`Element.IsHosted`); `IsDetached` only means reconciliation replaced it, and a field on a page
swapped out with `SetRoot` is not detached.

## 4. The fill

A picked login arrives as `autofill(SparseArray<AutofillValue>)` on the surface, on Android's
main thread. The values are read, posted to HultUI's UI thread, and `Window.ApplyAutofill` sets
each field that is in the last form, hosted and enabled, through `SetValueFromAssistiveTool`:
one edit, as a paste over the whole value would be. The app hears it through `TextChanged`, and
Ctrl+Z takes it back. Values are never logged.

**The binding's own `autofill(SparseArray)` connector cannot run** (CoreCLR, .NET for Android
37.2): `View.__n_Autofill_Landroid_util_SparseArray_` makes a managed `SparseArray` of the
argument, picks the generic `SparseArray<E>` and throws `MemberAccessException`
("ContainsGenericParameters"), and the app ended as a login was picked. `HultUISurface` declares
a static `GetAutofill_Landroid_util_SparseArray_Handler` of the same name. The runtime looks for
the `[Register]` connector by name from the subclass up, so it finds this one first; it hands the
raw reference to `AndroidAutofill.Fill`, which reads the array through JNI (`size`, `keyAt`,
`valueAt`). `[DynamicDependency]` on the constructor keeps the handler in a trimmed build. The
`Autofill` override is still needed: it is what puts the method on the surface's Java class.

## 5. Threads

The window's calls and `ApplyAutofill` run on HultUI's UI thread; `AutofillManager` and the
surface's callbacks run on Android's main thread. `AndroidAutofill` hands each call over with
`Activity.RunOnUiThread` and a fill back with `Application.Post`. Its form, host and manager are
touched only on Android's main thread. Nothing waits on the other thread.

## 6. The keyboard's strip

Android 11 and later show a service's logins in the keyboard's strip (inline suggestions)
instead of a list under the field, when both the keyboard and the service support it. For such
a service (Proton Pass declares it) Android holds the fill request until the keyboard has said
what it can show, and the keyboard says so only for the field it types into: it compares its
editor's autofill id with the field's, by the host view's id alone (a web view's fields are
virtual children too).

The keyboard types into SDL's keyboard view (`SDLDummyEdit`), not the surface, so with SDL's own
view the ids differed, the keyboard never answered, and the request never reached the service:
no strip and no list (Android 17, SwiftKey, Proton Pass, a Galaxy S25: "maybeRequestFillLocked():
cancelling calling fill request due to waiting for inline request", then "Never received an
InlineSuggestionsRequest from the IME"). The emulator's test service declared no inline support,
so its request was never held.

`HultUIActivity.MakeKeyboardView` makes SDL's keyboard view itself, after SDL's
`onCreate` and before SDL's first show, and gives it the surface's autofill id:
- **SDL makes its view only when it has none** (`ShowTextInputTask` checks the static
  `mTextEdit`), and otherwise moves, shows and focuses the one it has. This one is added to
  SDL's layout hidden, at no size.
- **Its constructor is package-private,** so it is a subclass of SDL's in SDL's own package,
  `org.libsdl.app.HultUIKeyboardView` (`src/HultUI.Platform.Android/Java/`), bound as an
  internal C# class. The subclass also keeps SDL's own text out of autofill (§8), and keeps the
  keyboard's copy of the field (SOFT-KEYBOARD.md §11).
- **The id is set before it is attached;** Android refuses an attached view a new id.
- **The surface comes first in SDL's layout,** so a fill, which finds its view by the id from the
  top of the window down, reaches the surface.
- **If the view cannot be made,** SDL makes its own as before; a service without inline
  suggestions still shows its list.

## 7. Testing

- **Headless:** `tests/HultUI.Headless.Tests/AutofillTests.cs` records the window's calls with a
  fake platform: the form and its places at a display scale, focus moves, values once per pass,
  a fill as a paste, a fill for an unknown id, the form gone once, the field moving when the
  keyboard comes up, and a button taking the focus.
- **The emulator:** `spikes/AutofillTestService`, a minimal `AutofillService` that logs each
  request's fields (never values) and answers with one login, "test-user" / "test-secret", as a
  list under the field. Enable it with `adb shell settings put secure autofill_service
  org.hultui.autofilltest/org.hultui.autofilltest.TestAutofillService`, and put the old value back
  afterwards: left on, it shows its list in every app's password fields. Checked: one request per
  focus, three `EditText`s with the right hints and input types, the list under the field after
  the keyboard came up, both fields filled, and the trimmed Release build doing the same (the
  connector of §4 survives trimming). `spikes/AndroidHello/scripts/password-burst-check.ps1` sets
  the service for its run and checks §8: six checks.
- **A phone:** pick the password manager as the autofill service (on a Galaxy: Settings →
  General management → Passwords, passkeys and autofill), focus Aperture's username field, and
  pick the login from the keyboard's strip or the list under the field. A Debug build installs
  beside the release with `-p:ApplicationId=org.hultui.aperture.dev`, so the release's data is
  kept; the password manager then has no login saved for it and offers to open itself.
- **When nothing shows:** `adb shell cmd autofill set log_level verbose` (back with `off`), and
  read `AutofillSession` in logcat: whether the request reached the service
  (`RemoteFillService: onFillRequest`) or waits on the keyboard (`waiting for inline request`).

## 8. A burst of keys while the list shows

**Measured on the emulator** (API 35 `google_apis` x86_64, Gboard, the test service of §7):
`adb shell input text`, which sends a key down and up per character with no delay, typed into a
masked field while the service's list showed under it.

| Field | Burst | Arrived |
|---|---|---|
| HultUI `.Password()`, before the fix | 32 characters | 18, 8 |
| HultUI `.Password()`, before the fix | 64 characters (`a`–`z`, `A`–`Z`, digits, `-`, `_`) | 51 (fresh focus), 44 (focus moved from a URL field) |
| Android's own `EditText`, same service | 32, 32, 64 characters | 14, 8, 40; some out of order |
| HultUI, autofill service off | 64 characters | 64, 64 |
| HultUI, after the fix | 64 characters, 20 runs | 64 every time |

The URL field kept every key only because the service offered nothing there. The keys never
reached SDL: its event log showed no Backspace and no key at all for the lost characters. The
focus move before the burst did not matter, and neither did the characters.

**What Android does.** The list under a field is a window that takes the key focus: the app's
window loses it (`onWindowFocusChanged(false)`) as the list shows. Keys go to the list, which
hands those it does not use back to the app (`AutofillManager.dispatchUnhandledKey`, then
`ViewRootImpl.dispatchKeyFromAutofill`). Each value the app reports filters the list, and once
no login matches, the list hides itself. From then until the app's window has the focus again,
65 ms on the emulator, keys on their way are lost twice over:
- the app's `ViewRootImpl` drops those handed back after its popup closed, as its window has no
  focus ("Dropping event (no window focus)");
- the input dispatcher drops those still sent to the list's window, which is gone ("Not creating
  InputTarget for … Autofill UI, no input channel").

A burst of 64 keys takes about 50 ms, so the list hid in the middle of it. An `EditText` lost as
much: this is Android's list, not HultUI's input. It costs anything that types in bursts on a
key-event path: a hardware keyboard's macro, a security key typing a static password, a barcode
scanner, `adb shell input text`.

**Two reports filtered the list.** HultUI's own value, once per pass, and SDL's: SDL's input
connection keeps the keyboard's text in an `EditText` of its own (`SDLInputConnection.mEditText`),
never shown, under an id of the activity's (1073741825 on the emulator). An `EditText` tells
autofill each change of its text, and Android filters the list by any field's value, not only the
focused one's. That also put the typed password into the autofill session as the value of a
field no service is shown.

**The fix, two parts, each needed:**
- **SDL's `EditText` tells nothing.** `HultUIKeyboardView` (§6) gives each new connection an
  `EditText`, before anything is typed into it, whose `getAutofillType()` is
  `AUTOFILL_TYPE_NONE` (since SOFT-KEYBOARD.md §11, the connection is `HultUIInputConnection`,
  made with it). Disabled, an `EditText` still had the text type on Android 15. With
  this alone, 51 to 58 of 64 arrived.
- **HultUI's value waits for a pause.** `AndroidAutofill` tells Android a value once it has stayed
  the same for 500 ms, longer than the time between a typist's keys. A move of the focus, a move of
  the list and the form's commit tell the held value first, so Android has each field's last value
  before it acts on it; a fill drops a held value older than itself. The list then hides with no
  key on its way. The form's copy, which a fill request reads, takes each value at once. With this
  alone, 46 to 57 of 64 arrived.

**What it does not touch.** Typing on the on-screen keyboard reaches SDL through the input
connection, not as key events through the window's focus, so the list's focus never cost it a
character: Gboard's keys, its digit row and Backspace into the masked field, and a composed word
into a text field, all arrived. HultUI's own paste reads the clipboard and inserts the text in one
edit. Picking the login from the list still fills the field, and a keyboard's type still follows
the focused field (`keyboard-check.ps1`, five of five).

**Left:** a hardware keyboard whose next key comes in the 65 ms after a 500 ms pause, while the
list shows, can still lose it, as an `EditText` would. Not yet checked on a phone, nor with a
service that shows its logins in the keyboard's strip, which opens no window and should never have
lost a key.
