namespace HultUI.Core.Platform;

/// <summary>
/// Where a freedesktop.org desktop keeps its data and settings: the XDG base directories and the
/// desktop the session runs. Read from the environment (<see cref="FromProcess"/>), or made by a test
/// that points every directory at a temporary folder.
/// </summary>
/// <param name="DataHome"><c>$XDG_DATA_HOME</c>, <c>~/.local/share</c> by default.</param>
/// <param name="DataDirs"><c>$XDG_DATA_DIRS</c>, most important first; <c>/usr/local/share</c> and
/// <c>/usr/share</c> by default.</param>
/// <param name="ConfigHome"><c>$XDG_CONFIG_HOME</c>, <c>~/.config</c> by default.</param>
/// <param name="ConfigDirs"><c>$XDG_CONFIG_DIRS</c>, most important first; <c>/etc/xdg</c> by default.</param>
/// <param name="Desktops"><c>$XDG_CURRENT_DESKTOP</c> split at its colons (<c>ubuntu:GNOME</c> is two),
/// empty when it is not set.</param>
public sealed record XdgEnvironment(
    string DataHome,
    IReadOnlyList<string> DataDirs,
    string ConfigHome,
    IReadOnlyList<string> ConfigDirs,
    IReadOnlyList<string> Desktops)
{
    /// <summary>This process's: the variables, or the specification's defaults for those unset.
    /// A relative path in one is ignored, as the specification says.</summary>
    public static XdgEnvironment FromProcess()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new XdgEnvironment(
            Single("XDG_DATA_HOME") ?? Path.Combine(home, ".local", "share"),
            List("XDG_DATA_DIRS", ["/usr/local/share", "/usr/share"]),
            Single("XDG_CONFIG_HOME") ?? Path.Combine(home, ".config"),
            List("XDG_CONFIG_DIRS", ["/etc/xdg"]),
            (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "")
                .Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>Every data directory, most important first: <see cref="DataHome"/>, then
    /// <see cref="DataDirs"/>.</summary>
    public IEnumerable<string> AllDataDirs => DataDirs.Prepend(DataHome);

    private static string? Single(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value && Path.IsPathRooted(value) ? value : null;

    private static string[] List(string name, string[] fallback)
    {
        var dirs = (Environment.GetEnvironmentVariable(name) ?? "")
            .Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathRooted).ToArray();
        return dirs.Length > 0 ? dirs : fallback;
    }
}
