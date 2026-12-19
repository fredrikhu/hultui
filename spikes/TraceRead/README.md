# TraceRead: BenchmarkDotNet outputs for Tempo (plan 23, step 0)

**Result: Tempo can read all three inputs in-process under NativeAOT.** BenchmarkDotNet writes a
`.nettrace` *and* a `.speedscope.json` for every profiled benchmark. The speedscope file reads with a
source-generated `System.Text.Json` context, AOT-clean, and gives exactly the same hot paths as
the trace. TraceEvent 4.0.2 reads the `.nettrace` with full managed names, but a plain NativeAOT
publish **crashes** opening TraceLog's `.etlx`. Keeping 9 constructors (one descriptor file) fixes
it at no size cost, and the AOT build is then 3-5× faster cold than JIT. Five things to know:

1. **The newest stable BenchmarkDotNet (0.15.8) cannot run on .NET 11.** It throws in validation
   before running anything. 0.16.0-preview.2 runs. 0.15.8's JSON (checked on .NET 10) has the
   same fields; only the measurement stages differ.
2. **CPU-only views miss allocation cost.** EventPipe marks each sample Managed or External. In
   the allocating benchmark the benchmark thread had 3,828 External samples and 17 Managed ones.
   Tempo has to show External time on the benchmark's thread, not just Managed samples.
3. **Method names lose method generic arguments.** `Hasher<int>.Mix<long>` is
   `Hasher`1[System.Int32].Mix(!!0,int32)`. Shared generic code shows `System.__Canon`.
4. **TraceLog needs an `.etlx` file on disk**: 2-3.2× the trace (99 MB for a 31 MB trace).
5. **TraceEvent brings 18 trim/AOT warnings** into any NativeAOT publish. They come from code paths
   EventPipe reading does not use, but HultUI's own code has zero.

2026-12-18, on the machine below. Raw output of every run is in [`results/`](results/), named by
question.

**Machine.** Intel i7-14700K, Windows 11 Pro (build 26300). .NET SDK 11.0.101, runtime 11.0.1.
The BenchmarkDotNet 0.15.8 check ran on runtime 10.0.16. dotnet-trace 9.0.661903 was already
installed as a global tool. Nothing was installed for this spike.

**Packages.** BenchmarkDotNet 0.16.0-preview.2 (0.15.8 for the stable check). Its EventPipeProfiler
uses TraceEvent 3.2.5 internally. Microsoft.Diagnostics.Tracing.TraceEvent 4.0.2 is the newest
stable (MIT). It brings Microsoft.Diagnostics.NETCore.Client 0.2.661903.

## What it is

Two console projects, deliberately not in `HultUI.slnx`. Both target `$(HultUITargetFramework)`
(net11.0), with `InvariantGlobalization` and nullable on.

- `Bench/` is three small BenchmarkDotNet classes, each with `[JsonExporterAttribute.Full]`.
  `Program.cs` adds `Job.ShortRun` and `EventPipeProfiler(EventPipeProfile.CpuSampling)`. They
  are set there, not as attributes, so that `--in-process` and `--no-trace` can reach them.
  - `ParamsBench.Sum` has `[Params(100, 10_000)] N` and `[Params("a", "b c")] Label`, so its names
    contain a space, quotes and colons.
  - `AllocBench` has `[MemoryDiagnoser]`, the baseline `Strings()` and `Array()`.
  - `HotBench.Hot` is about 77 % in `Hasher<int>.Mix<long>`, 15 % in `Hasher<string>.Mix<object>`
    (shared generic code) and 7 % in a local function.
- `Reader/` has `IsAotCompatible` on and references TraceEvent 4.0.2.
  - `Q1.cs` reads the JSON reports with `JsonDocument`.
  - `Q2.cs` reads a `.nettrace` with TraceLog. It also streams it raw with
    `EventPipeEventSource`, and makes a thread-time pass with `SampleProfilerThreadTimeComputer`,
    which is what the speedscope converters use.
  - `Q3.cs` reads speedscope with a source-generated `JsonSerializerContext`.
  - `TraceEvent.roots.xml` is question 4's fix.

## Running it

Benchmark runs and NativeAOT publishes are heavy. On the shared desk machine, run each one under
the machine-wide timing lock (`with-timing-lock.ps1`). Keep the artifacts outside the spike folder.

```bash
dotnet build spikes/TraceRead/Bench -c Release
dotnet spikes/TraceRead/Bench/bin/Release/net11.0/Bench.dll --filter '*' --artifacts <artifacts>   # ~2 min

dotnet build spikes/TraceRead/Reader -c Release
R=spikes/TraceRead/Reader/bin/Release/net11.0/Reader.exe
$R q1 <artifacts> spikes/TraceRead/results               # also writes the trimmed JSON samples
$R q2 <artifacts>/TraceRead.Bench.HotBench.Hot-*.nettrace HotPath 4        # focus, passes
$R q2 <artifacts>/TraceRead.Bench.AllocBench.Array-*.nettrace AllocBench 4
$R q3 <artifacts>/TraceRead.Bench.HotBench.Hot-*.speedscope.json HotPath

# Question 4: plain | etlx (the fix) | true (root all of TraceEvent). Delete the native obj folder
# between variants: an edited descriptor alone does not make an incremental publish relink.
rm -rf spikes/TraceRead/Reader/obj/Release/net11.0/win-x64/native
dotnet publish spikes/TraceRead/Reader -c Release -r win-x64 -p:PublishAot=true \
  -p:RootTraceEvent=etlx -p:TrimmerSingleWarn=false -o spikes/TraceRead/Reader/bin/publish-etlx

# The stable BenchmarkDotNet, on .NET 10, in-process, JSON only (question 1):
dotnet build spikes/TraceRead/Bench -c Release -p:BdnVersion=0.15.8 -p:HultUITargetFramework=net10.0 \
  -p:BaseOutputPath=bin/bdn0158/ -p:BaseIntermediateOutputPath=obj/bdn0158/
dotnet spikes/TraceRead/Bench/bin/bdn0158/Release/net10.0/Bench.dll --filter '*' --in-process --no-trace --artifacts <dir>
```

## 1. What does BenchmarkDotNet write, and how does a trace map to its benchmark?

Files: [q1-report-shape.txt](results/q1-report-shape.txt). Versions:
[q1-bdn-versions.txt](results/q1-bdn-versions.txt). Trimmed reports (first benchmark only, one
measurement of each stage): `results/*.trimmed.json`.

**Stable 0.15.8 on a net11.0 host** throws `NotImplementedException: GetRuntimeVersion not
implemented for NotRecognized` in `DotNetSdkValidator`. This happens before any benchmark runs, out
of process and with `--inProcess` alike: 0.15.8 has no .NET 11 moniker. **0.16.0-preview.2 knows
`Core11_0` and runs as is.**

The in-process toolchain is not a way round it. 0.15.8 in-process on .NET 10 **hangs** with
EventPipeProfiler. The profiled process is the host itself, so the trace stream never ends: the
file grew to 13 MB in 4 minutes after the first benchmark, until the run was stopped by its PID.
In-process with `--no-trace` it writes the JSON. A second surprise: 0.16 renamed
`InProcessEmitToolchain.Instance` to `.Default`.

**Files in the artifacts folder:**

| File | Where | One per |
|---|---|---|
| `BenchmarkRun-<yyyyMMdd-HHmmss>.log` | root | run |
| `<stem>-<yyyyMMdd-HHmmss>.nettrace` (2.3-31 MB) | root | benchmark case |
| `<stem>-<yyyyMMdd-HHmmss>.speedscope.json` (90-360 KB) | root | benchmark case |
| `<Namespace>.<Type>-report-full.json` | `results/` | benchmark class |
| `-report.csv`, `-report-github.md`, `-report.html` (default exporters) | `results/` | benchmark class |

**Yes, BenchmarkDotNet writes the `.speedscope.json` itself.** `EventPipeProfiler.ProcessResults`
converts each trace with TraceEvent, the same way dotnet-trace does. It is 6-220× smaller than the
trace.

**Trace name rule** (from `ArtifactFileNameHelper` and `FolderNameHelper`, confirmed on all 7
traces):

- The stem is the JSON's `FullName` with every character that is invalid in a Windows file name
  (`" < > | : * ? \ /` and control characters) replaced by `_`.
  - `TraceRead.Bench.ParamsBench.Sum(N: 100, Label: "b c")` becomes
    `TraceRead.Bench.ParamsBench.Sum(N_ 100, Label_ _b c_)`.
  - On Linux only `/`, NUL and `< > :` are replaced, so `"` survives there. Escape both sides with
    the Windows set and one rule matches both.
- The timestamp is local time, taken when that benchmark's profiled run started. Nothing in the
  JSON points at the trace. Match by stem; take the newest when several share it.
- From the source, not observed:
  - A path longer than 260 minus a reserve on Windows becomes `<Type>.<Method>-hash<Murmur>`.
  - Several jobs in one config add `-<runtime>`, `-<toolchain>` or `-<job index>` before the
    timestamp.

**JSON report, top level:**

- `Title`
- `HostEnvironmentInfo`: `BenchmarkDotNetCaption`, `BenchmarkDotNetVersion`, `OsVersion`,
  `ProcessorName`, `PhysicalProcessorCount`, `PhysicalCoreCount`, `LogicalCoreCount`,
  `RuntimeVersion`, `Architecture`, `HasAttachedDebugger`, `HasRyuJit`, `Configuration`,
  `DotNetCliVersion`, `ChronometerFrequency{Hertz}`, `HardwareTimerKind`
- `Benchmarks[]`

**JSON report, per benchmark:**

- Identity:
  - `DisplayInfo`, for example `"HotBench.Hot: ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3)"`.
    It is the only place the job appears.
  - `Namespace`, `Type`, `Method`, `MethodTitle`, `FullName`, `HardwareIntrinsics`.
  - `Parameters`, for example `"N=100&Label=b c"`. It is not escaped, so `&` or `=` inside a value
    is ambiguous; parse parameters from `FullName` instead.
- `Statistics`, in **nanoseconds per operation**:
  - `OriginalValues[]`, `N`, `Min`, `LowerFence`, `Q1`, `Median`, `Mean`, `Q3`, `UpperFence`,
    `Max`, `InterquartileRange`.
  - `Lower/Upper/AllOutliers[]`, `StandardError`, `Variance`, `StandardDeviation`, `Skewness`,
    `Kurtosis`.
  - `ConfidenceInterval{N, Mean, StandardError, Level, Margin, Lower, Upper}`. `Level` is an enum
    written as a number (`12`).
  - `Percentiles{P0, P25, P50, P67, P80, P85, P90, P95, P100}`.
- `Memory{Gen0Collections, Gen1Collections, Gen2Collections, TotalOperations, BytesAllocatedPerOperation}`:
  **only with `[MemoryDiagnoser]`**. Without it the field is absent, not null.
- `Metrics[]{Value, Descriptor{Id, DisplayName, Legend, NumberFormat, UnitType, Unit, TheGreaterTheBetter, PriorityInCategory}}`:
  - Also only with `[MemoryDiagnoser]` here: `Gen0Collects`, `Gen1Collects`, `Gen2Collects`,
    `Allocated Memory`.
  - `UnitType` is a number.
- `Measurements[]{IterationMode, IterationStage, LaunchIndex, IterationIndex, Operations, Nanoseconds}`:
  - `Nanoseconds` is for the whole iteration; divide by `Operations`.
  - 0.16.0-preview.2 stages: `Workload/Jitting, Pilot, Warmup, Actual, Result`, plus `Workload/Extra`
    with the memory diagnoser.
  - 0.15.8 also has `Overhead/Jitting, Warmup, Actual`. The distribution chart wants
    `Workload/Actual`.
- **Not in the JSON:** the baseline flag, `Ratio`, job characteristics as fields, and trace paths.
  The CSV has the job columns and the ratios.

## 2. Does TraceEvent's TraceLog give call stacks with managed names?

Results: [q2-hot-jit.txt](results/q2-hot-jit.txt),
[q2-alloc-array-jit.txt](results/q2-alloc-array-jit.txt) and
[q2-alloc-strings-jit.txt](results/q2-alloc-strings-jit.txt).

**Yes.** The path, all public API:

1. `TraceLog.CreateFromEventPipeDataFile(nettrace, etlx)`, then `new TraceLog(etlx)`.
2. `new SampleProfilerTraceEventParser(log.Events.GetSource()).ThreadSample += ...`. The event
   types live in `Microsoft.Diagnostics.Tracing.EventPipe`.
3. In the handler, `data.Type` is `ClrThreadSampleType.Managed` or `.External`.
4. `data.CallStack()` gives frames by `.Caller`, each with `CodeAddress.FullMethodName` and
   `.ModuleName`.

Hot benchmark, 2,096 Managed samples whose stack contains `HotPath`. Top frames by self samples:

```
  1606  76.6%  bench!TraceRead.Bench.Hasher`1[System.Int32].Mix(!!0,int32)
   315  15.0%  bench!TraceRead.Bench.Hasher`1[System.__Canon].Mix(!!0,int32)
   144   6.9%  bench!TraceRead.Bench.HotPath.<Local>g__Spin|3_0(int32)
    10   0.5%  bench!TraceRead.Bench.HotPath.Cold(int32)
     7   0.3%  System.Private.CoreLib!System.Marvin.ComputeHash32(unsigned int8&,unsigned int32,unsigned int32,unsigned int32)
     6   0.3%  bench!TraceRead.Bench.HotPath.Run(int32)
     5   0.2%  bench!TraceRead.Bench.HotPath.Middle(int32)
```

By inclusive samples, the entry point, BenchmarkDotNet's engine frames, `HotBench.Hot()` and
`HotPath.Run` are all at 100 %. Then come `WorkloadActionUnroll` (99.9 %), `HotPath.Middle`
(76.9 %) and `Hasher<Int32>.Mix` (76.6 %). The other 8 of the 15 are at 100 % too: BenchmarkDotNet
and async plumbing (the results file lists them).

**Names.** Frames are `module!Namespace.Type.Method(signature)`:

- The signature is IL style: `class System.String[]`, `value class ...`, `int32`, `unsigned int8&`.
- A type's generic arguments are shown, as `[System.Int32]`, and shared code shows
  `[System.__Canon]`.
- **A method's generic arguments are not shown** (`Mix(!!0,int32)`).
- Compiler names come through raw: `<Local>g__Spin|3_0`, `Engine+<RunCore>d__21.MoveNext()`.
- The module is the file name without extension. The user assembly `Bench.dll` reads as `bench`.
- dotnet-trace 9's own converter (TraceEvent 3.1.23) names CoreLib `System.Private.CoreLib.il`
  where 3.2.5 and 4.0.2 say `System.Private.CoreLib`. Normalise module names.

**Unresolved frames:** 1 distinct (`?!?`, no module either), 1 of 31,817 frame occurrences. None
under the focus.

**Where the names come from:**

- 1,073 `Method/LoadVerbose` events while the session ran.
- The rundown at the end: 3,883 `Method/DCStopVerbose` and 1,931 `ILToNativeMapDCStop`. These
  name ready-to-run framework code.
- TraceLog folds the rundown into its tables and drops those events from the etlx's own event
  list. Only the raw stream shows them.
- No PDBs or symbol server are needed for managed frames. EventPipe stacks hold managed frames only.

**Sampling.** 17,973 `Thread/Sample` events in 4.5 s on 9 threads: about one per thread every
2 ms (36,343 ms of thread time / 17,973). 88 % are External: idle threads, plus the runtime's
native code.

**External matters.** Look at `AllocBench.Array` (`new int[1024]`).

- The benchmark thread had **3,828 External samples and only 17 Managed**.
- Each External sample still carries the managed stack at the transition, with leaf
  `AllocBench.Array()`. The time is in the allocator and GC.
- `Strings()`: 3,028 Managed and 152 External.

A "CPU samples only" flame graph would show the allocating benchmark as almost empty. Speedscope
keeps this as `UNMANAGED_CODE_TIME` (question 3).

**Timing and size.** Times are milliseconds: cold is the first pass in the process; warm is the
range of passes 2-4.

| trace | etlx | JIT cold | JIT warm | AOT cold | AOT warm | reopen etlx (JIT) | raw stream (JIT) |
|---|---|---|---|---|---|---|---|
| Hot, 2.30 MB | 4.57 MB | 219 | 75-83 | 42 | 27-29 | 22 | 16 |
| Strings, 6.63 MB | 19.4 MB | 338 | 95-194 | 69 | 64 | 27 | 22 |
| Array, 30.9 MB | 99.1 MB | 677 | 240-288 | 224 | 224-227 | 61 | 111 |

- Each pass is convert, then open, then walk. Converting to etlx is 65-85 % of a pass.
- The AllocBench traces are large because the CpuSampling profile also turns on runtime GC events.
  The Array trace has 670,029 events: 254k `GC/GenerationRange` and 127k `GC/MarkWithType`.
- Thread time weighted per sample, what speedscope stores, gives the same order and the same
  percentages within 0.3 points: 76.4 / 15.3 / 6.9 %.

## 3. Speedscope

Results: [q3-hot-speedscope-jit.txt](results/q3-hot-speedscope-jit.txt) (focus `HotPath`),
[q3-hot-speedscope-all-jit.txt](results/q3-hot-speedscope-all-jit.txt) (everything) and
[q3-hot-dotnet-trace-convert-jit.txt](results/q3-hot-dotnet-trace-convert-jit.txt).

BenchmarkDotNet's file. dotnet-trace's `convert --format speedscope` gives the same structure and
numbers.

- **Header:** `$schema` (the speedscope schema URL), `exporter`
  (`Microsoft.Diagnostics.Tracing.TraceEvent@3.2.5.0`), `name`, `activeProfileIndex: 0`.
- **`shared.frames[]`:** 249 entries, `{name}` only, never `file`, `line` or `col`. The name is the
  same `module!method(signature)` string TraceLog gives.
- **`profiles[]`:** one per thread, all **`evented`**, unit `milliseconds`, named
  `"Thread (<tid>)"`. Each has `startValue`, `endValue` and `events[]` of `{type: "O"|"C", at, frame}`.
  - The hot thread had 5,830 events; the idle threads listed had 14-22.
  - Open and close are balanced; checked, 0 unbalanced.
  - No `sampled` profiles appear, but the reader handles both.
- **Pseudo-frames** to strip or style:
  - The root of every stack is `Process64 dotnet (<pid>) Args: ...` (the full command line, with
    the benchmark name), then `(Non-Activities)`, then `Threads`, then `Thread (<tid>)`.
  - Samples inside BenchmarkDotNet's start/stop activities are grouped under `(Activities)`, then
    `Activity Benchmark(/#pid/1/72/,/benchmarkName=...)`.
    - Under that come stage activities: `Activity WorkloadJitting(...)`, `WorkloadPilot`,
      `WorkloadWarmup` and `WorkloadActual`.
    - That is a free marker for "this was the measured part", so a flame graph can show only
      `WorkloadActual`.
    - In the `.nettrace` these are EventSource start/stop events, which the
      thread-time pass (`SampleProfilerThreadTimeComputer`) groups the same way.
  - **The top of every stack is a pseudo-frame:** `CPU_TIME` (Managed) or `UNMANAGED_CODE_TIME`
    (External). Self time belongs to the frame under it.
  - For the hot trace, 88.3 % of all thread time is `UNMANAGED_CODE_TIME`, mostly idle threads.
- **Same top frames as question 2.** Self `CPU_TIME` under `HotPath` is identical to TraceLog's
  thread-time pass, to the 0.1 ms: 3225.4 / 644.8 / 289.4 / 20.1 / 14.0 ms. That is 76.4 / 15.3 /
  6.9 / 0.5 / 0.3 %; raw sample counts give 76.6 / 15.0 / 6.9 / 0.5 / 0.3 %.
- **dotnet-trace's converter is also available.** dotnet-trace 9.0.661903 is installed, and its
  output matched apart from the module name above. It replaces the `-o` extension with
  `.speedscope.json`.
- **Speed:** parsing the 360 KB file takes 30 ms under JIT and 3 ms under NativeAOT. Computing the
  ranking takes 6 ms.

## 4. NativeAOT

Results: [q4-aot-publish.txt](results/q4-aot-publish.txt) (every warning, verbatim),
[q4-aot-plain-hot.txt](results/q4-aot-plain-hot.txt) (the crash), and
`q4-aot-{etlx,rooted}-{hot,alloc-array}.txt`.

**Build:** zero warnings with `IsAotCompatible` (the AOT and trim analyzers on). That only covers
this project's code. TraceEvent has no trim annotations, so calling it raises nothing at build time.

**Publish** (`-r win-x64 -p:PublishAot=true`) succeeds. By default it gives 4 summary warnings:
IL2104 ×2 (TraceEvent and FastSerialization "produced trim warnings"), IL3053 ×1 and IL3002 ×1.
With `-p:TrimmerSingleWarn=false` there are **18 warnings**, all inside TraceEvent:

| Code | Count | Where |
|---|---|---|
| IL3050 | 6 | `ProcessMappingSymbolMetadata` JSON (de)serialisation; `DynamicObject` base of `TraceEvent` |
| IL2026 | 5 | the same JSON calls; `WindowsDeviceToVolumeMap` reflection |
| IL2067 | 2 | **`FastSerialization.Deserializer.CreateDefault(Type)` → `Activator.CreateInstance`**; `DynamicTraceEventData.GetDefaultValueByType` |
| IL2075 | 2 | `WindowsDeviceToVolumeMap.DisableLegacyPathHandling` |
| IL2050 | 1 | `Dia2Lib.DiaLoader` COM P/Invoke |
| IL2057 | 1 | `DynamicTraceEventData.PayloadFetch.FromStream` → `Type.GetType(string)` |
| IL3002 | 1 | `NativeDlls.LoadNative` → `Module.FullyQualifiedName` |

First of them verbatim:

```
ILC : Trim analysis warning IL2067: FastSerialization.Deserializer.CreateDefault(Type): 'type' argument does not satisfy 'DynamicallyAccessedMemberTypes.PublicParameterlessConstructor' in call to 'System.Activator.CreateInstance(Type)'. ...
ILC : AOT analysis warning IL3050: Microsoft.Diagnostics.Tracing.TraceEvent.TraceEvent(Int32,Int32,String,Guid,Int32,String,Guid,String): Using member 'System.Dynamic.DynamicObject.DynamicObject()' which has 'RequiresDynamicCodeAttribute' can break functionality when AOT compiling. ...
ILC : Trim analysis warning IL2057: Microsoft.Diagnostics.Tracing.Parsers.DynamicTraceEventData.PayloadFetch.FromStream(Deserializer): Unrecognized value passed to the parameter 'typeName' of method 'System.Type.GetType(String)'. ...
```

**Does the published exe read the trace? Not as is.** `CreateFromEventPipeDataFile` works.
`new TraceLog(etlx)` then throws:

```
FastSerialization.SerializationException: Unable to create an object of type
Microsoft.Diagnostics.Tracing.Etlx.TraceCodeAddresses+ILToNativeMap. It must either have a
parameterless constructor or have been registered with the deserializer via RegisterFactory.
```

FastSerialization makes every object it has no factory for by type name. TraceEvent 4.0.2 has 28
`IFastSerializable` classes (found by reflection). The 9 with a public parameterless constructor are
the ones `CreateDefault` can make, and trimming removes those constructors.

| Variant | Reader.exe | Warnings | Reads `.nettrace` |
|---|---|---|---|
| plain | 11,371,008 B | 18 | **no, crashes** (speedscope and JSON fine) |
| **etlx**: `TraceEvent.roots.xml` keeps those 9 constructors | **11,372,544 B** | **18, the same ones** | **yes, identical to JIT** on all three traces |
| keep whole types (Etlx namespace + 11 parser types) | 15,866,880 B | 30 (+12 IL3050 from `System.Linq.Expressions`) | yes |
| `TrimmerRootAssembly` TraceEvent + FastSerialization | 18,379,776 B | 31 (+10 IL3052 COM, IL2026, IL2072, IL3002) | yes |

- For scale, a NativeAOT hello world using `JsonDocument` is 1,216,000 B, so TraceEvent costs
  roughly 9-10 MB in the exe.
- AOT output matched JIT line for line: counts, rankings, names, unresolved frames and event
  counts. Only the timings differ, and AOT is faster (question 2's table).
- **Trap:** editing a `TrimmerRootDescriptor` file does not make an incremental publish relink.
  Delete `obj/.../win-x64/native` first, or you measure the old exe.

**Package size:**

- The nupkg is 5,411,905 B; extracted in the NuGet cache it is 20 MB.
- Managed `lib/netstandard2.0` (the only target framework):
  - `Microsoft.Diagnostics.Tracing.TraceEvent.dll` 3.3 MB, `Microsoft.Diagnostics.FastSerialization.dll` 77 KB.
  - `Dia2Lib.dll` 59 KB and `TraceReloggerLib.dll` 23 KB, both COM interop assemblies.
  - About 1.1 MB of XML docs.
- **Windows-only native DLLs**, in `build/native/{amd64,arm64,x86}`:
  - `KernelTraceControl.dll` (ETW kernel sessions) and `msdia140.dll` (PDB reading).
  - 2.5 MB for amd64, 5.4 MB arm64, 2.4 MB x86.
- Its `build/` and `buildTransitive/` props copy those natives:
  - all three architectures into a RID-less build: 10 MB in `bin/`, which the repo's
    `HultUITrimForeignNativeAssets` does not catch, because they are `None` items;
  - only the matching architecture for a `win-*` RID;
  - none for other RIDs.
- They are dead weight for EventPipe reading. `Reader.exe` copied alone to an empty folder read the
  trace identically.
- It also brings Microsoft.Diagnostics.NETCore.Client (151 KB): live sessions, unused here.

## 5. Linux (from the package and its source; not run)

**Nothing on the EventPipe path is Windows-only.**

- The package has one `netstandard2.0` assembly for every OS. The props copy the natives only for
  RID-less and `win-*` builds.
- `CreateFromEventPipeDataFile` is `new EventPipeEventSource(file)` plus
  `CreateFromEventPipeEventSources`: managed parsing of the nettrace format.
- The Windows-only code in `TraceLog.cs` sits behind `RuntimeInformation.IsOSPlatform(Windows)`.
  It is in native-symbol lookup (`OpenPdbForModuleFile`, `WindowsDeviceToVolumeMap`), which runs
  only if you call `LookupSymbolsForModule`. This reader never does: managed names come from
  events.
- The warnings in question 4 are also on paths the reader does not use: KernelTraceControl, DIA
  and the relogger are ETW-only.
- dotnet-trace's `convert` and BenchmarkDotNet's `SpeedScopeExporter` run this same TraceLog path
  on Linux and macOS.

**Still unproven:** the AOT exe on linux-x64. `scripts/wsl-test.sh` exists, but this spike did not
set up WSL. Also unproven: a trace recorded on Linux, with `.so` module names, through the 9-ctor
descriptor.

## Recommendation for plan 23 §4.2

1. **Hot paths from speedscope first, as planned, and for BenchmarkDotNet that is enough.**
   - BenchmarkDotNet writes a `.speedscope.json` beside every trace.
   - Reading it needs no TraceEvent, is AOT-clean with a source-generated context, and gives the
     same numbers.
   - It is 6-220× smaller than the trace.
   - Strip the root grouping frames. Use the `Activity WorkloadActual` frame to isolate the
     workload. Put self time on the frame under `CPU_TIME` / `UNMANAGED_CODE_TIME`. **Show
     `UNMANAGED_CODE_TIME` on the benchmark thread** as its own colour, or allocation-heavy
     benchmarks look empty.
2. **Read `.nettrace` in-process with TraceEvent 4.0.2 under NativeAOT**, for traces that come
   without a speedscope file: `dotnet-trace collect`, or a deleted sidecar. Do not ship Tempo as a
   JIT build, and do not shell out to dotnet-trace. Conditions:
   - Ship `TraceEvent.roots.xml` (9 constructors) with Tempo's reader project. It costs 1.5 KB.
   - Add a CI smoke test that publishes NativeAOT and reads a small checked-in `.nettrace`. The
     missing constructor fails only at run time, and a TraceEvent update can add `IFastSerializable`
     types.
   - Isolate TraceEvent in its own reader project (for example `Tempo.Readers.NetTrace`). Accept
     or suppress its 18 publish warnings there, and only there: they are inside TraceEvent, on
     paths the reader does not use. HultUI's own zero-warning rule stays intact.
   - Publish with a RID so only one architecture's natives come along. Or drop them with a target:
     the reader does not need them.
   - Write the etlx to a temp folder, at 2-3.2× the trace size, and delete it, or keep it as a
     cache: reopening it is 6-61 ms. `TraceLog(Stream)` is internal.
3. **Match benchmarks to traces** by `Escape(FullName)` with the Windows character set, plus
   `-yyyyMMdd-HHmmss`, newest first.
4. **Read the BenchmarkDotNet JSON with `JsonDocument`** or a source-generated context:
   - Treat `Memory` and `Metrics` as optional.
   - Divide `Nanoseconds` by `Operations`.
   - Parse parameters from `FullName`, not `Parameters`.
   - Take the job from `DisplayInfo`.
   - Expect no baseline flag. If Tempo's ratio view needs the baseline, it has to come from the
     CSV.
5. **Pin BenchmarkDotNet ≥ 0.16** for anything that has to run on .NET 11. Tempo only reads files,
   so it must accept both 0.15 and 0.16 JSON; the fields are the same.

## Open

- Linux: the AOT exe on linux-x64 and a Linux-recorded trace (WSL).
- A `dotnet-trace collect` trace that attaches late. Its names depend on the rundown, not on load
  events.
- Method generic arguments. If the call tree must tell `Mix<long>` from `Mix<int>`, that needs
  `MethodLoadVerbose`'s signature or the PDB; EventPipe's name alone does not have it.
