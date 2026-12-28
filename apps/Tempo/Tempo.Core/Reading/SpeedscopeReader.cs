using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tempo.Core.Profiles;

namespace Tempo.Core.Reading;

/// <summary>
/// Reads a Speedscope file (https://www.speedscope.app/file-format-schema.json): BenchmarkDotNet's
/// <c>EventPipeProfiler</c> writes one beside every trace, and <c>dotnet-trace convert</c> makes
/// them (plan 23 §4.2). Both formats of profile read: <c>evented</c> (open and close events, the
/// .NET converters' kind, one profile per thread) and <c>sampled</c> (stacks with weights).
/// Parsing BenchmarkDotNet's 360 KB file took 3 ms under NativeAOT in the spike.
/// </summary>
public static class SpeedscopeReader
{
    /// <summary>Whether a file's top-level names are a Speedscope file's.</summary>
    internal static bool Looks(HashSet<string> names) => names.Contains("shared") && names.Contains("profiles");

    public static Profile ReadFile(string path) =>
        Read(File.ReadAllBytes(path), path, FileTime(path));

    /// <summary>A profile from its bytes; <paramref name="source"/> names it in the profile and in errors.</summary>
    public static Profile Read(ReadOnlySpan<byte> json, string source, DateTimeOffset? time = null)
    {
        SpeedscopeFileDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(JsonText.WithoutBom(json), SpeedscopeJson.Default.SpeedscopeFileDto);
        }
        catch (JsonException e)
        {
            throw new RunReadException($"{Path.GetFileName(source)} is not valid JSON: {e.Message}", e);
        }
        if (dto?.Shared?.Frames is not { } frames || dto.Profiles is not { } profiles)
            throw new RunReadException($"{Path.GetFileName(source)} is not a Speedscope file: it has no frames or no profiles.");

        var builder = new ProfileBuilder();
        var ids = new int[frames.Count];
        for (int i = 0; i < frames.Count; i++) ids[i] = builder.Intern(frames[i]?.Name ?? "?");

        ProfileUnit? unit = null;
        string? unitName = null;
        for (int p = 0; p < profiles.Count; p++)
        {
            if (profiles[p] is not { } profile) continue;
            var (profileUnit, scale) = Unit(profile.Unit);
            if (unit is { } held && held != profileUnit)
                throw new RunReadException($"{Path.GetFileName(source)} has profiles of more than one kind ({unitName ?? "none"} and {profile.Unit ?? "none"}); Tempo reads one kind at a time.");
            unit = profileUnit;
            unitName = profile.Unit;
            string thread = string.IsNullOrWhiteSpace(profile.Name) ? $"Profile {p + 1}" : profile.Name!;
            if (string.Equals(profile.Type, "evented", StringComparison.Ordinal)) Evented(builder, thread, profile, ids, scale, source);
            else if (string.Equals(profile.Type, "sampled", StringComparison.Ordinal)) Sampled(builder, thread, profile, ids, scale, source);
            else throw new RunReadException($"{Path.GetFileName(source)} has a profile of type \"{profile.Type}\"; Speedscope's are evented and sampled.");
        }

        return new Profile
        {
            Source = source,
            Format = ProfileFormat.Speedscope,
            Title = string.IsNullOrWhiteSpace(dto.Name) ? Path.GetFileName(source) : dto.Name!,
            Unit = unit ?? ProfileUnit.Milliseconds,
            Time = time,
            Exporter = dto.Exporter,
            Threads = builder.Build(),
        };
    }

    /// <summary>Open and close events: the time between two events belongs to the stack open then.</summary>
    private static void Evented(ProfileBuilder builder, string thread, SpeedscopeProfileDto profile, int[] ids, double scale, string source)
    {
        if (profile.Events is not { } events) return;
        var node = builder.Root(thread);
        var root = node;
        double? last = null;
        foreach (var e in events)
        {
            if (e is null) continue;
            if (e.Frame < 0 || e.Frame >= ids.Length)
                throw new RunReadException($"{Path.GetFileName(source)} has an event for frame {e.Frame.ToString(CultureInfo.InvariantCulture)}, past its {ids.Length.ToString(CultureInfo.InvariantCulture)} frames.");
            if (last is { } before && e.At > before && !ReferenceEquals(node, root)) node.Self += (e.At - before) * scale;
            last = e.At;
            int frame = ids[e.Frame];
            if (e.Type == "O") node = node.Child(frame);
            else if (e.Type == "C")
            {
                // Closed out of order (Speedscope requires the innermost first): close back to it.
                var n = node;
                while (!ReferenceEquals(n, root) && n.Frame != frame) n = n.Parent!;
                if (!ReferenceEquals(n, root)) node = n.Parent!;
            }
        }
    }

    /// <summary>Stacks, root first, each with its weight (or one each without weights).</summary>
    private static void Sampled(ProfileBuilder builder, string thread, SpeedscopeProfileDto profile, int[] ids, double scale, string source)
    {
        if (profile.Samples is not { } samples) return;
        var weights = profile.Weights;
        int[]? rented = null;
        for (int i = 0; i < samples.Count; i++)
        {
            if (samples[i] is not { } sample) continue;
            if (rented is null || rented.Length < sample.Length) rented = new int[Math.Max(64, sample.Length * 2)];
            for (int k = 0; k < sample.Length; k++)
            {
                int f = sample[k];
                if (f < 0 || f >= ids.Length)
                    throw new RunReadException($"{Path.GetFileName(source)} has a sample with frame {f.ToString(CultureInfo.InvariantCulture)}, past its {ids.Length.ToString(CultureInfo.InvariantCulture)} frames.");
                rented[k] = ids[f];
            }
            double weight = weights is not null && i < weights.Count ? weights[i] : 1;
            builder.Add(thread, rented.AsSpan(0, sample.Length), weight * scale);
        }
    }

    /// <summary>A profile's unit, and what turns its values into the model's.</summary>
    private static (ProfileUnit Unit, double Scale) Unit(string? unit) => unit switch
    {
        "nanoseconds" => (ProfileUnit.Milliseconds, 1e-6),
        "microseconds" => (ProfileUnit.Milliseconds, 1e-3),
        "milliseconds" => (ProfileUnit.Milliseconds, 1),
        "seconds" => (ProfileUnit.Milliseconds, 1e3),
        "bytes" => (ProfileUnit.Bytes, 1),
        _ => (ProfileUnit.Count, 1),
    };

    /// <summary>When a trace was recorded: BenchmarkDotNet's and dotnet-trace's names end in
    /// <c>-yyyyMMdd-HHmmss</c> (local time); else when the file was written.</summary>
    internal static DateTimeOffset FileTime(string path) =>
        TraceFinder.Parse(Path.GetFileName(path)) is { } name ? name.Time : File.GetLastWriteTime(path);
}

// Speedscope's file format, as far as Tempo reads it. Fields are camelCase.

internal sealed class SpeedscopeFileDto
{
    [JsonPropertyName("$schema")] public string? Schema { get; set; }
    public string? Name { get; set; }
    public string? Exporter { get; set; }
    public SpeedscopeSharedDto? Shared { get; set; }
    public List<SpeedscopeProfileDto?>? Profiles { get; set; }
}

internal sealed class SpeedscopeSharedDto
{
    public List<SpeedscopeFrameDto?>? Frames { get; set; }
}

internal sealed class SpeedscopeFrameDto
{
    public string? Name { get; set; }
    public string? File { get; set; }
    public int? Line { get; set; }
}

internal sealed class SpeedscopeProfileDto
{
    public string? Type { get; set; }
    public string? Name { get; set; }
    public string? Unit { get; set; }
    public double StartValue { get; set; }
    public double EndValue { get; set; }
    public List<SpeedscopeEventDto?>? Events { get; set; }
    public List<int[]?>? Samples { get; set; }
    public List<double>? Weights { get; set; }
}

internal sealed class SpeedscopeEventDto
{
    public string? Type { get; set; }
    public double At { get; set; }
    public int Frame { get; set; }
}

/// <summary>Source-generated, so the reader needs no reflection under NativeAOT.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(SpeedscopeFileDto))]
internal sealed partial class SpeedscopeJson : JsonSerializerContext;
