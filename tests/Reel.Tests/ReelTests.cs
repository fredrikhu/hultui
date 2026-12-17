using System.Reflection;
using HultUI.Core.Events;
using HultUI.Core.Builders;
using HultUI.Core.Platform;
using HultUI.Headless;
using HultUI.Media;
using HultUI.Media.Testing;
using HultUI.Testing;
using Reel;
using Xunit;

namespace Reel.Tests;

/// <summary>
/// Reel hosted headless over a fake decoder: no window, no libmpv, no real files beyond
/// the empty ones these create. What is pinned here is the part that is Reel's rather than
/// the media layer's — the folder as a running order, where a file was left, and what the
/// window says when there is nothing to play.
/// </summary>
[Collection(Headless)]
public class ReelTests : IDisposable
{
    /// <summary>The collection of every test that hosts Reel headless: a session is the process's UI
    /// thread, so two at once would each find the other's elements touched from a foreign thread.</summary>
    internal const string Headless = "Reel headless";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "reel-tests", Guid.NewGuid().ToString("N"));

    public ReelTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>Creates an empty file of the given name and returns its path. Nothing here
    /// decodes anything, so the contents never matter.</summary>
    private string File_(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[64]);
        return path;
    }

    /// <param name="desktopApps">The Linux desktop the default-player offer reads; none by default, so
    /// no test depends on what this machine has installed.</param>
    private (HeadlessSession Session, ReelApp App, FakeMediaBackend Backend) Host(ReelSettings? settings = null,
        HeadlessOptions? options = null, Func<DesktopApps?>? desktopApps = null)
    {
        var session = HeadlessSession.Create(900, 600, options: options);
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        var app = new ReelApp(session.Application, session.Window.Window,
            settings ?? new ReelSettings(Path.Combine(_folder, "settings.json")),
            () => backend, desktopApps ?? (() => null));
        session.Application.SetRoot(app.Mount());
        session.PumpFrame();
        return (session, app, backend);
    }

    // ── Keys ─────────────────────────────────────────────────────────────

    /// <summary>The root's key handler asks for no frame for a modifier key on its own, nor for its
    /// auto-repeats: each drew a frame of the same pixels, a held Shift about 30 a second (plan 17
    /// round 15). Any other key still gets the frame an ordinary handler's key gets. Alt draws nothing
    /// either: the window redraws for its keyboard cues only when it shows a mnemonic (round 19).</summary>
    [Fact]
    public void ABareModifierDrawsNoFrame_AndAnyOtherKeyStillDoes()
    {
        var (session, _, _) = Host();
        using var _s = session;
        for (int i = 0; i < 100 && session.PumpFrame(); i++) { }
        Assert.False(session.PumpFrame(), "the window did not settle");

        foreach (var (key, mods) in new[] { (KeyCode.ShiftLeft, KeyModifiers.Shift), (KeyCode.CtrlLeft, KeyModifiers.Ctrl), (KeyCode.AltLeft, KeyModifiers.Alt) })
        {
            session.Window.KeyDown(key, mods);
            Assert.False(session.PumpFrame(), $"{key} drew a frame");
            session.Window.KeyDown(key, mods, repeat: true);
            Assert.False(session.PumpFrame(), $"{key}'s repeat drew a frame");
            session.Window.KeyUp(key);
            Assert.False(session.PumpFrame());
        }

        session.Window.PressKey(KeyCode.X);
        Assert.True(session.PumpFrame(), "a key the root heard drew no frame");
    }

    // ── The folder as a running order ────────────────────────────────────

    [Fact]
    public void OpeningOneEpisodeMakesTheFolderTheRunningOrder()
    {
        // Named as releases are, so the ordering has something to get wrong.
        File_("Show - 01.mkv");
        File_("Show - 02.mkv");
        var tenth = File_("Show - 10.mkv");
        File_("cover.jpg");                       // not playable, not in the order

        var (session, app, _) = Host();
        using var _s = session;
        app.Open(tenth);
        session.PumpFrames(2);

        Assert.Equal(3, app.Playlist!.Count);
        Assert.Equal(2, app.Playlist.Index);       // 01, 02, 10 — and 10 is last, not second
        Assert.Equal("3 of 3", app.Playlist.Position);
        Assert.EndsWith("Show - 10.mkv", app.CurrentFile);
    }

    [Fact]
    public void NextAndPreviousWalkTheFolderAndStopAtTheEnds()
    {
        var first = File_("a.mkv");
        File_("b.mkv");

        var (session, app, _) = Host();
        using var _s = session;
        app.Open(first);
        session.PumpFrames(2);

        Assert.True(app.Step(1));
        Assert.EndsWith("b.mkv", app.CurrentFile);
        // The end of a folder is the end of the evening, not a wrap to the first again.
        Assert.False(app.Step(1));
        Assert.EndsWith("b.mkv", app.CurrentFile);

        Assert.True(app.Step(-1));
        Assert.EndsWith("a.mkv", app.CurrentFile);
        Assert.False(app.Step(-1));
    }

    [Fact]
    public void AFileOnItsOwnIsAPlaylistOfOne()
    {
        var only = File_("lonely.mkv");

        var (session, app, _) = Host();
        using var _s = session;
        app.Open(only);
        session.PumpFrames(2);

        Assert.Equal(1, app.Playlist!.Count);
        Assert.Equal("", app.Playlist.Position);   // no "1 of 1" in the title
        Assert.False(app.Step(1));
    }

    // ── Where it was left ────────────────────────────────────────────────

    [Fact]
    public void TheWindowPlacementSurvivesARestart()
    {
        // Through the app's own source-generated context, which publishes AOT.
        var placement = new HultUI.Core.Platform.WindowPlacement(120, 80, 1280, 760, true);
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Data.WindowPlacement = placement;
        settings.Save();

        Assert.Equal(placement, new ReelSettings(Path.Combine(_folder, "settings.json")).Data.WindowPlacement);
    }

    [Fact]
    public void AFileResumesWhereItWasLeftAndAFinishedOneDoesNot()
    {
        var path = File_("film.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));

        settings.Remember(path, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));
        Assert.Equal(TimeSpan.FromMinutes(12), settings.ResumeFor(path));

        // Watched to the end: nothing to resume, or every finished film reopens in its
        // closing credits.
        settings.Remember(path, TimeSpan.FromMinutes(23.9), TimeSpan.FromMinutes(24));
        Assert.Null(settings.ResumeFor(path));

        // Barely started is not started.
        settings.Remember(path, TimeSpan.FromSeconds(4), TimeSpan.FromMinutes(24));
        Assert.Null(settings.ResumeFor(path));
    }

    [Fact]
    public void APathThatNowHoldsADifferentFileDoesNotResume()
    {
        var path = File_("episode.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Remember(path, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));

        // Same name, different encode: the size says so.
        File.WriteAllBytes(path, new byte[4096]);

        Assert.Null(settings.ResumeFor(path));
    }

    [Fact]
    public void PlayingSeeksToTheRememberedPointOnceTheFileHasLoaded()
    {
        var path = File_("film.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Remember(path, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));

        var (session, app, _) = Host(settings);
        using var _s = session;
        app.Open(path);
        // mpv cannot open at a position, so the seek waits for the load and then happens.
        session.PumpFrames(4);

        Assert.Equal(TimeSpan.FromMinutes(12), app.Player!.Position);
    }

    [Fact]
    public void OpeningWithoutResumeStartsAtTheBeginning()
    {
        var path = File_("film.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Remember(path, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));

        var (session, app, _) = Host(settings);
        using var _s = session;
        app.Open(path, resume: false);
        session.PumpFrames(4);

        Assert.Equal(TimeSpan.Zero, app.Player!.Position);
    }

    // ── Full screen ──────────────────────────────────────────────────────

    /// <summary>
    /// On Windows a toggle's first frame is drawn inside <c>SetFullscreen</c>: the custom frame's
    /// <c>SetWindowPos</c> sends the size inside the call, and a Windows-like headless window draws
    /// it there too. Reel told the overlay after the call, so that frame drew the old controls at
    /// the new size: "Full screen" on a picture that covered the display (plan 17 round 16). Told
    /// first, the frame inside the call offers the way out, and on the way out the way back in.
    /// </summary>
    [Fact]
    public void AFullScreenTogglesFirstFrame_ShowsTheNewGlyph()
    {
        var (session, app, _) = Host(options: new HeadlessOptions
        {
            Monitors = [HeadlessMonitors.Create("A", 0, 0, 1920, 1080, primary: true, taskBar: 40)],
            WindowsFrame = new(),
        });
        using var _s = session;
        app.Open(File_("film.mkv"));
        session.PumpFrames(4);
        var glyphs = new List<string>();
        typeof(HultUI.Window).GetEvent("FrameRendered", BindingFlags.NonPublic | BindingFlags.Instance)!
            .AddMethod!.Invoke(session.Window.Window,
                [new Action(() => glyphs.Add(session.Window.FindByAutomationId("video-fullscreen")?.Name ?? "(none)"))]);

        session.Window.FindByAutomationId("video-fullscreen")!.Click();
        var inside = glyphs.ToList();
        session.PumpFrames(3);
        Assert.True(session.Window.Window.IsFullscreen);
        Assert.Equal(["Exit full screen"], inside);
        Assert.Equal("Exit full screen", glyphs[^1]);

        glyphs.Clear();
        session.Window.FindByAutomationId("video-fullscreen")!.Click();
        inside = glyphs.ToList();
        session.PumpFrames(3);
        Assert.False(session.Window.Window.IsFullscreen);
        Assert.Equal(["Full screen"], inside);
        Assert.Equal("Full screen", glyphs[^1]);
    }

    // ── While it plays ───────────────────────────────────────────────────

    /// <summary>
    /// Plays under the application's own loop (<see cref="HeadlessSession.RunLoop"/>) for
    /// <paramref name="seconds"/> of virtual time with nothing touched: the backend posts its
    /// position every 100 ms, as mpv does, with the frames that fall due. <paramref name="eachPass"/>
    /// runs once per pass of the loop.
    /// </summary>
    private static void PlayQuietly(HeadlessSession session, FakeMediaBackend backend, double seconds,
        Action? eachPass = null)
    {
        long end = session.Time.GetTimestamp() + TimeSpan.FromSeconds(seconds).Ticks;
        session.RunLoop(() =>
            {
                eachPass?.Invoke();
                return session.Time.GetTimestamp() >= end;
            },
            eventEvery: TimeSpan.FromMilliseconds(100),
            onEvent: () => HultUI.Application.InvokeOnMainThread(() => backend.Advance(TimeSpan.FromMilliseconds(100))),
            limit: TimeSpan.FromSeconds(seconds + 5));
    }

    /// <summary>
    /// The resume point is written every fifteen seconds of playing, so a crash or a power cut
    /// costs seconds rather than the evening. It was written from the app's build, which during
    /// quiet playback hardly runs (the transport bar is a component of its own): from Reel's
    /// first version until 2026-10-11 a film that simply played was saved only when it was
    /// closed, changed or finished.
    /// </summary>
    [Fact]
    public void WhilePlaying_TheResumePointIsWrittenEveryFifteenSeconds_WithoutRebuildingTheApp()
    {
        var path = File_("film.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Remember(path, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));

        var (session, app, backend) = Host(settings);
        using var _s = session;
        app.Open(path);
        session.PumpFrames(4);
        PlayQuietly(session, backend, 4);                 // the bar has gone
        int builds = app.Builds;

        var saves = new List<(double At, double Position)>();
        double? last = settings.Data.Resume.Single().Position;
        long start = session.Time.GetTimestamp();
        PlayQuietly(session, backend, 61, () =>
        {
            double now = settings.Data.Resume.Single().Position;
            if (now == last) return;
            last = now;
            saves.Add((session.Time.GetElapsedTime(start).TotalSeconds, now));
        });

        // 4 s into the film when the minute began: saves at 15, 30, 45 and 60 s of playing.
        Assert.Equal(4, saves.Count);
        for (int i = 1; i < saves.Count; i++)
        {
            Assert.InRange(saves[i].At - saves[i - 1].At, 15.0, 15.2);
            Assert.InRange(saves[i].Position - saves[i - 1].Position, 15.0, 15.2);
        }
        Assert.InRange(settings.ResumeFor(path)!.Value.TotalSeconds, 12 * 60 + 59, 12 * 60 + 61);
        Assert.Equal(builds, app.Builds);
    }

    /// <summary>
    /// mpv loads a file after it opens: the length, the tracks and the chapter marks arrive a
    /// moment later, with nothing else happening. Everything that waits for them happens then —
    /// the resume seek, the remembered audio language, the marks on the scrubber.
    /// </summary>
    [Fact]
    public void WhatWaitsForTheLoadHappensWhenTheLoadComes()
    {
        var path = File_("film.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Remember(path, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));
        settings.Data.PreferredAudioLanguage = "eng";

        var (session, app, backend) = Host(settings);
        using var _s = session;
        backend.HoldOpening = true;
        backend.AudioTracks.Add(new MediaTrack(1, "Japanese", "jpn"));
        backend.AudioTracks.Add(new MediaTrack(2, "English", "eng"));
        Chapters(backend, 0, 10, 20);

        app.Open(path);
        session.PumpFrames(4);
        Assert.Equal(PlaybackState.Opening, app.Player!.State);
        Assert.DoesNotContain(backend.Calls, c => c.StartsWith("Seek(", StringComparison.Ordinal));

        backend.FinishOpening();
        session.PumpFrames(2);

        Assert.Equal(PlaybackState.Playing, app.Player.State);
        Assert.Equal(TimeSpan.FromMinutes(12), app.Player.Position);
        Assert.Equal(2, app.Player.SelectedAudioTrack);
        Assert.Equal(3, app.VideoPlayer!.ChapterMarks.Count);
    }

    /// <summary>The end of a file is saved as finished (no resume point: it would reopen in its
    /// closing credits) and the folder rolls on to the next one, with nobody pressing anything.</summary>
    [Fact]
    public void AtTheEndOfAFileItIsForgottenAndTheNextOnePlays()
    {
        var first = File_("Show - 01.mkv");
        File_("Show - 02.mkv");
        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Remember(first, TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(24));

        var (session, app, backend) = Host(settings);
        using var _s = session;
        app.Open(first);
        session.PumpFrames(4);

        backend.Advance(TimeSpan.FromMinutes(30));         // past the end
        session.PumpFrames(4);

        Assert.EndsWith("Show - 02.mkv", app.CurrentFile);
        Assert.Null(settings.ResumeFor(first));
        Assert.True(app.Player!.IsPlaying);
        Assert.Contains(backend.Calls, c => c.StartsWith("Open(", StringComparison.Ordinal) && c.Contains("Show - 02.mkv", StringComparison.Ordinal));
    }

    /// <summary>
    /// The volume and mute the overlay's keys set are what the next file opens with, and the
    /// window remembers them on close. Setting them costs the app no rebuild: the player
    /// rebuilds itself, and the app only notes the value.
    /// </summary>
    [Fact]
    public void TheVolumeYouLeaveIsTheOneTheNextFileOpensWith()
    {
        var first = File_("Show - 01.mkv");
        File_("Show - 02.mkv");

        var (session, app, _) = Host();
        using var _s = session;
        app.Open(first);
        session.PumpFrames(4);
        int builds = app.Builds;

        app.Player!.Volume = 0.4f;
        app.Player.Muted = true;
        session.PumpFrames(2);

        Assert.Equal(0.4f, app.Settings.Data.Volume);
        Assert.True(app.Settings.Data.Muted);
        Assert.Equal(builds, app.Builds);

        Assert.True(app.Step(1));
        session.PumpFrames(2);
        Assert.Equal(0.4f, app.Player!.Volume);
        Assert.True(app.Player.Muted);
    }

    // ── The chapters the file carries ────────────────────────────────────

    [Fact]
    public void TheContainersChapterMarksReachTheScrubber()
    {
        var path = File_("film.mkv");
        var session = HeadlessSession.Create(900, 600);
        using var _s = session;
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        backend.Chapters.Add(new MediaChapterMark(TimeSpan.Zero, "Opening"));
        backend.Chapters.Add(new MediaChapterMark(TimeSpan.FromMinutes(2), "Titles"));
        backend.Chapters.Add(new MediaChapterMark(TimeSpan.FromMinutes(22), "Ending"));

        var app = new ReelApp(session.Application, session.Window.Window,
            new ReelSettings(Path.Combine(_folder, "settings.json")), () => backend, () => null);
        session.Application.SetRoot(app.Mount());
        app.Open(path);
        session.PumpFrames(4);

        Assert.Equal(3, app.Player!.Chapters.Count);
        Assert.Equal(3, app.VideoPlayer!.ChapterMarks.Count);
        Assert.Equal(TimeSpan.FromMinutes(2), app.VideoPlayer.ChapterMarks[1]);
    }

    // ── With nothing open ────────────────────────────────────────────────

    [Fact]
    public void AnEmptyWindowInvitesAFileRatherThanLookingBroken()
    {
        var (session, _, _) = Host();
        using var _s = session;

        var dump = session.Window.DumpAccessibilityTree();
        Assert.Contains("Nothing open", dump, StringComparison.Ordinal);
        Assert.Contains("Ctrl+O", dump, StringComparison.Ordinal);
        Assert.NotNull(session.Window.FindByAutomationId("reel-open"));
    }

    [Fact]
    public void AMissingFileIsSaidPlainlyAndLeavesThePlayerAlone()
    {
        var (session, app, _) = Host();
        using var _s = session;

        app.Open(Path.Combine(_folder, "not-here.mkv"));
        session.PumpFrames(2);

        Assert.Null(app.CurrentFile);
        Assert.Contains("not-here.mkv", session.Window.DumpAccessibilityTree(), StringComparison.Ordinal);
    }

    [Fact]
    public void AMachineWithNoDecoderSaysSoInsteadOfRefusingToStart()
    {
        var session = HeadlessSession.Create(900, 600);
        using var _s = session;
        var app = new ReelApp(session.Application, session.Window.Window,
            new ReelSettings(Path.Combine(_folder, "settings.json")), backends: null, desktopApps: () => null);
        session.Application.SetRoot(app.Mount());
        session.PumpFrames(2);

        Assert.Contains("No libmpv found", session.Window.DumpAccessibilityTree(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The open dialog's filters, against the format <see cref="FileDialogFilter"/> documents:
    /// bare extensions separated by semicolons. Reel shipped with the Windows common-dialog
    /// shape instead ("*.mkv;*.mp4"), and SDL answers a pattern it cannot parse with a null
    /// file list — which the platform layer resolves to "no path chosen", the same as a
    /// cancel. Ctrl+O did nothing, said nothing, and logged nothing.
    /// </summary>
    [Fact]
    public void TheOpenDialogsFiltersAreBareExtensions()
    {
        var filters = (FileDialogFilter[])typeof(ReelApp)
            .GetField("Filters", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;

        var videos = Assert.Single(filters, f => f.Label == "Video files");
        var patterns = videos.Pattern.Split(';');

        Assert.DoesNotContain(patterns, p => p.Contains('.') || p.Contains('*'));
        // Every format the playlist walks is a format the dialog offers, or the two
        // disagree about what Reel plays.
        Assert.Equal(
            Playlist.Extensions.Select(e => e.TrimStart('.')).Order(),
            patterns.Order());

        // "*" is the one pattern that is allowed to be a glob, and it means everything.
        Assert.Equal("*", Assert.Single(filters, f => f.Label == "All files").Pattern);
    }

    // ── Track memory ─────────────────────────────────────────────────────

    /// <summary>
    /// The point of remembering by language: episode two of a dual-audio release opens on
    /// the dub the viewer chose during episode one, without being asked again.
    /// </summary>
    [Fact]
    public void TheAudioTrackYouPickIsTheOneTheNextFileOpensWith()
    {
        var first = File_("Show - 01.mkv");
        File_("Show - 02.mkv");

        var (session, app, backend) = Host();
        using var _s = session;
        backend.AudioTracks.Add(new MediaTrack(1, "Japanese", "jpn"));
        backend.AudioTracks.Add(new MediaTrack(2, "English", "eng"));

        app.Open(first);
        session.PumpFrames(4);

        // The file opens on its own default; the viewer switches, as the overlay's audio
        // menu does — straight to the player.
        Assert.Equal(1, app.Player!.SelectedAudioTrack);
        app.Player!.SelectAudioTrack(2);
        session.PumpFrames(4);

        Assert.True(app.Step(1));
        session.PumpFrames(4);

        Assert.EndsWith("Show - 02.mkv", app.CurrentFile);
        Assert.Equal(2, app.Player!.SelectedAudioTrack);
        Assert.Equal("eng", app.Settings.Data.PreferredAudioLanguage);
    }

    /// <summary>Turning subtitles off is a preference too, and the one most easily undone by
    /// a player that re-reads the file's default every time.</summary>
    [Fact]
    public void SubtitlesSwitchedOffStayOff()
    {
        var first = File_("Show - 01.mkv");
        File_("Show - 02.mkv");

        var (session, app, backend) = Host();
        using var _s = session;
        backend.AudioTracks.Add(new MediaTrack(1, "English", "eng"));
        backend.SubtitleTracks.Add(new MediaTrack(5, "English", "eng"));

        app.Open(first);
        session.PumpFrames(4);

        app.Player!.SelectSubtitleTrack(5);        // on…
        session.PumpFrames(4);
        app.Player!.SelectSubtitleTrack(null);     // …and off again
        session.PumpFrames(4);

        Assert.False(app.Settings.Data.SubtitlesOn);
        Assert.Equal("eng", app.Settings.Data.PreferredSubtitleLanguage);

        Assert.True(app.Step(1));
        session.PumpFrames(4);
        Assert.Null(app.Player!.SelectedSubtitleTrack);
    }

    /// <summary>
    /// The remembering is one-way. A file with no track in the preferred language must not
    /// quietly rewrite the preference to whatever it happened to open with, or one
    /// Japanese-only extra would undo an evening of English.
    /// </summary>
    [Fact]
    public void AFileWithoutThePreferredLanguageDoesNotOverwriteIt()
    {
        var only = File_("Extra.mkv");

        var settings = new ReelSettings(Path.Combine(_folder, "settings.json"));
        settings.Data.PreferredAudioLanguage = "eng";

        var (session, app, backend) = Host(settings);
        using var _s = session;
        backend.AudioTracks.Add(new MediaTrack(1, "Japanese", "jpn"));

        app.Open(only);
        session.PumpFrames(6);

        Assert.Equal(1, app.Player!.SelectedAudioTrack);          // nothing else to play
        Assert.Equal("eng", app.Settings.Data.PreferredAudioLanguage);
    }

    // ── Chapters ─────────────────────────────────────────────────────────

    private static void Chapters(FakeMediaBackend backend, params int[] startMinutes)
    {
        for (int i = 0; i < startMinutes.Length; i++)
            backend.Chapters.Add(new MediaChapterMark(TimeSpan.FromMinutes(startMinutes[i]),
                i == 0 ? "Opening" : null));
    }

    /// <summary>
    /// The Page keys walk chapters inside a chaptered file. Before this they walked files,
    /// which on a ripped disc meant there was no way to reach a mark at all.
    /// </summary>
    [Fact]
    public void ThePageKeysStepChaptersInsideAChapteredFile()
    {
        var first = File_("Film.mkv");
        var (session, app, backend) = Host();
        using var _s = session;
        Chapters(backend, 0, 10, 20);

        app.Open(first);
        session.PumpFrames(4);

        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrames(2);
        Assert.Equal(TimeSpan.FromMinutes(10), app.Player!.Position);

        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrames(2);
        Assert.Equal(TimeSpan.FromMinutes(20), app.Player!.Position);
    }

    /// <summary>Back from inside a chapter restarts it; back again leaves it. The rule every
    /// CD player has followed since 1982, and the reason two presses reach the one before.</summary>
    [Fact]
    public void BackRestartsTheChapterBeforeItLeavesIt()
    {
        var first = File_("Film.mkv");
        var (session, app, backend) = Host();
        using var _s = session;
        Chapters(backend, 0, 10, 20);

        app.Open(first);
        session.PumpFrames(4);
        app.Player!.Seek(TimeSpan.FromMinutes(12));       // a minute or two into chapter two
        session.PumpFrames(2);

        session.Window.PressKey(KeyCode.PageUp);
        session.PumpFrames(2);
        Assert.Equal(TimeSpan.FromMinutes(10), app.Player!.Position);

        session.Window.PressKey(KeyCode.PageUp);
        session.PumpFrames(2);
        Assert.Equal(TimeSpan.Zero, app.Player!.Position);
    }

    /// <summary>A file with no marks is the common case, and the Page keys have to go on
    /// meaning what they meant before: the next file.</summary>
    [Fact]
    public void WithoutChaptersThePageKeysStillWalkTheFolder()
    {
        var first = File_("Show - 01.mkv");
        File_("Show - 02.mkv");

        var (session, app, _) = Host();
        using var _s = session;
        app.Open(first);
        session.PumpFrames(4);

        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrames(4);
        Assert.EndsWith("Show - 02.mkv", app.CurrentFile);
    }

    /// <summary>Past the last chapter, the Page key rolls on to the next file rather than
    /// doing nothing — one key for the whole evening.</summary>
    [Fact]
    public void PastTheLastChapterThePageKeyGoesToTheNextFile()
    {
        var first = File_("Show - 01.mkv");
        File_("Show - 02.mkv");

        var (session, app, backend) = Host();
        using var _s = session;
        Chapters(backend, 0, 10);

        app.Open(first);
        session.PumpFrames(4);
        app.Player!.Seek(TimeSpan.FromMinutes(15));       // inside the last chapter
        session.PumpFrames(2);

        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrames(4);
        Assert.EndsWith("Show - 02.mkv", app.CurrentFile);
    }

    /// <summary>C opens the list, and a mark the container did not name is still called
    /// something. Escape closes it before it does anything else.</summary>
    [Fact]
    public void TheChapterPanelNamesEveryMarkAndClosesOnEscape()
    {
        var first = File_("Film.mkv");
        var (session, app, backend) = Host();
        using var _s = session;
        Chapters(backend, 0, 10, 20);

        app.Open(first);
        session.PumpFrames(4);

        session.Window.PressKey(KeyCode.C);
        session.PumpFrames(2);
        Assert.True(app.ChaptersOpen);

        var tree = session.Window.DumpAccessibilityTree();
        Assert.Contains("Opening", tree, StringComparison.Ordinal);
        Assert.Contains("Chapter 2", tree, StringComparison.Ordinal);   // unnamed in the file
        Assert.Contains("Chapter 3", tree, StringComparison.Ordinal);

        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(2);
        Assert.False(app.ChaptersOpen);
    }

    /// <summary>
    /// The panel marks the chapter playing now and follows the playhead, rebuilding the app
    /// only when the playhead crosses into another chapter. It read the position in the app's
    /// build, so while it was open every position report (ten a second) rebuilt the whole app.
    /// </summary>
    [Fact]
    public void TheChapterPanelFollowsThePlayhead_RebuildingOnlyWhenTheChapterChanges()
    {
        var first = File_("Film.mkv");
        var (session, app, backend) = Host();
        using var _s = session;
        Chapters(backend, 0, 10, 20);

        app.Open(first);
        session.PumpFrames(4);
        session.Window.PressKey(KeyCode.C);
        session.PumpFrames(2);
        Assert.NotNull(session.Window.FindByRole(HultUI.Core.Accessibility.AccessibilityRole.Button, "Opening, playing now"));
        int builds = app.Builds;

        // Eighteen reports inside the first chapter.
        for (int s = 30; s < 600; s += 32)
        {
            backend.Raise(new BackendEvent.PositionChanged(TimeSpan.FromSeconds(s)));
            session.PumpFrame();
        }
        Assert.Equal(builds, app.Builds);

        backend.Raise(new BackendEvent.PositionChanged(TimeSpan.FromMinutes(10.5)));
        session.PumpFrame();
        Assert.Equal(builds + 1, app.Builds);
        Assert.NotNull(session.Window.FindByRole(HultUI.Core.Accessibility.AccessibilityRole.Button, "Chapter 2, playing now"));
        Assert.Null(session.Window.FindByRole(HultUI.Core.Accessibility.AccessibilityRole.Button, "Opening, playing now"));
    }

    /// <summary>Clicking a row seeks there and puts the panel away.</summary>
    [Fact]
    public void ClickingAChapterSeeksToItAndClosesThePanel()
    {
        var first = File_("Film.mkv");
        var (session, app, backend) = Host();
        using var _s = session;
        Chapters(backend, 0, 10, 20);

        app.Open(first);
        session.PumpFrames(4);
        app.ToggleChapters();
        session.PumpFrames(2);

        session.Window.FindByAutomationId("chapter-2")!.Click();
        session.PumpFrames(2);

        Assert.Equal(TimeSpan.FromMinutes(20), app.Player!.Position);
        Assert.False(app.ChaptersOpen);
    }

    /// <summary>A file with no chapters has no panel to open, so C is not a key that does
    /// nothing visible — it is a key the app leaves alone.</summary>
    [Fact]
    public void WithoutChaptersThereIsNoPanel()
    {
        var first = File_("Film.mkv");
        var (session, app, _) = Host();
        using var _s = session;

        app.Open(first);
        session.PumpFrames(4);
        app.ToggleChapters();
        session.PumpFrames(2);

        Assert.False(app.ChaptersOpen);
        Assert.Null(session.Window.FindByAutomationId("chapters"));
    }

    // ── Scrubber stills ──────────────────────────────────────────────────

    /// <summary>Stills made one at a time as the test lets them through, as Reel's background
    /// decoder makes them: each the same small PNG.</summary>
    private sealed class HeldStills : IScrubFrameSource
    {
        private readonly SemaphoreSlim _let = new(0);
        private static readonly byte[] Png = MakePng();
        private int _made;

        public int Made => Volatile.Read(ref _made);
        public void Let(int count) => _let.Release(count);
        public Task<bool> OpenAsync(string path, CancellationToken cancellationToken) => Task.FromResult(true);

        public async Task<byte[]?> GrabAsync(TimeSpan position, CancellationToken cancellationToken)
        {
            await _let.WaitAsync(cancellationToken).ConfigureAwait(false);
            Interlocked.Increment(ref _made);
            return Png;
        }

        public void Dispose() { }

        private static byte[] MakePng()
        {
            using var bitmap = new SkiaSharp.SKBitmap(64, 36);
            bitmap.Erase(new SkiaSharp.SKColor(200, 80, 40));
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }
    }

    /// <summary>The time the scrubber's preview card reads, or null with no card.</summary>
    private static string? CardTime(HeadlessSession session) =>
        session.Window.FindByAutomationId("video-preview-card")?.Element.Children
            .OfType<HultUI.Core.Elements.TextElement>().FirstOrDefault()?.Content;

    /// <summary>Rests the pointer halfway along the scrubber: 12:00 of the 24-minute film.</summary>
    private static void RestOnTheScrubber(HeadlessSession session)
    {
        var track = session.Window.FindByAutomationId("video-seek")!.Element.Layout.AbsoluteContentBox;
        session.Window.MoveMouse(track.X + track.Width / 2f, track.Y + track.Height / 2f);
        session.PumpFrames(2);
    }

    [Fact]
    public void TheNextFileInTheFolderHasScrubberStillsToo()
    {
        // Each file gets a player of its own; the stills used to be handed to the first one only,
        // so from the second file in a folder on, the scrubber had no preview.
        var first = File_("a.mkv");
        File_("b.mkv");
        var (session, app, _) = Host();
        using var _s = session;
        var stills = new HeldStills();
        app.ScrubFrameSource = () => stills;
        app.Open(first);
        session.PumpFrames(4);
        Assert.True(app.Step(1));
        session.PumpFrames(4);
        app.Player!.Pause();                  // the bar stays up while paused
        session.PumpFrames(2);

        stills.Let(120);
        session.PumpUntil(() => app.VideoPlayer!.PreviewFrame?.Invoke(TimeSpan.FromMinutes(12))?.Time
            == TimeSpan.FromMinutes(12), TimeSpan.FromSeconds(10));
        RestOnTheScrubber(session);

        Assert.EndsWith("b.mkv", app.CurrentFile);
        Assert.Equal("12:00", CardTime(session));
    }

    [Fact]
    public void AStillLandingUnderAPointerRestingOnTheScrubber_ShowsAtOnce_AndRebuildsNothingElse()
    {
        // A still used to rebuild the whole app as it landed, which never rebuilt the player that
        // shows the card: 120 app builds a file for nothing, and a pointer resting on the
        // scrubber saw a new still only when it next moved. The player now asks again itself.
        var path = File_("film.mkv");
        var (session, app, _) = Host();
        using var _s = session;
        var stills = new HeldStills();
        app.ScrubFrameSource = () => stills;
        app.Open(path);
        session.PumpFrames(4);
        app.Player!.Pause();                  // the bar stays up while paused
        session.PumpFrames(2);
        RestOnTheScrubber(session);
        Assert.Null(CardTime(session));       // no still yet: no card
        int builds = app.Builds;

        // The first three (0:00, 0:12, 0:24): the card comes with the nearest to 12:00.
        stills.Let(3);
        session.PumpUntil(() => CardTime(session) == "0:24", TimeSpan.FromSeconds(10));

        // The one for 12:00 itself: the card on screen takes it, the pointer never having moved.
        stills.Let(58);
        session.PumpUntil(() => CardTime(session) == "12:00", TimeSpan.FromSeconds(10));

        // And the rest of the file: 120 stills, not one build of the app.
        stills.Let(59);
        session.PumpUntil(() => app.VideoPlayer!.PreviewFrame?.Invoke(TimeSpan.FromMinutes(24))?.Time
            == TimeSpan.FromSeconds(119 * 12), TimeSpan.FromSeconds(10));
        session.PumpFrames(3);
        Assert.Equal(120, stills.Made);
        Assert.Equal(builds, app.Builds);
        Assert.Equal("12:00", CardTime(session));
    }

    /// <summary>Every still at once: the same 704 × 396 PNG, wider than any card, so what the stills
    /// come out as is the width Reel asked for.</summary>
    private sealed class WideStills : IScrubFrameSource
    {
        private static readonly byte[] Png = MakePng();
        public Task<bool> OpenAsync(string path, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<byte[]?> GrabAsync(TimeSpan position, CancellationToken cancellationToken) => Task.FromResult<byte[]?>(Png);
        public void Dispose() { }

        private static byte[] MakePng()
        {
            using var bitmap = new SkiaSharp.SKBitmap(704, 396);
            bitmap.Erase(new SkiaSharp.SKColor(40, 80, 200));
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }
    }

    /// <summary>The width of the still the card would draw for that time, or 0 with none.</summary>
    private static int StillWidthAt(ReelApp app, TimeSpan time) =>
        (int)(app.VideoPlayer!.PreviewFrame?.Invoke(time)?.Image.IntrinsicSize.Width ?? 0);

    /// <summary>
    /// Reel asks for stills at the card's width in the window's pixels, 176 points times the display
    /// scale: 176 at 100 %, 352 at 200 %. It used to ask 352 everywhere, four times the pixels a
    /// display at 100 % draws (33 MB for a film's 120 stills where 8 MB does). A move to a display at
    /// a larger scale arrives as a resize; the stills are made again at the new width, so the card
    /// stays sharp there.
    /// </summary>
    [Fact]
    public void StillsAreMadeAtTheCardsWidthInTheWindowsPixels_AndAgainAtALargerScale()
    {
        var path = File_("film.mkv");
        var (session, app, _) = Host();
        using var _s = session;
        app.ScrubFrameSource = () => new WideStills();
        app.Open(path);
        session.PumpFrames(4);
        session.PumpUntil(() => app.Previews is { } p && p.Count > 0 && p.Ready == p.Count, TimeSpan.FromSeconds(10));

        Assert.Equal(1f, session.Window.Window.DisplayScale);
        Assert.Equal(176, app.Previews!.StillWidth);
        Assert.Equal(176, StillWidthAt(app, TimeSpan.FromMinutes(12)));
        Assert.Equal(176, StillWidthAt(app, TimeSpan.FromMinutes(24)));

        session.Window.SetScale(2f);              // as a move to a display at 200 % arrives
        session.PumpFrames(2);
        Assert.Equal(352, app.Previews.StillWidth);
        session.PumpUntil(() => StillWidthAt(app, TimeSpan.FromMinutes(24)) == 352, TimeSpan.FromSeconds(10));
        Assert.Equal(352, StillWidthAt(app, TimeSpan.FromMinutes(12)));
    }

    /// <summary>
    /// The card is its still and its time inside its padding, and no taller, at 150 % and 200 %. The
    /// still is made at the window's pixels, 264 × 148 or 352 × 198 for the card's 176, and the card
    /// took the still's pixel height for the picture's (148 or 198 for about 99), drawing empty scrim
    /// above and below it, with the time pushed down under that (plan 17 round 22).
    /// </summary>
    [Theory]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void TheCardIsItsStillAndItsTime_AtAScaleAbove100(float scale)
    {
        var path = File_("film.mkv");
        var (session, app, _) = Host();
        using var _s = session;
        app.ScrubFrameSource = () => new WideStills();
        session.Window.SetScale(scale);
        session.PumpFrames(2);
        app.Open(path);
        session.PumpFrames(4);
        app.Player!.Pause();                  // the bar stays up while paused
        session.PumpFrames(2);
        session.PumpUntil(() => StillWidthAt(app, TimeSpan.FromMinutes(12)) == (int)(176 * scale), TimeSpan.FromSeconds(10));
        RestOnTheScrubber(session);

        var card = session.Window.FindByAutomationId("video-preview-card")!.Element;
        var image = card.Children.OfType<HultUI.Core.Elements.ImageElement>().Single();
        var picture = LayoutProbe.Painted(image);
        var time = LayoutProbe.Painted(card.Children.OfType<HultUI.Core.Elements.TextElement>().Single());
        var box = LayoutProbe.Painted(card);
        // The still's own shape at the card's width: whole pixels make 264 × 148 a hair wider than 16:9.
        var still = image.Source!.IntrinsicSize;
        Assert.Equal(176 * scale, still.Width, 0.01f);
        Assert.Equal(176f, picture.Width, 0.01f);
        Assert.Equal(176f * still.Height / still.Width, picture.Height, 0.01f);
        Assert.InRange(picture.Height, 98.5f, 99.01f);
        // Padding 4, the picture, a gap of 2, the time, padding 4: nothing above, between or below.
        Assert.Equal(box.Y + 4f, picture.Y, 0.01f);
        Assert.Equal(picture.Bottom + 2f, time.Y, 0.01f);
        Assert.Equal(time.Bottom + 4f, box.Bottom, 0.01f);
    }

    /// <summary>
    /// The card over the scrubber draws a still mpv made from the file, the clip's colour at the
    /// still's time. mpv used to write each still as a PNG, which the trimmed libmpv cannot do (it
    /// has no image encoders), so in the real app the card never came at all.
    /// </summary>
    [MpvFact]
    public void TheCardDrawsAStillMpvMadeFromTheFile()
    {
        var path = ColourClip.Write(Path.Combine(_folder, "film.y4m"), seconds: 8);
        var (session, app, backend) = Host();
        using var _s = session;
        backend.Duration = TimeSpan.FromSeconds(7);     // stills at 0, 2, 4 and 6 s
        try
        {
            app.Open(path);
            session.PumpFrames(4);
            app.Player!.Pause();                  // the bar stays up while paused
            session.PumpFrames(2);
            session.PumpUntil(() => app.VideoPlayer!.PreviewFrame?.Invoke(TimeSpan.FromSeconds(6))?.Time
                == TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(20));
            RestOnTheScrubber(session);           // 3.5 s, whose nearest still is the one for 4 s

            Assert.Equal("0:04", CardTime(session));
            var picture = session.Window.FindByAutomationId("video-preview-card")!.Element.Children
                .OfType<HultUI.Core.Elements.ImageElement>().Single();
            var box = picture.Layout.AbsoluteContentBox;
            using var frame = session.Window.CapturePixels();
            float scale = frame.Width / 900f;
            var colour = frame.PeekPixels().GetPixelColor((int)((box.X + box.Width / 2) * scale), (int)((box.Y + box.Height / 2) * scale));
            var got = (colour.Red, colour.Green, colour.Blue);
            var want = ColourClip.At(TimeSpan.FromSeconds(4));
            Assert.True(ColourClip.Near(want, got), $"the card drew {got}, not the clip's {want} at 0:04");
        }
        finally
        {
            app.Dispose();                        // the stills' mpv lets go of the file
            for (var deadline = DateTime.UtcNow.AddSeconds(10); IsOpen(path) && DateTime.UtcNow < deadline;)
                Thread.Sleep(10);
        }
    }

    private static bool IsOpen(string path)
    {
        try
        {
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
    }
}

/// <summary>A fact that skips, visibly, when libmpv cannot be loaded on this machine.</summary>
public sealed class MpvFactAttribute : FactAttribute
{
    public MpvFactAttribute()
    {
        if (!HultUI.Media.Mpv.MpvFrameSource.IsAvailable)
            Skip = "libmpv not found: point HULTUI_MPV_PATH at it.";
    }
}
