using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PerfSuite;

namespace HultUI.Samples.PerfSuite.Tests;

/// <summary>
/// The counts the gate compares with, <c>counts.json</c> beside this file: a line a scenario, in the
/// suite's order, so a diff reads as the list of what changed. With <see cref="UpdateVariable"/> set
/// to 1 it is written when the tests are done; scenarios that did not run keep their lines.
/// </summary>
public sealed class CountsFile : IDisposable
{
    public const string UpdateVariable = "HULTUI_UPDATE_COUNTS";
    public const string Name = "counts.json";
    /// <summary>The processors the counts are recorded with, which <c>counts.runsettings</c> tells the
    /// test process it has.</summary>
    public const int Processors = 4;

    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly Dictionary<string, Counts> _recorded = [];
    private bool _changed;

    public CountsFile()
    {
        _path = Path.Combine(Path.GetDirectoryName(ThisFile())!, Name);
        if (!File.Exists(_path)) return;
        using var json = JsonDocument.Parse(File.ReadAllBytes(_path));
        Runtime = json.RootElement.GetProperty("runtime").GetString()!;
        foreach (var scenario in json.RootElement.GetProperty("scenarios").EnumerateObject())
            _recorded[scenario.Name] = scenario.Value.Deserialize<Counts>(s_json)!;

        static string ThisFile([CallerFilePath] string path = "") => path;
    }

    public bool Updating { get; } = Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    /// <summary>The .NET the counts were recorded on. An update of it can change what its own code allocates.</summary>
    public string Runtime { get; } = "";

    internal IReadOnlyDictionary<string, Counts> Recorded => _recorded;

    internal void Record(string scenario, Counts counts)
    {
        _changed |= _recorded.GetValueOrDefault(scenario) != counts;
        _recorded[scenario] = counts;
    }

    public void Dispose()
    {
        if (!Updating) return;
        var lines = PerformanceGateTests.Gated.Select(s => s.Name).Where(_recorded.ContainsKey)
            .Select(name => $"    {JsonSerializer.Serialize(name, s_json)}: {JsonSerializer.Serialize(_recorded[name], s_json)}").ToList();
        if (!_changed && lines.Count == _recorded.Count) return;
        var text = new StringBuilder()
            .Append("{\n  \"runtime\": \"").Append(Environment.Version).Append("\",\n")
            .Append("  \"steps\": ").Append(Runner.CountedSteps).Append(",\n  \"scenarios\": {\n")
            .AppendJoin(",\n", lines).Append("\n  }\n}\n");
        File.WriteAllText(_path, text.ToString());
    }
}
