using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TraceRead;

/// <summary>
/// Question 3: the speedscope file BenchmarkDotNet writes beside each trace, read with a
/// source-generated System.Text.Json context (the way Tempo would under NativeAOT): its structure as
/// observed, and its top frames by self and inclusive time, to set beside question 2's.
/// </summary>
internal static class Q3
{
    private const int Top = 15;

    public static int Run(string path, string? focus)
    {
        var sw = Stopwatch.StartNew();
        SpeedscopeFile file;
        using (var fs = File.OpenRead(path))
            file = JsonSerializer.Deserialize(fs, SpeedscopeJson.Default.SpeedscopeFile)!;
        double parse = sw.Elapsed.TotalMilliseconds;

        var frames = file.Shared.Frames;
        Console.WriteLine($"# q3: {Path.GetFileName(path)}  ({new FileInfo(path).Length:N0} bytes, parsed in {parse:F0} ms)");
        Console.WriteLine($"$schema {file.Schema}; exporter {file.Exporter}; name {file.Name}; activeProfileIndex {file.ActiveProfileIndex}");
        Console.WriteLine($"shared.frames {frames.Count:N0}; with file {frames.Count(f => f.File is not null)}, line {frames.Count(f => f.Line is not null)}, col {frames.Count(f => f.Col is not null)}");
        Console.WriteLine($"profiles {file.Profiles.Count}: {string.Join(", ", file.Profiles.GroupBy(p => p.Type).Select(g => $"{g.Count()} {g.Key}"))}; " +
                          $"units {string.Join(", ", file.Profiles.Select(p => p.Unit).Distinct())}");
        foreach (var p in file.Profiles.Take(4))
            Console.WriteLine($"  profile \"{p.Name}\" {p.Type} {p.Unit} {p.StartValue:F1}..{p.EndValue:F1} " +
                              $"events {p.Events?.Count ?? 0:N0} samples {p.Samples?.Count ?? 0:N0} weights {p.Weights?.Count ?? 0:N0}");
        if (file.Profiles.Count > 4) Console.WriteLine($"  ... {file.Profiles.Count - 4} more");
        Console.WriteLine("first 6 frames: " + string.Join(" | ", frames.Take(6).Select(f => Trunc(f.Name))));

        // Time per frame. Evented: between consecutive events the open stack is constant, so the gap
        // goes to its top frame (self) and to every distinct frame on it (inclusive). Sampled: each
        // sample's weight goes the same way.
        var self = new double[frames.Count];
        var incl = new double[frames.Count];
        var leafPseudo = new Dictionary<string, double>(StringComparer.Ordinal);
        double total = 0;
        bool[] isFocus = frames.Select(f => focus is not null && f.Name.Contains(focus, StringComparison.Ordinal)).ToArray();
        int unbalanced = 0;

        // TraceEvent's writer (BenchmarkDotNet's and dotnet-trace's) puts a pseudo-frame on top of
        // every stack: CPU_TIME when the sample was in managed code, UNMANAGED_CODE_TIME when not.
        // Self time is ranked over CPU_TIME only, against the frame under it, to match question 2's
        // Managed samples; the root is Process/Threads/Thread/activity grouping frames.
        double cpuTotal = 0;
        void Attribute(IReadOnlyList<int> stack, double dt)
        {
            if (dt <= 0 || stack.Count == 0) return;
            if (focus is not null && !stack.Any(f => isFocus[f])) return;
            total += dt;
            string top = frames[stack[^1]].Name;
            bool pseudo = top is "CPU_TIME" or "UNMANAGED_CODE_TIME" or "BLOCKED_TIME";
            if (pseudo) leafPseudo[top] = leafPseudo.GetValueOrDefault(top) + dt;
            if (pseudo && top != "CPU_TIME") return;
            cpuTotal += dt;
            foreach (int f in stack.Distinct()) incl[f] += dt;
            self[stack[pseudo && stack.Count > 1 ? ^2 : ^1]] += dt;
        }

        foreach (var p in file.Profiles)
        {
            if (p.Type == "evented" && p.Events is not null)
            {
                var open = new List<int>();
                double last = p.StartValue;
                foreach (var e in p.Events)
                {
                    Attribute(open, e.At - last);
                    last = e.At;
                    if (e.Type == "O") open.Add(e.Frame);
                    else if (open.Count > 0 && open[^1] == e.Frame) open.RemoveAt(open.Count - 1);
                    else unbalanced++;
                }
                unbalanced += open.Count;
            }
            else if (p.Type == "sampled" && p.Samples is not null)
            {
                for (int i = 0; i < p.Samples.Count; i++)
                    Attribute(p.Samples[i], p.Weights?[i] ?? 1);
            }
        }

        Console.WriteLine($"\ntime attributed {total:F1} {file.Profiles.FirstOrDefault()?.Unit}{(focus is null ? "" : $" (stacks with a frame containing \"{focus}\")")}; " +
                          $"unbalanced open/close events {unbalanced}; computed in {sw.Elapsed.TotalMilliseconds - parse:F0} ms");
        Console.WriteLine("time whose top frame is a pseudo-frame: " +
                          (leafPseudo.Count == 0 ? "none" : string.Join(", ", leafPseudo.Select(kv => $"{kv.Key} {kv.Value:F1} ({100 * kv.Value / total:F1}%)"))));
        Console.WriteLine($"CPU_TIME ranked below: {cpuTotal:F1}; only module!method frames are listed (grouping frames dropped)");
        Rank("inclusive", incl, cpuTotal, frames);
        Rank("self", self, cpuTotal, frames);
        return 0;
    }

    private static void Rank(string what, double[] t, double total, List<SpeedscopeFrame> frames)
    {
        Console.WriteLine($"\ntop {Top} by {what} time:");
        foreach (int i in Enumerable.Range(0, t.Length).Where(i => frames[i].Name.Contains('!')).OrderByDescending(i => t[i]).Take(Top))
            Console.WriteLine($"  {t[i],9:F1} {100 * t[i] / total,5:F1}%  {Trunc(frames[i].Name, 160)}");
    }

    private static string Trunc(string s, int max = 60) => s.Length <= max ? s : s[..(max - 3)] + "...";
}

internal sealed class SpeedscopeFile
{
    [JsonPropertyName("$schema")] public string? Schema { get; set; }
    [JsonPropertyName("exporter")] public string? Exporter { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("activeProfileIndex")] public int? ActiveProfileIndex { get; set; }
    [JsonPropertyName("shared")] public SpeedscopeShared Shared { get; set; } = new();
    [JsonPropertyName("profiles")] public List<SpeedscopeProfile> Profiles { get; set; } = [];
}

internal sealed class SpeedscopeShared
{
    [JsonPropertyName("frames")] public List<SpeedscopeFrame> Frames { get; set; } = [];
}

internal sealed class SpeedscopeFrame
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("file")] public string? File { get; set; }
    [JsonPropertyName("line")] public int? Line { get; set; }
    [JsonPropertyName("col")] public int? Col { get; set; }
}

internal sealed class SpeedscopeProfile
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("unit")] public string Unit { get; set; } = "";
    [JsonPropertyName("startValue")] public double StartValue { get; set; }
    [JsonPropertyName("endValue")] public double EndValue { get; set; }
    [JsonPropertyName("events")] public List<SpeedscopeEvent>? Events { get; set; }
    [JsonPropertyName("samples")] public List<int[]>? Samples { get; set; }
    [JsonPropertyName("weights")] public List<double>? Weights { get; set; }
}

internal sealed class SpeedscopeEvent
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("at")] public double At { get; set; }
    [JsonPropertyName("frame")] public int Frame { get; set; }
}

[JsonSerializable(typeof(SpeedscopeFile))]
internal sealed partial class SpeedscopeJson : JsonSerializerContext;
