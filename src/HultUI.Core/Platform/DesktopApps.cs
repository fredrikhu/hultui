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
    private readonly Dictionary<string, DesktopEntry> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DesktopEntry>> _declared = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MimeAppsList> _lists = [];

    /// <summary>The MIME database these apps' types are read with.</summary>
    public MimeDatabase Mime { get; }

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
        var apps = new DesktopApps(env, MimeDatabase.Load(env));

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
