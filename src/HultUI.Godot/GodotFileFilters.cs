using HultUI.Core.Platform;

namespace HultUI.Godot;

/// <summary>HultUI's file filters and paths as Godot's file dialogs have them.</summary>
internal static class GodotFileFilters
{
    /// <summary>"png;jpg" called Pictures is <c>*.png,*.jpg;Pictures</c> to Godot.</summary>
    public static string[] ToGodot(IReadOnlyList<FileDialogFilter>? filters)
    {
        if (filters is null) return [];
        var all = new List<string>(filters.Count);
        foreach (var filter in filters)
        {
            // Godot parts the patterns from the label at the first semicolon, and has no way to write one.
            string label = filter.Label.Replace(';', ',');
            var patterns = filter.Pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p == "*" ? "*" : $"*.{p}");
            string joined = string.Join(',', patterns);
            if (joined.Length > 0) all.Add($"{joined};{label}");
        }
        return [.. all];
    }

    /// <summary>Godot writes every path with forward slashes; .NET's own way for the system otherwise.</summary>
    public static string ToSystem(string path) =>
        Path.DirectorySeparatorChar == '/' ? path : path.Replace('/', Path.DirectorySeparatorChar);
}
