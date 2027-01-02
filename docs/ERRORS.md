# When your code throws

An exception that nobody catches leaves `app.Run()` and ends the application. That is the default, and it
is on purpose: only your app knows whether its own state is still good. To go on instead, listen and say so:

```csharp
app.UnhandledException += e =>
{
    log.Error($"{e.Source}: {e.Exception}");
    toasts.Flash("Something went wrong.");
    e.Handled = true;                 // left out, the exception leaves Run() as before
};
```

For a part of the UI that may fail while the rest goes on, such as a report or a preview, there is
[`ErrorBoundary`](#a-part-that-may-fail). It needs no listener.

`e.Exception` is the exception with its stack trace, `e.Source` says what was running, and `e.Element` is
the element it came from, where there is one. For a component that is its `ComponentHost`, whose
`Component` property is your component.

Subscribe before you call `SetRoot`: a component that throws in its first build does so when it is made. A
subscription made inside an event handler counts from the next event.

## What is left after a handled error

| `Source` | What threw | What is left |
|---|---|---|
| `EventHandler` | A handler of an element, a window or the application, or a callback such as a menu item's action or `TrayIcon.Menu` | What it wrote before it threw. The rest of that event's route is skipped |
| `Build` | `Build`, `OnBeforeBuild`, `OnAfterBuild`, or a list's row template | The previous content, child components included. With no previous content, and for a row, an empty box. The next change tries again |
| `Mount` | `OnMount`, `OnUnmount` | After `OnMount`, an empty box that no longer builds, until it is taken out of the tree and put in again. After `OnUnmount`, it is gone all the same |
| `Effect` | An `Effect`, or a `Computed` it reads | It is still subscribed. The next change runs it again |
| `PostedWork` | `InvokeOnMainThread`, `Post`, a post-frame callback, the rest of an `async void` method, a click on a `TrayIcon` or an item of its menu | That item is dropped. The rest runs, in order |
| `Animation` | A tween's setter or its completion | That tween ends. The others take their step |
| `Draw` | An element drawing itself, such as a canvas's callback | The element, with what is in it, is left out of the picture until it or something in it changes, or it gets another size |
| `AccessibilityAction` | What a screen reader asked for, outside any event handler | The rest of that action is skipped |
| `DragAndDrop` | A drag from another program, on Windows, outside any event handler | The drop is refused |
| `LiveResize` | A frame during a resize or a move, on Windows, outside the sources above | The last frame stays until the next |

**Inside an [`ErrorBoundary`](#a-part-that-may-fail)** its fallback shows instead for `Build`, `Mount` and `Draw`.

**The table is about HultUI's state, not yours.** A handler that set `saving = true` and then threw has left
it true.

**The last three never end the application**, handled or not, and neither does an event handler that a
screen reader or a drag from another program set off, nor `TrayIcon.Menu`, whose last menu shows. Not handled, or with nobody listening, the error is
written to stderr.

**A `CloseRequested` handler that throws keeps the window open.** It may have been about to ask about unsaved
work.

**A `Computed` throws to whoever reads it**, so its error carries the reader's source: a build that reads it is
`Build`, a click handler is `EventHandler`.

## A part that may fail

```csharp
ErrorBoundary.New(
    () => new ReportView(id).Mount(),
    (error, retry) => Flex.Column().Children(
        Text.New("The report could not be shown."),
        Button.New("Try again").OnClick(_ => retry())))
```

If something in the first function's content fails to build, mount or draw, now or later, what the second
function makes takes its place. `retry` makes the content anew.

**What it takes**, at any depth:

- the content function itself
- a component's `Build`, `OnBeforeBuild`, `OnAfterBuild`, `OnMount` and `OnUnmount`
- a list's row template, a tab's page, an expander's body
- an element drawing itself

The innermost boundary takes it. If its fallback fails as well, that error goes to the next boundary out, or
to the application.

**What it does not take:** event handlers, effects, posted work and animations. They leave the UI as it was, so
there is nothing to replace, and they go to `UnhandledException` as in the table above. Nor what fails in an
overlay, such as a dialog that the part opened: that is a tree of its own, and can have a boundary of its own. The
style and layout passes leave `Run()` here too ([What you are not told](#what-you-are-not-told)).

**The content is replaced whole**, also when it had worked until then: what was typed or scrolled in it is gone.
Old content would look right and be wrong, like last month's report under this month's title. State you want to
keep belongs in signals outside the boundary.

**When the content is tried again:**

- when `retry` is called
- each time the component around the boundary builds. The functions run then, as everything else in that build does,
  so choosing another report tries that one
- when a boundary that was taken out of the tree is put back

**Your listener hears of it too**, with `Handled` already true. Setting it to false changes nothing: the
boundary has dealt with it. With nobody listening it is written to stderr. The same error from the same boundary is
told once until `retry` is called, because a listener that shows a toast may well build the component around the
boundary, and with it the part that fails.

**An error while drawing** shows for one frame without the element that failed, and with the fallback from
the next.

**Tell a screen reader.** Nothing says by itself that the content was replaced. Call `Announce` on an element of
the fallback, and the text is read when it is on screen:

```csharp
(error, retry) =>
{
    var message = Text.New("The report could not be shown.");
    message.Announce("The report could not be shown.");
    return Flex.Column().Children(message, Button.New("Try again").OnClick(_ => retry()));
}
```

It is read once, when the fallback appears. A `retry` that fails again keeps the fallback's elements, so that the
button keeps the keyboard, and nothing is read. To say so, look at `boundary.Error` after `retry()`: it is the
exception while the fallback shows, and null while the content does.

## When you are told

On the UI thread, and at once, with three exceptions. An error inside a build is told when the outermost
build is over, one inside a frame when the frame is over, and one your own handler brings about when that
handler returns. Until then what your handler writes would be lost, because the build or the frame that is
running does not see it. So you can write a signal, show a toast or open a window from the handler, whatever
the source.

Not handled, the exception leaves from the same place: `Run()`, or `RunFrame()` for a host with a message loop
of its own.

If the handler itself throws, its exception is written to stderr and the one it was told of leaves `Run()`.
If each answer makes something fail again, the exception leaves `Run()` after 1,000 of them.

**A `catch` of your own further out no longer sees it.** With a listener an error stops where the table says.
So a `try` around a signal write, or around the `Mount()` of a child component, does not see what an effect or
the child's build throws. A `try` inside the handler, build or effect that fails works as ever. The same goes for
what fails inside an `ErrorBoundary`, with a listener or without.

## What you are not told

- **A `Task` that failed and that nobody awaits.** .NET has `TaskScheduler.UnobservedTaskException` for those.
- **An exception on another thread.** `AppDomain.CurrentDomain.UnhandledException` sees it, and the process
  ends.
- **The style and layout passes, the accessibility tree and the graphics device.** What they throw leaves
  `Run()`. That includes your own code when they call it: a list's `RowHeights` function, an element's
  `ApplyTheme`. A restart of the graphics driver throws nothing: the window
  [makes new graphics](THREADING.md#when-the-graphics-driver-restarts).
- **A stack overflow or an access violation.** They end the process.

## In tests

Under a [headless session](HEADLESS.md) nothing changes: with nobody listening, the exception comes out of
`PumpFrame`, `Click` or `RunLoop`, and the test fails where it should. A test of your own handler subscribes to
`session.Application.UnhandledException`, or runs the code that does.

What an `ErrorBoundary` takes does not come out. A test of what is inside one subscribes, or looks at
`boundary.Error`.
