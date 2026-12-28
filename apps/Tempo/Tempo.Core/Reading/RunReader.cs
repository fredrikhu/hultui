using Tempo.Core.Profiles;

namespace Tempo.Core.Reading;

/// <summary>A file that was opened and not read, and why.</summary>
public sealed record ReadProblem(string Path, string Message);

/// <summary>What opening files or a folder gave: the runs, oldest first; the profiles and
/// frame-times files opened by themselves, in the order they were given; and the files that were
/// none of these.</summary>
public sealed record ReadResult(IReadOnlyList<BenchmarkRun> Runs, IReadOnlyList<ReadProblem> Problems)
{
    public IReadOnlyList<Profile> Profiles { get; init; } = [];
    public IReadOnlyList<FrameTimeLog> FrameTimes { get; init; } = [];
}

/// <summary>How to read what Tempo.Core cannot read by itself.</summary>
public sealed record ReadOptions
{
    /// <summary>
    /// Reads a <c>.nettrace</c> into a profile: Tempo.NetTrace's <c>NetTraceReader.ReadFile</c>,
    /// which brings TraceEvent (about 10 MB) and so lives in its own project. Without one, a
    /// trace is a problem that says so.
    /// </summary>
    public Func<string, Profile>? NetTrace { get; init; }

    public static readonly ReadOptions Default = new();
}

/// <summary>
/// Opens what Tempo is given (plan 23 §1.2): a results file of either format, a Speedscope
/// profile or a frame-times CSV, told apart by what is in it rather than its file name; a
/// <c>.nettrace</c> through <see cref="ReadOptions.NetTrace"/>; a BenchmarkDotNet artifacts folder,
/// as one run, its profiles linked to its benchmarks; or a folder of files, as one run, profile
/// or frame-times file per file. A file that is none of these is a problem, not a failure: the
/// rest still open.
/// </summary>
public static class RunReader
{
    /// <summary>Everything in <paramref name="paths"/>, files and folders alike.</summary>
    public static ReadResult Read(IEnumerable<string> paths, ReadOptions? options = null)
    {
        options ??= ReadOptions.Default;
        var read = new Collected();
        foreach (var path in paths)
        {
            if (Directory.Exists(path)) ReadFolder(path, read, options);
            else read.Take(Try(path, options));
        }
        // Stable: runs of the same minute stay in the order they were opened.
        return new ReadResult(read.Runs.OrderBy(r => r.Time ?? DateTimeOffset.MinValue).ToList(), read.Problems)
        {
            Profiles = read.Profiles,
            FrameTimes = read.FrameTimes,
        };
    }

    public static ReadResult Read(string path, ReadOptions? options = null) => Read([path], options);

    /// <summary>One results file, whichever format it is; a profile or frame-times file is refused
    /// (<see cref="Read(IEnumerable{string}, ReadOptions?)"/> opens those).</summary>
    public static BenchmarkRun ReadFile(string path) => ReadAny(path, ReadOptions.Default) switch
    {
        { Run: { } run } => run,
        { Profile: not null } => throw new RunReadException($"{Path.GetFileName(path)} is a profile, not benchmark results."),
        _ => throw new RunReadException($"{Path.GetFileName(path)} is a frame-times file, not benchmark results."),
    };

    /// <summary>What one file is, read: exactly one of the three.</summary>
    internal readonly record struct Opened(BenchmarkRun? Run, Profile? Profile, FrameTimeLog? FrameTimes);

    internal static Opened ReadAny(string path, ReadOptions options)
    {
        if (!File.Exists(path)) throw new RunReadException($"{Path.GetFileName(path)} does not exist.");
        string name = Path.GetFileName(path);
        if (name.EndsWith(".nettrace", StringComparison.OrdinalIgnoreCase))
        {
            if (options.NetTrace is not { } readTrace)
                throw new RunReadException($"{name} is a trace, and this Tempo has no trace reader.");
            return new Opened(null, readTrace(path), null);
        }
        byte[] bytes = File.ReadAllBytes(path);
        if (FrameTimesReader.Looks(bytes))
            return new Opened(null, null, FrameTimesReader.Read(bytes, path, File.GetLastWriteTime(path)));
        var names = JsonText.TopLevelNames(bytes, Decided, out string? broken);
        if (BenchmarkDotNetReader.Looks(names))
            return new Opened(BenchmarkDotNetReader.Read(bytes, path, File.GetLastWriteTime(path)), null, null);
        if (PerfSuiteReader.Looks(names))
            return new Opened(PerfSuiteReader.Read(bytes, path, File.GetLastWriteTime(path)), null, null);
        if (SpeedscopeReader.Looks(names))
            return new Opened(null, SpeedscopeReader.Read(bytes, path, SpeedscopeReader.FileTime(path)), null);
        if (broken is not null && names.Count > 0)
            throw new RunReadException($"{name} is not valid JSON: {broken}");
        throw new RunReadException(names.Count == 0
            ? $"{name} is neither a JSON object nor a frame-times file: Tempo reads BenchmarkDotNet reports, perf-suite captures, Speedscope profiles, traces and frame times."
            : $"{name} is neither a BenchmarkDotNet report, a perf-suite capture nor a Speedscope profile.");
    }

    /// <summary>Whether the names so far say what the file is, so the sniff can stop.</summary>
    private static bool Decided(HashSet<string> names) =>
        BenchmarkDotNetReader.Looks(names) || PerfSuiteReader.Looks(names) || SpeedscopeReader.Looks(names);

    private sealed class Collected
    {
        public readonly List<BenchmarkRun> Runs = [];
        public readonly List<Profile> Profiles = [];
        public readonly List<FrameTimeLog> FrameTimes = [];
        public readonly List<ReadProblem> Problems = [];

        public void Take((Opened? Opened, ReadProblem? Problem) read)
        {
            if (read.Opened is { } o)
            {
                if (o.Run is not null) Runs.Add(o.Run);
                if (o.Profile is not null) Profiles.Add(o.Profile);
                if (o.FrameTimes is not null) FrameTimes.Add(o.FrameTimes);
            }
            if (read.Problem is not null) Problems.Add(read.Problem);
        }
    }

    private static void ReadFolder(string folder, Collected read, ReadOptions options)
    {
        if (BenchmarkDotNetReader.IsArtifactsFolder(folder))
        {
            try { read.Runs.Add(BenchmarkDotNetReader.ReadFolder(folder)); }
            catch (RunReadException e) { read.Problems.Add(new ReadProblem(folder, e.Message)); }
            return;
        }
        // The files are independent, so they are read in parallel: the perf suite's captures
        // folder (1,200 files, 110 MB) took 870 ms on one thread. Results keep the folder's order.
        // Traces are left to be opened one by one (2 to 31 MB each, and a reader of their own);
        // a CSV is read only when it begins as a frame-times file does.
        var files = Directory.EnumerateFiles(folder, "*.json")
            .Concat(Directory.EnumerateFiles(folder, "*.csv").Where(IsFrameTimes))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var results = new (Opened? Opened, ReadProblem? Problem)[files.Length];
        Parallel.For(0, files.Length, i => results[i] = Try(files[i], options));
        foreach (var r in results) read.Take(r);
    }

    private static bool IsFrameTimes(string csv)
    {
        try
        {
            using var stream = File.OpenRead(csv);
            Span<byte> start = stackalloc byte[32];
            int n = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            return FrameTimesReader.Looks(start[..n]);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static (Opened? Opened, ReadProblem? Problem) Try(string path, ReadOptions options)
    {
        try { return (ReadAny(path, options), null); }
        catch (RunReadException e) { return (null, new ReadProblem(path, e.Message)); }
        catch (IOException e) { return (null, new ReadProblem(path, $"{Path.GetFileName(path)} could not be read: {e.Message}")); }
        catch (UnauthorizedAccessException e) { return (null, new ReadProblem(path, $"{Path.GetFileName(path)} could not be read: {e.Message}")); }
    }
}
