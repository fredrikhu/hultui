namespace Aperture.Core.Downloads;

/// <summary>
/// A download queue that outlives the app's window, with the session it downloads with. On Android
/// the activity can end while downloads wait (swiped away from the recent apps); the download service
/// keeps the process, and whoever holds this disposes it once the queue is idle
/// (docs/design/OFFLINE-DOWNLOADS.md §4).
/// </summary>
public sealed class DownloadHandoff(DownloadQueue queue, IMediaLibrary library) : IDisposable
{
    public DownloadQueue Queue { get; } = queue;

    /// <summary>The signed-in session the queue fetches through.</summary>
    public IMediaLibrary Library { get; } = library;

    private int _disposed;

    /// <summary>Ends the queue first (it lets go of its file and keeps it for next time), then the session.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        Queue.Dispose();
        Library.Dispose();
    }
}
