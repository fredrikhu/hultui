namespace Meridian.Core;

/// <summary>
/// A folder's defaults: the <c>_folder.req</c> in it, in a request's grammar with the request line
/// left out. Its <c>header</c> lines go with every request at or below the folder, and its
/// <c>auth</c> line is the auth of every request below that sets none (<see cref="Auth.Effective"/>).
/// For a header name set at several levels the nearest folder's wins, and a request's own header
/// of that name wins over all of them. The walk up stops at the collection root: a folder default is
/// a folder's business, not the whole disk's.
/// </summary>
public static class FolderDefaults
{
    public const string FileName = "_folder.req";

    /// <summary>A header a file inherits, and the folder whose <c>_folder.req</c> sets it.</summary>
    public sealed record InheritedHeader(string Name, string Value, string Folder);

    /// <summary>True for a <c>_folder.req</c>. Copies nothing: the app asks it of every open tab at each
    /// character typed in a request.</summary>
    public static bool IsFolderFile(string path) =>
        Path.GetFileName(path.AsSpan()).Equals(FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The folders whose defaults apply to <paramref name="path"/>, nearest first: a
    /// request's own folder and the ones above it, up to and including the collection root. A
    /// <c>_folder.req</c> starts at the folder above its own: it does not inherit from itself.</summary>
    public static IEnumerable<string> FoldersAbove(string path, string collectionRoot)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (IsFolderFile(full) && dir != null) dir = Path.GetDirectoryName(dir);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(collectionRoot));
        var under = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        while (dir != null
            && (dir.Equals(root, StringComparison.OrdinalIgnoreCase) || dir.StartsWith(under, StringComparison.OrdinalIgnoreCase)))
        {
            yield return dir;
            dir = Path.GetDirectoryName(dir);
        }
    }

    /// <summary>The headers <paramref name="path"/> inherits, in the order they are sent: the
    /// outermost folder's first, each folder's in its file's order. A name the file sets itself, or a
    /// nearer folder sets, is not inherited from further up.</summary>
    /// <param name="readFolderFile">Reads a <c>_folder.req</c>, or null when there is none.</param>
    public static IReadOnlyList<InheritedHeader> Headers(
        string path, ReqDocument doc, string collectionRoot, Func<string, ReqDocument?> readFolderFile)
    {
        var taken = new HashSet<string>(doc.Headers.Select(h => h.Name), StringComparer.OrdinalIgnoreCase);
        var levels = new List<List<InheritedHeader>>();
        foreach (var folder in FoldersAbove(path, collectionRoot))
        {
            if (readFolderFile(Path.Combine(folder, FileName)) is not { Headers.Count: > 0 } defaults) continue;
            var level = defaults.Headers
                .Where(h => h.Name.Length > 0 && !taken.Contains(h.Name))
                .Select(h => new InheritedHeader(h.Name, h.Value, folder))
                .ToList();
            // After the level, not during it: a folder may send a name twice, as a request may.
            foreach (var header in level) taken.Add(header.Name);
            levels.Add(level);
        }
        levels.Reverse();
        return levels.SelectMany(level => level).ToList();
    }

    /// <summary>What a request sends before its auth: the inherited headers, then its own.</summary>
    public static List<(string Name, string Value)> Sent(IReadOnlyList<InheritedHeader>? inherited, ReqDocument doc)
    {
        var headers = new List<(string, string)>();
        if (inherited != null)
            foreach (var header in inherited) headers.Add((header.Name, header.Value));
        foreach (var header in doc.Headers) headers.Add((header.Name, header.Value));
        return headers;
    }

    /// <summary>The templates a request uses beyond its own lines: the inherited headers' values and
    /// its auth's fields, own or inherited — what <see cref="Chain.Analyze"/> looks in besides the
    /// document, so a folder's <c>Bearer {{token}}</c> runs after the request that extracts the token.</summary>
    public static IEnumerable<string> Templates(IReadOnlyList<InheritedHeader>? inherited, AuthSpec? auth)
    {
        if (inherited != null)
            foreach (var header in inherited) yield return header.Value;
        if (auth is { Kind: not AuthKind.None })
            foreach (var field in new[] { auth.A, auth.B, auth.C, auth.D, auth.Scopes })
                if (field.Length > 0) yield return field;
    }

    /// <summary>Reads a <c>_folder.req</c> from disk, or null when there is none or it can't be read.</summary>
    public static ReqDocument? ReadFromDisk(string path)
    {
        try { return File.Exists(path) ? ReqDocument.Parse(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
