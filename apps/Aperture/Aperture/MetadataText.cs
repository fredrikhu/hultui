using System.Globalization;
using Aperture.Core;

namespace Aperture;

/// <summary>
/// The Metadata page's values in words: what the server and its probe of a file call things, as a person
/// says them. A name nobody has heard of comes through as the server wrote it. Numbers are in the
/// system's format, as the sizes and scores on the other pages; dates are English, as the words are.
/// </summary>
internal static class MetadataText
{
    /// <summary>A day: "25 May 1979". By the server's clock, UTC: a release is a date with no time, kept as
    /// midnight, and in local time it was the day before west of Greenwich.</summary>
    public static string? Day(DateTimeOffset? at) => at?.UtcDateTime.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>A moment, in the user's own time: "3 November 2026, 21:04".</summary>
    public static string? Moment(DateTimeOffset? at) => at?.ToLocalTime().ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"52.3 Mbps", "640 kbps".</summary>
    public static string? BitRate(int? bits) => bits switch
    {
        null or <= 0 => null,
        >= 1_000_000 => (bits.Value / 1_000_000.0).ToString("0.#") + " Mbps",
        _ => Math.Max(1, bits.Value / 1000).ToString() + " kbps",
    };

    /// <summary>"23.976 fps".</summary>
    public static string? FrameRate(double? rate) =>
        rate is > 0 ? rate.Value.ToString("0.###") + " fps" : null;

    /// <summary>A site by its own spelling: the server writes "Imdb".</summary>
    public static string Provider(string name) => name.ToLowerInvariant() switch
    {
        "imdb" => "IMDb",
        "tmdb" => "TMDB",
        "tvdb" => "TVDB",
        "tmdbcollection" => "TMDB collection",
        "tvrage" => "TVRage",
        "tvmaze" => "TVmaze",
        "anidb" => "AniDB",
        "anilist" => "AniList",
        _ => name,
    };

    /// <summary>A codec by its usual name: "HEVC", "Dolby Digital Plus", "PGS".</summary>
    public static string Codec(string codec) => codec.ToLowerInvariant() switch
    {
        "h264" => "H.264",
        "hevc" or "h265" => "HEVC",
        "mpeg2video" => "MPEG-2",
        "mpeg4" => "MPEG-4",
        "vc1" => "VC-1",
        "ac3" => "Dolby Digital",
        "eac3" => "Dolby Digital Plus",
        "truehd" => "Dolby TrueHD",
        "opus" => "Opus",
        "vorbis" => "Vorbis",
        "pgssub" => "PGS",
        "dvdsub" => "VobSub",
        "subrip" => "SRT",
        "mov_text" => "MP4 text",
        "webvtt" => "WebVTT",
        _ => codec.ToUpperInvariant(),
    };

    /// <summary>The track in one line: "3840 × 2160 · HEVC Main 10", "English · DTS-HD MA 7.1", "Swedish · SRT".</summary>
    public static string Headline(MediaFileTrack track) => track.Kind switch
    {
        MediaTrackKind.Video => Join(
            track is { Width: { } w, Height: { } h } ? $"{w} × {h}" : null,
            track.Codec is { } video ? With(Codec(video), track.Profile) : track.Profile),
        MediaTrackKind.Audio => Join(track.Language ?? "Unknown language", AudioFormat(track)),
        _ => Join(track.Language ?? "Unknown language", track.Codec is { } subtitle ? Codec(subtitle) : null),
    };

    /// <summary>The rest of it, or empty: "23.976 fps · Dolby Vision with HDR10 · 10 bit · 52.3 Mbps".</summary>
    public static string Details(MediaFileTrack track) => track.Kind switch
    {
        MediaTrackKind.Video => Join(
            track.Title,
            FrameRate(track.FrameRate),
            track.DynamicRange,
            track.BitDepth is { } depth ? $"{depth} bit" : null,
            BitRate(track.BitRate),
            track.AspectRatio,
            track.ColorSpace,
            track.PixelFormat,
            track.Interlaced ? "interlaced" : null),
        MediaTrackKind.Audio => Join(
            track.Title,
            track.SampleRate is { } hertz ? (hertz / 1000.0).ToString("0.###") + " kHz" : null,
            track.BitDepth is { } depth ? $"{depth} bit" : null,
            BitRate(track.BitRate),
            Flags(track)),
        _ => Join(track.Title, Flags(track)),
    };

    private static string? AudioFormat(MediaFileTrack track)
    {
        // "Dolby TrueHD + Dolby Atmos" and "DTS-HD MA" say more than their codec does and hold its name; a
        // profile that does not ("LC") goes after it.
        string? format = track.Profile is { } whole && (whole.StartsWith("DTS", StringComparison.OrdinalIgnoreCase)
                || whole.StartsWith("Dolby", StringComparison.OrdinalIgnoreCase)) ? whole
            : track.Codec is { } codec ? With(Codec(codec), track.Profile) : track.Profile;
        // "5.1(side)" is 5.1 to anyone but an encoder.
        string? layout = track.ChannelLayout?.Split('(')[0]
            ?? (track.Channels is { } channels ? channels == 1 ? "1 channel" : $"{channels} channels" : null);
        return format is null ? layout : With(format, layout);
    }

    /// <summary>What the file marks the track as, less what its title says already: a forced track is
    /// often called "Forced".</summary>
    private static string? Flags(MediaFileTrack track)
    {
        string? Flag(bool set, string words, string? alsoCalled = null) =>
            set && !Says(track.Title, words) && !Says(track.Title, alsoCalled) ? words : null;
        var flags = Join(
            Flag(track.Default, "default"),
            Flag(track.Forced, "forced"),
            Flag(track.HearingImpaired, "for the hard of hearing", "SDH"),
            Flag(track.External, "a file of its own"));
        return flags.Length > 0 ? flags : null;
    }

    private static bool Says(string? title, string? words) =>
        words is not null && title?.Contains(words, StringComparison.OrdinalIgnoreCase) == true;

    private static string With(string name, string? more) => more is { Length: > 0 } ? $"{name} {more}" : name;

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
