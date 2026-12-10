using System.Text;

namespace HultUI.Core.Platform;

/// <summary>Files on the clipboard, and whether they were cut (to be moved by the paste) or copied.</summary>
public sealed record ClipboardFileList(IReadOnlyList<string> Paths, bool Cut);

/// <summary>
/// Copy, cut and paste of files through the system clipboard, in the formats the desktop's own
/// file manager uses — so files copied in an app paste in Explorer, GNOME Files or Dolphin, and
/// the other way round.
///
/// <para><b>Why the app can't just offer a <c>text/uri-list</c>.</b> That says which files, but
/// not whether they were cut, and every desktop says that its own way. A copy is therefore offered
/// in each one at once (one selection, several representations — see
/// <see cref="IClipboard.SetData"/>):</para>
/// <list type="bullet">
/// <item>Windows: the file list (<see cref="ClipboardFormats.Uris"/>, which the Windows clipboard
/// turns into <c>CF_HDROP</c>) and Explorer's <see cref="ClipboardFormats.PreferredDropEffect"/>.</item>
/// <item>Linux and the BSDs: <see cref="ClipboardFormats.GnomeCopiedFiles"/>, read by the GNOME-family
/// file managers; <see cref="ClipboardFormats.Uris"/> with <see cref="ClipboardFormats.KdeCutSelection"/>
/// on a cut, read by Dolphin and by anything that takes dropped files; and the paths as plain text,
/// so a paste into a terminal or an editor gives the paths, as a copy in GNOME Files does.</item>
/// </list>
/// <para>Reading prefers the format that carries the cut most plainly, and falls back to a bare file
/// list as a copy: a list without a mark was never a promise to move anything.</para>
/// </summary>
public static class ClipboardFiles
{
    /// <summary>Put <paramref name="paths"/> (absolute paths) on the clipboard, replacing what was
    /// there, as a cut when <paramref name="cut"/>: the app that pastes should move them.</summary>
    public static void SetFiles(this IClipboard clipboard, IReadOnlyList<string> paths, bool cut)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) { clipboard.Clear(); return; }
        clipboard.SetData(Encode(paths, cut, OperatingSystem.IsWindows()));
    }

    /// <summary>The files on the clipboard, put there by this app or another, or null when it holds
    /// none (text, an image, nothing).</summary>
    public static ClipboardFileList? GetFiles(this IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        return Decode(mime => clipboard.HasFormat(mime) ? clipboard.GetData(mime) : null, OperatingSystem.IsWindows());
    }

    // ── The formats, apart from any clipboard, so both platforms' shapes are testable anywhere ──

    internal static Dictionary<string, byte[]> Encode(IReadOnlyList<string> paths, bool cut, bool windows)
    {
        var uris = paths.Select(ToUri).OfType<string>().ToList();
        var data = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            // RFC 2483: CRLF after each line.
            [ClipboardFormats.Uris] = Encoding.UTF8.GetBytes(string.Concat(uris.Select(u => u + "\r\n"))),
        };
        if (windows)
        {
            data[ClipboardFormats.PreferredDropEffect] = BitConverter.GetBytes(cut ? DropEffectMove : DropEffectCopy);
        }
        else
        {
            // No trailing newline: GNOME Files writes none, and older readers take an empty last line
            // for a file.
            data[ClipboardFormats.GnomeCopiedFiles] = Encoding.UTF8.GetBytes((cut ? "cut" : "copy") + "\n" + string.Join("\n", uris));
            if (cut) data[ClipboardFormats.KdeCutSelection] = "1"u8.ToArray();
            data[ClipboardFormats.PlainText] = Encoding.UTF8.GetBytes(string.Join("\n", paths));
        }
        return data;
    }

    internal static ClipboardFileList? Decode(Func<string, byte[]?> get, bool windows)
    {
        // The GNOME form says copy or cut in the same bytes as the list, so it can't disagree with it.
        if (get(ClipboardFormats.GnomeCopiedFiles) is { } gnome)
        {
            var lines = Lines(gnome);
            if (lines.Count > 0 && lines[0] is "copy" or "cut")
            {
                var paths = Paths(lines.Skip(1), windows);
                if (paths.Count > 0) return new(paths, lines[0] == "cut");
            }
        }

        if (get(ClipboardFormats.Uris) is not { } uriList) return null;
        var listed = Paths(Lines(uriList).Where(l => !l.StartsWith('#')), windows);
        if (listed.Count == 0) return null;

        bool cut = windows
            ? get(ClipboardFormats.PreferredDropEffect) is { Length: >= 4 } effect
              && (BitConverter.ToInt32(effect, 0) & (DropEffectMove | DropEffectCopy)) == DropEffectMove
            : get(ClipboardFormats.KdeCutSelection) is { } kde && Encoding.UTF8.GetString(kde).Trim('\0', ' ', '\r', '\n') == "1";
        return new(listed, cut);
    }

    private const int DropEffectCopy = 1, DropEffectMove = 2;

    private static List<string> Lines(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes).TrimEnd('\0').Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 0)
            .ToList();

    /// <summary>A <c>file:</c> URI for an absolute path, every character a URI can't hold escaped
    /// (<c>#</c>, <c>%</c>, spaces, non-ASCII); null for anything else.</summary>
    internal static string? ToUri(string path) =>
        Path.IsPathFullyQualified(path) && Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile
            ? uri.AbsoluteUri
            : null;

    /// <summary>The local paths the <c>file:</c> URIs name; other schemes, and paths this platform
    /// can't open, are left out.</summary>
    private static List<string> Paths(IEnumerable<string> uris, bool windows)
    {
        var paths = new List<string>();
        foreach (var line in uris)
        {
            if (!Uri.TryCreate(line.Trim(), UriKind.Absolute, out var uri) || !uri.IsFile) continue;
            string? path;
            if (windows)
                path = uri.LocalPath;                               // a UNC host is a server: \\server\share
            else if (uri.Host is "" or "localhost")
                // Not LocalPath: .NET reads file://localhost/x as the UNC path \\localhost\x.
                path = Uri.UnescapeDataString(uri.AbsolutePath);
            else
                continue;                                           // another machine's file
            if (Path.IsPathFullyQualified(path)) paths.Add(path);
        }
        return paths;
    }
}
