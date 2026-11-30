using Aperture.Core;
using HultUI;
using HultUI.Core.Reactivity;
using HultUI.Media;

namespace Aperture;

/// <summary>
/// Where the player's subtitle and sound offsets are kept (docs/design/SYNC-OFFSETS.md §4). The sound's
/// belongs to the room, so it is one value in the settings, applied to every player. The subtitles'
/// belongs to one film's subtitle track, so it is kept per film and track in a file beside the
/// settings, and applied again whenever that film plays that track.
/// </summary>
public sealed partial class ApertureApp
{
    private SubtitleOffsetStore? _subtitleOffsets;
    private SubtitleOffsetStore SubtitleOffsets => _subtitleOffsets ??= new SubtitleOffsetStore(_settings.Folder);

    private Effect? _subtitleOffsetWatch;
    /// <summary>The track the offset was last applied for (null: none chosen), and whether one has been
    /// seen since the stream opened.</summary>
    private string? _offsetTrack;
    private bool _offsetTrackSeen;
    /// <summary>The offset applied or last kept, so a change can be told from the one applied.</summary>
    private TimeSpan _offsetKept;

    private void WatchSubtitleOffset(MediaPlayer player)
    {
        _subtitleOffsetWatch?.Dispose();
        _offsetTrack = null;
        _offsetTrackSeen = false;
        _offsetKept = TimeSpan.Zero;
        player.AudioDelay = TimeSpan.FromSeconds(_settings.Data.AudioDelaySeconds);
        _subtitleOffsetWatch = new Effect(() => PumpSubtitleOffset(player));
    }

    private void StopWatchingSubtitleOffset()
    {
        _subtitleOffsetWatch?.Dispose();
        _subtitleOffsetWatch = null;
    }

    /// <summary>
    /// Runs when the subtitle track, the tracks or the offset change. A new track (the first chosen as
    /// the stream opens, or one the viewer picks) takes the offset kept for it; a change of the offset
    /// on the same track is kept.
    /// </summary>
    private void PumpSubtitleOffset(MediaPlayer player)
    {
        var selected = player.SelectedSubtitleTrack;
        var tracks = player.SubtitleTracks;
        var delay = player.SubtitleDelay;
        if (_playingItem is not { } item) return;
        string? track = selected is { } id && tracks.FirstOrDefault(t => t.Id == id) is { } chosen
            ? SubtitleOffsetStore.TrackKey(chosen.Language, chosen.Title)
            : null;

        if (!_offsetTrackSeen || track != _offsetTrack)
        {
            _offsetTrackSeen = true;
            _offsetTrack = track;
            var kept = track is null ? TimeSpan.Zero : SubtitleOffsets.Get(item.Id, track);
            _offsetKept = kept;
            // Posted: this runs inside an effect that reads the offset.
            if (delay != kept)
                Application.InvokeOnMainThread(() => { if (ReferenceEquals(_player, player)) player.SubtitleDelay = kept; });
            return;
        }
        if (track is null || delay == _offsetKept) return;
        _offsetKept = delay;
        SubtitleOffsets.Set(item.Id, track, delay, DateTimeOffset.UtcNow);
    }

    /// <summary>The sound's offset, as the player last left it, into the settings (saved with them).</summary>
    private void KeepAudioDelay(MediaPlayer player) =>
        _settings.Data.AudioDelaySeconds = player.AudioDelay.TotalSeconds;
}
