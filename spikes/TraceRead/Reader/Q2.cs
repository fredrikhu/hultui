using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.EventPipe;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;
using Microsoft.Diagnostics.Tracing.Stacks;

namespace TraceRead;

/// <summary>
/// Question 2: read a BenchmarkDotNet EventPipe trace in-process with TraceEvent's TraceLog, build a
/// call stack per CPU sample with managed method names, and rank frames by inclusive and self
/// samples. Timed cold (first pass in the process) and warm (later passes).
/// </summary>
internal static class Q2
{
    private const int Top = 15;

    public static int Run(string nettrace, string? focus, int repeat)
    {
        long size = new FileInfo(nettrace).Length;
        Console.WriteLine($"# q2: {Path.GetFileName(nettrace)}");
        Console.WriteLine($"trace size {size:N0} bytes; process is {(RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")}; focus \"{focus}\"");

        string etlx = Path.Combine(Path.GetTempPath(), $"traceread-{Environment.ProcessId}.etlx");
        Samples? samples = null;
        for (int run = 0; run < Math.Max(1, repeat); run++)
        {
            File.Delete(etlx);
            var sw = Stopwatch.StartNew();
            TraceLog.CreateFromEventPipeDataFile(nettrace, etlx);
            double convert = sw.Elapsed.TotalMilliseconds;
            using var log = new TraceLog(etlx);
            double open = sw.Elapsed.TotalMilliseconds - convert;
            var s = Collect(log);
            double stacks = sw.Elapsed.TotalMilliseconds - convert - open;
            Console.WriteLine($"pass {run + 1} ({(run == 0 ? "cold" : "warm")}): nettrace->etlx {convert,6:F0} ms, open etlx {open,4:F0} ms, " +
                              $"walk samples+stacks {stacks,5:F0} ms, total {sw.Elapsed.TotalMilliseconds,6:F0} ms");
            samples ??= s;
        }

        {
            var sw = Stopwatch.StartNew();
            using var log = new TraceLog(etlx);
            Collect(log);
            Console.WriteLine($"reopen the existing etlx and walk again: {sw.Elapsed.TotalMilliseconds:F0} ms; etlx size {new FileInfo(etlx).Length:N0} bytes");
        }

        samples!.Print(focus);
        ThreadTime(etlx, focus);
        EventKinds(etlx);
        RawKinds(nettrace);
        File.Delete(etlx);
        return 0;
    }

    /// <summary>Every SampleProfiler Thread/Sample event, its type, and its managed stack (leaf first).</summary>
    private static Samples Collect(TraceLog log)
    {
        var s = new Samples();
        var source = log.Events.GetSource();
        var parser = new SampleProfilerTraceEventParser(source);
        var frames = new List<int>(64);
        parser.ThreadSample += data =>
        {
            s.Total++;
            s.ByType[data.Type.ToString()] = s.ByType.GetValueOrDefault(data.Type.ToString()) + 1;
            s.AllThreads.Add(data.ThreadID);
            bool managed = data.Type == ClrThreadSampleType.Managed;   // External: in native code (waiting, GC, allocator, JIT)
            var cs = data.CallStack();
            if (cs is null) { if (managed) s.NoStack++; return; }
            frames.Clear();
            for (var f = cs; f is not null; f = f.Caller)
                frames.Add(s.Frame(f.CodeAddress));
            if (managed)
            {
                s.Stacks.Add(frames.ToArray());
                s.CpuThreads.Add(data.ThreadID);
            }
            else
            {
                s.ExternalStacks.Add(frames.ToArray());
            }
        };
        source.Process();
        s.OtherEvents = log.EventCount;
        return s;
    }

    /// <summary>
    /// What dotnet-trace's and BenchmarkDotNet's speedscope conversion does: SampleProfilerThreadTimeComputer
    /// into a MutableTraceEventStackSource, which weights each sample by the time to the thread's next one.
    /// </summary>
    private static void ThreadTime(string etlx, string? focus)
    {
        var sw = Stopwatch.StartNew();
        using var log = new TraceLog(etlx);
        var source = new MutableTraceEventStackSource(log) { OnlyManagedCodeStacks = true };
        new SampleProfilerThreadTimeComputer(log, null!) { IncludeEventSourceEvents = false }.GenerateThreadTimeStacks(source);
        var self = new Dictionary<string, double>();
        double total = 0, cpu = 0;
        source.ForEach(sample =>
        {
            var names = new List<string>();
            for (var st = sample.StackIndex; st != StackSourceCallStackIndex.Invalid; st = source.GetCallerIndex(st))
                names.Add(source.GetFrameName(source.GetFrameIndex(st), false));
            total += sample.Metric;
            // names[0] is the CPU_TIME / UNMANAGED_CODE_TIME pseudo-frame; names[1] the real leaf.
            if (names.Count < 2 || names[0] != "CPU_TIME") return;
            if (focus is not null && !names.Any(n => n.Contains(focus, StringComparison.Ordinal))) return;
            cpu += sample.Metric;
            self[names[1]] = self.GetValueOrDefault(names[1]) + sample.Metric;
        });
        Console.WriteLine($"\n## thread-time pass (the speedscope computation): {sw.Elapsed.TotalMilliseconds:F0} ms; " +
                          $"{total:F0} ms of thread time, {cpu:F0} ms CPU_TIME{(focus is null ? "" : " under the focus")}");
        Console.WriteLine($"top {Top} by self CPU_TIME ms:");
        foreach (var (name, ms) in self.OrderByDescending(kv => kv.Value).Take(Top))
            Console.WriteLine($"  {ms,8:F1} ms {100 * ms / cpu,5:F1}%  {name}");
    }

    /// <summary>What the trace holds besides samples: the heaviest providers/events.</summary>
    private static void EventKinds(string etlx)
    {
        using var log = new TraceLog(etlx);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in log.Events)
        {
            string key = $"{e.ProviderName}/{e.EventName}";
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        Console.WriteLine($"\n## events in the etlx by provider/name ({counts.Count} kinds; top 12)");
        foreach (var (k, n) in counts.OrderByDescending(kv => kv.Value).Take(12))
            Console.WriteLine($"  {n,8:N0}  {k}");
        // Where managed names come from: method-load events while the session runs, and the rundown
        // at session end. TraceLog may drop events it has folded into its tables, so count the raw
        // .nettrace too (EventPipeEventSource streams it; no etlx, but no stacks either).
        foreach (var (k, n) in counts.Where(kv => kv.Key.Contains("Rundown", StringComparison.Ordinal) || kv.Key.Contains("Method/", StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {n,8:N0}  {k}  (method naming, in the etlx)");
    }

    private static void RawKinds(string nettrace)
    {
        var sw = Stopwatch.StartNew();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        long all = 0;
        using (var source = new EventPipeEventSource(nettrace))
        {
            source.AllEvents += _ => all++;
            // Runtime events carry no names in the stream's metadata; the CLR parsers name them.
            Action<TraceEvent> count = e =>
            {
                string key = $"{e.ProviderName}/{e.EventName}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            };
            source.Clr.All += count;
            new ClrRundownTraceEventParser(source).All += count;
            source.Process();
        }
        Console.WriteLine($"\n## raw .nettrace via EventPipeEventSource: {all:N0} events, {counts.Count} runtime kinds, streamed in {sw.Elapsed.TotalMilliseconds:F0} ms");
        foreach (var (k, n) in counts.Where(kv => kv.Key.Contains("Rundown", StringComparison.Ordinal) || kv.Key.Contains("Method/", StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {n,8:N0}  {k}  (method naming, raw)");
    }

    private sealed class Samples
    {
        public int Total, NoStack;
        public long OtherEvents;
        public readonly SortedDictionary<string, int> ByType = new(StringComparer.Ordinal);
        public readonly HashSet<int> AllThreads = [], CpuThreads = [];
        public readonly List<int[]> Stacks = [], ExternalStacks = [];
        private readonly List<string> _names = [];
        private readonly Dictionary<CodeAddressIndex, int> _byAddress = [];
        private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
        private readonly HashSet<int> _unresolved = [];

        public int Frame(TraceCodeAddress ca)
        {
            if (_byAddress.TryGetValue(ca.CodeAddressIndex, out int id)) return id;
            string method = ca.FullMethodName;
            bool unresolved = string.IsNullOrEmpty(method);
            string name = $"{(string.IsNullOrEmpty(ca.ModuleName) ? "?" : ca.ModuleName)}!{(unresolved ? "?" : method)}";
            if (!_byName.TryGetValue(name, out id))
            {
                id = _names.Count;
                _names.Add(name);
                _byName[name] = id;
                if (unresolved) _unresolved.Add(id);
            }
            _byAddress[ca.CodeAddressIndex] = id;
            return id;
        }

        public void Print(string? focus)
        {
            Console.WriteLine($"\nThread/Sample events {Total:N0} ({string.Join(", ", ByType.Select(kv => $"{kv.Key} {kv.Value:N0}"))}) " +
                              $"on {AllThreads.Count} threads; Managed samples with a stack {Stacks.Count:N0} on {CpuThreads.Count} threads; " +
                              $"Managed without a stack {NoStack}; all events in the etlx {OtherEvents:N0}");
            Console.WriteLine($"distinct frames (module!method) {_names.Count:N0}; code addresses {_byAddress.Count:N0}");
            int unresolvedHits = Stacks.Sum(st => st.Count(_unresolved.Contains));
            int frameHits = Stacks.Sum(st => st.Length);
            Console.WriteLine($"unresolved frames: {_unresolved.Count} distinct, {unresolvedHits:N0} of {frameHits:N0} frame occurrences" +
                              (_unresolved.Count == 0 ? "" : ": " + string.Join(", ", _unresolved.Take(8).Select(i => _names[i]))));

            var chosen = focus is null ? Stacks
                : Stacks.Where(st => st.Any(f => _names[f].Contains(focus, StringComparison.Ordinal))).ToList();
            Console.WriteLine($"samples ranked: {chosen.Count:N0}{(focus is null ? " (all Managed samples)" : $" (Managed samples with a frame containing \"{focus}\")")}");
            var incl = new int[_names.Count];
            var self = new int[_names.Count];
            var seen = new HashSet<int>();
            foreach (var st in chosen)
            {
                self[st[0]]++;
                seen.Clear();
                foreach (int f in st)
                    if (seen.Add(f)) incl[f]++;
            }
            Rank("inclusive", incl, chosen.Count);
            Rank("self", self, chosen.Count);

            // The heaviest self frame's commonest full stack, to show what names look like end to end.
            if (chosen.Count > 0)
            {
                int hot = Array.IndexOf(self, self.Max());
                var example = chosen.Where(st => st[0] == hot).GroupBy(st => string.Join(",", st)).OrderByDescending(g => g.Count()).First().First();
                Console.WriteLine($"\ncommonest stack under the heaviest self frame (leaf first, depth {example.Length}):");
                foreach (int f in example)
                    Console.WriteLine($"  {_names[f]}");
            }

            // External samples carry the managed stack at the transition into native code. Under the
            // focus they are time the benchmark thread spent in the runtime (allocator, GC, JIT, P/Invoke)
            // or blocked; the sample type cannot tell those apart.
            var ext = focus is null ? ExternalStacks
                : ExternalStacks.Where(st => st.Any(f => _names[f].Contains(focus, StringComparison.Ordinal))).ToList();
            Console.WriteLine($"\nExternal samples with a stack {ExternalStacks.Count:N0}; under the focus {ext.Count:N0}. Top 6 by self (the last managed frame):");
            foreach (var g in ext.GroupBy(st => st[0]).OrderByDescending(g => g.Count()).Take(6))
                Console.WriteLine($"  {g.Count(),6} {100.0 * g.Count() / Math.Max(1, ext.Count),5:F1}%  {_names[g.Key]}");
        }

        private void Rank(string what, int[] counts, int n)
        {
            Console.WriteLine($"\ntop {Top} by {what} samples:");
            foreach (int i in Enumerable.Range(0, counts.Length).OrderByDescending(i => counts[i]).ThenBy(i => _names[i], StringComparer.Ordinal).Take(Top))
                Console.WriteLine($"  {counts[i],6} {100.0 * counts[i] / Math.Max(1, n),5:F1}%  {_names[i]}");
        }
    }
}
