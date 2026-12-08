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
