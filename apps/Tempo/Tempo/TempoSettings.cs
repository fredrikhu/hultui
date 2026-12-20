using System.Text.Json.Serialization;
using HultUI.Core.Storage;

namespace Tempo;

public sealed class TempoSettingsData
{
    /// <summary>The folder the Open dialogs start in: where the last files came from.</summary>
    public string? LastFolder { get; set; }

    /// <summary>The light theme instead of the dark one.</summary>
    public bool Light { get; set; }

    /// <summary>The runs list's width, as the splitter left it.</summary>
    public float SidebarWidth { get; set; } = 280;

    /// <summary>The details pane's width, as its splitter left it.</summary>
    public float DetailsWidth { get; set; } = 340;

    /// <summary>The compare threshold, in percent: a change smaller than this is not marked.</summary>
    public double ThresholdPercent { get; set; } = 10;

    /// <summary>Where the window was when Tempo last closed; null until it has closed once.</summary>
    public HultUI.Core.Platform.WindowPlacement? WindowPlacement { get; set; }

    public void Normalize()
    {
        SidebarWidth = float.IsFinite(SidebarWidth) ? Math.Clamp(SidebarWidth, TempoApp.SidebarMin, TempoApp.SidebarMax) : 280;
        DetailsWidth = float.IsFinite(DetailsWidth) ? Math.Clamp(DetailsWidth, TempoApp.DetailsMin, TempoApp.DetailsMax) : 340;
        if (!double.IsFinite(ThresholdPercent) || ThresholdPercent < 0 || ThresholdPercent > 100) ThresholdPercent = 10;
    }
}

/// <summary>
/// What Tempo remembers between runs: where files came from, the theme, the layout and the
/// threshold. Not the files themselves: Tempo opens what it is given (plan 23 §1.2).
/// </summary>
public sealed class TempoSettings
{
    private readonly JsonFile<TempoSettingsData> _file;

    public TempoSettings(string? settingsPath = null)
    {
        _file = new JsonFile<TempoSettingsData>(settingsPath ?? DefaultPath, TempoJsonContext.Default.TempoSettingsData);
        Data = _file.Load() ?? new TempoSettingsData();
        Data.Normalize();
    }

    public TempoSettingsData Data { get; }

    /// <summary>Best-effort, keeping the previous file as <c>settings.json.bak</c> (<see cref="JsonFile{T}"/>).</summary>
    public void Save() => _file.Save(Data);

    public static string DefaultPath => Path.Combine(AppFolders.Config("Tempo"), "settings.json");
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(TempoSettingsData))]
internal partial class TempoJsonContext : JsonSerializerContext;
