using Jellyfin.Sdk;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Kiota.Http.HttpClientLibrary;
using RefreshMode = Jellyfin.Sdk.Generated.Items.Item.Refresh.MetadataRefreshMode;

namespace Aperture.Core;

/// <summary>
/// <see cref="IMediaLibrary"/> over the official Jellyfin SDK. Owns the HTTP client, the
/// Kiota adapter and the generated client for one signed-in session; disposing it closes
/// the connection pool.
///
/// <para>Everything the SDK returns is mapped to Aperture's own records here and nowhere
/// else — no <c>BaseItemDto</c> escapes this file. Two payload shapes get special care:
/// image tags arrive as an untyped bag (Kiota models a free-form object as
/// <c>AdditionalData</c>), and ticks are 100-nanosecond units, which is exactly a
/// <see cref="TimeSpan"/> tick, so the conversion is a constructor rather than arithmetic.</para>
/// </summary>
public sealed class JellyfinLibrary : IMediaLibrary
{
    private readonly JellyfinApiClient _client;
    private readonly HttpClientRequestAdapter _adapter;
    private readonly HttpClient _http;
    private readonly DeviceIdentity _device;
    private bool _disposed;

    /// <summary>What every list asks for. Genres are in here because the list layout puts
    /// them under the title and a second request per row would be absurd; they cost a few
    /// words per item.</summary>
    private static readonly ItemFields[] ListFields =
        [ItemFields.PrimaryImageAspectRatio, ItemFields.Overview, ItemFields.Genres];

    private static readonly ItemFields[] DetailFields =
        [ItemFields.PrimaryImageAspectRatio, ItemFields.Overview, ItemFields.Genres, ItemFields.Studios,
         ItemFields.People, ItemFields.MediaSources, ItemFields.Taglines, ItemFields.Chapters,
         ItemFields.Trickplay, ItemFields.ProviderIds];

    private static readonly ImageType[] ListImages = [ImageType.Primary, ImageType.Backdrop, ImageType.Thumb];

    /// <summary>What the season watch asks of a series: when an episode last arrived, and the ids
    /// that outlive a re-added library (a muted series is matched on them).</summary>
    private static readonly ItemFields[] SeriesWatchFields = [ItemFields.DateLastMediaAdded, ItemFields.ProviderIds];

    /// <summary>What the season watch asks of a season: the date added, and the count of episodes
    /// with a file — the server's recursive count, which leaves out missing episodes, as its count
    /// of unwatched ones does.</summary>
    private static readonly ItemFields[] SeasonWatchFields = [ItemFields.DateCreated, ItemFields.RecursiveItemCount];

    internal JellyfinLibrary(ServerInfo server, SignedInUser user, DeviceIdentity device,
        JellyfinApiClient client, HttpClientRequestAdapter adapter, HttpClient http)
    {
        Server = server;
        User = user;
        _device = device;
        _client = client;
        _adapter = adapter;
        _http = http;
    }

    public ServerInfo Server { get; }
    public SignedInUser User { get; }

    /// <summary>The device this session identifies as — the settings file keeps it so the
    /// same id comes back next run.</summary>
    public DeviceIdentity Device => _device;

    public async Task<ApertureResult<IReadOnlyList<LibraryView>>> GetLibrariesAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _client.UserViews.GetAsync(q => q.QueryParameters.UserId = User.Id, ct)
                .ConfigureAwait(false);
            var views = (result?.Items ?? [])
                .Where(v => v.Id is not null)
                .Select(v => new LibraryView(
                    v.Id!.Value.ToString("N"),
                    v.Name ?? "Library",
                    MapLibraryKind(v.CollectionType),
                    PrimaryTag(v)))
                .ToList();
            return ApertureResult<IReadOnlyList<LibraryView>>.Success(views);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<IReadOnlyList<LibraryView>>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<ItemPage>> GetItemsAsync(ItemQuery query, CancellationToken ct = default)
    {
        try
        {
            var result = await _client.Items.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                if (ParseId(query.ParentId) is { } parent) p.ParentId = parent;
                p.StartIndex = query.StartIndex;
                p.Limit = query.Limit;
                p.Recursive = query.Recursive;
                p.SortBy = [MapSort(query.Sort)];
                p.SortOrder = [query.Descending ? SortOrder.Descending : SortOrder.Ascending];
                p.Fields = ListFields;
                p.EnableImageTypes = ListImages;
                p.ImageTypeLimit = 1;
                p.EnableUserData = true;
                p.EnableTotalRecordCount = true;
                if (!string.IsNullOrWhiteSpace(query.SearchTerm)) p.SearchTerm = query.SearchTerm;
                if (query.Kinds.Count > 0) p.IncludeItemTypes = [.. query.Kinds.Select(MapKind)];
                if (query.Played is { } played) p.IsPlayed = played;
                if (query.Favorite is { } fav) p.IsFavorite = fav;
                if (ParseId(query.PersonId) is { } person) p.PersonIds = [person];
                if (ParseId(query.GenreId) is { } genre) p.GenreIds = [genre];
            }, ct).ConfigureAwait(false);

            var items = (result?.Items ?? []).Select(Map).ToList();
            return ApertureResult<ItemPage>.Success(
                new ItemPage(items, result?.TotalRecordCount ?? items.Count, result?.StartIndex ?? query.StartIndex));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<ItemPage>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<ItemPage>> GetSeriesByEpisodeAddedAsync(int startIndex, int limit,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _client.Items.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                p.IncludeItemTypes = [BaseItemKind.Series];
                p.Recursive = true;
                p.StartIndex = startIndex;
                p.Limit = limit;
                // The server's "date episode added" sort, newest first; the name breaks ties so
                // pages of a sweep neither repeat nor skip a series.
                p.SortBy = [ItemSortBy.DateLastContentAdded, ItemSortBy.SortName];
                p.SortOrder = [SortOrder.Descending, SortOrder.Ascending];
                p.Fields = SeriesWatchFields;
                p.EnableImages = false;
                p.EnableUserData = false;
                p.EnableTotalRecordCount = true;
            }, ct).ConfigureAwait(false);
            var items = (result?.Items ?? []).Select(Map).ToList();
            return ApertureResult<ItemPage>.Success(
                new ItemPage(items, result?.TotalRecordCount ?? items.Count, result?.StartIndex ?? startIndex));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<ItemPage>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<ItemPage>> GetSeasonsAsync(string? seriesId, int startIndex, int limit,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _client.Items.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                if (ParseId(seriesId) is { } series) p.ParentId = series;
                p.IncludeItemTypes = [BaseItemKind.Season];
                p.Recursive = true;
                p.StartIndex = startIndex;
                p.Limit = limit;
                // A stable order, so the pages of a sweep neither repeat nor skip a season.
                p.SortBy = [ItemSortBy.SeriesSortName, ItemSortBy.SortName];
                p.SortOrder = [SortOrder.Ascending, SortOrder.Ascending];
                p.Fields = SeasonWatchFields;
                p.EnableImages = false;
                // The watched state is the point: a season's unwatched count comes with it.
                p.EnableUserData = true;
                p.EnableTotalRecordCount = true;
            }, ct).ConfigureAwait(false);
            var items = (result?.Items ?? []).Select(Map).ToList();
            return ApertureResult<ItemPage>.Success(
                new ItemPage(items, result?.TotalRecordCount ?? items.Count, result?.StartIndex ?? startIndex));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<ItemPage>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<IReadOnlyList<MediaItem>>> GetResumeAsync(int limit = 12, CancellationToken ct = default)
    {
        try
        {
            var result = await _client.UserItems.Resume.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                p.Limit = limit;
                p.Fields = ListFields;
                p.EnableImageTypes = ListImages;
                p.ImageTypeLimit = 1;
                p.EnableUserData = true;
                p.MediaTypes = [MediaType.Video];
            }, ct).ConfigureAwait(false);
            return ApertureResult<IReadOnlyList<MediaItem>>.Success((result?.Items ?? []).Select(Map).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<IReadOnlyList<MediaItem>>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<IReadOnlyList<MediaItem>>> GetNextUpAsync(int limit = 12, string? seriesId = null,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _client.Shows.NextUp.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                p.Limit = limit;
                if (ParseId(seriesId) is { } series) p.SeriesId = series;
                p.Fields = ListFields;
                p.EnableImageTypes = ListImages;
                p.ImageTypeLimit = 1;
                p.EnableUserData = true;
                // An episode already half-watched belongs in Continue watching, not here.
                p.EnableResumable = false;
            }, ct).ConfigureAwait(false);
            return ApertureResult<IReadOnlyList<MediaItem>>.Success((result?.Items ?? []).Select(Map).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<IReadOnlyList<MediaItem>>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<MediaItem?>> GetNextEpisodeAsync(MediaItem episode, CancellationToken ct = default)
    {
        if (episode.Kind != MediaKind.Episode || ParseId(episode.SeriesId) is not { } series)
            return ApertureResult<MediaItem?>.Success(null);
        try
        {
            // StartItemId makes the list begin at this episode, so the next one is the
            // second entry — and because the list is the whole series, the last episode of
            // a season is followed by the first of the next.
            var result = await _client.Shows[series].Episodes.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                p.StartItemId = ParseId(episode.Id);
                p.Limit = 2;
                p.Fields = ListFields;
                p.EnableImageTypes = ListImages;
                p.ImageTypeLimit = 1;
                p.EnableUserData = true;
            }, ct).ConfigureAwait(false);

            var items = result?.Items ?? [];
            // The first entry is the episode we just watched; anything after it is next.
            var next = items.Count > 1 ? items[1] : null;
            return ApertureResult<MediaItem?>.Success(next is null ? null : Map(next));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<MediaItem?>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>
    /// What arrived in a library most recently — the home screen's shelf per library.
    ///
    /// <para>Deliberately <i>not</i> the server's <c>/Items/Latest</c>, which hides
    /// anything the user has played: on a library that has been watched through it returns
    /// nothing at all, and a home screen whose rows disappear as you watch them is a worse
    /// answer than showing what is there. This is the ordinary item query, newest first.</para>
    /// </summary>
    public async Task<ApertureResult<IReadOnlyList<MediaItem>>> GetLatestAsync(string libraryId, int limit = 16,
        CancellationToken ct = default)
    {
        var page = await GetItemsAsync(new ItemQuery
        {
            ParentId = libraryId,
            Limit = limit,
            Sort = ItemSort.DateAdded,
            Descending = true,
            Recursive = false,
        }, ct).ConfigureAwait(false);
        return page.Ok
            ? ApertureResult<IReadOnlyList<MediaItem>>.Success(page.Value.Items)
            : page.As<IReadOnlyList<MediaItem>>();
    }

    public async Task<ApertureResult<IReadOnlyList<MediaGenre>>> GetGenresAsync(string libraryId,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _client.Genres.GetAsync(q =>
            {
                q.QueryParameters.UserId = User.Id;
                if (ParseId(libraryId) is { } parent) q.QueryParameters.ParentId = parent;
            }, ct).ConfigureAwait(false);

            var genres = (result?.Items ?? [])
                .Where(g => g.Id is not null && !string.IsNullOrEmpty(g.Name))
                .Select(g => new MediaGenre(g.Id!.Value.ToString("N"), g.Name!))
                .ToList();
            return ApertureResult<IReadOnlyList<MediaGenre>>.Success(genres);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<IReadOnlyList<MediaGenre>>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<MediaItem>> GetItemAsync(string itemId, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return ApertureResult<MediaItem>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id");
        try
        {
            var dto = await _client.Items[id].GetAsync(q =>
            {
                q.QueryParameters.UserId = User.Id;
            }, ct).ConfigureAwait(false);
            // The single-item endpoint sends the heavy fields (people, chapters, media
            // sources) without being asked; a list query never does, which is why
            // MediaItem.People is empty everywhere except here.
            if (dto is null)
                return ApertureResult<MediaItem>.Fail(ApertureFailureKind.NotFound, "No such item");
            return ApertureResult<MediaItem>.Success(Map(dto));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<MediaItem>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    // ── Metadata ─────────────────────────────────────────────────────────

    public Task<ApertureResult<ItemMetadata>> GetMetadataAsync(string itemId, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<ItemMetadata>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id"));
        return Read(async () =>
        {
            // The endpoint for one item sends every field there is.
            var dto = await _client.Items[id].GetAsync(q => q.QueryParameters.UserId = User.Id, ct).ConfigureAwait(false);
            return dto is null
                ? ApertureResult<ItemMetadata>.Fail(ApertureFailureKind.NotFound, "No such item")
                : ApertureResult<ItemMetadata>.Success(MapMetadata(dto));
        }, ct);
    }

    /// <summary>The server lets administrators refresh and nobody else. An API-key session has no user to
    /// ask about, and is told no, as with downloads.</summary>
    public Task<ApertureResult<bool>> CanRefreshMetadataAsync(CancellationToken ct = default) => Read(async () =>
    {
        var me = await _client.Users.Me.GetAsync(cancellationToken: ct).ConfigureAwait(false);
        return ApertureResult<bool>.Success(me?.Policy?.IsAdministrator == true);
    }, ct);

    /// <summary>The same parameters as Jellyfin's own dialog sends for each of its modes: a scan is the
    /// server's <c>Default</c>, the other two its <c>FullRefresh</c>.</summary>
    public Task<ApertureResult<bool>> RefreshMetadataAsync(string itemId, MetadataRefresh refresh, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id"));
        bool full = refresh.Kind != MetadataRefreshKind.Scan;
        return Post(() => _client.Items[id].Refresh.PostAsync(q =>
        {
            var p = q.QueryParameters;
            p.MetadataRefreshMode = full ? RefreshMode.FullRefresh : RefreshMode.Default;
            p.ImageRefreshMode = full ? RefreshMode.FullRefresh : RefreshMode.Default;
            p.ReplaceAllMetadata = refresh.Kind == MetadataRefreshKind.ReplaceAll;
            p.ReplaceAllImages = full && refresh.ReplaceImages;
            p.RegenerateTrickplay = full && refresh.ReplaceTrickplay;
        }, ct), ct);
    }

    /// <summary>The item's <c>Etag</c>, which the server makes of when it last saved the item and nothing
    /// else, asked for alone: the look a refresh's watch takes every few seconds.</summary>
    public Task<ApertureResult<string?>> GetMetadataStampAsync(string itemId, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<string?>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id"));
        return Read(async () =>
        {
            var result = await _client.Items.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                p.Ids = [id];
                p.Fields = [ItemFields.Etag];
                p.EnableImages = false;
                p.EnableUserData = false;
                p.EnableTotalRecordCount = false;
            }, ct).ConfigureAwait(false);
            return result?.Items is { Count: > 0 } items
                ? ApertureResult<string?>.Success(items[0].Etag)
                : ApertureResult<string?>.Fail(ApertureFailureKind.NotFound, "No such item");
        }, ct);
    }

    public Task<ApertureResult<IReadOnlyList<MediaSegment>>> GetSegmentsAsync(string itemId, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<IReadOnlyList<MediaSegment>>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id"));
        return Read(async () =>
        {
            var result = await _client.MediaSegments[id].GetAsync(cancellationToken: ct).ConfigureAwait(false);
            return ApertureResult<IReadOnlyList<MediaSegment>>.Success(MapSegments(result?.Items));
        }, ct);
    }

    /// <summary>The server's segments. One it cannot name ("Unknown") is no use: there is nothing to call the
    /// button that skips it.</summary>
    internal static IReadOnlyList<MediaSegment> MapSegments(IEnumerable<MediaSegmentDto>? segments)
    {
        var known = new List<MediaSegment>();
        foreach (var dto in segments ?? [])
        {
            SegmentKind? kind = dto.Type switch
            {
                MediaSegmentDto_Type.Intro => SegmentKind.Intro,
                MediaSegmentDto_Type.Recap => SegmentKind.Recap,
                MediaSegmentDto_Type.Commercial => SegmentKind.Commercial,
                MediaSegmentDto_Type.Preview => SegmentKind.Preview,
                MediaSegmentDto_Type.Outro => SegmentKind.Credits,
                _ => null,
            };
            if (kind is { } what && dto.StartTicks is { } start && dto.EndTicks is { } end)
                known.Add(new MediaSegment(what, new TimeSpan(start), new TimeSpan(end)));
        }
        return MediaSegments.Tidy(known);
    }

    /// <summary>A call whose failure is an answer. A request that ran out of time is one too: only the
    /// caller's own cancelling is thrown.</summary>
    private async Task<ApertureResult<T>> Read<T>(Func<Task<ApertureResult<T>>> call, CancellationToken ct)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return ApertureResult<T>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    internal static ItemMetadata MapMetadata(BaseItemDto dto) => new()
    {
        Item = Map(dto),
        OriginalTitle = Words(dto.OriginalTitle),
        SortTitle = Words(dto.ForcedSortName),
        Tagline = Words(dto.Taglines?.FirstOrDefault()),
        Released = dto.PremiereDate,
        Ended = dto.EndDate,
        AirDays = (dto.AirDays ?? []).Where(d => d is not null).Select(d => d!.Value.ToString()).ToList(),
        AirTime = Words(dto.AirTime),
        CriticRating = dto.CriticRating,
        Studios = (dto.Studios ?? []).Select(s => s.Name).OfType<string>().Where(n => n.Length > 0).ToList(),
        Tags = dto.Tags ?? [],
        Countries = dto.ProductionLocations ?? [],
        OriginalLanguage = Words(dto.OriginalLanguage),
        Ids = (dto.ProviderIds?.AdditionalData ?? new Dictionary<string, object>())
            .Select(p => (p.Key, Value: Tag(dto.ProviderIds!.AdditionalData, p.Key)))
            .Where(p => p.Value is not null)
            .Select(p => new ProviderId(p.Key, p.Value!))
            .OrderBy(p => p.Provider, StringComparer.OrdinalIgnoreCase).ToList(),
        // Web addresses only: a link is handed to the desktop to open, and what a plugin on the server
        // wrote there could name anything it opens, a program included.
        Links = (dto.ExternalUrls ?? [])
            .Select(u => (u.Name, Url: Uri.TryCreate(u.Url, UriKind.Absolute, out var url) ? url : null))
            .Where(u => u.Name is { Length: > 0 } && u.Url is { Scheme: "http" or "https" })
            .Select(u => new MetadataLink(u.Name!, u.Url!)).ToList(),
        Locked = dto.LockData == true,
        LockedFields = (dto.LockedFields ?? []).Where(f => f is not null).Select(f => f!.Value.ToString()).ToList(),
        Path = Words(dto.Path),
        Files = (dto.MediaSources ?? []).Select(MapFile).ToList(),
    };

    private static MediaFile MapFile(MediaSourceInfo source) => new()
    {
        Name = Words(source.Name),
        Container = Words(source.Container),
        Path = Words(source.Path),
        Size = source.Size is > 0 ? source.Size : null,
        BitRate = source.Bitrate is > 0 ? source.Bitrate : null,
        RunTime = source.RunTimeTicks is { } ticks and > 0 ? new TimeSpan(ticks) : null,
        Tracks = (source.MediaStreams ?? []).Select(MapTrack).OfType<MediaFileTrack>().ToList(),
    };

    /// <summary>A stream as a track; null for the ones that are none (the cover picture in a file, fonts,
    /// data).</summary>
    private static MediaFileTrack? MapTrack(MediaStream stream)
    {
        MediaTrackKind? kind = stream.Type switch
        {
            MediaStream_Type.Video => MediaTrackKind.Video,
            MediaStream_Type.Audio => MediaTrackKind.Audio,
            MediaStream_Type.Subtitle => MediaTrackKind.Subtitle,
            _ => null,
        };
        if (kind is null) return null;
        // Averaged over the file where the stream does not say: a variable rate has only that.
        var rate = stream.ReferenceFrameRate ?? stream.AverageFrameRate ?? stream.RealFrameRate;
        return new MediaFileTrack(kind.Value)
        {
            Title = Words(stream.Title),
            Language = Words(stream.LocalizedLanguage) ?? Words(stream.Language),
            Codec = Words(stream.Codec),
            Profile = Words(stream.Profile),
            BitRate = stream.BitRate is > 0 ? stream.BitRate : null,
            BitDepth = stream.BitDepth is > 0 ? stream.BitDepth : null,
            Default = stream.IsDefault == true,
            Forced = stream.IsForced == true,
            HearingImpaired = stream.IsHearingImpaired == true,
            External = stream.IsExternal == true,
            // A picture subtitle has the size it was drawn at, which says nothing about the picture.
            Width = kind == MediaTrackKind.Video ? stream.Width : null,
            Height = kind == MediaTrackKind.Video ? stream.Height : null,
            AspectRatio = Words(stream.AspectRatio),
            FrameRate = kind == MediaTrackKind.Video && rate is > 0 ? rate : null,
            Interlaced = stream.IsInterlaced == true,
            DynamicRange = kind == MediaTrackKind.Video ? RangeName(stream.VideoRangeType) : null,
            ColorSpace = Words(stream.ColorSpace),
            PixelFormat = Words(stream.PixelFormat),
            ChannelLayout = Words(stream.ChannelLayout),
            Channels = stream.Channels is > 0 ? stream.Channels : null,
            SampleRate = stream.SampleRate is > 0 ? stream.SampleRate : null,
        };
    }

    /// <summary>The picture's dynamic range in words; null when the server does not know. An "EL" is Dolby
    /// Vision's enhancement layer, which changes nothing about what a screen shows of it.</summary>
    internal static string? RangeName(MediaStream_VideoRangeType? range) => range switch
    {
        MediaStream_VideoRangeType.SDR => "SDR",
        MediaStream_VideoRangeType.HDR10 => "HDR10",
        MediaStream_VideoRangeType.HDR10Plus => "HDR10+",
        MediaStream_VideoRangeType.HLG => "HLG",
        MediaStream_VideoRangeType.DOVI or MediaStream_VideoRangeType.DOVIWithEL => "Dolby Vision",
        MediaStream_VideoRangeType.DOVIWithHDR10 => "Dolby Vision with HDR10",
        MediaStream_VideoRangeType.DOVIWithHDR10Plus or MediaStream_VideoRangeType.DOVIWithELHDR10Plus => "Dolby Vision with HDR10+",
        MediaStream_VideoRangeType.DOVIWithHLG => "Dolby Vision with HLG",
        MediaStream_VideoRangeType.DOVIWithSDR => "Dolby Vision with SDR",
        _ => null,
    };

    private static string? Words(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// Image URLs carry the token as a query parameter rather than a header: they are
    /// fetched by a plain <c>HttpClient</c> in the poster cache, and by the media backend
    /// for a poster overlay, neither of which runs through Kiota.
    /// </summary>
    public Uri? ImageUrl(string itemId, ImageKind kind, string? tag, int? maxWidth = null, int? maxHeight = null)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        var name = kind switch
        {
            ImageKind.Backdrop => "Backdrop",
            ImageKind.Thumb => "Thumb",
            ImageKind.Logo => "Logo",
            _ => "Primary",
        };
        var url = $"{Server.Address}/Items/{Uri.EscapeDataString(itemId)}/Images/{name}?quality=90";
        if (tag is { Length: > 0 }) url += $"&tag={Uri.EscapeDataString(tag)}";
        if (maxWidth is { } w) url += $"&fillWidth={w}";
        if (maxHeight is { } h) url += $"&fillHeight={h}";
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;
    }

    /// <summary>
    /// One sheet of scrubber stills. Unlike artwork, this is behind the session: the
    /// caller must send the <c>Authorization</c> header, because the server refuses the
    /// token as a query parameter — <c>?api_key=</c> comes back 401.
    /// </summary>
    public Uri? TrickplayTileUrl(string itemId, int width, int tileIndex)
    {
        if (string.IsNullOrEmpty(itemId) || width <= 0 || tileIndex < 0) return null;
        var url = $"{Server.Address}/Videos/{Uri.EscapeDataString(itemId)}/Trickplay/{width}/{tileIndex}.jpg";
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;
    }

    /// <summary>
    /// A chapter's own still. Addressed by the chapter's index rather than by a tag — the
    /// tag only says <i>whether</i> there is one — so the index must be the position in
    /// the item's own chapter list.
    /// </summary>
    public Uri? ChapterImageUrl(string itemId, int chapterIndex, string? tag, int? maxWidth = null, int? maxHeight = null)
    {
        if (string.IsNullOrEmpty(itemId) || chapterIndex < 0 || string.IsNullOrEmpty(tag)) return null;
        var url = $"{Server.Address}/Items/{Uri.EscapeDataString(itemId)}/Images/Chapter/{chapterIndex}"
                + $"?quality=90&tag={Uri.EscapeDataString(tag)}";
        if (maxWidth is { } w) url += $"&fillWidth={w}";
        if (maxHeight is { } h) url += $"&fillHeight={h}";
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;
    }

    public async Task<ApertureResult<PlaybackTarget>> StartPlaybackAsync(string itemId, TimeSpan startPosition,
        int? maxBitrateBps = null, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return ApertureResult<PlaybackTarget>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id");
        try
        {
            // A ceiling only means something if the two paths that ignore it are closed:
            // direct play sends the file, direct stream remuxes it, and both keep the
            // source's bitrate. Asking for a cap is asking the server to re-encode.
            bool capped = maxBitrateBps is > 0;
            var info = await _client.Items[id].PlaybackInfo.PostAsync(new PlaybackInfoDto
            {
                UserId = User.Id,
                StartTimeTicks = startPosition.Ticks,
                // mpv plays essentially any container the server can hand it, so ask for
                // the file itself and let the server transcode only when it insists.
                EnableDirectPlay = !capped,
                EnableDirectStream = !capped,
                EnableTranscoding = true,
                AllowVideoStreamCopy = !capped,
                AllowAudioStreamCopy = !capped,
                AutoOpenLiveStream = true,
                MaxStreamingBitrate = capped ? maxBitrateBps : null,
                // A bitrate on its own is advisory: with no profile to evaluate, the
                // server hands back the file and the ceiling means nothing (measured
                // against 10.10). A profile that can direct-play nothing is what turns
                // "please keep it under this" into a transcode.
                DeviceProfile = capped ? CeilingProfile(maxBitrateBps!.Value) : null,
            }, cancellationToken: ct).ConfigureAwait(false);

            if (info?.MediaSources is not { Count: > 0 } sources)
                return ApertureResult<PlaybackTarget>.Fail(ApertureFailureKind.NotFound,
                    info?.ErrorCode?.ToString() ?? "The server offered no way to play this");

            var source = sources[0];
            var playSessionId = info.PlaySessionId ?? Guid.NewGuid().ToString("N");
            bool transcoding = source.SupportsDirectStream != true && source.TranscodingUrl is { Length: > 0 };

            Uri? url = transcoding
                ? Uri.TryCreate(Server.Address + source.TranscodingUrl, UriKind.Absolute, out var t) ? t : null
                : DirectStreamUrl(itemId, source.Id, source.Container, playSessionId);

            if (url is null)
                return ApertureResult<PlaybackTarget>.Fail(ApertureFailureKind.NotJellyfin,
                    "The server's stream URL could not be read");

            var duration = source.RunTimeTicks is { } ticks ? new TimeSpan(ticks) : (TimeSpan?)null;
            // The file's own times, so only beside the file itself: a transcode's clock can start at
            // the resume point rather than at zero.
            List<PlaybackSubtitle> subtitles = transcoding ? [] : MapExternalSubtitles(Server.Address, itemId, source, User.AccessToken)
                .Select(s => new PlaybackSubtitle(s.Url.AbsoluteUri, s.Title, s.Language)).ToList();
            return ApertureResult<PlaybackTarget>.Success(new PlaybackTarget(
                url, itemId, playSessionId, source.Id, transcoding, startPosition, duration, subtitles));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApertureResult<PlaybackTarget>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>
    /// The profile a capped stream is asked for: nothing may be played directly, and what
    /// comes back is H.264 and AAC in an MPEG-TS stream under the ceiling — the shape every
    /// Jellyfin server can produce, and one mpv opens without a second thought.
    /// </summary>
    private static DeviceProfile CeilingProfile(int maxBitrateBps) => new()
    {
        MaxStreamingBitrate = maxBitrateBps,
        MaxStaticBitrate = maxBitrateBps,
        DirectPlayProfiles = [],
        TranscodingProfiles =
        [
            new TranscodingProfile
            {
                Container = "ts",
                Type = TranscodingProfile_Type.Video,
                VideoCodec = "h264",
                AudioCodec = "aac",
                Protocol = TranscodingProfile_Protocol.Hls,
                Context = TranscodingProfile_Context.Streaming,
            },
        ],
    };

    /// <summary>The original file, byte for byte: <c>static=true</c> is what makes the
    /// server stop deciding and start sending.</summary>
    private Uri? DirectStreamUrl(string itemId, string? sourceId, string? container, string playSessionId)
    {
        var url = $"{Server.Address}/Videos/{Uri.EscapeDataString(itemId)}/stream" +
                  $"?static=true&playSessionId={Uri.EscapeDataString(playSessionId)}" +
                  $"&api_key={Uri.EscapeDataString(User.AccessToken)}";
        if (sourceId is { Length: > 0 }) url += $"&mediaSourceId={Uri.EscapeDataString(sourceId)}";
        if (container is { Length: > 0 }) url += $"&container={Uri.EscapeDataString(container)}";
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;
    }

    public PlaybackTarget OriginalFileOf(PlaybackTarget transcode) =>
        DirectStreamUrl(transcode.ItemId, transcode.MediaSourceId, null, transcode.PlaySessionId) is { } url
            ? transcode with { StreamUrl = url, Transcoding = false }
            : transcode;

    public Task<ApertureResult<bool>> ReportStartedAsync(PlaybackTarget target, TimeSpan position, bool paused,
        CancellationToken ct = default) =>
        Post(() => _client.Sessions.Playing.PostAsync(new PlaybackStartInfo
        {
            ItemId = ParseId(target.ItemId),
            MediaSourceId = target.MediaSourceId,
            PlaySessionId = target.PlaySessionId,
            PositionTicks = position.Ticks,
            IsPaused = paused,
            CanSeek = true,
            PlayMethod = target.Downloaded ? PlaybackStartInfo_PlayMethod.DirectPlay
                : target.Transcoding ? PlaybackStartInfo_PlayMethod.Transcode
                : PlaybackStartInfo_PlayMethod.DirectStream,
        }, cancellationToken: ct), ct);

    public Task<ApertureResult<bool>> ReportProgressAsync(PlaybackTarget target, TimeSpan position, bool paused,
        CancellationToken ct = default) =>
        Post(() => _client.Sessions.Playing.Progress.PostAsync(new PlaybackProgressInfo
        {
            ItemId = ParseId(target.ItemId),
            MediaSourceId = target.MediaSourceId,
            PlaySessionId = target.PlaySessionId,
            PositionTicks = position.Ticks,
            IsPaused = paused,
            CanSeek = true,
            PlayMethod = target.Downloaded ? PlaybackProgressInfo_PlayMethod.DirectPlay
                : target.Transcoding ? PlaybackProgressInfo_PlayMethod.Transcode
                : PlaybackProgressInfo_PlayMethod.DirectStream,
        }, cancellationToken: ct), ct);

    public Task<ApertureResult<bool>> ReportStoppedAsync(PlaybackTarget target, TimeSpan position,
        CancellationToken ct = default) =>
        Post(() => _client.Sessions.Playing.Stopped.PostAsync(new PlaybackStopInfo
        {
            ItemId = ParseId(target.ItemId),
            MediaSourceId = target.MediaSourceId,
            PlaySessionId = target.PlaySessionId,
            PositionTicks = position.Ticks,
        }, cancellationToken: ct), ct);

    public Task<ApertureResult<bool>> SetPlayedAsync(string itemId, bool played, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.NotFound, "Not an item id"));
        return Post(() => played
            ? _client.UserPlayedItems[id].PostAsync(q => q.QueryParameters.UserId = User.Id, ct)
            : _client.UserPlayedItems[id].DeleteAsync(q => q.QueryParameters.UserId = User.Id, ct), ct);
    }

    public Task<ApertureResult<bool>> SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.NotFound, "Not an item id"));
        return Post(() => favorite
            ? _client.UserFavoriteItems[id].PostAsync(q => q.QueryParameters.UserId = User.Id, ct)
            : _client.UserFavoriteItems[id].DeleteAsync(q => q.QueryParameters.UserId = User.Id, ct), ct);
    }

    public async Task<ApertureResult<bool>> AuthorizeQuickConnectAsync(string code, CancellationToken ct = default)
    {
        try
        {
            var approved = await _client.QuickConnect.Authorize
                .PostAsync(q => { q.QueryParameters.Code = code; q.QueryParameters.UserId = User.Id; }, ct)
                .ConfigureAwait(false);
            return ApertureResult<bool>.Success(approved == true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<bool>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>The user's own policy: "Allow media downloading". An API-key session has no user to
    /// ask about, and is told no.</summary>
    public async Task<ApertureResult<bool>> CanDownloadAsync(CancellationToken ct = default)
    {
        try
        {
            var me = await _client.Users.Me.GetAsync(cancellationToken: ct).ConfigureAwait(false);
            return ApertureResult<bool>.Success(me?.Policy?.EnableContentDownloading == true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<bool>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>
    /// The original file, from <c>/Items/{id}/Download</c>: the file as the server keeps it, served
    /// with byte ranges. Its size and type come from the item's first media source. The session's
    /// header goes with it rather than a token in the address, so the address can be logged.
    /// </summary>
    public async Task<ApertureResult<Downloads.DownloadOffer>> GetDownloadAsync(string itemId, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return ApertureResult<Downloads.DownloadOffer>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id");
        try
        {
            var dto = await _client.Items[id].GetAsync(q => q.QueryParameters.UserId = User.Id, ct).ConfigureAwait(false);
            if (dto is null)
                return ApertureResult<Downloads.DownloadOffer>.Fail(ApertureFailureKind.NotFound, "No such item");
            var source = dto.MediaSources is { Count: > 0 } sources ? sources[0] : null;
            if (!Uri.TryCreate($"{Server.Address}/Items/{Uri.EscapeDataString(itemId)}/Download", UriKind.Absolute, out var url))
                return ApertureResult<Downloads.DownloadOffer>.Fail(ApertureFailureKind.NotJellyfin, "The download address could not be made");
            List<Downloads.SubtitleOffer> subtitles = source is null ? [] : MapExternalSubtitles(Server.Address, itemId, source, key: null).ToList();
            return ApertureResult<Downloads.DownloadOffer>.Success(new Downloads.DownloadOffer(
                url, source?.Size is > 0 ? source.Size : null, source?.Container, source?.Id,
                _device.AuthorizationHeader(User.AccessToken), subtitles));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<Downloads.DownloadOffer>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>
    /// The server's subtitle files beside an item's file: text subtitles kept as their own file (an
    /// <c>.srt</c> or <c>.ass</c> beside the film), which the file does not carry, so a player or a
    /// download fetches them on their own (docs/design/OFFLINE-DOWNLOADS.md §2). Picture subtitles
    /// cannot be text and are left out. <paramref name="key"/>: the token the address carries, as
    /// the stream's does, for a player that sends no header; a download sends the header instead.
    /// </summary>
    /// <param name="embeddedToo">The file's own text tracks as well, which the server extracts: for a
    /// smaller copy, which carries none of the file's subtitles.</param>
    internal static IEnumerable<Downloads.SubtitleOffer> MapExternalSubtitles(string address, string itemId,
        MediaSourceInfo source, string? key, bool embeddedToo = false)
    {
        if (source.MediaStreams is not { Count: > 0 } streams || source.Id is not { Length: > 0 } sourceId) yield break;
        foreach (var stream in streams)
        {
            if (stream.Type != MediaStream_Type.Subtitle || (stream.IsExternal != true && !embeddedToo)
                || stream.IsTextSubtitleStream != true || stream.Index is not { } index) continue;
            // ASS keeps its styling; anything else the server turns into SubRip.
            string format = stream.Codec?.ToLowerInvariant() is "ass" or "ssa" ? "ass" : "srt";
            var url = $"{address}/Videos/{Uri.EscapeDataString(itemId)}/{Uri.EscapeDataString(sourceId)}"
                      + $"/Subtitles/{index}/Stream.{format}";
            if (key is { Length: > 0 }) url += $"?api_key={Uri.EscapeDataString(key)}";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
            yield return new Downloads.SubtitleOffer(uri, index, format,
                stream.Language is { Length: > 0 } language ? language : null,
                SubtitleTitle(stream, stream.IsExternal == true ? "External" : "Subtitles"));
        }
    }

    /// <summary>What the menu calls an external subtitle beside its language: its own title and
    /// what it is for, else "External", which tells it from the file's own track in the same
    /// language.</summary>
    private static string SubtitleTitle(MediaStream stream, string otherwise)
    {
        var parts = new List<string>();
        if (stream.Title is { Length: > 0 } title) parts.Add(title);
        if (stream.IsForced == true) parts.Add("Forced");
        if (stream.IsHearingImpaired == true) parts.Add("SDH");
        return parts.Count > 0 ? string.Join(" · ", parts) : otherwise;
    }

    /// <summary>The user's own policy: "Allow media downloading" for originals, and the transcoding
    /// permission for smaller copies (§2). An API-key session has no user to ask about, and is told no.</summary>
    public async Task<ApertureResult<Downloads.DownloadPermission>> GetDownloadPermissionAsync(CancellationToken ct = default)
    {
        try
        {
            var me = await _client.Users.Me.GetAsync(cancellationToken: ct).ConfigureAwait(false);
            return ApertureResult<Downloads.DownloadPermission>.Success(new Downloads.DownloadPermission(
                me?.Policy?.EnableContentDownloading == true, me?.Policy?.EnableVideoPlaybackTranscoding == true));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<Downloads.DownloadPermission>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    public async Task<ApertureResult<Downloads.DownloadChoices>> GetDownloadChoicesAsync(string itemId, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return ApertureResult<Downloads.DownloadChoices>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id");
        try
        {
            var dto = await _client.Items[id].GetAsync(q => q.QueryParameters.UserId = User.Id, ct).ConfigureAwait(false);
            if (dto is null)
                return ApertureResult<Downloads.DownloadChoices>.Fail(ApertureFailureKind.NotFound, "No such item");
            var source = dto.MediaSources is { Count: > 0 } sources ? sources[0] : null;
            var runtime = (source?.RunTimeTicks ?? dto.RunTimeTicks) is { } ticks ? new TimeSpan(ticks) : (TimeSpan?)null;
            return ApertureResult<Downloads.DownloadChoices>.Success(MapDownloadChoices(source, runtime));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<Downloads.DownloadChoices>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>A season's choices in one ask: the items with their media sources, in one query.</summary>
    public async Task<ApertureResult<Downloads.DownloadChoices>> GetDownloadChoicesAsync(IReadOnlyList<string> itemIds,
        CancellationToken ct = default)
    {
        var ids = itemIds.Select(ParseId).ToList();
        if (ids.Count == 0 || ids.Any(i => i is null))
            return ApertureResult<Downloads.DownloadChoices>.Fail(ApertureFailureKind.NotFound, "Not item ids");
        try
        {
            var result = await _client.Items.GetAsync(q =>
            {
                var p = q.QueryParameters;
                p.UserId = User.Id;
                p.Ids = [.. ids.Select(i => (Guid?)i!.Value)];
                p.Fields = [ItemFields.MediaSources];
                p.EnableImages = false;
                p.EnableUserData = false;
            }, ct).ConfigureAwait(false);
            var found = new Dictionary<Guid, Downloads.DownloadChoices>();
            foreach (var dto in result?.Items ?? [])
            {
                if (dto.Id is not { } id) continue;
                var source = dto.MediaSources is { Count: > 0 } sources ? sources[0] : null;
                var runtime = (source?.RunTimeTicks ?? dto.RunTimeTicks) is { } ticks ? new TimeSpan(ticks) : (TimeSpan?)null;
                found[id] = MapDownloadChoices(source, runtime);
            }
            // In the order asked, not the server's: the first item's tracks are the ones offered.
            var each = new List<Downloads.DownloadChoices>(ids.Count);
            foreach (var id in ids)
            {
                if (!found.TryGetValue(id!.Value, out var choices))
                    return ApertureResult<Downloads.DownloadChoices>.Fail(ApertureFailureKind.NotFound, "Some are gone from the server");
                each.Add(choices);
            }
            return ApertureResult<Downloads.DownloadChoices>.Success(Downloads.DownloadChoices.Combine(each));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<Downloads.DownloadChoices>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>What a download's sheet offers from a media source: its size and height, its audio
    /// tracks, and its picture subtitles, which only burning into a copy's picture can keep.</summary>
    internal static Downloads.DownloadChoices MapDownloadChoices(MediaSourceInfo? source, TimeSpan? runtime)
    {
        var streams = source?.MediaStreams ?? [];
        var audio = streams.Where(s => s.Type == MediaStream_Type.Audio && s.Index is not null)
            .Select(s => new Downloads.DownloadTrack(s.Index!.Value, Describe(s, "Audio"),
                s.Language is { Length: > 0 } l ? l : null, s.IsDefault == true))
            .ToList();
        var pictures = streams.Where(s => s.Type == MediaStream_Type.Subtitle && s.IsTextSubtitleStream != true && s.Index is not null)
            .Select(s => new Downloads.DownloadTrack(s.Index!.Value, Describe(s, "Subtitles"),
                s.Language is { Length: > 0 } l ? l : null, s.IsDefault == true))
            .ToList();
        // A wide film's lines undersell it: 1920×800 is a 1080p picture, cropped.
        var video = streams.FirstOrDefault(s => s.Type == MediaStream_Type.Video);
        int? height = video?.Width is > 0 and var width ? Math.Max(video.Height ?? 0, width * 9 / 16) : video?.Height;
        return new Downloads.DownloadChoices(source?.Size is > 0 ? source.Size : null, runtime, height, audio, pictures);

        static string Describe(MediaStream stream, string otherwise) =>
            stream.DisplayTitle is { Length: > 0 } shown ? shown : stream.Title is { Length: > 0 } title ? title : otherwise;
    }

    /// <summary>
    /// A smaller copy (§2): the playback the player asks for when Settings caps the quality, at the copy's
    /// size, with its one audio track and a picture subtitle burned in if chosen. The server answers with
    /// an HLS transcode, which the queue fetches segment by segment.
    /// </summary>
    public async Task<ApertureResult<Downloads.SmallerCopyOffer>> GetSmallerCopyAsync(string itemId,
        Downloads.DownloadRequest request, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return ApertureResult<Downloads.SmallerCopyOffer>.Fail(ApertureFailureKind.NotFound, $"'{itemId}' is not an item id");
        if (request.Quality == Downloads.DownloadQuality.Original)
            return ApertureResult<Downloads.SmallerCopyOffer>.Fail(ApertureFailureKind.Invalid, "The original is not a copy");
        try
        {
            int bitrate = Downloads.DownloadQualities.VideoBitrate(request.Quality) + Downloads.DownloadQualities.AudioBitrate;
            var info = await _client.Items[id].PlaybackInfo.PostAsync(new PlaybackInfoDto
            {
                UserId = User.Id,
                StartTimeTicks = 0,
                EnableDirectPlay = false,
                EnableDirectStream = false,
                EnableTranscoding = true,
                AllowVideoStreamCopy = false,
                AllowAudioStreamCopy = false,
                MaxStreamingBitrate = bitrate,
                MaxAudioChannels = 2,
                AudioStreamIndex = request.AudioStreamIndex,
                // -1: no subtitle in the picture. The text ones are saved as files beside the copy.
                SubtitleStreamIndex = request.BurnSubtitleIndex ?? -1,
                DeviceProfile = CopyProfile(request.Quality, bitrate),
            }, cancellationToken: ct).ConfigureAwait(false);

            if (info?.MediaSources is not { Count: > 0 } sources)
                return ApertureResult<Downloads.SmallerCopyOffer>.Fail(ApertureFailureKind.NotFound,
                    info?.ErrorCode?.ToString() ?? "The server offered no way to copy this");
            var source = sources[0];
            if (source.TranscodingUrl is not { Length: > 0 } transcoding
                || !Uri.TryCreate(Server.Address + transcoding, UriKind.Absolute, out var playlist))
                return ApertureResult<Downloads.SmallerCopyOffer>.Fail(ApertureFailureKind.Forbidden,
                    "The server will not make a smaller copy of this");

            var playSessionId = info.PlaySessionId ?? Guid.NewGuid().ToString("N");
            Uri.TryCreate($"{Server.Address}/Videos/ActiveEncodings?deviceId={Uri.EscapeDataString(_device.DeviceId)}"
                          + $"&playSessionId={Uri.EscapeDataString(playSessionId)}", UriKind.Absolute, out var stop);
            var subtitles = MapExternalSubtitles(Server.Address, itemId, source, key: null, embeddedToo: true).ToList();
            return ApertureResult<Downloads.SmallerCopyOffer>.Success(new Downloads.SmallerCopyOffer(
                playlist, source.Id, _device.AuthorizationHeader(User.AccessToken), stop, subtitles));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<Downloads.SmallerCopyOffer>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    /// <summary>
    /// The profile a smaller copy is asked for: nothing played directly, H.264 and stereo AAC in
    /// MPEG-TS segments, inside the copy's width and height, under its bitrate. A picture subtitle chosen
    /// for the copy is drawn into the picture (<c>Encode</c>); text ones are left out of it.
    /// </summary>
    internal static DeviceProfile CopyProfile(Downloads.DownloadQuality quality, int bitrate) => new()
    {
        MaxStreamingBitrate = bitrate,
        MaxStaticBitrate = bitrate,
        DirectPlayProfiles = [],
        TranscodingProfiles =
        [
            new TranscodingProfile
            {
                Container = "ts",
                Type = TranscodingProfile_Type.Video,
                VideoCodec = "h264",
                AudioCodec = "aac",
                MaxAudioChannels = "2",
                Protocol = TranscodingProfile_Protocol.Hls,
                Context = TranscodingProfile_Context.Streaming,
            },
        ],
        CodecProfiles =
        [
            new CodecProfile
            {
                Type = CodecProfile_Type.Video,
                Conditions =
                [
                    new ProfileCondition
                    {
                        Condition = ProfileCondition_Condition.LessThanEqual,
                        Property = ProfileCondition_Property.Width,
                        Value = Downloads.DownloadQualities.Width(quality).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        IsRequired = false,
                    },
                    new ProfileCondition
                    {
                        Condition = ProfileCondition_Condition.LessThanEqual,
                        Property = ProfileCondition_Property.Height,
                        Value = Downloads.DownloadQualities.Height(quality).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        IsRequired = false,
                    },
                ],
            },
        ],
        SubtitleProfiles =
        [
            .. new[] { "pgssub", "pgs", "dvdsub", "dvbsub", "vobsub", "sub" }
                .Select(f => new SubtitleProfile { Format = f, Method = SubtitleProfile_Method.Encode }),
            .. new[] { "srt", "subrip", "ass", "ssa", "vtt", "webvtt", "mov_text", "ttml" }
                .Select(f => new SubtitleProfile { Format = f, Method = SubtitleProfile_Method.Drop }),
        ],
    };

    /// <summary>
    /// Writes where the user is in an item, whether it is watched, and when it was watched: what
    /// a watch made offline leaves for the server when it is back (§6). On the user's server this
    /// moves a real resume point, so only the sync calls it.
    /// </summary>
    public Task<ApertureResult<bool>> WriteUserDataAsync(string itemId, TimeSpan position, bool played,
        DateTimeOffset lastPlayed, CancellationToken ct = default)
    {
        if (ParseId(itemId) is not { } id)
            return Task.FromResult(ApertureResult<bool>.Fail(ApertureFailureKind.NotFound, "Not an item id"));
        return Post(() => _client.UserItems[id].UserData.PostAsync(new UpdateUserItemDataDto
        {
            PlaybackPositionTicks = played ? 0 : Math.Max(0, position.Ticks),
            Played = played,
            LastPlayedDate = lastPlayed,
        }, q => q.QueryParameters.UserId = User.Id, ct), ct);
    }

    /// <summary>A call whose only interesting outcome is whether it worked. Progress
    /// reports run on a timer, so a failure is classified and handed back rather than
    /// thrown at a caller that has nowhere to put it.</summary>
    private async Task<ApertureResult<bool>> Post(Func<Task> call, CancellationToken ct)
    {
        try
        {
            await call().ConfigureAwait(false);
            return ApertureResult<bool>.Success(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ApertureResult<bool>.Fail(JellyfinConnection.Classify(ex, Server.Host));
        }
    }

    private async Task<ApertureResult<bool>> Post<T>(Func<Task<T>> call, CancellationToken ct) =>
        await Post(async () => { await call().ConfigureAwait(false); }, ct).ConfigureAwait(false);

    // ── Mapping ──────────────────────────────────────────────────────────

    internal static MediaItem Map(BaseItemDto dto) => new()
    {
        Id = dto.Id?.ToString("N") ?? "",
        Name = dto.Name ?? "Untitled",
        Kind = MapKind(dto.Type),
        PrimaryImageTag = PrimaryTag(dto),
        BackdropImageTag = dto.BackdropImageTags is { Count: > 0 } b ? b[0] : null,
        BackdropItemId = dto.ParentBackdropItemId?.ToString("N"),
        PrimaryAspectRatio = dto.PrimaryImageAspectRatio,
        ProductionYear = dto.ProductionYear,
        Overview = dto.Overview,
        RunTime = dto.RunTimeTicks is { } ticks and > 0 ? new TimeSpan(ticks) : null,
        OfficialRating = dto.OfficialRating,
        CommunityRating = dto.CommunityRating,
        Genres = dto.Genres ?? [],
        SeriesId = dto.SeriesId?.ToString("N"),
        SeriesName = dto.SeriesName,
        SeasonId = dto.SeasonId?.ToString("N"),
        SeasonName = dto.SeasonName,
        IndexNumber = dto.IndexNumber,
        ParentIndexNumber = dto.ParentIndexNumber,
        ChildCount = dto.ChildCount ?? dto.RecursiveItemCount,
        TmdbId = int.TryParse(Tag(dto.ProviderIds?.AdditionalData, "Tmdb"), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var tmdb) && tmdb > 0 ? tmdb : null,
        TvdbId = int.TryParse(Tag(dto.ProviderIds?.AdditionalData, "Tvdb"), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var tvdb) && tvdb > 0 ? tvdb : null,
        DateAdded = dto.DateCreated,
        DateLastMediaAdded = dto.DateLastMediaAdded,
        FileCount = dto.RecursiveItemCount,
        SeriesStatus = dto.Type == BaseItemDto_Type.Series ? dto.Status : null,
        People = MapPeople(dto.People),
        Chapters = MapChapters(dto.Chapters),
        Trickplay = MapTrickplay(dto.Trickplay),
        Played = dto.UserData?.Played ?? false,
        ResumePosition = dto.UserData?.PlaybackPositionTicks is { } pos and > 0 ? new TimeSpan(pos) : null,
        PlayedPercentage = dto.UserData?.PlayedPercentage,
        IsFavorite = dto.UserData?.IsFavorite ?? false,
        UnplayedItemCount = dto.UserData?.UnplayedItemCount,
        LastPlayed = dto.UserData?.LastPlayedDate,
    };

    private static IReadOnlyList<MediaPerson> MapPeople(List<BaseItemPerson>? people) =>
        people is null ? [] : people
            .Where(p => p.Id is not null && !string.IsNullOrEmpty(p.Name))
            .Select(p => new MediaPerson(
                p.Id!.Value.ToString("N"),
                p.Name!,
                MapPersonKind(p.Type),
                string.IsNullOrWhiteSpace(p.Role) ? null : p.Role,
                p.PrimaryImageTag))
            .ToList();

    internal static PersonKind MapPersonKind(BaseItemPerson_Type? type) => type switch
    {
        BaseItemPerson_Type.Actor => PersonKind.Actor,
        BaseItemPerson_Type.GuestStar => PersonKind.GuestStar,
        BaseItemPerson_Type.Director => PersonKind.Director,
        BaseItemPerson_Type.Writer => PersonKind.Writer,
        BaseItemPerson_Type.Producer => PersonKind.Producer,
        BaseItemPerson_Type.Composer => PersonKind.Composer,
        _ => PersonKind.Other,
    };

    /// <summary>
    /// Chapter marks, with the two kinds of nonsense a scan can leave behind filtered out:
    /// a mark without a position, and the unnamed ones some encoders write every ten
    /// minutes. A chapter list of "Chapter 1 … Chapter 24" is worse than none.
    /// </summary>
    /// <summary>
    /// The trickplay bag: media source id to width to the sheet's shape. Kiota models
    /// both levels as free-form objects, and hands them over as <c>UntypedObject</c>s
    /// rather than as JSON elements — reading them as <c>JsonElement</c> silently yields
    /// nothing, which looks exactly like a server that has generated no stills.
    ///
    /// <para>Every media source of an item has the same stills, so they are flattened to
    /// one list, widest first; the player picks the width it wants to draw at.</para>
    /// </summary>
    internal static IReadOnlyList<TrickplayInfo> MapTrickplay(BaseItemDto_Trickplay? trickplay)
    {
        if (trickplay?.AdditionalData is not { Count: > 0 } sources) return [];
        var found = new List<TrickplayInfo>();

        foreach (var source in sources.Values)
        {
            if (Fields(source) is not { } bySize) continue;

            foreach (var size in bySize.Values)
            {
                if (Fields(size) is not { } sheet) continue;
                int width = Int(sheet, "Width");
                int height = Int(sheet, "Height");
                if (width <= 0 || height <= 0) continue;
                int interval = Int(sheet, "Interval");
                var info = new TrickplayInfo(
                    width, height,
                    Math.Max(1, Int(sheet, "TileWidth")),
                    Math.Max(1, Int(sheet, "TileHeight")),
                    Int(sheet, "ThumbnailCount"),
                    TimeSpan.FromMilliseconds(interval > 0 ? interval : 10_000));
                if (!found.Any(f => f.Width == info.Width)) found.Add(info);
            }
        }

        return found.OrderByDescending(f => f.Width).ToList();
    }

    /// <summary>The properties of a free-form object, whichever way the serializer
    /// modelled it: Kiota's own node tree, or a raw JSON element.</summary>
    private static Dictionary<string, object?>? Fields(object? value)
    {
        switch (value)
        {
            case Microsoft.Kiota.Abstractions.Serialization.UntypedObject obj:
                return obj.GetValue().ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.OrdinalIgnoreCase);
            case System.Text.Json.JsonElement json when json.ValueKind == System.Text.Json.JsonValueKind.Object:
                return json.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value, StringComparer.OrdinalIgnoreCase);
            case IDictionary<string, object?> map:
                return new Dictionary<string, object?>(map, StringComparer.OrdinalIgnoreCase);
            default:
                return null;
        }
    }

    /// <summary>A whole number out of a free-form field, or 0 when it is missing or is
    /// not a number.</summary>
    private static int Int(Dictionary<string, object?> fields, string name)
    {
        if (!fields.TryGetValue(name, out var value)) return 0;
        return value switch
        {
            Microsoft.Kiota.Abstractions.Serialization.UntypedInteger i => i.GetValue(),
            Microsoft.Kiota.Abstractions.Serialization.UntypedLong l => (int)l.GetValue(),
            Microsoft.Kiota.Abstractions.Serialization.UntypedDouble d => (int)d.GetValue(),
            Microsoft.Kiota.Abstractions.Serialization.UntypedFloat f => (int)f.GetValue(),
            Microsoft.Kiota.Abstractions.Serialization.UntypedDecimal m => (int)m.GetValue(),
            Microsoft.Kiota.Abstractions.Serialization.UntypedString s when int.TryParse(s.GetValue(), out int parsed) => parsed,
            System.Text.Json.JsonElement json when json.ValueKind == System.Text.Json.JsonValueKind.Number
                && json.TryGetInt32(out int fromJson) => fromJson,
            int plain => plain,
            long big => (int)big,
            _ => 0,
        };
    }

    private static IReadOnlyList<MediaChapter> MapChapters(List<ChapterInfo>? chapters) =>
        chapters is null ? [] : chapters
            .Where(c => c.StartPositionTicks is >= 0)
            .Select((c, i) => new MediaChapter(
                new TimeSpan(c.StartPositionTicks!.Value),
                string.IsNullOrWhiteSpace(c.Name) ? $"Chapter {i + 1}" : c.Name!,
                c.ImageTag))
            .ToList();

    /// <summary>
    /// Image tags arrive as a free-form object — <c>{"Primary": "a1b2…"}</c> — which Kiota
    /// models as an untyped <c>AdditionalData</c> bag. The value is a JSON string, but the
    /// serializer hands it over boxed, so it is read defensively rather than cast.
    /// </summary>
    internal static string? PrimaryTag(BaseItemDto dto) => Tag(dto.ImageTags?.AdditionalData, "Primary");

    private static string? Tag(IDictionary<string, object>? tags, string key)
    {
        if (tags is null || !tags.TryGetValue(key, out var value) || value is null) return null;
        return value switch
        {
            string s => s.Length > 0 ? s : null,
            System.Text.Json.JsonElement je when je.ValueKind == System.Text.Json.JsonValueKind.String => je.GetString(),
            // Kiota's untyped nodes: the same trap as the trickplay bag, where reading the
            // wrong shape yields nothing rather than failing.
            Microsoft.Kiota.Abstractions.Serialization.UntypedString us => us.GetValue() is { Length: > 0 } v ? v : null,
            Microsoft.Kiota.Abstractions.Serialization.UntypedNode => null,
            _ => value.ToString(),
        };
    }

    internal static MediaKind MapKind(BaseItemDto_Type? type) => type switch
    {
        BaseItemDto_Type.Movie => MediaKind.Movie,
        BaseItemDto_Type.Series => MediaKind.Series,
        BaseItemDto_Type.Season => MediaKind.Season,
        BaseItemDto_Type.Episode => MediaKind.Episode,
        BaseItemDto_Type.Video or BaseItemDto_Type.MusicVideo or BaseItemDto_Type.Trailer => MediaKind.Video,
        BaseItemDto_Type.BoxSet => MediaKind.BoxSet,
        BaseItemDto_Type.Folder or BaseItemDto_Type.CollectionFolder or BaseItemDto_Type.UserView => MediaKind.Folder,
        BaseItemDto_Type.Person => MediaKind.Person,
        _ => MediaKind.Other,
    };

    internal static BaseItemKind MapKind(MediaKind kind) => kind switch
    {
        MediaKind.Movie => BaseItemKind.Movie,
        MediaKind.Series => BaseItemKind.Series,
        MediaKind.Season => BaseItemKind.Season,
        MediaKind.Episode => BaseItemKind.Episode,
        MediaKind.Video => BaseItemKind.Video,
        MediaKind.BoxSet => BaseItemKind.BoxSet,
        MediaKind.Person => BaseItemKind.Person,
        _ => BaseItemKind.Folder,
    };

    internal static LibraryKind MapLibraryKind(BaseItemDto_CollectionType? type) => type switch
    {
        BaseItemDto_CollectionType.Movies => LibraryKind.Movies,
        BaseItemDto_CollectionType.Tvshows => LibraryKind.TvShows,
        BaseItemDto_CollectionType.Music => LibraryKind.Music,
        BaseItemDto_CollectionType.Musicvideos => LibraryKind.MusicVideos,
        BaseItemDto_CollectionType.Homevideos => LibraryKind.HomeVideos,
        BaseItemDto_CollectionType.Photos => LibraryKind.Photos,
        BaseItemDto_CollectionType.Books => LibraryKind.Books,
        null or BaseItemDto_CollectionType.Unknown => LibraryKind.Mixed,
        _ => LibraryKind.Other,
    };

    internal static ItemSortBy MapSort(ItemSort sort) => sort switch
    {
        ItemSort.DateAdded => ItemSortBy.DateCreated,
        ItemSort.PremiereDate => ItemSortBy.PremiereDate,
        ItemSort.CommunityRating => ItemSortBy.CommunityRating,
        ItemSort.Runtime => ItemSortBy.Runtime,
        ItemSort.Random => ItemSortBy.Random,
        _ => ItemSortBy.SortName,
    };

    /// <summary>Ids travel through the app as 32-character hex, which is how they appear in
    /// the server's own URLs; the SDK wants GUIDs.</summary>
    internal static Guid? ParseId(string? id) =>
        Guid.TryParse(id, out var guid) ? guid : null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _adapter.Dispose();
        _http.Dispose();
    }
}
