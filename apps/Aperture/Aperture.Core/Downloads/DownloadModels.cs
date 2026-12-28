using System.Text.Json.Serialization;

namespace Aperture.Core.Downloads;

/// <summary>Where one download is (docs/design/OFFLINE-DOWNLOADS.md §7).</summary>
public enum DownloadState
{
    /// <summary>Waiting its turn, or waiting for what the queue waits for (<see cref="DownloadWait"/>).</summary>
    Queued,
    /// <summary>Bytes are moving.</summary>
    Running,
    /// <summary>Stopped by the user; kept, with its partial file, until resumed.</summary>
    Paused,
    /// <summary>On disk in full, and playable without the server.</summary>
    Done,
    /// <summary>Gave up: the server refused it, or the file on the server is gone.
    /// <see cref="DownloadRecord.Error"/> says why.</summary>
    Failed,
}

/// <summary>Why the queue is not moving bytes although something waits.</summary>
public enum DownloadWait
{
    None,
    /// <summary>No server: Aperture is offline, or the network dropped and the retries ran out.</summary>
    Network,
    /// <summary>The network is metered (mobile data, a hotspot) and mobile data is not allowed.</summary>
    Metered,
    /// <summary>The storage has too little room left.</summary>
    NoSpace,
    /// <summary>The server refused the session (401): nothing moves until the user signs in again.</summary>
    SignIn,
    /// <summary>The device stopped downloads in the background (Android's daily allowance for a
    /// background transfer ran out): they go on when Aperture is next opened.</summary>
    Suspended,
}

/// <summary>What a download is (docs/design/OFFLINE-DOWNLOADS.md §2): the file as the server keeps
/// it, or a smaller copy the server makes at one of three sizes.</summary>
public enum DownloadQuality
{
    /// <summary>The file itself: every track, the full picture.</summary>
    Original,
    /// <summary>A copy at 1080p and 8 Mbps.</summary>
    Copy1080,
    /// <summary>A copy at 720p and 4 Mbps.</summary>
    Copy720,
    /// <summary>A copy at 480p and 1.5 Mbps.</summary>
    Copy480,
}

/// <summary>The sizes of a smaller copy (§2): its height, its bitrates, and what it comes to.</summary>
public static class DownloadQualities
{
    /// <summary>A copy's one audio track: stereo AAC.</summary>
    public const int AudioBitrate = 192_000;

    /// <summary>The smaller copies, largest first.</summary>
    public static IReadOnlyList<DownloadQuality> Copies { get; } =
        [DownloadQuality.Copy1080, DownloadQuality.Copy720, DownloadQuality.Copy480];

    public static int Height(DownloadQuality quality) => quality switch
    {
        DownloadQuality.Copy1080 => 1080,
        DownloadQuality.Copy720 => 720,
        DownloadQuality.Copy480 => 480,
        _ => 0,
    };

    /// <summary>A copy's widest picture: a wide film keeps its shape inside both.</summary>
    public static int Width(DownloadQuality quality) => quality switch
    {
        DownloadQuality.Copy1080 => 1920,
        DownloadQuality.Copy720 => 1280,
        DownloadQuality.Copy480 => 854,
        _ => 0,
    };

    public static int VideoBitrate(DownloadQuality quality) => quality switch
    {
        DownloadQuality.Copy1080 => 8_000_000,
        DownloadQuality.Copy720 => 4_000_000,
        DownloadQuality.Copy480 => 1_500_000,
        _ => 0,
    };

    /// <summary>What a copy of <paramref name="runtime"/> comes to, about; null for the original, whose
    /// size the server says, or with no runtime.</summary>
    public static long? Estimate(DownloadQuality quality, TimeSpan? runtime) =>
        quality == DownloadQuality.Original || runtime is not { Ticks: > 0 } run
            ? null
            : (long)(run.TotalSeconds * (VideoBitrate(quality) + AudioBitrate) / 8);

    /// <summary>What the pages call it: "Original", "720p".</summary>
    public static string Label(DownloadQuality quality) => quality switch
    {
        DownloadQuality.Copy1080 => "1080p",
        DownloadQuality.Copy720 => "720p",
        DownloadQuality.Copy480 => "480p",
        _ => "Original",
    };
}

/// <summary>What a download is asked to be: the original, or a smaller copy with its one audio track
/// and, when chosen, a picture subtitle burned into the picture (§2).</summary>
/// <param name="AudioStreamIndex">The server's index of the audio track a copy carries; null for the
/// file's default.</param>
/// <param name="BurnSubtitleIndex">The server's index of a picture subtitle (PGS, VobSub) drawn into
/// a copy's picture; null for none.</param>
/// <param name="AudioLanguage">For a copy of one of several items (a season), whose tracks are each its
/// own: the language whose first track it carries, found in each item as its copy starts. Unused when
/// <paramref name="AudioStreamIndex"/> is given.</param>
public sealed record DownloadRequest(DownloadQuality Quality, int? AudioStreamIndex = null, int? BurnSubtitleIndex = null,
    string? AudioLanguage = null)
{
    public static DownloadRequest Original { get; } = new(DownloadQuality.Original);
}

/// <summary>What the signed-in user may download (§2): the original needs "Allow media downloading",
/// a smaller copy the transcoding permission. With neither, no download control is shown.</summary>
public sealed record DownloadPermission(bool Original, bool SmallerCopy)
{
    public static DownloadPermission None { get; } = new(false, false);
    public bool Any => Original || SmallerCopy;
}

/// <summary>A track a download's sheet offers: an audio track for a copy, or a picture subtitle to
/// burn into one.</summary>
/// <param name="Index">The server's stream index.</param>
/// <param name="Title">What the server calls it ("English - AAC - 5.1").</param>
public sealed record DownloadTrack(int Index, string Title, string? Language, bool IsDefault);

/// <summary>What the sheet before a download offers for one item (§7): the original's size, the
/// copies worth making, the audio tracks and the picture subtitles.</summary>
/// <param name="VideoHeight">The file's height as a 16:9 picture of its width would have it, when the
/// server says: a 1920×800 film is 1080p. No copy above it is offered.</param>
public sealed record DownloadChoices(long? OriginalSize, TimeSpan? Runtime, int? VideoHeight,
    IReadOnlyList<DownloadTrack> AudioTracks, IReadOnlyList<DownloadTrack> PictureSubtitles)
{
    /// <summary>The copies worth making: none taller than the file. A 720p film gets 720p and 480p.</summary>
    public IReadOnlyList<DownloadQuality> Copies =>
        DownloadQualities.Copies.Where(q => VideoHeight is not { } h || DownloadQualities.Height(q) <= Math.Max(h, 480)).ToList();

    /// <summary>
    /// What a sheet for several items offers (a season): their sizes and runtimes added up, when each
    /// is known; the tallest picture; the first item's audio tracks, which a copy of each finds by
    /// language; and no picture subtitles, whose tracks are each item's own.
    /// </summary>
    public static DownloadChoices Combine(IReadOnlyList<DownloadChoices> each)
    {
        if (each.Count == 1) return each[0];
        long? size = each.All(c => c.OriginalSize is not null) ? each.Sum(c => c.OriginalSize!.Value) : null;
        TimeSpan? runtime = each.All(c => c.Runtime is not null) ? new TimeSpan(each.Sum(c => c.Runtime!.Value.Ticks)) : null;
        int? height = each.Where(c => c.VideoHeight is not null).Select(c => c.VideoHeight).Max();
        return new DownloadChoices(size, runtime, height, each.Count > 0 ? each[0].AudioTracks : [], []);
    }

    /// <summary>The audio track a copy carries unless the sheet says otherwise: the first in
    /// <paramref name="language"/> (Settings' preferred audio language), else the file's default.</summary>
    public DownloadTrack? PreferredAudio(string? language) =>
        (language is { Length: > 0 }
            ? AudioTracks.FirstOrDefault(t => string.Equals(t.Language, language, StringComparison.OrdinalIgnoreCase))
            : null)
        ?? AudioTracks.FirstOrDefault(t => t.IsDefault) ?? AudioTracks.FirstOrDefault();
}

/// <summary>A place downloads can go (§3): the device's own storage, a memory card, a folder.</summary>
/// <param name="Root">The folder each account's folder is made in.</param>
/// <param name="Name">What Settings calls it: "This device", "SD card".</param>
public sealed record DownloadStorage(string Root, string Name, bool Removable = false);

/// <summary>
/// A smaller copy as the server makes it (§2): an HLS playlist whose segments the queue fetches in
/// order and joins into one file. Handed over by <see cref="IMediaLibrary.GetSmallerCopyAsync"/>.
/// </summary>
/// <param name="Playlist">The master playlist: <c>/videos/{id}/master.m3u8?…</c>.</param>
/// <param name="StopUrl">Where the queue tells the server it is done, or stopped, so the transcode
/// stops: <c>DELETE /Videos/ActiveEncodings</c>. Null where there is nothing to stop.</param>
/// <param name="Subtitles">The text subtitles, saved as files beside the copy: a copy carries none
/// of the file's own.</param>
public sealed record SmallerCopyOffer(Uri Playlist, string? MediaSourceId, string? Authorization, Uri? StopUrl,
    IReadOnlyList<SubtitleOffer>? Subtitles = null);

/// <summary>
/// What a download of an item fetches: the original file, as the server keeps it. Handed over by
/// <see cref="IMediaLibrary.GetDownloadAsync"/>; the authorization travels with it, in memory only.
/// </summary>
/// <param name="Url">The file: <c>/Items/{id}/Download</c>, served with byte ranges.</param>
/// <param name="Size">Its length in bytes, when the server knows it.</param>
/// <param name="Container">The file's own type (<c>mkv</c>, <c>mp4</c>), for the saved file's name.</param>
/// <param name="Authorization">The <c>Authorization</c> header the request needs.</param>
public sealed record DownloadOffer(Uri Url, long? Size, string? Container, string? MediaSourceId, string? Authorization,
    IReadOnlyList<SubtitleOffer>? Subtitles = null);

/// <summary>A subtitle file the server keeps beside the item's file (an <c>.srt</c> or <c>.ass</c>),
/// which the file does not carry and a download saves beside the video (§2).</summary>
/// <param name="Index">The stream's index on the server, which names the saved file.</param>
/// <param name="Format">The extension it is saved with: <c>srt</c> or <c>ass</c>.</param>
public sealed record SubtitleOffer(Uri Url, int Index, string Format, string? Language, string Title);

/// <summary>
/// The item as a download keeps it: what its pages show offline. Aperture's own record, not a
/// <see cref="MediaItem"/>, so that the file stays readable when <see cref="MediaItem"/> changes
/// shape, and so the serializer meets nothing it would have to guess at.
/// </summary>
public sealed class DownloadedItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public MediaKind Kind { get; set; }
    public string? Overview { get; set; }
    public int? ProductionYear { get; set; }
    public long? RunTimeTicks { get; set; }
    public string? OfficialRating { get; set; }
    public float? CommunityRating { get; set; }
    public List<string> Genres { get; set; } = [];
    public string? SeriesId { get; set; }
    public string? SeriesName { get; set; }
    public string? SeasonId { get; set; }
    public string? SeasonName { get; set; }
    public int? IndexNumber { get; set; }
    public int? ParentIndexNumber { get; set; }
    public double? PrimaryAspectRatio { get; set; }

    /// <summary>The server's image tags, so the pages ask the server for the same pictures while it
    /// answers; offline the saved files stand in (<see cref="DownloadedLibrary.ImageUrl"/>).</summary>
    public string? PrimaryImageTag { get; set; }
    public string? BackdropImageTag { get; set; }
    public string? BackdropItemId { get; set; }

    public List<DownloadedChapter> Chapters { get; set; } = [];

    /// <summary>What the server had marked to skip (<see cref="MediaSegments"/>), for a film without it.
    /// Empty as a rule, and then the chapters are read as they are online.</summary>
    public List<DownloadedSegment> Segments { get; set; } = [];

    /// <summary>Where the server had the viewer at the moment of the download, or since, when a sync
    /// or a play from the file told it more.</summary>
    public bool Played { get; set; }
    public long? ResumeTicks { get; set; }

    /// <summary>A copy with another watch state. The catalog replaces an item rather than change it
    /// in place: a snapshot handed out shares it.</summary>
    public DownloadedItem WithWatchState(bool played, TimeSpan? resume)
    {
        var copy = (DownloadedItem)MemberwiseClone();
        copy.Played = played;
        copy.ResumeTicks = played || resume is not { Ticks: > 0 } ? null : resume.Value.Ticks;
        return copy;
    }

    public static DownloadedItem From(MediaItem item) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Kind = item.Kind,
        Overview = item.Overview,
        ProductionYear = item.ProductionYear,
        RunTimeTicks = item.RunTime?.Ticks,
        OfficialRating = item.OfficialRating,
        CommunityRating = item.CommunityRating,
        Genres = [.. item.Genres],
        SeriesId = item.SeriesId,
        SeriesName = item.SeriesName,
        SeasonId = item.SeasonId,
        SeasonName = item.SeasonName,
        IndexNumber = item.IndexNumber,
        ParentIndexNumber = item.ParentIndexNumber,
        PrimaryAspectRatio = item.PrimaryAspectRatio,
        PrimaryImageTag = item.PrimaryImageTag,
        BackdropImageTag = item.BackdropImageTag,
        BackdropItemId = item.BackdropItemId,
        Chapters = [.. item.Chapters.Select(c => new DownloadedChapter { StartTicks = c.Start.Ticks, Name = c.Name })],
        Played = item.Played,
        ResumeTicks = item.ResumePosition?.Ticks,
    };

    /// <summary>The item for the pages, with the watch state given (the server's, or what was
    /// watched offline since).</summary>
    public MediaItem ToMediaItem(bool played, TimeSpan? resume) => new()
    {
        Id = Id,
        Name = Name,
        Kind = Kind,
        Overview = Overview,
        ProductionYear = ProductionYear,
        RunTime = RunTimeTicks is { } run ? new TimeSpan(run) : null,
        OfficialRating = OfficialRating,
        CommunityRating = CommunityRating,
        Genres = Genres,
        SeriesId = SeriesId,
        SeriesName = SeriesName,
        SeasonId = SeasonId,
        SeasonName = SeasonName,
        IndexNumber = IndexNumber,
        ParentIndexNumber = ParentIndexNumber,
        PrimaryAspectRatio = PrimaryAspectRatio,
        PrimaryImageTag = PrimaryImageTag,
        BackdropImageTag = BackdropImageTag,
        BackdropItemId = BackdropItemId,
        Chapters = [.. Chapters.Select(c => new MediaChapter(new TimeSpan(c.StartTicks), c.Name, null))],
        Played = played,
        ResumePosition = resume,
        PlayedPercentage = resume is { } at && RunTimeTicks is > 0 and var total
            ? Math.Clamp(at.Ticks * 100.0 / total, 0, 100)
            : null,
    };
}

public sealed class DownloadedSegment
{
    [JsonConverter(typeof(JsonStringEnumConverter<SegmentKind>))]
    public SegmentKind Kind { get; set; }
    public long StartTicks { get; set; }
    public long EndTicks { get; set; }
}

public sealed class DownloadedChapter
{
    public long StartTicks { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>One download: the item, where it is, and what is on disk. A row of
/// <c>downloads.json</c>.</summary>
public sealed class DownloadRecord
{
    public DownloadedItem Item { get; set; } = new();

    /// <summary>The item is the full one, with its overview and chapters.</summary>
    public bool Detailed { get; set; }

    public DownloadState State { get; set; }

    /// <summary>Bytes on disk. While it runs, the partial file's length is the truth; this is
    /// what the pages show.</summary>
    public long Bytes { get; set; }

    /// <summary>The whole file's length, once the server has said.</summary>
    public long? TotalBytes { get; set; }

    /// <summary>The video's file name in the item's folder (<c>video.mkv</c>), once known.</summary>
    public string? FileName { get; set; }

    /// <summary>What the server called this version of the file (its ETag, else its
    /// Last-Modified), sent back as <c>If-Range</c> so a file replaced on the server starts again
    /// rather than being spliced onto the old one's bytes.</summary>
    public string? Validator { get; set; }

    public string? MediaSourceId { get; set; }

    /// <summary>Why it failed, in words for the page.</summary>
    public string? Error { get; set; }

    /// <summary>This one may use mobile data although the setting says no (§4).</summary>
    public bool AllowMetered { get; set; }

    public DateTimeOffset AddedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Saved pictures, by name in the item's folder.</summary>
    public bool HasPoster { get; set; }
    public bool HasBackdrop { get; set; }

    /// <summary>The server's subtitle files saved beside the video, in <c>subs/</c>. Replaced
    /// whole on change, never added to in place: a snapshot shares it.</summary>
    public List<SavedSubtitle> Subtitles { get; set; } = [];

    /// <summary>The original, or a smaller copy (§2). Records from before copies existed are
    /// originals.</summary>
    public DownloadQuality Quality { get; set; }

    /// <summary>A copy's audio track, by the server's index; null for the file's default.</summary>
    public int? AudioStreamIndex { get; set; }

    /// <summary>A picture subtitle burned into a copy's picture, by the server's index.</summary>
    public int? BurnSubtitleIndex { get; set; }

    /// <summary>A season's copy: the audio language the queue finds this item's track by, as its copy
    /// starts (<see cref="DownloadRequest.AudioLanguage"/>).</summary>
    public string? AudioLanguage { get; set; }

    /// <summary>The storage the item's folder is under, when not the account's own (§3): a memory card,
    /// or a folder chosen on the desktop. New downloads go where Settings says; existing ones stay.</summary>
    public string? Root { get; set; }

    /// <summary>A copy's segments in the server's playlist, once read.</summary>
    public int? SegmentCount { get; set; }

    /// <summary>A copy's segments joined on disk, in order: the next to fetch is this one.</summary>
    public int SegmentsDone { get; set; }

    /// <summary>The partial file's length at the end of the last whole segment: what a resumed copy
    /// keeps, and where it writes on from.</summary>
    public long SegmentBytes { get; set; }

    [JsonIgnore] public DownloadRequest Request => new(Quality, AudioStreamIndex, BurnSubtitleIndex, AudioLanguage);

    /// <summary>How far it is, 0 to 1: a copy by its segments, which the playlist lists before the first
    /// is made, an original by its bytes. Null when nothing says yet.</summary>
    [JsonIgnore]
    public double? Progress =>
        State == DownloadState.Done ? 1
        : Quality != DownloadQuality.Original
            ? SegmentCount is > 0 and var count ? Math.Clamp(SegmentsDone / (double)count, 0, 1) : null
            : TotalBytes is > 0 and var total ? Math.Clamp(Bytes / (double)total, 0, 1) : null;

    [JsonIgnore] public string ItemId => Item.Id;

    public DownloadRecord Clone() => (DownloadRecord)MemberwiseClone();
}

/// <summary>A subtitle file saved with a download: <c>subs/3.eng.srt</c> in the item's folder.</summary>
public sealed class SavedSubtitle
{
    /// <summary>The stream's index on the server.</summary>
    public int Index { get; set; }
    /// <summary>Its path under the item's folder, with <c>/</c>: <c>subs/3.eng.srt</c>.</summary>
    public string File { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Language { get; set; }
}

/// <summary>The file <c>downloads.json</c>: every download of one account, in queue order.</summary>
public sealed class DownloadCatalogData
{
    public int Version { get; set; } = 1;
    public List<DownloadRecord> Downloads { get; set; } = [];
}

/// <summary>Where the viewer got to in an item while offline (§6), kept until the server has it.</summary>
public sealed class ProgressEntry
{
    public string ItemId { get; set; } = "";
    public long PositionTicks { get; set; }
    public bool Played { get; set; }
    public DateTimeOffset WatchedAt { get; set; }
}

/// <summary>The file <c>progress.json</c>.</summary>
public sealed class ProgressData
{
    public int Version { get; set; } = 1;
    public List<ProgressEntry> Entries { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DownloadCatalogData))]
[JsonSerializable(typeof(ProgressData))]
internal partial class DownloadJsonContext : JsonSerializerContext;
