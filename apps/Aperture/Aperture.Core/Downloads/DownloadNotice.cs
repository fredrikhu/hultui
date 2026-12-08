namespace Aperture.Core.Downloads;

/// <summary>
/// What Android's download notification says for a state of the queue
/// (docs/design/OFFLINE-DOWNLOADS.md §4), kept here so the wording and the rule for when the download
/// service runs are tested on Windows.
/// </summary>
/// <param name="Title">The notification's first line.</param>
/// <param name="Text">Its second line.</param>
/// <param name="Percent">The bar, 0–100; null for no bar, or a bar that moves without a number.</param>
/// <param name="Downloading">Bytes are moving: the bar shows, and Pause is offered.</param>
/// <param name="Ongoing">The service runs on: the queue has work it can do without the viewer. False is
/// a last word left behind as the service stops (sign in, make room, or open Aperture).</param>
public sealed record DownloadNotice(string Title, string Text, int? Percent, bool Downloading, bool Ongoing)
{
    /// <summary>The notice for <paramref name="status"/>, or null when nothing waits: the service stops
    /// and the notification goes.</summary>
    public static DownloadNotice? For(DownloadQueueStatus status)
    {
        if (status.Running is { } item)
        {
            int? percent = status.Fraction is { } f ? (int)Math.Clamp(f * 100, 0, 100) : null;
            string text = percent is { } p ? $"Downloading · {p} %" : "Downloading";
            if (status.Waiting > 0) text += $" · {status.Waiting} more waiting";
            return new DownloadNotice(TitleOf(item), text, percent, Downloading: true, Ongoing: true);
        }
        if (status.Waiting == 0) return null;
        string downloads = status.Waiting == 1 ? "1 download" : $"{status.Waiting} downloads";
        return status.Wait switch
        {
            DownloadWait.Metered => new($"{downloads} waiting for Wi-Fi",
                "Settings → Downloads can let them use mobile data", null, false, Ongoing: true),
            DownloadWait.Network => new($"{downloads} waiting for the network",
                "They go on when the server can be reached", null, false, Ongoing: true),
            DownloadWait.SignIn => new("Sign in to continue downloads",
                $"{downloads} waiting · the server asked Aperture to sign in again", null, false, Ongoing: false),
            DownloadWait.NoSpace => new("Not enough space for downloads",
                $"{downloads} waiting · free some space, then open Aperture", null, false, Ongoing: false),
            DownloadWait.Suspended => new("Downloads paused",
                $"{downloads} waiting · open Aperture to continue", null, false, Ongoing: false),
            // Between two downloads, or a retry coming.
            _ => new($"{downloads} waiting", "Starting the next one", null, false, Ongoing: true),
        };
    }

    /// <summary>A film by its name; an episode by its series and place: "Series · S1:E3".</summary>
    public static string TitleOf(DownloadedItem item) =>
        item.Kind == MediaKind.Episode && item.SeriesName is { Length: > 0 } series
            ? item.ParentIndexNumber is { } season && item.IndexNumber is { } episode
                ? $"{series} · S{season}:E{episode}"
                : $"{series} · {item.Name}"
            : item.Name;
}
