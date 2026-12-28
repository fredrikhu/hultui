using System.Text.Json.Serialization;
using HultUI.Core.Storage;

namespace Lattice;

public sealed class LatticeSettingsData
{
    /// <summary>The folder the Open dialogs start in: where the last solution came from.</summary>
    public string? LastFolder { get; set; }

    /// <summary>The light theme instead of the dark one.</summary>
    public bool Light { get; set; }

    /// <summary>The selection tree's width, as the splitter left it.</summary>
    public float SidebarWidth { get; set; } = 320;

    /// <summary>The details pane's width, as its splitter left it.</summary>
    public float DetailsWidth { get; set; } = 300;

    /// <summary>Jump instead of animating the diagram (plan 23 §6: an app option, not a system one).</summary>
    public bool ReducedMotion { get; set; }

    /// <summary>Where the window was when Lattice last closed; null until it has closed once.</summary>
    public HultUI.Core.Platform.WindowPlacement? WindowPlacement { get; set; }

    public void Normalize()
    {
        SidebarWidth = float.IsFinite(SidebarWidth) ? Math.Clamp(SidebarWidth, LatticeApp.SidebarMin, LatticeApp.SidebarMax) : 320;
        DetailsWidth = float.IsFinite(DetailsWidth) ? Math.Clamp(DetailsWidth, LatticeApp.DetailsMin, LatticeApp.DetailsMax) : 300;
    }
}

/// <summary>
/// What Lattice remembers between runs: where solutions came from, the theme and the layout. The
/// views saved per solution are <see cref="ViewStore"/>'s, in <see cref="ViewsFolder"/>.
/// </summary>
public sealed class LatticeSettings
{
    private readonly JsonFile<LatticeSettingsData> _file;

    public LatticeSettings(string? settingsPath = null)
    {
        _file = new JsonFile<LatticeSettingsData>(settingsPath ?? DefaultPath, LatticeJsonContext.Default.LatticeSettingsData);
        Data = _file.Load() ?? new LatticeSettingsData();
        Data.Normalize();
    }

    public LatticeSettingsData Data { get; }

    /// <summary>Where the views saved per solution go: a <c>views</c> folder beside the settings.</summary>
    public string ViewsFolder => Path.Combine(Path.GetDirectoryName(_file.Path)!, "views");

    /// <summary>Best-effort, keeping the previous file as <c>settings.json.bak</c> (<see cref="JsonFile{T}"/>).</summary>
    public void Save() => _file.Save(Data);

    public static string DefaultPath => Path.Combine(AppFolders.Config("Lattice"), "settings.json");
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LatticeSettingsData))]
internal partial class LatticeJsonContext : JsonSerializerContext;
