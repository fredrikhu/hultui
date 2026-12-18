namespace Aperture.Core.Downloads;

/// <summary>
/// What the download queue asks of the device it runs on (docs/design/OFFLINE-DOWNLOADS.md §1): where
/// the files go and how much room is left, whether the network costs money, keeping the machine
/// awake while bytes move, and showing progress outside the app. The desktop app and the Android
/// app each implement it; a device with none (a TV) gets no download controls at all.
/// </summary>
public interface IDownloadPlatform
{
    /// <summary>The folder new downloads go under. Each account has its own folder inside it.</summary>
    string StorageRoot { get; }

    /// <summary>Where downloads can go, the device's own first (§3): Android lists a memory card when
    /// there is one. The desktop's own folder choice is the app's, not the platform's.</summary>
    IReadOnlyList<DownloadStorage> Storages => [new DownloadStorage(StorageRoot, "This device")];

    /// <summary>Free bytes on the volume that holds <paramref name="path"/>, or null when the
    /// device will not say.</summary>
    long? FreeBytes(string path);

    /// <summary>Whether the network in use is metered: mobile data, or a phone's hotspot.</summary>
    bool IsMetered { get; }

    /// <summary>Raised, on any thread, when the network comes, goes or changes kind.</summary>
    event Action? NetworkChanged;

    /// <summary>Keeps the device from sleeping until the returned handle is disposed. Held while
    /// bytes move, let go between items and while the queue waits.</summary>
    IDisposable KeepAwake();

    /// <summary>Shows the queue's state outside the app (Android's notification). Called on any
    /// thread, at most a few times a second.</summary>
    void ShowProgress(DownloadQueueStatus status);

    /// <summary>Whether <see cref="ShowProgress"/> shows anything. False on the desktop, which has no
    /// notification: the queue then works out no status while bytes move, as each copies every record
    /// (plan 17 round 22: 42.6 KB twice a second at 212 records). It still says when the queue is idle.</summary>
    bool ShowsProgress => true;
}

/// <summary>The queue in a line: what runs, how far, and how many wait.</summary>
/// <param name="Running">The item whose bytes are moving, or null.</param>
/// <param name="Fraction">How far it is, 0–1, when its size is known.</param>
/// <param name="Waiting">How many wait behind it.</param>
/// <param name="Wait">Why nothing moves, when nothing does.</param>
public sealed record DownloadQueueStatus(DownloadedItem? Running, double? Fraction, int Waiting, DownloadWait Wait)
{
    public static readonly DownloadQueueStatus Idle = new(null, null, 0, DownloadWait.None);
}
