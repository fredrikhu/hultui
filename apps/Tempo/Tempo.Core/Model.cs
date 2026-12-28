namespace Tempo.Core;

// One model for every file Tempo reads (plan 23 §4.2): a run holds benchmarks, and each benchmark
// has its statistics. Times are nanoseconds per operation everywhere: BenchmarkDotNet's unit, and
// the perf suite's milliseconds per step times a million. Allocations are bytes per operation.

/// <summary>The file a run was read from.</summary>
public enum RunFormat
{
    /// <summary>A BenchmarkDotNet JSON report (<c>*-report-full.json</c>), or a folder of them.</summary>
    BenchmarkDotNet,

    /// <summary>A HultUI perf-suite capture (<c>samples/HultUI.Samples.PerfSuite/captures/*.json</c>).</summary>
    PerfSuite,
}

/// <summary>Which statistic a run's headline time is: what its bars show and its ratios divide.</summary>
public enum TimeStatistic
{
    /// <summary>BenchmarkDotNet's: the mean, with its confidence interval.</summary>
    Mean,

    /// <summary>The perf suite's: the median step, beside the fastest one.</summary>
    Median,
}

/// <summary>Where a run was measured. Every part is optional: each format writes some of them.</summary>
public sealed record MachineInfo(
    string? Name = null,
    string? Cpu = null,
    int? Cores = null,
    string? Os = null,
    string? Runtime = null,
    string? Architecture = null,
    string? Configuration = null,
    string? Tool = null)
{
    public static readonly MachineInfo Unknown = new();

    /// <summary>Whether the code was built for debugging: its numbers say little.</summary>
    public bool IsDebug => string.Equals(Configuration, "Debug", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A benchmark parameter, as BenchmarkDotNet's <c>[Params]</c> gave it: <c>N</c> = <c>100</c>.</summary>
public sealed record Parameter(string Name, string Value)
{
    public override string ToString() => $"{Name}={Value}";
}

/// <summary>A number a benchmark reported beside its time: GC counts, elements, a scenario's own figure.</summary>
public sealed record Metric(string Id, string Name, double Value, string? Unit = null);

/// <summary>A part of each step's time: the perf suite's build, style, layout, render and other.</summary>
public sealed record Phase(string Name, double Nanoseconds);

/// <summary>A confidence interval around the mean: <paramref name="Margin"/> is BenchmarkDotNet's
/// "Error", and <paramref name="Level"/> a percentage (99.9).</summary>
public sealed record Interval(double Lower, double Upper, double Margin, double Level)
{
    public bool Overlaps(Interval other) => Lower <= other.Upper && other.Lower <= Upper;
}

/// <summary>A benchmark's statistics, in nanoseconds per operation. A format leaves out what it
/// does not measure: the perf suite has no mean, no interval and no samples.</summary>
public sealed record Statistics
{
    public int N { get; init; }
    public double? Mean { get; init; }
    public double? Median { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? StandardDeviation { get; init; }
    public double? StandardError { get; init; }
    public Interval? ConfidenceInterval { get; init; }

    /// <summary>The per-operation values the statistics were computed from, in the order they ran:
    /// what a histogram of the benchmark shows.</summary>
    public IReadOnlyList<double> Samples { get; init; } = [];

    /// <summary>The headline time: the mean where there is one, else the median, else the minimum.</summary>
    public double? Time => Mean ?? Median ?? Min;
}

/// <summary>One benchmark of a run: a BenchmarkDotNet case (method, parameters, job) or a perf-suite scenario.</summary>
public sealed record Benchmark
{
    /// <summary>What matches this benchmark across runs: BenchmarkDotNet's <c>FullName</c> (with the
    /// job when one run has several), the perf suite's scenario name. Unique within a run.</summary>
    public required string Key { get; init; }

    /// <summary>What the overview groups by first: the benchmark class, or the scenario's group
    /// (<c>layout</c> in <c>layout/resize 2,000-row list</c>).</summary>
    public required string Group { get; init; }

    /// <summary>The method (its title where <c>[Benchmark(Description)]</c> gave one), or the scenario
    /// after its group.</summary>
    public required string Name { get; init; }

    public string? Namespace { get; init; }
    public IReadOnlyList<Parameter> Parameters { get; init; } = [];

    /// <summary>BenchmarkDotNet's job, as it shows it: <c>ShortRun(IterationCount=3, …)</c>, <c>DefaultJob</c>.</summary>
    public string? Job { get; init; }

    public string? Description { get; init; }

    /// <summary>Missing when the benchmark failed: BenchmarkDotNet writes none for one that threw.</summary>
    public Statistics? Statistics { get; init; }

    /// <summary>Bytes allocated per operation; missing when nothing measured it (no <c>[MemoryDiagnoser]</c>).</summary>
    public double? AllocatedBytes { get; init; }

    public IReadOnlyList<Phase> Phases { get; init; } = [];
    public IReadOnlyList<Metric> Metrics { get; init; } = [];

    /// <summary>A scenario's own note on what it saw (the perf suite's <c>detail</c>).</summary>
    public string? Detail { get; init; }

    /// <summary>BenchmarkDotNet's <c>FullName</c>, which its profiles are named by; null for a scenario.</summary>
    public string? FullName { get; init; }

    /// <summary>The profiles BenchmarkDotNet recorded of this benchmark (its <c>EventPipeProfiler</c>),
    /// newest first: found beside the reports by name (<see cref="Reading.TraceFinder"/>).</summary>
    public IReadOnlyList<Reading.TraceFile> Traces { get; init; } = [];

    public bool Failed => Statistics is null;

    /// <summary>The headline time in nanoseconds per operation (<see cref="Statistics.Time"/>).</summary>
    public double? Time => Statistics?.Time;

    /// <summary>The parameters as BenchmarkDotNet shows them: <c>N=100, Label=a</c>; empty without any.</summary>
    public string ParameterText => string.Join(", ", Parameters);

    /// <summary>The name with its parameters: <c>Sum(N=100, Label=a)</c>.</summary>
    public string Label => Parameters.Count == 0 ? Name : $"{Name}({ParameterText})";
}

/// <summary>One results file, or one BenchmarkDotNet artifacts folder: the benchmarks measured together.</summary>
public sealed record BenchmarkRun
{
    /// <summary>The file or folder it was read from.</summary>
    public required string Source { get; init; }

    public required RunFormat Format { get; init; }

    /// <summary>The capture's label, or BenchmarkDotNet's title (the class, or the classes).</summary>
    public string Title { get; init; } = "";

    public string? Commit { get; init; }

    /// <summary>When it ran, where the file says; else when the file was written.</summary>
    public DateTimeOffset? Time { get; init; }

    public MachineInfo Machine { get; init; } = MachineInfo.Unknown;
    public TimeStatistic TimeStatistic { get; init; }

    /// <summary>What else the file says about how it ran: pinning, rounds, a debugger attached.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public required IReadOnlyList<Benchmark> Benchmarks { get; init; }

    /// <summary>The benchmark with <paramref name="key"/>, or null.</summary>
    public Benchmark? Find(string key)
    {
        foreach (var b in Benchmarks)
            if (b.Key == key) return b;
        return null;
    }
}

/// <summary>A file Tempo could not read, and why, in words for the person who opened it.</summary>
public sealed class RunReadException(string message, Exception? inner = null) : Exception(message, inner);
