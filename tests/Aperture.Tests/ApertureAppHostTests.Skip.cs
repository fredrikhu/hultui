using Aperture.Core;
using Aperture.Core.Testing;
using HultUI.Core.Events;
using HultUI.Headless;
using HultUI.Media;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>Skipping the intro, the recap and the credits (ApertureApp.Skip.cs).</summary>
public sealed partial class ApertureAppHostTests
{
    private static TimeSpan At(int minutes, int seconds = 0) => new(0, minutes, seconds);

    /// <summary>e1, 24 minutes, with an intro at 1:00–2:30 and credits from 22:00 to its end, by its chapters.</summary>
    private static FakeMediaLibrary LibraryWithAnIntro()
    {
        var library = Library();
        library.Update(library.Item("e1")! with
        {
            Chapters =
            [
                new MediaChapter(TimeSpan.Zero, "Prologue", null), new MediaChapter(At(1), "Opening", null),
                new MediaChapter(At(2, 30), "Part A", null), new MediaChapter(At(22), "Ending", null),
            ],
        });
        return library;
    }

    /// <summary>Hosts <paramref name="library"/> with e1 playing from <paramref name="from"/>, its segments read
    /// and the player's bar gone.</summary>
    private static void Skipping(FakeMediaLibrary library, TimeSpan from,
        Action<HeadlessSession, ApertureApp, FakeMediaBackend> body, Action<ApertureSettingsData>? settings = null,
        bool dpad = false, string id = "e1", int minutes = 24)
    {
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(minutes) };
        Host(library, (session, app) =>
        {
            settings?.Invoke(app.Settings.Data);
            app.Play(library.Item(id)!, from);
            PumpUntil(session, () => library.SegmentAsks.Contains(id) || settings is not null, "the segments to be asked for");
            PumpAWhile(session);
            PlayQuietly(session, backend, 4);
            body(session, app, backend);
        }, () => backend, width: 960, height: 600, dpad: dpad);
    }

    private static HeadlessElement? SkipButton(HeadlessSession session) => session.Window.FindByAutomationId("player-skip");

    [Fact]
    public void AnIntro_OffersToBeSkipped_AndTheButtonGoesByItself()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            Assert.Null(SkipButton(session));
            PlayQuietly(session, backend, 7);
            Assert.Equal(SegmentKind.Intro, app.SkipOffer?.Kind);
            Assert.Equal("Skip intro", SkipButton(session)?.Element.AccessibleName);

            PlayQuietly(session, backend, ApertureApp.SkipOfferTime.TotalSeconds);
            Assert.Null(SkipButton(session));
            Assert.NotNull(app.SkipOffer);   // S still does it

            session.Window.MoveMouse(400, 200);
            session.Window.MoveMouse(420, 220);
            session.PumpFrames(4);
            Assert.NotNull(SkipButton(session));   // with the bar
        });
    }

    [Fact]
    public void TheButton_GoesToTheIntrosEnd()
    {
        Skipping(LibraryWithAnIntro(), At(0, 58), (session, app, backend) =>
        {
            SkipButton(session)!.Click();
            session.PumpFrames(4);
            Assert.Contains("Seek(00:02:30.000, precise)", backend.Calls);
            Assert.Null(SkipButton(session));
            Assert.Null(app.SkipOffer);
            Assert.Equal("video-player", FocusedId(session));
        });
    }

    /// <summary>mpv can report where it was for a moment after a seek. That is not the film back in its intro;
    /// someone who seeks back later is.</summary>
    [Fact]
    public void ALateReportFromBeforeTheSkip_DoesNotBringTheButtonBack()
    {
        Skipping(LibraryWithAnIntro(), At(0, 58), (session, app, backend) =>
        {
            SkipButton(session)!.Click();
            session.PumpFrames(4);
            backend.Raise(new BackendEvent.PositionChanged(At(1, 3)));
            session.PumpFrames(4);
            Assert.Null(app.SkipOffer);
            Assert.Null(SkipButton(session));

            PlayQuietly(session, backend, 4);
            app.Player!.Seek(At(1, 3));
            session.PumpFrames(4);
            Assert.NotNull(SkipButton(session));
        });
    }

    /// <summary>The card over the credits does not start another film while this one is paused.</summary>
    [Fact]
    public void PausedOverTheCredits_TheCountdownWaits()
    {
        Skipping(LibraryWithAnIntro(), At(21, 57), (session, app, backend) =>
        {
            PumpUntil(session, () => app.UpNextItem is not null, "the card");
            app.Player!.Pause();
            session.PumpFrames(2);
            int left = app.UpNextSecondsLeft;
            // The countdown runs on the real clock, for as long as would take two or three seconds off it.
            var until = DateTime.UtcNow.AddSeconds(2.5);
            while (DateTime.UtcNow < until)
            {
                session.PumpFrame();
                Thread.Sleep(20);
            }
            Assert.InRange(app.UpNextSecondsLeft, left - 1, left);
            Assert.Equal("e1", app.PlayingItem?.Id);
        }, s => s.SkipCredits = SkipMode.Auto);
    }

    /// <summary>A side panel and the sound's sync strip lie where the button does.</summary>
    [Fact]
    public void TheButton_GivesWayToAPanel_AndIsBackWhenItCloses()
    {
        Skipping(LibraryWithAnIntro(), At(0, 57), (session, app, _) =>
        {
            Assert.NotNull(SkipButton(session));
            app.ToggleChapters();
            session.PumpFrames(4);
            Assert.True(app.ChaptersOpen);
            Assert.Null(SkipButton(session));
            app.CloseChapters();
            session.PumpFrames(4);
            Assert.NotNull(SkipButton(session));
        });
    }

    [Fact]
    public void S_SkipsTheIntro_AndDoesNothingOutsideOne()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            session.Window.PressKey(KeyCode.S);
            session.PumpFrames(4);
            Assert.InRange(backend.Position, At(0, 50), At(0, 59));

            PlayQuietly(session, backend, 8);
            session.Window.PressKey(KeyCode.S);
            session.PumpFrames(4);
            Assert.Contains("Seek(00:02:30.000, precise)", backend.Calls);
        });
    }

    /// <summary>Space is play and pause at a desk, so the button that comes unasked leaves the keyboard where
    /// it was; a reader is told of it.</summary>
    [Fact]
    public void AtADesk_TheButtonIsAnnounced_AndTakesNoFocus()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            var bridge = session.Window.InstallAccessibilityBridge();
            PlayQuietly(session, backend, 8);
            Assert.NotNull(SkipButton(session));
            Assert.Equal("video-player", FocusedId(session));
            Assert.Equal("Skip intro: press s", Assert.Single(bridge.Announcements).Text);
        });
    }

    [Fact]
    public void OnATv_OkSkips_AndTheFocusGoesBackToThePicture()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            Assert.Equal("video-player", FocusedId(session));
            PlayQuietly(session, backend, 8);
            Assert.Equal("player-skip", FocusedId(session));
            session.Window.PressKey(KeyCode.Enter);
            session.PumpFrames(4);
            Assert.Contains("Seek(00:02:30.000, precise)", backend.Calls);
            Assert.Equal("video-player", FocusedId(session));
            Assert.Equal(PlaybackState.Playing, backend.State);
        }, dpad: true);
    }

    [Fact]
    public void OnATv_TheButtonGivesTheFocusBackAsItGoes()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            PlayQuietly(session, backend, 8);
            Assert.Equal("player-skip", FocusedId(session));
            PlayQuietly(session, backend, ApertureApp.SkipOfferTime.TotalSeconds);
            Assert.Null(SkipButton(session));
            Assert.Equal("video-player", FocusedId(session));
        }, dpad: true);
    }

    [Fact]
    public void OnATv_BackSendsTheButtonAway_AndNotTheFilm_AndLeftSeeks()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            PlayQuietly(session, backend, 8);
            var at = backend.Position;
            session.Window.PressKey(KeyCode.Right);
            session.PumpFrames(2);
            Assert.True(backend.Position > at + TimeSpan.FromSeconds(4), $"Right left the film at {backend.Position}");
            Assert.Equal("video-player", FocusedId(session));

            session.Window.FindByAutomationId("player-skip")!.Focus();
            session.Window.PressKey(KeyCode.Back);
            session.PumpFrames(4);
            Assert.NotNull(app.PlayingItem);
            Assert.Null(SkipButton(session));
            Assert.Equal("video-player", FocusedId(session));
        }, dpad: true);
    }

    /// <summary>The episode is over for whoever goes on from its credits, so the server hears it stopped at its
    /// end: it marks as watched only what stopped near there.</summary>
    [Fact]
    public void CreditsThatRunToTheEnd_OfferTheNextEpisode_AndTheEpisodeCountsAsWatched()
    {
        var library = LibraryWithAnIntro();
        Skipping(library, At(21, 58), (session, app, backend) =>
        {
            PumpUntil(session, () => SkipButton(session) is not null, "the button");
            Assert.Equal("Next episode", SkipButton(session)!.Element.AccessibleName);
            SkipButton(session)!.Click();
            PumpAWhile(session);
            Assert.Equal("e5", app.PlayingItem?.Id);
            Assert.Null(app.UpNextItem);
            Assert.Contains("ReportStopped(e1, at=0:24:00)", library.Calls);
        });
    }

    [Fact]
    public void WithNoEpisodeAfterIt_CreditsThatRunToTheEndOfferNothing()
    {
        var library = LibraryWithAnIntro();
        library.Update(library.Item("e9")! with { Chapters = library.Item("e1")!.Chapters });
        Skipping(library, At(21, 58), (session, app, backend) =>
        {
            PlayQuietly(session, backend, 2);
            Assert.NotEmpty(app.PlayingSegments);
            Assert.Null(app.SkipOffer);
            Assert.Null(SkipButton(session));
        }, id: "e9");
    }

    [Fact]
    public void CreditsWithMoreFilmAfterThem_AreSkippedToIt()
    {
        var library = Library();
        library.Segments["m2"] = [new MediaSegment(SegmentKind.Credits, At(150), At(158))];
        Skipping(library, At(149, 58), (session, app, backend) =>
        {
            Assert.Equal("Skip credits", SkipButton(session)?.Element.AccessibleName);
            SkipButton(session)!.Click();
            session.PumpFrames(4);
            Assert.Contains("Seek(02:38:00.000, precise)", backend.Calls);
        }, id: "m2", minutes: 167);
    }

    [Fact]
    public void TheServersMarks_GoBeforeTheChapters()
    {
        var library = LibraryWithAnIntro();
        library.Segments["e1"] = [new MediaSegment(SegmentKind.Recap, At(0, 5), At(0, 45))];
        Skipping(library, At(0, 4), (session, app, _) =>
        {
            Assert.Equal(SegmentKind.Recap, Assert.Single(app.PlayingSegments).Kind);
            Assert.Equal("Skip recap", SkipButton(session)?.Element.AccessibleName);
        });
    }

    [Fact]
    public void SetToSkipAutomatically_AnIntroIsSkippedOnce_WithAWayBack()
    {
        Skipping(LibraryWithAnIntro(), At(0, 50), (session, app, backend) =>
        {
            PlayQuietly(session, backend, 8);
            Assert.InRange(backend.Position, At(2, 30), At(2, 40));
            Assert.True(Shows(session, "Skipped the intro"), session.Window.DumpAccessibilityTree());

            session.Window.Find(n => n.Name == "Go back")!.Click();
            session.PumpFrames(4);
            Assert.InRange(backend.Position, At(1), At(1, 2));
            PlayQuietly(session, backend, 3);
            Assert.InRange(backend.Position, At(1), At(1, 8));   // not skipped again
        }, s => s.SkipIntros = SkipMode.Auto);
    }

    [Fact]
    public void SetToSkipAutomatically_CreditsBringTheCountdown_WhichGoesWhenTheFilmIsSoughtBack()
    {
        Skipping(LibraryWithAnIntro(), At(21, 50), (session, app, backend) =>
        {
            PlayQuietly(session, backend, 8);
            Assert.Equal("e5", app.UpNextItem?.Id);
            Assert.False(app.UpNextIsAsking);

            backend.Raise(new BackendEvent.PositionChanged(At(20)));
            session.PumpFrames(4);
            Assert.Null(app.UpNextItem);
        }, s => s.SkipCredits = SkipMode.Auto);
    }

    [Fact]
    public void SetToNeverSkip_NothingIsOffered()
    {
        var library = LibraryWithAnIntro();
        Skipping(library, At(0, 58), (session, app, backend) =>
        {
            PlayQuietly(session, backend, 2);
            Assert.Null(SkipButton(session));
            Assert.Null(app.SkipOffer);
            Assert.Empty(library.SegmentAsks);
        }, s => { s.SkipIntros = SkipMode.Off; s.SkipCredits = SkipMode.Off; });
    }

    [Fact]
    public void TheSettings_AreChosenFromTheirChips()
    {
        Host(LibraryWithAnIntro(), (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Settings));
            PumpAWhile(session);
            var menu = session.Window.FindByAutomationId("settings-skip-intros")!.Element.ContextMenuItems!();
            Assert.Equal(["Ask to skip", "Skip them", "Play them"], menu.Select(i => i.Label));
            Assert.True(menu[0].IsChecked);
            menu[1].Action!();
            session.PumpFrames(4);
            Assert.Equal(SkipMode.Auto, app.Settings.Data.SkipIntros);
            Assert.Equal(SkipMode.Ask, app.Settings.Data.SkipCredits);
            Assert.Equal("Intros and recaps: Skip them",
                session.Window.FindByAutomationId("settings-skip-intros")!.Element.AccessibleName);
        });
    }
}
