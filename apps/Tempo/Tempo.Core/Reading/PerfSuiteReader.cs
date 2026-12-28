using System.Globalization;
using System.Text.Json;

namespace Tempo.Core.Reading;

/// <summary>
/// Reads a HultUI perf-suite capture (plan 23 §4.2): one run of scenarios, each with its fastest
/// and median step, the step's parts (build, style, layout, render, other) and its allocations.
/// The headline time is the median (<see cref="TimeStatistic.Median"/>); there is no mean and no
/// interval, so comparing follows the suite's own <c>--compare</c>: the minimum and the median.
/// </summary>
public static class PerfSuiteReader
{
    private const double NsPerMs = 1_000_000;

    /// <summary>Whether a file's top-level names are a capture's: names only the suite writes, or
    /// results beside a machine or a kind (a probe capture, which the read then refuses).</summary>
    internal static bool Looks(HashSet<string> names) =>
        names.Contains("rounds") || names.Contains("perRound")
        || (names.Contains("results") && (names.Contains("machine") || names.Contains("kind")));

    public static BenchmarkRun ReadFile(string path) => Read(File.ReadAllBytes(path), path, File.GetLastWriteTime(path));

    /// <summary>A capture from its bytes; <paramref name="fileTime"/> stands in when it has no date.</summary>
    public static BenchmarkRun Read(ReadOnlySpan<byte> json, string source, DateTimeOffset? fileTime = null)
    {
        string file = Path.GetFileName(source);
        json = JsonText.WithoutBom(json);
        SuiteCaptureDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(json, PerfSuiteJson.Default.SuiteCaptureDto);
        }
        catch (JsonException e)
        {
            throw new RunReadException(Refusal(json, file) ?? $"{file} is not valid JSON: {e.Message}", e);
        }
        if (dto?.Results is not { } rows)
            throw new RunReadException($"{file} is not a perf-suite capture: it has no results.");

        var benchmarks = new List<Benchmark>();
        var seen = new HashSet<string>();
        foreach (var row in rows)
        {
            if (row?.Name is not { Length: > 0 } name) continue;
            string key = name;
            for (int n = 2; !seen.Add(key); n++) key = $"{name} #{n}";
            benchmarks.Add(Benchmark(row, key));
        }

        var notes = new List<string>();
        if (dto.Rounds is { } rounds && dto.PerRound is { } perRound)
            notes.Add($"{rounds} rounds of {perRound} steps");
        if (!string.IsNullOrEmpty(dto.Pinning)) notes.Add(dto.Pinning);

        return new BenchmarkRun
        {
            Source = source,
            Format = RunFormat.PerfSuite,
            Title = string.IsNullOrEmpty(dto.Label) ? Path.GetFileNameWithoutExtension(source) : dto.Label,
            Commit = string.IsNullOrEmpty(dto.Commit) ? null : dto.Commit,
            Time = Date(dto.Date) ?? fileTime,
            TimeStatistic = TimeStatistic.Median,
            Machine = new MachineInfo(
                Name: Empty(dto.Machine),
                Cpu: Empty(dto.Cpu),
                Cores: dto.Cores,
                Os: Empty(dto.Os),
                Runtime: Empty(dto.Runtime),
                Configuration: Empty(dto.Configuration),
                Tool: "HultUI perf suite"),
            Notes = notes,
            Benchmarks = benchmarks,
        };
    }

    /// <summary>Why well-formed JSON that failed the read is not suite results: a probe capture's
    /// results are an object of named measurements. Null when it is not well-formed after all.</summary>
    private static string? Refusal(ReadOnlySpan<byte> json, string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("results", out var results) || results.ValueKind == JsonValueKind.Array)
                return null;
            return root.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() is { Length: > 0 } k
                ? $"{file} is not perf-suite results: its results are named measurements, not scenarios. It says it is: {k}"
                : $"{file} is not a perf-suite capture: its results are not a list of scenarios.";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Empty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>The suite writes <c>yyyy-MM-dd HH:mm zzz</c>: <c>2026-12-18 05:01 +01:00</c>.</summary>
    internal static DateTimeOffset? Date(string? date) =>
        DateTimeOffset.TryParseExact(date, "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t
        : DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out t) ? t
        : null;

    private static Benchmark Benchmark(SuiteRowDto row, string key)
    {
        string name = row.Name!;
        int slash = name.IndexOf('/');
        double? min = Ns(row.MinMs), median = Ns(row.MedianMs);
        var phases = new List<Phase>(5);
        foreach (var (phase, ms) in new[] { ("Build", row.BuildMs), ("Style", row.StyleMs), ("Layout", row.LayoutMs), ("Render", row.RenderMs), ("Other", row.OtherMs) })
            if (Ns(ms) is { } ns) phases.Add(new Phase(phase, ns));

        var metrics = new List<Metric>();
        if (row.Elements is { } elements) metrics.Add(new Metric("elements", "Elements", elements));
        if (JsonText.Finite(row.Shaped) is { } shaped) metrics.Add(new Metric("shaped", "Shaped", shaped, "strings per step"));
        if (row.UnrenderedSteps is { } unrendered) metrics.Add(new Metric("unrenderedSteps", "Steps that rendered nothing", unrendered));
        if (JsonText.Finite(row.Figure) is { } figure) metrics.Add(new Metric("figure", "Figure", figure, Empty(row.FigureUnit)));

        return new Benchmark
        {
            Key = key,
            Group = slash > 0 ? name[..slash] : "",
            Name = slash > 0 ? name[(slash + 1)..] : name,
            Description = Empty(row.Description),
            Statistics = min is null && median is null ? null : new Statistics
            {
                N = row.N ?? 0,
                Min = min,
                Median = median,
            },
            AllocatedBytes = JsonText.Finite(row.AllocKB) is { } kb ? kb * 1024 : null,
            Phases = phases,
            Metrics = metrics,
            Detail = Empty(row.Detail),
        };
    }

    private static double? Ns(double? ms) => JsonText.Finite(ms) is { } v ? v * NsPerMs : null;
}
