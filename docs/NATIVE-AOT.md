# NativeAOT

HultUI publishes to a **single, self-contained native executable** with
[NativeAOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). The
whole managed framework — layout, reconciliation, reactivity, text pipeline,
rendering, event routing — is ahead-of-time compiled into the binary. No .NET
runtime needs to be installed on the target machine, and there is no JIT warmup.

## Why the framework is AOT-clean

HultUI is AOT-compatible **by design**, not by luck:

- **No reflection for app logic.** The `[Reactive]` source generator emits
  Signal-backed properties at compile time — the job a reflection-based
  framework would do at runtime. `typeof(TEvent)` / `GetType()` are used only as
  dictionary keys and for type-equality in reconciliation, neither of which
  needs runtime metadata.
- **Source-generated P/Invoke.** All native interop (`user32`, `UIAutomationCore`,
  `oleaut32`, SDL3, Skia) uses `[LibraryImport]`, which the marshalling source
  generator turns into blittable stubs — no `Marshal`-based runtime marshalling.
- **Hand-built COM for accessibility.** The Windows UI Automation provider
  (`NativeProvider`) builds genuine native COM objects out of
  `[UnmanagedCallersOnly]` vtable thunks instead of relying on the built-in COM
  marshaller or `ComWrappers`. This keeps the a11y bridge AOT-friendly (and, as a
  bonus, dodges a UIAutomationCore access-violation with `StrategyBasedComWrappers`
  CCWs on released .NET 10).
- **Hot reload is left out.** The SDK turns `MetadataUpdater.IsSupported` off for a
  published AOT app, and the trimmer drops the `MetadataUpdateHandler` (the one place
  that touches `System.Reflection.Metadata`) with it. `dotnet watch` on the same
  project still has it ([Hot reload](HOT-RELOAD.md)).

Every project sets `<IsAotCompatible>true</IsAotCompatible>`, so the trim/AOT
analyzers run on every build. The framework currently compiles with **zero
IL2xxx/IL3xxx warnings**.

## Building the AOT target

An app opts in with one property:

```xml
<PublishAot>true</PublishAot>
```

`PublishAot` only engages on `dotnet publish`; ordinary `dotnet build`/`dotnet run`
are unaffected apart from the analyzers being enabled.

### Culture data is the app's choice

The samples also set `<InvariantGlobalization>true</InvariantGlobalization>`, which leaves .NET's
culture support out. The seven apps under `apps/` do not. It suits an app in one language that never
formats for the user's region:

| win-x64, HelloWorld (2026-12-22) | With it | Without it |
|---|---|---|
| Size of the exe | 5.10 MB | 5.31 MB |
| First culture-aware formatting (console probe) | 0.06 ms | 8.3 ms, once |

What it takes away: every culture is the invariant one, so numbers, dates and calendars are written
the English way with a 24-hour clock, `CultureInfo.GetCultureInfo("sv-SE")` throws, and Han characters are drawn without
regard to the user's language (`ScriptLanguage` follows `CurrentUICulture`). On Linux an app without it
needs `libicu`, or .NET will not start; HultUI's RPMs require it, and line breaking uses it either way.

### Publish

```
dotnet publish samples/HultUI.Samples.HelloWorld -r win-x64 -c Release
```

The output (`bin/.../win-x64/publish/`) contains the native `.exe` plus the three
native libraries (`SDL3.dll`, `libSkiaSharp.dll`, `libHarfBuzzSharp.dll`) and no
managed `.dll`s — everything managed is inside the executable. The `.pdb` files
are debug symbols and are not part of the shipping payload.

### Toolchain requirements (Windows)

NativeAOT links with the MSVC toolchain, so you need the **Visual Studio C++
build tools** (the `VC.Tools.x86.x64` component; a full VS install or the
standalone Build Tools both work).

The ILC targets shell out to `vswhere.exe` to locate the linker, and `vswhere`
is **not** on `PATH` in a plain shell. The reliable options:

- **Best:** run the publish from a **"x64 Native Tools Command Prompt for VS"** /
  **"Developer PowerShell for VS"**, which sets up `PATH`, `LIB`, and `INCLUDE`.
- **From a plain shell:** call `vcvars64.bat` first, and add the VS Installer
  directory (which contains `vswhere.exe`) to `PATH`:

  ```bat
  call "<VS>\VC\Auxiliary\Build\vcvars64.bat"
  set "PATH=C:\Program Files (x86)\Microsoft Visual Studio\Installer;%PATH%"
  dotnet publish samples\HultUI.Samples.HelloWorld -r win-x64 -c Release
  ```

Symptom of a missing setup: an MSB3073 link error whose command text contains
`'vswhere.exe' is not recognized` — the linker path resolved, but `vswhere`'s
error text was captured into the link command.

## GC settings for an app

A NativeAOT exe runs the same garbage collector as the JIT runtime, with the same defaults. The
framework leaves those defaults alone; the settings below are an app's choice. HultUI's five apps
share theirs in `apps/AppRuntime.props`, which each app's project imports.

### How to set them

Use `RuntimeHostConfigurationOption` with the GC's public names, in the app's project file:

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="System.GC.LOHThreshold" Value="524288" />
</ItemGroup>
```

A NativeAOT publish bakes the item into the exe, and a JIT build (`dotnet run`, the debugger)
writes it into the app's `runtimeconfig.json`, so both behave alike. A `DOTNET_` environment
variable still overrides it on a given machine (`DOTNET_GCLOHThreshold`, the value in hex).

**Trap:** ILC's `--runtimeopt:` switch, which the SDK uses for `gcServer`, is not a general way in.
`<IlcArg Include="--runtimeopt:GCLOHThreshold=80000" />` works, but
`<IlcArg Include="--runtimeopt:GCgen0MaxBudget=600000" />` builds and is ignored: a probe exe still
allocated 16.7 MB between gen-0 collections, and 6.1 MB with the `RuntimeHostConfigurationOption`
form. Check that a value is in effect, not only configured:

```csharp
var config = GC.GetConfigurationVariables();      // "LOHThreshold", "GCGen0MaxBudget", ...
int gen = GC.GetGeneration(new string('x', 150_000));  // a 300 KB string: 2 by default, 0 under 512 KB
```

### The large-object threshold: 512 KB in the apps

Objects of 85,000 bytes or more go on the large-object heap, which is collected only with gen 2.
`TextAreaElement` makes its whole text a new string on every edit, so a document above 42,500
characters puts every keystroke on that heap, and typing brings a background gen-2 collection every
few keys. The apps raise the threshold to 512 KB, which keeps text up to about 262,000 characters in
gen 0.

Measured in the apps' own views in AOT windows (round 5 of plan 17; three runs a side, alternated,
idle-gated, accessibility off), typing 507 characters into the middle of an 89,000-character
request body in Meridian:

| | Default (85,000 B) | 512 KB |
|---|---|---|
| Gen-2 collections | 103 | 2 |
| GC pause over the walk | 78.1 ms | 40.5 ms |
| Frame p95 / p99 | 1.32 / 1.80 ms | 1.02 / 1.35 ms |
| Per-key work p95 / p99 (handler and frames) | 2.08 / 2.56 ms | 1.85 / 2.17 ms |
| Process CPU over the walk | 1.11 s | 0.83 s |
| Private bytes after | 143.3 MB | 151.6 MB |

The cost is memory while such a document is edited: the long strings now pass through gen 0 and
gen 1, and GC committed memory rose 30.8 → 40.0 MB. The first collection after typing starts moves
them up a generation and pauses 3–4 ms once. Elsewhere it helped or did nothing: Junction's
History view (300 keys on a clone of this repository) kept 12.9 MB of large-object heap instead
of 34.4 MB and ended at 240.7 MB private instead of 270.7 MB (−11 %),
with 8 % less GC pause; Vesper's and Aperture's walks were unchanged; start-up did not move.

Above about 262,000 characters a TextArea's text is a large object again. Editors of bigger
documents need the text kept in pieces, which `TextAreaElement` does not do today.

### The gen-0 budget: left at the default

The GC sizes gen 0 from the CPU's cache (17.3 MB on a 33 MB-L3 desktop) and keeps it committed
once filled. Capping it (`System.GC.Gen0MaxBudget`) at 6, 8, 10 or 12 MB saved 1–9 % of private
bytes in light windows, but every value added collections, and 6 MB made Junction use more memory
and longer frames. None of the apps sets it; the numbers are in
[DECISIONS.md](DECISIONS.md#a-smaller-gen-0-budget-for-the-apps-measured-and-declined).

### After a burst that leaves large objects alive: one aggressive collection at rest

The collector decides how much memory to keep committed from what survives its collections, and it
gives the rest back only when it collects. A burst that allocates hundreds of megabytes and leaves a
few large objects alive ends with the committed memory of the burst, and an app at rest collects
nothing. Junction's big-file colour walk is one: after a walk through 675 KB files that kept their
texts (13.6 MB of large strings), the window held 202.7 MB working set with 92 MB committed to the
heap. A forced, compacting gen-2 collection with the large object heap compacted left 72 MB committed
for 24 MB of objects; `GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true)`
left 24 MB, and the window went to 134.0 MB, less than the 154.0 MB of the same walk keeping nothing
(round 17 of plan 17; the numbers are in [DECISIONS.md](DECISIONS.md)). It is a blocking collection:
run it once, when the burst is over and the app has stood idle a moment, on the UI thread between
frames (4–12 ms there), not on a timer or after every action. Count the idle moment from the window's
last input too (`Window.InputActivity`), or the pause lands in a frame of the scrolling that follows
the burst. Decide by the size of the burst, not by what it kept: a walk that finishes keeps nothing
and still leaves its committed memory (Junction after a 7,453-line walk: 123.1 MB working set, 33.5 MB
committed, at rest for good; 98.0 MB and 8.4 MB with the collection, round 18), while a small one is
not worth a collection (Junction and Vesper Commander collect after 2,000 lines or 32 MB allocated).
And stop a burst whose result nobody will take: give the walk a cancellation token that closing its
view cancels (`SyntaxHighlighter.TokenizeLines` takes one). Vesper's file viewer walked on for 31–36
MB and half a second of a core after an 8,000-line file was closed 150 ms after it opened (round 19).
`System.GC.ConserveMemory` (5) did less (175.4 MB) and adds gen-2 collections to every app; the apps
do not set it.

### A large JSON document stays in the shared pool

`JsonDocument` rents its arrays from `ArrayPool<byte>.Shared` and gives them back when it is
disposed, and the pool keeps them: a document of a large text leaves its arrays on the heap for good.
The UTF-8 copy that `JsonDocument.Parse(string)` makes is the smaller part (the exact byte count,
rounded up to a power of two); the larger is the table of tokens, which starts at 1 MB for a text
over 1 MB and doubles as it fills, every size it passed through kept. Meridian's spec of 2,000
operations (1.7 million characters) left 9.2 MB in the pool, 7.2 MB of it with the text parsed from
bytes. Read a large text with a `Utf8JsonReader` over its bytes, and make a document only of the
pieces the code reads (`JsonDocument.ParseValue(ref reader)`, disposed before the next): the pool then
holds what one piece needs, and the next piece takes the same arrays again. Meridian's spec parsed a
path at a time left 51 KB (round 9 of plan 17, `OpenApi.Parse` of bytes).

### The shared pool keeps a set of arrays on every thread

`ArrayPool<T>.Shared` keeps the last array of each size a thread gave back in slots of that thread's
own, and lets them go only when the thread exits or when gen-2 collections trim them (an array unused
across two of them at least 30 s apart). The apps have almost no gen-2 collections, and work on the
thread pool runs on whichever thread is free, so a buffer that background work grows keeps one array of
every size it passed through on every pool thread that ever ran that work. Junction's patch reads double
a buffer from 16K to 256K characters: 120 commits read on 4 threads kept 4.9–5.9 MB after a full GC,
2.5–3.0 MB of it on the large object heap, against 1.0 MB on one thread. Give such a buffer a pool of
its own, which every thread shares and which keeps a bounded number of each size:

```csharp
static readonly ArrayPool<char> Buffers = ArrayPool<char>.Create(maxArrayLength: 262_144, maxArraysPerBucket: 2);
```

The same 120 commits on 4 threads then kept 2.0 MB (LOH 1.0) and allocated less, 15.6 against 18.5 MB
on the first pass and the same 13.6 MB once warm (round 15 of plan 17). In Junction's real window, a
120-key History walk at a reading pace ended at 15.1 / 18.6 MB after a full GC instead of 17.0 / 19.7,
the large object heap 1.6 MB instead of 2.6 / 3.1.

## Measured results (HultUI.Samples.HelloWorld, win-x64)

| | NativeAOT | Framework-dependent | Self-contained (no AOT) |
|---|---|---|---|
| Shipping payload (excl. `.pdb`) | **~18 MB** | ~17 MB | ~90 MB+ |
| .NET runtime required on target | **None** | .NET 11 (~83 MB shared) | Bundled (in the 90 MB) |
| Managed code form | Native, in the `.exe` | Loose IL `.dll`s, JIT'd | Loose IL `.dll`s, JIT'd |
| JIT warmup | None | Yes | Yes |
| Native `.exe` size | 2.5 MB | 0.16 MB apphost stub | 0.16 MB apphost stub |

The three native libraries (Skia ~11.6 MB, SDL3 ~2.7 MB, HarfBuzz ~1.8 MB)
dominate the on-disk size in every configuration, which is why AOT and
framework-dependent look similar on disk. The decisive differences are
qualitative: AOT needs **no runtime installed** and has **no JIT warmup**, and
against the honest "no runtime needed" alternative — a self-contained non-AOT
build that bundles the whole runtime — AOT is roughly **5× smaller**.

### Startup, measured

Set `HULTUI_STARTUP=1` (stderr) or `HULTUI_STARTUP=<path>` (a file, which is what
a GUI-subsystem binary needs) and any HultUI app prints its start-up phases, timed
from when the OS started the process — so the runtime's own start, which no
in-process stopwatch can see, is included. Junction, win-x64, warm runs on one
Windows 11 machine (RTX 4080), time in ms since process start:

| phase | AOT | JIT (Release) |
|---|---|---|
| `SDL_Init` returned | 31 | 59 |
| `SDL_CreateWindow` returned | 179 | 212 |
| GL context current | 181 | 214 |
| Skia surface built | 186 | 229 |
| platform window ready | 195 | 246 |
| application ready | 196 | 251 |
| **first frame presented** | **224** | **391** |

AOT is worth ~165 ms here, and essentially all of it is JIT: the app's own stretch
— building the element tree, the first layout, the first paint, revealing the
window — falls from 139 ms to **29 ms**. Everything else the framework does is
already close to free (the Skia surface 5 ms, the `Window` constructor 1 ms).

What is left is not the framework's to spend. The ~150 ms inside the first
`SDL_CreateWindow` is SDL loading the GL driver — `opengl32.dll` plus the vendor
ICD plus the WGL extension probe — which it does lazily for the first window that
asks for OpenGL. Creating the GL context afterwards is 2 ms and Skia's `GRContext`
about 11 ms; the cost is the library load. It cannot be moved off the critical
path by any arrangement of app code, because no window can exist until it
finishes, and a window created without `SDL_WINDOW_OPENGL` cannot be upgraded
later (SDL refuses, and Win32 sets a pixel format once per `HWND`). So an AOT
start-up is roughly: 30 ms runtime + `SDL_Init`, 150 ms driver load, 17 ms
context/surface/DPI plumbing, 29 ms app — within a few ms of the floor for a GL
window on this machine.

**Watch the stretch between `SDL_CreateWindow` and the GL context.** It is the place a
display query lands, and one did: re-measured on 2026-10-06, the context came 150 ms after
the window. Frame pacing (2026-09-20) reads the display's refresh rate as the window is
sized, and it asked SDL for the *current* display mode — which makes SDL list every mode
the display offers first, the first time for each display: 115–150 ms on a 4K HDR monitor.
The desktop mode answers the same question for a window, which HultUI's fullscreen always
is, without the list. Six AOT launches each way, first frame 419–531 ms (median ~445) →
259–408 ms (median ~276); the context is current 5 ms after the window again.

The very first run after a driver update pays more: the first frame compiles
Skia's shader programs (~115 ms here rather than ~20 ms), after which the GPU
driver's own on-disk program cache serves them. That cache is the driver's, not
Skia's, and needs nothing from the app.

## AOT vs JIT throughput

A common expectation is that "native code" means faster throughput. For a
GC'd, managed framework that is **not** what AOT buys you — NativeAOT keeps the
full runtime, including the **same garbage collector**. Its wins are startup,
memory, and deployment, not steady-state CPU throughput. At steady state RyuJIT
plus dynamic profile-guided optimization (PGO) recompiles hot paths with real
runtime profiles and typically matches AOT, sometimes edging ahead.

`scripts/aot-vs-jit-benchmark.ps1` runs the js-framework-benchmark suite
(`HultUI.Samples.Benchmark --auto`) under both a JIT'd Release build and the
NativeAOT binary and tabulates the median per-operation latency. A representative
run (win-x64; single run, expect noise):

| operation | JIT (ms) | AOT (ms) | AOT/JIT |
|---|---|---|---|
| create 1,000 | 28.89 | 29.42 | 102% |
| update every 10th | 5.88 | 7.54 | 128% |
| select row | 0.78 | 0.70 | 90% |
| swap rows | 4.62 | 6.11 | 132% |
| remove row | 4.82 | 6.82 | 141% |
| create 10,000 | 374.28 | 423.76 | 113% |
| append 1,000 to 1,000 | 43.43 | 48.28 | 111% |
| clear 1,000 | 15.07 | 15.51 | 103% |

Warm JIT and AOT are a **wash**, with JIT slightly *ahead* on most operations —
dynamic PGO recompiling hot paths with real profiles is doing exactly what it is
supposed to. There is no steady-state throughput win from AOT.

**A cautionary tale about warmup.** An earlier version of this table (before the
benchmark had a global pre-warm) looked very different: `create 1,000` showed
JIT 64 ms vs AOT 30 ms, a seeming 2× AOT win. That was **not** throughput — it
was JIT tier-up leaking into the first measured metric, because the HultUI
assemblies start at Tier-0 and two per-metric warmup passes at process start were
not enough to promote the shared style/layout/text pipeline. The fix was a global
pre-warm in the suite (see the benchmark README); with it, `create 1,000` drops
to ~28 ms — the AOT figure — and the "win" evaporates. The lesson: **AOT's real
advantage is the cold path** (startup, warmup, first frames); at steady state it
keeps the same GC and the same performance envelope as a warmed JIT.

To isolate the managed slice from the GPU work, run the benchmark with
`--profile`, which breaks each operation into build / style / layout / render /
present — build+style+layout is the only part a backend swap can affect.
