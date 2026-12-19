using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TraceRead;

/// <summary>
/// Question 1: what BenchmarkDotNet writes, the shape of its full JSON report, and how a trace file
/// name maps back to its benchmark. JsonDocument only, so this is AOT-safe without a context.
/// </summary>
internal static partial class Q1
{
    public static int Run(string root, string? sampleOut)
    {
        Console.WriteLine("# q1: files under the artifacts folder (bytes, path relative to it)");
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToList();
        foreach (var f in files)
            Console.WriteLine($"{new FileInfo(Path.Combine(root, f)).Length,10}  {f}");

        var traces = files.Where(f => f.EndsWith(".nettrace", StringComparison.Ordinal)).ToList();
        var reports = files.Where(f => f.EndsWith(".json", StringComparison.Ordinal)
                                       && !f.EndsWith(".speedscope.json", StringComparison.Ordinal)).ToList();
        var matched = new HashSet<string>();

        foreach (var rel in reports)
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, rel)));
            var top = doc.RootElement;
            Console.WriteLine($"\n## {rel}");
            Console.WriteLine("top-level fields:");
            foreach (var p in top.EnumerateObject())
                Console.WriteLine($"  {p.Name}: {Describe(p.Value)}");

            var benches = top.GetProperty("Benchmarks").EnumerateArray().ToList();
            Console.WriteLine($"\nper-benchmark fields (the first of {benches.Count}; an array is shown by its first element):");
            Shape(benches[0], "  ");

            // Fields some benchmarks in the file have and others lack (Memory, Metrics, ...).
            var all = benches.Select(b => b.EnumerateObject().Select(p => p.Name).ToHashSet()).ToList();
            var union = all.SelectMany(s => s).ToHashSet();
            var partial = union.Where(n => all.Any(s => !s.Contains(n))).ToList();
            Console.WriteLine($"\nfields not in every benchmark of this file: {(partial.Count == 0 ? "none" : string.Join(", ", partial))}");

            // Measurement kinds (IterationMode x IterationStage) and how many of each.
            var kinds = benches[0].GetProperty("Measurements").EnumerateArray()
                .GroupBy(m => $"{m.GetProperty("IterationMode").GetString()}/{m.GetProperty("IterationStage").GetString()}")
                .Select(g => $"{g.Key} x{g.Count()}");
            Console.WriteLine($"first benchmark's measurements by IterationMode/IterationStage: {string.Join(", ", kinds)}");

            Console.WriteLine("\nbenchmarks -> trace files (rule: Escape(FullName) + \"-yyyyMMdd-HHmmss.nettrace\"):");
            foreach (var b in benches)
            {
                string full = b.GetProperty("FullName").GetString()!;
                string stem = Escape(full);
                var hits = traces.Where(t => IsTraceOf(t, stem)).ToList();
                matched.UnionWith(hits);
                Console.WriteLine($"  FullName   {full}");
                Console.WriteLine($"  Parameters \"{b.GetProperty("Parameters").GetString()}\"");
                Console.WriteLine($"  trace      {(hits.Count == 0 ? "(none)" : string.Join(" | ", hits))}");
            }

            if (sampleOut != null)
            {
                Directory.CreateDirectory(sampleOut);
                string name = Path.GetFileNameWithoutExtension(rel) + ".trimmed.json";
                WriteTrimmed(top, Path.Combine(sampleOut, name));
                Console.WriteLine($"\ntrimmed sample written: {name}");
            }
        }

        var orphans = traces.Except(matched).ToList();
        Console.WriteLine($"\ntraces matched to a benchmark: {matched.Count} of {traces.Count}{(orphans.Count > 0 ? "; unmatched: " + string.Join(", ", orphans) : "")}");
        return 0;
    }

    /// <summary>
    /// BenchmarkDotNet's FolderNameHelper.Escape as it behaves on Windows: Path.GetInvalidFileNameChars
    /// there plus &lt; &gt; :, all to '_'. On Linux only '/' and NUL are invalid, so '"' survives
    /// there; matching with the Windows set on both sides makes one rule work for files from both.
    /// </summary>
    internal static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(c < 32 || "\"<>|:*?\\/".Contains(c) ? '_' : c);
        return sb.ToString();
    }

    private static bool IsTraceOf(string trace, string stem)
    {
        string file = Escape(Path.GetFileNameWithoutExtension(trace));
        return file.Length == stem.Length + 16 && file.StartsWith(stem, StringComparison.Ordinal)
               && Stamp().IsMatch(file.AsSpan(stem.Length));
    }

    [GeneratedRegex(@"^-\d{8}-\d{6}$")]
    private static partial Regex Stamp();

    private static string Describe(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => $"object {{{string.Join(", ", e.EnumerateObject().Select(p => p.Name))}}}",
        JsonValueKind.Array => $"array[{e.GetArrayLength()}]",
        JsonValueKind.String => $"string \"{Trunc(e.GetString())}\"",
        JsonValueKind.Number => $"number {e.GetRawText()}",
        _ => e.ValueKind.ToString().ToLowerInvariant(),
    };

    private static void Shape(JsonElement e, string indent)
    {
        foreach (var p in e.EnumerateObject())
        {
            var v = p.Value;
            if (v.ValueKind == JsonValueKind.Object)
            {
                Console.WriteLine($"{indent}{p.Name}: object");
                Shape(v, indent + "  ");
            }
            else if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && v[0].ValueKind == JsonValueKind.Object)
            {
                Console.WriteLine($"{indent}{p.Name}: array[{v.GetArrayLength()}] of object");
                Shape(v[0], indent + "  ");
            }
            else if (v.ValueKind == JsonValueKind.Array)
            {
                Console.WriteLine($"{indent}{p.Name}: array[{v.GetArrayLength()}]{(v.GetArrayLength() > 0 ? " of " + v[0].ValueKind.ToString().ToLowerInvariant() : "")}");
            }
            else
            {
                Console.WriteLine($"{indent}{p.Name}: {Describe(v)}");
            }
        }
    }

    private static string Trunc(string? s) => s is null ? "" : s.Length <= 70 ? s : s[..67] + "...";

    /// <summary>The report with only its first benchmark, and one measurement of each kind.</summary>
    private static void WriteTrimmed(JsonElement top, string path)
    {
        using var fs = File.Create(path);
        using var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        foreach (var p in top.EnumerateObject())
        {
            if (p.Name != "Benchmarks") { p.WriteTo(w); continue; }
            w.WritePropertyName("Benchmarks");
            w.WriteStartArray();
            var first = p.Value[0];
            w.WriteStartObject();
            foreach (var bp in first.EnumerateObject())
            {
                if (bp.Name != "Measurements") { bp.WriteTo(w); continue; }
                var ms = bp.Value.EnumerateArray().ToList();
                w.WriteString("__spike_note", $"Measurements trimmed from {ms.Count} to the first of each IterationMode/IterationStage; other benchmarks dropped from {p.Value.GetArrayLength()}");
                w.WritePropertyName("Measurements");
                w.WriteStartArray();
                foreach (var m in ms.DistinctBy(m => (m.GetProperty("IterationMode").GetString(), m.GetProperty("IterationStage").GetString())))
                    m.WriteTo(w);
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }
}
