# Profiles for Tempo's tests

- `TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json` and
  `TraceRead.Bench.AllocBench.Array-20261218-225205.speedscope.json`: BenchmarkDotNet
  0.16.0-preview.2's own Speedscope files, from the TraceRead spike's run of 2026-12-18
  (`spikes/TraceRead/README.md`). The first is CPU-bound; the second spends almost all of its time
  in the allocator, outside managed code.
- `fixture.nettrace`: `dotnet-trace` 9.0.661903 recording the program below (net11.0, Release),
  and `fixture.speedscope.json`, the same trace converted by `dotnet-trace convert --format
  speedscope`. The trace reader and the Speedscope reader must give the same tree from them.
  tests/Tempo.NetTrace.Smoke reads the trace from a NativeAOT exe.

To record them again:

```bash
dotnet build -c Release            # the program below, in a project of its own
dotnet-trace collect --profile dotnet-common,dotnet-sampled-thread-time -o fixture.nettrace -- <full path>/TraceFixture.exe
dotnet-trace convert --format speedscope -o fixture.json fixture.nettrace   # writes fixture.speedscope.json
```

The numbers the tests expect come from these files; a new recording changes them. The trace
names the folder it was recorded in (module loads, the command line); that folder was replaced,
in all 14 places, by `C:\src\hultui\tests\Tempo.Tests\Data\Profiles\recording-path------`,
the same length, so nothing else in the file moved. Do the same to a new recording: a trace
carries the recording machine's paths, and the user name in them.

```csharp
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace TraceFixture;

public static class Program
{
    public static int Main()
    {
        var background = new Thread(() => Work.Background(150)) { Name = "Background" };
        background.Start();
        var clock = Stopwatch.StartNew();
        long sum = 0;
        while (clock.ElapsedMilliseconds < 500) sum += Work.Hot(200_000);
        background.Join();
        return sum == 42 ? 1 : 0;
    }
}

public static class Work
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Hot(int n)
    {
        long sum = 0;
        for (int i = 0; i < n; i++) sum += (i * 31) ^ (sum >> 3);
        return sum + Inner(n / 4) + Allocate(64);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Inner(int n)
    {
        long sum = 0;
        for (int i = 0; i < n; i++) sum += (i % 7) ^ (sum >> 5);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Allocate(int n)
    {
        long total = 0;
        for (int i = 0; i < n; i++) total += new int[256].Length;
        return total;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Background(int ms)
    {
        var clock = Stopwatch.StartNew();
        long sum = 0;
        while (clock.ElapsedMilliseconds < ms) sum += Inner(100_000);
        return sum;
    }
}
```

`../FrameTimes/tempo-frames.csv` is a real `HULTUI_FRAME_TIMES` file: Tempo mounted headless by
the `run-hultui-app` driver (`--app tempo --open Data/TraceRead/results frames:120`) with
`HULTUI_INPUT_SCRIPT='key:Down*3/120,wheel:400:300:-2*2/100,dump:boxes.txt,type:say "hi"/20,key:Ctrl+Tab/50,key:Ctrl+Tab/50'`.
