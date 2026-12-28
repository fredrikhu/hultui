using Aperture;
using Aperture.Core;
using Aperture.Core.Testing;
using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using HultUI.Media;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// The whole app, hosted headless over a <see cref="FakeMediaLibrary"/> and a
/// <see cref="FakeMediaBackend"/> — no server, no decoder, no window. What these cover is
/// the wiring the unit tests cannot see: that a click on a card opens the right page, that
/// pressing Play tells the server what Jellyfin's own clients tell it, and that stopping
/// puts the resume point where the viewer left off.
/// </summary>
public partial class ApertureAppHostTests
{
    private static FakeMediaLibrary Library()
    {
        var library = new FakeMediaLibrary()
            .AddLibrary("movies", "Films", LibraryKind.Movies)
            .AddLibrary("shows", "Series", LibraryKind.TvShows);

        library.AddMovie("m1", "Stonereach", "movies", 1979, 162);
        library.AddMovie("m2", "Soldrift", "movies", 1972, 167, resume: TimeSpan.FromMinutes(58));
        library.AddMovie("m3", "The Glasswright", "movies", 1975, 107, played: true);
        // Genres, so the filter has something to filter on.
        library.Update(library.Item("m1")! with { Genres = ["Science Fiction"] });
        library.Update(library.Item("m2")! with { Genres = ["Science Fiction"] });
        library.Update(library.Item("m3")! with { Genres = ["Drama"] });
        library.AddItem(new MediaItem
        {
            Id = "s1", Name = "Brackwell", Kind = MediaKind.Series, PrimaryImageTag = "tag-s1",
            ChildCount = 2, UnplayedItemCount = 3,
        }, "shows");
        library.AddItem(new MediaItem
        {
            Id = "e1", Name = "I Went to Market", Kind = MediaKind.Episode,
            SeriesId = "s1", SeriesName = "Brackwell", ParentIndexNumber = 1, IndexNumber = 4,
            RunTime = TimeSpan.FromMinutes(24), ResumePosition = TimeSpan.FromMinutes(20),
            PrimaryImageTag = "tag-e1",
        }, "s1");

        // Credits on one film, so the cast row and the person page have something real.
        library.Update(library.Item("m1")! with
        {
            People =
            [
                new MediaPerson("p1", "Ilya Marten", PersonKind.Actor, "Stonereach", null),
                new MediaPerson("p2", "Lev Ostrander", PersonKind.Director, null, null),
            ],
        });
        library.Update(library.Item("m3")! with { IsFavorite = true });
        library.Update(library.Item("m2")! with
        {
            Chapters =
            [
                new MediaChapter(TimeSpan.Zero, "Opening", null),
                new MediaChapter(TimeSpan.FromMinutes(30), "The Ocean", null),
                new MediaChapter(TimeSpan.FromMinutes(90), "Return", null),
            ],
        });

        // A season, so Play all has a list that is not the whole series.
        library.AddItem(new MediaItem
        {
            Id = "se1", Name = "Season 1", Kind = MediaKind.Season, SeriesId = "s1",
            SeriesName = "Brackwell", IndexNumber = 1, ChildCount = 3,
        }, "s1");
        for (int n = 1; n <= 3; n++)
            library.AddItem(new MediaItem
            {
                Id = "s1e" + n, Name = "Season one, episode " + n, Kind = MediaKind.Episode,
                SeriesId = "s1", SeriesName = "Brackwell", ParentIndexNumber = 1, IndexNumber = n,
                RunTime = TimeSpan.FromMinutes(24), PrimaryImageTag = "tag-s1e" + n,
            }, "se1");

        // Enough episodes after e1 that auto-play can run past the pass-out threshold
        // and still have one left to offer.
        for (int n = 5; n <= 9; n++)
            library.AddItem(new MediaItem
            {
                Id = "e" + n, Name = "Episode " + n, Kind = MediaKind.Episode,
                SeriesId = "s1", SeriesName = "Brackwell", ParentIndexNumber = 1, IndexNumber = n,
                RunTime = TimeSpan.FromMinutes(24), PrimaryImageTag = "tag-e" + n,
            }, "s1");

        library.ResumeIds.Add("m2");
        library.ResumeIds.Add("e1");
        return library;
    }

    /// <summary>Hosts the app over a fixture. The poster cache is given an HttpClient that
    /// answers nothing, so no test ever reaches the network for artwork.</summary>
    private static void Host(FakeMediaLibrary library, Action<HeadlessSession, ApertureApp> body,
        Func<IMediaBackend>? backends = null, HttpMessageHandler? artwork = null,
        int width = 1440, int height = 900, HeadlessOptions? options = null, bool dpad = false)
    {
        using var session = HeadlessSession.Create(width, height, options: options);
        // A TV's remote (ApertureAppHostTests.TV.cs): the arrows move the focus.
        session.Window.Window.ArrowKeysMoveFocus = dpad;
        var settingsPath = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"), "settings.json");
        ApertureApp? app = null;
        try
        {
            var settings = new ApertureSettings(new InMemoryCredentialStore(), settingsPath);
            app = new ApertureApp(session.Application, session.Window.Window, settings, library,
                backends, posterHttp: new HttpClient(artwork ?? new NoArtworkHandler()));
            session.Application.SetRoot(app.Mount());
            session.PumpFrame();
            body(session, app);
        }
        finally
        {
            app?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(settingsPath)!, true); } catch (IOException) { }
        }
    }

    /// <summary>Every artwork request fails, at once and without a socket.</summary>
    private sealed class NoArtworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    /// <summary>
    /// Answers every artwork request with a real PNG of the asked-for shape, so the poster
    /// cache has something to decode. Trickplay sheets have to be genuine pictures: the
    /// preview crops a rectangle out of one, and a cache that failed to decode would make
    /// the whole feature look absent rather than broken.
    /// </summary>
    private sealed class PngArtworkHandler(int width = 1600, int height = 360) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        /// <summary>When set, trickplay sheets wait for it: a test can rest the pointer on the
        /// scrubber before the sheet under it arrives.</summary>
        public TaskCompletionSource? HoldSheets { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            lock (Requested) Requested.Add(path);
            using var bitmap = new SkiaSharp.SKBitmap(width, height);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            canvas.Clear(new SkiaSharp.SKColor(40, 60, 90));
            using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(data.ToArray()),
            };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            // Encoded before the hold, not after: a held sheet finishes on the thread pool once
            // released, and there the encode was most of what a loaded runner made it wait for.
            if (HoldSheets is { } hold && path.Contains("/Trickplay/", StringComparison.Ordinal))
            {
                try { await hold.Task.WaitAsync(ct).ConfigureAwait(false); }
                catch { response.Dispose(); throw; }
            }
            return response;
        }
    }

    private static bool Shows(HeadlessSession session, string text) =>
        Walk(session.Window.AccessibilityTree).Any(n =>
            n.Name?.Contains(text, StringComparison.Ordinal) == true ||
            n.Value?.Contains(text, StringComparison.Ordinal) == true);

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var descendant in Walk(child))
                yield return descendant;
    }

    /// <summary>Pumps until the condition holds, or fails with the tree so the assertion
    /// says what was on screen instead of just "false".</summary>
    private static void PumpUntilShown(HeadlessSession session, string text, int maxFrames = 12)
    {
        for (int i = 0; i < maxFrames && !Shows(session, text); i++) session.PumpFrame();
        Assert.True(Shows(session, text),
            $"\"{text}\" never appeared.\n{session.Window.DumpAccessibilityTree()}");
    }

    /// <summary>Starts <paramref name="id"/> with <paramref name="play"/> and waits for its details, before a
    /// test counts builds. The app asks for them on a background thread as a film starts and builds when they
    /// come, which on a busy machine was among the frames counted.</summary>
    private static void PlayWithDetails(HeadlessSession session, ApertureApp app, FakeMediaLibrary library, string id, Action play)
    {
        // Another object than the one the app has, to see them come.
        var details = library.Item(id)! with { };
        library.Update(details);
        play();
        // No virtual time passes in the wait: how long it is goes by the machine, and a test may time the film.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!ReferenceEquals(app.PlayingItem, details))
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), $"the details of {id} never came");
            session.PumpFrame(TimeSpan.Zero);
            Thread.Sleep(1);
        }
    }

    // ── The shell ────────────────────────────────────────────────────────

    /// <summary>The root's key handler asks for no frame for a modifier key on its own, nor for its
    /// auto-repeats: each drew a frame of the same pixels, a held Shift about 30 a second (plan 17
    /// round 15). Any other key still gets its frame, and a shortcut still acts. Alt draws nothing either:
    /// the window redraws for its keyboard cues only when it shows a mnemonic (round 19).</summary>
    [Fact]
    public void ABareModifierDrawsNoFrame_AndAShortcutStillActs()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            for (int i = 0; i < 300 && session.PumpFrame(); i++) { }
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

            session.Window.PressKey(KeyCode.Slash);
            Assert.True(session.PumpFrame(), "the shortcut drew no frame");
            Assert.Equal(ApertureView.Search, app.Current.View);
        });
    }

    [Fact]
    public void ASignedInAppOpensOnHomeWithALibraryPerRailButton()
    {
        Host(Library(), (session, app) =>
        {
            Assert.Equal(ApertureStage.Browsing, app.Stage);
            Assert.Equal(ApertureView.Home, app.Current.View);

            PumpUntilShown(session, "Films");
            Assert.True(Shows(session, "Series"), "the second library is not on the rail");
            Assert.NotNull(session.Window.FindByAutomationId("rail-home"));
        });
    }

    [Fact]
    public void ContinueWatchingShowsWhatWasStartedAndSaysHowMuchIsLeft()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            // 167 minutes, 58 watched.
            Assert.True(Shows(session, "1 h 49 m left"), session.Window.DumpAccessibilityTree());
            Assert.Contains("GetResume(limit=12)", ((FakeMediaLibrary)app.Library!).Calls);
        });
    }

    [Fact]
    public void ARailButtonOpensThatLibrarysGrid()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            session.PumpFrame();

            Assert.Equal(ApertureView.Library, app.Current.View);
            Assert.Equal("movies", app.Current.Id);
            PumpUntilShown(session, "Stonereach");
        });
    }

    [Fact]
    public void TheGridFiltersToUnwatchedWithoutReopeningTheLibrary()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "The Glasswright");

            session.Window.FindByAutomationId("filter-unwatched")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.True(Shows(session, "Stonereach"), "an unwatched film disappeared");
            Assert.False(Shows(session, "The Glasswright"), "a watched film survived the filter");
        });
    }

    [Fact]
    public void OpeningACardShowsTheItemAndEscapeGoesBack()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            session.Window.FindByAutomationId("card-m1")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Detail, app.Current.View);
            Assert.Equal("m1", app.Current.Id);
            PumpUntilShown(session, "Stonereach is a fixture.");

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Escape);
            session.PumpFrame();
            Assert.Equal(ApertureView.Library, app.Current.View);
        });
    }

    [Fact]
    public void ASeriesOpensItsSeasonsRatherThanTryingToPlayIt()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Series");
            session.Window.FindByAutomationId("rail-series")!.Click();
            PumpUntilShown(session, "Brackwell");

            session.Window.FindByAutomationId("card-s1")!.Click();
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Detail, app.Current.View);
            // A series shows its seasons; the episodes are one level down.
            PumpUntilShown(session, "Season 1");
            Assert.Null(app.Playback);

            session.Window.FindByAutomationId("card-se1")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            PumpUntilShown(session, "Season one, episode 1");
        });
    }

    // ── Keyboard ─────────────────────────────────────────────────────────

    [Fact]
    public void ArrowsWalkTheGridAndEnterOpensWhatTheyLandOn()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            // The page opens with its first card under the cursor and the keyboard on it, however
            // it was opened (question 77, plan 17 round 18): the first press moves on from there.
            Assert.Equal(0, app.CursorIndex);
            Assert.Equal("card-" + app.CursorItem!.Id, session.Window.Window.FocusedElement?.AutomationId);

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Right);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.Equal(1, app.CursorIndex);
            var landed = app.CursorItem;
            Assert.NotNull(landed);

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Enter);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Detail, app.Current.View);
            Assert.Equal(landed!.Id, app.Current.Id);
        });
    }

    [Fact]
    public void SpacePlaysWhatTheCursorIsOn()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Right);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            var target = app.CursorItem!;

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Space);
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Equal(target.Id, app.PlayingItem?.Id);
        }, () => backend);
    }

    [Fact]
    public void TheCursorStartsOverWhenTheListDoes()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Right);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.Equal(1, app.CursorIndex);

            // A different library is a different list: "the second poster" means nothing
            // in it, so the cursor starts over, on its first card, rather than carried over.
            session.Window.FindByAutomationId("rail-series")!.Click();
            for (int i = 0; i < 8; i++) session.PumpFrame();
            Assert.Equal(0, app.CursorIndex);
            Assert.Equal("s1", app.CursorItem?.Id);
        });
    }

    [Fact]
    public void TypingInSearchIsNotTheCursorsBusiness()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Slash);
            for (int i = 0; i < 6; i++) session.PumpFrame();
            session.Window.TypeText("sto");
            for (int i = 0; i < 8; i++) session.PumpFrame();
            PumpUntilShown(session, "Stonereach");

            // The caret keys belong to the field while it has the keyboard.
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Left);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.Equal(-1, app.CursorIndex);
        });
    }

    // ── Cast, people and favourites ──────────────────────────────────────

    [Fact]
    public void TheDetailPageCreditsTheCastAndTheCrew()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");

            // An actor is named with the character; the crew is a line of names.
            Assert.True(Shows(session, "Ilya Marten"), session.Window.DumpAccessibilityTree());
            Assert.True(Shows(session, "Lev Ostrander"), "the director is not credited");
            Assert.NotNull(session.Window.FindByAutomationId("person-p1"));
        });
    }

    [Fact]
    public void ANameInTheCastOpensEverythingTheyAreIn()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Ilya Marten");

            session.Window.FindByAutomationId("person-p1")!.Click();
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Person, app.Current.View);
            Assert.Equal("p1", app.Current.Id);
            Assert.Contains(library.Calls, c => c.Contains("person=p1", StringComparison.Ordinal));
            PumpUntilShown(session, "Stonereach");
        });
    }

    [Fact]
    public void TheFavouritesViewListsWhatHasBeenHearted()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Digit0);
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Favourites, app.Current.View);
            PumpUntilShown(session, "The Glasswright");
            // Only the hearted one.
            Assert.False(Shows(session, "Stonereach"), "an unhearted film is in favourites");
        });
    }

    // ── Playback and what the server is told ─────────────────────────────

    [Fact]
    public void PlayingAFilmOpensTheStreamAndTellsTheServerItStarted()
    {
        var library = Library();
        var backend = new FakeMediaBackend();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");

            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.True(app.Playback is not null, "calls: " + string.Join(" | ", library.Calls));
            Assert.Equal("m1", app.PlayingItem!.Id);
            Assert.Contains("StartPlayback(m1, at=0:00:00)", library.Calls);
            Assert.Contains(library.Calls, c => c.StartsWith("ReportStarted(m1", StringComparison.Ordinal));
            Assert.Contains(backend.Calls, c => c.StartsWith("Open(", StringComparison.Ordinal));
        }, () => backend);
    }

    [Fact]
    public void ResumingSeeksToWhereItWasLeftAndStoppingReportsThePosition()
    {
        var library = Library();
        // As long as the film the fixture resumes: the backend clamps a seek to the clip
        // it is playing, and the default fake clip is ten seconds long.
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");

            // The Continue watching card plays straight away, from where it was left.
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Contains("StartPlayback(m2, at=0:58:00)", library.Calls);
            // The seek waits for the backend to load — which for the fake is immediate —
            // and only then moves the position.
            Assert.Contains(backend.Calls, c => c.StartsWith("Seek(00:58:00", StringComparison.Ordinal));

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Escape);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Null(app.Playback);
            Assert.Contains(library.Calls, c => c.StartsWith("ReportStopped(m2", StringComparison.Ordinal));
        }, () => backend);
    }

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
    /// A film playing with nobody touching anything: the transport bar hides and fades in a layer
    /// of its own size, and once it has gone it is not drawn at all. Its sliders and glyphs could not
    /// say where they paint, so the fade drew through a layer the window's size, whose texture Skia
    /// kept for the window's life, and the hidden bar was drawn at opacity 0 on every video frame
    /// (plan 17, round 17).
    /// </summary>
    [Fact]
    public void ThePlayersBar_FadesInALayerOfItsOwnSize_AndIsNotDrawnOnceGone()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            var bar = session.Window.FindByAutomationId("video-controls")!.Element;

            var groups = new List<string>();
            int framesHidden = 0, groupsHidden = 0;
            session.Window.RenderLog.Clear();
            PlayQuietly(session, backend, 4.0, () =>
            {
                var drawn = session.Window.RenderLog.Named("PushOpacity").Select(op => op.ToString().Trim()).ToList();
                if (bar.Opacity == 0f && session.Window.RenderLog.Count > 0) { framesHidden++; groupsHidden += drawn.Count; }
                else groups.AddRange(drawn);
                session.Window.RenderLog.Clear();
            });

            Assert.Equal(0f, bar.Opacity);
            Assert.NotEmpty(groups);                      // the fade
            var box = bar.Layout.AbsoluteBorderBox;
            string own = FormattableString.Invariant($"bounds=({box.X:0.##},{box.Y:0.##} {box.Width:0.##}x{box.Height:0.##})");
            Assert.All(groups, g => Assert.EndsWith(own, g));
            Assert.True(framesHidden > 0, "no frame was drawn with the bar gone");
            Assert.Equal(0, groupsHidden);
        }, () => backend, options: new HeadlessOptions { RecordDrawCalls = true });
    }

    private static int Count(FakeMediaLibrary library, string prefix) =>
        library.Calls.Count(c => c.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>
    /// A film that plays with nobody touching anything still tells the server where it is,
    /// every ten seconds — the dashboard's "now playing", and the resume point another device
    /// picks up. The heartbeat ran from the app's build, said to run on every frame of a film;
    /// the transport bar rebuilds on its own, so the app built once, when the bar hid, and from
    /// Aperture's first version until 2026-10-11 a quiet film sent no progress at all.
    /// </summary>
    [Fact]
    public void AFilmPlayingQuietlyIsReportedEveryTenSeconds_WithoutRebuildingTheApp()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, (session, app) =>
        {
            var film = library.Item("m1")!;
            PlayWithDetails(session, app, library, "m1", () => app.Play(film, TimeSpan.Zero));
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Equal(1, Count(library, "ReportStarted(m1"));
            PlayQuietly(session, backend, 4);
            // The bar has gone, and the title strip with it: the one app build quiet playback makes.
            Assert.Null(session.Window.FindByAutomationId("player-back"));
            int builds = app.Builds;

            var reports = new List<double>();
            int seen = Count(library, "ReportProgress(");
            long start = session.Time.GetTimestamp();
            PlayQuietly(session, backend, 61, () =>
            {
                int now = Count(library, "ReportProgress(");
                if (now == seen) return;
                seen = now;
                reports.Add(session.Time.GetElapsedTime(start).TotalSeconds);
            });

            // 4 s in when the minute began: reports at 10, 20 … 60 s of playing.
            Assert.Equal(6, reports.Count);
            for (int i = 1; i < reports.Count; i++)
                Assert.InRange(reports[i] - reports[i - 1], 10.0, 10.2);
            Assert.All(library.Calls.Where(c => c.StartsWith("ReportProgress(", StringComparison.Ordinal)),
                c => Assert.DoesNotContain("paused", c, StringComparison.Ordinal));
            Assert.Equal(builds, app.Builds);
        }, () => backend, width: 960, height: 600);
    }

    /// <summary>A pause is reported at once, and so is playing again: the server's "now
    /// playing" shows the pause, and the resume point is where it happened.</summary>
    [Fact]
    public void APauseIsReportedAtOnce_AndSoIsPlayingAgain()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, (session, app) =>
        {
            app.Play(library.Item("m1")!, TimeSpan.Zero);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            PlayQuietly(session, backend, 3);

            app.Player!.Pause();
            session.PumpFrame();
            var at = app.Player.Position;
            Assert.True(at > TimeSpan.FromSeconds(2));
            Assert.Equal($"ReportProgress(m1, at={at:g}, paused)", library.Calls[^1]);

            app.Player.Play();
            session.PumpFrame();
            Assert.Equal($"ReportProgress(m1, at={at:g})", library.Calls[^1]);
        }, () => backend, width: 960, height: 600);
    }

    /// <summary>
    /// mpv loads a stream after it opens. Until it has, nothing is reported — a report at zero
    /// would move the resume point to the start of a film someone is half-way through — and
    /// the resume seek waits for the length. Once loaded, both happen with nothing else going on:
    /// the seek first, so the started report carries the resume point.
    /// </summary>
    [Fact]
    public void NothingIsReportedOrSoughtUntilTheStreamHasLoaded()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167), HoldOpening = true };
        Host(library, (session, app) =>
        {
            app.Play(library.Item("m2")!, TimeSpan.FromMinutes(58));
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.NotNull(app.Playback);
            Assert.Equal(PlaybackState.Opening, app.Player!.State);
            Assert.Equal(0, Count(library, "ReportStarted("));
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("Seek(", StringComparison.Ordinal));

            backend.FinishOpening();
            session.PumpFrame();

            Assert.Equal(TimeSpan.FromMinutes(58), app.Player.Position);
            Assert.Equal(["ReportStarted(m2, at=0:58:00)"], library.Calls.Where(c => c.StartsWith("Report", StringComparison.Ordinal)));
        }, () => backend, width: 960, height: 600);
    }

    /// <summary>
    /// A transcode that will not open (an HLS stream over https on Android, whose FFmpeg has no
    /// TLS) is played as the original file: once, from the resume point, reported as a direct
    /// stream, and said in a toast.
    /// </summary>
    [Fact]
    public void ATranscodeThatWillNotOpen_IsPlayedAsTheOriginalFile_FromWhereItWasLeft()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167), FailNextOpenWith = "loading failed" };
        Host(library, (session, app) =>
        {
            app.SetMaxStreamingKbps(4000);   // a ceiling: the fake library hands out a transcode
            app.Play(library.Item("m2")!, TimeSpan.FromMinutes(58));
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Contains("OriginalFileOf(m2)", library.Calls);
            Assert.False(app.Playback!.Transcoding);
            Assert.Equal(2, backend.Calls.Count(c => c.StartsWith("Open(", StringComparison.Ordinal)));
            Assert.Equal(TimeSpan.FromMinutes(58), app.Player!.Position);
            Assert.Equal("ReportStarted(m2, at=0:58:00)",
                library.Calls.First(c => c.StartsWith("Report", StringComparison.Ordinal)));
            Assert.True(Shows(session, "The transcode won't play here, so the original file is playing, over your streaming limit"),
                session.Window.DumpAccessibilityTree());
        }, () => backend, width: 960, height: 600);
    }

    /// <summary>The original file is tried once: one that fails too stays failed, and a file that
    /// was the original to begin with is not tried again.</summary>
    [Theory]
    [InlineData(true, 2)]    // a transcode, then its original: two opens, not a third
    [InlineData(false, 1)]   // the file itself
    public void AnOriginalFileThatWillNotOpen_IsNotTriedAgain(bool capped, int opens)
    {
        var library = Library();
        // Every player's backend fails its open.
        var backends = new List<FakeMediaBackend>();
        Host(library, (session, app) =>
        {
            if (capped) app.SetMaxStreamingKbps(4000);
            app.Play(library.Item("m2")!, TimeSpan.FromMinutes(58));
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Equal(opens, backends.Count(b => b.Calls.Any(c => c.StartsWith("Open(", StringComparison.Ordinal))));
            Assert.Equal(capped ? 1 : 0, library.Calls.Count(c => c.StartsWith("OriginalFileOf", StringComparison.Ordinal)));
            Assert.Equal(PlaybackState.Failed, app.Player!.State);
        }, () =>
        {
            var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167), FailNextOpenWith = "loading failed" };
            backends.Add(backend);
            return backend;
        }, width: 960, height: 600);
    }

    /// <summary>
    /// A stream that never got to its resume point is reported stopped at that point, not at
    /// 0:00, which the server takes as "watched from the start to nowhere" and clears the
    /// resume point with. Seen on a phone: an https stream the Android libmpv could not open
    /// took a part-watched episode off Continue watching.
    /// </summary>
    [Theory]
    [InlineData(true)]    // it would not load
    [InlineData(false)]   // it was left before it loaded
    public void AStreamThatNeverReachedItsResumePoint_IsReportedStoppedThere(bool fails)
    {
        var library = Library();
        var backend = new FakeMediaBackend
        {
            Duration = TimeSpan.FromMinutes(167),
            FailNextOpenWith = fails ? "loading failed" : null,
            HoldOpening = !fails,
        };
        Host(library, (session, app) =>
        {
            app.Play(library.Item("m2")!, TimeSpan.FromMinutes(58));
            for (int i = 0; i < 10; i++) session.PumpFrame();
            Assert.Equal(fails ? PlaybackState.Failed : PlaybackState.Opening, app.Player!.State);

            app.StopPlayback(report: true);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Equal("ReportStopped(m2, at=0:58:00)",
                library.Calls.Last(c => c.StartsWith("Report", StringComparison.Ordinal)));
        }, () => backend, width: 960, height: 600);
    }

    /// <summary>
    /// An episode that runs out is reported where it ended, the next one is offered, and when
    /// it starts the finished one is reported stopped at its end — the report that marks it
    /// watched — before the new stream's own started report.
    /// </summary>
    [Fact]
    public void AnEpisodeThatRunsOutIsReportedAtItsEnd_AndStoppedWhenTheNextStarts()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            app.Play(library.Item("e1")!, TimeSpan.FromMinutes(20));
            for (int i = 0; i < 4; i++) session.PumpFrame();
            PlayQuietly(session, backend, 2);

            backend.Advance(TimeSpan.FromMinutes(5));      // past the end
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Equal("ReportProgress(e1, at=0:24:00, paused)",
                library.Calls.Last(c => c.StartsWith("Report", StringComparison.Ordinal)));
            Assert.Equal("e5", app.UpNextItem?.Id);

            app.PlayUpNext(deliberate: true);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            var reports = library.Calls.Where(c => c.StartsWith("Report", StringComparison.Ordinal)).ToList();
            int stopped = reports.IndexOf("ReportStopped(e1, at=0:24:00)");
            Assert.True(stopped >= 0, string.Join(" | ", reports));
            Assert.Equal("ReportStarted(e5, at=0:00:00)", reports[stopped + 1]);
        }, () => backend, width: 960, height: 600);
    }

    [Fact]
    public void WithoutADecoderPlayingSaysSoRatherThanOpeningABlankSheet()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Null(app.Playback);
            Assert.DoesNotContain(library.Calls, c => c.StartsWith("StartPlayback", StringComparison.Ordinal));
            Assert.True(Shows(session, "libmpv"), session.Window.DumpAccessibilityTree());
        });   // no backends: this machine has no libmpv
    }

    [Fact]
    public void FullScreenCoversTheWindowRatherThanMaximizingIt()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.True(TitleBarUp(app), "the title bar should be up in a window");

            session.Window.PressKey(HultUI.Core.Events.KeyCode.F);
            for (int i = 0; i < 3; i++) session.PumpFrame();

            Assert.True(session.Window.Window.IsFullscreen, "F did not take the window fullscreen");
            // Maximizing is the thing this must not do: it leaves the task bar and the
            // title bar over the picture.
            Assert.False(session.Window.Window.IsMaximized, "full screen must not be a maximize");
            Assert.False(TitleBarUp(app), "the app's title bar survived into full screen");

            session.Window.PressKey(HultUI.Core.Events.KeyCode.F);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.False(session.Window.Window.IsFullscreen);
            Assert.True(TitleBarUp(app));
        }, () => backend);
    }

    /// <summary>
    /// On Windows a toggle's first frame is drawn inside <c>SetFullscreen</c>: the custom frame's
    /// <c>SetWindowPos</c> sends the size inside the call, and a Windows-like headless window draws
    /// it there too. The app told the overlay after the call, so that frame showed the old glyph,
    /// "Full screen" on a picture that covered the display (plan 17 round 16). Told first, the
    /// frame inside the call offers the way out, and on the way out the way back in.
    /// </summary>
    [Fact]
    public void AFullScreenTogglesFirstFrame_ShowsTheNewGlyph()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        var options = new HeadlessOptions
        {
            Monitors = [HeadlessMonitors.Create("A", 0, 0, 1920, 1080, primary: true, taskBar: 40)],
            WindowsFrame = new(),
        };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            var glyphs = GlyphsDrawn(session);

            session.Window.PressKey(KeyCode.F);
            var inside = glyphs.ToList();
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.True(session.Window.Window.IsFullscreen);
            Assert.Equal(["Exit full screen"], inside);
            Assert.Equal("Exit full screen", glyphs[^1]);

            glyphs.Clear();
            session.Window.PressKey(KeyCode.F);
            inside = glyphs.ToList();
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.False(session.Window.Window.IsFullscreen);
            Assert.Equal(["Full screen"], inside);
            Assert.Equal("Full screen", glyphs[^1]);
        }, () => backend, options: options);
    }

    /// <summary>The full-screen button's name in every frame the window draws from now on.</summary>
    private static List<string> GlyphsDrawn(HeadlessSession session)
    {
        var glyphs = new List<string>();
        var rendered = typeof(HultUI.Window).GetEvent("FrameRendered",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        rendered.AddMethod!.Invoke(session.Window.Window,
            [new Action(() => glyphs.Add(session.Window.FindByAutomationId("video-fullscreen")?.Name ?? "(none)"))]);
        return glyphs;
    }

    [Fact]
    public void StoppingAFilmLeavesFullScreenBehind()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.F);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.True(session.Window.Window.IsFullscreen);

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Escape);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            // A library filling the display with no task bar and no way out is a trap.
            Assert.False(session.Window.Window.IsFullscreen);
            Assert.Null(app.Playback);
        }, () => backend);
    }

    [Fact]
    public void TheNextEpisodeStaysInFullScreen()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-e1")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.F);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.True(session.Window.Window.IsFullscreen);

            backend.Raise(new BackendEvent.EndReached());
            for (int i = 0; i < 10; i++) session.PumpFrame();
            app.PlayUpNext();                       // as the countdown would
            for (int i = 0; i < 12; i++) session.PumpFrame();

            // Moving on to the next episode is not leaving playback.
            Assert.Equal("e5", app.PlayingItem?.Id);
            Assert.True(session.Window.Window.IsFullscreen, "the next episode dropped out of full screen");
            Assert.False(Shows(session, "APERTURE"), "the app's title bar came back over the next episode");
            // The new stream's overlay offers the way out, not the way in.
            Assert.Equal("Exit full screen", session.Window.FindByAutomationId("video-fullscreen")?.Name);
        }, () => backend);
    }

    [Fact]
    public void ANextEpisodeThatWillNotStartLeavesFullScreenBehind()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-e1")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.F);
            for (int i = 0; i < 3; i++) session.PumpFrame();
            Assert.True(session.Window.Window.IsFullscreen);

            // Not in the library, so the server refuses it — after the sheet was kept for it.
            app.Play(new MediaItem
            {
                Id = "gone", Name = "Gone", Kind = MediaKind.Episode,
                SeriesId = "s1", SeriesName = "Brackwell", RunTime = TimeSpan.FromMinutes(24),
            }, TimeSpan.Zero, countsAsDeliberate: false, keepQueue: true);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.Null(app.PlayingItem);
            Assert.False(session.Window.Window.IsFullscreen, "a failed start stranded the library in full screen");
        }, () => backend);
    }

    // ── Auto-play ────────────────────────────────────────────────────────

    /// <summary>Plays an episode and runs it to the end, the way the backend would.</summary>
    private static void PlayToTheEnd(HeadlessSession session, ApertureApp app, FakeMediaBackend backend,
        string automationId)
    {
        session.Window.FindByAutomationId(automationId)!.Click();
        for (int i = 0; i < 10; i++) session.PumpFrame();
        backend.Raise(new BackendEvent.EndReached());
        for (int i = 0; i < 10; i++) session.PumpFrame();
    }

    [Fact]
    public void AFinishedEpisodeOffersTheNextOneOnACountdown()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PlayToTheEnd(session, app, backend, "resume-e1");

            Assert.NotNull(app.UpNextItem);
            Assert.Equal("e5", app.UpNextItem!.Id);
            Assert.False(app.UpNextIsAsking, "the first episode in a row should not ask");
            Assert.InRange(app.UpNextSecondsLeft, 1, (int)ApertureApp.UpNextCountdown.TotalSeconds);
            Assert.True(Shows(session, "Up next"), session.Window.DumpAccessibilityTree());
        }, () => backend);
    }

    [Fact]
    public void PlayNowStartsTheNextEpisodeAndTellsTheServer()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PlayToTheEnd(session, app, backend, "resume-e1");

            session.Window.FindByAutomationId("up-next-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Equal("e5", app.PlayingItem?.Id);
            Assert.Null(app.UpNextItem);
            Assert.Contains(library.Calls, c => c.StartsWith("StartPlayback(e5", StringComparison.Ordinal));
        }, () => backend);
    }

    [Fact]
    public void NotNowLeavesThePictureWhereItEnded()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PlayToTheEnd(session, app, backend, "resume-e1");

            session.Window.FindByAutomationId("up-next-dismiss")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Null(app.UpNextItem);
            Assert.Equal("e1", app.PlayingItem?.Id);   // still the finished episode, not the library
        }, () => backend);
    }

    [Fact]
    public void AfterThreeEpisodesInARowItAsksInsteadOfCountingDown()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PlayToTheEnd(session, app, backend, "resume-e1");

            // Three that started themselves: e5, e6, e7.
            for (int i = 0; i < ApertureApp.AutoPlaysBeforeAsking; i++)
            {
                Assert.False(app.UpNextIsAsking, $"asked too early, after {i} auto-plays");
                app.PlayUpNext();                       // as the countdown would
                for (int f = 0; f < 10; f++) session.PumpFrame();
                backend.Raise(new BackendEvent.EndReached());
                for (int f = 0; f < 10; f++) session.PumpFrame();
            }

            Assert.True(app.UpNextIsAsking, "a fourth episode started without asking");
            Assert.Equal(0, app.UpNextSecondsLeft);
            Assert.True(Shows(session, "Still watching?"), session.Window.DumpAccessibilityTree());
            Assert.NotNull(session.Window.FindByAutomationId("up-next-continue"));
        }, () => backend);
    }

    [Fact]
    public void KeepWatchingRestartsTheCountdownAndTheRun()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PlayToTheEnd(session, app, backend, "resume-e1");
            for (int i = 0; i < ApertureApp.AutoPlaysBeforeAsking; i++)
            {
                app.PlayUpNext();
                for (int f = 0; f < 10; f++) session.PumpFrame();
                backend.Raise(new BackendEvent.EndReached());
                for (int f = 0; f < 10; f++) session.PumpFrame();
            }
            Assert.True(app.UpNextIsAsking);

            session.Window.FindByAutomationId("up-next-continue")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.False(app.UpNextIsAsking, "the question stayed up after being answered");
            Assert.InRange(app.UpNextSecondsLeft, 1, (int)ApertureApp.UpNextCountdown.TotalSeconds);
        }, () => backend);
    }

    [Fact]
    public void AFilmEndsWithoutOfferingAnything()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PlayToTheEnd(session, app, backend, "resume-m2");

            Assert.Null(app.UpNextItem);
        }, () => backend);
    }

    // ── Layout ───────────────────────────────────────────────────────────

    [Fact]
    public void TheLibraryCanBeAListInsteadOfAShelf()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            app.SetLayout(LibraryLayout.List);
            for (int i = 0; i < 8; i++) session.PumpFrame();

            // Same items, same cards by id — a different shape.
            Assert.True(Shows(session, "Stonereach"), session.Window.DumpAccessibilityTree());
            Assert.NotNull(session.Window.FindByAutomationId("card-m1"));
            Assert.Equal(LibraryLayout.List, app.Settings.Data.Layout);

            // And the arrows still walk it, one row at a time, from its first.
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Down);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Equal(1, app.CursorIndex);
        });
    }

    [Fact]
    public void TitlesUnderPostersCanBeTurnedOffWithoutLosingThem()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            app.Settings.Data.ShowCardTitles = false;
            app.Refresh();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            // The caption is gone; the card still says what it is to a screen reader.
            var card = session.Window.FindByAutomationId("card-m1");
            Assert.NotNull(card);
            Assert.Contains("Stonereach", card!.Name);
        });
    }

    // ── Home layout ──────────────────────────────────────────────────────

    /// <summary>
    /// Where a row sits in the drawn order. Read from each row's menu button: a shelf is a
    /// plain box, which the accessibility tree does not publish, and its heading menu is
    /// the one node that is both per-row and in document order.
    /// </summary>
    private static int RowPosition(HeadlessSession session, string automationId)
    {
        var rows = Walk(session.Window.AccessibilityTree)
            .Select(n => n.AutomationId)
            .Where(id => id?.StartsWith("row-", StringComparison.Ordinal) == true &&
                         id.EndsWith("-menu", StringComparison.Ordinal))
            .Select(id => id![..^"-menu".Length])
            .ToList();
        return rows.IndexOf(automationId);
    }

    [Fact]
    public void AFullContinueWatchingRowsSeeAllIsEverythingPartWatched()
    {
        var library = Library();   // two part-watched already: Soldrift and an episode
        for (int i = 4; i <= 14; i++)
        {
            library.AddMovie("m" + i, "Film " + i, "movies", 2000 + i, 90, resume: TimeSpan.FromMinutes(i));
            library.ResumeIds.Add("m" + i);
        }
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "See all of Continue watching");
            session.Window.FindByAutomationId("row-resume-see-all")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Equal(ApertureView.ContinueWatching, app.Current.View);
            // All thirteen, not the row's twelve: the last one added is past the row's end.
            PumpUntilShown(session, "Film 14");
            Assert.Equal(13, app.ResumeAll.Count);
            Assert.Contains("GetResume(limit=200)", library.Calls);
        });
    }

    [Fact]
    public void AFullNextUpRowsSeeAllIsEverySeriesNextEpisode()
    {
        var library = Library();
        for (int n = 1; n <= 13; n++)
        {
            library.AddItem(new MediaItem
            {
                Id = "next" + n, Name = "Pilot " + n, Kind = MediaKind.Episode,
                SeriesId = "show" + n, SeriesName = "Show " + n, ParentIndexNumber = 1, IndexNumber = 2,
                RunTime = TimeSpan.FromMinutes(30),
            }, "shows");
            library.NextUpIds.Add("next" + n);
        }
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "See all of Next up");
            session.Window.FindByAutomationId("row-nextup-see-all")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Equal(ApertureView.NextUp, app.Current.View);
            Assert.Equal(13, app.NextUpAll.Count);
            Assert.Contains("GetNextUp(limit=200)", library.Calls);
            // The thirteenth, which the row's twelve left out.
            PumpUntilShown(session, "Show 13");
        });
    }

    [Fact]
    public void ShortContinueWatchingAndNextUpRowsHaveNoSeeAll()
    {
        var library = Library();
        library.NextUpIds.Add("e5");
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PumpUntilShown(session, "Next up");
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Null(session.Window.FindByAutomationId("row-resume-see-all"));
            Assert.NotNull(session.Window.FindByAutomationId("row-resume-menu"));
            Assert.Null(session.Window.FindByAutomationId("row-nextup-see-all"));
            Assert.NotNull(session.Window.FindByAutomationId("row-nextup-menu"));
        });
    }

    [Fact]
    public void FavouritesHaveARowOnHomeAfterWhatIsBeingWatched()
    {
        Host(Library(), (session, app) =>   // The Glasswright is hearted
        {
            PumpUntilShown(session, "Your favourites");
            for (int i = 0; i < 4; i++) session.PumpFrame();
            int favourites = RowPosition(session, "row-favourites");
            Assert.True(RowPosition(session, "row-resume") < favourites, session.Window.DumpAccessibilityTree());
            Assert.True(favourites < RowPosition(session, "row-latest-movies"));
            // One favourite is all of them: nothing more to see.
            Assert.Null(session.Window.FindByAutomationId("row-favourites-see-all"));
            Assert.NotNull(session.Window.FindByAutomationId("row-favourites-menu"));
        });
    }

    [Fact]
    public void MoreFavouritesThanTheRowHoldsHaveSeeAllOpeningTheFavouritesPage()
    {
        var library = Library();
        for (int i = 4; i <= 16; i++)
        {
            library.AddMovie("m" + i, "Film " + i, "movies", 2000 + i, 90);
            library.Update(library.Item("m" + i)! with { IsFavorite = true });
        }
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "See all of Your favourites");
            session.Window.FindByAutomationId("row-favourites-see-all")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Favourites, app.Current.View);
            Assert.Equal(14, app.Favourites.Count);   // The Glasswright and thirteen more
        });
    }

    [Fact]
    public void AFullLatestRowsSeeAllIsTheLibraryNewestFirstUnfiltered()
    {
        var library = Library();
        for (int i = 4; i <= 13; i++) library.AddMovie("m" + i, "Film " + i, "movies", 2000 + i, 90);
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "See all of Latest in Films");
            // A row holding its whole library has nothing more to see.
            Assert.True(Shows(session, "Latest in Series"));
            Assert.Null(session.Window.FindByAutomationId("row-latest-shows-see-all"));
            Assert.NotNull(session.Window.FindByAutomationId("row-latest-movies-menu"));

            // Left sorted and filtered some other way since the last visit.
            app.SetGridSort(ItemSort.Name, descending: false);
            app.SetGridPlayedFilter(false);
            session.Window.FindByAutomationId("row-latest-movies-see-all")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.Equal(ApertureView.Library, app.Current.View);
            Assert.Equal("movies", app.Current.Id);
            // The query the row is the first twelve of, so the grid carries on from it.
            Assert.Equal(ItemSort.DateAdded, app.GridSort);
            Assert.True(app.GridDescending);
            Assert.False(app.GridHasFilters);
            // The sort in use is the selected one of the set, as a reader is told.
            for (int i = 0; i < 12 && session.Window.FindByAutomationId("sort-added")?.Node.IsSelected != true; i++) session.PumpFrame();
            Assert.True(session.Window.FindByAutomationId("sort-added")?.Node.IsSelected, session.Window.DumpAccessibilityTree());
            Assert.False(session.Window.FindByAutomationId("sort-name")?.Node.IsSelected);
        });
    }

    [Fact]
    public void AHomeRowCanBeMovedAndStaysWhereItWasPut()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            PumpUntilShown(session, "Latest in Films");
            Assert.True(RowPosition(session, "row-resume") < RowPosition(session, "row-latest-movies"),
                session.Window.DumpAccessibilityTree());

            // Up twice: past "Your favourites", then past "Continue watching".
            app.MoveHomeRow("latest-movies", -1);
            app.MoveHomeRow("latest-movies", -1);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.Equal(0, RowPosition(session, "row-latest-movies"));
            // And it is written down, so the next launch opens the same way.
            Assert.Equal("latest-movies", app.Settings.Data.HomeRowOrder.First());

            app.ResetHomeLayout();
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.Equal(0, RowPosition(session, "row-resume"));
            Assert.Empty(app.Settings.Data.HomeRowOrder);
        });
    }

    [Fact]
    public void HidingAHomeRowLeavesAWayToBringItBack()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");

            app.SetHomeRowHidden(ApertureApp.ResumeRowKey, true);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.Equal(-1, RowPosition(session, "row-resume"));
            var back = session.Window.FindByAutomationId("home-show-resume");
            Assert.NotNull(back);

            // The footer is below the fold once Home has a few rows; a click is at a point,
            // so bring it up first, as a person would.
            for (int i = 0; i < 20 && back!.Element.Layout.AbsoluteBorderBox.Bottom > 880; i++)
            {
                session.Window.Wheel(700, 400, 0, -3);
                session.PumpFrame();
                back = session.Window.FindByAutomationId("home-show-resume");
            }
            back!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.True(RowPosition(session, "row-resume") >= 0, session.Window.DumpAccessibilityTree());
            Assert.Empty(app.Settings.Data.HiddenHomeRows);
        });
    }

    [Fact]
    public void TheTwoWhatNowRowsCanBeDrawnAsOne()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");

            app.SetCombineUpNext(true);
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.True(Shows(session, "Up next"), session.Window.DumpAccessibilityTree());
            Assert.False(Shows(session, "Continue watching"), "the folded row is still drawn");
            Assert.Equal(-1, RowPosition(session, "row-nextup"));
            // What was part-way through is still on the shelf, under the new heading.
            Assert.NotNull(session.Window.FindByAutomationId("card-m2"));
        });
    }

    [Fact]
    public void CombiningNeverListsTheSameEpisodeTwice()
    {
        var resume = new List<MediaItem> { new() { Id = "e1", Name = "Episode one", Kind = MediaKind.Episode } };
        var next = new List<MediaItem>
        {
            new() { Id = "e1", Name = "Episode one", Kind = MediaKind.Episode },
            new() { Id = "e2", Name = "Episode two", Kind = MediaKind.Episode },
        };

        var merged = ApertureApp.MergeUpNext(resume, next);

        Assert.Equal(["e1", "e2"], merged.Select(i => i.Id));
    }

    // ── The card menu ────────────────────────────────────────────────────

    [Fact]
    public void MarkingWatchedFromACardKeepsTheShelfWhereItWas()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            // Put the cursor somewhere, then act on that card the way the menu does.
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Right);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            int cursor = app.CursorIndex;
            var item = app.CursorItem!;
            Assert.False(item.Played);

            var menu = app.CardMenu(item);
            menu.First(m => m.Label == "Mark watched").Action!();
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.Contains(library.Calls, c => c == $"SetPlayed({item.Id}, True)");
            // The grid was not thrown away and re-read: the cursor is where it was, and
            // the card now shows a tick.
            Assert.Equal(cursor, app.CursorIndex);
            Assert.True(app.CursorItem!.Played);
        });
    }

    [Fact]
    public void TheMenuKeyOpensTheCardMenuOverTheCursor()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Right);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Empty(session.Window.OverlayContents);

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Menu);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            // The menu is an overlay over the grid — and it opened without a pointer,
            // which is the whole point of the key.
            Assert.Single(session.Window.OverlayContents);
        });
    }

    [Fact]
    public void TheCardMenuOffersWhatTheItemCanDo()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");

            // A part-watched film offers both ways in.
            var labels = app.CardMenu(library.Item("m2")!).Select(m => m.Label).ToList();
            Assert.Contains(labels, l => l!.StartsWith("Resume", StringComparison.Ordinal));
            Assert.Contains("Play from the start", labels);
            Assert.Contains("Mark watched", labels);
            Assert.Contains("Add to favourites", labels);

            // A hearted, watched film says the opposite of both.
            var watched = app.CardMenu(library.Item("m3")!).Select(m => m.Label).ToList();
            Assert.Contains("Mark unwatched", watched);
            Assert.Contains("Remove from favourites", watched);

            // An episode can jump to its series; a film has nowhere to jump.
            var episode = app.CardMenu(library.Item("e1")!).Select(m => m.Label).ToList();
            Assert.Contains("Go to Brackwell", episode);
            Assert.DoesNotContain(labels, l => l!.StartsWith("Go to", StringComparison.Ordinal));
        });
    }

    // ── Filters ──────────────────────────────────────────────────────────

    [Fact]
    public void AGenreFilterNarrowsTheGridAndTheCountSaysSo()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "The Glasswright");

            app.SetGridGenre(app.Genres.First(g => g.Name == "Science Fiction"));
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.True(Shows(session, "Stonereach"));
            Assert.False(Shows(session, "The Glasswright"), "a drama survived the science-fiction filter");
            Assert.True(Shows(session, "matching"), session.Window.DumpAccessibilityTree());
        });
    }

    [Fact]
    public void FavouritesOnlyLeavesTheHeartedOnes()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            session.Window.FindByAutomationId("filter-favourites")!.Click();
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.True(Shows(session, "The Glasswright"), session.Window.DumpAccessibilityTree());
            Assert.False(Shows(session, "Stonereach"), "an unhearted film survived the favourites filter");
        });
    }

    [Fact]
    public void ClearingFiltersBringsTheWholeLibraryBack()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            session.Window.FindByAutomationId("filter-unwatched")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();
            app.SetGridGenre(app.Genres.First(g => g.Name == "Science Fiction"));
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.True(app.GridHasFilters);

            session.Window.FindByAutomationId("filter-clear")!.Click();
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.False(app.GridHasFilters);
            Assert.True(Shows(session, "The Glasswright"), "the watched drama did not come back");
        });
    }

    [Fact]
    public void TheUnwatchedChipTurnsItselfOffAgain()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            session.Window.FindByAutomationId("filter-unwatched")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.False(Shows(session, "The Glasswright"));

            session.Window.FindByAutomationId("filter-unwatched")!.Click();
            for (int i = 0; i < 8; i++) session.PumpFrame();
            Assert.True(Shows(session, "The Glasswright"), "the chip did not toggle back off");
        });
    }

    // ── The queue ────────────────────────────────────────────────────────

    /// <summary>Opens the fixture's season page, where Play all lives.</summary>
    private static void OpenSeason(HeadlessSession session, ApertureApp app)
    {
        PumpUntilShown(session, "Series");
        session.Window.FindByAutomationId("rail-series")!.Click();
        PumpUntilShown(session, "Brackwell");
        session.Window.FindByAutomationId("card-s1")!.Click();
        PumpUntilShown(session, "Season 1");
        session.Window.FindByAutomationId("card-se1")!.Click();
        for (int i = 0; i < 10; i++) session.PumpFrame();
    }

    [Fact]
    public void PlayAllQueuesTheSeasonAndPlaysTheFirstEpisode()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            OpenSeason(session, app);
            session.Window.FindByAutomationId("detail-play-all")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.True(app.QueueIsRunning);
            Assert.Equal(3, app.Queue.Count);
            Assert.Equal(0, app.QueueIndex);
            Assert.Equal("s1e1", app.PlayingItem?.Id);
            Assert.Equal("s1e2", app.QueueNext?.Id);
        }, () => backend);
    }

    [Fact]
    public void TheQueueDecidesWhatFollowsRatherThanTheServer()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            OpenSeason(session, app);
            session.Window.FindByAutomationId("detail-play-all")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            library.Calls.Clear();
            backend.Raise(new BackendEvent.EndReached());
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Equal("s1e2", app.UpNextItem?.Id);
            Assert.DoesNotContain(library.Calls, c => c.StartsWith("GetNextEpisode", StringComparison.Ordinal));

            session.Window.FindByAutomationId("up-next-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Equal(1, app.QueueIndex);
            Assert.Equal("s1e2", app.PlayingItem?.Id);
        }, () => backend);
    }

    [Fact]
    public void StartingSomethingElseEndsTheQueue()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            OpenSeason(session, app);
            session.Window.FindByAutomationId("detail-play-all")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            Assert.True(app.QueueIsRunning);

            // Away to a film, by hand.
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Escape);
            for (int i = 0; i < 6; i++) session.PumpFrame();
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");
            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.False(app.QueueIsRunning, "the queue followed the viewer to another film");
        }, () => backend);
    }

    [Fact]
    public void QOpensTheQueueAndARowJumpsToIt()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            OpenSeason(session, app);
            session.Window.FindByAutomationId("detail-play-all")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            session.Window.PressKey(HultUI.Core.Events.KeyCode.Q);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.True(app.QueueOpen);
            Assert.True(Shows(session, "Playing next"), session.Window.DumpAccessibilityTree());

            session.Window.FindByAutomationId("queue-2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.False(app.QueueOpen);
            Assert.Equal(2, app.QueueIndex);
            Assert.Equal("s1e3", app.PlayingItem?.Id);
        }, () => backend);
    }

    [Fact]
    public void ShuffleKeepsTheOneYouStartedWithFirst()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            OpenSeason(session, app);
            session.Window.FindByAutomationId("detail-shuffle")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.True(app.QueueIsRunning);
            Assert.Equal(3, app.Queue.Count);
            Assert.Equal("s1e1", app.Queue[0].Id);
            Assert.Equal("s1e1", app.PlayingItem?.Id);
            // Every episode is still in there, once.
            Assert.Equal(3, app.Queue.Select(i => i.Id).Distinct().Count());
        }, () => backend);
    }

    [Fact]
    public void AnEpisodeRowPlaysTheRestOfTheSeasonAfterIt()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            OpenSeason(session, app);
            session.Window.FindByAutomationId("episode-s1e2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            Assert.Equal("s1e2", app.PlayingItem?.Id);
            Assert.Equal(1, app.QueueIndex);
            Assert.Equal("s1e3", app.QueueNext?.Id);
        }, () => backend);
    }

    // ── Chapters ─────────────────────────────────────────────────────────

    [Fact]
    public void CListsTheChaptersAndClickingOneSeeksThere()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            session.Window.PressKey(HultUI.Core.Events.KeyCode.C);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.True(app.ChaptersOpen);
            Assert.True(Shows(session, "The Ocean"), session.Window.DumpAccessibilityTree());

            session.Window.FindByAutomationId("chapter-2")!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.False(app.ChaptersOpen, "picking a chapter left the list up");
            Assert.Contains(backend.Calls, c => c.StartsWith("Seek(01:30:00", StringComparison.Ordinal));
        }, () => backend);
    }

    /// <summary>
    /// The panel marks the chapter playing now and follows the playhead, rebuilding the app
    /// only when the playhead crosses into another chapter. It read the position in the app's
    /// build, so while it was open every position report (ten a second) rebuilt the whole app.
    /// </summary>
    [Fact]
    public void TheChapterPanelFollowsThePlayhead_RebuildingOnlyWhenTheChapterChanges()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            // Resumes at 58 minutes, inside "The Ocean" (30-90).
            PlayWithDetails(session, app, library, "m2", () => session.Window.FindByAutomationId("resume-m2")!.Click());
            for (int i = 0; i < 10; i++) session.PumpFrame();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.C);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            for (int m = 58; m < 60; m++)
            {
                backend.Raise(new BackendEvent.PositionChanged(TimeSpan.FromMinutes(m)));
                session.PumpFrame();
            }
            Assert.True(Shows(session, "The Ocean, playing now"), session.Window.DumpAccessibilityTree());
            int builds = app.Builds;

            // Thirty reports inside the chapter.
            for (int m = 60; m < 90; m++)
            {
                backend.Raise(new BackendEvent.PositionChanged(TimeSpan.FromMinutes(m)));
                session.PumpFrame();
            }
            Assert.Equal(builds, app.Builds);

            backend.Raise(new BackendEvent.PositionChanged(TimeSpan.FromMinutes(91)));
            session.PumpFrame();
            Assert.Equal(builds + 1, app.Builds);
            Assert.True(Shows(session, "Return, playing now"));
            Assert.False(Shows(session, "The Ocean, playing now"));
        }, () => backend);
    }

    [Fact]
    public void PageDownStepsToTheNextChapterAndPageUpRestartsThisOne()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            // Resumes at 58 minutes, which is inside "The Ocean" (30–90).
            session.Window.FindByAutomationId("resume-m2")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            backend.Calls.Clear();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.PageDown);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Contains(backend.Calls, c => c.StartsWith("Seek(01:30:00", StringComparison.Ordinal));

            // Well inside a chapter, back restarts that chapter rather than leaving it.
            app.Player!.Seek(TimeSpan.FromMinutes(95));
            for (int i = 0; i < 4; i++) session.PumpFrame();
            backend.Calls.Clear();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.PageUp);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Contains(backend.Calls, c => c.StartsWith("Seek(01:30:00", StringComparison.Ordinal));

            // At a chapter's own start, back means the one before it.
            backend.Calls.Clear();
            session.Window.PressKey(HultUI.Core.Events.KeyCode.PageUp);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Contains(backend.Calls, c => c.StartsWith("Seek(00:30:00", StringComparison.Ordinal));
        }, () => backend);
    }

    [Fact]
    public void AFileWithNoChaptersHasNoPanelAndNoButton()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-e1")!.Click();   // no chapters on e1
            for (int i = 0; i < 10; i++) session.PumpFrame();

            session.Window.PressKey(HultUI.Core.Events.KeyCode.C);
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.False(app.ChaptersOpen);
            Assert.Null(session.Window.FindByAutomationId("player-chapters"));
        }, () => backend);
    }

    // ── Track memory ─────────────────────────────────────────────────────

    [Fact]
    public void TheAudioTrackYouPickIsTheOneTheNextEpisodeOpensWith()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        backend.AudioTracks.Add(new MediaTrack(1, "Japanese", "jpn"));
        backend.AudioTracks.Add(new MediaTrack(2, "English", "eng"));

        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-e1")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            // The file opens on its own default; the viewer switches to English, the way
            // the overlay's audio menu does.
            Assert.Equal(1, app.Player!.SelectedAudioTrack);
            app.Player!.SelectAudioTrack(2);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            // The next episode opens on English without being asked.
            backend.Raise(new BackendEvent.EndReached());
            for (int i = 0; i < 10; i++) session.PumpFrame();
            session.Window.FindByAutomationId("up-next-play")!.Click();
            for (int i = 0; i < 12; i++) session.PumpFrame();

            Assert.Equal("e5", app.PlayingItem?.Id);
            Assert.Equal(2, app.Player!.SelectedAudioTrack);
            Assert.Equal("eng", app.Settings.Data.PreferredAudioLanguage);
        }, () => backend);
    }

    [Fact]
    public void SubtitlesSwitchedOffStayOff()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(24) };
        backend.AudioTracks.Add(new MediaTrack(1, "English", "eng"));
        backend.SubtitleTracks.Add(new MediaTrack(5, "English", "eng"));

        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            session.Window.FindByAutomationId("resume-e1")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            app.Player!.SelectSubtitleTrack(5);       // on…
            for (int i = 0; i < 4; i++) session.PumpFrame();
            app.Player!.SelectSubtitleTrack(null);    // …and off again
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.False(app.Settings.Data.SubtitlesOn);

            backend.Raise(new BackendEvent.EndReached());
            for (int i = 0; i < 10; i++) session.PumpFrame();
            session.Window.FindByAutomationId("up-next-play")!.Click();
            for (int i = 0; i < 12; i++) session.PumpFrame();

            // A file whose subtitle track matches the remembered language must not turn
            // them back on for someone who switched them off.
            Assert.Null(app.Player!.SelectedSubtitleTrack);
        }, () => backend);
    }

    // ── Failures ─────────────────────────────────────────────────────────

    [Fact]
    public void AFailedLoadSaysWhatWentWrongInsteadOfShowingAnEmptyShelf()
    {
        var library = Library();
        library.FailWith = new ApertureFailure(ApertureFailureKind.Network, "connection refused");
        Host(library, (session, app) =>
        {
            for (int i = 0; i < 8; i++) session.PumpFrame();
            Assert.True(Shows(session, "Can't reach"), session.Window.DumpAccessibilityTree());
        });
    }

    [Fact]
    public void AnExpiredTokenMidSessionSendsTheUserBackToSignIn()
    {
        var library = Library();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");

            // A revoked token fails every call from now on. Failing only the next one raced: F5's
            // new-seasons look runs beside Home's loads, and when it met the 401 first it dropped it,
            // as a failed look does, while every load went through (run 49663899471, attempt 2).
            library.FailEveryCallWith = new ApertureFailure(ApertureFailureKind.Unauthorized, "token revoked", 401);
            app.Refresh();
            for (int i = 0; i < 8; i++) session.PumpFrame();

            Assert.Equal(ApertureStage.Connect, app.Stage);
            Assert.True(Shows(session, "Sign in to your Jellyfin server."),
                session.Window.DumpAccessibilityTree());
        });
    }

    // ── Scrubber stills and chapter pictures ─────────────────────────────

    /// <summary>A film with chapter images and one set of trickplay sheets.</summary>
    private static FakeMediaLibrary WithStills()
    {
        var library = Library();
        library.Update(library.Item("m1")! with
        {
            RunTime = TimeSpan.FromMinutes(162),
            Chapters =
            [
                new MediaChapter(TimeSpan.Zero, "The Zone", "chap-0"),
                new MediaChapter(TimeSpan.FromMinutes(40), "The Room", "chap-1"),
            ],
            // 320x180 stills, ten to a sheet, one every ten seconds.
            Trickplay = [new TrickplayInfo(320, 180, 5, 2, 972, TimeSpan.FromSeconds(10))],
        });
        return library;
    }

    [Fact]
    public void TheStillForAPositionIsCutFromTheSheetThatHoldsIt()
    {
        var library = WithStills();
        var artwork = new PngArtworkHandler();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");
            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            // The first ask starts the download and says nothing; the sheet lands a frame
            // or two later, exactly as a poster does.
            session.PumpUntil(() => app.TrickplayFrame(TimeSpan.FromMinutes(2)) is not null,
                TimeSpan.FromSeconds(5));

            var frame = app.TrickplayFrame(TimeSpan.FromMinutes(2))!.Value;
            // Two minutes in is the 13th still: sheet 1, third across, first row.
            Assert.Equal(new HultUI.Core.Primitives.Rect(2 * 320, 0, 320, 180), frame.Source);
            Assert.Equal(TimeSpan.FromMinutes(2), frame.Time);
            Assert.Contains(artwork.Requested, r => r.Contains("/Trickplay/320/1.jpg", StringComparison.Ordinal));

            // Past the end of the stills there is nothing to show rather than a wrong frame.
            Assert.Null(app.TrickplayFrame(TimeSpan.FromHours(4)));
        }, () => backend, artwork);
    }

    [Fact]
    public void ASheetLandingUnderAPointerRestingOnTheScrubber_ShowsItsStillAtOnce()
    {
        // The pointer stops on the scrubber before the sheet under it has downloaded. The card
        // is the player's, which the app's build does not rebuild, so it used to wait for the
        // pointer's next move; the landing now asks the player to look again.
        var artwork = new PngArtworkHandler { HoldSheets = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(WithStills(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");
            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            app.Player!.Pause();                  // the bar stays up while paused
            session.PumpFrames(2);

            var track = session.Window.FindByAutomationId("video-seek")!.Element.Layout.AbsoluteContentBox;
            session.Window.MoveMouse(track.X + track.Width / 2f, track.Y + track.Height / 2f);
            session.PumpFrames(2);
            session.PumpUntil(() => { lock (artwork.Requested) return artwork.Requested.Any(r => r.Contains("/Trickplay/", StringComparison.Ordinal)); },
                TimeSpan.FromSeconds(5));
            Assert.Null(session.Window.FindByAutomationId("video-preview-card"));

            // Released, the sheet lands from the thread pool (the download's end, the decode), which
            // the session does not drive. The card follows one frame after the cache has it; the
            // wait is for the pool. On a loaded two-core runner that took longer than five seconds,
            // while this loop drew frame after frame of the whole window beside it.
            artwork.HoldSheets!.SetResult();
            session.PumpUntil(() => session.Window.FindByAutomationId("video-preview-card") is not null,
                SheetLands);
        }, () => backend, artwork);
    }

    /// <summary>How long a held sheet may take to land once released, in real time: work on the
    /// thread pool, which a loaded CI runner can starve for seconds. Generous, because an app that
    /// never shows the still fails here either way.</summary>
    private static readonly TimeSpan SheetLands = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The preview keeps the sheets it asked for last, not every sheet a scrub went over, and
    /// leaving the player lets go of those too (plan 17 round 21). A 149-minute film's sheets are
    /// 17.6 MB each decoded and the cache bounds pictures by count, so a scrub end to end kept all
    /// nine, 158 MB, after the player had closed.
    /// </summary>
    [Fact]
    public void AScrubKeepsOnlyTheLatestSheets_AndLeavingThePlayerLetsGoOfThem()
    {
        var library = WithStills();
        var artwork = new PngArtworkHandler();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, (session, app) =>
        {
            int before = OpenAndScrub(session, app, library, artwork);
            // Each sheet once: a scrub one way asks for nothing again.
            lock (artwork.Requested)
                Assert.Equal(ScrubPoints, artwork.Requested.Count(r => r.Contains("/Trickplay/", StringComparison.Ordinal)));

            session.Window.FindByAutomationId("player-back")!.Click();
            session.PumpUntil(() => app.Player is null && app.Posters.PendingCount == 0, SheetLands);
            session.PumpFrames(2);

            Assert.Equal(0, SheetsHeld(app, library));
            Assert.Equal(before, app.Posters.Count);
        }, () => backend, artwork);
    }

    /// <summary>The next film starting in the same sheet (the next episode, the queue) lets go of
    /// the last one's sheets: they are drawn nowhere now.</summary>
    [Fact]
    public void TheNextItemStartingLetsGoOfTheLastOnesSheets()
    {
        var library = WithStills();
        var artwork = new PngArtworkHandler();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, (session, app) =>
        {
            OpenAndScrub(session, app, library, artwork);

            app.Play(library.Item("m2")!, TimeSpan.Zero, countsAsDeliberate: false, keepQueue: true);
            session.PumpUntil(() => app.Player is not null && app.PlayingItem?.Id == "m2" && app.Posters.PendingCount == 0,
                SheetLands);

            Assert.Equal(0, SheetsHeld(app, library));
        }, () => backend, artwork);
    }

    /// <summary>
    /// The bar hiding lets go of the sheets a scrub kept: no card shows without the bar, and they
    /// stayed for the rest of the film, as GPU textures too (plan 17 round 22). Paused, the bar
    /// stays up and so do they. A key that brings the bar back with nothing hovered fetches
    /// nothing; hovering once the bar is back fetches the sheet under the pointer again: one.
    /// </summary>
    [Fact]
    public void TheBarHidingLetsGoOfTheSheets_AndHoveringAgainFetchesOne()
    {
        var library = WithStills();
        var artwork = new PngArtworkHandler();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, (session, app) =>
        {
            int before = OpenAndScrub(session, app, library, artwork);
            var bar = session.Window.FindByAutomationId("video-controls")!.Element;
            var track = session.Window.FindByAutomationId("video-seek")!.Element.Layout.AbsoluteContentBox;

            // Paused, the bar stays past its delay, and the sheets with it.
            PlayQuietly(session, backend, 4.0);
            Assert.Equal(1f, bar.Opacity);
            Assert.InRange(SheetsHeld(app, library), 1, ApertureApp.SheetsKept);

            // Playing, the bar hides though the pointer still rests on the track, and the sheets go.
            app.Player!.Play();
            PlayQuietly(session, backend, 4.0);
            Assert.Equal(0f, bar.Opacity);
            Assert.Null(session.Window.FindByAutomationId("video-preview-card"));
            Assert.Equal(0, SheetsHeld(app, library));
            Assert.Equal(before, app.Posters.Count);

            // The pointer onto the picture, where it rests until the bar has hidden again; then a key
            // brings the bar back with nothing hovered, which fetches nothing.
            int asked = SheetRequests(artwork);
            session.Window.MoveMouse(track.X + track.Width / 2f, track.Y - 200f);
            PlayQuietly(session, backend, 4.0);
            Assert.Equal(0f, bar.Opacity);
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Right);
            session.PumpFrames(4);
            Assert.NotNull(session.Window.FindByAutomationId("player-back"));   // the title strip comes with the bar
            Assert.Equal(asked, SheetRequests(artwork));
            Assert.Equal(0, SheetsHeld(app, library));

            // Paused (the bar stays, so it cannot hide while the sheet downloads), a move onto the
            // track under the last sheet scrubbed: that one sheet is fetched again.
            app.Player!.Pause();
            session.PumpFrames(2);
            session.Window.MoveMouse(track.X + track.Width * ((ScrubPoints - 0.5f) / ScrubPoints + 0.004f),
                track.Y + track.Height / 2f);
            session.PumpFrames(2);
            session.PumpUntil(() => session.Window.FindByAutomationId("video-preview-card") is not null
                && app.Posters.PendingCount == 0, SheetLands);
            Assert.Equal(1, SheetsHeld(app, library));
            Assert.Equal(asked + 1, SheetRequests(artwork));
        }, () => backend, artwork);
    }

    private static int SheetRequests(PngArtworkHandler artwork)
    {
        lock (artwork.Requested) return artwork.Requested.Count(r => r.Contains("/Trickplay/", StringComparison.Ordinal));
    }

    /// <summary>The points along the scrubber <see cref="OpenAndScrub"/> rests on: a sheet each.</summary>
    private const int ScrubPoints = 8;

    /// <summary>
    /// Opens the film with stills, plays it paused (the bar stays up) and rests the pointer on
    /// <see cref="ScrubPoints"/> points along the scrubber, each until its still shows, checking
    /// at each that the cache holds no more sheets than the preview keeps. Returns how many
    /// pictures the cache held before playback.
    /// </summary>
    private static int OpenAndScrub(HeadlessSession session, ApertureApp app, FakeMediaLibrary library, PngArtworkHandler artwork)
    {
        PumpUntilShown(session, "Films");
        session.Window.FindByAutomationId("rail-films")!.Click();
        PumpUntilShown(session, "Stonereach");
        session.Window.FindByAutomationId("card-m1")!.Click();
        PumpUntilShown(session, "Stonereach is a fixture.");
        session.PumpUntil(() => app.Posters.PendingCount == 0, SheetLands);
        session.PumpFrames(2);
        int before = app.Posters.Count;

        session.Window.FindByAutomationId("detail-play")!.Click();
        for (int i = 0; i < 10; i++) session.PumpFrame();
        app.Player!.Pause();
        session.PumpFrames(2);

        // 98 sheets of 100 s; the points are 20 minutes apart, so each is under a sheet of its own.
        var track = session.Window.FindByAutomationId("video-seek")!.Element.Layout.AbsoluteContentBox;
        for (int k = 0; k < ScrubPoints; k++)
        {
            session.Window.MoveMouse(track.X + track.Width * (k + 0.5f) / ScrubPoints, track.Y + track.Height / 2f);
            session.PumpFrames(2);
            session.PumpUntil(() => session.Window.FindByAutomationId("video-preview-card") is not null
                && app.Posters.PendingCount == 0, SheetLands);
            Assert.InRange(SheetsHeld(app, library), 1, ApertureApp.SheetsKept);
        }
        return before;
    }

    /// <summary>How many of the film with stills' sheets the cache holds.</summary>
    private static int SheetsHeld(ApertureApp app, FakeMediaLibrary library) =>
        Enumerable.Range(0, 98).Count(i =>
            app.Posters.TryPeek(library.TrickplayTileUrl("m1", 320, i)!.ToString(), out _, out _));

    [Fact]
    public void AChapterShowsThePictureTheServerExtractedForIt()
    {
        var artwork = new PngArtworkHandler(320, 180);
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(WithStills(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");
            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            app.ToggleChapters();
            session.PumpUntil(() => session.Window.FindByAutomationId("chapter-0-still") is not null,
                TimeSpan.FromSeconds(5));

            Assert.NotNull(session.Window.FindByAutomationId("chapter-1-still"));
            Assert.Contains(artwork.Requested, r => r.Contains("/Images/Chapter/1", StringComparison.Ordinal));
            // The picture is named for what it is, so a reader is not told "image".
            Assert.True(Shows(session, "The Room, at"), session.Window.DumpAccessibilityTree());
        }, () => backend, artwork);
    }

    [Fact]
    public void AFilmWithNoStillsShowsChaptersAsTheyAlwaysWere()
    {
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        // m2 has chapters but no image tags, and no trickplay at all.
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Soldrift");
            session.Window.FindByAutomationId("card-m2")!.Click();
            PumpUntilShown(session, "Soldrift is a fixture.");
            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();

            app.ToggleChapters();
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.True(Shows(session, "The Ocean"), session.Window.DumpAccessibilityTree());
            Assert.Null(session.Window.FindByAutomationId("chapter-0-still"));
            Assert.Null(app.TrickplayFrame(TimeSpan.FromMinutes(2)));
        }, () => backend);
    }

    // ── Artwork sizes ────────────────────────────────────────────────────

    /// <summary>
    /// Answers each artwork request with a PNG of the size it asked for (its fillWidth or
    /// fillHeight; a backdrop 16:9, anything else 2:3), so a test can tell which size a card
    /// is drawing. Requests whose URL contains <see cref="Hold"/> wait for
    /// <see cref="Release"/>, so a test can look at a card while its new picture is still on
    /// the way; setting <see cref="Hold"/> again holds the next ones.
    ///
    /// <para>A held request waits with its PNG already made, so what a test waits out after
    /// <see cref="Release"/> is the app's own work (the decode, the picture going in place) and
    /// not this handler's as well. Each size is made once for the whole run: a 2,176 by 1,224 PNG
    /// took 60 ms to make alone and up to 6.2 s on two cores beside 40 busy loops, when it was
    /// made after the release.</para>
    /// </summary>
    private sealed class SizedArtworkHandler : HttpMessageHandler
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Width, int Height), byte[]> Pngs = new();

        private TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<string> _requested = [];
        private string? _hold;

        public string? Hold
        {
            get => _hold;
            set
            {
                _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _hold = value;
            }
        }

        public void Release() => _released.TrySetResult();

        public bool Asked(string text)
        {
            lock (_requested) return _requested.Any(r => r.Contains(text, StringComparison.Ordinal));
        }

        public int Count(string text)
        {
            lock (_requested) return _requested.Count(r => r.Contains(text, StringComparison.Ordinal));
        }

        public string Log()
        {
            lock (_requested) return string.Join("\n", _requested);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.PathAndQuery;
            lock (_requested) _requested.Add(url);
            var released = _released;
            bool held = Hold is { } hold && url.Contains(hold, StringComparison.Ordinal);
            var png = Pngs.GetOrAdd(SizeAsked(url), static size => Png(size.Width, size.Height));
            if (held) await released.Task.WaitAsync(ct);

            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(png),
            };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return response;
        }

        /// <summary>The size a request asks for: its fillWidth, or its fillHeight alone, and the
        /// other side from the picture's shape.</summary>
        private static (int Width, int Height) SizeAsked(string url)
        {
            static int? Asked(string url, string name) =>
                System.Text.RegularExpressions.Regex.Match(url, name + @"=(\d+)") is { Success: true } m
                    ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
            // Width over height, as a fraction: a backdrop 16:9, anything else a 2:3 poster.
            var (across, down) = url.Contains("/Images/Backdrop", StringComparison.Ordinal) ? (16, 9) : (2, 3);
            if (Asked(url, "fillHeight") is { } h && Asked(url, "fillWidth") is null)
                return ((h * across + down - 1) / down, h);
            int width = Asked(url, "fillWidth") ?? 100;
            return (width, (width * down + across - 1) / across);
        }

        private static byte[] Png(int width, int height)
        {
            using var bitmap = new SkiaSharp.SKBitmap(width, height);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            canvas.Clear(new SkiaSharp.SKColor(90, 60, 40));
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }
    }

    /// <summary>The picture a card is drawing, or null while it shows its placeholder. Artwork
    /// is the image that covers its box; icons (the placeholder, the watched tick) fit theirs.</summary>
    private static HultUI.Core.Rendering.IImageSource? CardPicture(HeadlessSession session, string automationId) =>
        session.Window.FindByAutomationId(automationId) is { } card
            ? Descendants(card.Element).OfType<HultUI.Core.Elements.ImageElement>()
                .FirstOrDefault(i => i.Fit == HultUI.Core.Layout.ImageFit.Cover)?.Source
            : null;

    private static IEnumerable<HultUI.Core.Elements.Element> Descendants(HultUI.Core.Elements.Element element)
    {
        foreach (var child in element.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    [Fact]
    public void ArtworkIsAskedForAtTheWindowsScaleAndAgainWhenTheScaleChanges()
    {
        var artwork = new SizedArtworkHandler();
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.PumpUntil(() => CardPicture(session, "card-m1") is { IsLoaded: true }, TimeSpan.FromSeconds(5));

            // At 100 % a poster card 168 wide asks for 168 pixels: one per screen pixel, not
            // the four that a fixed "twice the width" held.
            Assert.True(artwork.Asked("/Items/m1/Images/Primary?tag=tag-m1&fillWidth=168"), artwork.Log());
            Assert.False(artwork.Asked("fillWidth=336"), artwork.Log());
            var old = CardPicture(session, "card-m1")!;
            Assert.Equal(168f, old.IntrinsicSize.Width);

            // The window moves to a 150 % monitor: the card asks again at 252. Until that
            // lands it keeps drawing the old picture rather than going blank.
            artwork.Hold = "fillWidth=252";
            session.Window.SetScale(1.5f);
            session.PumpUntil(() => artwork.Asked("/Items/m1/Images/Primary?tag=tag-m1&fillWidth=252"),
                TimeSpan.FromSeconds(5));
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Equal(1.5f, app.ArtworkScale);
            Assert.Same(old, CardPicture(session, "card-m1"));

            // Once it lands the card draws it, and the 100 % picture is gone from memory
            // rather than kept beside its replacement.
            artwork.Release();
            session.PumpUntil(() => CardPicture(session, "card-m1") is { IntrinsicSize.Width: 252f },
                TimeSpan.FromSeconds(5));
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.False(old.IsLoaded, "the 100 % picture was kept after its replacement landed");
            Assert.False(app.Posters.HasRetired, "pictures fetched for 100 % are still held");
        }, artwork: artwork);
    }

    [Fact]
    public void APictureWiderThanItsCardIsAskedForByHeight()
    {
        var library = Library();
        library.NextUpIds.Add("e5");
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Next up");
            session.PumpUntil(() => app.Posters.PendingCount == 0 && artwork.Asked("/Items/e5/"),
                TimeSpan.FromSeconds(5));

            // An episode's picture is a 16:9 still. On a 2:3 poster card its height decides
            // the cover fit, so the card asks for the card's height in pixels: by width it
            // would arrive 168 x 95 and be drawn 2.7 times too large.
            Assert.True(artwork.Asked("/Items/e5/Images/Primary?tag=tag-e5&fillHeight=252"), artwork.Log());
            // A still card is the still's own shape: by width, as a poster card is.
            Assert.True(artwork.Asked("/Items/e1/Images/Primary?tag=tag-e1&fillWidth=300"), artwork.Log());
            Assert.False(artwork.Asked("&fillWidth=168&fillHeight"), artwork.Log());
        }, artwork: artwork);
    }

    /// <summary>The picture across the top of an item page — the widest cover-fit image on
    /// it — and the box it is laid out in.</summary>
    private static HultUI.Core.Elements.ImageElement? Hero(HeadlessSession session) =>
        session.Window.FindByAutomationId("detail") is { } page
            ? Descendants(page.Element).OfType<HultUI.Core.Elements.ImageElement>()
                .Where(i => i.Fit == HultUI.Core.Layout.ImageFit.Cover)
                .MaxBy(i => i.Layout.AbsoluteBorderBox.Width)
            : null;

    /// <summary>How long a hero may take, in real time, to be asked for at a new size or to land: the
    /// build that asks, the decode of a picture 2,176 or more pixels wide and the frame that draws it,
    /// work the session's clock does not drive. In a CI run's first minute, beside the other suites on
    /// two cores, a released 2,176-wide hero had not landed after five seconds (run 49663899471); on two
    /// cores beside 40 busy loops it took up to 6.3 s. Generous, because a hero that is never asked for
    /// again, or never swaps, fails here either way, and a wait that ends as soon as it holds never
    /// waits it out.</summary>
    private static readonly TimeSpan HeroLands = TimeSpan.FromSeconds(30);

    [Fact]
    public void AHeroIsAskedForAtTheDevicePixelsItCoversAndAgainWhenTheyOutgrowIt()
    {
        var library = Library();
        library.Update(library.Item("m1")! with { BackdropImageTag = "bd-m1" });
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            const string Backdrop = "/Items/m1/Images/Backdrop?tag=bd-m1&";
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: > 400f },
                HeroLands);

            // At 100 % the hero is the view beside the rail, 1,376 wide in a 1,440 window: it
            // asks for its width in device pixels, rounded up to a 128-pixel step.
            var box = LayoutProbe.Painted(Hero(session)!);
            Assert.Equal(1376f, box.Width);
            Assert.Equal(1408, ApertureApp.HeroPixels(box.Width, 1f));
            Assert.True(artwork.Asked(Backdrop + "fillWidth=1408"), artwork.Log());
            var old = Hero(session)!.Source!;
            Assert.Equal(1408f, old.IntrinsicSize.Width);

            // At 150 % it covers 2,064 device pixels: it asks again at 2,176 — not the layout
            // width it used to ask for at any scale, 0.7 source pixels per screen pixel — and
            // keeps drawing the old picture until the new one lands.
            artwork.Hold = "fillWidth=2176";
            session.Window.SetScale(1.5f);
            session.PumpUntil(() => artwork.Asked(Backdrop + "fillWidth=2176"), HeroLands);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Same(old, Hero(session)!.Source);
            artwork.Release();
            session.PumpUntil(() => Hero(session)!.Source is { IntrinsicSize.Width: 2176f }, HeroLands);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.False(old.IsLoaded, "the 100 % hero was kept after its replacement landed");
            Assert.True(Hero(session)!.Source!.IntrinsicSize.Width >= LayoutProbe.Painted(Hero(session)!).Width * 1.5f);

            // A window widened by a few pixels still has a source pixel for every screen pixel:
            // nothing is asked for.
            int asked = artwork.Count("/Images/Backdrop");
            session.Window.SetClientSize(1460, 900);
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.Equal(1396f, LayoutProbe.Painted(Hero(session)!).Width);
            Assert.Equal(asked, artwork.Count("/Images/Backdrop"));

            // Widened past the step (1,576 wide: 2,364 device pixels), the 2,176 picture would
            // be drawn larger than it is: it asks again, and the old picture stays up until the
            // new one lands, then goes.
            var narrower = Hero(session)!.Source!;
            artwork.Hold = "fillWidth=2432";
            session.Window.SetClientSize(1640, 900);
            session.PumpUntil(() => artwork.Asked(Backdrop + "fillWidth=2432"), HeroLands);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Same(narrower, Hero(session)!.Source);
            artwork.Release();
            session.PumpUntil(() => Hero(session)!.Source is { IntrinsicSize.Width: 2432f }, HeroLands);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.False(narrower.IsLoaded, "the narrower hero was kept after its replacement landed");
            Assert.False(app.Posters.HasRetired, "a hero size the window has left is still held");
        }, artwork: artwork);
    }

    [Fact]
    public void OnlyTheLastFewHeroesAreKept()
    {
        var library = Library();
        string[] pages = ["m1", "m2", "m3", "s1", "se1"];
        foreach (var id in pages)
            library.Update(library.Item(id)! with { BackdropImageTag = "bd-" + id });
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            var heroes = new List<HultUI.Core.Rendering.IImageSource>();
            foreach (var id in pages)
            {
                app.Navigate(new Route(ApertureView.Detail, id, id));
                session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: > 400f } s
                    && !heroes.Contains(s), TimeSpan.FromSeconds(5));
                heroes.Add(Hero(session)!.Source!);
            }
            Assert.Equal(5, ApertureApp.HeroesKept + 1);

            // Five pages in, the first page's hero is no longer held; the four after it are.
            session.PumpUntil(() => !heroes[0].IsLoaded, TimeSpan.FromSeconds(5));
            Assert.False(heroes[0].IsLoaded, "the hero of a page five back is still held");
            Assert.All(heroes.Skip(1), h => Assert.True(h.IsLoaded, "a hero of the last four pages was dropped"));

            // Back on the second page, its hero is still there; on the first it is asked
            // for again.
            int asked = artwork.Count("/Images/Backdrop");
            for (int i = 0; i < 3; i++) app.GoBack();
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Same(heroes[1], Hero(session)!.Source);
            Assert.Equal(asked, artwork.Count("/Images/Backdrop"));
            app.GoBack();
            session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: > 400f },
                TimeSpan.FromSeconds(5));
            Assert.Equal(asked + 1, artwork.Count("/Images/Backdrop"));
        }, artwork: artwork);
    }

    /// <summary>
    /// Heroes are kept by their bytes as well as by their count. At 150 % a hero in a 1,440 by 900
    /// window keeps 2,176 by 718 of its 2,176 by 1,224 picture, 6.0 MB of pixels (and a texture as
    /// big on a GPU), so only the page on screen and the one behind it fit: over six pages the
    /// heroes held stay at two, as when each was its whole picture in twice the bytes. The
    /// one let go is disposed on the build that lets it go, with nothing left to download that
    /// would make a retired picture go. Its page opened again asks for it again and draws it.
    /// </summary>
    [Fact]
    public void HeroesAreKeptByTheirBytesAndOneLetGoIsFreedAtOnce()
    {
        var library = new FakeMediaLibrary().AddLibrary("movies", "Films", LibraryKind.Movies);
        string[] pages = ["h1", "h2", "h3", "h4", "h5", "h6"];
        foreach (var id in pages)
        {
            library.AddMovie(id, "Film " + id, "movies");
            // A backdrop and nothing else to fetch: once the hero has landed, nothing lands again.
            library.Update(library.Item(id)! with { BackdropImageTag = "bd-" + id, PrimaryImageTag = null });
        }
        const long HeroBytes = 2176L * 718 * 4;
        Assert.True(2 * HeroBytes <= ApertureApp.HeroBytesKept && 3 * HeroBytes > ApertureApp.HeroBytesKept);
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            session.Window.SetScale(1.5f);
            var heroes = new List<HultUI.Core.Rendering.IImageSource>();
            foreach (var id in pages)
            {
                app.Navigate(new Route(ApertureView.Detail, id, id));
                session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: 2176f } s
                    && !heroes.Contains(s), TimeSpan.FromSeconds(5));
                heroes.Add(Hero(session)!.Source!);
                session.PumpFrame();
                Assert.Equal(0, app.Posters.PendingCount);
                Assert.Equal(Math.Min(heroes.Count, ApertureApp.HeroesAlwaysKept), heroes.Count(h => h.IsLoaded));
                Assert.True(heroes[^1].IsLoaded && heroes[Math.Max(0, heroes.Count - 2)].IsLoaded,
                    "the hero on screen or the one behind it was let go");
            }

            // Back once: the page behind draws its hero without asking for it.
            int asked = artwork.Count("/Images/Backdrop");
            app.GoBack();
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Same(heroes[^2], Hero(session)!.Source);
            Assert.Equal(asked, artwork.Count("/Images/Backdrop"));

            // Back again: that page's hero was let go, so it is asked for again and drawn; once it
            // is in, the page furthest back lets go of its own.
            app.GoBack();
            session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: 2176f } s
                && !heroes.Contains(s), TimeSpan.FromSeconds(5));
            session.PumpFrame();
            Assert.Equal(asked + 1, artwork.Count("/Images/Backdrop"));
            Assert.Equal(1376f, LayoutProbe.Painted(Hero(session)!).Width);
            Assert.False(heroes[^1].IsLoaded, "three heroes of 6 MB were kept");
            Assert.True(heroes[^2].IsLoaded);
        }, artwork: artwork);
    }

    /// <summary>
    /// A hero keeps only the rows of its picture its box can show. The box is never taller than 420
    /// and the picture covers it by its width, centred, so only its middle rows are ever drawn: at
    /// 150 % in a 1,440 by 900 window a 2,176 by 1,224 backdrop keeps 718 rows (714 that the tallest
    /// box at the step below can show, and 2 at each end for the filter), and so does a film whose
    /// 2:3 poster is its hero (2,176 by 3,264). Each still covers its box by its width, there and in a
    /// taller window, and so does the picture that stands in while a narrower window's lands.
    /// </summary>
    [Fact]
    public void AHeroKeepsOnlyTheRowsItsBoxCanShow()
    {
        var library = Library();
        library.Update(library.Item("m1")! with { BackdropImageTag = "bd-m1" });
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            session.Window.SetScale(1.5f);
            void CoveredByItsWidth(string where)
            {
                var hero = Hero(session)!;
                var box = LayoutProbe.Painted(hero);
                var size = hero.Source!.IntrinsicSize;
                float shown = box.Height * size.Width / box.Width;
                Assert.True(shown <= size.Height - 2 * PosterCache.BandMargin,
                    $"{where}: the box shows {shown} rows of a picture {size.Height} high");
            }

            // m1 has a backdrop (16:9); m2 has none, and its 2:3 poster is its hero.
            HultUI.Core.Rendering.IImageSource? previous = null;
            foreach (var id in new[] { "m1", "m2" })
            {
                app.Navigate(new Route(ApertureView.Detail, id, id));
                session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: 2176f } s
                    && s != previous && app.Posters.PendingCount == 0, TimeSpan.FromSeconds(5));
                previous = Hero(session)!.Source;
                var size = previous!.IntrinsicSize;
                Assert.Equal((2176f, 718f), (size.Width, size.Height));
                Assert.Equal(396f, LayoutProbe.Painted(Hero(session)!).Height);
                CoveredByItsWidth(id);
            }
            Assert.True(artwork.Asked("/Items/m2/Images/Primary?tag=tag-m2&fillWidth=2176"), artwork.Log());

            // Taller, the box is 420 high, the most it gets: the same picture still covers it.
            var kept = Hero(session)!.Source!;
            session.Window.SetClientSize(1440, 1000);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Equal(420f, LayoutProbe.Painted(Hero(session)!).Height);
            Assert.Same(kept, Hero(session)!.Source);
            CoveredByItsWidth("taller");

            // Narrower past a step (1,296 wide: 1,944 device pixels), the picture for 2,048 is on its
            // way: the 2,176 one stands in, and still covers the box by its width.
            artwork.Hold = "fillWidth=2048";
            session.Window.SetClientSize(1360, 1000);
            session.PumpUntil(() => artwork.Asked("fillWidth=2048"), TimeSpan.FromSeconds(5));
            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.Same(kept, Hero(session)!.Source);
            CoveredByItsWidth("standing in");
            artwork.Release();
            session.PumpUntil(() => Hero(session)!.Source is { IntrinsicSize.Width: 2048f }, TimeSpan.FromSeconds(5));
            CoveredByItsWidth("narrower");
        }, artwork: artwork);
    }

    [Fact]
    public void AHeroInANarrowWindowIsAskedForByHeight()
    {
        var library = Library();
        library.Update(library.Item("m1")! with { BackdropImageTag = "bd-m1" });
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            // 636 x 396 is narrower than 16:9, so the backdrop's height decides the cover fit:
            // by width it would arrive 640 x 360 and be drawn larger than it is.
            session.Window.SetClientSize(700, 900);
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: > 400f },
                TimeSpan.FromSeconds(5));
            Assert.Equal(396f, LayoutProbe.Painted(Hero(session)!).Height);
            Assert.True(artwork.Asked("/Items/m1/Images/Backdrop?tag=bd-m1&fillHeight=512"), artwork.Log());
            Assert.False(artwork.Asked("/Items/m1/Images/Backdrop?tag=bd-m1&fillWidth"), artwork.Log());
        }, artwork: artwork);
    }

    /// <summary>
    /// The scrim in from the hero's left covers 70 % of it and fades out on the way: it ended at
    /// 15 % of the ground's colour, so where it stopped the picture brightened at once, a seam
    /// down the hero (luma 144 → 169 on a real film's backdrop). It ends at nothing.
    /// </summary>
    [Fact]
    public void TheHerosLeftScrimFadesOutWithoutASeam()
    {
        var library = Library();
        library.Update(library.Item("m1")! with { BackdropImageTag = "bd-m1" });
        var artwork = new SizedArtworkHandler();
        Host(library, (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            session.PumpUntil(() => Hero(session)?.Source is { IsLoaded: true, IntrinsicSize.Width: > 400f },
                TimeSpan.FromSeconds(5));
            for (int i = 0; i < 3; i++) session.PumpFrame();

            // A row across the scrim's right edge, high in the hero, where only the picture (one
            // flat colour here) and the two scrims are.
            var box = LayoutProbe.Painted(Hero(session)!);
            float edge = box.X + box.Width * 0.7f;
            int y = (int)(box.Y + box.Height * 0.2f);
            using var image = session.Window.CapturePixels();
            using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
            int largest = 0, at = 0;
            for (int x = (int)edge - 12; x < (int)edge + 12; x++)
            {
                SkiaSharp.SKColor a = bitmap.GetPixel(x, y), b = bitmap.GetPixel(x + 1, y);
                int step = Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));
                if (step > largest) (largest, at) = (step, x);
            }
            // Past the edge the hero is as at its far right: the scrim really ends here.
            SkiaSharp.SKColor past = bitmap.GetPixel((int)edge + 20, y), far = bitmap.GetPixel((int)(box.X + box.Width) - 10, y);
            Assert.True(Math.Abs(past.Red - far.Red) <= 1 && Math.Abs(past.Green - far.Green) <= 1,
                $"past the scrim's edge the hero is {past}, at its far right {far}");
            Assert.True(largest <= 2, $"the hero brightens by {largest} levels from {bitmap.GetPixel(at, y)} at x {at} to {bitmap.GetPixel(at + 1, y)} (the scrim ends at {edge:0.#})");
        }, artwork: artwork);
    }

    // ── Streaming quality ────────────────────────────────────────────────

    [Fact]
    public void AQualityCeilingIsAskedForAndTakesEffectOnWhatIsPlaying()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            PumpUntilShown(session, "Stonereach is a fixture.");

            session.Window.FindByAutomationId("detail-play")!.Click();
            for (int i = 0; i < 10; i++) session.PumpFrame();
            // No ceiling by default: the file as it is.
            Assert.Contains("StartPlayback(m1, at=0:00:00)", library.Calls);
            Assert.False(app.Playback!.Transcoding);

            app.SetMaxStreamingKbps(2_000);
            for (int i = 0; i < 10; i++) session.PumpFrame();

            // Re-opened under the new ceiling rather than waiting for the next film.
            Assert.Contains(library.Calls, c => c.Contains("max=2000000", StringComparison.Ordinal));
            Assert.Equal("m1", app.PlayingItem!.Id);
            Assert.True(app.Playback!.Transcoding);
            Assert.Equal(2_000, app.Settings.Data.MaxStreamingKbps);
        }, () => backend);
    }

    [Fact]
    public void TheQualityChoiceIsWhereTheOtherPlaybackFactsAre()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-settings")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();

            var chip = session.Window.FindByAutomationId("settings-quality");
            Assert.NotNull(chip);
            Assert.Contains("Original", chip!.Name);

            app.SetMaxStreamingKbps(4_000);
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.Contains("4 Mbps", session.Window.FindByAutomationId("settings-quality")!.Name);
        });
    }

    // ── Quick Connect ────────────────────────────────────────────────────

    [Fact]
    public void TheFrontDoorOffersACodeAndWantsAnAddressFirst()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.SignOut(keepAccount: false);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            var code = session.Window.FindByAutomationId("connect-quickconnect");
            Assert.NotNull(code);

            // No address, so there is no server to ask — and the form says which field.
            code!.Click();
            for (int i = 0; i < 4; i++) session.PumpFrame();

            Assert.False(app.QuickConnectActive, "an attempt started without a server to ask");
            Assert.True(Shows(session, "Enter your server's address"), session.Window.DumpAccessibilityTree());
            Assert.Null(session.Window.FindByAutomationId("quickconnect-panel"));
        });
    }

    [Fact]
    public void AnAbandonedCodeLeavesTheFormAsItWas()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.SignOut(keepAccount: false);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            session.Window.FindByAutomationId("connect-address")!.Click();
            session.Window.TypeText("jellyfin.example");
            for (int i = 0; i < 4; i++) session.PumpFrame();

            // State, not frames: the attempt is abandoned before any build runs it, so
            // this test never asks a name server about anything.
            app.BeginQuickConnect();
            Assert.True(app.QuickConnectActive);

            app.CancelQuickConnect();
            Assert.False(app.QuickConnectActive);
            Assert.Null(app.QuickConnectCode);

            for (int i = 0; i < 4; i++) session.PumpFrame();
            Assert.NotNull(session.Window.FindByAutomationId("connect-password"));
            Assert.Null(session.Window.FindByAutomationId("quickconnect-panel"));
        });
    }

    [Fact]
    public void ACodeAttemptAgainstNothingPutsTheFormBackWithASentence()
    {
        Host(Library(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.SignOut(keepAccount: false);
            for (int i = 0; i < 6; i++) session.PumpFrame();

            // A scheme and nothing else: it fails in the address walk, before a socket.
            session.Window.FindByAutomationId("connect-address")!.Click();
            session.Window.TypeText("http://");
            for (int i = 0; i < 4; i++) session.PumpFrame();

            app.BeginQuickConnect();
            for (int i = 0; i < 6; i++) session.PumpFrame();

            Assert.False(app.QuickConnectActive);
            Assert.Null(app.QuickConnectCode);
            // The complaint is the sentence itself, not a line about what a host answered.
            Assert.True(Shows(session, "That isn't an address"), session.Window.DumpAccessibilityTree());
            Assert.NotNull(session.Window.FindByAutomationId("connect-password"));
        });
    }
}
