using System.Diagnostics;
using System.Globalization;
using System.Text;
using HultUI.Core.Localization;

namespace HultUI.Core.Platform;

/// <summary>
/// An application's <c>.desktop</c> file, by the freedesktop.org Desktop Entry specification: its
/// name, the types it opens, and the command line that opens files with it.
/// </summary>
public sealed class DesktopEntry
{
    /// <summary>The desktop file id: its path under an <c>applications</c> folder with each <c>/</c>
    /// made <c>-</c> (<c>kde4/okular.desktop</c> is <c>kde4-okular.desktop</c>).</summary>
    public string Id { get; }

    /// <summary>Where the file is.</summary>
    public string FilePath { get; }

    /// <summary>The name to show, in the person's language when the file has it.</summary>
    public string Name { get; private set; } = "";

    /// <summary>The <c>Exec</c> line as written (after the file's own escapes).</summary>
    public string Exec { get; private set; } = "";

    /// <summary>The icon's name or path, or null.</summary>
    public string? Icon { get; private set; }

    /// <summary>The MIME types it says it opens.</summary>
    public IReadOnlyList<string> MimeTypes { get; private set; } = [];

    /// <summary>Whether it runs in a terminal (<c>Terminal=true</c>).</summary>
    public bool Terminal { get; private set; }

    /// <summary><c>NoDisplay=true</c>: installed, but not for menus — a helper, or a handler that only
    /// another program starts.</summary>
    public bool NoDisplay { get; private set; }

    /// <summary>The folder it wants to run in (<c>Path</c>), or null.</summary>
    public string? WorkingDirectory { get; private set; }

    /// <summary>KDE's <c>InitialPreference</c>: among programs for one type and no choice made, the
    /// higher goes first. 0 when not set.</summary>
    public int InitialPreference { get; private set; }

    internal bool Hidden { get; private set; }
    internal string Type { get; private set; } = "";
    internal string? TryExec { get; private set; }
    internal IReadOnlyList<string> OnlyShowIn { get; private set; } = [];
    internal IReadOnlyList<string> NotShowIn { get; private set; } = [];

    private DesktopEntry(string id, string path)
    {
        Id = id;
        FilePath = path;
    }

    /// <summary>The id without <c>.desktop</c>: what a compositor knows the program by, for its
    /// launch feedback (<c>Window.RequestActivationToken</c>).</summary>
    public string AppId => Id.EndsWith(".desktop", StringComparison.Ordinal) ? Id[..^".desktop".Length] : Id;

    /// <summary>Whether it is shown on a desktop of these names (<c>OnlyShowIn</c>, <c>NotShowIn</c>).</summary>
    public bool ShowsIn(IReadOnlyList<string> desktops)
    {
        bool Any(IReadOnlyList<string> list) => desktops.Any(d => list.Contains(d, StringComparer.OrdinalIgnoreCase));
        if (OnlyShowIn.Count > 0 && !Any(OnlyShowIn)) return false;
        return !Any(NotShowIn);
    }

    // ── Reading ──────────────────────────────────────────────────────────

    /// <summary>Reads the <c>[Desktop Entry]</c> group of the file at <paramref name="path"/>, naming it
    /// in <paramref name="locale"/> (a POSIX locale, <c>sv_SE.UTF-8</c>) when it has a name for it.
    /// Null when it cannot be read or has no such group.</summary>
    public static DesktopEntry? Load(string path, string id, string? locale = null)
    {
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return Parse(text, path, id, locale);
    }

    internal static DesktopEntry? Parse(string text, string path, string id, string? locale)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        bool inGroup = false, found = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[')
            {
                // The first group is the entry; the actions' groups after it are not.
                if (found && inGroup) break;
                inGroup = line.Trim() == "[Desktop Entry]";
                found |= inGroup;
                continue;
            }
            if (!inGroup) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            keys.TryAdd(line[..eq].Trim(), line[(eq + 1)..].Trim());
        }
        if (!found) return null;

        string? Get(string key) => keys.TryGetValue(key, out var v) ? Unescape(v) : null;
        bool Bool(string key) => string.Equals(Get(key), "true", StringComparison.Ordinal);
        IReadOnlyList<string> List(string key) => keys.TryGetValue(key, out var v) ? SplitList(v) : [];

        var entry = new DesktopEntry(id, path)
        {
            Type = Get("Type") ?? "",
            Name = Localized(keys, "Name", locale) ?? Path.GetFileNameWithoutExtension(path),
            Exec = Get("Exec") ?? "",
            Icon = Get("Icon"),
            TryExec = Get("TryExec"),
            MimeTypes = List("MimeType"),
            Terminal = Bool("Terminal"),
            NoDisplay = Bool("NoDisplay"),
            Hidden = Bool("Hidden"),
            WorkingDirectory = Get("Path") is { Length: > 0 } dir ? dir : null,
            OnlyShowIn = List("OnlyShowIn"),
            NotShowIn = List("NotShowIn"),
            InitialPreference = int.TryParse(Get("InitialPreference"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pref) ? pref : 0,
        };
        return entry;
    }

    /// <summary>A localized key's value, by the specification's order: <c>lang_COUNTRY@MODIFIER</c>,
    /// <c>lang_COUNTRY</c>, <c>lang@MODIFIER</c>, <c>lang</c>, then the key itself.</summary>
    private static string? Localized(Dictionary<string, string> keys, string key, string? locale)
    {
        foreach (var variant in LocaleVariants(locale))
            if (keys.TryGetValue($"{key}[{variant}]", out var v)) return Unescape(v);
        return keys.TryGetValue(key, out var plain) ? Unescape(plain) : null;
    }

    internal static IEnumerable<string> LocaleVariants(string? locale)
    {
        if (string.IsNullOrEmpty(locale) || locale is "C" or "POSIX") yield break;
        string? modifier = null;
        int at = locale.IndexOf('@');
        if (at >= 0) { modifier = locale[(at + 1)..]; locale = locale[..at]; }
        int dot = locale.IndexOf('.');
        if (dot >= 0) locale = locale[..dot];
        int us = locale.IndexOf('_');
        string lang = us >= 0 ? locale[..us] : locale;
        string? country = us >= 0 ? locale[(us + 1)..] : null;
        if (country is not null && modifier is not null) yield return $"{lang}_{country}@{modifier}";
        if (country is not null) yield return $"{lang}_{country}";
        if (modifier is not null) yield return $"{lang}@{modifier}";
        yield return lang;
    }

    /// <summary>The person's locale for messages: <c>LC_ALL</c>, <c>LC_MESSAGES</c>, then <c>LANG</c>.</summary>
    public static string? ProcessLocale() =>
        new[] { "LC_ALL", "LC_MESSAGES", "LANG" }
            .Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrEmpty(v));

    /// <summary>A string value's escapes: <c>\s</c>, <c>\n</c>, <c>\t</c>, <c>\r</c> and <c>\\</c>.</summary>
    internal static string Unescape(string value)
    {
        if (!value.Contains('\\')) return value;
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 >= value.Length) { sb.Append(value[i]); continue; }
            char next = value[++i];
            switch (next)
            {
                case 's': sb.Append(' '); break;
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case '\\': sb.Append('\\'); break;
                default: sb.Append('\\').Append(next); break;   // not an escape: kept as written
            }
        }
        return sb.ToString();
    }

    /// <summary>A list value: <c>;</c>-separated, <c>\;</c> a semicolon in an item.</summary>
    internal static IReadOnlyList<string> SplitList(string value)
    {
        var items = new List<string>();
        var sb = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length && value[i + 1] == ';') { sb.Append(';'); i++; continue; }
            if (value[i] == ';')
            {
                if (sb.Length > 0) items.Add(Unescape(sb.ToString().Trim()));
                sb.Clear();
                continue;
            }
            sb.Append(value[i]);
        }
        if (sb.ToString().Trim() is { Length: > 0 } last) items.Add(Unescape(last));
        return items;
    }

    // ── Running ──────────────────────────────────────────────────────────

    /// <summary>
    /// The command lines that open <paramref name="paths"/> with this program, program first. A
    /// program that takes a list (<c>%F</c>, <c>%U</c>) gets one command for all of them; one that
    /// takes a single file (<c>%f</c>, <c>%u</c>) one command each; one that takes no files one
    /// command that opens none. A local path is given as it is for <c>%u</c> too, which the
    /// specification allows and which every program understands, where not every one decodes a
    /// <c>file://</c> URL. Empty when the <c>Exec</c> line cannot be read.
    /// </summary>
    public IReadOnlyList<string[]> CommandLines(IReadOnlyList<string> paths)
    {
        if (SplitExec(Exec) is not { Count: > 0 } words) return [];
        bool list = words.Any(w => w is "%F" or "%U");
        bool single = !list && words.Any(w => w.Contains("%f") || w.Contains("%u"));
        if (single && paths.Count > 1) return paths.Select(p => Expand(words, [p])).Where(c => c.Length > 0).ToList();
        var command = Expand(words, paths);
        return command.Length > 0 ? [command] : [];
    }

    private string[] Expand(List<string> words, IReadOnlyList<string> paths)
    {
        var args = new List<string>();
        foreach (var word in words)
        {
            switch (word)
            {
                case "%F" or "%U": args.AddRange(paths); continue;
                case "%f" or "%u": if (paths.Count > 0) args.Add(paths[0]); continue;
                case "%i": if (!string.IsNullOrEmpty(Icon)) { args.Add("--icon"); args.Add(Icon); } continue;
            }
            // A code inside a word (--file=%f) stands for one file; the rest are written out.
            var sb = new StringBuilder();
            bool dropWord = false;
            for (int i = 0; i < word.Length; i++)
            {
                if (word[i] != '%' || i + 1 >= word.Length) { sb.Append(word[i]); continue; }
                switch (word[++i])
                {
                    case '%': sb.Append('%'); break;
                    case 'f' or 'u' or 'F' or 'U':
                        if (paths.Count > 0) sb.Append(paths[0]); else dropWord = true;
                        break;
                    case 'c': sb.Append(Name); break;
                    case 'k': sb.Append(FilePath); break;
                    default: break;      // %d %D %n %N %v %m: deprecated, and removed
                }
            }
            if (!dropWord && (sb.Length > 0 || word.Length == 0)) args.Add(sb.ToString());
        }
        return [.. args];
    }

    /// <summary>The <c>Exec</c> line's words, by the specification's quoting: a double-quoted word may
    /// hold spaces, and in it a backslash escapes <c>"</c>, <c>`</c>, <c>$</c> and <c>\</c>. Null when a
    /// quote is never closed.</summary>
    internal static List<string>? SplitExec(string exec)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        bool inWord = false, quoted = false;
        for (int i = 0; i < exec.Length; i++)
        {
            char c = exec[i];
            if (quoted)
            {
                if (c == '\\' && i + 1 < exec.Length && exec[i + 1] is '"' or '`' or '$' or '\\') { sb.Append(exec[++i]); continue; }
                if (c == '"') { quoted = false; continue; }
                sb.Append(c);
                continue;
            }
            if (c is ' ' or '\t')
            {
                if (inWord) { words.Add(sb.ToString()); sb.Clear(); inWord = false; }
                continue;
            }
            inWord = true;
            if (c == '"') { quoted = true; continue; }
            sb.Append(c);
        }
        if (quoted) return null;
        if (inWord) words.Add(sb.ToString());
        return words;
    }

    /// <summary>
    /// Opens <paramref name="paths"/> with this program: each of <see cref="CommandLines"/> started
    /// on its own, in <see cref="WorkingDirectory"/> or else the first path's folder, inside the
    /// desktop's terminal for a <see cref="Terminal"/> program. <paramref name="activationToken"/>
    /// (<c>Window.RequestActivationToken</c>) lets its window come to the front. Null when it
    /// started, else why not, in words for the person.
    /// </summary>
    public string? Launch(IReadOnlyList<string> paths, string? activationToken = null)
    {
        var commands = CommandLines(paths);
        if (commands.Count == 0) return HultUIStrings.Current.ProgramHasNoCommand(Name);
        string? dir = WorkingDirectory is { } wd && System.IO.Directory.Exists(wd) ? wd
            : paths.Count > 0 ? (System.IO.Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0])) : null;
        // An address (https://…) has no folder of its own; a folder that has gone would fail the start.
        if (dir is null || !System.IO.Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        TerminalEmulator? terminal = null;
        if (Terminal && (terminal = TerminalEmulator.Find()) is not { CanRun: true })
            return HultUIStrings.Current.ProgramNeedsTerminal(Name);
        foreach (var command in commands)
        {
            ProcessStartInfo psi;
            if (terminal is not null) psi = terminal.Run(dir, command)!;
            else
            {
                psi = new ProcessStartInfo(command[0]) { UseShellExecute = false, WorkingDirectory = dir };
                foreach (var arg in command.Skip(1)) psi.ArgumentList.Add(arg);
            }
            ActivationTokenEnvironment(psi.Environment, activationToken);
            try { using var _ = Process.Start(psi); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                return HultUIStrings.Current.ProgramNotStarted(Name, e.Message);
            }
        }
        return null;
    }

    // HultUI.ActivationTokens lives above this assembly; these are its names.
    internal static void ActivationTokenEnvironment(IDictionary<string, string?> env, string? token)
    {
        foreach (var name in (ReadOnlySpan<string>)["XDG_ACTIVATION_TOKEN", "DESKTOP_STARTUP_ID"])
        {
            if (token is null) env.Remove(name);
            else env[name] = token;
        }
    }

    public override string ToString() => $"{Name} ({Id})";
}
