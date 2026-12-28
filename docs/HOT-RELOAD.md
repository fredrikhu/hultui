# Hot reload

Save a file while the app runs, and the window shows the change, with the app still where you left it. HultUI hooks into
.NET's own hot reload, so there is nothing to install or turn on.

```bash
cd MyApp
dotnet watch
```

`dotnet watch` builds the app, starts it, and applies each save to the running process: about a second for the first one,
less after that. `Ctrl+R` in its terminal restarts the app.

It works in a Debug build, which is what `dotnet watch` makes, with a project reference to HultUI or with the NuGet
packages, and in a project that sets `PublishAot`. A published NativeAOT app has no hot reload.

## What a save does

.NET replaces the methods you changed. Then HultUI has every mounted component build again, in all windows, open dialogs
and popovers too, and reconciles the new trees with the ones on screen, as any rebuild does. So these show at once:

- what a `Build()` returns, and every method it calls
- the rows of a virtual list and the elements in [`KeptElements`](ELEMENTS.md#28-keptelements-elements-a-build-hands-back)
  that a component makes
- the function of a `Computed<T>`
- event handlers
- a new component class, a new method, a new `[Reactive]` property
- HultUI's own source, when the app references its projects

**State stays** where any rebuild leaves it: in the signals, `[Reactive]` properties and fields of components that live on,
and in the elements on screen. A field you were typing in keeps its text, its caret and the keyboard. A child that its parent makes in `Build()` (`new Counter().Mount()`) starts over, because
the parent makes a new one. Keep it in a field, and it keeps its state here as in every other rebuild:

```csharp
private readonly Counter _counter = new();

public override Element Build() => Flex.Column().Children(_counter.Mount());
```

## What a save does not show

Code that has already run does not run again. The edit is applied, and nothing looks different until that code runs next,
which may be when the app restarts (`Ctrl+R`).

| You changed | What happens |
|-------------|--------------|
| Elements made outside a component, such as a tree handed straight to `SetRoot` | Nothing builds them again. Put them in a component. |
| Top-level statements in `Program.cs`, or the initializer of a static field | .NET warns that a restart is needed (`ENC0118`). |
| A constructor, or the initializer of an instance field | Components made from now on have it. |
| `OnMount` | Runs for components mounted from now on. |
| The function of an `Effect` | Runs when something the effect reads changes. |
| A theme's values, where the app made the theme at the start | The app has to set the theme again: see below. |
| Data an `AsyncLoader` has loaded | It stays until it is loaded again. |

**A new field is empty in the components that are there already.** Their initializers have run, so
`private readonly Signal<int> _count = new(0);` is null in them, and a `Build()` that reads it throws. Restart after adding
such a field, or use a `[Reactive]` property, which makes its signal when it is first used.

## When .NET cannot apply an edit

Some edits need a restart, such as another value for a `const`. `dotnet watch` then asks whether to restart the app. With
`DOTNET_WATCH_RESTART_ON_RUDE_EDIT=true` in the environment, or started with `--non-interactive`, it restarts without
asking, after an `ENC0118` warning too.

A save that does not compile changes nothing: the errors are in the terminal, and the app goes on as it was.

## When the new code throws

A `Build()` that throws ends the app, as it does without hot reload, and `dotnet watch` starts it again at the next save.
Put an [`ErrorBoundary`](ERRORS.md#a-part-that-may-fail) around the root's component to stay in the running app instead: it
shows its fallback, and the next save tries the content again. What was inside it starts over.

```csharp
app.SetRoot(ErrorBoundary.New(
    () => new MainPage().Mount(),
    (error, retry) => Text.New(error.ToString())));
```

## Running code of your own after a save

For what no `Build()` makes, such as the theme, name a class of your own as a handler. .NET calls it after each update, on
a thread of its own, so post the work to the application:

```csharp
using System.Reflection.Metadata;
using HultUI;

[assembly: MetadataUpdateHandler(typeof(ReapplyTheme))]

static class ReapplyTheme
{
    public static Application? App;   // set it where you make the application

    public static void UpdateApplication(Type[]? updatedTypes) =>
        App?.Post(() => App.Theme = MyTheme.Make());
}
```

## When nothing happens

- **Look at the terminal first.** It says `changes applied`, or why not.
- **Watch one app at a time in a source tree.** Two `dotnet watch` that share projects build over each other's files.
- **See whether HultUI was told.** `dotnet watch --verbose` lists `HultUI.HotReloadHandler.UpdateApplication` at each save.
- **Files on a network share or in a container's mount** may not report changes: set `DOTNET_USE_POLLING_FILE_WATCHER=1`.

Tried on Linux with .NET 11.0.100 and `dotnet watch`. An IDE's hot reload calls the same handler, but has not been tried,
and neither have Android, WinForms and Godot hosts.

## How it works

`HotReloadHandler` (`src/HultUI`) is a `MetadataUpdateHandler`. `ClearCache` counts the update (`CodeUpdates`), which is
how `Computed<T>` and `KeptElements<TState>` know that what they hold was made by the old code. `UpdateApplication` posts
`Application.RebuildAll()` to the UI thread. In a Debug build the `[Reactive]` generator has each property make its signal
when it finds none; a Release build has the signal in a `readonly` field.
