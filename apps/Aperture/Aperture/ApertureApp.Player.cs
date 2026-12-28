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
/// Playback: opening a stream, keeping the server told where we are in it, and putting
/// the picture on screen as a sheet over whatever you were looking at.
///
/// <para>The session bookkeeping is the part that makes this a Jellyfin client rather
/// than a video player pointed at a URL. Three reports matter — started, progress,
/// stopped — and between them they drive the dashboard's "now playing", the Continue
/// watching row, and the resume point on every other device. They are sent on every
/// state change and every ten seconds while playing, and the last one is sent even when the
/// app is closing, because a film that keeps its place is the whole promise.</para>
/// </summary>
public sealed partial class ApertureApp
{
    private MediaPlayer? _player;
    private VideoPlayer? _videoPlayer;

    /// <summary>The session the server opened for what is playing, or null when nothing is.</summary>
    private PlaybackTarget? _playback;
    private MediaItem? _playingItem;

    /// <summary>Where the stream should start. mpv cannot be told to open at a position
    /// (the URL streams the file from its first byte), so the seek is issued once the
    /// backend reports it has loaded — see <see cref="ApplyResumeSeek"/>.</summary>
    private TimeSpan _resumeTo;
    private bool _resumeApplied;

    /// <summary>This play's transcode would not open and its original file was tried
    /// (<see cref="PlayOriginalFile"/>): once per play, so a file that fails too stays failed.</summary>
    private bool _originalTried;

    /// <summary>When the last report went out, on the application's clock
    /// (<see cref="Application.Time"/>, which a headless test moves by hand), and what it said.
    /// Both are needed: the clock paces the heartbeat, and the state decides whether a change is
    /// worth an immediate report. Null until the stream's first report, the started one.</summary>
    private long? _lastReportAt;
    private bool _lastReportedPaused;

    /// <summary>The stream's bookkeeping, made with its player: <see cref="OnPlaybackChanged"/>
    /// and <see cref="Heartbeat"/>. See <see cref="WatchPlayback"/>.</summary>
    private Effect? _playbackWatch;
    private Effect? _heartbeat;

    /// <summary>The heartbeat Jellyfin's own clients keep.</summary>
    private static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(10);

    /// <summary>The last stop report, so shutting down can wait for it.</summary>
    private Task<ApertureResult<bool>>? _stopReport;

    /// <summary>How long a closing window waits for that report. Long enough for a LAN
    /// round trip, short enough that a server which has gone away does not hold the
    /// window open.</summary>
    private static readonly TimeSpan StopReportGrace = TimeSpan.FromSeconds(2);

    /// <summary>Waits out the final stop report, if one is in flight. Called from
    /// <see cref="Dispose"/>, which runs on the UI thread as the window closes — there is
    /// no frame left to await on, so this blocks, briefly and boundedly.</summary>
    internal void WaitForStopReport()
    {
        var report = _stopReport;
        _stopReport = null;
        try { report?.Wait(StopReportGrace); }
        catch (AggregateException) { /* the report failed; the resume point is the server's problem now */ }
    }

    /// <summary>Non-null while the player sheet is up, for the tests.</summary>
    internal MediaPlayer? Player => _player;
    internal PlaybackTarget? Playback => _playback;
    internal MediaItem? PlayingItem => _playingItem;

    /// <summary>The ceiling to ask the server for, in bits per second, or null for the
    /// file as it is. Kept in kilobits where a person reads it and converted here.</summary>
    internal int? MaxStreamingBitrateBps =>
        _settings.Data.MaxStreamingKbps is > 0 ? _settings.Data.MaxStreamingKbps * 1000 : null;

    /// <summary>
    /// Changes the ceiling. What is playing was fetched under the old one, so it is
    /// re-opened at the position it had reached — a quality control that only takes effect
    /// next time is a quality control nobody trusts.
    /// </summary>
    internal void SetMaxStreamingKbps(int? kbps)
    {
        if (_settings.Data.MaxStreamingKbps == kbps) return;
        _settings.Data.MaxStreamingKbps = kbps;
        _settings.Save();

        if (_playingItem is { } item)
        {
            var at = _player?.Position ?? TimeSpan.Zero;
            Play(item, at, countsAsDeliberate: false, keepQueue: true);
        }
        Rerender();
    }

    /// <summary>
    /// Plays an item from a position. Asks the server how it can be played first: that
    /// call is what produces the play-session id, and it is also where a server decides
    /// to transcode — both of which the UI then shows.
    /// </summary>
    /// <param name="countsAsDeliberate">A person pressed play, so the pass-out counter
    /// starts over. False when the countdown started it.</param>
    /// <param name="keepQueue">The queue is driving this. Anything else ends it: a queue
    /// that survived someone picking a different film would follow them around.</param>
    internal void Play(MediaItem item, TimeSpan from, bool countsAsDeliberate = true, bool keepQueue = false)
    {
        if (_library is not { } lib) return;
        if (_backends is null)
        {
            Flash("No libmpv on this machine — see src/HultUI.Media.Mpv/README.md", ToastSeverity.Error);
            return;
        }
        if (!item.IsPlayable)
        {
            // A series or a season: open it instead of refusing. Clicking a shelf should
            // never do nothing.
            Open(item);
            return;
        }

        if (countsAsDeliberate) _autoPlayedInARow = 0;
        if (!keepQueue) ClearQueue();
        DismissUpNext();
        // What had the keyboard as the film starts (the page's Play, a card), for the film's end to
        // hand it back to; not the next episode's start, which is the same sitting.
        if (_playingItem is null) _focusBeforePlay.SetTarget(_window.FocusedElement);
        StopPlayback(report: true, keepSheet: true);
        _playingItem = item;
        _resumeTo = from;
        _resumeApplied = from <= TimeSpan.Zero;
        _originalTried = false;
        Rerender();

        _ = StartAsync(lib, item, from);
    }

    /// <param name="streamOnly">From the server even if it is downloaded: the file would not play.</param>
    private async Task StartAsync(IMediaLibrary lib, MediaItem item, TimeSpan from, bool streamOnly = false)
    {
        var target = !streamOnly && DownloadedTarget(item.Id, from) is { } downloaded
            ? ApertureResult<PlaybackTarget>.Success(downloaded)
            : await lib.StartPlaybackAsync(item.Id, from, MaxStreamingBitrateBps).ConfigureAwait(false);
        _app.Post(() =>
        {
            if (!target.Ok)
            {
                _playingItem = null;
                // The sheet closes, so this is leaving playback after all — a next episode
                // that would not start must not strand the library in full screen.
                SetFullscreen(false);
                FlashFailure(target.Failure!, item.Name);
                Rerender();
                return;
            }
            // The user may have pressed Escape while the server was thinking.
            if (_playingItem?.Id != item.Id) return;

            _playback = target.Value;
            OpenStream(target.Value);
            // The stills and the chapter marks live on the full item, which a shelf card
            // is not — fetch it behind the picture.
            EnsurePlayingDetail(lib, item);
            EnsureSegments(lib, item);
            if (target.Value.Transcoding)
                Flash($"{lib.Server.Name} is transcoding this one", ToastSeverity.Warning);
        });
    }

    private void OpenStream(PlaybackTarget target)
    {
        StopWatchingPlayback();
        _player?.Dispose();
        _player = new MediaPlayer(_backends!());
        _player.Volume = _settings.Data.Volume;
        _player.Muted = _settings.Data.Muted;

        _videoPlayer = new VideoPlayer(_player)
        {
            JumpStep = TimeSpan.FromSeconds(10),
            PreviewWidth = PreviewWidth,
            PreviewFrame = TrickplayFrame,
            // Each stream gets a new overlay, and the next episode opens in whatever the
            // last one left the window in — so the glyph starts from the window.
            IsFullscreen = _window.IsFullscreen,
        };
        _videoPlayer.FullscreenRequested += ToggleFullscreen;
        // The headless driver pumps frames far faster than wall time, so the transport bar
        // would hide before any shot of it playing.
        if (Environment.GetEnvironmentVariable("HULTUI_MEDIA_NOHIDE") is "1")
            _videoPlayer.AutoHideControls = false;

        // Play() straight after Open() is a no-op with mpv — the backend ignores commands
        // until the file has loaded — so the autoPlay flag is what starts it.
        // Subtitle files beside the video go in with it, before its tracks are reported, so the
        // language preference can pick one.
        var source = MediaSource.FromUri(target.StreamUrl);
        // Named for what is playing: a URL ends in "stream", and a download in "video.ts", which is
        // all a screen reader would say for the picture.
        if (_playingItem is { Name.Length: > 0 } playing) source = source.WithDisplayName(PlayingName(playing));
        if (target.Subtitles is { Count: > 0 } subtitles)
            source = source.WithSubtitles(subtitles.Select(s => new ExternalSubtitle(s.Location, s.Title, s.Language)));
        _player.Open(source, autoPlay: true);
        // The picture takes the keyboard as it opens, so the transport keys — seek, jump,
        // chapters, Home/End — work without clicking the picture first. Escape, Space and
        // F still reach the app's own handler, because the overlay leaves them alone.
        _videoPlayer.FocusPicture();
        ForgetPlaybackEnding();
        ForgetTrackSelection();
        _lastReportAt = null;
        WatchPlayback(_player);
        Rerender();
    }

    /// <summary>What the picture is called: the film, or the episode with its series.</summary>
    internal static string PlayingName(MediaItem item) =>
        item.Kind == MediaKind.Episode && item.SeriesName is { Length: > 0 } series
            ? $"{item.Name}, {series}"
            : item.Name;

    /// <summary>
    /// Stops whatever is playing and tells the server where it got to. Called on Escape,
    /// on starting something else, on sign-out and on dispose — so it has to be safe when
    /// nothing is playing.
    /// </summary>
    /// <param name="keepSheet">True when another item is about to open: the sheet stays,
    /// so starting the next episode does not flash the library between the two.</param>
    internal void StopPlayback(bool report, bool keepSheet = false)
    {
        if (!keepSheet) DismissUpNext();
        var target = _playback;
        bool wasPlayed = _playingItem?.Played ?? false;
        var position = _player?.Position ?? TimeSpan.Zero;
        // The next one plays from the credits: this one is watched, and the server says so only of one
        // stopped near its end.
        if (_watchedToTheEnd && _player?.Duration is { Ticks: > 0 } whole) position = whole;
        _watchedToTheEnd = false;
        // A stream that never reached its resume point (it would not load, or was left before it
        // had) is not stopped at 0:00, and telling the server so wipes the place it was left at:
        // a failed https load on Android cleared a part-watched episode from Continue watching.
        if (!_resumeApplied && _resumeTo > TimeSpan.Zero) position = _resumeTo;

        StopWatchingPlayback();
        if (_player is { } player)
        {
            _settings.Data.Volume = player.Volume;
            _settings.Data.Muted = player.Muted;
            KeepAudioDelay(player);
            _settings.Save();
            player.Dispose();
        }
        _player = null;
        _videoPlayer = null;
        _playback = null;
        _playingItem = null;
        ForgetSegments();
        // The scrubber's sheets were this item's, also when the next episode keeps the sheet up.
        DropSheets();
        _reportOpen = false;
        _resumeApplied = false;

        if (!keepSheet) ClearQueue();

        // Full screen was for the film. Coming back to a library that fills the display
        // with no way to reach the task bar is a trap, so leaving playback leaves it. The
        // next episode starting is not leaving: the sheet stays, and full screen with it.
        if (!keepSheet) SetFullscreen(false);

        if (report && target is not null && _library is { } lib)
        {
            // Kept, not abandoned: this report is what fixes the resume point, and the
            // common way to stop a film is to close the window — so Dispose waits on it.
            _stopReport = target.Downloaded && !IsOffline && _progressSync is { } sync
                ? sync.ReportStoppedAsync(lib, target, position, wasPlayed)
                : lib.ReportStoppedAsync(target, position);
            // What was watched changed, so the home rows are stale.
            _dataGeneration++;
        }
        // New seasons found while the film played are said now that it has stopped.
        if (!keepSheet) SayHeldSeasonNews();
        if (!keepSheet) _pendingFocusAfterPlay = true;
        Rerender();
    }

    /// <summary>What had the keyboard when the film started, handed it back when the film stops
    /// (<see cref="FocusAfterPlay"/>). Weak: a page left meanwhile holds its whole view.</summary>
    private readonly WeakReference<Element?> _focusBeforePlay = new(null);
    private bool _pendingFocusAfterPlay;

    /// <summary>From OnAfterBuild, once the sheet is gone: the keyboard back where it was when the film
    /// started, if that is still on screen. The picture had it and went with the sheet, and the window
    /// gave it to what was nearest the middle of the screen: on a TV, a film's Favourite button, which
    /// OK then toggled.</summary>
    private void FocusAfterPlay()
    {
        if (!_pendingFocusAfterPlay || _playingItem is not null) return;
        _pendingFocusAfterPlay = false;
        if (_focusBeforePlay.TryGetTarget(out var before) && before is { IsFocusable: true } && _window.IsInTree(before))
            before.Focus();
        _focusBeforePlay.SetTarget(null);
    }

    /// <summary>
    /// Borderless fullscreen — the window covers the display, the app stops drawing its
    /// title bar, and the screen mode is untouched. Maximizing is not the same thing: it
    /// leaves the task bar over the picture and the title bar above it, which is what this
    /// used to do and what made full screen feel like a bigger window.
    /// </summary>
    private void ToggleFullscreen() => SetFullscreen(!_window.IsFullscreen);

    private void SetFullscreen(bool fullscreen)
    {
        if (_window.IsFullscreen == fullscreen) return;
        // The overlay draws the enter/exit glyph off its own flag, so it has to be told, and before
        // the window goes: on Windows the window draws its first frame at the new size inside
        // SetFullscreen, which shows what was written by then (REACTIVITY.md, "A resize from posted
        // work or a handler builds in the size message's frame"). Told after, that frame showed the
        // old glyph.
        if (_videoPlayer is not null) _videoPlayer.IsFullscreen = fullscreen;
        Rerender();
        _window.SetFullscreen(fullscreen);
        // A window that did not go (no monitor to cover, a compositor that said no): the glyph
        // follows the window. The build asked for above reads the window's own state (the title bar).
        if (_window.IsFullscreen != fullscreen && _videoPlayer is not null) _videoPlayer.IsFullscreen = _window.IsFullscreen;
    }

    // ── Reporting ────────────────────────────────────────────────────────

    /// <summary>
    /// Watches a new stream's player. What comes out of it: the resume seek once the backend
    /// is ready, the track preference, the started report, a report on every pause, play and
    /// end, the progress heartbeat, the next episode when one ends, and the scrubber's sheets let
    /// go of when the bar hides (<see cref="DropSheetsWithTheBar"/>).
    ///
    /// <para>Effects on the player's signals, not code in the sheet's build. This ran in
    /// the build until 2026-10-11, whose comment said the build "runs on every frame while a
    /// film plays, because the transport bar reads the position signal" — but the transport
    /// bar is a component of its own and rebuilds alone, so during quiet playback the app built
    /// once (when the bar hid), and the heartbeat, which waited for a build ten seconds after
    /// the last report, never went out (a minute of playing with no input: no progress report).
    /// Build is not a clock.</para>
    /// </summary>
    private void WatchPlayback(MediaPlayer player)
    {
        StopWatchingPlayback();
        _playbackWatch = new Effect(() => OnPlaybackChanged(player));
        _heartbeat = new Effect(() => Heartbeat(player));
        if (_videoPlayer is { } video) _sheetsWatch = new Effect(() => DropSheetsWithTheBar(video));
        WatchSubtitleOffset(player);
        StartWatchingSegments(player);
    }

    private void StopWatchingPlayback()
    {
        _playbackWatch?.Dispose();
        _playbackWatch = null;
        _heartbeat?.Dispose();
        _heartbeat = null;
        _sheetsWatch?.Dispose();
        _sheetsWatch = null;
        StopWatchingSubtitleOffset();
        StopWatchingSegments();
    }

    /// <summary>
    /// Runs when the player's state, length or tracks change — a few times a film, never per
    /// position report: the position is read untracked (<see cref="Report"/>).
    /// </summary>
    private void OnPlaybackChanged(MediaPlayer player)
    {
        var state = player.State;
        if (_playback is not { } target || _library is not { } lib) return;

        // A transcode that would not open is played as the original file, once. The case it is
        // for: an HLS transcode over https on Android, whose FFmpeg has no TLS to fetch the
        // segments with. Something playing beats a failure, and the failed stream sent no report.
        if (state == PlaybackState.Failed && target.Transcoding && !_originalTried && _lastReportAt is null)
        {
            _originalTried = true;
            // Posted: this runs inside the player's own effect, which a new stream disposes.
            _app.Post(() => PlayOriginalFile(target, lib));
            return;
        }

        // A downloaded file that would not open (damaged, or a codec this device lacks) is streamed
        // instead while the server is there, once: it failed before reporting anything.
        if (state == PlaybackState.Failed && target.Downloaded && !IsOffline && !_originalTried && _lastReportAt is null
            && _playingItem is { } playing)
        {
            _originalTried = true;
            var from = _resumeTo;
            _app.Post(() =>
            {
                if (_playingItem?.Id == playing.Id) _ = StartAsync(lib, playing, from, streamOnly: true);
            });
            return;
        }

        ApplyResumeSeek(player);
        ReadSegments();   // the length can have come
        PumpTrackPreference(player);

        // Nothing is reported until the backend has actually started: a report at
        // position zero from a file that has not loaded would move the resume point to
        // the beginning of a film someone is half-way through.
        bool paused = state != PlaybackState.Playing;
        if (_lastReportAt is null)
        {
            if (state is not (PlaybackState.NoMedia or PlaybackState.Opening)) Report(player, target, lib);
        }
        else if (paused != _lastReportedPaused)
        {
            Report(player, target, lib);
        }

        // The file ran out. The report above told the server where (paused, at the end);
        // the stop report that marks it watched goes when the picture closes or the next
        // one starts. Meanwhile, ask what comes next.
        if (state == PlaybackState.Ended && _upNext is null)
        {
            OnPlaybackEnded();
        }
    }

    /// <summary>The transcode <paramref name="transcode"/> would not open: its original file, in
    /// the same session, from where the transcode was to start (the resume seek has not run).</summary>
    private void PlayOriginalFile(PlaybackTarget transcode, IMediaLibrary lib)
    {
        // Something else started, or playback stopped, before this ran.
        if (!ReferenceEquals(_playback, transcode)) return;
        var original = lib.OriginalFileOf(transcode);
        if (original.StreamUrl == transcode.StreamUrl) return;
        _playback = original;
        OpenStream(original);
        // On a phone held upright this wraps to two or three lines.
        Flash(MaxStreamingBitrateBps is null
                ? "The transcode won't play here, so the original file is playing"
                : "The transcode won't play here, so the original file is playing, over your streaming limit",
            ToastSeverity.Warning, seconds: 6f);
    }

    /// <summary>
    /// The progress report every <see cref="ReportInterval"/>. Runs on every position report —
    /// ten a second while playing — and checks the application's clock, so the heartbeat
    /// keeps time while a film plays with nothing else happening, and costs a comparison when
    /// it is not due. While paused nothing moves and nothing is sent between the pause's
    /// report and the next change.
    /// </summary>
    private void Heartbeat(MediaPlayer player)
    {
        _ = player.Position;
        if (_lastReportAt is not { } last || _playback is not { } target || _library is not { } lib) return;
        if (_app.Time.GetElapsedTime(last) < ReportInterval) return;
        Report(player, target, lib);
    }

    /// <summary>Sends the stream's first report (started) or another (progress). Reads the
    /// position untracked: <see cref="OnPlaybackChanged"/> must not run per position report.</summary>
    private void Report(MediaPlayer player, PlaybackTarget target, IMediaLibrary lib)
    {
        bool paused = !player.IsPlaying;
        bool first = _lastReportAt is null;
        _lastReportAt = _app.Time.GetTimestamp();
        _lastReportedPaused = paused;
        var position = ReactiveScope.Untracked(() => player.Position);

        if (first) _ = lib.ReportStartedAsync(target, position, paused);
        else _ = lib.ReportProgressAsync(target, position, paused);
    }

    /// <summary>
    /// Seeks to the resume point once there is something to seek in. The backend ignores
    /// a seek before the file is loaded, and a loaded file is exactly what a known
    /// duration means.
    /// </summary>
    private void ApplyResumeSeek(MediaPlayer player)
    {
        if (_resumeApplied) return;
        if (player.State is PlaybackState.NoMedia or PlaybackState.Opening) return;
        if (player.Duration is not { Ticks: > 0 }) return;

        _resumeApplied = true;
        if (_resumeTo <= TimeSpan.Zero) return;
        _lastAppSeek = (_resumeTo, _app.Time.GetTimestamp());
        player.Seek(_resumeTo);
    }

    // ── The sheet ────────────────────────────────────────────────────────

    private Element BuildPlayerSheet()
    {
        var sheet = Box.New()
            .Size(Dimension.Percent(100), Dimension.Percent(100))
            .Background(Halide.Bg)
            .AlignItems(AlignItems.Stretch)
            .AutomationId("player");
        sheet.Position.Type = PositionType.Absolute;
        sheet.Position.Left = Dimension.Px(0);
        sheet.Position.Top = Dimension.Px(0);
        sheet.ZIndex(40);
        sheet.OnLayoutChanged(FollowPlayerHeight);

        var column = Flex.Column(gap: 0).Size(Dimension.Percent(100), Dimension.Percent(100));

        if (_videoPlayer is null)
        {
            column.AddChild(PlayerWaiting());
        }
        else
        {
            // The marks arrive with the full item, a moment after playback starts, so this
            // is set per build rather than once when the stream opens.
            if (_videoPlayer.ChapterMarks.Count != PlayingChapters.Count)
                _videoPlayer.ChapterMarks = [.. PlayingChapters.Select(c => c.Start)];

            var picture = _videoPlayer.Mount().FlexGrow(1);
            picture.Key = "picture";
            column.AddChild(picture);
        }

        // The title strip rides over the picture's top edge. It follows the transport
        // bar's own visibility so a still frame is never permanently captioned. In a window too
        // low for both it gives way to what is open over the bar, until that is closed.
        _fitPlayer = PlayerFitsIn(PlayerHeight);
        if ((_videoPlayer is null || _videoPlayer.ControlsVisible) && !_fitPlayer.Value.TitleGivesWay)
            column.AddChild(PlayerTitleStrip());

        if (_upNext is { } next)
        {
            var card = BuildUpNextCard(next);
            card.Key = "up-next";
            column.AddChild(card);
        }
        else if (SkipShows && SkipOffer is { } segment)
        {
            var skip = BuildSkipButton(segment);
            skip.Key = "skip";
            column.AddChild(skip);
        }

        // One panel at a time: they occupy the same side, and stacking them would hide
        // the picture entirely.
        if (_reportOpen && CanReportProblems)
        {
            var panel = BuildReportPanel();
            panel.Key = "report";
            column.AddChild(panel);
        }
        else if (_chaptersOpen && PlayingChapters.Count > 0)
        {
            var panel = BuildChapterPanel();
            panel.Key = "chapters";
            column.AddChild(panel);
        }
        else if (_queueOpen && QueueIsRunning)
        {
            var panel = BuildQueuePanel();
            panel.Key = "queue";
            column.AddChild(panel);
        }

        sheet.AddChild(column);
        sheet.On<KeyDownEvent>(e =>
        {
            if (e.Key == KeyCode.Escape && !e.Handled)
            {
                // What is open goes before the film does (the user's choice for a TV remote's Back, which
                // arrives here as Escape once the player's controls are away): a side panel first.
                if (CloseOpenPlayerPanel())
                {
                    e.Handled = true;
                    e.StopPropagation = true;
                    return;
                }
                StopPlayback(report: true);
                e.Handled = true;
                // Stopped here: on at the root, with nothing playing any more, the same Escape went
                // Back as well, off the film's page (the desktop's Escape with the picture focused, and
                // a TV remote's Back, which arrives as Escape when nothing takes it).
                e.StopPropagation = true;
            }
        });
        return sheet;
    }

    /// <summary>A side panel is over the film.</summary>
    private bool PlayerPanelIsOpen => (_reportOpen && CanReportProblems) || (_chaptersOpen && PlayingChapters.Count > 0)
        || (_queueOpen && QueueIsRunning);

    /// <summary>Closes the side panel over the film (the report, the chapters or the queue), if one is
    /// open: one at a time, as they are shown. False when none was.</summary>
    private bool CloseOpenPlayerPanel()
    {
        if (_reportOpen && CanReportProblems) { CloseReport(); return true; }
        if (_chaptersOpen && PlayingChapters.Count > 0) { CloseChapters(); return true; }
        if (_queueOpen && QueueIsRunning) { CloseQueue(); return true; }
        return false;
    }

    /// <summary>Between pressing Play and the first frame: the server is being asked how,
    /// then mpv is opening the stream. Both can take a second over a LAN.</summary>
    private Element PlayerWaiting()
    {
        var column = Flex.Column(gap: Halide.S3).FlexGrow(1)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .AutomationId("player-waiting");
        column.AddChild(Ui.Icon(Icons.Loading, 24f, Halide.Accent));
        column.AddChild(Text.New(_playingItem is { } item ? $"Opening {item.Name}…" : "Opening…")
            .FontSize(14f).TextColor(Halide.TextDim));
        // The key that stops, said as the device has it: Esc on a keyboard, Back on a phone's or a
        // TV's (Back stops the film where there is no Escape). The media keys bound to it go unsaid.
        column.AddChild(Text.New(Ui.HasKeyboard ? "Esc stops" : "Back stops").FontSize(11.5f).TextColor(Halide.TextFaint));
        return column;
    }

    private Element PlayerTitleStrip()
    {
        var strip = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center).FlexShrink(0)
            .Padding(new Thickness(0, Halide.S4, 0, Halide.S3))
            .Background(Halide.Alpha(Halide.Bg, 0.82));
        // In a narrow window the buttons are a row of their own, and the title goes under them.
        if (Halide.Narrow)
        {
            strip.Gap(Halide.S1).Padding(new Thickness(Halide.S1, Halide.S2, Halide.S2, Halide.S2));
            strip.Flex.Wrap = FlexWrap.Wrap;
        }
        else strip.Height(56);
        strip.Position.Type = PositionType.Absolute;
        strip.Position.Left = Dimension.Px(0);
        strip.Position.Top = Dimension.Px(0);
        strip.Box.Width = Dimension.Percent(100);

        // Named for the arrow it draws: it stops the film and goes back. TalkBack said "Stop" for an
        // arrow that points back (a Galaxy S25).
        strip.AddChild(Ui.IconButton(Icons.Back, Ui.HasKeyboard ? "Back (Esc)" : "Back", () => StopPlayback(report: true),
            16f, Halide.Text, "player-back"));

        var titles = Flex.Column(gap: 1).FlexGrow(1).FlexShrink(1);
        if (_playingItem is { } item)
        {
            titles.AddChild(Ui.Line(item.Name, 14f, Halide.Text).MaxLines(Halide.Narrow ? 2 : 1));
            var sub = item.Kind == MediaKind.Episode && item.SeriesName is { Length: > 0 } series
                ? $"{series} · {item.SubLine}"
                : item.SubLine;
            if (sub.Length > 0) titles.AddChild(Ui.Line(sub, 11.5f, Halide.TextMuted));
        }
        strip.AddChild(Halide.Narrow ? Box.New().FlexGrow(1) : titles);

        if (QueueIsRunning)
            strip.AddChild(Ui.IconButton(Icons.Episodes, $"Queue — {_queueIndex + 1} of {_queue.Count} (Q)",
                ToggleQueue, 15f, _queueOpen ? Halide.Accent : Halide.TextDim, "player-queue"));

        if (PlayingChapters.Count > 0)
            strip.AddChild(Ui.IconButton(Icons.Episodes, $"Chapters ({PlayingChapters.Count}) — C",
                ToggleChapters, 15f, _chaptersOpen ? Halide.Accent : Halide.TextDim, "player-chapters"));

        // Something wrong with what is playing goes to the request server, for whoever
        // looks after the library.
        if (CanReportProblems)
            strip.AddChild(Ui.IconButton(Icons.Report, "Report a problem", ToggleReport, 15f,
                _reportOpen ? Halide.Accent : Halide.TextDim, "player-report"));

        if (Halide.Narrow) strip.AddChild(titles.Width(Dimension.Percent(100)).Padding(new Thickness(0, Halide.S2)));

        // What the server is actually doing with the stream: a direct play and a transcode
        // feel identical until something stutters, and then it is the first question.
        if (_playback is { } target)
            strip.AddChild((target.Downloaded || target.StreamUrl.IsFile
                ? Ui.Chip("Downloaded", Halide.StatusOk)
                : Ui.Chip(target.Transcoding ? "Transcoding" : "Direct play",
                    target.Transcoding ? Halide.StatusWarn : Halide.StatusOk))
                // Under the title in a narrow window, and in line with it.
                .Margin(new Thickness(0, 0, 0, Halide.Narrow ? Halide.S2 : 0f)));

        if (_player?.Error is { Length: > 0 } error)
            strip.AddChild(Ui.Chip(error, Halide.StatusFail).FlexShrink(Halide.Narrow ? 1 : 0));

        strip.AccessibleRole(AccessibilityRole.Group);
        strip.AccessibleName(_playingItem is { } playing ? "Playing " + playing.Name : "Player");
        return strip;
    }
}
