using HultUI.Core.Storage;

namespace Aperture.Core;

/// <summary>One film's subtitle offset, for one of its subtitle tracks (docs/design/SYNC-OFFSETS.md §4).</summary>
public sealed class SubtitleOffset
{
    public string ItemId { get; set; } = "";
    /// <summary>The track as <see cref="SubtitleOffsetStore.TrackKey"/> names it.</summary>
    public string Track { get; set; } = "";
    /// <summary>Positive: the subtitles show later.</summary>
    public double Seconds { get; set; }
    public DateTimeOffset LastUsed { get; set; }
}

/// <summary>The file's contents.</summary>
public sealed class SubtitleOffsetList
{
    public List<SubtitleOffset> Offsets { get; set; } = [];
}

/// <summary>
/// The subtitle offsets set per film and subtitle track, in a file beside the settings
/// (<c>subtitle-offsets.json</c>): the server has no place for them, and the next film's subtitles are
/// timed on their own. Opening a film with a track it has an offset for applies it again; another
/// track starts in sync. The <see cref="Limit"/> most recently used are kept. UI thread.
/// </summary>
public sealed class SubtitleOffsetStore
{
    /// <summary>How many offsets are kept; past it the longest unused goes.</summary>
    public const int Limit = 500;

    private readonly JsonFile<SubtitleOffsetList> _file;
    private SubtitleOffsetList? _list;

    public SubtitleOffsetStore(string folder) =>
        _file = new JsonFile<SubtitleOffsetList>(System.IO.Path.Combine(folder, "subtitle-offsets.json"),
            ApertureJsonContext.Default.SubtitleOffsetList);

    public string Path => _file.Path;

    private SubtitleOffsetList List => _list ??= _file.Load() ?? new SubtitleOffsetList();

    /// <summary>A track's name across sessions: its language and its title. mpv's track number can
    /// change as the server adds or drops an external subtitle file; what the file calls the track
    /// does not.</summary>
    public static string TrackKey(string? language, string title) => $"{language}|{title}";

    /// <summary>The offset kept for this film and track; zero when there is none.</summary>
    public TimeSpan Get(string itemId, string track) =>
        Find(itemId, track) is { } found ? TimeSpan.FromSeconds(found.Seconds) : TimeSpan.Zero;

    /// <summary>Keeps an offset, or forgets it when it is zero, and saves the file.</summary>
    public void Set(string itemId, string track, TimeSpan offset, DateTimeOffset now)
    {
        var list = List.Offsets;
        var found = Find(itemId, track);
        if (offset == TimeSpan.Zero)
        {
            if (found is null) return;
            list.Remove(found);
        }
        else
        {
            if (found is null) list.Add(found = new SubtitleOffset { ItemId = itemId, Track = track });
            found.Seconds = offset.TotalSeconds;
            found.LastUsed = now;
            if (list.Count > Limit)
            {
                list.Sort((a, b) => b.LastUsed.CompareTo(a.LastUsed));
                list.RemoveRange(Limit, list.Count - Limit);
            }
        }
        _file.Save(List);
    }

    private SubtitleOffset? Find(string itemId, string track) =>
        List.Offsets.Find(o => string.Equals(o.ItemId, itemId, StringComparison.Ordinal)
            && string.Equals(o.Track, track, StringComparison.Ordinal));
}
