using System.Globalization;

namespace Tempo.Core.Reading;

/// <summary>
/// The profile BenchmarkDotNet recorded for one benchmark: a <c>.speedscope.json</c>, a
/// <c>.nettrace</c>, or both, of one run of it. <see cref="Variant"/> is what BenchmarkDotNet puts
/// before the time when one config has several jobs (a runtime, a toolchain, a job's number).
/// </summary>
public sealed record TraceFile(string Stem, DateTimeOffset Time, string? Speedscope, string? NetTrace, string? Variant = null)
{
    /// <summary>The file to read: the Speedscope file where there is one (no TraceEvent, 3 ms), else the trace.</summary>
    public string Path => Speedscope ?? NetTrace!;
}

/// <summary>
/// Links a benchmark to its profiles (plan 23 §4.2; spikes/TraceRead §1). Nothing in the JSON
/// report points at them: BenchmarkDotNet names each <c>Escape(FullName)-yyyyMMdd-HHmmss</c> in
/// the artifacts folder, the time local and taken when that benchmark's profiled run started.
/// Both sides are escaped with the Windows set, since Linux keeps <c>"</c> in the name.
/// </summary>
public static class TraceFinder
{
    private const string SpeedscopeSuffix = ".speedscope.json", NetTraceSuffix = ".nettrace";

    /// <summary>A name as BenchmarkDotNet puts it in a file name: every character Windows
    /// forbids there (<c>"&lt;&gt;|:*?\/</c> and control characters) as <c>_</c>.</summary>
    public static string Escape(string fullName)
    {
        var chars = fullName.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] is '"' or '<' or '>' or '|' or ':' or '*' or '?' or '\\' or '/' || char.IsControl(chars[i])) chars[i] = '_';
        return new string(chars);
    }

    /// <summary>The stem and time of a profile's file name, or null for another name.</summary>
    internal static (string Stem, DateTimeOffset Time, bool Speedscope)? Parse(string fileName)
    {
        bool speedscope = fileName.EndsWith(SpeedscopeSuffix, StringComparison.OrdinalIgnoreCase);
        if (!speedscope && !fileName.EndsWith(NetTraceSuffix, StringComparison.OrdinalIgnoreCase)) return null;
        string stem = fileName[..^(speedscope ? SpeedscopeSuffix.Length : NetTraceSuffix.Length)];
        // "-yyyyMMdd-HHmmss": 16 characters.
        if (stem.Length < 17 || stem[^16] != '-' || stem[^7] != '-') return null;
        if (!DateTime.TryParseExact(stem[^15..], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time))
            return null;
        return (stem[..^16], new DateTimeOffset(time), speedscope);
    }

    /// <summary>Every profile in <paramref name="folder"/> (not below it), a Speedscope file and a
    /// trace of the same stem and time paired, newest first.</summary>
    public static IReadOnlyList<TraceFile> InFolder(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var byName = new Dictionary<(string, DateTimeOffset), (string? Speedscope, string? NetTrace)>();
        foreach (var path in Directory.EnumerateFiles(folder))
        {
            if (Parse(System.IO.Path.GetFileName(path)) is not { } name) continue;
            var key = (name.Stem, name.Time);
            var held = byName.GetValueOrDefault(key);
            byName[key] = name.Speedscope ? (path, held.NetTrace) : (held.Speedscope, path);
        }
        return byName.Select(kv => new TraceFile(kv.Key.Item1, kv.Key.Item2, kv.Value.Speedscope, kv.Value.NetTrace))
            .OrderByDescending(t => t.Time).ThenBy(t => t.Stem, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The profiles of the benchmark named <paramref name="fullName"/> among
    /// <paramref name="traces"/>, newest first: the stem is its escaped name, or that and
    /// <c>-variant</c> where a config had several jobs.
    /// </summary>
    public static IReadOnlyList<TraceFile> For(IReadOnlyList<TraceFile> traces, string fullName)
    {
        string escaped = Escape(fullName);
        var found = new List<TraceFile>();
        foreach (var t in traces)
        {
            if (string.Equals(t.Stem, escaped, StringComparison.Ordinal)) found.Add(t);
            else if (t.Stem.Length > escaped.Length + 1 && t.Stem.StartsWith(escaped, StringComparison.Ordinal) && t.Stem[escaped.Length] == '-'
                     && t.Stem.AsSpan(escaped.Length + 1).IndexOfAny("-()") < 0)
                found.Add(t with { Variant = t.Stem[(escaped.Length + 1)..] });
        }
        return found;
    }
}
