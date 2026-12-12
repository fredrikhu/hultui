namespace HultUI.Core.Platform;

/// <summary>
/// The applications installed on a freedesktop.org desktop and which of them open what: the
/// <c>.desktop</c> files in each data directory's <c>applications</c> folder, and the choices in
/// the <c>mimeapps.list</c> files (the Associations specification). What a file manager's "Open
/// with" offers.
///
/// <para><b>Order.</b> For a type, the person's default first (<c>[Default Applications]</c>, in
/// the most important list that names one that is installed), then the programs a list adds for it
/// (<c>[Added Associations]</c>), then those whose own <c>MimeType</c> names it, by
/// <c>InitialPreference</c> and then name. A program a list takes away (<c>[Removed
/// Associations]</c>) is not offered unless a more important list adds it again. After a type's own
/// programs come those for what it is a kind of (<see cref="MimeDatabase.Ancestors"/>): a text
/// editor for C#. Nothing is offered for <see cref="MimeDatabase.OctetStream"/> as an ancestor: every
/// type is one, and a program that opens any data is not a choice for a particular file.</para>
///
/// <para><b>Lists, most important first:</b> for each of the config home, the config dirs, the data
/// home's <c>applications</c> and the data dirs' <c>applications</c>, the desktop's own
/// (<c>kde-mimeapps.list</c>) and then the shared <c>mimeapps.list</c>.</para>
///
/// <para>Not for Windows or macOS: <see cref="Current"/> is null there.</para>
/// </summary>
public sealed class DesktopApps
{
    private readonly XdgEnvironment _env;
    private Func<string, string?> _which = TerminalEmulator.Which;
    private readonly Dictionary<string, DesktopEntry> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DesktopEntry>> _declared = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MimeAppsList> _lists = [];

    /// <summary>The MIME database these apps' types are read with.</summary>
    public MimeDatabase Mime { get; }

    /// <summary>The folders these apps were read from, and where <see cref="MakeDefault"/> writes.</summary>
    public XdgEnvironment Environment => _env;

    private DesktopApps(XdgEnvironment env, MimeDatabase mime)
    {
        _env = env;
        Mime = mime;
    }

    /// <summary>Reads everything in <paramref name="env"/>. <paramref name="which"/> resolves a
    /// <c>TryExec</c> program (null: <c>PATH</c>); <paramref name="locale"/> picks the names.</summary>
    public static DesktopApps Load(XdgEnvironment env, string? locale = null, Func<string, string?>? which = null)
    {
        which ??= TerminalEmulator.Which;
        var apps = new DesktopApps(env, MimeDatabase.Load(env)) { _which = which };

        // The first file with an id wins: the data home's own copy hides the system's.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dataDir in env.AllDataDirs)
        {
            var root = Path.Combine(dataDir, "applications");
            foreach (var file in DesktopFiles(root))
            {
                var id = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '-');
                if (!seen.Add(id)) continue;
                if (DesktopEntry.Load(file, id, locale) is not { } entry) continue;
                // Hidden=true is "deleted": the id stays taken, so the system's copy stays hidden too.
                if (entry.Hidden || entry.Type != "Application" || entry.Exec.Length == 0) continue;
                if (entry.TryExec is { Length: > 0 } tryExec && which(tryExec) is null) continue;
                apps._byId[id] = entry;
                foreach (var type in entry.MimeTypes.Select(apps.Mime.Canonical).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!apps._declared.TryGetValue(type, out var list)) apps._declared[type] = list = [];
                    list.Add(entry);
                }
            }
        }

        foreach (var path in ListFiles(env))
            if (MimeAppsList.Load(path, apps.Mime) is { } list) apps._lists.Add(list);
        return apps;
    }

    /// <summary>The <c>mimeapps.list</c> files, most important first (see the class remarks).</summary>
    internal static IEnumerable<string> ListFiles(XdgEnvironment env)
    {
        var dirs = new List<string> { env.ConfigHome };
        dirs.AddRange(env.ConfigDirs);
        dirs.AddRange(env.AllDataDirs.Select(d => Path.Combine(d, "applications")));
        foreach (var dir in dirs)
        {
            foreach (var desktop in env.Desktops)
                yield return Path.Combine(dir, desktop.ToLowerInvariant() + "-mimeapps.list");
            yield return Path.Combine(dir, "mimeapps.list");
        }
    }

    /// <summary>The installed application with this desktop file id, or null.</summary>
    public DesktopEntry? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The program that opens <paramref name="type"/> when nothing else is said, or null when
    /// none is installed: the person's default, else the first in <see cref="For"/>'s order.</summary>
    public DesktopEntry? Default(string type) => For(type).FirstOrDefault();

    /// <summary>The programs for <paramref name="type"/>, the default first (see the class remarks).
    /// Those that should not show on this desktop, and helpers (<c>NoDisplay</c>), are left out
    /// unless chosen as the default.</summary>
    public IReadOnlyList<DesktopEntry> For(string type)
    {
        type = Mime.Canonical(type);
        var result = new List<DesktopEntry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        void Add(DesktopEntry e)
        {
            if (ids.Add(e.Id)) result.Add(e);
        }

        if (ChosenDefault(type) is { } chosen) Add(chosen);
        foreach (var t in new[] { type }.Concat(Mime.Ancestors(type)))
        {
            if (t.Equals(MimeDatabase.OctetStream, StringComparison.OrdinalIgnoreCase) && t != type) continue;
            foreach (var e in Associated(t))
                if (!e.NoDisplay && e.ShowsIn(_env.Desktops)) Add(e);
        }
        return result;
    }

    /// <summary>The programs that open every one of <paramref name="paths"/>, in the order the first's
    /// type gives them; the first is the one that opens them all when nothing else is said, when
    /// there is one. Empty when the files have no program in common.</summary>
    public IReadOnlyList<DesktopEntry> ForFiles(IReadOnlyList<string> paths)
    {
        var types = paths.Select(Mime.TypeOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (types.Count == 0) return [];
        IEnumerable<DesktopEntry> common = For(types[0]);
        foreach (var other in types.Skip(1))
        {
            var ids = For(other).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            common = common.Where(e => ids.Contains(e.Id));
        }
        return common.ToList();
    }

    /// <summary>Whether <paramref name="id"/> is what opens every one of <paramref name="types"/>
    /// when nothing else is said.</summary>
    public bool IsDefault(string id, IEnumerable<string> types) =>
        types.All(t => Default(t)?.Id == id);

    /// <summary>
    /// Makes <paramref name="id"/> the default for <paramref name="types"/>, for this person: in the
    /// config home's <c>mimeapps.list</c> (made when there is none), and in each desktop's own list
    /// there, which would otherwise outrank it. Each type's default and its added programs get it
    /// first, the programs named before it kept after it as fallbacks, and a list that took it away
    /// for the type no longer does. What the desktop's own settings write, so they show the choice
    /// and can undo it. Answers null when every type is now the program's (read back from the files),
    /// else why not.
    ///
    /// <para>A desktop notices the change itself: Plasma and GLib both watch these files. The
    /// <see cref="DesktopApps"/> this is called on still has what was there before; read them again
    /// (<see cref="Current"/> does, when the file's time moves).</para>
    /// </summary>
    public string? MakeDefault(string id, IReadOnlyList<string> types)
    {
        if (Find(id) is null) return $"{id} is not installed";
        if (Rewrite(text => WithDefault(text, id, types)) is { } failed) return failed;
        var reread = Load(_env, null, _which);
        var missed = types.Where(t => reread.Default(t)?.Id != id).ToList();
        return missed.Count == 0 ? null
            : $"Another setting still chooses a different program for {string.Join(", ", missed)}";
    }

    /// <summary>
    /// Undoes <see cref="MakeDefault"/>: takes <paramref name="id"/> out of the defaults and the added
    /// programs for <paramref name="types"/> in the same lists, so that what was chosen before it,
    /// which <see cref="MakeDefault"/> kept after it, is the choice again, or else the desktop's own
    /// order. Answers null when <paramref name="id"/> no longer opens any of the types by choice
    /// (read back from the files), else why not; a system-wide list may still choose it, and the
    /// person's own lists cannot change that.
    /// </summary>
    public string? RemoveDefault(string id, IReadOnlyList<string> types)
    {
        if (Rewrite(text => WithoutDefault(text, id, types)) is { } failed) return failed;
        var reread = Load(_env, null, _which);
        var still = types.Where(t => reread.ChosenDefault(reread.Mime.Canonical(t))?.Id == id).ToList();
        return still.Count == 0 ? null
            : $"A setting for everyone on this computer still chooses it for {string.Join(", ", still)}";
    }

    /// <summary>Applies <paramref name="change"/> to the config home's <c>mimeapps.list</c> (made when
    /// there is none) and to each desktop's own list there that exists. Null when saved, else why not.</summary>
    private string? Rewrite(Func<string, string> change)
    {
        var files = _env.Desktops
            .Select(d => Path.Combine(_env.ConfigHome, d.ToLowerInvariant() + "-mimeapps.list"))
            .Where(File.Exists)
            .Append(Path.Combine(_env.ConfigHome, "mimeapps.list"));
        try
        {
            foreach (var file in files)
            {
                var before = File.Exists(file) ? File.ReadAllText(file) : "";
                var after = change(before);
                if (after == before) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                // Whole or not at all: a half-written list loses every choice in it.
                var temp = file + ".hultui-new";
                File.WriteAllText(temp, after);
                File.Move(temp, file, overwrite: true);
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't save the choice: {e.Message}";
        }
    }

    /// <summary>A <c>mimeapps.list</c>'s text without <paramref name="id"/> for each of
    /// <paramref name="types"/> in <c>[Default Applications]</c> and <c>[Added Associations]</c>; a
    /// key it was the only program of goes. Everything else is kept as written, and a text that does
    /// not name it comes back as it was.</summary>
    internal static string WithoutDefault(string text, string id, IReadOnlyList<string> types)
    {
        if (text.Length == 0) return text;
        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
        var wanted = new HashSet<string>(types, StringComparer.Ordinal);
        bool changed = false, inGroup = false;
        for (int i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('['))
            {
                inGroup = trimmed is "[Default Applications]" or "[Added Associations]";
                continue;
            }
            int eq = lines[i].IndexOf('=');
            if (!inGroup || eq <= 0 || !wanted.Contains(lines[i][..eq].Trim())) continue;
            var ids = DesktopEntry.SplitList(lines[i][(eq + 1)..]).ToList();
            if (!ids.Remove(id)) continue;
            while (ids.Remove(id)) { }
            changed = true;
            if (ids.Count > 0) lines[i] = $"{lines[i][..eq]}={string.Join(";", ids)};";
            else lines.RemoveAt(i--);
        }
        return changed ? string.Join("\n", lines) + "\n" : text;
    }

    /// <summary>A <c>mimeapps.list</c>'s text with <paramref name="id"/> first for each of
    /// <paramref name="types"/> in <c>[Default Applications]</c> and <c>[Added Associations]</c>, and
    /// out of <c>[Removed Associations]</c>. Everything else — other types, other groups, comments,
    /// order — is kept as written.</summary>
    internal static string WithDefault(string text, string id, IReadOnlyList<string> types)
    {
        var lines = text.Length == 0 ? new List<string>() : text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();

        // Where a group's lines end (the next header, or the end), and where its header is.
        (int Header, int End) Group(string name)
        {
            int header = lines.FindIndex(l => l.Trim() == name);
            if (header < 0)
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add(name);
                return (lines.Count - 1, lines.Count);
            }
            int end = header + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
            // New keys go after the group's last key, not after the blank line that ends it.
            while (end > header + 1 && lines[end - 1].Trim().Length == 0) end--;
            return (header, end);
        }

        int KeyLine(int header, int end, string type)
        {
            for (int i = header + 1; i < end; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i][..eq].Trim() == type) return i;
            }
            return -1;
        }

        foreach (var group in new[] { "[Default Applications]", "[Added Associations]" })
            foreach (var type in types)
            {
                var (header, end) = Group(group);
                int at = KeyLine(header, end, type);
                var rest = at < 0 ? [] : DesktopEntry.SplitList(lines[at][(lines[at].IndexOf('=') + 1)..]).Where(x => x != id);
                var line = $"{type}={string.Join(";", rest.Prepend(id))};";
                if (at >= 0) lines[at] = line;
                else lines.Insert(end, line);
            }

        int removed = lines.FindIndex(l => l.Trim() == "[Removed Associations]");
        if (removed >= 0)
        {
            var (header, end) = Group("[Removed Associations]");
            foreach (var type in types)
            {
                int at = KeyLine(header, end, type);
                if (at < 0) continue;
                var kept = DesktopEntry.SplitList(lines[at][(lines[at].IndexOf('=') + 1)..]).Where(x => x != id).ToList();
                if (kept.Count > 0) lines[at] = $"{type}={string.Join(";", kept)};";
                else { lines.RemoveAt(at); end--; }
            }
        }
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>The first default the lists name for <paramref name="type"/> that is installed.</summary>
    private DesktopEntry? ChosenDefault(string type)
    {
        foreach (var list in _lists)
            if (list.Defaults.TryGetValue(type, out var ids))
                foreach (var id in ids)
                    if (_byId.GetValueOrDefault(id) is { } e) return e;
        return null;
    }

    /// <summary>The programs associated with exactly <paramref name="type"/>: the lists' additions,
    /// then the programs that declare it, less what a list takes away.</summary>
    private IEnumerable<DesktopEntry> Associated(string type)
    {
        var removed = new HashSet<string>(StringComparer.Ordinal);
        var added = new List<DesktopEntry>();
        foreach (var list in _lists)
        {
            // A list's additions beat the removals of the lists below it, not of those above.
            if (list.Added.TryGetValue(type, out var ids))
                foreach (var id in ids)
                    if (!removed.Contains(id) && _byId.GetValueOrDefault(id) is { } e) added.Add(e);
            if (list.Removed.TryGetValue(type, out var gone))
                foreach (var id in gone)
                    if (!added.Any(e => e.Id == id)) removed.Add(id);
        }
        foreach (var e in added) yield return e;
        if (!_declared.TryGetValue(type, out var declared)) yield break;
        foreach (var e in declared.Where(e => !removed.Contains(e.Id))
                     .OrderByDescending(e => e.InitialPreference)
                     .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
            yield return e;
    }

    private static IEnumerable<string> DesktopFiles(string root)
    {
        if (!Directory.Exists(root)) return [];
        try
        {
            return Directory.EnumerateFiles(root, "*.desktop", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = 0,
            }).Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    // ── The current desktop ──────────────────────────────────────────────

    private static DesktopApps? s_current;
    private static string? s_currentStamp;
    private static readonly Lock s_lock = new();

    /// <summary>This session's applications, read again when one is installed or removed or a choice
    /// changes (a folder or list file's time moves). Null on Windows and macOS. Thread-safe; the first
    /// call reads a few hundred small files, so a UI asks for it off its thread or ahead of time.</summary>
    public static DesktopApps? Current
    {
        get
        {
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsAndroid()) return null;
            var env = XdgEnvironment.FromProcess();
            var stamp = Stamp(env);
            lock (s_lock)
            {
                if (s_current is null || s_currentStamp != stamp)
                {
                    s_current = Load(env, DesktopEntry.ProcessLocale());
                    s_currentStamp = stamp;
                }
                return s_current;
            }
        }
    }

    /// <summary>The write times of everything <see cref="Load"/> reads that changes when something is
    /// installed or chosen: each <c>applications</c> and <c>mime</c> folder, and each list file.</summary>
    private static string Stamp(XdgEnvironment env)
    {
        var parts = env.AllDataDirs.SelectMany(d => new[] { Path.Combine(d, "applications"), Path.Combine(d, "mime") })
            .Concat(ListFiles(env));
        var sb = new System.Text.StringBuilder();
        foreach (var p in parts)
        {
            try { sb.Append(File.GetLastWriteTimeUtc(p).Ticks).Append(';'); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { sb.Append("-;"); }
        }
        return sb.ToString();
    }

    /// <summary>One <c>mimeapps.list</c>: its three groups, types canonical.</summary>
    private sealed class MimeAppsList
    {
        public Dictionary<string, List<string>> Defaults { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> Added { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> Removed { get; } = new(StringComparer.OrdinalIgnoreCase);

        public static MimeAppsList? Load(string path, MimeDatabase mime)
        {
            string[] lines;
            try { lines = File.ReadAllLines(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            var list = new MimeAppsList();
            Dictionary<string, List<string>>? group = null;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (line[0] == '[')
                {
                    group = line switch
                    {
                        "[Default Applications]" => list.Defaults,
                        "[Added Associations]" => list.Added,
                        "[Removed Associations]" => list.Removed,
                        _ => null,
                    };
                    continue;
                }
                int eq = line.IndexOf('=');
                if (group is null || eq <= 0) continue;
                var type = mime.Canonical(line[..eq].Trim());
                if (!group.TryGetValue(type, out var ids)) group[type] = ids = [];
                foreach (var id in DesktopEntry.SplitList(line[(eq + 1)..]))
                    if (!ids.Contains(id)) ids.Add(id);
            }
            return list;
        }
    }
}
