using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Headless;
using HultUI.Media.Testing;
using HultUI.Testing;
using Xunit;

namespace HultUI.Media.Tests;

/// <summary>
/// The transport bar under the headless host: its buttons drive the player, its keys
/// do what the docs say, the time reads right, and the bar hides while playing and
/// comes back when the pointer moves.
/// </summary>
[UseCulture("")]
public class VideoPlayerTests
{
    private static readonly MediaSource Clip = MediaSource.FromFile("clip.mp4");

    private sealed class Fixture : IDisposable
    {
        public HeadlessSession Session { get; }
        public FakeMediaBackend Backend { get; } = new();
        public MediaPlayer Player { get; }
        public VideoPlayer VideoPlayer { get; }
        /// <summary>The app round the player.</summary>
        public BoxElement Host { get; }

        public Fixture(bool open = true, float width = 640f, bool dpad = false)
        {
            Session = HeadlessSession.Create((int)width, 400);
            Session.Window.Window.ArrowKeysMoveFocus = dpad;   // a TV remote's D-pad
            Player = new MediaPlayer(Backend);
            VideoPlayer = new VideoPlayer(Player);
            Host = Box.New().Children(VideoPlayer.Mount().Width(width).Height(400f));
            Session.Application.SetRoot(Host);
            if (open) Player.Open(Clip);
            Session.PumpFrames(2);
        }

        public HeadlessElement Button(string name) =>
            Session.Window.FindByRole(AccessibilityRole.Button, name)
            ?? throw new InvalidOperationException($"no button '{name}':\n{Session.Window.DumpAccessibilityTree()}");

        public void FocusPlayer()
        {
            var root = Session.Window.FindByAutomationId("video-player")
                ?? throw new InvalidOperationException("no player root");
            root.Focus();
        }

        /// <summary>Runs frames worth <paramref name="seconds"/> of animation time.</summary>
        public void Elapse(double seconds) =>
            Session.PumpFrames((int)Math.Ceiling(seconds / Session.DefaultFrameDelta.TotalSeconds));

        public void Dispose()
        {
            Player.Dispose();
            Session.Dispose();
        }
    }

    // ── What a screen reader hears of the notices over the picture (plan 25, step 0.5) ──

    [Fact]
    public void ALongWaitForData_IsSaidOnce_WithoutItsPerCent()
    {
        using var f = new Fixture();
        var bridge = f.Session.Window.InstallAccessibilityBridge();
        f.Session.PumpFrame();

        f.Backend.ReportBuffering(0.1f);
        f.Elapse(0.5);
        f.Backend.ReportBuffering(null);       // over within the second
        f.Elapse(2);
        Assert.Empty(bridge.Announcements);

        for (int i = 0; i < 10; i++)
        {
            f.Backend.ReportBuffering(i / 10f);
            f.Elapse(0.3);
        }
        Assert.Equal(["Buffering"], bridge.Announcements.Select(a => a.Text));
    }

    [Fact]
    public void AFailure_IsSaidAtOnce_AndOnce()
    {
        using var f = new Fixture();
        var bridge = f.Session.Window.InstallAccessibilityBridge();
        f.Session.PumpFrame();

        f.Backend.Raise(new BackendEvent.Failed("no such file"));
        f.Elapse(1);

        var said = Assert.Single(bridge.Announcements);
        Assert.Equal(("Cannot play: no such file", AnnouncementPoliteness.Assertive), (said.Text, said.Politeness));
    }

    /// <summary>A phone held upright (plan 20 phase 5): the bar is two rows, the scrubber across the
    /// whole width over the buttons, and has no volume slider; at a desktop's width, one row.</summary>
    [Theory]
    [InlineData(412f, true)]
    [InlineData(640f, false)]
    public void ANarrowPlayer_HasItsScrubberOverItsButtons_AndNoVolumeSlider(float width, bool narrow)
    {
        using var f = new Fixture(width: width);
        f.Session.PumpFrames(3);

        var seek = f.Session.Window.FindByAutomationId("video-seek")!.Node.BoundingRect;
        var play = f.Session.Window.FindByAutomationId("video-play")!.Node.BoundingRect;
        if (narrow)
        {
            Assert.True(seek.Bottom <= play.Y + 1, $"the scrubber ({seek}) is not over the buttons ({play})");
            Assert.True(seek.Width > width * 0.5f, $"the scrubber is {seek.Width} wide");
            Assert.Null(f.Session.Window.FindByAutomationId("video-volume"));
        }
        else
        {
            Assert.True(Math.Abs(seek.Y + seek.Height / 2 - (play.Y + play.Height / 2)) < 4, "one row");
            Assert.NotNull(f.Session.Window.FindByAutomationId("video-volume"));
        }
        // Every button on screen, none over another.
        Assert.True(f.Session.Window.FindByAutomationId("video-fullscreen")!.Node.BoundingRect.Right <= width);
    }

    /// <summary>A phone at a large font size: 411 units wide, it has 274 at a font size of 1.5 and 206 at
    /// 2.0. The bar is three rows there, the time and the scrubber over two of buttons, and everything in
    /// it is on the screen with nothing over it: in two rows the last buttons and the film's length ran
    /// off the right-hand edge.</summary>
    [Theory]
    [InlineData(274f)]
    [InlineData(206f)]
    public void AVeryNarrowPlayer_HasItsButtonsInTwoRows_AllOnTheScreen(float width)
    {
        using var f = new Fixture(open: false, width: width);
        f.Backend.Duration = TimeSpan.FromMinutes(167);
        f.Backend.AudioTracks.Add(new MediaTrack(1, "English", "en"));
        f.Backend.SubtitleTracks.Add(new MediaTrack(2, "English", "en"));
        f.Player.Open(Clip);
        f.Player.Rate = 1.25;   // the widest label
        f.Session.PumpFrames(3);

        string[][] rows =
        [
            ["video-elapsed", "video-seek", "video-duration"],
            ["video-play", "video-jump-back", "video-jump-forward", "video-mute"],
            ["video-rate", "video-subtitles", "video-audio", "video-fullscreen"],
        ];
        float top = 0f;
        foreach (var row in rows)
        {
            float right = 0f, bottom = 0f;
            foreach (var id in row)
            {
                var box = f.Session.Window.FindByAutomationId(id)!.Element.WindowBorderBox;
                Assert.True(box.X >= right && box.Right <= width, $"{id} at {box.X}..{box.Right}, after {right}, of {width}");
                Assert.True(box.Y >= top, $"{id} at {box.Y}, in the row over it");
                (right, bottom) = (box.Right, MathF.Max(bottom, box.Bottom));
            }
            top = bottom;
        }
        var bar = f.Session.Window.FindByAutomationId("video-controls")!.Element.WindowBorderBox;
        Assert.Equal(400f - f.VideoPlayer.ControlsHeight, bar.Y);
        Assert.True(top <= 400f, $"the last row ends at {top}");
    }

    /// <summary>What an app lays over the picture keeps clear of the controls by their height, and builds
    /// again when the player's width gives them another row.</summary>
    [Theory]
    [InlineData(640f, 52f)]
    [InlineData(412f, 92f)]
    [InlineData(274f, 132f)]
    public void ControlsHeight_IsTheBars(float width, float height)
    {
        using var f = new Fixture(width: width);
        f.Session.PumpFrames(3);
        Assert.Equal(height, f.VideoPlayer.ControlsHeight);
        Assert.Equal(height, f.Session.Window.FindByAutomationId("video-controls")!.Element.WindowBorderBox.Height);
    }

    [Fact]
    public void ThePlayButton_TogglesPlayback_AndRenames()
    {
        using var f = new Fixture();

        f.Button("Play").Click();
        f.Session.PumpFrame();
        Assert.True(f.Player.IsPlaying);

        f.Button("Pause").Click();
        f.Session.PumpFrame();
        Assert.Equal(PlaybackState.Paused, f.Player.State);
    }

    [Fact]
    public void ClickingThePicture_TogglesPlayback_AndTakesFocus()
    {
        using var f = new Fixture();

        f.Session.Window.Click(320, 150);
        f.Session.PumpFrame();

        Assert.True(f.Player.IsPlaying);
        var root = f.Session.Window.FindByAutomationId("video-player")!;
        Assert.True(root.IsFocused);
    }

    /// <summary>Enter on the focused picture does what a click on it does: a TV remote's OK is Enter,
    /// and on a Shield it did nothing in the player.</summary>
    [Fact]
    public void EnterOnThePicture_TogglesPlayback()
    {
        using var f = new Fixture();
        f.FocusPlayer();

        f.Session.Window.PressKey(KeyCode.Enter);
        Assert.True(f.Player.IsPlaying);
        f.Session.Window.PressKey(KeyCode.Enter);
        Assert.False(f.Player.IsPlaying);
    }

    /// <summary>A TV remote's play/pause, fast-forward and rewind, and a keyboard's play and pause.</summary>
    [Fact]
    public void TheMediaKeys_PlayPauseAndJump()
    {
        using var f = new Fixture();
        f.FocusPlayer();
        var w = f.Session.Window;

        w.PressKey(KeyCode.MediaPlayPause);
        Assert.True(f.Player.IsPlaying);
        w.PressKey(KeyCode.MediaPlayPause);
        Assert.False(f.Player.IsPlaying);
        w.PressKey(KeyCode.MediaPlay);
        Assert.True(f.Player.IsPlaying);
        w.PressKey(KeyCode.MediaPlay);
        Assert.True(f.Player.IsPlaying);           // play, not a toggle
        w.PressKey(KeyCode.MediaPause);
        Assert.False(f.Player.IsPlaying);

        w.PressKey(KeyCode.MediaFastForward);
        Assert.Equal(TimeSpan.FromSeconds(10), f.Player.Position);
        w.PressKey(KeyCode.MediaRewind);
        Assert.Equal(TimeSpan.Zero, f.Player.Position);
    }

    /// <summary>On a D-pad the bar's buttons could not be reached (the player took all four arrows):
    /// Up or Down from the picture goes into the bar, the arrows walk it, Back comes back to the picture
    /// without leaving, and the bar fading takes the focus back too.</summary>
    [Fact]
    public void OnADPad_UpOrDownGoesIntoTheBar_AndBackComesOut()
    {
        using var f = new Fixture(dpad: true);
        f.FocusPlayer();
        f.Player.Play();
        f.Session.PumpFrame();
        var w = f.Session.Window;
        string? Focused() => w.Window.FocusedElement?.AutomationId;

        w.PressKey(KeyCode.Down);
        Assert.Equal("video-play", Focused());
        Assert.Equal(1f, f.Player.Volume, 0.001f);   // not quieter

        w.PressKey(KeyCode.Right);
        Assert.Equal("video-jump-back", Focused());
        Assert.Equal(TimeSpan.Zero, f.Player.Position);   // a move, not a seek

        w.PressKey(KeyCode.Back);
        Assert.Equal("video-player", Focused());
        Assert.True(f.Player.IsPlaying);

        // On the picture the arrows seek, as before.
        w.PressKey(KeyCode.Right);
        Assert.Equal(TimeSpan.FromSeconds(5), f.Player.Position);

        // The bar fades with the focus in it: the picture has it again.
        w.PressKey(KeyCode.Up);
        Assert.Equal("video-play", Focused());
        f.Elapse(f.VideoPlayer.AutoHideDelay.TotalSeconds + f.VideoPlayer.FadeDuration.TotalSeconds + 0.5);
        Assert.Equal("video-player", Focused());
    }

    /// <summary>On a D-pad the bar is two rows at any width: in one row the scrubber sat between the
    /// buttons and took Left and Right, so a Shield's remote walked into it and no further. The buttons
    /// are a row of their own, and Up goes to the scrubber over them.</summary>
    [Fact]
    public void OnADPad_RightWalksEveryButton_AndUpReachesTheScrubber()
    {
        using var f = new Fixture(dpad: true, width: 960);
        f.FocusPlayer();
        f.Session.PumpFrame();
        var w = f.Session.Window;
        var walked = new List<string?>();
        w.PressKey(KeyCode.Down);
        f.Session.PumpFrame();
        walked.Add(w.Window.FocusedElement?.AutomationId);
        for (int i = 0; i < 6; i++)
        {
            w.PressKey(KeyCode.Right);
            f.Session.PumpFrame();
            if (w.Window.FocusedElement?.AutomationId is var id && id != walked[^1]) walked.Add(id);
        }
        Assert.Equal(["video-play", "video-jump-back", "video-jump-forward", "video-mute", "video-rate", "video-fullscreen"], walked);

        w.PressKey(KeyCode.Up);
        Assert.Equal("video-seek", w.Window.FocusedElement?.AutomationId);
        var at = f.Player.Position;
        w.PressKey(KeyCode.Right);   // the scrubber's: a seek
        Assert.Equal("video-seek", w.Window.FocusedElement?.AutomationId);
        Assert.NotEqual(at, f.Player.Position);
        w.PressKey(KeyCode.Down);
        Assert.StartsWith("video-", w.Window.FocusedElement?.AutomationId ?? "(nothing)");
        Assert.NotEqual("video-seek", w.Window.FocusedElement?.AutomationId);
    }

    /// <summary>
    /// The speed and subtitle buttons open their menus from the keyboard, as the Menu key does: a TV
    /// remote's OK on them did nothing (a Shield), and neither did Enter after Tab on the
    /// desktop; only a click opened them. The menu takes the D-pad, OK picks, and the bar stays under
    /// an open menu rather than fading and taking the focus to the picture.
    /// </summary>
    [Fact]
    public void OnADPad_OkOnTheSpeedAndSubtitleButtons_OpensTheirMenus()
    {
        using var f = new Fixture(open: false, dpad: true, width: 960);
        f.Backend.SubtitleTracks.Add(new MediaTrack(7, "English", "en"));
        f.Backend.SubtitleTracks.Add(new MediaTrack(8, "Svenska", "sv"));
        f.Player.Open(Clip);
        f.Session.PumpFrames(2);
        f.FocusPlayer();
        f.Player.Play();
        f.Session.PumpFrame();
        var w = f.Session.Window;
        string? Focused() => w.Window.FocusedElement?.AutomationId;
        void WalkTo(string id)
        {
            for (int i = 0; i < 8 && Focused() != id; i++)
            {
                w.PressKey(KeyCode.Right);
                f.Session.PumpFrame();
            }
            Assert.Equal(id, Focused());
        }

        w.PressKey(KeyCode.Down);
        f.Session.PumpFrame();
        WalkTo("video-rate");
        w.PressKey(KeyCode.Enter);
        f.Session.PumpFrame();
        Assert.Contains("1.5×", MenuItems(w));

        // The menu stays, and so does the bar under it, past the time the bar would fade.
        f.Elapse(f.VideoPlayer.AutoHideDelay.TotalSeconds + f.VideoPlayer.FadeDuration.TotalSeconds + 0.5);
        Assert.Contains("1.5×", MenuItems(w));
        Assert.Equal("video-rate", Focused());

        // Down from the first item, which is highlighted, to the one after it; OK picks it.
        string second = MenuItems(w)[1];
        w.PressKey(KeyCode.Down);
        w.PressKey(KeyCode.Enter);
        f.Session.PumpFrame();
        Assert.Empty(MenuItems(w));
        Assert.Equal(second, RateLabelOf(f.Player.Rate));

        WalkTo("video-subtitles");
        w.PressKey(KeyCode.Enter);
        f.Session.PumpFrame();
        Assert.Equal(["Off", "English", "Svenska", "Timing…"], MenuItems(w));
        w.PressKey(KeyCode.Down);   // Off, English
        w.PressKey(KeyCode.Enter);
        f.Session.PumpFrame();
        Assert.Equal(7, f.Backend.SelectedSubtitle);
    }

    /// <summary>
    /// On a D-pad Back closes the controls before it leaves (the user's choice): with them on screen,
    /// from the bar or from the picture, playing or paused, it puts them away, gives the picture the
    /// focus and goes no further; with them away it goes on to the app, which leaves the film. Paused,
    /// they stay away until anything shows them again.
    /// </summary>
    [Fact]
    public void OnADPad_BackPutsTheControlsAway_ThenGoesOn()
    {
        using var session = HeadlessSession.Create(960, 540);
        session.Window.Window.ArrowKeysMoveFocus = true;
        var backend = new FakeMediaBackend();
        using var player = new MediaPlayer(backend);
        var video = new VideoPlayer(player);
        var reached = new List<KeyCode>();
        var host = Box.New().Children(video.Mount().Width(960f).Height(540f));
        host.OnKeyDown(e => reached.Add(e.Key));
        session.Application.SetRoot(host);
        player.Open(Clip);
        session.PumpFrames(2);
        var w = session.Window;
        string? Focused() => w.Window.FocusedElement?.AutomationId;
        w.FindByAutomationId("video-player")!.Focus();
        player.Play();
        session.PumpFrame();

        // Playing, the focus in the bar.
        w.PressKey(KeyCode.Down);
        session.PumpFrame();
        Assert.Equal("video-play", Focused());
        Assert.True(video.ControlsVisible);
        w.PressKey(KeyCode.Back);
        session.PumpFrame();
        Assert.False(video.ControlsVisible);
        Assert.Equal("video-player", Focused());
        Assert.True(player.IsPlaying);
        Assert.Empty(reached);

        // With them away, Back goes on: the app's to leave the film with.
        w.PressKey(KeyCode.Back);
        Assert.Contains(KeyCode.Back, reached);

        // Paused, which shows them: Back puts them away there too, and they stay away.
        reached.Clear();
        player.Pause();
        session.PumpFrame();
        Assert.True(video.ControlsVisible);
        w.PressKey(KeyCode.Back);
        session.PumpFrames(2);
        Assert.False(video.ControlsVisible);
        Assert.Empty(reached);
        w.PressKey(KeyCode.Back);
        Assert.Contains(KeyCode.Back, reached);

        // Anything that shows them shows them again: Up from the picture.
        w.PressKey(KeyCode.Up);
        session.PumpFrame();
        Assert.True(video.ControlsVisible);
        Assert.Equal("video-play", Focused());
    }

    // ── The keyboard and a bar that hides (plan 25, N11: WCAG 2.4.7) ──

    /// <summary>Longer than the bar takes to go: the delay and the fade.</summary>
    private static void ElapseAHide(Fixture f) =>
        f.Elapse(f.VideoPlayer.AutoHideDelay.TotalSeconds + f.VideoPlayer.FadeDuration.TotalSeconds + 0.5);

    private static float BarOpacity(Fixture f) => f.Session.Window.FindByAutomationId("video-controls")!.Element.Opacity;

    /// <summary>Playing, the bar hidden, the picture with the focus.</summary>
    private static Fixture WithTheBarHidden(float width = 640f)
    {
        var f = new Fixture(width: width);
        f.FocusPlayer();
        f.Player.Play();
        ElapseAHide(f);
        Assert.False(f.VideoPlayer.ControlsVisible);
        return f;
    }

    /// <summary>Tab landed on a button of a bar nobody could see. It shows the bar, and the bar stays while
    /// any of its controls has the keyboard, the sliders too, in each of its layouts.</summary>
    [Theory]
    [InlineData(640f)]
    [InlineData(412f)]
    [InlineData(274f)]
    public void TabIntoTheHiddenBar_ShowsIt_AndItStaysAtEveryControl(float width)
    {
        using var f = WithTheBarHidden(width);
        var w = f.Session.Window;
        var walked = new List<string?>();
        for (int i = 0; i < 12; i++)
        {
            w.PressKey(KeyCode.Tab);
            f.Session.PumpFrame();
            string? at = w.Window.FocusedElement?.AutomationId;
            if (at == "video-player") break;
            walked.Add(at);
            Assert.True(f.VideoPlayer.ControlsVisible, $"hidden as the focus came to {at}");
            ElapseAHide(f);
            Assert.True(f.VideoPlayer.ControlsVisible, $"hidden with the focus on {at}");
            Assert.Equal(1f, BarOpacity(f));
            Assert.Equal(at, w.Window.FocusedElement?.AutomationId);
        }
        Assert.Contains("video-play", walked);
        Assert.Contains("video-seek", walked);
        Assert.Contains("video-fullscreen", walked);

        // Back on the picture: it goes, as it does without the keyboard.
        Assert.Equal("video-player", w.Window.FocusedElement?.AutomationId);
        ElapseAHide(f);
        Assert.False(f.VideoPlayer.ControlsVisible);
    }

    /// <summary>Tab in the middle of the fade: whole again, and it stays.</summary>
    [Fact]
    public void TabWhileTheBarFades_BringsItBack()
    {
        using var f = new Fixture();
        f.VideoPlayer.AutoHideDelay = TimeSpan.FromSeconds(1);
        f.VideoPlayer.FadeDuration = TimeSpan.FromSeconds(1);
        f.FocusPlayer();
        f.Player.Play();
        f.Elapse(1.5);
        Assert.InRange(BarOpacity(f), 0.1f, 0.9f);

        f.Session.Window.PressKey(KeyCode.Tab);
        f.Elapse(3);
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.Equal(1f, BarOpacity(f));
    }

    /// <summary>A reader puts the focus on a button itself, with no key the window hears: it stays there, on
    /// a bar that stays, also when the last thing the window heard was the mouse.</summary>
    [Fact]
    public void AReadersFocusInTheBar_KeepsItToo()
    {
        using var f = WithTheBarHidden();
        f.Session.Window.MoveMouse(300, 150);
        f.Session.Window.FindByAutomationId("video-player")!.Click();   // pauses
        f.Player.Play();
        ElapseAHide(f);
        Assert.False(f.VideoPlayer.ControlsVisible);

        f.Button("Mute").Focus();
        f.Session.PumpFrame();
        Assert.True(f.VideoPlayer.ControlsVisible);
        ElapseAHide(f);
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.Equal("video-mute", f.Session.Window.Window.FocusedElement?.AutomationId);
    }

    /// <summary>A click on a button gives it the focus too, and the bar goes as it always did. The focus goes
    /// to the picture with it, so it is never on something hidden, and the next Space plays or pauses.</summary>
    [Fact]
    public void AClickInTheBar_DoesNotHoldIt_AndThePictureGetsTheKeys()
    {
        using var f = WithTheBarHidden();
        f.Session.Window.MoveMouse(300, 150);
        f.Session.PumpFrame();
        f.Button("Mute").Click();
        Assert.True(f.Player.Muted);
        Assert.Equal("video-mute", f.Session.Window.Window.FocusedElement?.AutomationId);

        ElapseAHide(f);
        Assert.False(f.VideoPlayer.ControlsVisible);
        Assert.Equal("video-player", f.Session.Window.Window.FocusedElement?.AutomationId);
        f.Session.Window.PressKey(KeyCode.Space);
        Assert.False(f.Player.IsPlaying);
        Assert.True(f.Player.Muted);
    }

    /// <summary>Whoever used the bar last decides: a click on the button Tab went to lets it go, and a key on
    /// the button that was clicked holds it.</summary>
    [Fact]
    public void TheLastInput_DecidesWhetherTheFocusHoldsTheBar()
    {
        using var f = WithTheBarHidden();
        var w = f.Session.Window;
        w.PressKey(KeyCode.Tab);
        f.Session.PumpFrame();
        Assert.Equal("video-play", w.Window.FocusedElement?.AutomationId);
        f.Button("Pause").Click();
        f.Button("Play").Click();
        Assert.True(f.Player.IsPlaying);
        ElapseAHide(f);
        Assert.False(f.VideoPlayer.ControlsVisible);

        w.MoveMouse(300, 150);
        f.Session.PumpFrame();
        f.Button("Mute").Click();
        w.PressKey(KeyCode.Space);     // the button's own key: it goes no further
        Assert.False(f.Player.Muted);
        ElapseAHide(f);
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.Equal("video-mute", w.Window.FocusedElement?.AutomationId);
    }

    /// <summary>The bar stays for the keys, so they need a way to be rid of it: Escape in it gives the focus
    /// back to the picture, and only the next one is the app's (which leaves the film).</summary>
    [Fact]
    public void EscapeInTheBar_GoesBackToThePicture_BeforeTheAppHearsOne()
    {
        using var f = WithTheBarHidden();
        var w = f.Session.Window;
        int reached = 0;
        f.Host.OnKeyDown(e => { if (e.Key == KeyCode.Escape) reached++; });
        w.PressKey(KeyCode.Tab);
        w.PressKey(KeyCode.Tab);
        f.Session.PumpFrame();

        w.PressKey(KeyCode.Escape);
        f.Session.PumpFrame();
        Assert.Equal("video-player", w.Window.FocusedElement?.AutomationId);
        Assert.Equal(0, reached);
        ElapseAHide(f);
        Assert.False(f.VideoPlayer.ControlsVisible);
        w.PressKey(KeyCode.Escape);
        Assert.Equal(1, reached);

        // After a click in the bar it is the app's at once, as it was.
        w.MoveMouse(300, 150);
        f.Session.PumpFrame();
        f.Button("Mute").Click();
        w.PressKey(KeyCode.Escape);
        Assert.Equal(2, reached);

        // And in a bar that never hides, which has nothing to be rid of.
        f.VideoPlayer.AutoHideControls = false;
        w.PressKey(KeyCode.Tab);
        w.PressKey(KeyCode.Escape);
        Assert.Equal(3, reached);
    }

    /// <summary>The keys' menu over the bar, open longer than the bar takes to go and closed again: the focus
    /// is on its button and the bar still there.</summary>
    [Fact]
    public void AMenuOpenedByKey_LeavesTheBarHeld()
    {
        using var f = WithTheBarHidden();
        var w = f.Session.Window;
        for (int i = 0; i < 12 && w.Window.FocusedElement?.AutomationId != "video-rate"; i++) w.PressKey(KeyCode.Tab);
        w.PressKey(KeyCode.Enter);
        f.Session.PumpFrame();
        Assert.Contains("1.5×", MenuItems(w));
        ElapseAHide(f);
        w.PressKey(KeyCode.Escape);     // the menu's: its button's tooltip is not over it
        f.Session.PumpFrame();
        Assert.Empty(MenuItems(w));
        ElapseAHide(f);
        Assert.Equal("video-rate", w.Window.FocusedElement?.AutomationId);
        Assert.True(f.VideoPlayer.ControlsVisible);
    }

    /// <summary>The open menu's items, by name. Walked, not found: a query drops a node whose element
    /// it cannot resolve, as a menu item's.</summary>
    private static List<string> MenuItems(HeadlessWindow w) =>
        Walk(w.AccessibilityTree)
            .Where(n => n.Role == AccessibilityRole.MenuItem)
            .Select(n => n.Name ?? "").ToList();

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var n in Walk(child)) yield return n;
    }

    private static string RateLabelOf(double rate) =>
        rate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×";

    /// <summary>A film over the window hands the window its frame rate, for a TV's display to match
    /// (docs/design/TV-VIDEO.md §5), and takes it back when it goes; a small video hands none.</summary>
    [Fact]
    public void AFilmOverTheWindow_HandsItsFrameRateToTheWindow_AndTakesItBack()
    {
        var backend = new FakeMediaBackend { FrameRate = 24000.0 / 1001 };
        using var session = HeadlessSession.Create(640, 400);
        var player = new MediaPlayer(backend);
        var video = Video.New(player).Width(Dimension.Percent(100)).Height(Dimension.Percent(100));
        var host = Box.New().Width(640f).Height(400f);
        host.Children(video);
        session.Application.SetRoot(host);
        player.Open(Clip, autoPlay: true);
        session.PumpFrames(3);
        Assert.Equal(24000.0 / 1001, session.Window.Window.ContentFrameRate);

        host.Children(Box.New());   // the player goes
        session.PumpFrames(2);
        Assert.Null(session.Window.Window.ContentFrameRate);
        player.Dispose();
    }

    /// <summary>A film playing over the window keeps the display awake, and pausing it, or its going,
    /// lets the display sleep (docs/design/TV-VIDEO.md §7). The platform hears each change once.</summary>
    [Fact]
    public void AFilmPlayingOverTheWindow_KeepsTheDisplayAwake_UntilItPausesOrGoes()
    {
        var backend = new FakeMediaBackend { FrameRate = 24000.0 / 1001 };
        using var session = HeadlessSession.Create(640, 400);
        var player = new MediaPlayer(backend);
        var host = Box.New().Width(640f).Height(400f);
        host.Children(Video.New(player).Width(Dimension.Percent(100)).Height(Dimension.Percent(100)));
        session.Application.SetRoot(host);
        player.Open(Clip, autoPlay: false);
        session.PumpFrames(3);
        Assert.False(session.Window.Window.KeepsDisplayAwake);   // loaded, not playing

        player.Play();
        session.PumpFrames(3);
        Assert.True(session.Window.Window.KeepsDisplayAwake);
        Assert.True(session.Window.DisplayKeptAwake);
        Assert.Equal(24000.0 / 1001, session.Window.FilmFrameRate);

        player.Pause();
        session.PumpFrames(2);
        Assert.False(session.Window.Window.KeepsDisplayAwake);
        Assert.False(session.Window.DisplayKeptAwake);

        player.Play();
        session.PumpFrames(2);
        Assert.True(session.Window.DisplayKeptAwake);

        host.Children(Box.New());   // the player goes while playing
        session.PumpFrames(2);
        Assert.False(session.Window.Window.KeepsDisplayAwake);
        Assert.False(session.Window.DisplayKeptAwake);
        Assert.Null(session.Window.FilmFrameRate);
        player.Dispose();
    }

    /// <summary>A preview playing in a corner keeps nothing awake: looping, it would hold a TV on all
    /// night.</summary>
    [Fact]
    public void ASmallVideoPlaying_LetsTheDisplaySleep()
    {
        using var session = HeadlessSession.Create(640, 400);
        var player = new MediaPlayer(new FakeMediaBackend());
        session.Application.SetRoot(Box.New().Children(Video.New(player).Width(160f).Height(90f)));
        player.Open(Clip, autoPlay: true);
        session.PumpFrames(3);
        Assert.True(player.IsPlaying);
        Assert.False(session.Window.Window.KeepsDisplayAwake);
        Assert.False(session.Window.DisplayKeptAwake);
        player.Dispose();
    }

    /// <summary>
    /// A film whose tree <c>SetRoot</c> replaces hears of no unmount, and a paused one gets no frame
    /// that would find it gone: the window tells it. Before, the window kept the film's rate, the
    /// display awake, and through the video its whole tree, its player and the player's renderer,
    /// for the window's life. Shown again, it hands both back.
    /// </summary>
    [Fact]
    public void AFilmWhoseRootIsReplaced_TakesBackItsFrameRateAndTheDisplay()
    {
        var backend = new FakeMediaBackend { FrameRate = 24000.0 / 1001 };
        using var session = HeadlessSession.Create(640, 400);
        var player = new MediaPlayer(backend);
        var host = Box.New().Width(640f).Height(400f);
        host.Children(Video.New(player).Width(Dimension.Percent(100)).Height(Dimension.Percent(100)));
        session.Application.SetRoot(host);
        player.Open(Clip, autoPlay: true);
        session.PumpFrames(3);
        Assert.True(session.Window.DisplayKeptAwake);
        Assert.Equal(24000.0 / 1001, session.Window.FilmFrameRate);

        // Playing: told at the swap, not by the next frame.
        session.Application.SetRoot(Box.New().Width(640f).Height(400f));
        Assert.False(session.Window.Window.KeepsDisplayAwake);
        Assert.False(session.Window.DisplayKeptAwake);
        Assert.Null(session.Window.Window.ContentFrameRate);
        Assert.Null(session.Window.FilmFrameRate);

        // Shown again, its next paint listens again. A tree drawn before is not dirty, and SetRoot
        // marks nothing, so the test asks for the paint.
        session.Application.SetRoot(host);
        host.MarkPaintDirty();
        session.PumpFrames(2);
        Assert.True(session.Window.DisplayKeptAwake);
        Assert.Equal(24000.0 / 1001, session.Window.FilmFrameRate);

        // Paused: no frame comes that would find it gone.
        player.Pause();
        session.PumpFrames(2);
        Assert.False(session.Window.DisplayKeptAwake);
        Assert.Equal(24000.0 / 1001, session.Window.FilmFrameRate);
        session.Application.SetRoot(Box.New().Width(640f).Height(400f));
        session.PumpFrames(2);
        Assert.Null(session.Window.Window.ContentFrameRate);
        Assert.Null(session.Window.FilmFrameRate);
        player.Dispose();
    }

    /// <summary>An overlay's content is never added to a parent, so closing it unmounts nothing: a film
    /// in it is told by the window, as one whose root is replaced is. Also when the overlay fades: it is
    /// drawn a while longer, and the paint that starts a film must not take the display again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFilmInAClosedOverlay_TakesBackItsFrameRateAndTheDisplay(bool fades)
    {
        var backend = new FakeMediaBackend { FrameRate = 24000.0 / 1001 };
        using var session = HeadlessSession.Create(640, 400);
        var player = new MediaPlayer(backend);
        session.Application.SetRoot(Box.New().Width(640f).Height(400f));
        var overlay = session.Window.Window.ShowOverlay(
            Box.New().Width(640f).Height(400f).Children(
                Video.New(player).Width(Dimension.Percent(100)).Height(Dimension.Percent(100)))
                .Exit(fades ? Motion.Fade(0.5f) : default),
            0, 0, dismissOnOutsideClick: false);
        player.Open(Clip, autoPlay: true);
        session.PumpFrames(3);
        Assert.True(session.Window.DisplayKeptAwake);
        Assert.Equal(24000.0 / 1001, session.Window.FilmFrameRate);

        session.Window.Window.CloseOverlay(overlay);
        Assert.False(session.Window.DisplayKeptAwake);
        Assert.Null(session.Window.FilmFrameRate);
        session.PumpFrames(3);   // still playing: its frames must not hand either back
        Assert.Equal(fades ? 1 : 0, session.Window.Window.LeavingPictures);
        Assert.False(session.Window.DisplayKeptAwake);
        Assert.Null(session.Window.FilmFrameRate);
        player.Dispose();
    }

    [Fact]
    public void ASmallVideo_HandsNoFrameRate()
    {
        var backend = new FakeMediaBackend { FrameRate = 24000.0 / 1001 };
        using var session = HeadlessSession.Create(640, 400);
        var player = new MediaPlayer(backend);
        session.Application.SetRoot(Box.New().Children(Video.New(player).Width(160f).Height(90f)));
        player.Open(Clip, autoPlay: true);
        session.PumpFrames(3);
        Assert.Null(session.Window.Window.ContentFrameRate);
        player.Dispose();
    }

    [Fact]
    public void Keys_DoWhatTheDocsSay()
    {
        using var f = new Fixture();
        bool fullscreen = false;
        f.VideoPlayer.FullscreenRequested += () => fullscreen = true;
        f.FocusPlayer();
        var w = f.Session.Window;

        w.PressKey(KeyCode.Space);
        Assert.True(f.Player.IsPlaying);

        w.PressKey(KeyCode.Right);
        Assert.Equal(TimeSpan.FromSeconds(5), f.Player.Position);
        w.PressKey(KeyCode.L);
        Assert.Equal(TimeSpan.FromSeconds(10), f.Player.Position);   // +10 s, clamped to the 10 s clip
        w.PressKey(KeyCode.J);
        Assert.Equal(TimeSpan.Zero, f.Player.Position);
        w.PressKey(KeyCode.Right);
        w.PressKey(KeyCode.Left);
        Assert.Equal(TimeSpan.Zero, f.Player.Position);

        w.PressKey(KeyCode.Down);
        Assert.Equal(0.95f, f.Player.Volume, 0.001f);
        w.PressKey(KeyCode.M);
        Assert.True(f.Player.Muted);
        w.PressKey(KeyCode.F);
        Assert.True(fullscreen);

        w.PressKey(KeyCode.Digit5);
        Assert.Equal(TimeSpan.FromSeconds(5), f.Player.Position);
        w.PressKey(KeyCode.End);
        Assert.Equal(TimeSpan.FromSeconds(10), f.Player.Position);
        w.PressKey(KeyCode.Home);
        Assert.Equal(TimeSpan.Zero, f.Player.Position);

        w.PressKey(KeyCode.K);
        Assert.Equal(PlaybackState.Paused, f.Player.State);
    }

    [Fact]
    public void AnAppsChord_IsNotThePlayersLetter()
    {
        // The keys ignored modifiers, so a focused player took Ctrl+F (an app's find), Ctrl+M
        // and Ctrl+L as its own F, M and L — and swallowed them.
        using var f = new Fixture();
        bool fullscreen = false;
        f.VideoPlayer.FullscreenRequested += () => fullscreen = true;
        f.FocusPlayer();
        var w = f.Session.Window;

        w.PressKey(KeyCode.F, KeyModifiers.Ctrl);
        w.PressKey(KeyCode.M, KeyModifiers.Ctrl);
        w.PressKey(KeyCode.L, KeyModifiers.Ctrl);
        w.PressKey(KeyCode.Digit5, KeyModifiers.Alt);
        Assert.False(fullscreen);
        Assert.False(f.Player.Muted);
        Assert.Equal(TimeSpan.Zero, f.Player.Position);

        w.PressKey(KeyCode.F);
        Assert.True(fullscreen);
        Assert.Equal("Space · k · Play/Pause", VideoPlayer.Shortcuts.Keys("play"));
    }

    [Fact]
    public void TheJumpButtons_SeekByTheJumpStep()
    {
        using var f = new Fixture();
        f.VideoPlayer.JumpStep = TimeSpan.FromSeconds(3);
        f.Session.PumpFrame();

        f.Button("Forward 3 s").Click();
        Assert.Equal(TimeSpan.FromSeconds(3), f.Player.Position);
        f.Button("Forward 3 s").Click();
        Assert.Equal(TimeSpan.FromSeconds(6), f.Player.Position);
        f.Button("Back 3 s").Click();
        Assert.Equal(TimeSpan.FromSeconds(3), f.Player.Position);
    }

    [Fact]
    public void TheBar_FadesOut_RatherThanVanishing()
    {
        using var f = new Fixture();
        f.VideoPlayer.AutoHideDelay = TimeSpan.FromSeconds(1);
        f.VideoPlayer.FadeDuration = TimeSpan.FromSeconds(1);
        f.Player.Play();
        f.Elapse(1.4);   // hide fired at 1 s; the fade is ~40% through

        var bar = f.Session.Window.FindByAutomationId("video-controls")!.Element;
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.InRange(bar.Opacity, 0.2f, 0.85f);

        f.Elapse(0.8);   // the fade has ended
        Assert.False(f.VideoPlayer.ControlsVisible);

        f.Session.Window.MoveMouse(300, 150);   // comes back, quickly
        f.Elapse(0.6);
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.Equal(1f, f.Session.Window.FindByAutomationId("video-controls")!.Element.Opacity);
    }

    [Fact]
    public void TheTime_ReadsElapsedOverTotal()
    {
        using var f = new Fixture();
        f.Player.Seek(TimeSpan.FromSeconds(7));
        f.Session.PumpFrame();

        Assert.NotNull(f.Session.Window.FindByText("0:07"));
        Assert.NotNull(f.Session.Window.FindByText("0:10"));
        Assert.Equal("1:02:03", VideoPlayer.FormatTime(new TimeSpan(1, 2, 3), TimeSpan.FromHours(2)));
        Assert.Equal("0:05:00", VideoPlayer.FormatTime(TimeSpan.FromMinutes(5), TimeSpan.FromHours(2)));
        Assert.Equal("5:00", VideoPlayer.FormatTime(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public void TheScrubber_Seeks()
    {
        using var f = new Fixture();
        var seek = f.Session.Window.FindByRole(AccessibilityRole.Slider, "Seek")!;
        var bounds = seek.Bounds;

        // Drag the thumb from the start to the middle of the track.
        f.Session.Window.Drag(
            new Point(bounds.X + 4, bounds.Y + bounds.Height / 2),
            new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        f.Session.PumpFrame();

        Assert.Contains(f.Backend.Calls, c => c.StartsWith("Seek("));
        Assert.InRange(f.Player.Position.TotalSeconds, 3, 7);
    }

    [Fact]
    public void ALiveStream_HasNoScrubber()
    {
        using var f = new Fixture(open: false);
        f.Backend.Duration = null;
        f.Player.Open(Clip);
        f.Session.PumpFrame();

        Assert.Null(f.Session.Window.FindByRole(AccessibilityRole.Slider, "Seek"));
        Assert.NotNull(f.Session.Window.FindByText("LIVE"));
    }

    [Fact]
    public void TrackMenus_AppearOnlyWhenThereIsAChoice()
    {
        using var f = new Fixture(open: false);
        Assert.Null(f.Session.Window.FindByRole(AccessibilityRole.Button, "Subtitles"));
        Assert.Null(f.Session.Window.FindByRole(AccessibilityRole.Button, "Audio"));

        f.Backend.SubtitleTracks.Add(new MediaTrack(1, "English"));
        f.Backend.AudioTracks.Add(new MediaTrack(1, "Stereo"));
        f.Backend.AudioTracks.Add(new MediaTrack(2, "Surround"));
        f.Player.Open(Clip);
        f.Session.PumpFrame();

        Assert.NotNull(f.Session.Window.FindByRole(AccessibilityRole.Button, "Subtitles"));
        Assert.NotNull(f.Session.Window.FindByRole(AccessibilityRole.Button, "Audio"));
    }

    [Fact]
    public void TheBar_HidesWhilePlaying_AndReturnsOnPointerMovement()
    {
        using var f = new Fixture();
        f.VideoPlayer.AutoHideDelay = TimeSpan.FromSeconds(1);

        f.Elapse(2);
        Assert.True(f.VideoPlayer.ControlsVisible);        // paused: never hides

        f.Player.Play();
        f.Elapse(0.5);
        Assert.True(f.VideoPlayer.ControlsVisible);
        f.Elapse(1);
        Assert.False(f.VideoPlayer.ControlsVisible);

        f.Session.Window.MoveMouse(300, 150);
        f.Session.PumpFrame();
        Assert.True(f.VideoPlayer.ControlsVisible);

        f.Elapse(1.5);
        Assert.False(f.VideoPlayer.ControlsVisible);

        f.Player.Pause();
        f.Session.PumpFrame();
        Assert.True(f.VideoPlayer.ControlsVisible);
    }

    [Fact]
    public void AFailure_IsShownOverThePicture()
    {
        using var f = new Fixture(open: false);
        f.Backend.FailNextOpenWith = "unsupported codec";
        f.Player.Open(Clip);
        f.Session.PumpFrame();

        Assert.NotNull(f.Session.Window.FindByText("Cannot play: unsupported codec"));
    }

    [Fact]
    public void APlayingScrubber_TellsAReaderWhereItIs_OnASchedule_NotEveryFrame()
    {
        // The Seek slider moved with the playback and told a reader nothing: its node carried no
        // value. It now does, and the window tells a range's change at most every 250 ms (and its
        // last value once it stops), so a playing video costs no whole-tree rebuild per frame.
        using var f = new Fixture();
        f.Backend.Duration = TimeSpan.FromSeconds(30);
        var bridge = f.Session.Window.InstallAccessibilityBridge();
        f.Player.Open(Clip);
        f.Session.PumpFrames(3);
        f.Player.Play();
        f.Session.Window.MoveMouse(320, 380);
        f.Session.PumpFrames(5);
        bridge.ClearDiffs();

        // Ten seconds at 60 frames a second, the pointer keeping the bar up.
        for (int i = 0; i < 600; i++)
        {
            if (i % 60 == 30) f.Session.Window.MoveMouse(320 + i / 60 % 2, 380);
            f.Backend.Advance(f.Session.DefaultFrameDelta);
            f.Session.PumpFrame();
        }
        f.Player.Pause();
        f.Session.PumpFrames(30);

        var seek = f.Session.Window.FindByAutomationId("video-seek")!;
        var told = bridge.Diffs.SelectMany(d => d.PropertyChanged)
            .Where(c => c.PropertyName == AccessibilityProperties.RangeValue && c.Node.ElementId == seek.Element.Id)
            .Select(c => c.Node.Range!.Value.Value).ToList();
        // The slider steps every half second: twenty moves in ten seconds, each told.
        Assert.InRange(told.Count, 15, 21);
        Assert.Equal(((HultUI.Core.Elements.SliderElement)seek.Element).Value, told[^1]);
        Assert.Equal(f.Player.Position.TotalSeconds, told[^1], 0.5);
        Assert.True(bridge.Diffs.Count <= 60, $"{bridge.Diffs.Count} applied diffs in ten seconds");
    }

    [Fact]
    public void AFadeFrame_RebuildsNothing_AndTheBarStillEndsWhereItShould()
    {
        // The fade wrote a signal Build read, so every frame of it rebuilt the player (Reel: 166
        // rebuilds in 12 s, three quarters of what its UI thread allocated). It writes the bar's
        // opacity in place; the player rebuilds only where the bar comes and where it goes.
        using var f = new Fixture();
        f.VideoPlayer.AutoHideDelay = TimeSpan.FromSeconds(1);
        f.VideoPlayer.FadeDuration = TimeSpan.FromSeconds(1);
        f.Player.Play();
        f.Elapse(1.05);                                   // the hide has fired; the fade has begun
        var bar = f.Session.Window.FindByAutomationId("video-controls")!.Element;
        int builds = f.VideoPlayer.Builds;

        f.Elapse(0.15);
        Assert.InRange(bar.Opacity, 0.3f, 0.8f);
        Assert.Equal(builds, f.VideoPlayer.Builds);

        f.Elapse(1.0);                                    // the fade has ended
        Assert.False(f.VideoPlayer.ControlsVisible);
        Assert.Equal(0f, bar.Opacity);
        Assert.Equal(builds + 1, f.VideoPlayer.Builds);   // the bar went

        f.Session.Window.MoveMouse(300, 150);             // back, over half the fade
        f.Elapse(0.05);
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.InRange(bar.Opacity, 0.2f, 0.95f);
        f.Elapse(0.5);
        Assert.Equal(1f, bar.Opacity);
        Assert.Equal(builds + 2, f.VideoPlayer.Builds);   // the bar came

        // Paused halfway through the next fade, the bar is whole at once: the fade is for a
        // playing film only.
        f.Elapse(0.65);
        Assert.InRange(bar.Opacity, 0.3f, 0.8f);
        f.Player.Pause();
        f.Session.PumpFrame();
        Assert.True(f.VideoPlayer.ControlsVisible);
        Assert.Equal(1f, bar.Opacity);
    }

    [Fact]
    public void APositionReport_RebuildsNothing_ButMovesTheTimeAndTheThumb()
    {
        // mpv reports the position ten times a second while playing. Each report rebuilt the
        // whole player (about 22 elements, 41 KB); it now rewrites the elapsed time and the
        // scrubber's value on the elements already on screen.
        using var f = new Fixture();
        f.Player.Play();
        f.Session.PumpFrame();
        int builds = f.VideoPlayer.Builds;

        for (int i = 1; i <= 20; i++)
        {
            f.Backend.Raise(new BackendEvent.PositionChanged(TimeSpan.FromSeconds(i * 0.4)));
            f.Session.PumpFrame();
        }

        Assert.Equal(builds, f.VideoPlayer.Builds);
        Assert.NotNull(f.Session.Window.FindByText("0:08"));
        var seek = (HultUI.Core.Elements.SliderElement)f.Session.Window.FindByAutomationId("video-seek")!.Element;
        Assert.Equal(8.0, seek.Value);
    }

    [Fact]
    public void ASeek_IsToldToAReader()
    {
        // The scrubber's value is written in place now rather than by a rebuild; a reader is
        // still told where a seek landed, once the 250 ms a range waits have passed.
        using var f = new Fixture();
        var bridge = f.Session.Window.InstallAccessibilityBridge();
        f.Session.PumpFrames(3);
        f.FocusPlayer();
        f.Session.PumpFrames(30);
        bridge.ClearDiffs();

        f.Session.Window.PressKey(KeyCode.Right);   // +5 s, paused
        f.Session.PumpFrames(20);

        var seek = f.Session.Window.FindByAutomationId("video-seek")!;
        var told = bridge.Diffs.SelectMany(d => d.PropertyChanged)
            .Where(c => c.PropertyName == AccessibilityProperties.RangeValue && c.Node.ElementId == seek.Element.Id)
            .Select(c => c.Node.Range!.Value.Value).ToList();
        Assert.Equal(5.0, Assert.Single(told));
    }

    [Fact]
    public void FocusPicture_BeforeMounting_LandsWhilePlaying()
    {
        // An app opens a file, asks for the keyboard and mounts the player in its next build. The
        // focus waits for a build of the mounted player; a playing film's position reports no
        // longer supply one, and the build the root asks for with the theme still does.
        using var session = HeadlessSession.Create(640, 400);
        var backend = new FakeMediaBackend();
        using var player = new MediaPlayer(backend);
        var video = new VideoPlayer(player);
        player.Open(Clip, autoPlay: true);
        video.FocusPicture();
        session.Application.SetRoot(Box.New().Children(video.Mount().Width(640f).Height(400f)));

        for (int i = 0; i < 6; i++)
        {
            backend.Advance(session.DefaultFrameDelta);
            session.PumpFrame();
        }

        Assert.True(player.IsPlaying);
        Assert.True(session.Window.FindByAutomationId("video-player")!.IsFocused);
    }

    [Fact]
    public void TheMuteButton_TogglesMute_AndTheVolumeSliderShowsIt()
    {
        using var f = new Fixture();

        f.Button("Mute").Click();
        f.Session.PumpFrame();
        Assert.True(f.Player.Muted);
        Assert.NotNull(f.Button("Unmute"));
        Assert.NotNull(f.Session.Window.FindByRole(AccessibilityRole.Slider, "Volume"));
    }

    /// <summary>A game round the player leaves alone the keys the player acts on
    /// (docs/design/HOST-INPUT.md), with the focus on the picture and on the bar.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKeyThePlayerActsOn_IsSaidToBeUsed(bool bar)
    {
        MediaPlayer? player = null;
        Assert.Empty(KeyUse.Unmarked(() =>
        {
            player = new MediaPlayer(new FakeMediaBackend());
            var root = new VideoPlayer(player).Mount().Width(480f).Height(380f);
            player.Open(Clip);
            return root;
        }, out int used, (session, _) =>
        {
            session.PumpFrames(2);
            if (bar) session.Window.FindByRole(AccessibilityRole.Button, "Play")!.Focus();
            else session.Window.FindByAutomationId("video-player")!.Focus();
        }, () => player!.Dispose()));
        Assert.True(used >= 8, $"{used} keys");
    }
}
