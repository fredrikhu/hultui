using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tempo.Core.Reading;

// The perf suite's capture (samples/HultUI.Samples.PerfSuite/Report.cs, WriteJson): metadata, then
// one row per scenario, milliseconds per step. "shaped" is missing from captures before plan 19,
// "figure" and "detail" from scenarios without them. A probe capture (2026-10 GPU memory probes)
// has a "kind" and its results as an object of named measurements: it is not suite results.

internal sealed class SuiteCaptureDto
{
    public string? Label { get; set; }
    public string? Date { get; set; }
    public string? Commit { get; set; }
    public string? Machine { get; set; }
    public string? Cpu { get; set; }
    public int? Cores { get; set; }
    public string? Os { get; set; }
    public string? Runtime { get; set; }
    public string? Configuration { get; set; }
    public int? Rounds { get; set; }
    public int? PerRound { get; set; }
    public string? Pinning { get; set; }
    public string? Kind { get; set; }

    /// <summary>The rows. A probe capture has an object here, which fails the read: the reader
    /// then looks at the file again to say so (PerfSuiteReader.Refusal).</summary>
    public List<SuiteRowDto?>? Results { get; set; }
}

internal sealed class SuiteRowDto
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public int? Elements { get; set; }
    public int? N { get; set; }
    public double? MinMs { get; set; }
    public double? MedianMs { get; set; }
    public double? BuildMs { get; set; }
    public double? StyleMs { get; set; }
    public double? LayoutMs { get; set; }
    public double? RenderMs { get; set; }
    public double? OtherMs { get; set; }
    public double? AllocKB { get; set; }
    public int? UnrenderedSteps { get; set; }
    public double? Shaped { get; set; }
    public double? Figure { get; set; }
    public string? FigureUnit { get; set; }
    public string? Detail { get; set; }
}

/// <summary>Source-generated. The suite writes camelCase names, so they are matched exactly.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(SuiteCaptureDto))]
internal sealed partial class PerfSuiteJson : JsonSerializerContext;
