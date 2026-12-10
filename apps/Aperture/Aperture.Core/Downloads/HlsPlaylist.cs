namespace Aperture.Core.Downloads;

/// <summary>
/// A media playlist's segments, in order (docs/design/OFFLINE-DOWNLOADS.md §2): what a smaller copy
/// joins into one file. <see cref="Init"/> is an fMP4 copy's init segment, which goes first; an
/// MPEG-TS copy has none.
/// </summary>
public sealed record HlsMedia(Uri? Init, IReadOnlyList<Uri> Segments);

/// <summary>
/// Reads the two HLS playlists a Jellyfin transcode hands out: the master, which names one variant,
/// and the variant's media playlist, which lists every segment before the first is made. Only what a
/// download needs: no live playlists, no byte ranges, no encryption.
/// </summary>
public static class HlsPlaylist
{
    /// <summary>Whether the text is a master playlist (it lists variants, not segments).</summary>
    public static bool IsMaster(string text) => text.Contains("#EXT-X-STREAM-INF", StringComparison.Ordinal);

    /// <summary>A master playlist's first variant, resolved against <paramref name="at"/>; null when it
    /// lists none.</summary>
    public static Uri? FirstVariant(string text, Uri at)
    {
        bool next = false;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal)) { next = true; continue; }
            if (line.StartsWith('#')) continue;
            if (next) return Resolve(at, line);
        }
        return null;
    }

    /// <summary>
    /// A media playlist's segments, resolved against <paramref name="at"/>. Null when it is not one a
    /// download can join: no <c>#EXT-X-ENDLIST</c> (a live or growing playlist, whose end nobody knows),
    /// encrypted segments, byte-range segments, or no segments at all.
    /// </summary>
    public static HlsMedia? Media(string text, Uri at)
    {
        Uri? init = null;
        var segments = new List<Uri>();
        bool ended = false, next = false;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("#EXTINF", StringComparison.Ordinal)) { next = true; continue; }
            if (line.StartsWith("#EXT-X-ENDLIST", StringComparison.Ordinal)) { ended = true; continue; }
            if (line.StartsWith("#EXT-X-KEY", StringComparison.Ordinal) && !line.Contains("METHOD=NONE", StringComparison.Ordinal))
                return null;
            if (line.StartsWith("#EXT-X-BYTERANGE", StringComparison.Ordinal)) return null;
            if (line.StartsWith("#EXT-X-MAP", StringComparison.Ordinal))
            {
                if (Attribute(line, "BYTERANGE") is not null) return null;
                if (Attribute(line, "URI") is not { } uri || Resolve(at, uri) is not { } map) return null;
                init = map;
                continue;
            }
            if (line.StartsWith('#')) continue;
            if (!next) continue;
            next = false;
            if (Resolve(at, line) is not { } segment) return null;
            segments.Add(segment);
        }
        return ended && segments.Count > 0 ? new HlsMedia(init, segments) : null;
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    private static Uri? Resolve(Uri at, string reference) =>
        Uri.TryCreate(at, reference, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : null;

    /// <summary>A tag's attribute: <c>URI="init.mp4"</c> gives <c>init.mp4</c>.</summary>
    private static string? Attribute(string line, string name)
    {
        int colon = line.IndexOf(':');
        if (colon < 0) return null;
        var rest = line.AsSpan(colon + 1);
        while (rest.Length > 0)
        {
            int eq = rest.IndexOf('=');
            if (eq < 0) return null;
            var key = rest[..eq].Trim().ToString();
            rest = rest[(eq + 1)..];
            string value;
            if (rest.Length > 0 && rest[0] == '"')
            {
                int close = rest[1..].IndexOf('"');
                if (close < 0) return null;
                value = rest.Slice(1, close).ToString();
                rest = rest[(close + 2)..];
            }
            else
            {
                int comma = rest.IndexOf(',');
                value = (comma < 0 ? rest : rest[..comma]).Trim().ToString();
                rest = comma < 0 ? [] : rest[comma..];
            }
            if (string.Equals(key, name, StringComparison.Ordinal)) return value;
            rest = rest.TrimStart(',');
        }
        return null;
    }
}
