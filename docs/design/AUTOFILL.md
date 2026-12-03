# Autofill — design note

**Status (2026-12-03): built on Android, headless-tested (`AutofillTests`), checked on the API 35
emulator with Gboard and a test autofill service (§7), in Debug and in the trimmed Release
build: the fields are offered, the list of logins sits under the field, and a picked login fills
both fields. Not yet checked: a phone with a real password manager, the TV, the keyboard's own
strip of suggestions (§6), and the offer to save after the form leaves (the emulator had no
server to sign in to).**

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
| typed, pasted or filled | `ValueChanged(id, value)`, once per pass | `notifyValueChanged` |
| the focused field moved | `Moved(field)`, once per pass | `notifyViewExited`, then `notifyViewEntered` at the new bounds |
| every field left the window | `Gone()` | `commit()` |

**Moved is exit, then enter.** The keyboard lays the page out shorter, so a centred sign-in form
moves up after the focus entered it. Android takes a second `notifyViewEntered` for the view it
is already in as the same view and keeps the old bounds: on the emulator the list of logins sat
410 pixels below the field. Exit then enter moves it. Android keeps the service's answer for the
session, so no second request goes to the service.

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

Android 11 and later can show a service's logins in the keyboard's strip (inline suggestions)
instead of a list under the field, when both the keyboard and the service support it. The
keyboard asks for them for the view it is typing into, which on SDL is `SDLDummyEdit`, not the
surface's virtual field the service answered for. So the strip is expected to stay empty, and
the list under the field is what shows. `SDLDummyEdit`'s constructor is package-private, so it
cannot be subclassed to carry the field. If a phone shows neither, this is where to look.

## 7. Testing

- **Headless:** `tests/HultUI.Headless.Tests/AutofillTests.cs` records the window's calls with a
  fake platform: the form and its places at a display scale, focus moves, values once per pass,
  a fill as a paste, a fill for an unknown id, the form gone once, the field moving when the
  keyboard comes up, and a button taking the focus.
- **The emulator:** a minimal `AutofillService` that logs each request's fields (never values)
  and answers with one login, "test-user" / "test-secret", enabled with
  `adb shell settings put secure autofill_service <package>/<service>`. Checked: one request per
  focus, three `EditText`s with the right hints and input types, the list under the field after
  the keyboard came up, both fields filled, and the trimmed Release build doing the same (the
  connector of §4 survives trimming).
- **A phone:** pick the password manager in Settings → Passwords & accounts → Autofill service,
  focus Aperture's username field, and pick the login from the list under it.
