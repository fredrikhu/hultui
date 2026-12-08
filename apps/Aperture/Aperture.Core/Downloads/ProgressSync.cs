namespace Aperture.Core.Downloads;

/// <summary>
/// Hands watch progress made offline to the server once it answers (docs/design/OFFLINE-DOWNLOADS.md
/// §6), and keeps what a download remembers of the watch state in step with the server, so the pages
/// say the same thing the next time they are offline.
/// </summary>
public sealed class ProgressSync
{
    private readonly DownloadCatalog _catalog;
    private readonly ProgressStore _progress;
    private int _running;

    public ProgressSync(DownloadCatalog catalog, ProgressStore progress)
    {
        _catalog = catalog;
        _progress = progress;
    }

    /// <summary>
    /// Sends each item watched offline, oldest watch first. The server's record is read first: if
    /// it was watched elsewhere since (<see cref="MediaItem.LastPlayed"/> is later), the server's
    /// stands and the offline record goes; otherwise the position, the watched mark and the time are
    /// written. A server that cannot be reached, or that refuses, ends the round with the rest kept for
    /// the next. One round at a time: a second call while one runs does nothing.
    /// </summary>
    public async Task<ProgressSyncResult> SyncAsync(IMediaLibrary library, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return new ProgressSyncResult(0, 0, Finished: false);
        try
        {
            int written = 0, superseded = 0;
            foreach (var entry in _progress.All())
            {
                ct.ThrowIfCancellationRequested();
                var server = await library.GetItemAsync(entry.ItemId, ct).ConfigureAwait(false);
                if (!server.Ok)
                {
                    // An item the server no longer has has nowhere to go.
                    if (server.Failure!.Kind == ApertureFailureKind.NotFound) { _progress.Forget(entry.ItemId, entry.WatchedAt); continue; }
                    return new ProgressSyncResult(written, superseded, Finished: false);
                }

                if (server.Value.LastPlayed is { } elsewhere && elsewhere > entry.WatchedAt)
                {
                    SaveWatchState(entry.ItemId, server.Value.Played, server.Value.ResumePosition);
                    _progress.Forget(entry.ItemId, entry.WatchedAt);
                    superseded++;
                    continue;
                }

                var position = new TimeSpan(entry.PositionTicks);
                var write = await library.WriteUserDataAsync(entry.ItemId, position, entry.Played, entry.WatchedAt, ct)
                    .ConfigureAwait(false);
                if (!write.Ok)
                {
                    if (write.Failure!.Kind == ApertureFailureKind.NotFound) { _progress.Forget(entry.ItemId, entry.WatchedAt); continue; }
                    return new ProgressSyncResult(written, superseded, Finished: false);
                }
                SaveWatchState(entry.ItemId, entry.Played, position);
                _progress.Forget(entry.ItemId, entry.WatchedAt);
                written++;
            }
            return new ProgressSyncResult(written, superseded, Finished: true);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>
    /// Ends a play of the downloaded file while online (§5): the server hears of it as of any
    /// playback. The watch is kept as an offline one first, so a server that cannot be reached (the
    /// bad Wi-Fi the file plays through) or a window closed before it answered loses nothing: the
    /// next sync sends it. A server that hears of it has it, and the download remembers the same.
    /// </summary>
    /// <param name="wasPlayed">The item was watched before this sitting, and stays so.</param>
    public async Task<ApertureResult<bool>> ReportStoppedAsync(IMediaLibrary library, PlaybackTarget target,
        TimeSpan position, bool wasPlayed, CancellationToken ct = default)
    {
        var kept = _progress.Record(target.ItemId, position, target.Duration, wasPlayed);
        var result = await library.ReportStoppedAsync(target, position, ct).ConfigureAwait(false);
        if (result.Ok)
        {
            SaveWatchState(target.ItemId, kept.Played, new TimeSpan(kept.PositionTicks));
            _progress.Forget(target.ItemId, kept.WatchedAt);
        }
        return result;
    }

    private void SaveWatchState(string itemId, bool played, TimeSpan? resume) =>
        _catalog.Update(itemId, r => r.Item = r.Item.WithWatchState(played, resume));
}

/// <summary>What a sync round did.</summary>
/// <param name="Written">Offline watches the server now has.</param>
/// <param name="Superseded">Offline watches dropped because the server's was later.</param>
/// <param name="Finished">Every record was dealt with; false when the server stopped answering and
/// some wait for the next round.</param>
public sealed record ProgressSyncResult(int Written, int Superseded, bool Finished);
