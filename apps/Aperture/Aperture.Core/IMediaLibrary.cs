namespace Aperture.Core;

/// <summary>
/// Everything Aperture's views ask of a server, in the app's own vocabulary. One
/// implementation talks to Jellyfin through the official SDK
/// (<see cref="JellyfinLibrary"/>); another is a fixture the headless tests drive
/// (<c>Aperture.Core.Testing.FakeMediaLibrary</c>).
///
/// <para>Every call returns an <see cref="ApertureResult{T}"/> rather than throwing: a
/// server that is off, a token that expired and a film that was deleted are all things a
/// view renders, not exceptions it catches. Only the caller's own cancellation propagates.</para>
///
/// <para>Calls may be made from any thread; nothing here touches the UI.</para>
/// </summary>
public interface IMediaLibrary : IDisposable
{
    ServerInfo Server { get; }
    SignedInUser User { get; }

    /// <summary>The libraries on the home screen, in the user's own order.</summary>
    Task<ApertureResult<IReadOnlyList<LibraryView>>> GetLibrariesAsync(CancellationToken ct = default);

    /// <summary>A page of items. The workhorse: library grids, search, a season's episodes.</summary>
    Task<ApertureResult<ItemPage>> GetItemsAsync(ItemQuery query, CancellationToken ct = default);

    /// <summary>What the user stopped halfway through, most recent first.</summary>
    Task<ApertureResult<IReadOnlyList<MediaItem>>> GetResumeAsync(int limit = 12, CancellationToken ct = default);

    /// <summary>
    /// The next unwatched episode of each series in progress — or, with
    /// <paramref name="seriesId"/>, of that one series, which is what a series page's Play
    /// button plays.
    /// </summary>
    Task<ApertureResult<IReadOnlyList<MediaItem>>> GetNextUpAsync(int limit = 12, string? seriesId = null,
        CancellationToken ct = default);

    /// <summary>
    /// The episode that follows this one, across the season boundary — what auto-play
    /// plays next. Null when this was the last one, or when the item is not an episode.
    ///
    /// <para>Asked of the series rather than worked out from a season's children: only the
    /// server knows the running order once specials, missing episodes and a season that
    /// ends mid-numbering are in play.</para>
    /// </summary>
    Task<ApertureResult<MediaItem?>> GetNextEpisodeAsync(MediaItem episode, CancellationToken ct = default);

    /// <summary>
    /// Series, by when an episode last arrived under them, newest first — lean: no artwork, no
    /// overview, but <see cref="MediaItem.DateLastMediaAdded"/> and the provider ids. The season
    /// watch's first question each time it looks: has anything arrived since the last look?
    /// </summary>
    Task<ApertureResult<ItemPage>> GetSeriesByEpisodeAddedAsync(int startIndex, int limit,
        CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<ItemPage>.Success(ItemPage.Empty));

    /// <summary>
    /// Seasons, lean — number, series, <see cref="MediaItem.FileCount"/>, how many unwatched, date
    /// added — every season the user can see (a page at a time) or, with <paramref name="seriesId"/>,
    /// one series'. What the season watch compares with what it saw last time.
    /// </summary>
    Task<ApertureResult<ItemPage>> GetSeasonsAsync(string? seriesId, int startIndex, int limit,
        CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<ItemPage>.Success(ItemPage.Empty));

    /// <summary>Recently added items in a library, newest first.</summary>
    Task<ApertureResult<IReadOnlyList<MediaItem>>> GetLatestAsync(string libraryId, int limit = 16, CancellationToken ct = default);

    /// <summary>
    /// The genres in one library, in the server's own order. Asked per library because
    /// "Action &amp; Adventure" belongs to the shows and "Film-Noir" to the films, and a
    /// combined list offers filters that match nothing.
    /// </summary>
    Task<ApertureResult<IReadOnlyList<MediaGenre>>> GetGenresAsync(string libraryId, CancellationToken ct = default);

    /// <summary>One item in full — the detail page's overview, cast, ratings.</summary>
    Task<ApertureResult<MediaItem>> GetItemAsync(string itemId, CancellationToken ct = default);

    /// <summary>
    /// Everything the server knows about an item, for the Metadata page. A library that keeps no more
    /// than its lists (the downloads, offline) refuses, and the page is not offered.
    /// </summary>
    Task<ApertureResult<ItemMetadata>> GetMetadataAsync(string itemId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<ItemMetadata>.Fail(ApertureFailureKind.Forbidden, "This library keeps no metadata"));

    /// <summary>
    /// Whether the signed-in user may have the server refresh metadata, which it lets only an
    /// administrator do. A library that cannot say answers no, and nothing offers it.
    /// </summary>
    Task<ApertureResult<bool>> CanRefreshMetadataAsync(CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<bool>.Success(false));

    /// <summary>
    /// Asks the server to refresh the metadata of an item, or of a library and everything in it. The
    /// server queues it and answers at once: that this worked says only that it was asked. When it is
    /// done, <see cref="GetMetadataStampAsync"/> says something else than before.
    /// </summary>
    Task<ApertureResult<bool>> RefreshMetadataAsync(string itemId, MetadataRefresh refresh, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.Forbidden, "Metadata cannot be refreshed here"));

    /// <summary>
    /// A mark of the item as the server last saved it, which moves each time it saves the item and at
    /// nothing else (watching it does not). Compared, never read. Null when the server gives none.
    /// </summary>
    Task<ApertureResult<string?>> GetMetadataStampAsync(string itemId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<string?>.Success(null));

    /// <summary>Where an image lives, for the poster cache to fetch. Never null-checked by
    /// the caller: an item with no tag simply gets no URL.</summary>
    Uri? ImageUrl(string itemId, ImageKind kind, string? tag, int? maxWidth = null, int? maxHeight = null);

    /// <summary>
    /// One sheet of scrubber stills for an item, at one of the widths
    /// <see cref="MediaItem.Trickplay"/> offers, or null when the server has none.
    /// </summary>
    Uri? TrickplayTileUrl(string itemId, int width, int tileIndex) => null;

    /// <summary>A chapter's own still, by its index in the item's chapter list. Null when
    /// the chapter has no image tag — the server extracts them on a schedule, so a fresh
    /// library has chapters long before it has pictures of them.</summary>
    Uri? ChapterImageUrl(string itemId, int chapterIndex, string? tag, int? maxWidth = null, int? maxHeight = null) => null;

    /// <summary>
    /// Opens a playback session: asks the server how this item can be played, and comes
    /// back with the URL to hand the media backend.
    /// </summary>
    /// <param name="maxBitrateBps">A ceiling for the stream, or null for the file as it
    /// is. A ceiling is a request to transcode when the source is bigger than it — which
    /// is the point of having one, and costs the server real work.</param>
    Task<ApertureResult<PlaybackTarget>> StartPlaybackAsync(string itemId, TimeSpan startPosition,
        int? maxBitrateBps = null, CancellationToken ct = default);

    /// <summary>
    /// The original file of a transcode, in the same session: for a transcode the player could
    /// not open, such as an HLS stream over https where the decoder has no TLS of its own
    /// (Android). A ceiling the transcode was asked for no longer holds. A library with no
    /// original to offer gives the transcode back.
    /// </summary>
    PlaybackTarget OriginalFileOf(PlaybackTarget transcode) => transcode;

    /// <summary>Tells the server playback began — this is what puts the app in "now playing".</summary>
    Task<ApertureResult<bool>> ReportStartedAsync(PlaybackTarget target, TimeSpan position, bool paused, CancellationToken ct = default);

    /// <summary>The periodic heartbeat that moves the resume point. Jellyfin's own clients
    /// send this every ten seconds and on every pause, seek and rate change.</summary>
    Task<ApertureResult<bool>> ReportProgressAsync(PlaybackTarget target, TimeSpan position, bool paused, CancellationToken ct = default);

    /// <summary>Ends the session and fixes the resume point where the user left it.</summary>
    Task<ApertureResult<bool>> ReportStoppedAsync(PlaybackTarget target, TimeSpan position, CancellationToken ct = default);

    /// <summary>Marks an item watched or unwatched.</summary>
    Task<ApertureResult<bool>> SetPlayedAsync(string itemId, bool played, CancellationToken ct = default);

    /// <summary>Adds or removes the heart.</summary>
    Task<ApertureResult<bool>> SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct = default);

    /// <summary>
    /// Approves a Quick Connect code as the signed-in user — what the "Quick Connect" page
    /// of Jellyfin's own clients does. Aperture uses it to sign itself into a request
    /// server that asks Jellyfin for a code, so no password has to be typed twice.
    /// </summary>
    Task<ApertureResult<bool>> AuthorizeQuickConnectAsync(string code, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.Forbidden, "Quick Connect is not available"));

    /// <summary>
    /// Whether the signed-in user may download: the server's "Allow media downloading" permission
    /// (docs/design/OFFLINE-DOWNLOADS.md §2). A library that cannot say answers no, and no download
    /// control is shown.
    /// </summary>
    Task<ApertureResult<bool>> CanDownloadAsync(CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<bool>.Success(false));

    /// <summary>
    /// What a download of the item fetches: the original file, its size and type, and the header the
    /// request needs. Asked by the download queue as each download starts or continues.
    /// </summary>
    Task<ApertureResult<Downloads.DownloadOffer>> GetDownloadAsync(string itemId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<Downloads.DownloadOffer>.Fail(ApertureFailureKind.Forbidden,
            "Downloads are not available"));

    /// <summary>
    /// Which kinds the signed-in user may download (docs/design/OFFLINE-DOWNLOADS.md §2): the original
    /// ("Allow media downloading") and a smaller copy (the transcoding permission). A library that
    /// says only <see cref="CanDownloadAsync"/> offers originals.
    /// </summary>
    async Task<ApertureResult<Downloads.DownloadPermission>> GetDownloadPermissionAsync(CancellationToken ct = default)
    {
        var may = await CanDownloadAsync(ct).ConfigureAwait(false);
        return may.Ok
            ? ApertureResult<Downloads.DownloadPermission>.Success(new Downloads.DownloadPermission(may.Value, false))
            : ApertureResult<Downloads.DownloadPermission>.Fail(may.Failure!);
    }

    /// <summary>
    /// What the sheet before a download offers for an item (§7): the original's size, the file's
    /// height, its audio tracks and its picture subtitles.
    /// </summary>
    Task<ApertureResult<Downloads.DownloadChoices>> GetDownloadChoicesAsync(string itemId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<Downloads.DownloadChoices>.Fail(ApertureFailureKind.Forbidden,
            "Downloads are not available"));

    /// <summary>
    /// What the sheet offers for several items at once (a season, §7): their choices added up
    /// (<see cref="Downloads.DownloadChoices.Combine"/>). One ask per item unless the library can do
    /// better; any that fails fails the lot.
    /// </summary>
    async Task<ApertureResult<Downloads.DownloadChoices>> GetDownloadChoicesAsync(IReadOnlyList<string> itemIds,
        CancellationToken ct = default)
    {
        var each = new List<Downloads.DownloadChoices>();
        foreach (var id in itemIds)
        {
            var one = await GetDownloadChoicesAsync(id, ct).ConfigureAwait(false);
            if (!one.Ok) return one;
            each.Add(one.Value);
        }
        return each.Count == 0
            ? ApertureResult<Downloads.DownloadChoices>.Fail(ApertureFailureKind.NotFound, "Nothing to download")
            : ApertureResult<Downloads.DownloadChoices>.Success(Downloads.DownloadChoices.Combine(each));
    }

    /// <summary>
    /// A smaller copy of the item, made by the server as an HLS transcode (§2): the playlist the queue
    /// fetches its segments from, and where to say it is done. Asked by the queue as the copy starts or
    /// continues; each ask is a new transcode, which makes the same segments.
    /// </summary>
    Task<ApertureResult<Downloads.SmallerCopyOffer>> GetSmallerCopyAsync(string itemId, Downloads.DownloadRequest request,
        CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<Downloads.SmallerCopyOffer>.Fail(ApertureFailureKind.Forbidden,
            "Smaller copies are not available"));

    /// <summary>
    /// Writes where the user is in an item, whether it is watched and when it was last watched:
    /// what a watch made offline leaves for the server once it can be reached
    /// (docs/design/OFFLINE-DOWNLOADS.md §6). A watched item's resume point goes, as the server's
    /// own does. A library that cannot write refuses, and the record waits.
    /// </summary>
    Task<ApertureResult<bool>> WriteUserDataAsync(string itemId, TimeSpan position, bool played,
        DateTimeOffset lastPlayed, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.Forbidden, "This library keeps no watch state"));

    /// <summary>The stretches of an item its server has marked: intro, recap, credits and so on. None from a
    /// server without a plugin that marks them, which is most (<see cref="MediaSegments"/>).</summary>
    Task<ApertureResult<IReadOnlyList<MediaSegment>>> GetSegmentsAsync(string itemId, CancellationToken ct = default) =>
        Task.FromResult(ApertureResult<IReadOnlyList<MediaSegment>>.Success([]));
}
