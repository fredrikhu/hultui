using System.Text;
using System.Text.RegularExpressions;

namespace HultUI.Core.Platform;

/// <summary>
/// What kind of file a file is, by the freedesktop.org shared MIME-info database: the
/// <c>mime/globs2</c>, <c>mime/subclasses</c> and <c>mime/aliases</c> files that
/// <c>update-mime-database</c> writes into each data directory.
///
/// <para><b>By name, then a look inside.</b> A name is matched against the globs (<c>*.png</c>,
/// <c>Makefile</c>): the heaviest match wins, and of equal weights the longest pattern. A name that
/// matches none is read: its first bytes decide between a program (ELF), plain text and opaque data.
/// The database's magic rules, which tell a PNG from a JPEG by content alone, are not read: a file
/// manager opens files by their names, and one without a known name is either text or not.</para>
///
/// <para>Types are given in their canonical spelling (<c>application/x-pdf</c> is
/// <c>application/pdf</c>), and <see cref="Ancestors"/> walks what a type is a kind of
/// (<c>text/x-csharp</c> is a <c>text/plain</c>), which is how an editor that takes any text is
/// offered for C#.</para>
/// </summary>
public sealed class MimeDatabase
{
    /// <summary>A folder.</summary>
    public const string Directory = "inode/directory";
    /// <summary>Any data at all: every type's ancestor, which nothing is offered for.</summary>
    public const string OctetStream = "application/octet-stream";
    /// <summary>Text that is nothing more specific.</summary>
    public const string PlainText = "text/plain";

    private sealed record Glob(int Weight, string Type, string Pattern, bool CaseSensitive, Regex? Wildcard);

    private readonly List<Glob> _literals = [];
    private readonly List<Glob> _suffixes = [];     // "*.ext" with no other wildcard
    private readonly List<Glob> _wildcards = [];
    private readonly Dictionary<string, List<string>> _parents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

    private MimeDatabase() { }

    /// <summary>The database in <paramref name="env"/>'s data directories, merged: a more important
    /// directory's <c>__NOGLOBS__</c> takes away a type's globs from the ones below it.</summary>
    public static MimeDatabase Load(XdgEnvironment env)
    {
        var db = new MimeDatabase();
        // Least important first, so a later directory can take a type's globs back.
        var all = new List<Glob>();
        foreach (var dir in env.AllDataDirs.Reverse())
        {
            var mime = Path.Combine(dir, "mime");
            foreach (var line in Lines(Path.Combine(mime, "globs2")))
            {
                // weight:type:glob[:flags]
                var parts = line.Split(':');
                if (parts.Length < 3 || !int.TryParse(parts[0], out var weight)) continue;
                var (type, pattern) = (parts[1], parts[2]);
                if (pattern == "__NOGLOBS__") { all.RemoveAll(g => g.Type.Equals(type, StringComparison.OrdinalIgnoreCase)); continue; }
                bool cs = parts.Length > 3 && parts[3].Split(',').Contains("cs");
                all.Add(new Glob(weight, type, pattern, cs, null));
            }
            foreach (var line in Lines(Path.Combine(mime, "subclasses")))
                if (Pair(line) is var (child, parent))
                {
                    if (!db._parents.TryGetValue(child, out var list)) db._parents[child] = list = [];
                    if (!list.Contains(parent, StringComparer.OrdinalIgnoreCase)) list.Add(parent);
                }
            foreach (var line in Lines(Path.Combine(mime, "aliases")))
                if (Pair(line) is var (alias, canonical)) db._aliases[alias] = canonical;
        }
        foreach (var g in all)
        {
            if (g.Pattern.IndexOfAny(['*', '?', '[']) < 0) db._literals.Add(g);
            else if (g.Pattern.StartsWith("*.", StringComparison.Ordinal) && g.Pattern.IndexOfAny(['*', '?', '['], 1) < 0)
                db._suffixes.Add(g with { Pattern = g.Pattern[1..] });
            else db._wildcards.Add(g with { Wildcard = WildcardRegex(g.Pattern, g.CaseSensitive) });
        }
        return db;
    }

    /// <summary>The canonical spelling of <paramref name="type"/>: the type an alias names, else the
    /// type itself.</summary>
    public string Canonical(string type) => _aliases.TryGetValue(type, out var canonical) ? canonical : type;

    /// <summary>The type a file of this name is by its globs, or null when none matches.</summary>
    public string? TypeOfName(string fileName)
    {
        Glob? best = null;
        int bestLength = -1;
        void Consider(Glob g, int length)
        {
            if (best is null || g.Weight > best.Weight || (g.Weight == best.Weight && length > bestLength))
            {
                best = g;
                bestLength = length;
            }
        }

        foreach (var g in _literals)
            if (fileName.Equals(g.Pattern, g.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
                Consider(g, g.Pattern.Length);
        // A literal name is the most specific a glob gets: Makefile is a makefile whatever the
        // suffix rules say.
        if (best is not null) return Canonical(best.Type);

        foreach (var g in _suffixes)
            if (fileName.Length > g.Pattern.Length
                && fileName.EndsWith(g.Pattern, g.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
                Consider(g, g.Pattern.Length + 1);
        foreach (var g in _wildcards)
            if (g.Wildcard!.IsMatch(fileName)) Consider(g, g.Pattern.Length);
        return best is null ? null : Canonical(best.Type);
    }

    /// <summary>The type of the file or folder at <paramref name="path"/>: <see cref="Directory"/> for
    /// a folder, its name's type, else what its first bytes say (see the class remarks). A file that
    /// cannot be read is <see cref="OctetStream"/>.</summary>
    public string TypeOf(string path)
    {
        if (System.IO.Directory.Exists(path)) return Directory;
        return TypeOfName(Path.GetFileName(path)) ?? Sniff(path);
    }

    /// <summary>What <paramref name="type"/> is a kind of, nearest first, not including itself: its
    /// parents in the database, their parents, and so on. Every <c>text/*</c> type is a
    /// <see cref="PlainText"/>, and every type but a folder's ends in <see cref="OctetStream"/>.</summary>
    public IReadOnlyList<string> Ancestors(string type)
    {
        type = Canonical(type);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { type };
        var order = new List<string>();
        var queue = new Queue<string>();
        queue.Enqueue(type);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var parents = _parents.TryGetValue(current, out var list) ? list.Select(Canonical).ToList() : [];
            // Every text type is plain text, whatever else it is (a shell script is a program too).
            if (current.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
                && !current.Equals(PlainText, StringComparison.OrdinalIgnoreCase))
                parents.Add(PlainText);
            foreach (var p in parents)
                if (seen.Add(p)) { order.Add(p); queue.Enqueue(p); }
        }
        if (!type.StartsWith("inode/", StringComparison.OrdinalIgnoreCase) && seen.Add(OctetStream)) order.Add(OctetStream);
        return order;
    }

    /// <summary>A name the globs don't know: an ELF program, text (nothing but printable UTF-8 and
    /// whitespace in the first few kilobytes, which includes an empty file), or data.</summary>
    internal static string Sniff(string path)
    {
        try
        {
            Span<byte> head = stackalloc byte[4096];
            int n;
            using (var f = File.OpenRead(path)) n = f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            head = head[..n];
            if (head.StartsWith("\u007fELF"u8)) return "application/x-executable";
            if (head.Contains((byte)0)) return OctetStream;
            // A multi-byte character cut off at the end of the sample is still text.
            var decoder = new UTF8Encoding(false, throwOnInvalidBytes: true).GetDecoder();
            try { decoder.GetCharCount(head, flush: false); }
            catch (DecoderFallbackException) { return OctetStream; }
            foreach (var b in head)
                if (b < 0x20 && b is not ((byte)'\n' or (byte)'\r' or (byte)'\t' or 0x0c or 0x1b)) return OctetStream;
            return PlainText;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return OctetStream;
        }
    }

    private static IEnumerable<string> Lines(string path)
    {
        string[] lines;
        try { lines = File.ReadAllLines(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var line in lines)
            if (line.Length > 0 && line[0] != '#') yield return line;
    }

    private static (string, string)? Pair(string line) =>
        line.Split(' ', 2, StringSplitOptions.TrimEntries) is [{ Length: > 0 } a, { Length: > 0 } b] ? (a, b) : null;

    /// <summary>A shell glob — <c>*</c>, <c>?</c> and <c>[…]</c> — as an anchored regex.</summary>
    private static Regex WildcardRegex(string glob, bool caseSensitive)
    {
        var sb = new StringBuilder("^");
        for (int i = 0; i < glob.Length; i++)
        {
            char c = glob[i];
            switch (c)
            {
                case '*': sb.Append(".*"); break;
                case '?': sb.Append('.'); break;
                case '[':
                    int close = glob.IndexOf(']', i + 2);
                    if (close < 0) { sb.Append(@"\["); break; }
                    var set = glob[(i + 1)..close];
                    if (set.StartsWith('!')) set = "^" + set[1..];
                    sb.Append('[').Append(set.Replace(@"\", @"\\")).Append(']');
                    i = close;
                    break;
                default: sb.Append(Regex.Escape(c.ToString())); break;
            }
        }
        sb.Append('$');
        return new Regex(sb.ToString(),
            RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase));
    }
}
