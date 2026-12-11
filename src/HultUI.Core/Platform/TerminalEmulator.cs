using System.Diagnostics;

namespace HultUI.Core.Platform;

/// <summary>
/// The desktop's terminal emulator on Linux and the BSDs: found, opened in a folder, or asked to
/// run a command where the person can see it.
///
/// <para><b>Why a table.</b> There is no system verb for "open a terminal here", and every terminal
/// spells "start in this folder" and "run this" its own way — <c>konsole --workdir D -e …</c>,
/// <c>gnome-terminal --working-directory=D -- …</c>, <c>kitty --directory D …</c>. The working directory
/// of the launch is not enough on its own: gnome-terminal and ptyxis hand the request to a running
/// server, which opens the window in a folder of its own choosing. So each known terminal gets its
/// own arguments, and one that is not known is given the working directory and nothing else.</para>
///
/// <para><b>Which one.</b> <see cref="Find"/> tries, in order: a program the app names (its own
/// setting); <c>$TERMINAL</c>; the terminal of the desktop the session runs (<c>$XDG_CURRENT_DESKTOP</c>:
/// Konsole on KDE, ptyxis, GNOME Console or gnome-terminal on GNOME, …); Debian's
/// <c>x-terminal-emulator</c>; then any known terminal on <c>PATH</c>.</para>
///
/// <para>Not for Windows or macOS, where an app names its terminal (Windows Terminal, Terminal.app)
/// itself: <see cref="Find"/> answers null there.</para>
/// </summary>
public sealed class TerminalEmulator
{
    /// <summary>How a known terminal takes a folder and a command.</summary>
    private sealed record Kind(Func<string, string[]> InDirectory, string[]? RunPrefix);

    // Verified against the installed program's --help: konsole, ghostty, gnome-terminal. The rest
    // from their documentation.
    private static readonly Dictionary<string, Kind> Known = new(StringComparer.Ordinal)
    {
        ["konsole"] = new(d => ["--workdir", d], ["-e"]),
        ["ptyxis"] = new(d => ["--new-window", "--working-directory=" + d], ["--"]),
        ["kgx"] = new(d => ["--working-directory=" + d], ["--"]),
        ["gnome-terminal"] = new(d => ["--working-directory=" + d], ["--"]),
        ["xfce4-terminal"] = new(d => ["--working-directory=" + d], ["-x"]),
        ["mate-terminal"] = new(d => ["--working-directory=" + d], ["-x"]),
        ["terminator"] = new(d => ["--working-directory=" + d], ["-x"]),
        ["ghostty"] = new(d => ["--working-directory=" + d], ["-e"]),
        ["kitty"] = new(d => ["--directory", d], []),
        ["alacritty"] = new(d => ["--working-directory", d], ["-e"]),
        ["foot"] = new(d => ["--working-directory=" + d], []),
        ["wezterm"] = new(d => ["start", "--cwd", d], ["--"]),
        // Both take the launch's working directory, and -e with the command's words after it
        // (Debian policy requires it of every x-terminal-emulator).
        ["x-terminal-emulator"] = new(_ => [], ["-e"]),
        ["xterm"] = new(_ => [], ["-e"]),
    };

    /// <summary>When nothing names one: any of these on PATH, in this order.</summary>
    private static readonly string[] Fallback =
    [
        "x-terminal-emulator", "konsole", "ptyxis", "kgx", "gnome-terminal", "xfce4-terminal",
        "mate-terminal", "ghostty", "kitty", "alacritty", "wezterm", "foot", "terminator", "xterm",
    ];

    private readonly Kind? _kind;

    private TerminalEmulator(string name, string program, Kind? kind)
    {
        Name = name;
        Program = program;
        _kind = kind;
    }

    /// <summary>The program's name (<c>konsole</c>), for showing which terminal "automatic" means.</summary>
    public string Name { get; }

    /// <summary>The full path of the program.</summary>
    public string Program { get; }

    /// <summary>Whether this terminal is known to take a command to run. One that is not (a program
    /// named in a setting or in <c>$TERMINAL</c> that HultUI does not know) can only be opened.</summary>
    public bool CanRun => _kind?.RunPrefix is not null;

    /// <summary>A new terminal window in <paramref name="directory"/>, its shell the person's own.</summary>
    public ProcessStartInfo Open(string directory) =>
        Start(directory, _kind?.InDirectory(directory) ?? []);

    /// <summary>A new terminal window in <paramref name="directory"/> running <paramref name="command"/>:
    /// the program and its arguments, each passed as it is. Null when this terminal is not known to
    /// take a command (<see cref="CanRun"/>).</summary>
    public ProcessStartInfo? Run(string directory, IReadOnlyList<string> command)
    {
        if (_kind?.RunPrefix is not { } prefix || command.Count == 0) return null;
        return Start(directory, [.. _kind.InDirectory(directory), .. prefix, .. command]);
    }

    /// <summary>A new terminal window in <paramref name="directory"/> that runs
    /// <paramref name="commandLine"/> — a line as the person typed it — and then stays open at the
    /// person's shell, as Windows' <c>cmd /k</c> does, so its output can be read. Null as for
    /// <see cref="Run"/>.</summary>
    public ProcessStartInfo? RunShellCommand(string directory, string commandLine) =>
        Run(directory, ShellCommand(commandLine, Environment.GetEnvironmentVariable("SHELL")));

    /// <summary>
    /// The argv that runs <paramref name="commandLine"/> and then becomes the person's shell. The line
    /// runs in that shell when it is one that takes <c>-c</c> the POSIX way (zsh, bash, …), so its
    /// syntax is what they typed it in; otherwise (fish, nu) in <c>/bin/sh</c>. A newline, not a
    /// <c>;</c>, separates it from the <c>exec</c>, so a line ending in <c>&amp;</c> or a comment still
    /// parses. The shell's path rides in as <c>$0</c> rather than in the script, so no quoting of it
    /// is needed.
    /// </summary>
    internal static string[] ShellCommand(string commandLine, string? shell)
    {
        if (string.IsNullOrWhiteSpace(shell) || !Path.IsPathRooted(shell)) shell = "/bin/sh";
        string runner = Path.GetFileName(shell) is "sh" or "bash" or "zsh" or "dash" or "ksh" or "mksh" or "ash" or "yash"
            ? shell
            : "/bin/sh";
        return [runner, "-c", commandLine + "\nexec \"$0\"", shell];
    }

    private ProcessStartInfo Start(string directory, string[] args)
    {
        var psi = new ProcessStartInfo(Program) { UseShellExecute = false, WorkingDirectory = directory };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        return psi;
    }

    /// <summary>The terminal to use: <paramref name="preferred"/> (a program name or path, from the
    /// app's settings) when it can be found, else the desktop's (see the class remarks). Null on
    /// Windows and macOS, and when no terminal is installed.</summary>
    public static TerminalEmulator? Find(string? preferred = null)
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) return null;
        return Find(preferred, Which, Environment.GetEnvironmentVariable("TERMINAL"),
            Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"));
    }

    internal static TerminalEmulator? Find(string? preferred, Func<string, string?> which, string? terminalEnv, string? desktop)
    {
        foreach (var name in Candidates(preferred, terminalEnv, desktop))
        {
            if (which(name) is not { } program) continue;
            var key = Path.GetFileName(program);
            // A symlink's name is what was asked for (x-terminal-emulator); the file it names may be
            // known by its own.
            Kind? kind = Known.GetValueOrDefault(Path.GetFileName(name)) ?? Known.GetValueOrDefault(key);
            return new TerminalEmulator(Path.GetFileName(name), program, kind);
        }
        return null;
    }

    private static IEnumerable<string> Candidates(string? preferred, string? terminalEnv, string? desktop)
    {
        if (!string.IsNullOrWhiteSpace(preferred)) yield return preferred.Trim();
        if (!string.IsNullOrWhiteSpace(terminalEnv)) yield return terminalEnv.Trim();
        foreach (var name in DesktopTerminals(desktop)) yield return name;
        foreach (var name in Fallback) yield return name;
    }

    /// <summary>The terminals each desktop ships, by its <c>$XDG_CURRENT_DESKTOP</c> names (a
    /// colon-separated list, <c>ubuntu:GNOME</c>).</summary>
    private static IEnumerable<string> DesktopTerminals(string? desktop)
    {
        foreach (var part in (desktop ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToUpperInvariant())
            {
                case "KDE": yield return "konsole"; break;
                // Fedora 41's is ptyxis; GNOME 42–46's GNOME Console; before that gnome-terminal.
                case "GNOME": yield return "ptyxis"; yield return "kgx"; yield return "gnome-terminal"; break;
                case "XFCE": yield return "xfce4-terminal"; break;
                case "MATE": yield return "mate-terminal"; break;
            }
        }
    }

    /// <summary>The full path of an executable <paramref name="name"/> on <c>PATH</c>, or of the
    /// path itself when it names one. Only absolute <c>PATH</c> entries count: an empty or relative
    /// one would run whatever sits in the current folder.</summary>
    internal static string? Which(string name)
    {
        if (name.Contains('/')) return IsExecutable(name) ? Path.GetFullPath(name) : null;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
        {
            if (!Path.IsPathRooted(dir)) continue;
            var candidate = Path.Combine(dir, name);
            if (IsExecutable(candidate)) return candidate;
        }
        return null;
    }

    private static bool IsExecutable(string path)
    {
        try
        {
            return !OperatingSystem.IsWindows() && File.Exists(path)
                && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch { return false; }
    }
}
