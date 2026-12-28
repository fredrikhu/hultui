using Tempo.Core.Profiles;
using Tempo.Core.Reading;
using Tempo.NetTrace;

// Reads the fixture trace twice: once into a temp etlx, once into a cache folder and back out of it
// (the second open reads the cached etlx alone, which is where FastSerialization makes objects by
// type name), and checks both against the Speedscope file dotnet-trace made from the same trace.
// Exit code 0 when all agree; 1 with what differed. Expected numbers: Data/Profiles/README.md.

string folder = AppContext.BaseDirectory;
string trace = Path.Combine(folder, "fixture.nettrace");
string cache = Path.Combine(Path.GetTempPath(), "Tempo.NetTrace.Smoke-" + Environment.ProcessId);
var failures = new List<string>();

void Check(bool ok, string what)
{
    if (!ok) failures.Add(what);
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
}

try
{
    var speedscope = SpeedscopeReader.ReadFile(Path.Combine(folder, "fixture.speedscope.json"));
    var temp = NetTraceReader.ReadFile(trace, cacheFolder: null);
    var first = NetTraceReader.ReadFile(trace, cache);
    var cached = NetTraceReader.ReadFile(trace, cache);
    Check(Directory.GetFiles(cache, "*.etlx").Length == 1, "the cache holds one etlx");

    foreach (var (name, profile) in new[] { ("temp etlx", temp), ("new cached etlx", first), ("cached etlx read again", cached) })
    {
        Check(profile.Format == ProfileFormat.NetTrace && profile.Exporter?.StartsWith("TraceEvent ", StringComparison.Ordinal) == true,
            $"{name}: read by TraceEvent ({profile.Exporter})");
        Check(profile.Threads.Select(t => t.Name).SequenceEqual(speedscope.Threads.Select(t => t.Name)),
            $"{name}: threads {string.Join(", ", profile.Threads.Select(t => t.Name))}");
        Check(profile.Threads.Zip(speedscope.Threads).All(p => Math.Abs(p.First.Total - p.Second.Total) < 0.01),
            $"{name}: thread totals {string.Join(", ", profile.Threads.Select(t => t.Total.ToString("0.0")))} ms");
        var top = CallTree.Functions(profile.Main!.Root)[0];
        Check(top.Frame.ShortName == "Work.Hot" && Math.Abs(top.Self - 272.3) < 0.1,
            $"{name}: heaviest function {top.Frame.ShortName}, {top.Self:0.0} ms self");
        Check(string.Join(" > ", profile.Main.Root.HeaviestPath().Select(n => n.Frame.ShortName)) == "Environment.CallEntryPoint > Program.Main > Work.Hot > Work.Inner",
            $"{name}: hot path {string.Join(" > ", profile.Main.Root.HeaviestPath().Select(n => n.Frame.ShortName))}");
    }
}
catch (Exception e)
{
    failures.Add(e.ToString());
    Console.WriteLine($"FAIL {e}");
}
finally
{
    try { Directory.Delete(cache, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
}

Console.WriteLine(failures.Count == 0 ? "Tempo.NetTrace reads a trace under NativeAOT." : $"{failures.Count} check(s) failed.");
return failures.Count == 0 ? 0 : 1;
