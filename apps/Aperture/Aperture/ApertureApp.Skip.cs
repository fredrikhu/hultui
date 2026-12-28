using Aperture.Core;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Media;

namespace Aperture;

/// <summary>
/// Skipping what is not the story: the intro, the recap, the credits, the preview of the next episode.
/// Where they are is the server's to say, or the chapters' (<see cref="MediaSegments"/>).
///
/// <para>A button over the picture as one starts, for <see cref="SkipOfferTime"/>, and for as long as it lasts
/// whenever the player's bar is up. S does the same, button or not. Set to skip by itself
/// (<see cref="SkipMode.Auto"/>), it says what it skipped, with a way back: a chapter's name can be wrong.</para>
///
/// <para>One that runs to the end of the file has nothing after it to skip to but the next episode, so that is
/// what its button plays, and the episode counts as watched. With nothing to play next there is no
/// button.</para>
/// </summary>
public sealed partial class ApertureApp
{
    /// <summary>How long the button stands over the picture by itself.</summary>
    internal static readonly TimeSpan SkipOfferTime = TimeSpan.FromSeconds(8);

    /// <summary>A segment that ends this close to the end of the file is what the file ends with: a mark a
    /// second long, "End", follows the credits in some.</summary>
    private static readonly TimeSpan EndSlack = TimeSpan.FromSeconds(5);

    /// <summary>Skipped by itself only from its start: someone who sought into the middle of it means to be there.</summary>
    private static readonly TimeSpan JustStarted = TimeSpan.FromSeconds(3);

    /// <summary>After a seek the backend can report where it was for a while yet, which is not somewhere the
    /// film has gone.</summary>
    private static readonly TimeSpan SeekSettles = TimeSpan.FromSeconds(3);

    /// <summary>What the server marked in the item playing; null until it has answered.</summary>
    private IReadOnlyList<MediaSegment>? _serverSegments;
    private IReadOnlyList<MediaSegment> _segments = [];

    /// <summary>What plays after this item outside a queue, asked for once a segment runs to the end.</summary>
    private MediaItem? _following;
    private bool _followingAsked;

    /// <summary>The segment the playhead is in.</summary>
    private MediaSegment? _inSegment;
    private long _enteredSegmentAt;
    /// <summary>The button stands over the picture by itself, until <see cref="SkipOfferTime"/> is up.</summary>
    private bool _skipStands;
    /// <summary>It was sent away (Escape), or has done its work.</summary>
    private bool _skipDone;
    /// <summary>Those skipped by themselves this time the item plays: once each, so going back to one shows it.</summary>
    private readonly HashSet<MediaSegment> _skippedOnce = [];
    /// <summary>Where the app last sought to, and when (<see cref="SeekSettles"/>).</summary>
    private (TimeSpan To, long At)? _lastAppSeek;

    /// <summary>The credits the up-next card came up over, before the end of the file; null for one that came
    /// up at the end.</summary>
    private MediaSegment? _upNextOver;

    private Effect? _skipWatch;
    private readonly Ref<ButtonElement> _skipButton = new();
    private bool _saySkip, _pendingSkipFocus;

    internal IReadOnlyList<MediaSegment> PlayingSegments => _segments;

    /// <summary>What plays next: the queue's next, or the series' next episode where that has been asked for.</summary>
    private MediaItem? Following => QueueNext ?? _following;

    private SkipMode SkipModeOf(SegmentKind kind) =>
        kind is SegmentKind.Credits or SegmentKind.Preview ? _settings.Data.SkipCredits : _settings.Data.SkipIntros;

    /// <summary>What can be skipped where the playhead is, whether or not the button shows.</summary>
    internal MediaSegment? SkipOffer =>
        _inSegment is { } segment && !_skipDone && _upNext is null && SkipModeOf(segment.Kind) != SkipMode.Off
        && (!EndsTheFile(segment) || Following is not null) ? segment : null;

    private bool EndsTheFile(MediaSegment segment) =>
        _player is { } player && ReactiveScope.Untracked(() => player.Duration) is { Ticks: > 0 } length && segment.End >= length - EndSlack;

    // ── Where they are ───────────────────────────────────────────────────

    /// <summary>Asks the server for what is about to play. Behind the picture, as the full item is
    /// (<see cref="EnsurePlayingDetail"/>); a server that does not know the question has none.</summary>
    private void EnsureSegments(IMediaLibrary lib, MediaItem item)
    {
        if (_settings.Data is { SkipIntros: SkipMode.Off, SkipCredits: SkipMode.Off }) return;
        _ = Task.Run(async () =>
        {
            var marked = await lib.GetSegmentsAsync(item.Id).ConfigureAwait(false);
            _app.Post(() =>
            {
                if (_playingItem?.Id != item.Id) return;
                _serverSegments = marked.Ok ? marked.Value : [];
                ReadSegments();
            });
        });
    }

    /// <summary>The server's segments, or the chapters' when it has none. Called as each thing they are made
    /// of arrives: the server's answer, the full item with its chapters, the file's length.</summary>
    private void ReadSegments()
    {
        if (_serverSegments is not { } marked || _playingItem is not { } item) return;
        var length = _player is { } player ? ReactiveScope.Untracked(() => player.Duration) : null;
        var segments = marked.Count > 0 ? marked : MediaSegments.FromChapters(item.Chapters, length ?? item.RunTime, item.Kind);
        if (!segments.SequenceEqual(_segments))
        {
            _segments = segments;
            // One the playhead is in that is still what it was goes on as it is.
            if (_inSegment is null || !segments.Contains(_inSegment)) LookAtSegmentsAgain();
        }
        if (!_followingAsked && QueueNext is null && _library is { } lib && _segments.Any(EndsTheFile))
        {
            _followingAsked = true;
            _ = FindFollowingAsync(lib, item);
        }
    }

    private async Task FindFollowingAsync(IMediaLibrary lib, MediaItem item)
    {
        var next = await lib.GetNextEpisodeAsync(item).ConfigureAwait(false);
        _app.Post(() =>
        {
            if (_playingItem?.Id != item.Id || !next.Ok || next.Value is null) return;
            _following = next.Value;
            if (_inSegment is { } segment && EndsTheFile(segment)) LookAtSegmentsAgain();
        });
    }

    /// <summary>What is known of the segment the playhead is in changed: it is entered anew.</summary>
    private void LookAtSegmentsAgain()
    {
        if (_player is not { } player) return;
        _inSegment = null;
        ReactiveScope.Untracked(() => { WatchSegments(player); return 0; });
        Rerender();
    }

    // ── The watch ────────────────────────────────────────────────────────

    private void StartWatchingSegments(MediaPlayer player)
    {
        StopWatchingSegments();
        _skipWatch = new Effect(() => WatchSegments(player));
    }

    private void StopWatchingSegments()
    {
        _skipWatch?.Dispose();
        _skipWatch = null;
        _inSegment = null;
        _skipStands = _skipDone = _saySkip = _pendingSkipFocus = false;
        _lastAppSeek = null;
    }

    /// <summary>The item is over, so its segments are.</summary>
    private void ForgetSegments()
    {
        _serverSegments = null;
        _segments = [];
        _following = null;
        _followingAsked = false;
        _skippedOnce.Clear();
        _upNextOver = null;
    }

    /// <summary>Runs on every position report, ten a second: a comparison or two unless a segment starts,
    /// ends, or its button has stood long enough.</summary>
    private void WatchSegments(MediaPlayer player)
    {
        var at = player.Position;
        // A file that is not loaded yet takes no seek, and is not where it says.
        if (player.State is PlaybackState.NoMedia or PlaybackState.Opening) return;
        if (_segments.Count == 0 || !_resumeApplied) return;
        if (_lastAppSeek is { } seek && at < seek.To - TimeSpan.FromSeconds(1) && _app.Time.GetElapsedTime(seek.At) < SeekSettles) return;

        MediaSegment? now = null;
        foreach (var segment in _segments)
            if (at >= segment.Start && at < segment.End - TimeSpan.FromSeconds(1)) now = segment;

        // Sought back out of the credits: the card that counts down to the next episode goes.
        if (_upNextOver is { } over && at < over.Start - TimeSpan.FromSeconds(1))
        {
            _endHandledFor = null;
            DismissUpNext();
        }

        if (now != _inSegment) EnterSegment(player, now, at);
        else if (_skipStands && _app.Time.GetElapsedTime(_enteredSegmentAt) >= SkipOfferTime) LetTheSkipGo();
    }

    private void EnterSegment(MediaPlayer player, MediaSegment? segment, TimeSpan at)
    {
        bool shown = SkipOffer is not null;
        _inSegment = segment;
        _skipStands = _skipDone = _saySkip = _pendingSkipFocus = false;
        if (SkipOffer is not { } offer)
        {
            if (shown) { KeepTheKeyboard(); Rerender(); }
            return;
        }

        if (SkipModeOf(offer.Kind) == SkipMode.Auto && at - offer.Start < JustStarted && _skippedOnce.Add(offer))
        {
            _skipDone = true;
            // Posted: this runs inside an effect that reads the position.
            _app.Post(() => { if (ReferenceEquals(_player, player) && _inSegment == offer) SkipByItself(player, offer); });
            return;
        }
        _skipStands = true;
        _saySkip = true;
        _pendingSkipFocus = _window.ArrowKeysMoveFocus;
        _enteredSegmentAt = _app.Time.GetTimestamp();
        Rerender();
    }

    /// <summary>The button has stood long enough. A keyboard's user who is on it keeps it; on a TV it had the
    /// focus because it came, and goes with it.</summary>
    private void LetTheSkipGo()
    {
        if (SkipHasFocus && !_window.ArrowKeysMoveFocus) return;
        KeepTheKeyboard();
        _skipStands = false;
        Rerender();
    }

    private bool SkipHasFocus => _skipButton.Current is { } button && ReferenceEquals(_window.FocusedElement, button);

    /// <summary>The button is going, and the keyboard goes back to the picture if it was on it.</summary>
    private void KeepTheKeyboard()
    {
        if (SkipHasFocus) _videoPlayer?.FocusPicture();
    }

    // ── Skipping ─────────────────────────────────────────────────────────

    /// <summary>The button, or S.</summary>
    internal bool Skip()
    {
        if (SkipOffer is not { } segment || _player is not { } player) return false;
        if (EndsTheFile(segment))
        {
            _upNext = Following;
            PlayUpNext(deliberate: true);
            return true;
        }
        _videoPlayer?.FocusPicture();
        SeekPast(player, segment);
        Rerender();
        return true;
    }

    private void SkipByItself(MediaPlayer player, MediaSegment segment)
    {
        if (EndsTheFile(segment))
        {
            // Not at once: the card counts down, asks after a few in a row, and can be sent away.
            if (Following is not { } next || _playingItem is not { } item) return;
            _endHandledFor = item.Id;
            _upNextOver = segment;
            OfferNext(next);
            return;
        }
        SeekPast(player, segment);
        Flash("Skipped the " + SegmentName(segment.Kind), action: ("Go back", () =>
        {
            if (!ReferenceEquals(_player, player)) return;
            _lastAppSeek = null;
            player.Seek(segment.Start);
        }));
    }

    private void SeekPast(MediaPlayer player, MediaSegment segment)
    {
        _skipDone = true;
        _lastAppSeek = (segment.End, _app.Time.GetTimestamp());
        player.Seek(segment.End);
    }

    private static string SegmentName(SegmentKind kind) => kind switch
    {
        SegmentKind.Intro => "intro",
        SegmentKind.Recap => "recap",
        SegmentKind.Commercial => "adverts",
        SegmentKind.Preview => "preview",
        _ => "credits",
    };

    // ── The button ───────────────────────────────────────────────────────

    /// <summary>The button's height, for a window that is low (<see cref="PlayerFitsIn"/>).</summary>
    private const float SkipButtonHeight = 36f;

    /// <summary>Whether the button is over the picture now. Tracked: it comes and goes with the player's bar,
    /// and gives way to a side panel and to the sync strip, which lie where it does.</summary>
    private bool SkipShows => SkipOffer is not null && _videoPlayer is { } player && (_skipStands || player.ControlsVisible)
        && !player.IsTimingOpen && !PlayerPanelIsOpen;

    private Element BuildSkipButton(MediaSegment segment)
    {
        string label = !EndsTheFile(segment) ? "Skip " + SegmentName(segment.Kind)
            : Following?.Kind == MediaKind.Episode ? "Next episode" : "Play next";
        var button = Ui.Button(ButtonVariant.Secondary, label, () => Skip(), "player-skip", Icons.Next)
            .Background(Halide.Alpha(Halide.Surface, 0.96)).BorderColor(Halide.Border).BorderWidth(1f)
            .WithRef(_skipButton);
        if (Ui.HasKeyboard) button.Tooltip($"{label} ({Shortcuts.Keys("player.skip")})");
        button.Position.Type = PositionType.Absolute;
        button.Position.Right = Dimension.Px(Halide.Narrow ? Halide.S3 : Halide.S5);
        button.Position.Bottom = Dimension.Px(UpNextCardBottom);
        button.ZIndex(10);
        button.On<KeyDownEvent>(OnSkipKey);

        // It comes unasked for, so a reader is told. On a TV the focus goes to it, which says it.
        if (_saySkip)
        {
            _saySkip = false;
            if (!_pendingSkipFocus) button.Announce(Ui.HasKeyboard ? $"{label}: press {Shortcuts.Keys("player.skip")}" : label);
        }
        return button;
    }

    /// <summary>With the button focused, Escape and a remote's Back send it away and not the film, and a
    /// remote's Left and Right seek, as they do on the picture it took the focus from.</summary>
    private void OnSkipKey(KeyDownEvent e)
    {
        if (e.Handled) return;
        if (e.Key is KeyCode.Escape or KeyCode.Back)
        {
            KeepTheKeyboard();
            _skipDone = true;
            Rerender();
        }
        else if (_window.ArrowKeysMoveFocus && e.Key is KeyCode.Left or KeyCode.Right && _player is { } player && _videoPlayer is { } video)
        {
            KeepTheKeyboard();
            player.SeekBy(e.Key == KeyCode.Left ? -video.SeekStep : video.SeekStep);
        }
        else return;
        e.Handled = true;
        e.StopPropagation = true;
    }

    /// <summary>From OnAfterBuild: on a TV, OK skips as the button comes, if the picture has the focus. Someone
    /// walking the bar or a panel is left there.</summary>
    private void FocusSkip()
    {
        if (!_pendingSkipFocus) return;
        _pendingSkipFocus = false;
        if (SkipShows && _window.FocusedElement?.AutomationId == "video-player") _skipButton.Current?.Focus();
    }

    // ── The setting ──────────────────────────────────────────────────────

    private static string SkipLabel(SkipMode mode) => mode switch
    {
        SkipMode.Auto => "Skip them",
        SkipMode.Off => "Play them",
        _ => "Ask to skip",
    };

    private Element SkipChip(string label, string automationId, Func<SkipMode> get, Action<SkipMode> set) =>
        ChoiceChip(label, SkipLabel(get()), automationId, () =>
            [.. new[] { SkipMode.Ask, SkipMode.Auto, SkipMode.Off }.Select(mode => new ContextMenuItem
            {
                Label = SkipLabel(mode),
                IsChecked = get() == mode,
                Action = () =>
                {
                    set(mode);
                    _settings.Save();
                    Rerender();
                },
            })]);
}
