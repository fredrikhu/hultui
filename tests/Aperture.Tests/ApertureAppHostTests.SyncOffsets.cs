using Aperture.Core;
using HultUI.Media;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Where Aperture keeps the player's offsets (docs/design/SYNC-OFFSETS.md §4): the sound's in the
/// settings, for every film; the subtitles' per film and subtitle track, applied again when that film
/// plays that track, and not to another track.
/// </summary>
public partial class ApertureAppHostTests
{
    [Fact]
    public void TheOffsets_AreKept_TheSoundsForEveryFilm_TheSubtitlesPerFilmAndTrack()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        backend.AudioTracks.Add(new MediaTrack(1, "English", "eng"));
        backend.SubtitleTracks.Add(new MediaTrack(5, "English", "eng"));
        backend.SubtitleTracks.Add(new MediaTrack(6, "Svenska", "swe"));

        Host(library, (session, app) =>
        {
            void Pump(int frames) { for (int i = 0; i < frames; i++) session.PumpFrame(); }
            void Play()
            {
                PumpUntilShown(session, "Continue watching");
                session.Window.FindByAutomationId("resume-m2")!.Click();
                Pump(10);
            }

            Play();
            app.Player!.SelectSubtitleTrack(5);
            Pump(4);
            app.Player!.SubtitleDelay = TimeSpan.FromSeconds(0.4);
            app.Player!.AudioDelay = TimeSpan.FromSeconds(-0.2);
            Pump(4);
            app.StopPlayback(report: false);
            Pump(4);
            Assert.Equal(-0.2, app.Settings.Data.AudioDelaySeconds, 3);

            // The same film again: its English subtitles come back 0.4 s later, the sound as it was.
            Play();
            Assert.Equal(5, app.Player!.SelectedSubtitleTrack);
            Pump(4);
            Assert.Equal(TimeSpan.FromSeconds(0.4), app.Player!.SubtitleDelay);
            Assert.Equal(TimeSpan.FromSeconds(-0.2), app.Player!.AudioDelay);
            Assert.Equal(TimeSpan.FromSeconds(0.4), backend.SubtitleDelay);

            // Another track is timed on its own: in sync until set.
            app.Player!.SelectSubtitleTrack(6);
            Pump(4);
            Assert.Equal(TimeSpan.Zero, app.Player!.SubtitleDelay);
            app.Player!.SelectSubtitleTrack(5);
            Pump(4);
            Assert.Equal(TimeSpan.FromSeconds(0.4), app.Player!.SubtitleDelay);
            app.StopPlayback(report: false);
        }, () => backend);
    }
}

public class SubtitleOffsetStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void AnOffset_OutlivesTheStore_AndZeroForgetsIt()
    {
        Directory.CreateDirectory(_folder);
        var now = DateTimeOffset.UnixEpoch;
        var store = new SubtitleOffsetStore(_folder);
        string english = SubtitleOffsetStore.TrackKey("eng", "English");
        store.Set("m2", english, TimeSpan.FromSeconds(-1.5), now);

        var again = new SubtitleOffsetStore(_folder);
        Assert.Equal(TimeSpan.FromSeconds(-1.5), again.Get("m2", english));
        Assert.Equal(TimeSpan.Zero, again.Get("m2", SubtitleOffsetStore.TrackKey("swe", "Svenska")));
        Assert.Equal(TimeSpan.Zero, again.Get("m3", english));

        again.Set("m2", english, TimeSpan.Zero, now);
        Assert.Equal(TimeSpan.Zero, new SubtitleOffsetStore(_folder).Get("m2", english));
        Assert.DoesNotContain("m2", File.ReadAllText(again.Path));
    }

    [Fact]
    public void PastTheLimit_TheLongestUnusedGoes()
    {
        Directory.CreateDirectory(_folder);
        var store = new SubtitleOffsetStore(_folder);
        var start = DateTimeOffset.UnixEpoch;
        for (int i = 0; i <= SubtitleOffsetStore.Limit; i++)
            store.Set($"m{i}", "|English", TimeSpan.FromSeconds(1), start.AddMinutes(i));

        var reread = new SubtitleOffsetStore(_folder);
        Assert.Equal(TimeSpan.Zero, reread.Get("m0", "|English"));
        Assert.Equal(TimeSpan.FromSeconds(1), reread.Get("m1", "|English"));
        Assert.Equal(TimeSpan.FromSeconds(1), reread.Get($"m{SubtitleOffsetStore.Limit}", "|English"));
    }
}
