namespace HultUI.Media;

/// <summary>Where a <see cref="MediaSource"/> comes from.</summary>
public enum MediaSourceKind
{
    File,
    Uri,
    Stream,
}

/// <summary>
/// A subtitle file that goes with a video (<see cref="MediaSource.Subtitles"/>).
/// </summary>
/// <param name="Location">A file path, or a URL the backend can read as it reads the video's.</param>
/// <param name="Title">What the subtitle menu calls it with its language ("SDH", "Signs"); the
/// file's name when null.</param>
/// <param name="Language">Its language tag ("eng", "sv"), which <see cref="TrackPreference"/>
/// matches and the menu names.</param>
public sealed record ExternalSubtitle(string Location, string? Title = null, string? Language = null)
{
    /// <summary>What the menu calls it: its <see cref="Title"/>, else the file's name; a URL's last
    /// segment, without the query, which can carry a key.</summary>
    public string Name => Title ?? (Uri.TryCreate(Location, UriKind.Absolute, out var uri) && !uri.IsFile
        ? Uri.UnescapeDataString(uri.Segments[^1])
        : System.IO.Path.GetFileName(Location));
}

/// <summary>
/// Something a backend can open: a file path, a URI, or a seekable stream. Which of
/// the three a backend accepts is in its <see cref="BackendCapabilities"/>.
/// </summary>
public sealed class MediaSource
{
    private MediaSource(MediaSourceKind kind, string? path, Uri? uri, string? url, Stream? stream, string displayName)
    {
        Kind = kind;
        Path = path;
        Uri = uri;
        Url = url;
        Stream = stream;
        DisplayName = displayName;
    }

    public MediaSourceKind Kind { get; }

    /// <summary>The file path, for <see cref="MediaSourceKind.File"/>.</summary>
    public string? Path { get; }

    /// <summary>
    /// The URI, for <see cref="MediaSourceKind.Uri"/>, when .NET could parse it. A
    /// backend should use <see cref="Url"/>, which is always set for that kind.
    /// </summary>
    public Uri? Uri { get; }

    /// <summary>
    /// The URL as text, for <see cref="MediaSourceKind.Uri"/>: what a backend opens.
    /// Set even for forms .NET cannot parse, such as mpv's <c>av://lavfi:testsrc</c>.
    /// </summary>
    public string? Url { get; }

    /// <summary>The stream, for <see cref="MediaSourceKind.Stream"/>. The caller owns it.</summary>
    public Stream? Stream { get; }

    /// <summary>
    /// What to call it: the file name, the URI's last segment or host, or the name
    /// given with a stream. The video element uses it as the accessible name.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Subtitle files that go with it, beside the video rather than inside it: a server's
    /// <c>.srt</c> beside a film, or one saved with a download. The backend adds them as subtitle
    /// tracks before it reports the file's tracks, so they are listed with the file's own and a
    /// remembered language (<see cref="TrackPreference"/>) can pick one. None is selected for
    /// being here. A backend that cannot load them plays the video without them, and so does one
    /// whose file cannot be read.
    /// </summary>
    public IReadOnlyList<ExternalSubtitle> Subtitles { get; private init; } = [];

    /// <summary>The same source with these subtitle files (<see cref="Subtitles"/>), in place of
    /// any it had.</summary>
    public MediaSource WithSubtitles(IEnumerable<ExternalSubtitle> subtitles)
    {
        ArgumentNullException.ThrowIfNull(subtitles);
        return new MediaSource(Kind, Path, Uri, Url, Stream, DisplayName) { Subtitles = subtitles.ToArray() };
    }

    /// <summary>The same source called <paramref name="displayName"/> (<see cref="DisplayName"/>): a
    /// film's title in place of the <c>stream</c> or <c>video.ts</c> its URL ends in, so a screen
    /// reader names the picture after what is playing.</summary>
    public MediaSource WithDisplayName(string displayName)
    {
        ArgumentException.ThrowIfNullOrEmpty(displayName);
        return new MediaSource(Kind, Path, Uri, Url, Stream, displayName) { Subtitles = Subtitles };
    }

    public static MediaSource FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new MediaSource(MediaSourceKind.File, path, null, null, null, System.IO.Path.GetFileName(path));
    }

    public static MediaSource FromUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        string name = uri.IsAbsoluteUri && uri.Segments.Length > 0
            ? Uri.UnescapeDataString(uri.Segments[^1]).TrimEnd('/')
            : "";
        if (name.Length == 0) name = uri.IsAbsoluteUri ? uri.Host : uri.OriginalString;
        return new MediaSource(MediaSourceKind.Uri, null, uri, uri.OriginalString, null, name);
    }

    /// <summary>
    /// A URL as text. What .NET cannot parse — mpv's own forms such as
    /// <c>av://lavfi:testsrc</c>, where the scheme's payload looks like a port — is
    /// kept verbatim in <see cref="Url"/> with <see cref="Uri"/> null.
    /// </summary>
    public static MediaSource FromUri(string uri)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return FromUri(parsed);
        int slash = uri.LastIndexOf('/');
        string name = slash >= 0 && slash < uri.Length - 1 ? uri[(slash + 1)..] : uri;
        return new MediaSource(MediaSourceKind.Uri, null, null, uri, null, name);
    }

    /// <param name="stream">A readable stream; seekable for anything but straight-through play.</param>
    /// <param name="displayName">What to call it — there is no name to derive.</param>
    public static MediaSource FromStream(Stream stream, string displayName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrEmpty(displayName);
        return new MediaSource(MediaSourceKind.Stream, null, null, null, stream, displayName);
    }

    public override string ToString() => Kind switch
    {
        MediaSourceKind.File => $"file:{Path}",
        MediaSourceKind.Uri => $"uri:{Url}",
        _ => $"stream:{DisplayName}",
    };
}
