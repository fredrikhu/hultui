using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>
/// Downloads by the season, and what shows a download where it is not the subject
/// (docs/design/OFFLINE-DOWNLOADS.md §7): a season page's <b>Download season</b>, which turns into
/// "3 of 10 downloaded" with its menu; the small mark on a downloaded card; and the Downloads page's
/// <b>Delete watched</b>.
/// </summary>
public sealed partial class ApertureApp
{
    /// <summary>The items downloaded in full, for the marks on their cards: made again as a state moves
    /// (<see cref="DownloadsChangedOnUi"/>), so a card asks a set, not the catalogue.</summary>
    private HashSet<string> _downloadedIds = new(StringComparer.Ordinal);

    /// <summary>How many times the set has changed: the library grid's rows keep their cards until
    /// what they show changes (GridRowShape), and a mark is one of those things.</summary>
    private int _downloadedChanges;

    private void CountDownloaded(IReadOnlyList<DownloadRecord>? records)
    {
        var now = records is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : records.Where(r => r.State == DownloadState.Done).Select(r => r.ItemId).ToHashSet(StringComparer.Ordinal);
        if (now.SetEquals(_downloadedIds)) return;
        _downloadedIds = now;
        _downloadedChanges++;
    }

    /// <summary>Whether the item is on this device in full.</summary>
    internal bool IsDownloaded(string itemId) => _downloadedIds.Contains(itemId);

    /// <summary>The mark on a downloaded card's artwork: its top-left corner, opposite the watched tick.</summary>
    private static Element DownloadedMark()
    {
        var badge = Box.New().Width(22).Height(22)
            .CornerRadius(11f)
            .Background(new Color(10, 10, 12, 200))
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center);
        badge.AddChild(Ui.Icon(Icons.Downloaded, 12f, Halide.Text));
        badge.Position.Type = PositionType.Absolute;
        badge.Position.Left = Dimension.Px(Halide.S2);
        badge.Position.Top = Dimension.Px(Halide.S2);
        return badge;
    }

    /// <summary>A card's accessible name, saying "downloaded" when it is.</summary>
    private string CardName(MediaItem item, string name) => IsDownloaded(item.Id) ? name + ", downloaded" : name;

    // ── A season ─────────────────────────────────────────────────────────

    /// <summary>The season's episodes as its page lists them, those that play.</summary>
    private List<MediaItem> SeasonEpisodes() =>
        Children.Where(c => c.Kind == MediaKind.Episode && c.IsPlayable).ToList();

    /// <summary>
    /// A season's Download (§7): <b>Download season</b> while none of its episodes is downloaded or on
    /// its way, then "3 of 10 downloaded" (or "Downloading · 3 of 10"), whose menu downloads the rest,
    /// cancels what is on its way and deletes what is done. Null with no episodes, or nothing to offer.
    /// </summary>
    private Element? SeasonDownloadButton(MediaItem season)
    {
        if (season.Kind != MediaKind.Season || _downloads is not { } queue) return null;
        var episodes = SeasonEpisodes();
        if (episodes.Count == 0) return null;
        var records = episodes.Select(e => queue.Catalog.Find(e.Id)).ToList();
        int done = records.Count(r => r?.State == DownloadState.Done);
        int going = records.Count(r => r is { State: not DownloadState.Done });

        if (done + going == 0)
        {
            if (!CanOfferDownloads) return null;
            var start = Ui.Button(ButtonVariant.Secondary, "Download season",
                () => OpenSeasonSheet(season, episodes), "detail-download-season", Icons.Download);
            start.AccessibleName = $"Download {season.Name}";
            return start;
        }

        string label = going > 0 ? $"Downloading · {done} of {episodes.Count}" : $"{done} of {episodes.Count} downloaded";
        var button = Ui.Button(ButtonVariant.Secondary, label, null, "detail-download-season",
            going > 0 ? Icons.Download : Icons.Downloaded);
        button.AccessibleName = $"{label}, {season.Name}";
        button.ContextMenu(() => SeasonVerbs(season));
        button.OnClick(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));
        return button;
    }

    /// <summary>The season button's menu, from the catalogue as it is when the menu opens.</summary>
    internal List<ContextMenuItem> SeasonVerbs(MediaItem season)
    {
        var verbs = new List<ContextMenuItem>();
        if (_downloads is not { } queue) return verbs;
        var episodes = SeasonEpisodes();
        var records = episodes.Select(e => queue.Catalog.Find(e.Id)).ToList();
        var missing = episodes.Where((_, i) => records[i] is null).ToList();
        var going = records.Where(r => r is { State: not DownloadState.Done }).Select(r => r!).ToList();
        var done = records.Where(r => r is { State: DownloadState.Done }).Select(r => r!).ToList();

        if (CanOfferDownloads && missing.Count > 0)
            verbs.Add(new ContextMenuItem
            {
                Label = missing.Count == 1 ? "Download the other episode…" : $"Download the other {missing.Count}…",
                Action = () => OpenSeasonSheet(season, missing),
            });
        if (going.Count > 0)
            verbs.Add(new ContextMenuItem
            {
                Label = "Cancel the season's downloads",
                Action = () => { foreach (var r in going) RemoveDownload(r.ItemId); },
            });
        if (done.Count > 0)
            verbs.Add(new ContextMenuItem
            {
                Label = "Delete the season's downloads",
                Action = () => ConfirmThen("Delete the season's downloads?",
                    $"{Episodes(done.Count)} of {season.Name}, {Size(done.Sum(r => r.TotalBytes ?? r.Bytes))}, come off this device. They stay on the server.",
                    "Delete", () => { foreach (var r in done) RemoveDownload(r.ItemId); }),
            });
        return verbs;
    }

    private void OpenSeasonSheet(MediaItem season, IReadOnlyList<MediaItem> episodes)
    {
        var series = season.SeriesName is { Length: > 0 } name ? name + " · " : "";
        OpenDownloadSheet(episodes, season.Name, series + Episodes(episodes.Count));
    }

    private static string Episodes(int count) => count == 1 ? "1 episode" : $"{count} episodes";

    /// <summary>Asks <paramref name="title"/>; on yes, runs <paramref name="then"/> on the UI thread.</summary>
    private void ConfirmThen(string title, string message, string confirm, Action then)
    {
        _ = Dialog.Confirm(_window, title, message, confirm, "Cancel", destructive: true)
            .ContinueWith(answer =>
            {
                if (answer.Status == TaskStatus.RanToCompletion && answer.Result) _app.Post(then);
            }, TaskScheduler.Default);
    }

    // ── Delete watched ───────────────────────────────────────────────────

    /// <summary>The Downloads page's Delete watched (§7): every finished download marked watched, here
    /// or on the server, after a question that says how many and how much.</summary>
    private Element? DeleteWatchedButton(IReadOnlyList<MediaItem> done)
    {
        if (_downloads is not { } queue) return null;
        var watched = done.Where(i => i.Played).Select(i => i.Id).ToList();
        if (watched.Count == 0) return null;
        return Ui.Button(ButtonVariant.Ghost, "Delete watched", () =>
        {
            long bytes = watched.Sum(id => queue.Catalog.Find(id) is { } r ? r.TotalBytes ?? r.Bytes : 0);
            ConfirmThen("Delete watched downloads?",
                $"{(watched.Count == 1 ? "1 watched download" : $"{watched.Count} watched downloads")}, {Size(bytes)}, come off this device. They stay on the server.",
                "Delete", () => { foreach (var id in watched) RemoveDownload(id); });
        }, "downloads-delete-watched", Icons.Withdraw);
    }
}
