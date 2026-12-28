using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Media.Testing;
using HultUI.Testing;
using Xunit;
using static HultUI.Testing.MarkedScene;

namespace HultUI.Media.Tests;

/// <summary>
/// The video player's text comes from <see cref="MediaStrings"/> (plan 25, step 1.3b): shown in a made-up
/// language (<see cref="MarkedStrings"/>), all it draws, names and announces must carry its marks.
/// </summary>
public sealed class MediaStringsTests
{
    /// <summary>A player with two sounds and two subtitles, the second known only by its number.</summary>
    private static (VideoPlayer Video, FakeMediaBackend Backend) Show(MarkedScene scene, Action<FakeMediaBackend>? media = null)
    {
        var backend = new FakeMediaBackend();
        backend.AudioTracks.AddRange([MediaTrack.FromMedia(1, null, "sv"), MediaTrack.FromMedia(2, App("Commentary"), "eng")]);
        backend.SubtitleTracks.AddRange([MediaTrack.FromMedia(1, null, "sv"), MediaTrack.FromMedia(2, null, null)]);
        media?.Invoke(backend);
        var video = new VideoPlayer(new MediaPlayer(backend)) { AutoHideControls = false };
        scene.Show(Box.New().Children(video.Mount().Width(960f).Height(540f)));
        video.Player.Open(MediaSource.FromFile("«clip.mp4»"));
        scene.Look();
        return (video, backend);
    }

    private static void PickLast(MarkedScene scene, string button)
    {
        scene.Click(button);
        scene.Key(KeyCode.End);
        scene.Key(KeyCode.Enter);
        scene.Session.PumpFrames(10);   // the menu has closed, and is drawn until it has faded
    }

    /// <summary>What stays on screen as it is: these also change language while they are shown.</summary>
    private static readonly Dictionary<string, Action<MarkedScene>> Standing = new()
    {
        ["the bar"] = scene => Show(scene),
        ["the bar, playing without sound in full screen"] = scene =>
        {
            var (video, _) = Show(scene);
            video.Player.Play();
            video.Player.Muted = true;
            video.IsFullscreen = true;
            scene.Look();
        },
        ["a live stream"] = scene => Show(scene, backend => backend.Duration = null),
        ["opening"] = scene => Show(scene, backend => backend.HoldOpening = true),
        ["an error"] = scene => Show(scene, backend => backend.FailNextOpenWith = App("no decoder")),
        ["buffering"] = scene => { Show(scene).Backend.ReportBuffering(0.42f); scene.Look(); },
        ["the subtitles' timing"] = scene => { Show(scene); PickLast(scene, "video-subtitles"); },
        ["the subtitles' timing, moved"] = scene =>
        {
            Show(scene).Video.Player.SubtitleDelay = TimeSpan.FromSeconds(0.5);
            PickLast(scene, "video-subtitles");
        },
        ["the sound's timing, moved"] = scene =>
        {
            Show(scene).Video.Player.AudioDelay = TimeSpan.FromSeconds(0.5);
            PickLast(scene, "video-audio");
        },
    };

    /// <summary>What passes: a menu, a card under the pointer, something said.</summary>
    private static readonly Dictionary<string, Action<MarkedScene>> Passing = new()
    {
        ["the subtitles' menu"] = scene =>
        {
            Show(scene).Video.Player.SubtitleDelay = TimeSpan.FromSeconds(0.5);
            scene.Click("video-subtitles");
            Assert.Contains(scene.OnScreen(), text => text.StartsWith("drawn: ", StringComparison.Ordinal) && text.Contains("Swedish"));
        },
        ["the sound's menu"] = scene => { Show(scene); scene.Click("video-audio"); },
        ["the speeds"] = scene => { Show(scene); scene.Click("video-rate"); },
        ["a preview"] = scene =>
        {
            Show(scene).Video.PreviewFrame = at => new VideoPreviewFrame(new Still(), new Rect(0, 0, 320, 180), at);
            var box = scene.Window.FindByAutomationId("video-seek")!.Element.Layout.AbsoluteContentBox;
            scene.Window.MoveMouse(box.X + box.Width / 2, box.Y + box.Height / 2);
            scene.Look();
            Assert.NotNull(scene.Window.FindByAutomationId("video-preview-card"));
        },
        ["timing by the keyboard, said"] = scene =>
        {
            var (video, _) = Show(scene);
            video.FocusPicture();
            foreach (var key in new[] { KeyCode.H, KeyCode.G, KeyCode.G }) scene.Key(key);
            PickLast(scene, "video-audio");
            foreach (var key in new[] { KeyCode.Right, KeyCode.Left, KeyCode.Left }) scene.Key(key);
        },
        ["buffering and an error, said"] = scene =>
        {
            var (video, backend) = Show(scene);
            backend.ReportBuffering(0.1f);
            scene.Session.PumpFrames(180);   // past the wait before a stall is said
            backend.ReportBuffering(null);
            backend.FailNextOpenWith = App("no decoder");
            video.Player.Open(MediaSource.FromFile("«other.mp4»"));
            scene.Look();
            Assert.Equal(2, scene.Bridge.Announcements.Count);
        },
        ["the keys, for an app's own help"] = scene =>
        {
            foreach (var shortcut in VideoPlayer.Shortcuts.Clone().All) scene.Seen.Add("key: " + shortcut.Title);
        },
    };

    private sealed class Still : IImageSource
    {
        public Size IntrinsicSize => new(320, 180);
        public bool IsLoaded => true;
        public string? AlternateText => null;
    }

    public static TheoryData<string> Scenes => [.. Standing.Keys, .. Passing.Keys];
    public static TheoryData<string> StandingScenes => [.. Standing.Keys];

    private static HashSet<string> Play(string name) => MarkedScene.Play(Standing.GetValueOrDefault(name) ?? Passing[name]);

    [Theory, MemberData(nameof(Scenes))]
    public void EverythingThePlayerShowsOrSays_IsInTheAppsLanguage(string name)
    {
        using var _ = MarkedStrings.Use<MediaStrings>();
        Assert.Empty(Foreign(Play(name)));
    }

    [Fact]
    public void EveryString_IsShownSomewhere()
    {
        using var _ = MarkedStrings.Use<MediaStrings>();
        foreach (var name in Standing.Keys.Concat(Passing.Keys)) Play(name);
        Assert.Equal("", string.Join(", ", MarkedStrings.NotAsked<MediaStrings>()));
    }

    [Theory, MemberData(nameof(StandingScenes))]
    public void APlayerOnScreen_ChangesLanguage(string name) =>
        ChangesLanguage(Standing[name], MarkedStrings.Use<MediaStrings>);

    /// <summary>An app remembers a track by its <see cref="MediaTrack.Title"/> (Aperture keeps a subtitle's
    /// timing by it), so that stays as it is; what a menu shows follows the app's language.</summary>
    [Fact]
    public void ATracksTitle_IsTheSameInEveryLanguage_AndWhatIsShownIsNot()
    {
        var swedish = MediaTrack.FromMedia(3, null, "sv");
        var titled = MediaTrack.FromMedia(4, "Stereo", "jpn");
        var repeated = MediaTrack.FromMedia(5, "Swedish", "sv");
        var unknown = MediaTrack.FromMedia(6, null, null);
        var given = new MediaTrack(7, "Swedish", "sv");      // the app's own words
        string[] titles = ["Swedish", "Japanese · Stereo", "Swedish", "Track 6", "Swedish"];
        string[] Shown() => [.. new[] { swedish, titled, repeated, unknown, given }.Select(t => t.DisplayTitle)];
        string[] Titles() => [.. new[] { swedish, titled, repeated, unknown, given }.Select(t => t.Title)];

        Assert.Equal(titles, Titles());
        Assert.Equal(titles, Shown());
        using (MarkedStrings.Use<MediaStrings>())
        {
            Assert.Equal(titles, Titles());
            Assert.Equal(["«Swedish»", "«Japanese» · Stereo", "«Swedish»", "«Track 6»", "Swedish"], Shown());
            Assert.Equal(swedish, MediaTrack.FromMedia(3, null, "sv"));   // one made in another language is the same track
        }
    }

    private sealed class Svenska : MediaStrings
    {
        public override string TrackLanguage(string english, string code) => code switch { "sv" => "svenska", _ => english };
    }

    /// <summary>A table names the languages it knows by their code and leaves the rest in English.</summary>
    [Fact]
    public void ATable_NamesTheLanguagesItKnows()
    {
        HultUI.Core.Localization.Strings.Use(new Svenska());
        try
        {
            Assert.Equal("svenska", MediaTrack.FromMedia(1, null, " sv ").DisplayTitle);
            Assert.Equal("Japanese", MediaTrack.FromMedia(1, null, "jpn").DisplayTitle);
        }
        finally { HultUI.Core.Localization.Strings.Use(new MediaStrings()); }
    }

    /// <summary>Speeds and offsets are written as the user's culture writes numbers.</summary>
    [Fact, UseCulture("sv-SE")]
    public void Numbers_AreWrittenAsInTheUsersCulture()
    {
        using var scene = new MarkedScene();
        var (video, _) = Show(scene);
        video.Player.Rate = 1.25;
        scene.Look();
        Assert.Contains("drawn: 1,25×", scene.OnScreen());
        Assert.Equal("Subtitles show 0,5 s later", MediaStrings.Current.SubtitlesLater(0.5));
        Assert.Equal("Sound plays 2,0 s earlier", MediaStrings.Current.SoundEarlier(2));
    }
}
