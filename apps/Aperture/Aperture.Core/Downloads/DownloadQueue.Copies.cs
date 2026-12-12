using System.Net;

namespace Aperture.Core.Downloads;

/// <summary>
/// Smaller copies (docs/design/OFFLINE-DOWNLOADS.md §2): the server re-encodes the item as HLS, and the
/// queue fetches the segments in order and joins them into one file. The playlist lists every segment
/// before the first is made, so the progress is exact, and a copy that stops continues at its next
/// segment: a new transcode makes the same segments.
/// </summary>
public sealed partial class DownloadQueue
{
    /// <summary>How long one segment may take to start arriving: the server makes it as it is asked
    /// for, and the first waits for the encoder to start.</summary>
    public TimeSpan SegmentTimeout { get; set; } = TimeSpan.FromMinutes(3);

    private async Task FetchCopyAsync(IMediaLibrary source, string id, DownloadRecord record, CancellationToken ct)
    {
        // A season's copy carries its audio track by language: this episode's own index, found once and
        // kept, so a copy that continues asks for the same track.
        if (record.AudioStreamIndex is null && record.AudioLanguage is { Length: > 0 } language)
        {
            var choices = await source.GetDownloadChoicesAsync(id, ct).ConfigureAwait(false);
            if (choices.Ok && choices.Value.PreferredAudio(language) is { } track)
            {
                Catalog.Update(id, r => r.AudioStreamIndex = track.Index);
                record = Catalog.Find(id) ?? throw new OperationCanceledException(ct);
            }
        }
        var offerResult = await source.GetSmallerCopyAsync(id, record.Request, ct).ConfigureAwait(false);
        if (!offerResult.Ok) throw DownloadFailure.From(offerResult.Failure!, source.Server.Host);
        var offer = offerResult.Value;
        try
        {
            await DetailAsync(source, record, ct).ConfigureAwait(false);
            var media = await ReadPlaylistAsync(offer, ct).ConfigureAwait(false);

            // An fMP4 copy (HEVC, where the server makes it) joins after its init segment into an .mp4;
            // an MPEG-TS one joins as it is.
            var fileName = media.Init is null ? "video.ts" : "video.mp4";
            int count = media.Segments.Count;
            // Bytes made of other segments than these (the server's segment length changed, or the
            // kind of copy did) are not continued: the joins would not line up.
            bool again = record.SegmentsDone > 0 && (record.SegmentCount != count || record.FileName != fileName);
            long? estimate = DownloadQualities.Estimate(record.Quality, record.Item.RunTimeTicks is { } t ? new TimeSpan(t) : null);
            Catalog.Update(id, r =>
            {
                r.FileName = fileName;
                r.MediaSourceId = offer.MediaSourceId;
                r.SegmentCount = count;
                if (again) { r.SegmentsDone = 0; r.SegmentBytes = 0; r.Bytes = 0; }
                r.TotalBytes ??= estimate;
            });

            Directory.CreateDirectory(Catalog.ItemFolder(id));
            var part = Catalog.PathOf(id, fileName + ".part");
            if (again) File.Delete(part);

            var now = Catalog.Find(id) ?? throw new OperationCanceledException(ct);
            if (now.TotalBytes is { } size)
            {
                long needed = Math.Max(0, size - now.SegmentBytes) + SpareBytes;
                if (_platform.FreeBytes(Catalog.ItemFolder(id)) is { } free && free < needed)
                    throw new DownloadFailure(DownloadWait.NoSpace, "Not enough space");
            }

            await SavePicturesAsync(source, id, offer.Authorization, ct).ConfigureAwait(false);
            await SaveSubtitlesAsync(id, offer.Subtitles, offer.Authorization, ct).ConfigureAwait(false);
            await FetchSegmentsAsync(id, offer, media, part, ct).ConfigureAwait(false);

            var final = Catalog.PathOf(id, fileName);
            File.Move(part, final, overwrite: true);
            long length = new FileInfo(final).Length;
            Catalog.Update(id, r =>
            {
                r.State = DownloadState.Done;
                r.Bytes = length;
                r.TotalBytes = length;
                r.SegmentBytes = length;
                r.CompletedAt = DateTimeOffset.UtcNow;
                r.Error = null;
            });
        }
        finally
        {
            // Done, paused or failed, the server's encoder has nothing more to make for this one.
            if (offer.StopUrl is { } stop) await StopEncodingAsync(stop, offer.Authorization).ConfigureAwait(false);
        }
    }

    /// <summary>The master playlist, then its variant's media playlist: every segment, in order.</summary>
    private async Task<HlsMedia> ReadPlaylistAsync(SmallerCopyOffer offer, CancellationToken ct)
    {
        var at = offer.Playlist;
        var text = await ReadTextAsync(at, offer.Authorization, ct).ConfigureAwait(false);
        if (HlsPlaylist.IsMaster(text))
        {
            at = HlsPlaylist.FirstVariant(text, at)
                 ?? throw new DownloadFailure(DownloadWait.None, "The server's copy lists nothing to fetch");
            text = await ReadTextAsync(at, offer.Authorization, ct).ConfigureAwait(false);
        }
        return HlsPlaylist.Media(text, at)
               ?? throw new DownloadFailure(DownloadWait.None, "The server's copy cannot be saved as one file");
    }

    private async Task<string> ReadTextAsync(Uri url, string? authorization, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (authorization is { Length: > 0 } auth) request.Headers.TryAddWithoutValidation("Authorization", auth);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(SegmentTimeout);
        try
        {
            using var response = await _http.SendAsync(request, deadline.Token).ConfigureAwait(false);
            ThrowFor(response.StatusCode, segment: false);
            return await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DownloadFailure(DownloadWait.Network, "The server took too long to answer");
        }
    }

    /// <summary>
    /// The segments from the first not yet on disk, each appended to <paramref name="part"/>. After each,
    /// the record says how many are joined and how long the file was then: a copy that stops is cut back
    /// to that length and goes on with the next segment.
    /// </summary>
    private async Task FetchSegmentsAsync(string id, SmallerCopyOffer offer, HlsMedia media, string part, CancellationToken ct)
    {
        var record = Catalog.Find(id) ?? throw new OperationCanceledException(ct);
        int next = record.SegmentsDone;
        long at = record.SegmentBytes;
        int count = media.Segments.Count;

        await using var file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read,
            bufferSize: 1, useAsync: true);
        // A file shorter than the record says lost bytes it was said to have: start again. With no
        // segment joined yet there is nothing to keep, not even an init segment.
        if (next == 0 || file.Length < at) { next = 0; at = 0; }
        file.SetLength(at);
        file.Position = at;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        long lastSave = 0, sinceSpaceCheck = 0;
        if (next == 0 && media.Init is { } init)
            at += await AppendAsync(init, offer.Authorization, file, clock, ct).ConfigureAwait(false);

        for (int i = next; i < count; i++)
        {
            long length = await AppendAsync(media.Segments[i], offer.Authorization, file, clock, ct).ConfigureAwait(false);
            at += length;
            sinceSpaceCheck += length;
            int done = i + 1;
            long have = at;
            // The size, from what the segments so far weigh: better than the bitrate's guess once a few
            // are in, as a quiet scene is far smaller than the ceiling.
            long? total = done >= 3 ? Math.Max(have, have * count / done) : null;

            long now = clock.ElapsedMilliseconds;
            bool save = now - lastSave >= 5000 || done == count;
            if (save)
            {
                lastSave = now;
                // The bytes reach the disk before the record says they are there.
                await file.FlushAsync(ct).ConfigureAwait(false);
            }
            Catalog.Update(id, r =>
            {
                r.SegmentsDone = done;
                r.SegmentBytes = have;
                r.Bytes = have;
                if (total is { } t) r.TotalBytes = t;
            }, save: save);

            if (sinceSpaceCheck >= 64L * 1024 * 1024)
            {
                sinceSpaceCheck = 0;
                if (_platform.FreeBytes(Catalog.ItemFolder(id)) is { } free && free < FloorBytes)
                    throw new DownloadFailure(DownloadWait.NoSpace, "Not enough space");
            }
        }
        await file.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>One segment's bytes, appended to <paramref name="file"/>. Returns how many.</summary>
    private async Task<long> AppendAsync(Uri url, string? authorization, FileStream file,
        System.Diagnostics.Stopwatch clock, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (authorization is { Length: > 0 } auth) request.Headers.TryAddWithoutValidation("Authorization", auth);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(SegmentTimeout);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DownloadFailure(DownloadWait.Network, "The server took too long to make the copy");
        }
        using (response)
        {
            ThrowFor(response.StatusCode, segment: true);
            long start = file.Position;
            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[128 * 1024];
            long windowStart = clock.ElapsedMilliseconds, windowBytes = 0;
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            while (true)
            {
                stall.CancelAfter(StallTimeout);
                int read;
                try { read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new DownloadFailure(DownloadWait.Network, "The connection stalled");
                }
                if (read == 0) break;
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                windowBytes += read;
                long now = clock.ElapsedMilliseconds;
                if (now - windowStart >= 1000)
                {
                    CountSpeed(windowBytes, now - windowStart);
                    windowStart = now;
                    windowBytes = 0;
                }
            }
            long length = file.Position - start;
            if (response.Content.Headers.ContentLength is { } expected && length != expected)
                throw new DownloadFailure(DownloadWait.Network, "A segment ended early");
            if (length == 0) throw new DownloadFailure(DownloadWait.Network, "The server sent an empty segment");
            return length;
        }
    }

    /// <summary>What an answer's status means for a copy. A segment the server cannot find is one whose
    /// transcode was stopped under it (by the server, or another session's), so it is tried again.</summary>
    private static void ThrowFor(HttpStatusCode status, bool segment)
    {
        switch (status)
        {
            case HttpStatusCode.Unauthorized:
                throw new DownloadFailure(DownloadWait.SignIn, "Sign in to continue downloads");
            case HttpStatusCode.Forbidden:
                throw new DownloadFailure(DownloadWait.None, "Your account may not make copies on this server");
            case HttpStatusCode.NotFound when segment:
                throw new DownloadFailure(DownloadWait.Network, "The server stopped making the copy");
            case HttpStatusCode.NotFound:
                throw new DownloadFailure(DownloadWait.None, "It is no longer on the server");
        }
        if ((int)status >= 500)
            throw new DownloadFailure(DownloadWait.Network, $"The server had a problem ({(int)status})");
        if ((int)status is < 200 or >= 300)
            throw new DownloadFailure(DownloadWait.None, $"The server refused the copy ({(int)status})");
    }

    /// <summary>Tells the server to stop the copy's transcode. Best effort, and not on the download's own
    /// token, which is cancelled when the copy is paused: a server that does not hear stops it on its own
    /// once no segment is asked for.</summary>
    private async Task StopEncodingAsync(Uri url, string? authorization)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, url);
            if (authorization is { Length: > 0 } auth) request.Headers.TryAddWithoutValidation("Authorization", auth);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var _ = await _http.SendAsync(request, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException
                                       or ObjectDisposedException)
        {
        }
    }

    /// <summary>Folds a second's bytes into the speed the pages show.</summary>
    private void CountSpeed(long bytes, long milliseconds)
    {
        double rate = bytes * 1000.0 / Math.Max(1, milliseconds);
        lock (_gate) _speed = _speed <= 0 ? rate : _speed * 0.7 + rate * 0.3;
    }
}
