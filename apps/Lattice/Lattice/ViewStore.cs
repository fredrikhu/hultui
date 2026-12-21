using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using HultUI.Core.Storage;
using Lattice.Core.Views;

namespace Lattice;

/// <summary>
/// The views saved for each solution (plan 23 §1.1): one file per solution, project or folder
/// opened, named by a hash of its full path, in a <c>views</c> folder beside the settings. Each
/// holds the view it was left in and the views saved by name. Best-effort, as the settings are.
/// </summary>
internal sealed class ViewStore(string folder)
{
    public string Folder { get; } = folder;

    /// <summary>The views saved for <paramref name="source"/>, or an empty set of them.</summary>
    public SolutionViews Load(string source)
    {
        var views = File(source).Load();
        // A hash that collides names another solution's file: it is not this one's.
        return views is not null && SameSource(views.Source, source) ? views : new SolutionViews { Source = source };
    }

    public void Save(SolutionViews views) => File(views.Source).Save(views);

    private JsonFile<SolutionViews> File(string source) =>
        new(Path.Combine(Folder, Name(source) + ".json"), ViewStoreJsonContext.Default.SolutionViews);

    /// <summary>The file name for a source: the first 16 bytes of the SHA-256 of its full path, as
    /// the file system compares paths (without case on Windows and macOS).</summary>
    internal static string Name(string source) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normal(source))))[..32];

    private static bool SameSource(string a, string b) => Normal(a) == Normal(b);

    private static string Normal(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return OperatingSystem.IsLinux() ? full : full.ToUpperInvariant();
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SolutionViews))]
internal partial class ViewStoreJsonContext : JsonSerializerContext;
