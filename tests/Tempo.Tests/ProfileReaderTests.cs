using System.Text;
using Tempo.Core;
using Tempo.Core.Profiles;
using Tempo.Core.Reading;
using Tempo.NetTrace;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// Profiles (plan 23 §4.2): BenchmarkDotNet's Speedscope files from the TraceRead spike, a small
/// trace and the Speedscope file dotnet-trace made from it (Data/Profiles/README.md), and
/// hand-made files for what those do not have.
/// </summary>
public sealed class ProfileReaderTests : IDisposable
{
    private readonly Scratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    internal static string Data(params string[] parts) => Path.Combine([AppContext.BaseDirectory, "Data", .. parts]);

    internal const string HotFile = "TraceRead.Bench.HotBench.Hot-20261218-225220.speedscope.json";
    internal const string ArrayFile = "TraceRead.Bench.AllocBench.Array-20261218-225205.speedscope.json";

    private static Profile Hot() => SpeedscopeReader.ReadFile(Data("Profiles", HotFile));

    // ── BenchmarkDotNet's Speedscope files ──

    [Fact]
    public void BenchmarkDotNetsFile_GivesTheSpikesHotPaths_OnTheBenchmarkThread()
    {
        var profile = Hot();
        Assert.Equal(ProfileFormat.Speedscope, profile.Format);
        Assert.Equal(ProfileUnit.Milliseconds, profile.Unit);
        Assert.Equal("Microsoft.Diagnostics.Tracing.TraceEvent@3.2.5.0", profile.Exporter);
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 12, 18, 22, 52, 20, DateTimeKind.Local)), profile.Time);
        Assert.Equal(9, profile.Threads.Count);

        var main = profile.Main!;
        Assert.Equal("Thread (44964)", main.Name);
        Assert.Equal(44964, main.Id);
        Assert.True(main.HasWorkload);
        Assert.Same(main, profile.Threads[0]);
        // The idle threads: all of their time outside managed code.
        Assert.All(profile.Threads.Skip(1), t => Assert.True(t.Managed < 10, $"{t.Name}: {t.Managed} ms managed"));
        Assert.True(profile.Threads.Skip(1).First().Native > 100);

        // The spike's numbers, self CPU time to the tenth of a millisecond (spikes/TraceRead §3).
        var top = CallTree.Functions(main.Root).Where(f => f.Kind == FrameKind.Code).Take(3).ToList();
        Assert.Equal(["Hasher<Int32>.Mix", "Hasher<__Canon>.Mix", "HotPath.<Local>g__Spin|3_0"], top.Select(f => f.Frame.ShortName));
        Assert.Equal([3225.4, 644.8, 289.4], top.Select(f => Math.Round(f.Self, 1)));
        Assert.Equal("bench", top[0].Frame.Module);
        Assert.Equal("!!0,int32", top[0].Frame.Signature);
    }

    [Fact]
    public void TheGroupingFramesGo_TheStagesStay_AndTheWorkloadIsTheMeasuredStage()
    {
        var profile = Hot();
        var main = profile.Main!;
        var all = main.Root.Descendants().ToList();
        Assert.DoesNotContain(all, n => n.Name is "CPU_TIME" or "UNMANAGED_CODE_TIME" or "Threads" or "(Activities)" or "(Non-Activities)"
            || n.Name.StartsWith("Process64 ", StringComparison.Ordinal) || (n.Depth > 0 && n.Name.StartsWith("Thread (", StringComparison.Ordinal)));

        var benchmark = Assert.Single(main.Root.Children, c => c.Kind == FrameKind.Activity);
        Assert.Equal("Benchmark", benchmark.Name);
        // Two jitting activities (ids /6/ and /7/) are one stage.
        Assert.Equal(["WorkloadActual", "WorkloadJitting", "WorkloadPilot", "WorkloadWarmup"],
            benchmark.Children.Where(c => c.Kind == FrameKind.Activity).Select(c => c.Name).Order());

        var workload = profile.Workload();
        Assert.Equal(1581.0, Math.Round(workload.Total, 1));
        Assert.Equal(benchmark.Children.Single(c => c.Name == ProfileBuilder.WorkloadActivity).Total, workload.Total, 9);
        Assert.Equal("Hasher<Int32>.Mix", workload.HeaviestPath()[^1].Frame.ShortName);
        Assert.Contains(workload.HeaviestPath(), n => n.Frame.ShortName == "HotBench.Hot");

        // Totals add up: every node is its self plus its children.
        Assert.All(all, n => Assert.Equal(n.Total, n.Self + n.Children.Sum(c => c.Total), 6));
        Assert.Equal(main.Total, main.Root.Total);
    }

    [Fact]
    public void AnAllocatingBenchmark_KeepsItsTimeOutsideManagedCode()
    {
        var profile = SpeedscopeReader.ReadFile(Data("Profiles", ArrayFile));
        var array = profile.Workload().Descendants().Single(n => n.Frame.ShortName == "AllocBench.Array");
        var native = Assert.Single(array.Children, c => c.Kind == FrameKind.Native);
        Assert.Equal(ProfileBuilder.NativeFrame, native.Name);
        Assert.True(native.Total > 0.9 * array.Total, $"native {native.Total} of {array.Total}");
        Assert.True(profile.Main!.Native > profile.Main.Managed);
    }

    // ── A trace and its Speedscope file ──

    [Fact]
    public void ATrace_AndTheSpeedscopeFileMadeFromIt_GiveTheSameTree()
    {
        var trace = NetTraceReader.ReadFile(Data("Profiles", "fixture.nettrace"), cacheFolder: null);
        var speedscope = SpeedscopeReader.ReadFile(Data("Profiles", "fixture.speedscope.json"));
        Assert.Equal(ProfileFormat.NetTrace, trace.Format);
        Assert.StartsWith("TraceEvent 4.0.2", trace.Exporter);

        // Speedscope keeps times to four decimals, and dotnet-trace 9's converter names CoreLib
        // "System.Private.CoreLib.il": with modules read alike, the same frames, within a hundredth.
        Assert.Equal(speedscope.Threads.Select(t => t.Name), trace.Threads.Select(t => t.Name));
        foreach (var (s, t) in speedscope.Threads.Zip(trace.Threads))
        {
            Assert.Equal(s.Total, t.Total, 0.01);
            Assert.Equal(s.Managed, t.Managed, 0.01);
            var expected = Paths(s.Root);
            var actual = Paths(t.Root);
            Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
            foreach (var (path, (total, self)) in expected)
            {
                Assert.Equal(total, actual[path].Total, 0.01);
                Assert.Equal(self, actual[path].Self, 0.01);
            }
        }

        // The program: about 500 ms on the main thread, most of it in Work.Hot, a fifth of that in
        // Work.Inner; about 150 ms in Work.Background on the second thread.
        Assert.Equal(["Thread (14576)", "Thread (46480)"], trace.Threads.Select(t => t.Name));
        var functions = CallTree.Functions(trace.Main!.Root);
        Assert.Equal("Work.Hot", functions[0].Frame.ShortName);
        Assert.Equal("TraceFixture", functions[0].Frame.Module);
        Assert.Equal([272.3, 410.8], [Math.Round(functions[0].Self, 1), Math.Round(functions[0].Total, 1)]);
        Assert.Equal(138.5, Math.Round(functions.Single(f => f.Frame.ShortName == "Work.Inner").Self, 1));
        Assert.Equal(["Environment.CallEntryPoint", "Program.Main", "Work.Hot", "Work.Inner"],
            trace.Main.Root.HeaviestPath().Select(n => n.Frame.ShortName));
        Assert.Contains(trace.Threads[1].Root.Descendants(), n => n.Frame.ShortName == "Work.Background");
        Assert.False(trace.HasWorkload);
        Assert.Same(trace.Main.Root, trace.Workload());
    }

    /// <summary>Each frame's path from the thread, with its weights; frames on the same path summed.</summary>
    private static Dictionary<string, (double Total, double Self)> Paths(CallNode root)
    {
        var paths = new Dictionary<string, (double Total, double Self)>();
        foreach (var n in root.Descendants())
        {
            string key = string.Join(" > ", n.Path().Skip(1).Select(p => $"{p.Frame.Module}!{p.Frame.ShortName}({p.Frame.Signature})"));
            var held = paths.GetValueOrDefault(key);
            paths[key] = (held.Total + n.Total, held.Self + n.Self);
        }
        return paths;
    }

    [Fact]
    public void ATracesEtlx_IsKeptInTheCache_AndUsedAgain()
    {
        string cache = _scratch.Folder();
        string trace = Path.Combine(_scratch.Folder(), "fixture.nettrace");
        File.Copy(Data("Profiles", "fixture.nettrace"), trace);

        var first = NetTraceReader.ReadFile(trace, cache);
        string etlx = Assert.Single(Directory.GetFiles(cache));
        Assert.EndsWith(".etlx", etlx);
        Assert.StartsWith("fixture-", Path.GetFileName(etlx));
        File.SetLastWriteTimeUtc(etlx, DateTime.UtcNow.AddDays(-1));

        var second = NetTraceReader.ReadFile(trace, cache);
        Assert.Equal(etlx, Assert.Single(Directory.GetFiles(cache)));
        Assert.True(File.GetLastWriteTimeUtc(etlx) > DateTime.UtcNow.AddMinutes(-5), "opening it again marks it used");
        Assert.Equal(first.Main!.Total, second.Main!.Total);

        // A changed trace is another key; the old etlx stays until it ages out.
        File.SetLastWriteTimeUtc(trace, DateTime.UtcNow.AddHours(-3));
        NetTraceReader.ReadFile(trace, cache);
        Assert.Equal(2, Directory.GetFiles(cache, "*.etlx").Length);
        File.SetLastWriteTimeUtc(etlx, DateTime.UtcNow.AddDays(-30));
        NetTraceReader.Prune(cache);
        Assert.DoesNotContain(etlx, Directory.GetFiles(cache));
        Assert.Single(Directory.GetFiles(cache, "*.etlx"));
    }

    [Fact]
    public void ABrokenCachedEtlx_IsMadeAgain()
    {
        string cache = _scratch.Folder();
        var before = NetTraceReader.ReadFile(Data("Profiles", "fixture.nettrace"), cache);
        string etlx = Assert.Single(Directory.GetFiles(cache));
        File.WriteAllText(etlx, "not an etlx");
        var after = NetTraceReader.ReadFile(Data("Profiles", "fixture.nettrace"), cache);
        Assert.Equal(before.Main!.Total, after.Main!.Total);
        Assert.True(new FileInfo(etlx).Length > 1000);
    }

    [Fact]
    public void AFileThatIsNotATrace_SaysSo()
    {
        string path = Path.Combine(_scratch.Folder(), "broken.nettrace");
        File.WriteAllText(path, "Nettrace, but not really");
        var e = Assert.Throws<RunReadException>(() => NetTraceReader.ReadFile(path, null));
        Assert.StartsWith("broken.nettrace could not be read as a trace: ", e.Message);
        Assert.Equal("gone.nettrace does not exist.",
            Assert.Throws<RunReadException>(() => NetTraceReader.ReadFile(Path.Combine(_scratch.Folder(), "gone.nettrace"), null)).Message);
    }

    // ── Speedscope files of other kinds ──

    private static Profile Speedscope(string json) => SpeedscopeReader.Read(Encoding.UTF8.GetBytes(json), "made.speedscope.json");

    [Fact]
    public void ASampledProfile_WithoutDotNetsFrames_KeepsItsStacks_InItsUnit()
    {
        var profile = Speedscope("""
            { "$schema": "https://www.speedscope.app/file-format-schema.json", "name": "py-spy",
              "shared": { "frames": [ { "name": "main" }, { "name": "parse", "file": "p.py", "line": 3 }, { "name": "lex" } ] },
              "profiles": [ { "type": "sampled", "name": "MainThread", "unit": "microseconds", "startValue": 0, "endValue": 4000,
                              "samples": [ [0, 1], [0, 1, 2], [0] ], "weights": [1000, 2000, 500] } ] }
            """);
        Assert.Equal("py-spy", profile.Title);
        var thread = Assert.Single(profile.Threads);
        Assert.Equal("MainThread", thread.Name);
        Assert.Null(thread.Id);
        var main = Assert.Single(thread.Root.Children);
        Assert.Equal(("main", 3.5, 0.5), (main.Name, main.Total, main.Self));
        var parse = Assert.Single(main.Children);
        Assert.Equal(("parse", 3.0, 1.0), (parse.Name, parse.Total, parse.Self));
        Assert.Equal(("lex", 2.0, 2.0), (parse.Children[0].Name, parse.Children[0].Total, parse.Children[0].Self));
        Assert.Equal(new FrameName(null, null, null, "lex", null), parse.Children[0].Frame);
        Assert.Equal(3.5, thread.Managed);
    }

    [Fact]
    public void ABytesProfile_IsBytes_AndSamplesWithoutWeights_CountOne()
    {
        var bytes = Speedscope("""
            { "shared": { "frames": [ { "name": "a" } ] },
              "profiles": [ { "type": "sampled", "name": "heap", "unit": "bytes", "startValue": 0, "endValue": 1, "samples": [[0]], "weights": [4096] } ] }
            """);
        Assert.Equal(ProfileUnit.Bytes, bytes.Unit);
        Assert.Equal(4096, bytes.Main!.Total);

        var count = Speedscope("""
            { "shared": { "frames": [ { "name": "a" }, { "name": "b" } ] },
              "profiles": [ { "type": "sampled", "name": "t", "unit": "none", "startValue": 0, "endValue": 1, "samples": [[0], [0, 1], [0, 1]] } ] }
            """);
        Assert.Equal(ProfileUnit.Count, count.Unit);
        Assert.Equal((3.0, 1.0), (count.Main!.Root.Children[0].Total, count.Main.Root.Children[0].Self));
    }

    [Fact]
    public void AnEventedProfile_ClosedOutOfOrder_ClosesBackToTheFrame()
    {
        // b and c are open; b closes first, which closes c with it.
        var profile = Speedscope("""
            { "shared": { "frames": [ { "name": "a" }, { "name": "b" }, { "name": "c" } ] },
              "profiles": [ { "type": "evented", "name": "t", "unit": "seconds", "startValue": 0, "endValue": 10, "events": [
                { "type": "O", "frame": 0, "at": 0 }, { "type": "O", "frame": 1, "at": 1 }, { "type": "O", "frame": 2, "at": 2 },
                { "type": "C", "frame": 1, "at": 3 }, { "type": "C", "frame": 0, "at": 5 } ] } ] }
            """);
        var a = profile.Main!.Root.Children.Single();
        Assert.Equal((5000.0, 3000.0), (a.Total, a.Self));
        var b = a.Children.Single();
        Assert.Equal((2000.0, 1000.0), (b.Total, b.Self));
        Assert.Equal(1000.0, b.Children.Single().Self);
    }

    [Theory]
    [InlineData("""{ "shared": { "frames": [] }, "profiles": [ { "type": "flame", "name": "t" } ] }""", "made.speedscope.json has a profile of type \"flame\"; Speedscope's are evented and sampled.")]
    [InlineData("""{ "shared": { "frames": [] }, "profiles": [ { "type": "sampled", "name": "t", "samples": [[3]] } ] }""", "made.speedscope.json has a sample with frame 3, past its 0 frames.")]
    [InlineData("""{ "shared": { "frames": [ {"name":"a"} ] }, "profiles": [ { "type": "sampled", "unit": "bytes", "samples": [[0]] }, { "type": "sampled", "unit": "seconds", "samples": [[0]] } ] }""", "made.speedscope.json has profiles of more than one kind (bytes and seconds); Tempo reads one kind at a time.")]
    [InlineData("""{ "shared": { }, "profiles": [ ] }""", "made.speedscope.json is not a Speedscope file: it has no frames or no profiles.")]
    public void ASpeedscopeFileTempoCannotRead_SaysWhy(string json, string message) =>
        Assert.Equal(message, Assert.Throws<RunReadException>(() => Speedscope(json)).Message);

    // ── Views ──

    private static CallNode Tree(params (string Stack, double Weight)[] stacks)
    {
        var builder = new ProfileBuilder();
        foreach (var (stack, weight) in stacks)
            builder.Add("t", stack.Split(' ').Select(builder.Intern).ToArray(), weight);
        return builder.Build().Single().Root;
    }

    [Fact]
    public void Functions_CountARecursiveCallOnce_InItsTotal()
    {
        var root = Tree(("a b a b", 1), ("a", 1), ("c b", 2));
        var functions = CallTree.Functions(root).ToDictionary(f => f.Name);
        Assert.Equal((1.0, 2.0, 2), (functions["a"].Self, functions["a"].Total, functions["a"].Calls));
        Assert.Equal((3.0, 3.0, 3), (functions["b"].Self, functions["b"].Total, functions["b"].Calls));
        Assert.Equal((0.0, 2.0), (functions["c"].Self, functions["c"].Total));
        Assert.Equal(["b", "a", "c"], CallTree.Functions(root).Select(f => f.Name));
    }

    [Fact]
    public void Callees_MergeEveryCallOfAFunction()
    {
        var root = Tree(("a b d", 1), ("c b d", 2), ("c b e", 3), ("c", 4));
        var callees = CallTree.Callees(root, "b");
        Assert.Equal(("b", 6.0), (callees.Name, callees.Total));
        Assert.Equal([("d", 3.0), ("e", 3.0)], callees.Children.Select(c => (c.Name, c.Total)));

        var merged = CallTree.Merge([root, Tree(("a", 10))], "both");
        Assert.Equal(20.0, merged.Total);
        Assert.Equal(11.0, merged.Children.Single(c => c.Name == "a").Total);
    }

    [Theory]
    [InlineData("bench!TraceRead.Bench.Hasher`1[System.Int32].Mix(!!0,int32)", "bench", "TraceRead.Bench", "Hasher`1[System.Int32]", "Mix", "!!0,int32", "Hasher<Int32>.Mix")]
    [InlineData("System.Private.CoreLib.il!System.String..ctor(char*)", "System.Private.CoreLib", "System", "String", ".ctor", "char*", "String..ctor")]
    [InlineData("bench!TraceRead.Bench.HotPath.<Local>g__Spin|3_0(int32)", "bench", "TraceRead.Bench", "HotPath", "<Local>g__Spin|3_0", "int32", "HotPath.<Local>g__Spin|3_0")]
    [InlineData("System.Private.CoreLib!System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1+AsyncStateMachineBox`1[BenchmarkDotNet.Engines.RunResults,BenchmarkDotNet.Engines.Engine+<RunCore>d__21].MoveNext(class System.Threading.Thread)",
        "System.Private.CoreLib", "System.Runtime.CompilerServices", "AsyncTaskMethodBuilder`1+AsyncStateMachineBox`1[BenchmarkDotNet.Engines.RunResults,BenchmarkDotNet.Engines.Engine+<RunCore>d__21]", "MoveNext",
        "class System.Threading.Thread", "AsyncTaskMethodBuilder+AsyncStateMachineBox<RunResults, Engine+<RunCore>d__21>.MoveNext")]
    [InlineData("Bench-gen!Program.Main(class System.String[])", "Bench-gen", null, "Program", "Main", "class System.String[]", "Program.Main")]
    [InlineData("?!?", null, null, null, "?!?", null, "?!?")]
    [InlineData("Native code", null, null, null, "Native code", null, "Native code")]
    [InlineData("parse (p.py:3)", null, null, null, "parse (p.py:3)", null, "parse (p.py:3)")]
    public void FrameNames_ReadInParts(string name, string? module, string? ns, string? type, string method, string? signature, string shortName)
    {
        var frame = FrameName.Parse(name);
        Assert.Equal(new FrameName(module, ns, type, method, signature), frame);
        Assert.Equal(shortName, frame.ShortName);
    }
}
