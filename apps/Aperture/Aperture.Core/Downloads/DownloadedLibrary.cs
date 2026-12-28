namespace Aperture.Core.Downloads;

/// <summary>
/// The downloads as a library: what Aperture browses and plays when the server cannot be reached
/// (docs/design/OFFLINE-DOWNLOADS.md §5). The item page and the player run on it unchanged, as they
/// run on the server: an item is its saved details, a picture is its saved file, playback opens
/// the video file, and the progress reports go to the <see cref="ProgressStore"/> rather than to a
/// server.
///
/// <para>Only finished downloads are in it. A series and a season are made up from the episodes
/// downloaded under them, so an episode's "All of …" and a season's page work offline too.</para>
/// </summary>
public sealed class DownloadedLibrary : IMediaLibrary
{
    private readonly DownloadCatalog _catalog;
    private readonly ProgressStore _progress;

    public DownloadedLibrary(ServerInfo server, SignedInUser user, DownloadCatalog catalog, ProgressStore progress)
    {
        Server = server;
        User = user;
        _catalog = catalog;
        _progress = progress;
    }

    public ServerInfo Server { get; }
    public SignedInUser User { get; }

    /// <summary>Every finished download, as items with their offline watch state.</summary>
    public IReadOnlyList<MediaItem> Items() =>
        Done().Select(r => ToItem(r.Item)).ToList();

    private IEnumerable<DownloadRecord> Done() =>
        _catalog.Snapshot().Where(r => r.State == DownloadState.Done && r.FileName is not null);

    /// <summary>A downloaded item with the watch state that counts now: what was watched offline
    /// since, else what the server said when it was downloaded.</summary>
    private MediaItem ToItem(DownloadedItem item) => ItemOf(item, _progress.Get(item.Id));

    /// <summary>A downloaded item with <paramref name="offline"/>, what was watched offline since, or else what
    /// the server said when it was downloaded.</summary>
    internal static MediaItem ItemOf(DownloadedItem item, ProgressEntry? offline)
    {
        if (offline is not null)
            return item.ToMediaItem(offline.Played, offline.PositionTicks > 0 ? new TimeSpan(offline.PositionTicks) : null);
        return item.ToMediaItem(item.Played, item.ResumeTicks is > 0 and var ticks ? new TimeSpan(ticks) : null);
    }

    public Task<ApertureResult<IReadOnlyList<LibraryView>>> GetLibrariesAsync(CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<IReadOnlyList<LibraryView>>.Success([]));

    public Task<ApertureResult<ItemPage>> GetItemsAsync(ItemQuery query, CancellationToken ct = default)
    {
        IEnumerable<MediaItem> items;
        var episodes = Items().Where(i => i.Kind == MediaKind.Episode).ToList();
        if (query.ParentId is { Length: > 0 } parent && episodes.Any(e => e.SeriesId == parent))
        {
            // A series: the seasons that have an episode downloaded.
            items = SeasonsOf(parent, episodes);
        }
        else if (query.ParentId is { Length: > 0 } season)
        {
            items = episodes.Where(e => SeasonKey(e) == season)
                .OrderBy(e => e.IndexNumber ?? int.MaxValue).ThenBy(e => e.Name, StringComparer.CurrentCulture);
        }
        else
        {
            items = Items();
        }
        if (query.Kinds.Count > 0) items = items.Where(i => query.Kinds.Contains(i.Kind));
        if (query.SearchTerm is { Length: > 0 } term)
            items = items.Where(i => i.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                                     || (i.SeriesName?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false));
        if (query.Played is { } played) items = items.Where(i => i.Played == played);
        var list = items.ToList();
        var page = list.Skip(query.StartIndex).Take(query.Limit).ToList();
        return Task.FromResult(ApertureResult<ItemPage>.Success(new ItemPage(page, list.Count, query.StartIndex)));
    }

    /// <summary>A season's id, or one made from the series and the season's number when the
    /// download did not record it.</summary>
    private static string SeasonKey(MediaItem episode) =>
        episode.SeasonId is { Length: > 0 } id ? id : $"{episode.SeriesId}-season-{episode.ParentIndexNumber ?? 0}";

    private static IEnumerable<MediaItem> SeasonsOf(string seriesId, IReadOnlyList<MediaItem> episodes) =>
        episodes.Where(e => e.SeriesId == seriesId)
            .GroupBy(SeasonKey)
            .Select(g =>
            {
                var first = g.OrderBy(e => e.IndexNumber ?? int.MaxValue).First();
                int? number = first.ParentIndexNumber;
                return new MediaItem
                {
                    Id = g.Key,
                    Name = first.SeasonName is { Length: > 0 } name ? name : number is { } n ? $"Season {n}" : "Episodes",
                    Kind = MediaKind.Season,
                    SeriesId = seriesId,
                    SeriesName = first.SeriesName,
                    IndexNumber = number,
                    ChildCount = g.Count(),
                    UnplayedItemCount = g.Count(e => !e.Played),
                    BackdropItemId = first.BackdropItemId,
                    PrimaryImageTag = null,
                };
            })
            .OrderBy(s => s.IndexNumber ?? int.MaxValue);

    public Task<ApertureResult<IReadOnlyList<MediaItem>>> GetResumeAsync(int limit = 12, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<IReadOnlyList<MediaItem>>.Success(
            Items().Where(i => i.ResumePosition is not null).Take(limit).ToList()));

    public Task<ApertureResult<IReadOnlyList<MediaItem>>> GetNextUpAsync(int limit = 12, string? seriesId = null,
        CancellationToken ct = default)
    {
        var next = Items()
            .Where(i => i.Kind == MediaKind.Episode && !i.Played && (seriesId is null || i.SeriesId == seriesId))
            .GroupBy(i => i.SeriesId)
            .Select(g => g.OrderBy(e => e.ParentIndexNumber ?? 0).ThenBy(e => e.IndexNumber ?? 0).First())
            .Take(limit).ToList();
        return Task.FromResult(ApertureResult<IReadOnlyList<MediaItem>>.Success(next));
    }

    /// <summary>The next downloaded episode of the series, so auto-play goes on offline.</summary>
    public Task<ApertureResult<MediaItem?>> GetNextEpisodeAsync(MediaItem episode, CancellationToken ct = default)
    {
        MediaItem? next = null;
        if (episode.Kind == MediaKind.Episode && episode.SeriesId is { Length: > 0 } series)
        {
            var order = Items()
                .Where(i => i.Kind == MediaKind.Episode && i.SeriesId == series)
                .OrderBy(e => e.ParentIndexNumber ?? 0).ThenBy(e => e.IndexNumber ?? 0).ToList();
            int at = order.FindIndex(e => e.Id == episode.Id);
            if (at >= 0 && at + 1 < order.Count) next = order[at + 1];
        }
        return Task.FromResult(ApertureResult<MediaItem?>.Success(next));
    }

    public Task<ApertureResult<IReadOnlyList<MediaItem>>> GetLatestAsync(string libraryId, int limit = 16,
        CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<IReadOnlyList<MediaItem>>.Success([]));

    public Task<ApertureResult<IReadOnlyList<MediaGenre>>> GetGenresAsync(string libraryId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<IReadOnlyList<MediaGenre>>.Success([]));

    public Task<ApertureResult<IReadOnlyList<MediaSegment>>> GetSegmentsAsync(string itemId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<IReadOnlyList<MediaSegment>>.Success(
            [.. (Done().FirstOrDefault(r => r.ItemId == itemId)?.Item.Segments ?? [])
                .Select(s => new MediaSegment(s.Kind, new TimeSpan(s.StartTicks), new TimeSpan(s.EndTicks)))]));

    public Task<ApertureResult<MediaItem>> GetItemAsync(string itemId, CancellationToken ct = default)
    {
        if (Done().FirstOrDefault(r => r.ItemId == itemId) is { } record)
            return Task.FromResult(ApertureResult<MediaItem>.Success(ToItem(record.Item)));

        // A series or a season, made up from what is downloaded under it.
        var episodes = Items().Where(i => i.Kind == MediaKind.Episode).ToList();
        if (episodes.Where(e => e.SeriesId == itemId).ToList() is { Count: > 0 } ofSeries)
        {
            var first = ofSeries[0];
            return Task.FromResult(ApertureResult<MediaItem>.Success(new MediaItem
            {
                Id = itemId,
                Name = first.SeriesName ?? "Series",
                Kind = MediaKind.Series,
                BackdropItemId = first.BackdropItemId ?? first.Id,
                ChildCount = SeasonsOf(itemId, episodes).Count(),
                UnplayedItemCount = ofSeries.Count(e => !e.Played),
            }));
        }
        if (episodes.Where(e => SeasonKey(e) == itemId).ToList() is { Count: > 0 } ofSeason)
        {
            var season = SeasonsOf(ofSeason[0].SeriesId!, episodes).First(s => s.Id == itemId);
            return Task.FromResult(ApertureResult<MediaItem>.Success(season));
        }
        return Task.FromResult(ApertureResult<MediaItem>.Fail(ApertureFailureKind.NotFound, "Not downloaded"));
    }

    /// <summary>
    /// The saved picture, whatever the tag: an item's poster (an episode's still), and the backdrop,
    /// which an episode asks of its series. Null when nothing was saved, and the page draws its
    /// placeholder.
    /// </summary>
    public Uri? ImageUrl(string itemId, ImageKind kind, string? tag, int? maxWidth = null, int? maxHeight = null)
    {
        var records = Done().ToList();
        string? path = null;
        if (kind == ImageKind.Primary)
        {
            if (records.FirstOrDefault(r => r.ItemId == itemId && r.HasPoster) is { } own)
                path = _catalog.PathOf(own.ItemId, "poster.jpg");
        }
        else
        {
            // An item's own backdrop, or the one saved with any episode of the series asked for.
            var holder = records.FirstOrDefault(r => r.ItemId == itemId && r.HasBackdrop)
                         ?? records.FirstOrDefault(r => r.HasBackdrop
                                                       && (r.Item.BackdropItemId == itemId || r.Item.SeriesId == itemId));
            if (holder is not null) path = _catalog.PathOf(holder.ItemId, "backdrop.jpg");
        }
        return path is not null && File.Exists(path) ? new Uri(path) : null;
    }

    /// <summary>Plays the file. The session id is made here: there is no server to hand one out.</summary>
    public Task<ApertureResult<PlaybackTarget>> StartPlaybackAsync(string itemId, TimeSpan startPosition,
        int? maxBitrateBps = null, CancellationToken ct = default)
    {
        var record = Done().FirstOrDefault(r => r.ItemId == itemId);
        var path = record is null ? null : _catalog.VideoPath(itemId);
        if (record is null || path is null)
            return Task.FromResult(ApertureResult<PlaybackTarget>.Fail(ApertureFailureKind.NotFound,
                "The downloaded file is missing"));
        return Task.FromResult(ApertureResult<PlaybackTarget>.Success(TargetOf(_catalog, record, path, startPosition)));
    }

    /// <summary>A finished download as something to play: its file, its saved subtitle files, and a
    /// session id made here, as no server hands one out. Online it is the same file
    /// (§5), and the server hears of a direct play under this id.</summary>
    public static PlaybackTarget TargetOf(DownloadCatalog catalog, DownloadRecord record, string path, TimeSpan startPosition)
    {
        var runtime = record.Item.RunTimeTicks is { } ticks ? new TimeSpan(ticks) : (TimeSpan?)null;
        return new PlaybackTarget(new Uri(path), record.ItemId, "download-" + Guid.NewGuid().ToString("N"),
            record.MediaSourceId, Transcoding: false, startPosition, runtime, catalog.SubtitlesOf(record), Downloaded: true);
    }

    public Task<ApertureResult<bool>> ReportStartedAsync(PlaybackTarget target, TimeSpan position, bool paused,
        CancellationToken ct = default) => Task.FromResult(ApertureResult<bool>.Success(true));

    public Task<ApertureResult<bool>> ReportProgressAsync(PlaybackTarget target, TimeSpan position, bool paused,
        CancellationToken ct = default) => Record(target, position);

    public Task<ApertureResult<bool>> ReportStoppedAsync(PlaybackTarget target, TimeSpan position,
        CancellationToken ct = default) => Record(target, position);

    private Task<ApertureResult<bool>> Record(PlaybackTarget target, TimeSpan position)
    {
        var record = _catalog.Find(target.ItemId);
        bool wasPlayed = record is not null && ToItem(record.Item).Played;
        _progress.Record(target.ItemId, position, target.Duration, wasPlayed);
        return Task.FromResult(ApertureResult<bool>.Success(true));
    }

    public Task<ApertureResult<bool>> SetPlayedAsync(string itemId, bool played, CancellationToken ct = default)
    {
        _progress.SetPlayed(itemId, played);
        return Task.FromResult(ApertureResult<bool>.Success(true));
    }

    public Task<ApertureResult<bool>> SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.Network, "Favourites need the server"));

    public void Dispose() { }
}
