namespace Aperture.Core;

/// <summary>
/// Everything the server knows about an item, for the Metadata page: what it scraped, where from,
/// and what is in the files. An item's own page draws a <see cref="MediaItem"/>, which every list
/// carries; this is read for the one page that shows it.
/// </summary>
public sealed record ItemMetadata
{
    /// <summary>The item as its own page has it: the name, overview, genres, ratings, dates added.</summary>
    public required MediaItem Item { get; init; }

    public string? OriginalTitle { get; init; }
    /// <summary>The name to sort by, when somebody set one; the server works one out otherwise.</summary>
    public string? SortTitle { get; init; }
    public string? Tagline { get; init; }

    /// <summary>When it came out: a film's release, a series' first episode, an episode's broadcast.</summary>
    public DateTimeOffset? Released { get; init; }
    public DateTimeOffset? Ended { get; init; }
    /// <summary>For a series, the weekdays it airs on, and when.</summary>
    public IReadOnlyList<string> AirDays { get; init; } = [];
    public string? AirTime { get; init; }

    /// <summary>The critics' score, 0–100.</summary>
    public float? CriticRating { get; init; }
    public IReadOnlyList<string> Studios { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> Countries { get; init; } = [];
    public string? OriginalLanguage { get; init; }

    /// <summary>The ids it goes by elsewhere, by the server's name for the place: "Imdb", "Tmdb".</summary>
    public IReadOnlyList<ProviderId> Ids { get; init; } = [];
    /// <summary>Its pages on those sites, web addresses only.</summary>
    public IReadOnlyList<MetadataLink> Links { get; init; } = [];

    /// <summary>True when the server is told to leave all of it as it is, whatever a refresh finds.</summary>
    public bool Locked { get; init; }
    /// <summary>The fields it is told to leave as they are.</summary>
    public IReadOnlyList<string> LockedFields { get; init; } = [];

    /// <summary>Where it is on the server's own disk.</summary>
    public string? Path { get; init; }

    /// <summary>The files behind it, one per version; none for a series or a season.</summary>
    public IReadOnlyList<MediaFile> Files { get; init; } = [];
}

/// <summary>An item's id on another site: <c>("Imdb", "tt0079470")</c>.</summary>
public sealed record ProviderId(string Provider, string Value);

/// <summary>An item's page on another site.</summary>
public sealed record MetadataLink(string Name, Uri Url);

/// <summary>One file (one version) of an item, and the tracks in it.</summary>
public sealed record MediaFile
{
    public string? Name { get; init; }
    public string? Container { get; init; }
    public string? Path { get; init; }
    public long? Size { get; init; }
    public int? BitRate { get; init; }
    public TimeSpan? RunTime { get; init; }
    public IReadOnlyList<MediaFileTrack> Tracks { get; init; } = [];
}

public enum MediaTrackKind { Video, Audio, Subtitle }

/// <summary>One track of a file. The server fills what its probe of the file found, so any of it can be
/// missing.</summary>
public sealed record MediaFileTrack(MediaTrackKind Kind)
{
    /// <summary>The title in the file ("Director's commentary"), not the one the server makes up.</summary>
    public string? Title { get; init; }
    /// <summary>In words where the server says so ("English"), else its tag ("eng").</summary>
    public string? Language { get; init; }
    public string? Codec { get; init; }
    public string? Profile { get; init; }
    public int? BitRate { get; init; }
    public int? BitDepth { get; init; }
    public bool Default { get; init; }
    public bool Forced { get; init; }
    public bool HearingImpaired { get; init; }
    /// <summary>A file of its own beside the video.</summary>
    public bool External { get; init; }

    // Video.
    public int? Width { get; init; }
    public int? Height { get; init; }
    public string? AspectRatio { get; init; }
    public double? FrameRate { get; init; }
    public bool Interlaced { get; init; }
    /// <summary>"SDR", "HDR10", "Dolby Vision with HDR10".</summary>
    public string? DynamicRange { get; init; }
    public string? ColorSpace { get; init; }
    public string? PixelFormat { get; init; }

    // Audio.
    public string? ChannelLayout { get; init; }
    public int? Channels { get; init; }
    public int? SampleRate { get; init; }
}

/// <summary>How much of an item's metadata a refresh reads again: the three modes of Jellyfin's own
/// Refresh metadata dialog.</summary>
public enum MetadataRefreshKind
{
    /// <summary>Look for new and changed files, and read only what those need.</summary>
    Scan,
    /// <summary>Ask every provider again, and fill in what is missing.</summary>
    Missing,
    /// <summary>Ask every provider again and write over what is there, edits included.</summary>
    ReplaceAll,
}

/// <summary>A refresh to ask the server for. The two pictures' switches count only when the providers are
/// asked again; a scan leaves both alone, as Jellyfin's dialog does.</summary>
public sealed record MetadataRefresh(MetadataRefreshKind Kind, bool ReplaceImages = false, bool ReplaceTrickplay = false)
{
    /// <summary>Whether the server saves the item when it is done, changed or not. That moves its stamp
    /// (<see cref="IMediaLibrary.GetMetadataStampAsync"/>), so its end can be seen; a scan that found
    /// nothing leaves no mark.</summary>
    public bool AlwaysSaves => Kind != MetadataRefreshKind.Scan;
}
