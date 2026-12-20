using System.Globalization;
using System.Text.Json;

namespace Tempo.Core.Reading;

/// <summary>
/// Reads BenchmarkDotNet's JSON reports (plan 23 §4.2): one file, one benchmark class; or an
/// artifacts folder, whose <c>results/</c> has one report per class, as one run. Statistics are
/// BenchmarkDotNet's own, in nanoseconds per operation. The report has no baseline flag and no
/// ratios (only the CSV does), so Tempo computes ratios itself (<see cref="Comparing.RunComparer"/>).
/// </summary>
public static class BenchmarkDotNetReader
{
    /// <summary>Report files, best first: JsonExporter.Full, its compressed form, Default, Brief.</summary>
    private static readonly string[] Suffixes =
        ["-report-full.json", "-report-full-compressed.json", "-report.json", "-report-brief.json"];

    /// <summary>Whether a file's top-level names are a BenchmarkDotNet report's.</summary>
    internal static bool Looks(HashSet<string> names) =>
        names.Contains("Benchmarks") && (names.Contains("HostEnvironmentInfo") || names.Contains("Title"));

    public static BenchmarkRun ReadFile(string path)
    {
        var report = Parse(File.ReadAllBytes(path), path);
        return Build([report], path, File.GetLastWriteTime(path));
    }

    /// <summary>A report from its bytes; <paramref name="source"/> names it in the run and in errors.</summary>
    public static BenchmarkRun Read(ReadOnlySpan<byte> json, string source, DateTimeOffset? time = null) =>
        Build([Parse(json, source)], source, time);

    /// <summary>Whether <paramref name="folder"/> is an artifacts folder or its <c>results/</c>.</summary>
    public static bool IsArtifactsFolder(string folder) => ReportFiles(folder).Count > 0;

    /// <summary>
    /// Every class's report in an artifacts folder (or its <c>results/</c>) as one run, timed by
    /// the newest <c>BenchmarkRun-yyyyMMdd-HHmmss.log</c> beside them, else by the newest report.
    /// </summary>
    public static BenchmarkRun ReadFolder(string folder)
    {
        var files = ReportFiles(folder);
        if (files.Count == 0)
            throw new RunReadException($"{Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))} has no BenchmarkDotNet reports (results/*-report-full.json).");
        var reports = files.Select(f => Parse(File.ReadAllBytes(f), f)).ToList();
        return Build(reports, folder, FolderTime(folder, files));
    }

    /// <summary>The report to read for each class: the fullest of the ones there are.</summary>
    internal static List<string> ReportFiles(string folder)
    {
        var candidates = new List<string>();
        foreach (var dir in new[] { Path.Combine(folder, "results"), folder })
            if (Directory.Exists(dir))
                candidates.AddRange(Directory.EnumerateFiles(dir, "*-report*.json"));
        var best = new Dictionary<string, (string Path, int Rank)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in candidates)
        {
            string name = Path.GetFileName(path);
            int rank = Array.FindIndex(Suffixes, s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));
            if (rank < 0) continue;
            string stem = name[..^Suffixes[rank].Length];
            if (!best.TryGetValue(stem, out var held) || rank < held.Rank) best[stem] = (path, rank);
        }
        return best.Values.Select(v => v.Path).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The artifacts folder a report's folder is in: itself, or the folder above its <c>results/</c>.</summary>
    private static string ArtifactsRoot(string folder) =>
        string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), "results", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) ?? folder
            : folder;

    private static DateTimeOffset? FolderTime(string folder, List<string> files)
    {
        string root = ArtifactsRoot(folder);
        DateTime? newest = null;
        if (Directory.Exists(root))
            foreach (var log in Directory.EnumerateFiles(root, "BenchmarkRun-*.log"))
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(log)["BenchmarkRun-".Length..], "yyyyMMdd-HHmmss",
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t) && (newest is null || t > newest))
                    newest = t;
        return newest ?? files.Max(File.GetLastWriteTime);
    }

    // ── Parsing ──

    private sealed record Report(BdnReportDto Dto, string Path);

    private static Report Parse(ReadOnlySpan<byte> json, string source)
    {
        json = JsonText.WithoutBom(json);
        BdnReportDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(json, BenchmarkDotNetJson.Default.BdnReportDto);
        }
        catch (JsonException e)
        {
            // Bare NaN or Infinity, as a writer that does not know JSON has no such words writes them.
            if (JsonText.QuoteBareNumberWords(json) is not { } quoted)
                throw new RunReadException($"{Path.GetFileName(source)} is not valid JSON: {e.Message}", e);
            try
            {
                dto = JsonSerializer.Deserialize(quoted, BenchmarkDotNetJson.Default.BdnReportDto);
            }
            catch (JsonException again)
            {
                throw new RunReadException($"{Path.GetFileName(source)} is not valid JSON: {again.Message}", again);
            }
        }
        if (dto?.Benchmarks is null)
            throw new RunReadException($"{Path.GetFileName(source)} is not a BenchmarkDotNet report: it has no benchmarks.");
        return new Report(dto, source);
    }

    // ── Into the model ──

    private static BenchmarkRun Build(IReadOnlyList<Report> reports, string source, DateTimeOffset? time)
    {
        var benchmarks = new List<Benchmark>();
        var tracesByFolder = new Dictionary<string, IReadOnlyList<TraceFile>>(StringComparer.OrdinalIgnoreCase);
        foreach (var report in reports)
        {
            string root = ArtifactsRoot(Path.GetDirectoryName(Path.GetFullPath(report.Path)) ?? "");
            if (!tracesByFolder.TryGetValue(root, out var traces)) tracesByFolder.Add(root, traces = TraceFinder.InFolder(root));
            foreach (var dto in report.Dto.Benchmarks!)
                if (dto is not null)
                {
                    var b = Benchmark(dto);
                    benchmarks.Add(traces.Count == 0 || b.FullName is null ? b : b with { Traces = TraceFinder.For(traces, b.FullName) });
                }
        }
        benchmarks = UniqueKeys(DistinctGroups(benchmarks));

        var hosts = reports.Select(r => r.Dto.HostEnvironmentInfo).OfType<BdnHostDto>().ToList();
        var host = hosts.FirstOrDefault();
        var notes = new List<string>();
        if (hosts.Any(h => h.HasAttachedDebugger == true))
            notes.Add("A debugger was attached while it ran.");
        var machines = hosts.Select(h => $"{h.ProcessorName}, {h.RuntimeVersion}, {h.OsVersion}").Distinct().ToList();
        if (machines.Count > 1)
            notes.Add($"The reports were written on different machines or runtimes: {string.Join("; ", machines)}.");

        var titles = reports.Select(r => r.Dto.Title).Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList();
        return new BenchmarkRun
        {
            Source = source,
            Format = RunFormat.BenchmarkDotNet,
            Title = titles.Count == 1 ? titles[0]! : titles.Count == 0 ? Path.GetFileName(source) : $"{titles.Count} benchmark classes",
            Time = time,
            TimeStatistic = TimeStatistic.Mean,
            Machine = host is null ? MachineInfo.Unknown : new MachineInfo(
                Cpu: host.ProcessorName,
                Cores: host.LogicalCoreCount,
                Os: host.OsVersion,
                Runtime: host.RuntimeVersion,
                Architecture: host.Architecture,
                Configuration: Configuration(host.Configuration),
                Tool: host.BenchmarkDotNetVersion is { } v ? $"BenchmarkDotNet {v}" : "BenchmarkDotNet"),
            Notes = notes,
            Benchmarks = benchmarks,
        };
    }

    /// <summary><c>RELEASE</c> as <c>Release</c>.</summary>
    private static string? Configuration(string? c) =>
        string.IsNullOrEmpty(c) ? null : char.ToUpperInvariant(c[0]) + c[1..].ToLowerInvariant();

    private static Benchmark Benchmark(BdnBenchmarkDto dto)
    {
        string type = dto.Type ?? "";
        string method = dto.Method ?? dto.MethodTitle ?? "";
        string fullName = dto.FullName ?? string.Join('.', new[] { dto.Namespace, type, method }.Where(p => !string.IsNullOrEmpty(p)));
        var parameters = BenchmarkNames.Parameters(fullName, dto.Namespace, type, method, dto.Parameters);
        double? allocated = dto.Memory?.BytesAllocatedPerOperation
            ?? dto.Metrics?.FirstOrDefault(m => m.Descriptor?.Id == "Allocated Memory")?.Value;
        return new Benchmark
        {
            Key = fullName,
            Group = type,
            Name = BenchmarkNames.Title(dto.MethodTitle, method),
            Namespace = dto.Namespace,
            Parameters = parameters,
            Job = BenchmarkNames.Job(dto.DisplayInfo, type, dto.MethodTitle, method, parameters.Count > 0),
            Description = dto.DisplayInfo,
            FullName = fullName,
            Statistics = Statistics(dto),
            AllocatedBytes = JsonText.Finite(allocated),
            Metrics = Metrics(dto),
        };
    }

    private static Statistics? Statistics(BdnBenchmarkDto dto)
    {
        if (dto.Statistics is not { } s) return null;
        double? mean = JsonText.Finite(s.Mean), median = JsonText.Finite(s.Median);
        // A benchmark that threw can still have its statistics, all NaN: it failed all the same.
        if (mean is null && median is null) return null;
        var samples = s.OriginalValues is { Count: > 0 } values
            ? values.Where(double.IsFinite).ToList()
            : WorkloadActual(dto.Measurements);
        Interval? interval = null;
        if (s.ConfidenceInterval is { } ci && JsonText.Finite(ci.Lower) is { } lower && JsonText.Finite(ci.Upper) is { } upper)
            interval = new Interval(lower, upper, JsonText.Finite(ci.Margin) ?? (upper - lower) / 2, Level(ci.Level));
        return new Statistics
        {
            N = s.N ?? samples.Count,
            Mean = mean,
            Median = median,
            Min = JsonText.Finite(s.Min),
            Max = JsonText.Finite(s.Max),
            StandardDeviation = JsonText.Finite(s.StandardDeviation),
            StandardError = JsonText.Finite(s.StandardError),
            ConfidenceInterval = interval,
            Samples = samples,
        };
    }

    /// <summary>The measured iterations, per operation, where a report has no <c>OriginalValues</c>.</summary>
    private static List<double> WorkloadActual(List<BdnMeasurementDto>? measurements)
    {
        var result = new List<double>();
        if (measurements is null) return result;
        foreach (var m in measurements)
            if (Name(m.IterationMode) == "Workload" && Name(m.IterationStage) == "Actual"
                && m.Operations is > 0 and var ops && JsonText.Finite(m.Nanoseconds) is { } ns)
                result.Add(ns / ops);
        return result;
    }

    private static string? Name(JsonElement? e) => e is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;

    /// <summary>BenchmarkDotNet's <c>ConfidenceLevel</c>, as a number (its index) or a name, as a percentage.</summary>
    internal static double Level(JsonElement? level)
    {
        // L50, L70, L75, L80, L85, L90, L92, L95, L96, L97, L98, L99, L999, L9999, L99999, L999999.
        ReadOnlySpan<double> byIndex = [50, 70, 75, 80, 85, 90, 92, 95, 96, 97, 98, 99, 99.9, 99.99, 99.999, 99.9999];
        if (level is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out int i) && i >= 0 && i < byIndex.Length)
            return byIndex[i];
        if (level is { ValueKind: JsonValueKind.String } s && s.GetString() is ['L', .. var digits] && digits.All(char.IsAsciiDigit) && digits.Length >= 2)
            return double.Parse(digits.Length == 2 ? digits : $"{digits[..2]}.{digits[2..]}", CultureInfo.InvariantCulture);
        return 99.9;   // BenchmarkDotNet's default
    }

    private static List<Metric> Metrics(BdnBenchmarkDto dto)
    {
        var result = new List<Metric>();
        foreach (var m in dto.Metrics ?? [])
            if (m.Descriptor?.Id is { } id && JsonText.Finite(m.Value) is { } value)
                result.Add(new Metric(id, m.Descriptor.DisplayName ?? id, value, m.Descriptor.Unit));
        return result;
    }

    /// <summary>Groups by class name, unless two namespaces have a class of the same name.</summary>
    private static List<Benchmark> DistinctGroups(List<Benchmark> benchmarks)
    {
        var clash = benchmarks.GroupBy(b => b.Group).Where(g => g.Select(b => b.Namespace).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet();
        return clash.Count == 0 ? benchmarks
            : benchmarks.Select(b => clash.Contains(b.Group) && !string.IsNullOrEmpty(b.Namespace) ? b with { Group = $"{b.Namespace}.{b.Group}" } : b).ToList();
    }

    /// <summary>
    /// The full name is the key; where one run has a case under several jobs, the job goes in it,
    /// and anything still the same gets a number.
    /// </summary>
    private static List<Benchmark> UniqueKeys(List<Benchmark> benchmarks)
    {
        var counts = benchmarks.GroupBy(b => b.Key).ToDictionary(g => g.Key, g => g.Count());
        var seen = new HashSet<string>();
        var result = new List<Benchmark>(benchmarks.Count);
        foreach (var b in benchmarks)
        {
            string key = counts[b.Key] > 1 && b.Job is { } job ? $"{b.Key} [{job}]" : b.Key;
            string unique = key;
            for (int n = 2; !seen.Add(unique); n++) unique = $"{key} #{n}";
            result.Add(unique == b.Key ? b : b with { Key = unique });
        }
        return result;
    }
}
