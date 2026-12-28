using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Core.Threading;
using HultUI.Icons;

namespace HultUI.Media;

// Inside a HultUI.* namespace bare `Text` binds to the HultUI.Text namespace.
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// A <see cref="VideoElement"/> with a transport bar: play/pause, a scrubber with the
/// elapsed and total time, mute and volume, playback speed, subtitle and audio track
/// menus, and a full-screen button. The bar hides while playing once the pointer has
/// been still for <see cref="AutoHideDelay"/> and comes back on any movement or key, and when the
/// focus comes to one of its controls. It stays while the keyboard has one of them.
/// </summary>
/// <remarks>
/// <para>Keys, when the player has focus (clicking the picture gives it focus): Space
/// and K play/pause; Left/Right seek by <see cref="SeekStep"/>, J/L by <see cref="JumpStep"/>;
/// Up/Down change the volume; M mutes; F asks for full screen; Home/End go to the
/// start/end; 0–9 jump to that tenth of the media; G/H show the subtitles 0.1 s earlier or
/// later. All without modifiers — an app's Ctrl chords pass through — and listed in
/// <see cref="Shortcuts"/>. Tab goes through the bar, hidden or not, and Escape in it goes back to the
/// picture.</para>
///
/// <para>The subtitle and audio menus open a timing strip for <see cref="MediaPlayer.SubtitleDelay"/>
/// and <see cref="MediaPlayer.AudioDelay"/>, which says every offset as a direction against the
/// picture ("Sound plays 0.10 s later"), never as a signed number (docs/design/SYNC-OFFSETS.md).</para>
///
/// <para>Full screen is the application's to grant — the component knows no window —
/// so <see cref="FullscreenRequested"/> is raised and the app sets
/// <see cref="IsFullscreen"/> once it has done whatever that means for it.</para>
///
/// <para>Colours come from <see cref="VideoPlayerTheme"/> through the app's theme.</para>
/// </remarks>
public sealed class VideoPlayer : Component
{
    private static readonly double[] Rates = [0.5, 0.75, 1, 1.25, 1.5, 2];

    private readonly Signal<bool> _controlsVisible = new(true);
    // Back on a D-pad put the controls away: they stay away over a paused picture too, which shows
    // them otherwise, until anything shows them again (Show).
    private readonly Signal<bool> _dismissed = new(false);
    private readonly Signal<TimeSpan> _jumpStep = new(TimeSpan.FromSeconds(10));   // the buttons carry it in their names
    // The bar's level while it fades. A tween writes it and the bar on screen (SetBarOpacity);
    // Build reads it as a plain field, so a fade frame rebuilds nothing.
    private float _barOpacity = 1f;
    private readonly Signal<bool> _fullscreen = new(false);

    /// <summary>
    /// Whether the player is narrower than its one-row bar (<see cref="NarrowWidth"/>): a phone held
    /// upright, 360 to 412 DIP. The bar is then two rows, the scrubber across the whole width over the
    /// buttons, and has no volume slider (a phone has its volume keys); in one row at 412 DIP the
    /// buttons lay over the time and the scrubber had no room (seen on the emulator). On a D-pad too
    /// (a TV, whose remote has the volume keys), so the remote can walk the buttons. Three rows under
    /// <see cref="ThreeRowsWidth"/>, a phone at a large font size: two of buttons, which lay over each
    /// other in one.
    /// </summary>
    private readonly Signal<int> _rows = new(1);

    /// <summary>Below this width, in layout units, the bar is two rows.</summary>
    internal const float NarrowWidth = 560f;

    /// <summary>Below this width, in layout units, the bar is three rows: its buttons need about 340 in
    /// one, a phone's Roboto and a speed of "1.25×" counted.</summary>
    internal const float ThreeRowsWidth = 350f;

    /// <summary>
    /// The rows of the timing strip: five, or three in a player with little height over its bar
    /// (<see cref="LowHeight"/>), a phone on its side at a large font size, 457 x 206 at 2.0. The
    /// slider of five was off the top of the screen there. Two, without the hint, where three have no
    /// room either (<see cref="LowestHeight"/>). Always five under <see cref="ThreeRowsWidth"/>, where
    /// the strip's words and its slider have no room beside each other.
    /// </summary>
    private readonly Signal<int> _timingRows = new(5);

    /// <summary>With less than this over the bar, in layout units, the timing strip is the low one: the
    /// other is up to 172 with the space under it, and an app's title over the picture about 56.</summary>
    internal const float LowHeight = 230f;

    /// <summary>With less than this over the bar, the strip has no hint: a phone 360 wide on its side at
    /// 2.0, whose 180 units of height the system's bars take 23 of.</summary>
    internal const float LowestHeight = 86f;
    private readonly Signal<VideoPlayerTheme> _theme = new(VideoPlayerTheme.CreateDefault(Theme.Light));
    /// <summary>Where the pointer is on the scrubber, in seconds, while it is over it. A plain
    /// field: a move along the track writes the preview card in place (<see cref="ShowPreview"/>).</summary>
    private double? _previewAt;
    /// <summary>
    /// Bumped when the preview card is to come or go — the pointer reaching or leaving the
    /// track, a still arriving for a point that had none — which a build does. The one thing
    /// about the preview <see cref="Build"/> reads. It read the hovered position itself, so the
    /// player was built again on every frame the pointer moved along the track (about 42 KB a
    /// frame, with or without a card).
    /// </summary>
    private readonly Signal<int> _previewComesOrGoes = new(0);
    /// <summary>The card on screen and the two things in it a move changes, or null while no
    /// card shows: <see cref="Build"/> points them at the card it makes and clears them when it
    /// makes none.</summary>
    private readonly Ref<BoxElement> _card = new();
    private readonly Ref<ImageElement> _cardPicture = new();
    private readonly Ref<TextElement> _cardTime = new();
    /// <summary>The time the card reads, so a move that stays on one still formats nothing.</summary>
    private TimeSpan _cardTimeShown;
    /// <summary>Made once: the scrubber is handed the same delegate by every build.</summary>
    private readonly Action<double?> _hoverAt;
    /// <summary>The scrubber itself, so the preview can be placed over the point being
    /// hovered rather than over the middle of the bar.</summary>
    private readonly Ref<SliderElement> _scrubber = new();
    /// <summary>The elapsed time, which a position report rewrites in place.</summary>
    private readonly Ref<TextElement> _elapsed = new();
    /// <summary>The transport bar, whose opacity a fade writes in place.</summary>
    private readonly Ref<BoxElement> _bar = new();
    /// <summary>The bar's play/pause button, where a D-pad's Up or Down from the picture goes.</summary>
    private readonly Ref<BoxElement> _playButton = new();
    /// <summary>The pointer was used last in the player, and not a key or a reader: the focus a click left
    /// on a control of the bar does not hold the bar (<see cref="FadeOut"/>).</summary>
    private bool _pointerLast;
    /// <summary>Made once, as <see cref="_hoverAt"/>.</summary>
    private readonly Action<FocusEvent> _focusInBar;
    private readonly Action<BlurEvent> _blurInBar;
    private TweenHandle _hideTimer;
    private TweenHandle _fade;
    private Effect? _playingWatch;
    private Effect? _positionWatch;

    /// <summary>Which offset the timing strip over the bar sets, if it is open
    /// (docs/design/SYNC-OFFSETS.md §3).</summary>
    private enum Timing : byte { None, Subtitles, Sound }
    private readonly Signal<Timing> _timing = new(Timing.None);
    /// <summary>A menu opened the strip: its slider takes the focus once it is on screen. G and H
    /// open it without moving the focus, and it goes with the bar.</summary>
    private bool _focusTiming;
    private readonly Ref<BoxElement> _timingStrip = new();
    private readonly Ref<SliderElement> _timingSlider = new();
    /// <summary>The buttons whose menus open the strip, where the focus goes back when it closes.</summary>
    private readonly Ref<BoxElement> _subtitlesButton = new();
    private readonly Ref<BoxElement> _audioButton = new();
    private static readonly TimeSpan SubtitleStep = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan SoundStep = TimeSpan.FromMilliseconds(50);

    public VideoPlayer(MediaPlayer player)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        _hoverAt = HoverAt;
        // Tab, or a reader, on a control of a hidden bar shows it: a focus nobody can see is no help
        // (WCAG 2.4.7). Leaving it starts the time anew.
        _focusInBar = e =>
        {
            _pointerLast = e.Reason == FocusReason.Pointer;
            Reveal();
        };
        _blurInBar = _ => ScheduleHide();
    }

    public MediaPlayer Player { get; }

    /// <summary>Hide the bar while playing after <see cref="AutoHideDelay"/> without pointer movement.</summary>
    public bool AutoHideControls { get; set; } = true;
    public TimeSpan AutoHideDelay { get; set; } = TimeSpan.FromSeconds(2.5);
    /// <summary>How far Left/Right seek.</summary>
    public TimeSpan SeekStep { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>How far the jump buttons, and J/L, seek.</summary>
    public TimeSpan JumpStep { get => _jumpStep.Value; set => _jumpStep.Value = value; }

    /// <summary>
    /// The player's keys, for an app's help or legend to name. Matched exactly: they used to
    /// ignore modifiers, so the focused player took Ctrl+F, Ctrl+L and the rest of an app's
    /// chords as its own letters.
    /// </summary>
    public static ShortcutMap Shortcuts { get; } = BuildShortcuts();

    private static ShortcutMap BuildShortcuts()
    {
        static KeyChord K(KeyCode key) => new(key);
        var map = new ShortcutMap();
        // The group is what an app asks for them by; the titles are in the app's language.
        const string group = "Player";
        // The media keys: a TV remote's play/pause, fast-forward and rewind, a keyboard's play and
        // pause (docs/design/TV-VIDEO.md §2). Stop, next and previous are the app's to bind: what
        // they mean (leave the film, the next in a queue) is not the player's to know.
        map.Add("play", group, () => MediaStrings.Current.PlayOrPause, K(KeyCode.Space), K(KeyCode.K), K(KeyCode.MediaPlayPause));
        map.Add("playOnly", group, () => MediaStrings.Current.Play, K(KeyCode.MediaPlay));
        map.Add("pauseOnly", group, () => MediaStrings.Current.Pause, K(KeyCode.MediaPause));
        map.Add("back", group, () => MediaStrings.Current.BackALittle, K(KeyCode.Left));
        map.Add("forward", group, () => MediaStrings.Current.ForwardALittle, K(KeyCode.Right));
        map.Add("jumpBack", group, () => MediaStrings.Current.JumpBack, K(KeyCode.J), K(KeyCode.MediaRewind));
        map.Add("jumpForward", group, () => MediaStrings.Current.JumpForward, K(KeyCode.L), K(KeyCode.MediaFastForward));
        map.Add("louder", group, () => MediaStrings.Current.Louder, K(KeyCode.Up));
        map.Add("quieter", group, () => MediaStrings.Current.Quieter, K(KeyCode.Down));
        map.Add("mute", group, () => MediaStrings.Current.Mute, K(KeyCode.M));
        map.Add("fullscreen", group, () => MediaStrings.Current.FullScreen, K(KeyCode.F));
        // As VLC has them. No key for the sound's: VLC's J and K are this player's jump and play.
        map.Add("subtitlesEarlier", group, () => MediaStrings.Current.SubtitlesEarlierKey, K(KeyCode.G));
        map.Add("subtitlesLater", group, () => MediaStrings.Current.SubtitlesLaterKey, K(KeyCode.H));
        map.Add("start", group, () => MediaStrings.Current.ToTheStart, K(KeyCode.Home));
        map.Add("end", group, () => MediaStrings.Current.ToTheEnd, K(KeyCode.End));
        map.Add("tenth", group, () => MediaStrings.Current.ToThatTenth,
            Enumerable.Range(0, 10).Select(n => new KeyChord(KeyCode.Digit0 + (ushort)n)).ToArray()).Shown("0 – 9");
        return map;
    }
    /// <summary>How long the bar takes to fade out once the pointer has been still.</summary>
    public TimeSpan FadeDuration { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Asked for a still to show while the scrubber is hovered or dragged, at the position
    /// under the pointer. Null — the default, or a null answer — means no preview: the
    /// player shows the time alone, which is what it always did.
    ///
    /// <para>Called once per frame drawn while the pointer moves along the track, and during
    /// a build, so it must be cheap and must not block. An app backed by a server answers from
    /// a cache and starts the fetch on a miss, so the picture appears a frame or two later
    /// rather than holding the frame.</para>
    /// </summary>
    public Func<TimeSpan, VideoPreviewFrame?>? PreviewFrame { get; set; }

    /// <summary>How wide the preview still is drawn. Its height follows the frame.</summary>
    public float PreviewWidth { get; set; } = 176f;

    /// <summary>
    /// Where the chapters start, which cuts the scrubber into one piece per chapter. Empty
    /// — the default — leaves it one continuous track. The player does not know what a
    /// chapter is beyond this: the app hands over the marks it has.
    /// </summary>
    public IReadOnlyList<TimeSpan> ChapterMarks
    {
        get => _chapterMarks;
        set
        {
            _chapterMarks = value ?? [];
            // Converted once per change rather than once per build: the player rebuilds on
            // every show, hide and hover of the bar, and this list only moves when the film does.
            _chapterSeconds = _chapterMarks.Count > 0
                ? _chapterMarks.Select(c => c.TotalSeconds).ToArray()
                : [];
            MarkDirty();
        }
    }
    private IReadOnlyList<TimeSpan> _chapterMarks = [];
    private double[] _chapterSeconds = [];

    /// <summary>The user asked for full screen (the F key or the button). The app decides what that means.</summary>
    public event Action? FullscreenRequested;

    /// <summary>Set by the app; only changes which glyph the full-screen button shows.</summary>
    public bool IsFullscreen
    {
        get => _fullscreen.Value;
        set => _fullscreen.Value = value;
    }

    /// <summary>Whether the transport bar is showing. True while paused, unless Back on a D-pad put
    /// it away.</summary>
    public bool ControlsVisible => Shown(_controlsVisible.Value, Player.IsPlaying, _dismissed.Value);

    /// <summary>The controls are on screen: shown and not faded out, or over a paused picture that
    /// Back has not cleared.</summary>
    private static bool Shown(bool controlsVisible, bool playing, bool dismissed) =>
        controlsVisible || (!playing && !dismissed);

    // ──── Lifecycle ────

    protected internal override void OnMount()
    {
        base.OnMount();
        // Playing starts the hide countdown; anything else shows the bar and keeps it.
        _playingWatch = new Effect(() =>
        {
            if (Player.IsPlaying) ScheduleHide();
            else Show();
        });
        // A position report, ten a second from mpv while playing, moves the elapsed time and the
        // scrubber's thumb and nothing else, so it writes those two on the mounted elements and
        // Build reads the position untracked. It used to rebuild the whole player, about 22
        // elements and 41 KB a report, with the bar shown or hidden.
        _positionWatch = new Effect(ShowPosition);
    }

    /// <summary>
    /// The position, on the elements that show it: the elapsed time and the scrubber. Reads
    /// <see cref="MediaPlayer.Position"/> and <see cref="MediaPlayer.Duration"/>, so it runs
    /// again when either moves. The scrubber's value tells a reader where it is, at most every
    /// 250 ms (<see cref="AccessibilityProperties.RangeValue"/>), as the rebuilt one did.
    /// </summary>
    private void ShowPosition()
    {
        var position = Player.Position;
        var duration = Player.Duration;
        if (_elapsed.Current is { } elapsed) elapsed.Content = FormatTime(position, duration);
        if (_scrubber.Current is { } scrubber) scrubber.Value = position.TotalSeconds;
    }

    protected internal override void OnUnmount()
    {
        _hideTimer.Cancel();
        _fade.Cancel();
        _playingWatch?.Dispose();
        _playingWatch = null;
        _positionWatch?.Dispose();
        _positionWatch = null;
        base.OnUnmount();
    }

    /// <summary>Called by the root element's theme pass; deferred a frame so a rebuild never runs inside the style walk.</summary>
    internal void OnTheme(VideoPlayerTheme theme)
    {
        if (ReferenceEquals(theme, _theme.Peek())) return;
        Application.InvokeOnMainThread(() => _theme.Value = theme);
    }

    private void Reveal()
    {
        Show();
        ScheduleHide();
    }

    /// <summary>The bar, at once: cancels any fade and a pending hide.</summary>
    private void Show()
    {
        _hideTimer.Cancel();
        _fade.Cancel();
        _dismissed.Value = false;
        _controlsVisible.Value = true;
        float from = _barOpacity;
        if (from >= 1f) return;
        // Coming back is quick — half the fade-out — so the pointer never waits on it.
        _fade = Animate.Value(from, 1f, SetBarOpacity)
            .Duration((float)FadeDuration.TotalSeconds * 0.5f)
            .Start();
    }

    private void ScheduleHide()
    {
        _hideTimer.Cancel();
        if (!AutoHideControls) return;
        // A delayed tween is the framework's timer: it runs on the frame loop's clock, which
        // wakes once for it when the delay is out, and cancels cleanly.
        _hideTimer = Animate.After((float)AutoHideDelay.TotalSeconds, FadeOut);
    }

    private void FadeOut()
    {
        if (!Player.IsPlaying) return;
        // A menu of the bar's (the speed, the subtitles) is open: the bar stays under it, and the
        // focus on its button, rather than fading out from under the menu that is being read.
        if (_root.Current?.OverlayHost is Window { ContextMenuOpen: true })
        {
            ScheduleHide();
            return;
        }
        // So does the timing strip while it has the focus. One G or H opened without the focus goes
        // with the bar.
        if (_timing.Peek() != Timing.None)
        {
            if (FocusIn(_timingStrip.Current))
            {
                ScheduleHide();
                return;
            }
            _timing.Value = Timing.None;
        }
        if (FocusInBar())
        {
            // The keyboard or a reader is on one of its controls: the bar stays, as Chromium's does. Escape
            // leaves it (OnKey).
            if (!DPad && !_pointerLast)
            {
                ScheduleHide();
                return;
            }
            // On a D-pad, and after a click, the control gives the focus back to the picture as the bar
            // goes: no one is left on a button no one can see, and OK or Space plays and pauses again.
            _root.Current?.Focus();
        }
        _hideTimer.Cancel();   // the control that lost the focus started it (_blurInBar)
        _fade.Cancel();
        _fade = Animate.Value(_barOpacity, 0f, SetBarOpacity)
            .Duration((float)FadeDuration.TotalSeconds)
            .OnComplete(() => _controlsVisible.Value = false)
            .Start();
    }

    /// <summary>
    /// A step of a fade: the level, and the bar on screen at it — a repaint, nothing more. The
    /// level was a signal Build read, so every frame of a fade rebuilt the player (Reel: 166
    /// rebuilds in 12 s, 38 KB each, three quarters of what its UI thread allocated). Where the
    /// fade starts and ends, <see cref="_controlsVisible"/> still rebuilds the player, which
    /// takes the level from here.
    /// </summary>
    private void SetBarOpacity(float level)
    {
        _barOpacity = level;
        // Read outside any effect: the tween steps from the frame loop.
        bool playing = Player.IsPlaying;
        if (_bar.Current is { } bar)
            bar.Opacity = BarOpacity(Shown(_controlsVisible.Peek(), playing, _dismissed.Peek()), playing);
    }

    /// <summary>The bar's opacity: gone while hidden, whole while paused (the fade runs only
    /// while playing), otherwise the fade's level.</summary>
    private float BarOpacity(bool shown, bool playing) =>
        shown ? (playing ? _barOpacity : 1f) : 0f;

    /// <summary>
    /// Back on a D-pad with the controls on screen (docs/design/TV-VIDEO.md §2b, the user's choice):
    /// they go at once, the title strip an app shows with them too, and the picture has the focus, so
    /// the next Back leaves the film. Over a paused picture as well, which shows them otherwise.
    /// </summary>
    private void Dismiss()
    {
        _root.Current?.Focus();   // first: a control that loses the focus starts the time (_blurInBar)
        _hideTimer.Cancel();
        _fade.Cancel();
        _barOpacity = 0f;
        _timing.Value = Timing.None;
        _dismissed.Value = true;
        _controlsVisible.Value = false;
    }

    // ──── Timing (docs/design/SYNC-OFFSETS.md) ────

    /// <summary>Opens the timing strip for one offset, the bar with it. From a menu the slider takes
    /// the focus once it is on screen (<see cref="OnAfterBuild"/>).</summary>
    private void OpenTiming(Timing timing, bool focus)
    {
        // The flag first: setting the signal can build the player there and then.
        _focusTiming = focus;
        _timing.Value = timing;
        Show();
        if (!focus) ScheduleHide();
    }

    /// <summary>Back or Escape with the strip open: it closes, and the focus it had goes back to the
    /// button whose menu opened it. The bar stays.</summary>
    private void CloseTiming()
    {
        var timing = _timing.Peek();
        bool hadFocus = FocusIn(_timingStrip.Current);
        _timing.Value = Timing.None;
        _focusTiming = false;
        if (hadFocus)
        {
            var opener = timing == Timing.Subtitles ? _subtitlesButton.Current : _audioButton.Current;
            if (opener is not null) opener.Focus();
            else _root.Current?.Focus();
        }
        Reveal();
    }

    private static bool CanTimeSubtitles(MediaPlayer player) =>
        (player.Capabilities & BackendCapabilities.SubtitleDelay) != 0 && player.SubtitleTracks.Count > 0;

    private static bool CanTimeSound(MediaPlayer player) =>
        (player.Capabilities & BackendCapabilities.AudioDelay) != 0 && player.AudioTracks.Count > 0;

    /// <summary>One offset set from the strip's slider or a key, rounded to its step, and said in
    /// words for a reader: the slider's own value would be a bare, signed number.</summary>
    private void SetDelay(Timing timing, TimeSpan delay)
    {
        var step = timing == Timing.Subtitles ? SubtitleStep : SoundStep;
        delay = TimeSpan.FromTicks((long)Math.Round(delay.Ticks / (double)step.Ticks) * step.Ticks);
        if (timing == Timing.Subtitles) Player.SubtitleDelay = delay;
        else Player.AudioDelay = delay;
        var now = timing == Timing.Subtitles ? Player.SubtitleDelay : Player.AudioDelay;
        ((Element?)_timingSlider.Current ?? _root.Current)?.Announce(TimingWords(timing == Timing.Subtitles, now));
    }

    /// <summary>G or H: the subtitles a step earlier or later, the strip shown for a moment.</summary>
    private void NudgeSubtitles(int direction)
    {
        SetDelay(Timing.Subtitles, Player.SubtitleDelay + SubtitleStep * direction);
        if (_timing.Peek() != Timing.Subtitles) OpenTiming(Timing.Subtitles, focus: false);
    }

    /// <summary>
    /// An offset as a direction against the picture, never a signed number (the user: a bare "+0.5"
    /// leaves the viewer guessing which way it went): "Subtitles show 0.3 s later", "Sound plays
    /// 0.15 s earlier", "In sync".
    /// </summary>
    internal static string TimingWords(bool subtitles, TimeSpan delay)
    {
        var words = MediaStrings.Current;
        double seconds = delay.TotalSeconds, size = Math.Abs(seconds);
        if (size < InSyncSeconds) return words.InSync;
        return seconds > 0
            ? subtitles ? words.SubtitlesLater(size) : words.SoundLater(size)
            : subtitles ? words.SubtitlesEarlier(size) : words.SoundEarlier(size);
    }

    /// <summary>"0.3 s later", "0.15 s earlier", or null at zero: a menu item's hint.</summary>
    internal static string? TimingAmount(TimeSpan delay)
    {
        double seconds = delay.TotalSeconds;
        if (Math.Abs(seconds) < InSyncSeconds) return null;
        return seconds > 0 ? MediaStrings.Current.LaterBy(seconds) : MediaStrings.Current.EarlierBy(-seconds);
    }

    /// <summary>An offset under this is none.</summary>
    private const double InSyncSeconds = 0.0005;

    /// <summary>Whether the focus is on <paramref name="container"/> or inside it.</summary>
    private static bool FocusIn(Element? container)
    {
        if (container?.FocusManager?.FocusedElement is not { } focused) return false;
        for (Element? e = focused; e is not null; e = e.Parent)
            if (ReferenceEquals(e, container)) return true;
        return false;
    }

    // ──── Build ────

    /// <summary>
    /// The picture element that is actually mounted — what <see cref="FocusPicture"/> hands
    /// the keyboard to. A <see cref="Ref{T}"/> rather than the instance this component's
    /// Build returned: the reconciler patches a rebuilt element into the mounted one and
    /// throws the new instance away, so focusing what Build made would focus an element
    /// that is no longer in the tree.
    /// </summary>
    private readonly Ref<VideoPlayerRootElement> _root = new();
    private bool _pendingFocus;

    /// <summary>
    /// Gives the picture the keyboard, so the transport keys work without clicking it
    /// first. An app that opens the player as its own screen calls this when it appears;
    /// one that embeds the player in a page usually should not, since focus belongs to
    /// whatever the person was doing.
    /// </summary>
    public void FocusPicture()
    {
        _pendingFocus = true;
        _focusAttemptsLeft = FocusAttempts;
        MarkDirty();
    }

    /// <summary>
    /// How many builds a pending focus waits for the tree to be ready. Generous because
    /// these are builds, not seconds: the player rebuilds for its theme once mounted, as its
    /// file opens, plays and pauses, and as the bar shows and hides.
    /// </summary>
    private const int FocusAttempts = 60;
    private int _focusAttemptsLeft;

    /// <summary>
    /// Focus is taken after a build, and not necessarily the first one.
    ///
    /// <para>A component's first build runs eagerly in its constructor, before anything has
    /// mounted it — and an element that is not in a window yet has no focus manager to ask,
    /// so focusing it there does nothing at all. Retrying on each later build costs nothing
    /// (the first comes a frame after mounting, when the root hands the player its theme) and
    /// lands the moment the tree is real. It is not retried by marking the component dirty,
    /// which would just run the same unmounted build again in the same breath.</para>
    /// </summary>
    protected internal override void OnAfterBuild()
    {
        SayNotice();
        // The strip a menu opened: its slider takes the focus once the build is mounted. Posted, not
        // done here: the element this build made is patched into the tree after it.
        if (_focusTiming && _timing.Peek() != Timing.None)
        {
            _focusTiming = false;
            Application.InvokeOnMainThread(() =>
            {
                if (_timingSlider.Current is { } slider && CanTakeFocus(slider)) slider.Focus();
            });
        }
        if (!_pendingFocus) return;
        if (_root.Current is { } picture && CanTakeFocus(picture))
        {
            _pendingFocus = false;
            picture.Focus();
            return;
        }
        if (--_focusAttemptsLeft <= 0) _pendingFocus = false;
    }

    /// <summary>Whether the element is in a tree that can hold focus — the same walk
    /// <see cref="Element.Focus"/> does, asked before rather than after.</summary>
    private static bool CanTakeFocus(Element element)
    {
        for (var e = element; e is not null; e = e.Parent)
            if (e.FocusManager is not null) return true;
        return false;
    }

    /// <summary>How many times <see cref="Build"/> has run: what the tests and the perf suite
    /// count when they check what a position report, a fade frame or a scrubber hover costs.</summary>
    internal int Builds { get; private set; }

    /// <summary>The position the scrubber is hovered at, for the tests and the perf suite.</summary>
    internal double? PreviewAt => _previewAt;

    public override Element Build()
    {
        Builds++;
        var theme = _theme.Value;
        var player = Player;
        bool playing = player.IsPlaying;
        bool controls = Shown(_controlsVisible.Value, playing, _dismissed.Value);
        float opacity = BarOpacity(controls, playing);

        // Read before building: WithRef points a ref at the element just created, whose
        // layout has not been computed yet, so the scrubber's geometry has to be taken
        // from the frame that has actually been laid out — this one's predecessor.
        var trackBox = _scrubber.Current?.Layout.AbsoluteContentBox;
        var rootBox = _root.Current?.Layout.AbsoluteContentBox;

        var root = new VideoPlayerRootElement(this)
            .Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .Background(theme.Backdrop)
            .AccessibleName(MediaStrings.Current.Player).AutomationId("video-player")
            .OnKeyDown(OnKey)
            .OnClick(e =>
            {
                if (e.Handled) return;
                ((Element)e.CurrentTarget).Focus();
                player.TogglePlay();
                Reveal();
            })
            .OnPointerEnter(_ => Reveal())
            .OnPointerLeave(_ => ScheduleHide());
        root.IsFocusable = true;
        root.ShowsFocusVisual = false;   // it holds the keys, and is often the whole window: no frame round the picture
        // Explicit: a box with a click handler would otherwise be announced as a button.
        root.Role = AccessibilityRole.Group;
        root.On<PointerMoveEvent>(_ => Reveal());
        // On the way down, as the bar's buttons keep their own keys and clicks. Not Escape, which asks
        // which of the two it was.
        root.On<PointerDownEvent>(EventPhase.Capture, _ => _pointerLast = true);
        root.On<KeyDownEvent>(EventPhase.Capture, e => { if (e.Key != KeyCode.Escape) _pointerLast = false; });
        // Narrow (a phone held upright): the bar in two rows or three, from the width the player was laid
        // out at. A change of it rebuilds the player once. On a D-pad too, at any width: in one row
        // the scrubber sat between the buttons and took Left and Right, so the remote could not walk
        // past it to the volume, the speed or the subtitles (a Shield TV). In two rows Up and Down go
        // between the scrubber and the buttons.
        root.OnLayoutChanged(e =>
        {
            if (!e.SizeChanged) return;
            int rows = e.Box.Width < ThreeRowsWidth ? 3 : e.Box.Width < NarrowWidth || DPad ? 2 : 1;
            if (rows != _rows.Value) _rows.Value = rows;
            float over = e.Box.Height - BarHeight(_theme.Peek(), rows);
            int timingRows = rows > 2 || over >= LowHeight ? 5 : over >= LowestHeight ? 3 : 2;
            if (timingRows != _timingRows.Value) _timingRows.Value = timingRows;
        });
        root.WithRef(_root);

        root.Children(
            Video.New(player).Width(Dimension.Percent(100)).Height(Dimension.Percent(100)),
            Notice(theme, player),
            Bar(theme, player, playing, opacity),
            TimingStrip(theme, player, controls ? _timing.Value : Timing.None, opacity),
            Preview(theme, controls, trackBox, rootBox, player.Duration));
        return root;
    }

    /// <summary>
    /// The timing strip over the bar while one is open (docs/design/SYNC-OFFSETS.md §3): a title, a
    /// slider whose ends say <b>Earlier</b> and <b>Later</b> with a cut at its middle where it is in
    /// sync, the offset in words, what to do about the usual symptom, and Reset. An empty host
    /// otherwise, so the player's children stay the same in number. In a low player
    /// (<see cref="_timingRows"/>) the offset stands beside the title, and Reset beside the slider.
    /// </summary>
    private Element TimingStrip(VideoPlayerTheme theme, MediaPlayer player, Timing timing, float opacity)
    {
        int rows = _rows.Value;
        int timingRows = _timingRows.Value;
        bool low = timingRows < 5;
        var host = Box.New().Width(Dimension.Percent(100)).AlignItems(AlignItems.Center).AutomationId("video-timing");
        host.Position.Type = PositionType.Absolute;
        host.Position.Left = Dimension.Px(0);
        host.Position.Bottom = Dimension.Px(BarHeight(theme, rows) + (timingRows == 2 ? 4f : 8f));
        if (timing == Timing.None)
        {
            host.IsHitTestVisible = false;
            return host;
        }

        var words = MediaStrings.Current;
        bool subtitles = timing == Timing.Subtitles;
        // Tracked: a step rebuilds the strip with its new words.
        var delay = subtitles ? player.SubtitleDelay : player.AudioDelay;
        double limit = (subtitles ? MediaPlayer.MaxSubtitleDelay : MediaPlayer.MaxAudioDelay).TotalSeconds;
        string title = subtitles ? words.SubtitleTiming : words.SoundSync;

        var slider = Slider.New(delay.TotalSeconds, -limit, limit)
            .Width(rows > 1 ? 150f : 240f)
            .AccessibleName(title).AutomationId("video-timing-slider")
            .OnValueChanged(seconds => SetDelay(timing, TimeSpan.FromSeconds(seconds)));
        slider.Step = (subtitles ? SubtitleStep : SoundStep).TotalSeconds;
        // The cut at the middle, where it is in sync: the knob's side of it is the direction.
        slider.Segments = [0d];
        slider.WithRef(_timingSlider);

        var reset = Box.New()
            .Height(low ? 28f : 32f).Padding(new Thickness(low ? 4f : 6f, 12f, low ? 4f : 6f, 12f)).CornerRadius(6f)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Cursor(CursorType.Pointer)
            .AccessibleName(words.ResetToInSync).AutomationId("video-timing-reset")
            .Children(Text.New(words.Reset).TextColor(theme.Foreground));
        Wire(reset, theme, () => SetDelay(timing, TimeSpan.Zero));

        var strip = Flex.Column(gap: low ? 2 : 6)
            .Padding(low ? new Thickness(4f, 10f, 4f, 10f) : new Thickness(10f)).CornerRadius(8f).Background(theme.Scrim)
            .AlignItems(AlignItems.Center)
            .Opacity(opacity)
            .FontSize(theme.FontSize).TextColor(theme.Foreground)
            .AccessibleRole(AccessibilityRole.Group).AccessibleName(title)
            .AutomationId("video-timing-strip")
            // The strip's clicks are its own; the picture behind it must not toggle play.
            .OnClick(e => { e.Handled = true; e.StopPropagation = true; });
        var earlier = Text.New(words.Earlier).TextColor(theme.MutedForeground).MaxLines(1).AutomationId("video-timing-earlier");
        var later = Text.New(words.Later).TextColor(theme.MutedForeground).MaxLines(1).AutomationId("video-timing-later");
        var heading = Text.New(title).FontWeight(FontWeight.SemiBold).MaxLines(1);
        var value = Text.New(TimingWords(subtitles, delay)).MaxLines(1).AutomationId("video-timing-value");
        var hint = Text.New(subtitles ? words.SubtitleTimingHint : words.SoundSyncHint)
            .TextColor(theme.MutedForeground).MaxLines(low ? 1 : rows > 2 ? 5 : 2).AutomationId("video-timing-hint");
        if (low)
        {
            strip.Children(
                Flex.Row(gap: 12).Children(heading, value),
                Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(earlier, slider, later, reset));
            if (timingRows > 2) strip.AddChild(hint.TextOverflow(TextOverflow.Ellipsis));
        }
        else strip.Children(
            heading,
            // The words at the slider's ends; under them where the player is too narrow for all three.
            rows > 2
                ? Flex.Column(gap: 2).Children(slider,
                    Flex.Row(gap: 8).JustifyContent(JustifyContent.SpaceBetween).Children(earlier, later))
                : Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(earlier, slider, later),
            value,
            hint,
            reset);
        strip.WithRef(_timingStrip);
        host.Children(strip);
        return host;
    }

    /// <summary>
    /// The still for the point being hovered on the scrubber, floating just above the bar
    /// and centred on that point. Empty when nothing is hovered, when the bar is hidden,
    /// or when the app has no frame for that second yet — a preview that popped up blank
    /// while its tile downloaded would flicker on every pass along the track.
    ///
    /// <para>Built when the card comes or goes. While the pointer moves along the track the
    /// card on screen is moved and given its new still and time in place
    /// (<see cref="ShowPreview"/>).</para>
    /// </summary>
    private Element Preview(VideoPlayerTheme theme, bool controls, Rect? trackBox, Rect? rootBox,
        TimeSpan? duration)
    {
        // Full width: the card is placed inside it by its own Left, and a host with no
        // width would offer its children none — the label then wraps one character per
        // line and the card cannot be positioned along the track.
        var host = Box.New().Width(Dimension.Percent(100)).AutomationId("video-preview");
        host.Position.Type = PositionType.Absolute;
        host.Position.Left = Dimension.Px(0);
        host.Position.Bottom = Dimension.Px(BarHeight(theme, _rows.Value) + 8f);
        host.IsHitTestVisible = false;

        // Read so that a card coming or going rebuilds the player; the hovered position is not.
        _ = _previewComesOrGoes.Value;
        if (PreviewFor(_previewAt, controls) is not { } shown)
        {
            _card.Current = null;
            _cardPicture.Current = null;
            _cardTime.Current = null;
            return host;
        }
        var (frame, seconds) = shown;

        float width = PreviewWidthIn(rootBox);
        // The frame's own shape at the preview's width; 16:9 for a frame that has not said.
        var picture = HultUI.Core.Builders.Image.New(frame.Image).Width(width).AspectRatio(PreviewShape(frame));
        picture.SourceRect = frame.Source;
        picture.WithRef(_cardPicture);

        var card = Flex.Column(gap: 2)
            .Width(width + 8f)
            .Padding(4f).CornerRadius(6f).Background(theme.Scrim)
            .AlignItems(AlignItems.Center)
            // A group with a name, not a bare box: a reader scrubbing by keyboard is told
            // the preview is there, and the time inside it is the one node worth reading.
            .AccessibleRole(AccessibilityRole.Group)
            .AccessibleName(MediaStrings.Current.Preview)
            .AutomationId("video-preview-card");
        card.AddChild(picture);
        _cardTimeShown = frame.Time ?? TimeSpan.FromSeconds(seconds);
        card.AddChild(Text.New(FormatTime(_cardTimeShown, _cardTimeShown))
            .FontSize(theme.FontSize).TextColor(theme.Foreground).MaxLines(1).WithRef(_cardTime));

        card.Position.Type = PositionType.Absolute;
        card.Position.Left = Dimension.Px(PreviewLeft(seconds, width + 8f, trackBox, rootBox, duration));
        card.Position.Bottom = Dimension.Px(0);
        card.WithRef(_card);
        host.AddChild(card);
        return host;
    }

    /// <summary>The still to show for a hovered position, or null when there is none to show:
    /// nothing hovered, the bar hidden, no <see cref="PreviewFrame"/>, or no loaded frame from it.</summary>
    private (VideoPreviewFrame Frame, double Seconds)? PreviewFor(double? hovered, bool controls)
    {
        if (!controls || hovered is not { } seconds || PreviewFrame is not { } ask) return null;
        if (ask(TimeSpan.FromSeconds(seconds)) is not { } frame || !frame.Image.IsLoaded) return null;
        return (frame, seconds);
    }

    /// <summary>The still's own width to height, its crop's under a sprite sheet; 16:9 for a
    /// frame that has not said.</summary>
    private static float PreviewShape(VideoPreviewFrame frame)
    {
        var size = frame.Source is { } crop ? new Size(crop.Width, crop.Height) : frame.Image.IntrinsicSize;
        return size.Width > 0 && size.Height > 0 ? size.Width / size.Height : 16f / 9f;
    }

    /// <summary>The still's width: <see cref="PreviewWidth"/>, or what a narrower player has room
    /// for, its card and the space beside it counted.</summary>
    private float PreviewWidthIn(Rect? rootBox) =>
        rootBox is { Width: > 0f } root ? MathF.Max(1f, MathF.Min(PreviewWidth, root.Width - 16f)) : PreviewWidth;

    /// <summary>
    /// Where the card's left edge goes: centred on the hovered point, kept inside the picture —
    /// a preview half off the left edge is the one place a scrubber preview is always looked at
    /// (the start). The scrubber's and the root's boxes are the last laid-out frame's.
    /// </summary>
    private static float PreviewLeft(double seconds, float cardWidth, Rect? trackBox, Rect? rootBox, TimeSpan? duration)
    {
        float track = trackBox?.Width ?? 0f;
        float rootWidth = rootBox?.Width ?? 0f;
        double total = duration?.TotalSeconds ?? 0;
        double t = total > 0 ? Math.Clamp(seconds / total, 0, 1) : 0;
        // Before the first frame has laid the track out there is nothing to follow, so the
        // card starts in the middle rather than in the corner.
        float centre = track > 0
            ? (trackBox!.Value.X - (rootBox?.X ?? 0f)) + (float)(t * track)
            : rootWidth / 2f;
        float left = centre - cardWidth / 2f;
        if (rootWidth > cardWidth) left = Math.Clamp(left, 4f, rootWidth - cardWidth - 4f);
        return MathF.Max(0f, left);
    }

    /// <summary>
    /// Asks <see cref="PreviewFrame"/> again for the point the scrubber is hovered at and shows
    /// the answer without the pointer having to move: the card comes, takes a nearer still, or
    /// goes. Call it when a still the provider had no answer for arrives — Reel makes its stills
    /// in the background, Aperture downloads sprite sheets — or the card waits for the pointer's
    /// next move. Rebuilding the app does not do it: the card is this component's.
    ///
    /// <para>Nothing happens while the scrubber is not hovered or the bar is hidden, so calling
    /// it for every still that lands costs next to nothing. Call it on the UI thread.</para>
    /// </summary>
    public void RefreshPreview()
    {
        UIThread.VerifyAccess("VideoPlayer.RefreshPreview");
        if (_previewAt is null) return;
        ShowPreview();
    }

    /// <summary>The scrubber's report of the position under the pointer: once per frame drawn
    /// while it moves along the track (or drags), and null when it leaves.</summary>
    private void HoverAt(double? seconds)
    {
        _previewAt = seconds;
        ShowPreview();
    }

    /// <summary>
    /// The card for the hovered position, without building the player: a card already on
    /// screen is moved and given its new still and time in place. Only a card that has to come
    /// or go goes through a build, which reads the same position. A hidden bar shows no card,
    /// and its return is a build of its own.
    /// </summary>
    private void ShowPreview()
    {
        // Untracked: the provider and the player's state are read here outside any build, and
        // an effect that ends up calling this must not come to depend on them.
        var previous = ReactiveScope.SetSubscriber(null);
        try
        {
            bool controls = Shown(_controlsVisible.Peek(), Player.IsPlaying, _dismissed.Peek());
            var shown = PreviewFor(_previewAt, controls);
            if (shown.HasValue != _card.Current is not null)
            {
                _previewComesOrGoes.Value++;
                return;
            }
            if (shown is { } card) WriteCard(card.Frame, card.Seconds);
        }
        finally
        {
            ReactiveScope.SetSubscriber(previous);
        }
    }

    /// <summary>What a build would have made of the card, written on the one on screen: each
    /// setter marks only what it changes, and nothing changes while the pointer stays on one
    /// still but the card's place.</summary>
    private void WriteCard(VideoPreviewFrame frame, double seconds)
    {
        if (_card.Current is not { } card || _cardPicture.Current is not { } picture || _cardTime.Current is not { } time)
            return;

        float width = PreviewWidthIn(_root.Current?.Layout.AbsoluteContentBox);
        var pictureWidth = Dimension.Px(width);
        var cardWidth = Dimension.Px(width + 8f);
        if (picture.Box.Width != pictureWidth || card.Box.Width != cardWidth)
        {
            picture.Box.Width = pictureWidth;
            card.Box.Width = cardWidth;
            picture.MarkLayoutDirty();
            card.MarkLayoutDirty();
        }
        picture.Source = frame.Image;
        picture.SourceRect = frame.Source;
        float shape = PreviewShape(frame);
        if (picture.Box.AspectRatio != shape)
        {
            picture.Box.AspectRatio = shape;
            picture.MarkLayoutDirty();
        }

        var at = frame.Time ?? TimeSpan.FromSeconds(seconds);
        if (at != _cardTimeShown)
        {
            _cardTimeShown = at;
            time.Content = FormatTime(at, at);
        }

        var left = Dimension.Px(PreviewLeft(seconds, width + 8f, _scrubber.Current?.Layout.AbsoluteContentBox,
            _root.Current?.Layout.AbsoluteContentBox, Player.Duration));
        if (card.Position.Left != left)
        {
            card.Position.Left = left;
            card.MarkLayoutDirty();
        }
    }

    // The failure a screen reader was told, and whether the player was waiting at the last build.
    private string? _saidError;
    private bool _wasBuffering;
    private TweenHandle _sayBuffering;
    private const float SayBufferingSeconds = 1f;

    /// <summary>Has a screen reader say what <see cref="Notice"/> shows: a failure at once, and a wait
    /// for data once it has lasted a second, without its per cent.</summary>
    private void SayNotice()
    {
        var error = Player.Error;
        if (error is not null && error != _saidError)
            // Posted: the element this build made is patched into the tree after it.
            Application.InvokeOnMainThread(() => _root.Current?.Announce(MediaStrings.Current.CannotPlay(error), AnnouncementPoliteness.Assertive));
        _saidError = error;

        bool buffering = error is null && Player.Buffering is not null;
        if (buffering == _wasBuffering) return;
        _wasBuffering = buffering;
        _sayBuffering.Cancel();
        if (buffering) _sayBuffering = Animate.After(SayBufferingSeconds, () =>
        {
            if (_root.Current is { IsHosted: true } root) root.Announce(MediaStrings.Current.Buffering);   // still on screen
        });
    }

    /// <summary>Buffering or failure, over the picture.</summary>
    private static Element Notice(VideoPlayerTheme theme, MediaPlayer player)
    {
        string? text = player.Error is { } error ? MediaStrings.Current.CannotPlay(error)
            : player.Buffering is { } fraction ? MediaStrings.Current.BufferingAt(fraction)
            : player.State == PlaybackState.Opening ? MediaStrings.Current.Opening
            : null;

        var overlay = Box.New()
            .Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .AutomationId("video-notice");
        overlay.Position.Type = PositionType.Absolute;
        overlay.Position.Left = Dimension.Px(0);
        overlay.Position.Top = Dimension.Px(0);
        if (text is not null)
        {
            overlay.Children(Box.New().Padding(10f).CornerRadius(6f).Background(theme.Scrim).Children(
                Text.New(text).TextColor(theme.Foreground).FontSize(theme.FontSize + 1)));
        }
        return overlay;
    }

    private Element Bar(VideoPlayerTheme theme, MediaPlayer player, bool playing, float opacity)
    {
        var duration = player.Duration;
        // Untracked: a position report rewrites the two elements that show it (ShowPosition)
        // instead of rebuilding the player.
        var position = ReactiveScope.Untracked(() => player.Position);

        var words = MediaStrings.Current;
        int rows = _rows.Value;
        bool narrow = rows > 1;
        var bar = (narrow ? Flex.Column(gap: 0) : Flex.Row(gap: 4).AlignItems(AlignItems.Center))
            .Height(BarHeight(theme, rows)).Padding(6f)
            .Background(theme.Scrim)
            .Opacity(opacity)
            .AutomationId("video-controls")
            .FontSize(theme.FontSize).TextColor(theme.Foreground)
            // Clicks on the bar are the bar's; the picture behind it must not toggle play.
            .OnClick(e => { e.Handled = true; e.StopPropagation = true; });
        bar.Position.Type = PositionType.Absolute;
        bar.Position.Left = Dimension.Px(0);
        bar.Position.Bottom = Dimension.Px(0);
        bar.Width(Dimension.Percent(100));
        bar.Role = AccessibilityRole.Group;
        bar.WithRef(_bar);

        // Children(...) replaces, so the bar is assembled first and set once. Narrow, the time and
        // the scrubber are a row of their own over the buttons; in three rows, what the film is played
        // with (its speed, its tracks, the full screen) goes under what moves it.
        var items = new List<Element>();
        var timeline = narrow ? new List<Element>() : items;
        var choices = rows > 2 ? new List<Element>() : items;

        items.Add(IconButton(theme, playing ? words.Pause : words.Play, "video-play",
            playing ? PauseGlyph(theme.Foreground) : Phosphor.Draw("play", 16f, theme.Foreground),
            () => player.TogglePlay()).WithRef(_playButton));

        double jump = JumpStep.TotalSeconds;
        items.Add(IconButton(theme, words.BackBy(jump), "video-jump-back", ChevronsGlyph(theme.Foreground, back: true),
            () => player.SeekBy(-JumpStep)));
        items.Add(IconButton(theme, words.ForwardBy(jump), "video-jump-forward", ChevronsGlyph(theme.Foreground, back: false),
            () => player.SeekBy(JumpStep)));

        timeline.Add(Text.New(FormatTime(position, duration)).AutomationId("video-elapsed").WithRef(_elapsed));

        if (duration is { } total && total > TimeSpan.Zero)
        {
            var scrubber = Slider.New(position.TotalSeconds, 0, total.TotalSeconds)
                .FlexGrow(1)
                .AccessibleName(words.Seek).AutomationId("video-seek")
                .OnValueChanged(seconds => player.Seek(TimeSpan.FromSeconds(seconds)));
            scrubber.OnHoverValue = _hoverAt;
            scrubber.Step = 0.5;
            // Pointing at a scrubber is asking "what is there" — so the track fills to the
            // pointer, and the chapters cut it into the pieces being aimed at.
            scrubber.ShowHoverFill = true;
            if (_chapterSeconds.Length > 0) scrubber.Segments = _chapterSeconds;
            scrubber.WithRef(_scrubber);
            // Down to this in a narrow player: at a slider's own 160 the length ran off its edge.
            scrubber.MinWidth(Dimension.Px(48f));
            timeline.Add(scrubber);
            timeline.Add(Text.New(FormatTime(total, duration)).TextColor(theme.MutedForeground).AutomationId("video-duration"));
        }
        else
        {
            timeline.Add(Box.New().FlexGrow(1));
            if (player.HasMedia)
                timeline.Add(Text.New(words.Live).TextColor(theme.MutedForeground).AutomationId("video-live"));
        }
        if (narrow) items.Add(Box.New().FlexGrow(1));

        items.Add(IconButton(theme, player.Muted ? words.Unmute : words.Mute, "video-mute",
            SpeakerGlyph(theme.Foreground, player.Muted), () => player.Muted = !player.Muted));

        if (!narrow)
        {
            var volume = Slider.New(player.Muted ? 0 : player.Volume * 100, 0, 100)
                .Width(80f)
                .AccessibleName(words.Volume).AutomationId("video-volume")
                .OnValueChanged(v =>
                {
                    player.Volume = (float)(v / 100);
                    if (player.Muted && v > 0) player.Muted = false;
                });
            items.Add(volume);
        }

        if ((player.Capabilities & BackendCapabilities.Rate) != 0)
        {
            choices.Add(TextButton(theme, RateLabel(player.Rate), words.PlaybackSpeed, "video-rate",
                () => Rates.Select(r => new ContextMenuItem
                {
                    Label = RateLabel(r),
                    IsChecked = Math.Abs(r - player.Rate) < 0.001,
                    Action = () => player.Rate = r,
                }).ToArray()));
        }

        if (player.SubtitleTracks.Count > 0)
        {
            choices.Add(TextButton(theme, words.SubtitlesLetters, words.Subtitles, "video-subtitles", () =>
            {
                var menu = new List<ContextMenuItem> { TrackItem(words.SubtitlesOff, null, player.SelectedSubtitleTrack, player.SelectSubtitleTrack) };
                menu.AddRange(player.SubtitleTracks.Select(t =>
                    TrackItem(t.DisplayTitle, t.Id, player.SelectedSubtitleTrack, player.SelectSubtitleTrack)));
                if (CanTimeSubtitles(player))
                {
                    menu.Add(new ContextMenuItem { IsSeparator = true });
                    menu.Add(new ContextMenuItem
                    {
                        Label = words.SubtitleTimingItem,
                        ShortcutHint = TimingAmount(player.SubtitleDelay),
                        Action = () => OpenTiming(Timing.Subtitles, focus: true),
                    });
                }
                return menu;
            }).WithRef(_subtitlesButton));
        }

        // Shown for the sound's sync as well, with one track: the offset is the room's, not the file's.
        if (player.AudioTracks.Count > 1 || CanTimeSound(player))
        {
            choices.Add(TextButton(theme, words.Audio, words.Audio, "video-audio", () =>
            {
                var menu = new List<ContextMenuItem>();
                if (player.AudioTracks.Count > 1)
                    menu.AddRange(player.AudioTracks.Select(t =>
                        TrackItem(t.DisplayTitle, t.Id, player.SelectedAudioTrack, player.SelectAudioTrack)));
                if (CanTimeSound(player))
                {
                    if (menu.Count > 0) menu.Add(new ContextMenuItem { IsSeparator = true });
                    menu.Add(new ContextMenuItem
                    {
                        Label = words.SoundSyncItem,
                        ShortcutHint = TimingAmount(player.AudioDelay),
                        Action = () => OpenTiming(Timing.Sound, focus: true),
                    });
                }
                return menu;
            }).WithRef(_audioButton));
        }

        bool full = _fullscreen.Value;
        if (rows > 2) choices.Add(Box.New().FlexGrow(1));
        choices.Add(IconButton(theme, full ? words.ExitFullScreen : words.FullScreen, "video-fullscreen",
            Phosphor.Draw(full ? "arrows-in" : "arrows-out", 16f, theme.Foreground),
            () => FullscreenRequested?.Invoke()));

        HearFocus(timeline);
        if (!ReferenceEquals(items, timeline)) HearFocus(items);
        if (!ReferenceEquals(choices, items)) HearFocus(choices);

        if (!narrow)
        {
            bar.Children(items.ToArray());
            return bar;
        }
        float row = theme.BarHeight - 12f;
        bar.Children(
            Flex.Row(gap: 6).Height(row).AlignItems(AlignItems.Center).Children(timeline.ToArray()),
            Flex.Row(gap: 4).Height(row).AlignItems(AlignItems.Center).Children(items.ToArray()));
        if (rows > 2)
            bar.AddChild(Flex.Row(gap: 4).Height(row).AlignItems(AlignItems.Center).Children(choices.ToArray()));
        return bar;
    }

    /// <summary>Has the bar know when one of <paramref name="controls"/> gets or loses the focus.</summary>
    private void HearFocus(List<Element> controls)
    {
        foreach (var control in controls)
        {
            if (!control.IsFocusable) continue;
            control.On(_focusInBar);
            control.On(_blurInBar);
        }
    }

    /// <summary>The bar's height: one row's, and one more for each row after it, less the padding
    /// they share.</summary>
    private static float BarHeight(VideoPlayerTheme theme, int rows) =>
        theme.BarHeight + (rows - 1) * (theme.BarHeight - 12f);

    /// <summary>
    /// How much of the player's foot its controls take, in layout units: one row in a wide player, two
    /// in one narrower than 560 or on a D-pad, three under 350. What an app lays over the picture keeps
    /// clear of them by it. Read in a build, the build runs again when it changes.
    /// </summary>
    public float ControlsHeight => BarHeight(_theme.Value, _rows.Value);

    /// <summary>
    /// Whether the strip that moves the subtitles or the sound in time is open over the bar. It takes up
    /// to 86 layout units more than <see cref="ControlsHeight"/> in a low player, and up to 172 in one
    /// with 230 or more over its bar. An app that lays a title over the head of the picture can put it
    /// away meanwhile where the window has no room for both. Read in a build, the build runs again when
    /// it changes.
    /// </summary>
    public bool IsTimingOpen => _timing.Value != Timing.None;

    private static ContextMenuItem TrackItem(string title, int? id, int? selected, Action<int?> select) => new()
    {
        Label = title,
        IsChecked = id == selected,
        Action = () => select(id),
    };

    // Invariant: a menu reading "0,5×" in one locale and "0.5×" in another is noise, not localisation.
    private static string RateLabel(double rate) => rate.ToString("0.##") + "×";

    // ──── Keys ────

    /// <summary>Whether the window's arrows move the focus, as a TV remote's D-pad
    /// (<c>Window.ArrowKeysMoveFocus</c>).</summary>
    private bool DPad => _root.Current?.FocusManager is { ArrowKeysMoveFocus: true };

    /// <summary>Whether a control of the bar has the focus.</summary>
    private bool FocusInBar()
    {
        if (_bar.Current is not { } bar || bar.FocusManager?.FocusedElement is not { } focused) return false;
        for (Element? e = focused; e is not null; e = e.Parent)
            if (ReferenceEquals(e, bar)) return true;
        return false;
    }

    /// <summary>
    /// On a D-pad (docs/design/TV-VIDEO.md §2b, the user's choice): from the picture, Up or Down shows
    /// the bar and puts the focus on its play button, where they changed the volume and no button
    /// could be reached; in the bar, the arrows walk its controls (the window's rule; a slider keeps
    /// Left and Right). Back with the controls on screen puts them away and gives the picture the
    /// focus (<see cref="Dismiss"/>); only with them away does it go on to leave the film.
    /// True when the key was taken.
    /// </summary>
    private bool OnDPadKey(KeyDownEvent e)
    {
        if ((e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return false;
        // Back closes what is open before it leaves: the controls first, from the bar or the picture,
        // playing or paused; with them away it goes on, and the app leaves the film (the user's choice).
        if (e.Key == KeyCode.Back)
        {
            // The timing strip first (docs/design/SYNC-OFFSETS.md §3), then the controls.
            if (_timing.Peek() != Timing.None)
            {
                CloseTiming();
                return true;
            }
            if (!ControlsVisible) return false;
            Dismiss();
            return true;
        }
        if (ReferenceEquals(e.Target, _root.Current))
        {
            if (e.Key is not (KeyCode.Up or KeyCode.Down) || _playButton.Current is not { } play) return false;
            Show();
            play.Focus();
            ScheduleHide();
            return true;
        }
        if (!FocusInBar() && !FocusIn(_timingStrip.Current)) return false;
        if (e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right)
        {
            Reveal();   // the bar stays while it is walked; the window moves the focus
            return false;
        }
        return false;
    }

    private void OnKey(KeyDownEvent e)
    {
        if (e.Handled) return;
        if (DPad)
        {
            if (OnDPadKey(e))
            {
                e.Handled = true;
                e.StopPropagation = true;
                return;
            }
            // The bar's arrows are the window's to move the focus with, not the player's to seek with.
            if (FocusInBar() && e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right) return;
        }
        // A focused slider owns its own arrows; the player only gets what it lets through.
        if (e.Target is SliderElement && e.Key is KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down
                or KeyCode.Home or KeyCode.End)
            return;

        bool bare = (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0;
        if (_timing.Peek() != Timing.None)
        {
            // Escape closes the timing strip before anything else hears it (an app's Escape leaves
            // the film), as Back does on a D-pad.
            if (e.Key == KeyCode.Escape && bare)
            {
                CloseTiming();
                e.Handled = true;
                e.StopPropagation = true;
                return;
            }
            // Its Reset button's arrows seek nothing: the strip is being worked.
            if (FocusIn(_timingStrip.Current) && e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right)
                return;
        }

        // A bar that hides stays for the keys (FadeOut), so they need a way out of it: Escape gives the focus
        // back to the picture, before an app's Escape leaves the film, as Back does on a D-pad.
        if (e.Key == KeyCode.Escape && bare && AutoHideControls && !_pointerLast && FocusInBar())
        {
            _root.Current?.Focus();
            Reveal();
            e.Handled = true;
            e.StopPropagation = true;
            return;
        }

        var player = Player;
        // Enter on the picture itself is its click: play or pause, the controls shown. A TV remote's
        // OK is Enter, and with the picture focused, as it is when the player opens, it did nothing
        // (a Shield TV). A button of the bar that has the focus keeps Enter for itself.
        if (e.Key is KeyCode.Enter or KeyCode.NumpadEnter && ReferenceEquals(e.Target, _root.Current)
            && (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0)
        {
            player.TogglePlay();
            e.Handled = true;
            e.StopPropagation = true;
            Reveal();
            return;
        }
        switch (Shortcuts.Find(e)?.Id)
        {
            case "play": player.TogglePlay(); break;
            case "playOnly": player.Play(); break;
            case "pauseOnly": player.Pause(); break;
            case "back": player.SeekBy(-SeekStep); break;
            case "forward": player.SeekBy(SeekStep); break;
            case "jumpBack": player.SeekBy(-JumpStep); break;
            case "jumpForward": player.SeekBy(JumpStep); break;
            case "louder": player.Volume += 0.05f; break;
            case "quieter": player.Volume -= 0.05f; break;
            case "mute": player.Muted = !player.Muted; break;
            case "fullscreen": FullscreenRequested?.Invoke(); break;
            case "start": player.Seek(TimeSpan.Zero); break;
            case "end" when player.Duration is { } end: player.Seek(end); break;
            case "tenth" when e.Digit is { } digit && player.Duration is { } total:
                player.Seek(total * (digit / 10.0));
                break;
            case "subtitlesEarlier" when CanTimeSubtitles(player): NudgeSubtitles(-1); break;
            case "subtitlesLater" when CanTimeSubtitles(player): NudgeSubtitles(+1); break;
            default: return;
        }
        e.Handled = true;
        e.StopPropagation = true;
        Reveal();
    }

    // ──── Pieces ────

    private static BoxElement IconButton(VideoPlayerTheme theme, string name, string automationId, Element glyph, Action action)
    {
        var button = Box.New()
            .Width(36f).Height(36f).CornerRadius(6f)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Cursor(CursorType.Pointer)
            .AccessibleName(name).AutomationId(automationId).Tooltip(name)
            .Children(glyph);
        Wire(button, theme, action);
        return button;
    }

    private static BoxElement TextButton(VideoPlayerTheme theme, string label, string name, string automationId,
        Func<IReadOnlyList<ContextMenuItem>> menu)
    {
        var button = Box.New()
            .Height(36f).Padding(8f).CornerRadius(6f)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Cursor(CursorType.Pointer)
            .AccessibleName(name).AutomationId(automationId).Tooltip(name)
            .ContextMenu(menu)
            // The icons' colour: in the muted one the speed and subtitle buttons read as disabled
            // beside the white icons, the more so on a TV in HDR10, where white is 203 nits (the user).
            .Children(Text.New(label).TextColor(theme.Foreground));
        // A left click opens the same menu a right click does. The window is the
        // overlay host; a host that is not one (a test double) just has no menu.
        Wire(button, theme, null);
        button.OnClick(e =>
        {
            if (e.CurrentTarget.OverlayHost is Window window)
                window.OpenContextMenu(e.CurrentTarget, e.Position);
        });
        // And Enter or Space opens it as the Menu key does: under the button, its first item
        // highlighted, for the arrows and Enter to pick from. A TV remote's OK on the speed or the
        // subtitles did nothing (a Shield), and neither did Enter after Tab.
        button.OnKeyDown(e =>
        {
            if (e.Key is not (KeyCode.Enter or KeyCode.NumpadEnter or KeyCode.Space)
                || (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
                return;
            if (e.CurrentTarget.OverlayHost is Window window) window.OpenContextMenu(e.CurrentTarget);
            e.Handled = true;
            e.StopPropagation = true;
        });
        return button;
    }

    private static void Wire(BoxElement button, VideoPlayerTheme theme, Action? action)
    {
        button.Role = AccessibilityRole.Button;
        button.IsFocusable = true;
        // The ring while the keyboard has it: Tab, and a TV remote's D-pad walking the bar.
        button.ShowsFocusVisual = true;
        button.OnPointerEnter(e => { ((BoxElement)e.CurrentTarget).Background(theme.ButtonHover); e.CurrentTarget.MarkPaintDirty(); });
        button.OnPointerLeave(e => { ((BoxElement)e.CurrentTarget).Background(new Color(0, 0, 0, 0)); e.CurrentTarget.MarkPaintDirty(); });
        if (action is null) return;
        button.OnClick(e =>
        {
            action();
            e.Handled = true;
            e.StopPropagation = true;
        });
        button.OnKeyDown(e =>
        {
            if (e.Key is not (KeyCode.Enter or KeyCode.Space)) return;
            action();
            e.Handled = true;
            e.StopPropagation = true;
        });
    }

    // Canvas coordinates are relative to the canvas: the context adds its own origin.

    /// <summary>
    /// A glyph drawn inside its own box: rectangles in it and 2-wide lines whose ends lie on its
    /// edges, so nothing reaches more than a pixel past it, and 2 covers that with the
    /// antialiasing. A plain canvas says it cannot tell, which drew the whole bar's fade through a
    /// window-sized layer (plan 17, round 17: 2.19 Mpx a fade frame at 1920x1140, and a texture
    /// that size kept for the window's life).
    /// </summary>
    private sealed class GlyphCanvas : CanvasElement
    {
        public override Rect? PaintBounds(IRenderContext ctx) => Layout.AbsoluteBorderBox.Inflate(new Thickness(2f));

        // As a plain canvas: the callback only paints, and the patch copies only paint.
        internal override bool RenderOnlyPaints => true;
        private protected override bool PatchMarksOwnLayout => true;
    }

    private static Element Glyph(Action<ICanvasDrawingContext> draw) => new GlyphCanvas { Draw = draw };

    private static Element PauseGlyph(Color color) => Glyph(ctx =>
    {
        float w = ctx.Bounds.Width, h = ctx.Bounds.Height;
        float bar = w * 0.3f;
        var radius = new CornerRadius(1.5f);
        ctx.DrawRoundedRect(new Rect(w * 0.12f, 0, bar, h), radius, color);
        ctx.DrawRoundedRect(new Rect(w * 0.58f, 0, bar, h), radius, color);
    }).Width(16f).Height(16f);

    /// <summary>Two chevrons, pointing back or forward.</summary>
    private static Element ChevronsGlyph(Color color, bool back) => Glyph(ctx =>
    {
        float w = ctx.Bounds.Width, h = ctx.Bounds.Height;
        float span = w * 0.42f;
        for (int i = 0; i < 2; i++)
        {
            float x0 = i * (w - span);
            float tip = back ? x0 : x0 + span;
            float tail = back ? x0 + span : x0;
            ctx.DrawLine(new Point(tail, 0), new Point(tip, h / 2), color, 2f);
            ctx.DrawLine(new Point(tip, h / 2), new Point(tail, h), color, 2f);
        }
    }).Width(18f).Height(14f);

    private static Element SpeakerGlyph(Color color, bool muted) => Glyph(ctx =>
    {
        float x = 0, y = 0, w = ctx.Bounds.Width, h = ctx.Bounds.Height;
        // Body and cone.
        ctx.DrawRect(new Rect(x, y + h * 0.33f, w * 0.22f, h * 0.34f), color);
        ctx.DrawLine(new Point(x + w * 0.22f, y + h * 0.33f), new Point(x + w * 0.5f, y + h * 0.1f), color, 2f);
        ctx.DrawLine(new Point(x + w * 0.22f, y + h * 0.67f), new Point(x + w * 0.5f, y + h * 0.9f), color, 2f);
        ctx.DrawLine(new Point(x + w * 0.5f, y + h * 0.1f), new Point(x + w * 0.5f, y + h * 0.9f), color, 2f);
        if (muted)
        {
            ctx.DrawLine(new Point(x + w * 0.62f, y + h * 0.35f), new Point(x + w * 0.95f, y + h * 0.65f), color, 2f);
            ctx.DrawLine(new Point(x + w * 0.62f, y + h * 0.65f), new Point(x + w * 0.95f, y + h * 0.35f), color, 2f);
        }
        else
        {
            ctx.DrawLine(new Point(x + w * 0.66f, y + h * 0.36f), new Point(x + w * 0.66f, y + h * 0.64f), color, 2f);
            ctx.DrawLine(new Point(x + w * 0.84f, y + h * 0.22f), new Point(x + w * 0.84f, y + h * 0.78f), color, 2f);
        }
    }).Width(18f).Height(16f);

    /// <summary>
    /// <c>m:ss</c>, or <c>h:mm:ss</c> when the media is an hour or longer — the whole
    /// bar switches at once, so the elapsed and total columns line up.
    /// </summary>
    public static string FormatTime(TimeSpan time, TimeSpan? total)
    {
        bool hours = (total ?? time) >= TimeSpan.FromHours(1);
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return hours
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }
}

/// <summary>
/// The player's root box. Its only job is to hear the theme pass and hand the
/// <see cref="VideoPlayerTheme"/> to the component, which rebuilds with it.
/// </summary>
internal sealed class VideoPlayerRootElement : BoxElement
{
    private readonly VideoPlayer _owner;

    public VideoPlayerRootElement(VideoPlayer owner) => _owner = owner;

    // A box that copies nothing more than a box does, so a patch that moves nothing leaves its
    // layout standing, as a box's.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(VideoPlayerRootElement);

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        _owner.OnTheme(theme.Get<VideoPlayerTheme>());
    }
}
