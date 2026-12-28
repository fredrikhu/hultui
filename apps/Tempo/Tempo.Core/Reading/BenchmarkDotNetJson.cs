using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tempo.Core.Reading;

// The shape of BenchmarkDotNet's JSON report (JsonExporter.Full), as far as Tempo reads it, from
// the TraceRead spike (spikes/TraceRead/README.md §1). Every field is optional: 0.15 and 0.16 write
// the same fields, a failed benchmark has no statistics, and Memory and Metrics are missing (not
// null) without [MemoryDiagnoser]. Enums BenchmarkDotNet writes as numbers in one version and
// names in another are read as JsonElement. Nothing here leaves the assembly: the reader maps it
// into the model (Model.cs).

internal sealed class BdnReportDto
{
    public string? Title { get; set; }
    public BdnHostDto? HostEnvironmentInfo { get; set; }
    public List<BdnBenchmarkDto?>? Benchmarks { get; set; }
}

internal sealed class BdnHostDto
{
    public string? BenchmarkDotNetCaption { get; set; }
    public string? BenchmarkDotNetVersion { get; set; }
    public string? OsVersion { get; set; }
    public string? ProcessorName { get; set; }
    public int? PhysicalProcessorCount { get; set; }
    public int? PhysicalCoreCount { get; set; }
    public int? LogicalCoreCount { get; set; }
    public string? RuntimeVersion { get; set; }
    public string? Architecture { get; set; }
    public bool? HasAttachedDebugger { get; set; }
    public string? Configuration { get; set; }
}

internal sealed class BdnBenchmarkDto
{
    public string? DisplayInfo { get; set; }
    public string? Namespace { get; set; }
    public string? Type { get; set; }
    public string? Method { get; set; }
    public string? MethodTitle { get; set; }
    public string? Parameters { get; set; }
    public string? FullName { get; set; }
    public BdnStatisticsDto? Statistics { get; set; }
    public BdnMemoryDto? Memory { get; set; }
    public List<BdnMeasurementDto>? Measurements { get; set; }
    public List<BdnMetricDto>? Metrics { get; set; }
}

internal sealed class BdnStatisticsDto
{
    public List<double>? OriginalValues { get; set; }
    public int? N { get; set; }
    public double? Min { get; set; }
    public double? Median { get; set; }
    public double? Mean { get; set; }
    public double? Max { get; set; }
    public double? StandardError { get; set; }
    public double? StandardDeviation { get; set; }
    public BdnIntervalDto? ConfidenceInterval { get; set; }
}

internal sealed class BdnIntervalDto
{
    public double? Margin { get; set; }
    public double? Lower { get; set; }
    public double? Upper { get; set; }

    /// <summary><c>ConfidenceLevel</c>: a number in 0.16 (<c>12</c>), maybe its name elsewhere (<c>L999</c>).</summary>
    public JsonElement? Level { get; set; }
}

internal sealed class BdnMemoryDto
{
    public long? Gen0Collections { get; set; }
    public long? Gen1Collections { get; set; }
    public long? Gen2Collections { get; set; }
    public long? TotalOperations { get; set; }
    public long? BytesAllocatedPerOperation { get; set; }
}

internal sealed class BdnMeasurementDto
{
    public JsonElement? IterationMode { get; set; }
    public JsonElement? IterationStage { get; set; }
    public long? Operations { get; set; }
    public double? Nanoseconds { get; set; }
}

internal sealed class BdnMetricDto
{
    public double? Value { get; set; }
    public BdnMetricDescriptorDto? Descriptor { get; set; }
}

internal sealed class BdnMetricDescriptorDto
{
    public string? Id { get; set; }
    public string? DisplayName { get; set; }
    public string? Unit { get; set; }
}

/// <summary>
/// Source-generated, so the reader needs no reflection under NativeAOT. BenchmarkDotNet writes
/// PascalCase names, matched exactly; <c>"NaN"</c> and <c>"Infinity"</c> read as themselves (the
/// reader turns them into "not measured"), and numbers written as strings read too.
/// </summary>
[JsonSourceGenerationOptions(
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(BdnReportDto))]
internal sealed partial class BenchmarkDotNetJson : JsonSerializerContext;
