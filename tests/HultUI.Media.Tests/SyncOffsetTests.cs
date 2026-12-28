using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Headless;
using HultUI.Media.Testing;
using HultUI.Testing;
using Xunit;

namespace HultUI.Media.Tests;

/// <summary>
/// The subtitle and sound offsets (docs/design/SYNC-OFFSETS.md): the player passes them to its
/// backend, clamped, the subtitles' zeroed by each file; the player's menus open a timing strip that
/// says every offset as a direction, never a signed number; the remote's Left and Right step it, Back
/// closes it before the bar; G and H nudge the subtitles on a keyboard.
/// </summary>
[UseCulture("")]
public class SyncOffsetTests
{
    private static readonly MediaSource Clip = MediaSource.FromFile("clip.mp4");

    private sealed class Fixture : IDisposable
    {
        public HeadlessSession Session { get; }
        public FakeMediaBackend Backend { get; } = new();
        public MediaPlayer Player { get; }
        public VideoPlayer VideoPlayer { get; }
        public List<KeyCode> ReachedHost { get; } = [];

        public Fixture(bool dpad = false, int audioTracks = 1, bool subtitles = true, int width = 960, int height = 540)
        {
            Session = HeadlessSession.Create(width, height);
            Session.Window.Window.ArrowKeysMoveFocus = dpad;
            Player = new MediaPlayer(Backend);
            VideoPlayer = new VideoPlayer(Player);
            for (int i = 1; i <= audioTracks; i++) Backend.AudioTracks.Add(new MediaTrack(i, $"Sound {i}"));
            if (subtitles) Backend.SubtitleTracks.Add(new MediaTrack(7, "English", "en"));
            var host = Box.New().Children(VideoPlayer.Mount().Width((float)width).Height((float)height));
            host.OnKeyDown(e => ReachedHost.Add(e.Key));
            Session.Application.SetRoot(host);
            Player.Open(Clip);
            Session.PumpFrames(2);
        }

        public HeadlessWindow Window => Session.Window;
        public string? Focused => Window.Window.FocusedElement?.AutomationId;
        public string? Text(string automationId) => Window.FindByAutomationId(automationId)?.Name;
        public bool StripOpen => Window.FindByAutomationId("video-timing-strip") is not null;

        public void FocusPlayer() => (Window.FindByAutomationId("video-player")
            ?? throw new InvalidOperationException("no player root")).Focus();

        public void Press(KeyCode key, int times = 1)
        {
            for (int i = 0; i < times; i++)
            {
                Window.PressKey(key);
                Session.PumpFrame();
            }
        }

        /// <summary>Opens a bar button's menu by keyboard and picks its last item.</summary>
        public void PickLast(string button)
        {
            (Window.FindByAutomationId(button) ?? throw new InvalidOperationException($"no {button}:\n{Window.DumpAccessibilityTree()}")).Focus();
            Press(KeyCode.Enter);
            int items = MenuItems().Count;
            Assert.True(items > 0, "the menu did not open");
            Press(KeyCode.Down, items - 1);
            Press(KeyCode.Enter);
            Session.PumpFrames(2);
        }

        public List<string> MenuItems() =>
            Walk(Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.MenuItem).Select(n => n.Name ?? "").ToList();

        public void Elapse(double seconds) =>
            Session.PumpFrames((int)Math.Ceiling(seconds / Session.DefaultFrameDelta.TotalSeconds));

        public void Dispose()
        {
            Player.Dispose();
            Session.Dispose();
        }
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var n in Walk(child)) yield return n;
    }

    [Fact]
    public void TheOffsets_ReachTheBackend_Clamped_AndANewFileZeroesOnlyTheSubtitles()
    {
        using var f = new Fixture();
        f.Player.SubtitleDelay = TimeSpan.FromSeconds(0.3);
        f.Player.AudioDelay = TimeSpan.FromSeconds(-0.15);
        Assert.Equal(TimeSpan.FromSeconds(0.3), f.Backend.SubtitleDelay);
        Assert.Equal(TimeSpan.FromSeconds(-0.15), f.Backend.AudioDelay);

        f.Player.SubtitleDelay = TimeSpan.FromSeconds(90);
        f.Player.AudioDelay = TimeSpan.FromSeconds(-5);
        Assert.Equal(TimeSpan.FromSeconds(60), f.Player.SubtitleDelay);
        Assert.Equal(TimeSpan.FromSeconds(-2), f.Player.AudioDelay);
        Assert.Equal(TimeSpan.FromSeconds(-2), f.Backend.AudioDelay);

        f.Player.Open(Clip);
        Assert.Equal(TimeSpan.Zero, f.Player.SubtitleDelay);
        Assert.Equal(TimeSpan.Zero, f.Backend.SubtitleDelay);
        Assert.Equal(TimeSpan.FromSeconds(-2), f.Player.AudioDelay);   // the room's, not the file's
    }

    [Fact]
    public void ABackendWithoutTheFlags_KeepsZero_AndShowsNoTiming()
    {
        var backend = new FakeMediaBackend();
        backend.Capabilities &= ~(BackendCapabilities.SubtitleDelay | BackendCapabilities.AudioDelay);
        backend.SubtitleTracks.Add(new MediaTrack(7, "English", "en"));
        backend.AudioTracks.Add(new MediaTrack(1, "Stereo"));
        using var session = HeadlessSession.Create(960, 540);
        using var player = new MediaPlayer(backend);
        var video = new VideoPlayer(player);
        session.Application.SetRoot(Box.New().Children(video.Mount().Width(960f).Height(540f)));
        player.Open(Clip);
        session.PumpFrames(2);

        player.SubtitleDelay = TimeSpan.FromSeconds(1);
        player.AudioDelay = TimeSpan.FromSeconds(1);
        Assert.Equal(TimeSpan.Zero, player.SubtitleDelay);
        Assert.Equal(TimeSpan.Zero, player.AudioDelay);
        Assert.DoesNotContain(backend.Calls, c => c.Contains("Delay"));
        // One sound track and no sync: no audio button at all, as before.
        Assert.Null(session.Window.FindByAutomationId("video-audio"));
    }

    /// <summary>The audio button shows for the sound's sync with one track: the offset is the room's.
    /// Its menu then holds only Sync…; with two tracks, the tracks and then Sync….</summary>
    [Theory]
    [InlineData(1, new[] { "Sync…" })]
    [InlineData(2, new[] { "Sound 1", "Sound 2", "Sync…" })]
    public void TheAudioMenu_OffersSync(int tracks, string[] expected)
    {
        using var f = new Fixture(audioTracks: tracks);
        (f.Window.FindByAutomationId("video-audio") ?? throw new InvalidOperationException("no audio button")).Focus();
        f.Press(KeyCode.Enter);
        Assert.Equal(expected, f.MenuItems());
    }

    /// <summary>
    /// The strip from the subtitle menu on a TV remote: the slider has the focus, Right is later and
    /// Left earlier, each in 0.1 s steps; the value is said in words, the ends say Earlier and Later;
    /// Reset brings it back in sync; the bar stays while the strip is worked; Back closes the strip and
    /// gives the focus back to the CC button, and only the next Back puts the controls away.
    /// </summary>
    [Fact]
    public void OnADPad_TheSubtitleStrip_StepsInWords_AndBackClosesItFirst()
    {
        using var f = new Fixture(dpad: true);
        var bridge = f.Window.InstallAccessibilityBridge();
        f.FocusPlayer();
        f.Player.Play();
        f.Session.PumpFrame();

        f.PickLast("video-subtitles");
        Assert.True(f.StripOpen);
        Assert.Equal("video-timing-slider", f.Focused);
        Assert.Equal("Earlier", f.Text("video-timing-earlier"));
        Assert.Equal("Later", f.Text("video-timing-later"));
        Assert.Equal("In sync", f.Text("video-timing-value"));

        f.Press(KeyCode.Right, 3);
        Assert.Equal(TimeSpan.FromSeconds(0.3), f.Player.SubtitleDelay);
        Assert.Equal("Subtitles show 0.3 s later", f.Text("video-timing-value"));
        Assert.Contains(bridge.Announcements, a => a.Text == "Subtitles show 0.3 s later");

        f.Press(KeyCode.Left, 5);
        Assert.Equal(TimeSpan.FromSeconds(-0.2), f.Player.SubtitleDelay);
        Assert.Equal("Subtitles show 0.2 s earlier", f.Text("video-timing-value"));

        // Worked, the strip and the bar stay past the time the bar would fade.
        f.Elapse(f.VideoPlayer.AutoHideDelay.TotalSeconds + f.VideoPlayer.FadeDuration.TotalSeconds + 0.5);
        Assert.True(f.StripOpen);
        Assert.True(f.VideoPlayer.ControlsVisible);

        f.Press(KeyCode.Down);   // to Reset
        Assert.Equal("video-timing-reset", f.Focused);
        Assert.Equal(TimeSpan.FromSeconds(-0.2), f.Player.SubtitleDelay);   // Down moved the focus, nothing else
        f.Press(KeyCode.Enter);
        Assert.Equal(TimeSpan.Zero, f.Player.SubtitleDelay);
        Assert.Equal("In sync", f.Text("video-timing-value"));

        f.Press(KeyCode.Back);
        Assert.False(f.StripOpen);
        Assert.Equal("video-subtitles", f.Focused);
        Assert.True(f.VideoPlayer.ControlsVisible);
        f.Press(KeyCode.Back);
        Assert.False(f.VideoPlayer.ControlsVisible);
        Assert.DoesNotContain(KeyCode.Back, f.ReachedHost);
    }

    /// <summary>A low player, a phone on its side at a large font size, has the strip in three rows: at 206
    /// high its slider was off the top. All of it is on the player there, clear of the bar, with no words
    /// cut and the slider where it was as the offset's words get longer. A higher player has five, and one
    /// lower still has two, without the hint.</summary>
    [Theory]
    [InlineData(358, 156, true)]
    [InlineData(390, 180, true)]
    [InlineData(457, 206, true)]
    [InlineData(610, 274, true)]
    [InlineData(610, 282, false)]
    [InlineData(457, 322, false)]
    [InlineData(960, 540, false)]
    [InlineData(206, 457, false)]
    public void TheStrip_FitsOverTheBar_InALowPlayer(int width, int height, bool low)
    {
        // How wide the words are where there is room for them.
        var whole = new Dictionary<string, float>();
        using (var wide = new Fixture())
            foreach (var menu in new[] { "video-subtitles", "video-audio" })
            {
                wide.PickLast(menu);
                wide.Press(KeyCode.Left, 3);
                foreach (var words in new[] { "earlier", "later", "value", "hint" })
                    whole[menu + words] = wide.Window.FindByAutomationId("video-timing-" + words)!.Element.WindowBorderBox.Width;
                wide.Press(KeyCode.Escape);
            }

        using var f = new Fixture(width: width, height: height);
        bool lowest = height - f.VideoPlayer.ControlsHeight < VideoPlayer.LowestHeight;
        HultUI.Core.Primitives.Rect Box(string id) => f.Window.FindByAutomationId(id)!.Element.WindowBorderBox;
        foreach (var menu in new[] { "video-subtitles", "video-audio" })
        {
            f.PickLast(menu);
            var strip = Box("video-timing-strip");
            Assert.True(strip.Y >= 0f && strip.X >= 0f && strip.Right <= width, $"{menu}: the strip is at {strip}");
            Assert.Equal(height - f.VideoPlayer.ControlsHeight - (lowest ? 4f : 8f), strip.Bottom, 0.5f);
            Assert.Equal(low, Box("video-timing-reset").Y < Box("video-timing-slider").Bottom);
            Assert.Equal(!lowest, f.Window.FindByAutomationId("video-timing-hint") is not null);
            if (lowest) Assert.InRange(strip.Height, 45f, 60f);
            else if (low) Assert.InRange(strip.Height, 60f, 86f - 8f);   // what IsTimingOpen promises an app
            else Assert.InRange(strip.Height, 100f, height > 400 ? 300f : 172f - 8f);

            var slider = Box("video-timing-slider");
            f.Press(KeyCode.Left, 3);
            var stepped = Box("video-timing-slider");
            Assert.Equal(slider.X, stepped.X, 0.1f);
            Assert.Equal(slider.Y, stepped.Y, 0.1f);
            foreach (var words in lowest ? ["earlier", "later", "value"] : low ? ["earlier", "later", "value", "hint"] : Array.Empty<string>())
                Assert.Equal(whole[menu + words], Box("video-timing-" + words).Width, 0.5f);
            f.Press(KeyCode.Escape);
        }
    }

    /// <summary>An app can put its title away while the strip is open, and gets told in its build.</summary>
    [Fact]
    public void IsTimingOpen_FollowsTheStrip()
    {
        using var f = new Fixture();
        var seen = new List<bool>();
        using var watch = new HultUI.Core.Reactivity.Effect(() => seen.Add(f.VideoPlayer.IsTimingOpen));
        f.PickLast("video-audio");
        f.Press(KeyCode.Escape);
        Assert.Equal([false, true, false], seen);
    }

    /// <summary>The sound's strip steps in 0.05 s and says the sound's words; Escape closes it on a
    /// keyboard and goes no further (an app's Escape leaves the film).</summary>
    [Fact]
    public void TheSoundStrip_StepsInHundredths_AndEscapeClosesItWithoutLeaving()
    {
        using var f = new Fixture();
        f.PickLast("video-audio");
        Assert.True(f.StripOpen);
        Assert.Equal("video-timing-slider", f.Focused);

        f.Press(KeyCode.Right, 2);
        Assert.Equal(TimeSpan.FromSeconds(0.1), f.Player.AudioDelay);
        Assert.Equal("Sound plays 0.1 s later", f.Text("video-timing-value"));
        f.Press(KeyCode.Left, 5);
        Assert.Equal("Sound plays 0.15 s earlier", f.Text("video-timing-value"));
        Assert.Equal("Hear voices before lips move? Move toward Later.", f.Text("video-timing-hint"));

        f.Press(KeyCode.Escape);
        Assert.False(f.StripOpen);
        Assert.Equal("video-audio", f.Focused);
        Assert.DoesNotContain(KeyCode.Escape, f.ReachedHost);
        Assert.Equal(TimeSpan.FromSeconds(-0.15), f.Player.AudioDelay);   // closing keeps it

        // The menu's hint says it the same way, and a reader hears it with the item.
        f.Press(KeyCode.Enter);
        Assert.Equal(["Sync…, 0.15 s earlier"], f.MenuItems());
    }

    /// <summary>G and H, on the picture: the subtitles a tenth of a second earlier or later, the strip
    /// shown without taking the focus, and gone with the bar.</summary>
    [Fact]
    public void GAndH_NudgeTheSubtitles_AndTheStripGoesWithTheBar()
    {
        using var f = new Fixture();
        f.FocusPlayer();
        f.Player.Play();
        f.Session.PumpFrame();

        f.Press(KeyCode.H, 2);
        Assert.Equal(TimeSpan.FromSeconds(0.2), f.Player.SubtitleDelay);
        Assert.True(f.StripOpen);
        Assert.Equal("video-player", f.Focused);
        Assert.Equal("Subtitles show 0.2 s later", f.Text("video-timing-value"));
        f.Press(KeyCode.G, 3);
        Assert.Equal(TimeSpan.FromSeconds(-0.1), f.Player.SubtitleDelay);

        f.Elapse(f.VideoPlayer.AutoHideDelay.TotalSeconds + f.VideoPlayer.FadeDuration.TotalSeconds + 0.5);
        Assert.False(f.VideoPlayer.ControlsVisible);
        Assert.False(f.StripOpen);
    }

    /// <summary>Every offset is a direction, never a signed number (the user, 2026-11-30).</summary>
    [Theory]
    [InlineData(true, 0, "In sync")]
    [InlineData(true, 300, "Subtitles show 0.3 s later")]
    [InlineData(true, -1500, "Subtitles show 1.5 s earlier")]
    [InlineData(false, 50, "Sound plays 0.05 s later")]
    [InlineData(false, -2000, "Sound plays 2.0 s earlier")]
    public void TheWords_SayADirection(bool subtitles, int milliseconds, string expected)
    {
        string words = VideoPlayer.TimingWords(subtitles, TimeSpan.FromMilliseconds(milliseconds));
        Assert.Equal(expected, words);
        Assert.DoesNotContain("+", words);
        Assert.DoesNotContain("-", words);
    }
}
