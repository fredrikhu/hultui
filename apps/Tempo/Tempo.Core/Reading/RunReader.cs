namespace Tempo.Core.Reading;

/// <summary>A file that was opened and not read, and why.</summary>
public sealed record ReadProblem(string Path, string Message);

/// <summary>What opening files or a folder gave: the runs, oldest first, and the files that were not runs.</summary>
public sealed record ReadResult(IReadOnlyList<BenchmarkRun> Runs, IReadOnlyList<ReadProblem> Problems);

/// <summary>
/// Opens what Tempo is given (plan 23 §1.2): a results file of either format, told apart by its
/// top-level names rather than its file name; a BenchmarkDotNet artifacts folder, as one run; or a
/// folder of captures, as one run per file. A file that is not a run is a problem, not a failure:
/// the rest still open.
/// </summary>
public static class RunReader
{
    /// <summary>Every run in <paramref name="paths"/>, files and folders alike.</summary>
    public static ReadResult Read(IEnumerable<string> paths)
    {
        var runs = new List<BenchmarkRun>();
        var problems = new List<ReadProblem>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path)) ReadFolder(path, runs, problems);
            else Try(path, runs, problems);
        }
        // Stable: runs of the same minute stay in the order they were opened.
        return new ReadResult(runs.OrderBy(r => r.Time ?? DateTimeOffset.MinValue).ToList(), problems);
    }

    public static ReadResult Read(string path) => Read([path]);

    /// <summary>One results file, whichever format it is.</summary>
    public static BenchmarkRun ReadFile(string path)
    {
        if (!File.Exists(path)) throw new RunReadException($"{Path.GetFileName(path)} does not exist.");
        string name = Path.GetFileName(path);
        if (name.EndsWith(".nettrace", StringComparison.OrdinalIgnoreCase))
            throw new RunReadException($"{name} is a trace; Tempo reads traces from plan 23 step 5.");
        byte[] bytes = File.ReadAllBytes(path);
        var names = JsonText.TopLevelNames(bytes, Decided, out string? broken);
        if (BenchmarkDotNetReader.Looks(names))
            return BenchmarkDotNetReader.Read(bytes, path, File.GetLastWriteTime(path));
        if (PerfSuiteReader.Looks(names))
            return PerfSuiteReader.Read(bytes, path, File.GetLastWriteTime(path));
        if (names.Contains("shared") && names.Contains("profiles"))
            throw new RunReadException($"{name} is a Speedscope profile; Tempo reads profiles from plan 23 step 5.");
        if (broken is not null && names.Count > 0)
            throw new RunReadException($"{name} is not valid JSON: {broken}");
        throw new RunReadException(names.Count == 0
            ? $"{name} is not a JSON object: Tempo reads BenchmarkDotNet reports and perf-suite captures."
            : $"{name} is neither a BenchmarkDotNet report nor a perf-suite capture.");
    }

    /// <summary>Whether the names so far say what the file is, so the sniff can stop.</summary>
    private static bool Decided(HashSet<string> names) => BenchmarkDotNetReader.Looks(names) || PerfSuiteReader.Looks(names);

    private static void ReadFolder(string folder, List<BenchmarkRun> runs, List<ReadProblem> problems)
    {
        if (BenchmarkDotNetReader.IsArtifactsFolder(folder))
        {
            try { runs.Add(BenchmarkDotNetReader.ReadFolder(folder)); }
            catch (RunReadException e) { problems.Add(new ReadProblem(folder, e.Message)); }
            return;
        }
        // The files are independent, so they are read in parallel: the perf suite's captures
        // folder (1,200 files, 110 MB) took 870 ms on one thread. Results keep the folder's order.
        var files = Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var read = new (BenchmarkRun? Run, ReadProblem? Problem)[files.Length];
        Parallel.For(0, files.Length, i => read[i] = Try(files[i]));
        foreach (var (run, problem) in read)
        {
            if (run is not null) runs.Add(run);
            if (problem is not null) problems.Add(problem);
        }
    }

    private static void Try(string path, List<BenchmarkRun> runs, List<ReadProblem> problems)
    {
        var (run, problem) = Try(path);
        if (run is not null) runs.Add(run);
        if (problem is not null) problems.Add(problem);
    }

    private static (BenchmarkRun? Run, ReadProblem? Problem) Try(string path)
    {
        try { return (ReadFile(path), null); }
        catch (RunReadException e) { return (null, new ReadProblem(path, e.Message)); }
        catch (IOException e) { return (null, new ReadProblem(path, $"{Path.GetFileName(path)} could not be read: {e.Message}")); }
        catch (UnauthorizedAccessException e) { return (null, new ReadProblem(path, $"{Path.GetFileName(path)} could not be read: {e.Message}")); }
    }
}
