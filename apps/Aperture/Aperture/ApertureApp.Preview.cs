using Aperture.Core;
using HultUI;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Media;

namespace Aperture;

/// <summary>
/// The still under the pointer on the scrubber, and the pictures beside the chapters.
///
/// <para>Both come from work the server did in advance. Trickplay stills are packed as
/// sprite sheets — one JPEG holding a grid of small frames, one every ten seconds — so
/// scrubbing a two-hour film costs a handful of downloads rather than seven hundred. The
/// arithmetic that turns a position into a sheet and a rectangle inside it belongs to
/// <see cref="TrickplayInfo"/>; this is the plumbing around it.</para>
///
/// <para>Sheets go through the same cache as the posters, keyed by URL: a sheet is fetched
/// once and then answers for every position it covers. That cache is bounded by count, not
/// by size, and a sheet is large decoded, so the preview keeps only the sheets it asked for
/// last (<see cref="KeepSheet"/>) and lets go of them all when the player's bar hides or
/// playback stops.</para>
/// </summary>
public sealed partial class ApertureApp
{
    /// <summary>
    /// The item the player is showing, in full. What Play() was handed comes from
    /// whichever list it was clicked in, and a list query asks for neither chapters nor
    /// trickplay — so opening a film from a shelf would have neither, while opening the
    /// same film from its detail page would have both.
    /// </summary>
    private void EnsurePlayingDetail(IMediaLibrary lib, MediaItem item)
    {
        if (item.Chapters.Count > 0 && item.Trickplay.Count > 0) return;

        _ = Task.Run(async () =>
        {
            var full = await lib.GetItemAsync(item.Id).ConfigureAwait(false);
            if (!full.Ok) return;
            _app.Post(() =>
            {
                // It may have been stopped, or something else started, while we asked.
                if (_playingItem?.Id != item.Id) return;
                _playingItem = full.Value;
                ReadSegments();   // from its chapters, where the server marked none
                Rerender();
            });
        });
    }

    /// <summary>
    /// Which set of stills to use. The sheets come in whatever widths the server was
    /// configured to make; the smallest one at least as wide as the preview is drawn is
    /// the cheapest that still looks right, and the widest is the fallback when they are
    /// all smaller than that.
    /// </summary>
    internal static TrickplayInfo? BestTrickplay(IReadOnlyList<TrickplayInfo> options, float drawWidth)
    {
        if (options.Count == 0) return null;
        TrickplayInfo? best = null;
        foreach (var option in options)
        {
            if (option.Width < drawWidth) continue;
            if (best is null || option.Width < best.Width) best = option;
        }
        return best ?? options.OrderByDescending(o => o.Width).First();
    }

    /// <summary>
    /// The frame for a position, or null when there is none to show: no stills generated,
    /// a position past the last one, or a sheet that has not arrived yet. Called during
    /// the player's build, so the miss starts a download and says nothing — the picture
    /// appears a frame or two later, which is how the poster grid behaves too.
    /// </summary>
    internal VideoPreviewFrame? TrickplayFrame(TimeSpan position)
    {
        if (_library is not { } lib || _playingItem is not { } item) return null;
        if (BestTrickplay(item.Trickplay, PreviewWidth * _window.DisplayScale) is not { } info) return null;
        if (info.Locate(position) is not { } spot) return null;
        if (lib.TrickplayTileUrl(item.Id, info.Width, spot.Tile) is not { } url) return null;

        KeepSheet(url);
        var (image, status) = _posters.Get(url);
        if (image is null || status != PosterCache.Status.Ready) return null;

        return new VideoPreviewFrame(
            image,
            new Rect(spot.X, spot.Y, info.Width, info.Height),
            info.Snap(position));
    }

    /// <summary>How wide the preview still is drawn, in layout units. Kept here because
    /// the width also decides which set of sheets is worth fetching.</summary>
    internal const float PreviewWidth = 176f;

    /// <summary>
    /// How many sheets the preview keeps: the one it asked for last and the one before. A sheet
    /// is large decoded: a 149-minute film's are 3,200 by 1,440, 17.6 MB each, nine of them. The
    /// cache bounds pictures by count, so a scrub end to end kept all nine, 158 MB, and leaving
    /// the player let go of none (plan 17 round 21).
    ///
    /// <para>Two is the fewest that never drops a sheet on screen: when the sheet asked for last
    /// has not landed, the card still draws the one before until the next build takes the card
    /// away. More would only save downloads: a scrub back over a sheet let go of fetches it again
    /// (34 ms on a LAN).</para>
    /// </summary>
    internal const int SheetsKept = 2;

    /// <summary>The sheets kept (<see cref="SheetsKept"/>), the one asked for last at the end.</summary>
    private readonly List<Uri> _sheetsKept = new(SheetsKept + 1);

    /// <summary>
    /// The preview asked for this sheet: it is kept, as the latest, and the oldest past
    /// <see cref="SheetsKept"/> is dropped from the cache (<see cref="PosterCache.Drop"/>), which
    /// lets a sheet still downloading land and go. On the UI thread, where the player asks.
    /// </summary>
    private void KeepSheet(Uri url)
    {
        int at = _sheetsKept.IndexOf(url);
        if (at >= 0 && at == _sheetsKept.Count - 1) return;
        if (at >= 0) _sheetsKept.RemoveAt(at);
        _sheetsKept.Add(url);
        while (_sheetsKept.Count > SheetsKept)
        {
            _posters.Drop(_sheetsKept[0]);
            _sheetsKept.RemoveAt(0);
        }
    }

    /// <summary>Playback stopped, another item is about to play, or the player's bar hid
    /// (<see cref="DropSheetsWithTheBar"/>): the sheets kept are drawn nowhere now, and go from the
    /// cache, as a hero let go of does.</summary>
    private void DropSheets()
    {
        foreach (var url in _sheetsKept) _posters.Drop(url);
        _sheetsKept.Clear();
    }

    /// <summary>Made with the stream's player (<see cref="WatchPlayback"/>): runs when the bar
    /// shows or hides. See <see cref="DropSheetsWithTheBar"/>.</summary>
    private Effect? _sheetsWatch;

    /// <summary>
    /// The bar hid (<see cref="VideoPlayer.ControlsVisible"/>): no card can show until it is back,
    /// so the sheets kept go now, not when playback stops. After a scrub they stayed for the rest
    /// of the film, 2 sheets of 17.6 MB decoded and as GPU textures: a 149-minute film in a Vulkan
    /// window held 50 MB more video memory, and at times 24 MB of upload staging (plan 17 round 22).
    /// The cost: the first hover after the bar comes back fetches and decodes its sheet again (34 ms
    /// on a LAN), so the card shows a few frames later. Paused, the bar stays up, and so do they.
    /// </summary>
    private void DropSheetsWithTheBar(VideoPlayer player)
    {
        if (!player.ControlsVisible) DropSheets();
    }
}
