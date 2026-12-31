using Aperture;
using Aperture.Core;
using Aperture.Core.Requests;
using Aperture.Core.Testing;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Headless;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// The request server inside the app, hosted headless over a <see cref="FakeMediaLibrary"/>
/// and a <see cref="FakeRequestServer"/>: that the rail grows its two doors, that a shelf
/// card for something the library has opens the library's page, that asking for a film or
/// some seasons sends what was asked, and that someone who approves requests can.
/// </summary>
public class RequestServerHostTests
{
    private static FakeMediaLibrary Library()
    {
        var library = new FakeMediaLibrary()
            .AddLibrary("movies", "Films", LibraryKind.Movies)
            .AddLibrary("shows", "Series", LibraryKind.TvShows);
        library.AddMovie("0123456789abcdef0123456789abcdef", "Stonereach", "movies", 1979, 162);
        return library;
    }

    private static FakeRequestServer Requests(RequestPermission permissions = RequestPermission.Request,
        RequestServerInfo? info = null)
    {
        var server = new FakeRequestServer(info, new RequestUser(1, "tester", permissions));
        server.AddMovie(603, "The Lattice", 1999, shelves: [DiscoverShelf.Trending, DiscoverShelf.PopularMovies]);
        server.AddMovie(1398, "Stonereach", 1979, Availability.Available, "0123456789abcdef0123456789abcdef",
            DiscoverShelf.Trending);
        server.AddSeries(1399, "Crown of Ash", 2011, seasons:
        [
            new DiscoverSeason(1, "Season 1", 10, 2011, Availability.Available, Availability.Unknown),
            new DiscoverSeason(2, "Season 2", 10, 2012, Availability.Unknown, Availability.Unknown),
            new DiscoverSeason(3, "Season 3", 10, 2013, Availability.Unknown, Availability.Unknown),
        ], shelves: [DiscoverShelf.PopularSeries]);
        return server;
    }

    private static void Host(FakeMediaLibrary library, IRequestServer? requests, Action<HeadlessSession, ApertureApp> body,
        Func<HultUI.Media.IMediaBackend>? backends = null, Action<ApertureSettings>? setup = null,
        HttpMessageHandler? artwork = null)
    {
        using var session = HeadlessSession.Create(1440, 900);
        var settingsPath = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"), "settings.json");
        ApertureApp? app = null;
        try
        {
            var settings = new ApertureSettings(new InMemoryCredentialStore(), settingsPath);
            setup?.Invoke(settings);
            app = new ApertureApp(session.Application, session.Window.Window, settings, library,
                backends: backends, posterHttp: new HttpClient(artwork ?? new NoArtwork()), requests: requests);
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

    private sealed class NoArtwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    /// <summary>No artwork either, but says what was asked for.</summary>
    private sealed class RecordingArtwork : HttpMessageHandler
    {
        private readonly List<string> _asked = [];

        public bool Asked(string text)
        {
            lock (_asked) return _asked.Any(a => a.Contains(text, StringComparison.Ordinal));
        }

        public string Log()
        {
            lock (_asked) return string.Join("\n", _asked);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (_asked) _asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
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

    private static void PumpUntilShown(HeadlessSession session, string text, int maxFrames = 12)
    {
        for (int i = 0; i < maxFrames && !Shows(session, text); i++) session.PumpFrame();
        Assert.True(Shows(session, text), $"\"{text}\" never appeared.\n{session.Window.DumpAccessibilityTree()}");
    }

    private static void Pump(HeadlessSession session, int frames = 6)
    {
        for (int i = 0; i < frames; i++) session.PumpFrame();
    }

    private static void Click(HeadlessSession session, string automationId)
    {
        var element = session.Window.FindByAutomationId(automationId);
        Assert.True(element is not null, $"no \"{automationId}\" on screen.\n{session.Window.DumpAccessibilityTree()}");
        element!.Click();
        Pump(session);
    }

    // ── The doors ────────────────────────────────────────────────────────

    [Fact]
    public void WithoutARequestServerTheRailHasNoDiscoverButton()
    {
        Host(Library(), null, (session, _) =>
        {
            PumpUntilShown(session, "Films");
            Assert.Null(session.Window.FindByAutomationId("rail-discover"));
            Assert.Null(session.Window.FindByAutomationId("rail-requests"));
        });
    }

    [Fact]
    public void DiscoverShowsTheShelvesWithWhereEachTitleStands()
    {
        Host(Library(), Requests(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            Assert.Equal(ApertureView.Discover, app.Current.View);

            PumpUntilShown(session, "Trending");
            Assert.True(Shows(session, "Popular films"));
            Assert.True(Shows(session, "Popular series"));
            // The badge's words ride on the card's accessible name.
            Assert.True(Shows(session, "Stonereach, film, 1979, in your library"), session.Window.DumpAccessibilityTree());
        });
    }

    [Fact]
    public void ATitleTheLibraryHasOpensTheLibrarysOwnPage()
    {
        Host(Library(), Requests(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "Trending");

            Click(session, "discover-card-movie:1398");
            Assert.Equal(ApertureView.Detail, app.Current.View);
            Assert.Equal("0123456789abcdef0123456789abcdef", app.Current.Id);
        });
    }

    [Fact]
    public void TheConnectButtonOnSettingsTakesAClick()
    {
        // It sits at the right-hand end of its card, and the settings page has a max
        // width: the layout engine used to clamp the page and lay the card out at the
        // window's width, which put the button outside the page's bounds — drawn, lit,
        // and out of the pointer's reach. Shipped that way in 1.1.0.
        Host(Library(), null, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.Settings));
            Pump(session);

            Click(session, "settings-requests-connect");

            // No address typed, so the click's whole effect is the form saying so.
            Assert.Equal(ApertureFailureKind.Invalid, app.RequestConnectFailure?.Kind);
            PumpUntilShown(session, "Enter Jellyseerr's address");

            var button = session.Window.FindByAutomationId("settings-requests-connect")!.Element;
            var card = session.Window.FindByAutomationId("settings-requests-connect")!.Element.Parent!.Parent!;
            Assert.True(button.Layout.AbsoluteBorderBox.Right <= card.Layout.AbsoluteBorderBox.Right,
                "the button is drawn outside its card");
            Assert.True(card.Layout.Width <= 720, $"the card is {card.Layout.Width} wide on a 720 page");
        });
    }

    [Fact]
    public void ASessionTheServerEndedLeavesDiscoverRatherThanStrandingItThere()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            requests.FailWith = new ApertureFailure(ApertureFailureKind.Unauthorized, "401 Unauthorized", 401);
            Click(session, "rail-discover");
            Pump(session, 10);

            // The session is gone, and so are the doors to it — and the page behind one.
            Assert.Null(app.RequestServer);
            Assert.Null(session.Window.FindByAutomationId("rail-discover"));
            Assert.Equal(ApertureView.Home, app.Current.View);
            // Jellyfin is untouched: a request server ending its session signs nobody out.
            Assert.Equal(ApertureStage.Browsing, app.Stage);
            Assert.Equal(ApertureFailureKind.Unauthorized, app.RequestConnectFailure?.Kind);
        });
    }

    // ── Asking for things ────────────────────────────────────────────────

    [Fact]
    public void RequestingAFilmSendsItAndThePageSaysItIsWaiting()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "Trending");

            Click(session, "discover-card-movie:603");
            Assert.Equal(ApertureView.DiscoverTitle, app.Current.View);
            PumpUntilShown(session, "The Lattice is a fixture film.");

            Click(session, "discover-request");
            Assert.Contains("Request(movie:603)", requests.Calls);
            PumpUntilShown(session, "Requested, waiting for approval");
            // Asked for already: the button is gone rather than offering a second request.
            Assert.Null(session.Window.FindByAutomationId("discover-request"));
        });
    }

    [Fact]
    public void ATitlesHeroIsAskedForAtTheTmdbSizeItsDevicePixelsNeed()
    {
        var artwork = new RecordingArtwork();
        Host(Library(), Requests(), (session, app) =>
        {
            // 700 wide, the hero is 636 x 396: narrower than 16:9, so its height decides the
            // cover fit — 512 device pixels high, 911 wide — and TMDB's size for that is w1280,
            // where the window's width alone asked for w780.
            session.Window.SetClientSize(700, 900);
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            session.PumpUntil(() => artwork.Asked("/backdrop-603.jpg"), TimeSpan.FromSeconds(5));
            Assert.True(artwork.Asked("/t/p/w1280/backdrop-603.jpg"), artwork.Log());

            // 1,000 wide at 100 % the hero is 936 wide, 1,024 device pixels: w1280 still.
            session.Window.SetClientSize(1000, 900);
            for (int i = 0; i < 4; i++) session.PumpFrame();
            // At 150 % it covers 1,404: w1280 would be drawn at 0.9 source pixels per screen
            // pixel, so it asks for w1920 — the most TMDB serves short of a 4K original.
            session.Window.SetScale(1.5f);
            session.PumpUntil(() => artwork.Asked("/t/p/w1920/backdrop-603.jpg"), TimeSpan.FromSeconds(5));
            Assert.False(artwork.Asked("/t/p/w780/backdrop-603.jpg"), artwork.Log());
            Assert.False(artwork.Asked("/t/p/original/"), artwork.Log());
        }, artwork: artwork);
    }

    [Fact]
    public void ASeriesAsksWhichSeasonsAndOffersOnlyTheOnesNotAlreadyIn()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            // Straight to the page: the series shelf is the third, below the fold of an
            // unscrolled headless window, where a synthesized click lands on nothing.
            app.Navigate(new Route(ApertureView.DiscoverTitle, "tv:1399", "Crown of Ash"));
            PumpUntilShown(session, "Crown of Ash is a fixture series.");

            Click(session, "discover-request");
            PumpUntilShown(session, "Request 2 seasons");
            // Season 1 is in the library: not a choice, so not a checkbox.
            Assert.Null(session.Window.FindByAutomationId("season-pick-1"));
            Assert.NotNull(session.Window.FindByAutomationId("season-pick-2"));

            Click(session, "season-pick-3");   // untick the last one
            PumpUntilShown(session, "Request 1 season");

            Click(session, "season-picker-confirm");
            Assert.Contains("Request(tv:1399 s2)", requests.Calls);
            Assert.Equal(Availability.Pending, requests.Title("tv:1399")!.Seasons[1].Availability);
            Assert.Equal(Availability.Unknown, requests.Title("tv:1399")!.Seasons[2].Availability);
        });
    }

    [Fact]
    public void SomeoneWhoMayNotRequestIsNotOfferedTheButton()
    {
        Host(Library(), Requests(RequestPermission.None), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "Trending");
            Click(session, "discover-card-movie:603");
            PumpUntilShown(session, "The Lattice is a fixture film.");
            Assert.Null(session.Window.FindByAutomationId("discover-request"));
        });
    }

    // ── Deciding ─────────────────────────────────────────────────────────

    [Fact]
    public void AManagerSeesWaitingRequestsOnTheRailAndApprovesOneFromTheList()
    {
        var requests = Requests(RequestPermission.ManageRequests | RequestPermission.Request);
        var waiting = requests.AddPendingRequest("movie:603");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Requests, 1 waiting");

            Click(session, "rail-requests");
            Assert.Equal(ApertureView.Requests, app.Current.View);
            PumpUntilShown(session, "The Lattice, requested by anna, waiting for approval");

            Click(session, $"request-{waiting.Id}-approve");
            Assert.Contains($"Approve({waiting.Id})", requests.Calls);
            // Approving does not also open the title under the button.
            Assert.Equal(ApertureView.Requests, app.Current.View);
            PumpUntilShown(session, "The Lattice, requested by anna, on its way");
            Assert.Equal(Availability.Processing, requests.Title("movie:603")!.Item.Availability);
        });
    }

    [Fact]
    public void SomeoneWhoCannotApproveSeesOnlyTheirOwnRequestsAndNoVerbs()
    {
        var requests = Requests();
        requests.AddPendingRequest("movie:603");   // anna's
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Assert.False(Shows(session, "waiting"), "the rail counted requests this user cannot act on");
            Click(session, "rail-requests");
            PumpUntilShown(session, "No requests here");
            Assert.Contains("GetRequests(All,mine,0)", requests.Calls);
        });
    }

    // ── Search ───────────────────────────────────────────────────────────

    [Fact]
    public void ASearchTheLibraryCannotAnswerOffersWhatCanBeRequested()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.Search));
            app.SetSearchTerm("Lattice");
            PumpUntilShown(session, "Nothing in your library matches");
            PumpUntilShown(session, "Not in your library");
            Assert.NotNull(session.Window.FindByAutomationId("discover-card-movie:603"));
            Assert.Contains("Search(Lattice)", requests.Calls);
        });
    }

    [Fact]
    public void ASearchLeavesOutWhatTheLibraryAlreadyShows()
    {
        Host(Library(), Requests(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.Search));
            app.SetSearchTerm("Stonereach");
            PumpUntilShown(session, "1 result in your library");
            Pump(session);
            // The request server knows Stonereach too, as available — it is not offered twice.
            Assert.Null(session.Window.FindByAutomationId("discover-card-movie:1398"));
        });
    }

    // ── Slice 7b ─────────────────────────────────────────────────────────

    /// <summary>The library, with Crown of Ash in it — season 1 only, and the TMDB id
    /// Jellyfin scraped for it, which is what joins it to the request server's record.</summary>
    private static FakeMediaLibrary LibraryWithSeries()
    {
        var library = Library();
        library.AddItem(new MediaItem
        {
            Id = "got", Name = "Crown of Ash", Kind = MediaKind.Series, TmdbId = 1399, ChildCount = 1,
            Overview = "Seven noble families fight.",
        }, "shows");
        library.AddItem(new MediaItem
        {
            Id = "got-s1", Name = "Season 1", Kind = MediaKind.Season, SeriesId = "got",
            SeriesName = "Crown of Ash", IndexNumber = 1, ChildCount = 10,
        }, "got");
        return library;
    }

    [Fact]
    public void ASeriesInTheLibraryOffersTheSeasonsItIsMissing()
    {
        var requests = Requests();
        Host(LibraryWithSeries(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.Detail, "got", "Crown of Ash"));
            // Seasons 2 and 3 are the request server's and not the library's.
            PumpUntilShown(session, "Request Seasons 2–3");
            Assert.Contains("GetDetail(tv:1399)", requests.Calls);
            Assert.DoesNotContain(requests.Calls, c => c.StartsWith("GetRecommendations", StringComparison.Ordinal));

            Click(session, "detail-request-seasons");
            Assert.Equal(ApertureView.DiscoverTitle, app.Current.View);
            Assert.Equal("tv:1399", app.Current.Id);
            // The picker is open on arrival, with exactly the missing seasons ticked.
            PumpUntilShown(session, "Request 2 seasons");
        });
    }

    [Fact]
    public void ALibrarySeriesSaysWhichSeasonsAreAlreadyAskedFor()
    {
        var requests = Requests();
        requests.AddPendingRequest("tv:1399", [2]);
        Host(LibraryWithSeries(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.Detail, "got", "Crown of Ash"));
            PumpUntilShown(session, "Season 2 requested, waiting for approval");
            // Only the season nobody has asked for is offered.
            PumpUntilShown(session, "Request Season 3");
        });
    }

    [Fact]
    public void ALibraryItemWithoutATmdbIdAsksTheRequestServerNothing()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.Detail, "0123456789abcdef0123456789abcdef", "Stonereach"));
            PumpUntilShown(session, "Stonereach is a fixture.");
            Assert.DoesNotContain(requests.Calls, c => c.StartsWith("GetDetail", StringComparison.Ordinal));
            Assert.Null(session.Window.FindByAutomationId("detail-request-seasons"));
        });
    }

    [Fact]
    public void ADownloadShowsHowFarItHasGotOnTheTitleAndInTheList()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.AutoApprove | RequestPermission.ManageRequests);
        requests.RequestAsync(new NewRequest(DiscoverKind.Movie, 603, [])).GetAwaiter().GetResult();
        requests.SetDownloads("movie:603",
            [new DownloadProgress("The.Lattice.1999.mkv", 1000, 250, "downloading", TimeSpan.FromMinutes(12), null)]);
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "Downloading · 75% · about 12 min left");

            // The title page keeps re-reading itself while something downloads…
            Assert.True(app.RefreshingProgress);

            Click(session, "rail-requests");
            PumpUntilShown(session, "The Lattice, requested by tester, on its way, downloading 75% · about 12 min left");
        });
    }

    [Fact]
    public void ATitleWithNothingDownloadingIsNotPolled()
    {
        Host(Library(), Requests(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "The Lattice is a fixture film.");
            // …and one with nothing on its way costs the server nothing after it has loaded.
            Assert.False(app.RefreshingProgress);
        });
    }

    [Fact]
    public void ASpentAllowanceDisablesRequestAndSaysWhy()
    {
        var requests = Requests();
        requests.Quotas = new RequestQuotas(
            new RequestQuota(5, 7, 5, 0, Restricted: true),
            new RequestQuota(null, 7, 0, null, false));
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "No film requests left this week (the limit is 5)");

            var button = (HultUI.Core.Elements.ButtonElement)session.Window.FindByAutomationId("discover-request")!.Element;
            Assert.False(button.IsEnabled);
            Click(session, "discover-request");
            Pump(session);
            Assert.DoesNotContain(requests.Calls, c => c.StartsWith("Request(", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void ARationedSeriesPickerTicksNoMoreThanTheAllowance()
    {
        var requests = Requests();
        requests.Quotas = new RequestQuotas(
            new RequestQuota(null, 7, 0, null, false),
            new RequestQuota(3, 7, 2, 1, false));
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "tv:1399", "Crown of Ash"));
            PumpUntilShown(session, "1 of 3 season requests left this week");   // under the button, before opening it
            Click(session, "discover-request");
            PumpUntilShown(session, "Request 1 season");

            // Ticking the other one is more than the allowance: said, and not sent.
            Click(session, "season-pick-3");
            PumpUntilShown(session, "Only 1 left this week — untick some");
            var confirm = (HultUI.Core.Elements.ButtonElement)session.Window.FindByAutomationId("season-picker-confirm")!.Element;
            Assert.False(confirm.IsEnabled);
        });
    }

    [Fact]
    public void TheServersHideAvailableSwitchLeavesTheLibrarysTitlesOffTheShelves()
    {
        var requests = Requests(info: new RequestServerInfo("http://jellyseerr.test:5055", "Jellyseerr", "2.7.3",
            HideAvailable: true));
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "The Lattice, film, 1999");
            Assert.Null(session.Window.FindByAutomationId("discover-card-movie:1398"));   // Stonereach: in the library
        });
    }

    // ── Slice 7b, second half ────────────────────────────────────────────

    [Fact]
    public void DiscoverFollowsTheAdministratorsLayout()
    {
        var requests = Requests();
        requests.AddGenre(DiscoverKind.Movie, 18, "Drama", "movie:603", "movie:1398");
        requests.Layout =
        [
            new DiscoverSlider(1, SliderKind.PopularTv, null, null, Enabled: true, Order: 0),
            new DiscoverSlider(2, SliderKind.Trending, null, null, Enabled: false, Order: 1),
            new DiscoverSlider(3, SliderKind.MovieGenres, null, null, Enabled: true, Order: 2),
            new DiscoverSlider(4, SliderKind.Studios, null, null, Enabled: true, Order: 3),
        ];
        requests.AddCustomRow(new DiscoverSlider(5, SliderKind.MovieKeyword, "Mind-benders", "4565", true, 4), "movie:603");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "Popular series");
            Assert.True(Shows(session, "Films by genre"));
            Assert.True(Shows(session, "Mind-benders"));   // a custom row, by the name it was given
            Assert.False(Shows(session, "Trending"), "a disabled row was drawn");
            // Studios come from the list compiled in, as the server's web page draws them —
            // there is nothing to ask the server for until one is opened.
            Assert.NotNull(session.Window.FindByAutomationId("company-movie-2"));
            Assert.DoesNotContain(requests.Calls, c => c.StartsWith("DiscoverCompany", StringComparison.Ordinal));

            Click(session, "genre-movie-18");
            Assert.Equal(ApertureView.DiscoverGenre, app.Current.View);
            PumpUntilShown(session, "The Lattice, film, 1999");
            Assert.Contains("DiscoverGenre(Movie,18,1)", requests.Calls);
        });
    }

    [Fact]
    public void ARowWithMoreThanItsFirstPageOffersSeeAll()
    {
        var requests = Requests();
        requests.SliderPageSize = 1;   // so two titles make two pages
        requests.AddMovie(604, "The Lattice Reloaded", 2003, shelves: [DiscoverShelf.PopularMovies]);
        requests.Layout = [new DiscoverSlider(1, SliderKind.PopularMovies, null, null, Enabled: true, Order: 0)];
        requests.AddCustomRow(new DiscoverSlider(5, SliderKind.MovieKeyword, "Mind-benders", "4565", true, 1),
            "movie:603", "movie:604");
        requests.AddCustomRow(new DiscoverSlider(6, SliderKind.TvGenre, "Dramas", "18", true, 2), "tv:1399");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Mind-benders");
            // Built-in or custom alike; only a row whose first page is all of it has
            // nothing more to see.
            PumpUntilShown(session, "See all of Popular films");
            Assert.Null(session.Window.FindByAutomationId("discover-row-slider-6-see-all"));

            Click(session, "discover-row-slider-5-see-all");
            Assert.Equal(ApertureView.DiscoverAll, app.Current.View);
            Assert.Equal("5", app.Current.Id);
            PumpUntilShown(session, "The Lattice, film, 1999");
            Assert.False(Shows(session, "The Lattice Reloaded"));

            Click(session, "see-all-view-more");
            PumpUntilShown(session, "The Lattice Reloaded, film, 2003");
            Assert.Contains("GetSlider(MovieKeyword,5,p2)", requests.Calls);

            // Back is Discover, with the rail still saying so.
            app.GoBack();
            Pump(session);
            Assert.Equal(ApertureView.Discover, app.Current.View);
        });
    }

    [Fact]
    public void ABuiltInRowsSeeAllPagesThroughTheShelf()
    {
        var requests = Requests();
        requests.SliderPageSize = 1;
        requests.AddMovie(604, "The Lattice Reloaded", 2003, shelves: [DiscoverShelf.PopularMovies]);
        requests.Layout = [new DiscoverSlider(1, SliderKind.PopularMovies, null, null, Enabled: true, Order: 0)];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Popular films");
            Click(session, "discover-row-slider-1-see-all");
            Assert.Equal(ApertureView.DiscoverAll, app.Current.View);
            PumpUntilShown(session, "The Lattice, film, 1999");
            Click(session, "see-all-view-more");
            PumpUntilShown(session, "The Lattice Reloaded, film, 2003");
            Assert.Contains("GetSlider(PopularMovies,1,p2)", requests.Calls);
        });
    }

    [Fact]
    public void TheWatchlistsSeeAllIsTheWholeWatchlistAvailableTitlesIncluded()
    {
        // The administrator hides what is available — which thins shelves, never a record.
        var requests = Requests(info: new RequestServerInfo("http://jellyseerr.test:5055", "Jellyseerr", "2.7.3",
            HideAvailable: true));
        requests.SliderPageSize = 1;
        requests.AddToWatchlist("movie:603");
        requests.AddToWatchlist("movie:1398");   // Stonereach: available
        requests.Layout = [new DiscoverSlider(3, SliderKind.Watchlist, null, null, Enabled: true, Order: 0)];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Your watchlist");
            Click(session, "discover-row-watchlist-see-all");
            PumpUntilShown(session, "The Lattice, film, 1999");
            Click(session, "see-all-view-more");
            PumpUntilShown(session, "Stonereach");
            Assert.Contains("GetWatchlist(p2)", requests.Calls);
            Assert.DoesNotContain(requests.Calls, c => c.StartsWith("GetSlider(Watchlist", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void RecentRequestsSeeAllIsTheRequestsListShowingEverything()
    {
        var requests = Requests(RequestPermission.ManageRequests | RequestPermission.Request);
        requests.AddPendingRequest("movie:603");
        requests.Layout = [new DiscoverSlider(2, SliderKind.RecentRequests, null, null, Enabled: true, Order: 0)];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            // Left on a narrower list since the last visit.
            app.SetRequestListFilter(RequestFilter.Failed);
            app.SetRequestListMine(true);
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Recent requests");
            Click(session, "discover-row-requests-see-all");
            Assert.Equal(ApertureView.Requests, app.Current.View);
            Assert.Equal(RequestFilter.All, app.RequestListFilter);
            Assert.False(app.RequestListMine);
            PumpUntilShown(session, "The Lattice, requested by anna, waiting for approval");
        });
    }

    [Fact]
    public void YourRequestsSeeAllIsYourOwnRequests()
    {
        // Someone who cannot approve sees the same row as "Your requests" — and its "See all"
        // is the Requests list, which for them is only ever their own.
        var requests = Requests();
        requests.RequestAsync(new NewRequest(DiscoverKind.Movie, 603, [])).GetAwaiter().GetResult();
        requests.AddPendingRequest("tv:1399");   // anna's
        requests.Layout = [new DiscoverSlider(2, SliderKind.RecentRequests, null, null, Enabled: true, Order: 0)];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Your requests");
            Click(session, "discover-row-requests-see-all");
            Assert.Equal(ApertureView.Requests, app.Current.View);
            PumpUntilShown(session, "The Lattice, requested by tester");
            Assert.False(Shows(session, "requested by anna"), "someone else's request on a user's own list");
            Assert.Contains("GetRequests(All,mine,0)", requests.Calls);
        });
    }

    [Fact]
    public void RecentlyAddedIsDrawnForWhomTheServerDrawsIt()
    {
        DiscoverSlider[] layout =
        [
            new(1, SliderKind.RecentlyAdded, null, null, Enabled: true, Order: 0),
            new(2, SliderKind.PopularMovies, null, null, Enabled: true, Order: 1),
        ];
        foreach (var (permissions, drawn) in new[]
        {
            (RequestPermission.Request, false),
            (RequestPermission.Request | RequestPermission.RecentView, true),
            (RequestPermission.ManageRequests, true),
        })
        {
            var requests = Requests(permissions);
            requests.AddRecentlyAdded("movie:1398");
            requests.Layout = [.. layout];
            Host(Library(), requests, (session, app) =>
            {
                PumpUntilShown(session, "Films");
                Click(session, "rail-discover");
                PumpUntilShown(session, "Popular films");
                Assert.True(drawn == Shows(session, "Recently added"), $"{permissions}: drawn should be {drawn}");
            });
        }
    }

    [Fact]
    public void RecentlyAddedIsNeverThinnedByTheHideAvailableSwitch()
    {
        // Every title in it is available: the switch would leave nothing.
        var requests = Requests(RequestPermission.ManageRequests,
            new RequestServerInfo("http://jellyseerr.test:5055", "Jellyseerr", "2.7.3", HideAvailable: true));
        requests.SliderPageSize = 1;
        requests.AddMovie(1399_000, "Bellmaker's Year", 1966, Availability.Available, "bellmaker", []);
        requests.AddRecentlyAdded("movie:1398", "movie:1399000");
        requests.Layout = [new DiscoverSlider(1, SliderKind.RecentlyAdded, null, null, Enabled: true, Order: 0)];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "Recently added");
            Assert.NotNull(session.Window.FindByAutomationId("discover-card-movie:1398"));

            // And its "See all" pages through the rest, still unthinned.
            Click(session, "discover-row-slider-1-see-all");
            PumpUntilShown(session, "Stonereach");
            Click(session, "see-all-view-more");
            PumpUntilShown(session, "Bellmaker's Year");
            Assert.Contains("GetSlider(RecentlyAdded,1,p2)", requests.Calls);
        });
    }

    [Fact]
    public void AGenreRowTooLongForOnePageOffersEveryGenreAtOnce()
    {
        var requests = Requests();
        string[] names = ["Action", "Comedy", "Drama", "Horror", "Romance", "Thriller", "Western", "War"];
        for (int i = 0; i < names.Length; i++) requests.AddGenre(DiscoverKind.Movie, 100 + i, names[i], "movie:603");
        requests.AddGenre(DiscoverKind.Tv, 200, "Animation", "tv:1399");   // one: fits, nothing more to see
        requests.Layout =
        [
            new DiscoverSlider(1, SliderKind.MovieGenres, null, null, Enabled: true, Order: 0),
            new DiscoverSlider(2, SliderKind.TvGenres, null, null, Enabled: true, Order: 1),
        ];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Films by genre");
            Assert.True(Shows(session, "Series by genre"));
            Assert.Null(session.Window.FindByAutomationId("discover-row-genres-2-see-all"));
            // The row shows one page of them; the others are a page turn away.
            Assert.Null(session.Window.FindByAutomationId("genre-movie-107"));

            Click(session, "discover-row-genres-1-see-all");
            Assert.Equal(ApertureView.DiscoverGenres, app.Current.View);
            Assert.Equal("movie", app.Current.Id);
            PumpUntilShown(session, "War films");
            // All eight at once, each opening its genre as on the row.
            for (int i = 0; i < names.Length; i++)
                Assert.NotNull(session.Window.FindByAutomationId($"genre-movie-{100 + i}"));
            Assert.False(Shows(session, "Animation series"), "a series genre on the films page");
            Click(session, "genre-movie-107");
            Assert.Equal(ApertureView.DiscoverGenre, app.Current.View);
            Assert.Equal("movie:107", app.Current.Id);
        });
    }

    [Fact]
    public void StudiosAndNetworksSeeAllShowsEveryOneAtOnce()
    {
        var requests = Requests();
        requests.Layout =
        [
            new DiscoverSlider(1, SliderKind.Studios, null, null, Enabled: true, Order: 0),
            new DiscoverSlider(2, SliderKind.Networks, null, null, Enabled: true, Order: 1),
        ];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "See all of Studios");
            PumpUntilShown(session, "See all of Networks");
            // The rows show a page of logos; A24, the last studio, is a page turn away.
            Assert.Null(session.Window.FindByAutomationId("company-movie-41077"));

            Click(session, "discover-row-studios-1-see-all");
            Assert.Equal(ApertureView.DiscoverCompanies, app.Current.View);
            foreach (var studio in DiscoverCompanies.Studios)
                Assert.NotNull(session.Window.FindByAutomationId($"company-movie-{studio.Id}"));
            Assert.Null(session.Window.FindByAutomationId("company-tv-213"));   // no networks here
            Click(session, "company-movie-41077");
            Assert.Equal(ApertureView.DiscoverCompany, app.Current.View);
            Assert.Equal("movie:41077", app.Current.Id);

            app.GoBack();
            app.GoBack();
            Pump(session);
            Click(session, "discover-row-networks-2-see-all");
            Assert.Equal("tv", app.Current.Id);
            foreach (var network in DiscoverCompanies.Networks)
                Assert.NotNull(session.Window.FindByAutomationId($"company-tv-{network.Id}"));
        });
    }

    [Fact]
    public void SeeAllForARowNoLongerInTheLayoutSaysSo()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverAll, "99", "Mind-benders"));
            PumpUntilShown(session, "That row is gone");
            Assert.DoesNotContain(requests.Calls, c => c.StartsWith("GetSlider(", StringComparison.Ordinal)
                                                      && c.Contains(",99", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void AStreamingServiceRowIsDrawnByTheNameItWasGiven()
    {
        var requests = Requests();
        requests.Layout = [new DiscoverSlider(1, SliderKind.PopularMovies, null, null, Enabled: true, Order: 0)];
        requests.AddCustomRow(new DiscoverSlider(7, SliderKind.TvStreaming, "On Netflix", "SE,8", true, 1), "tv:1399");
        requests.AddCustomRow(new DiscoverSlider(8, SliderKind.MovieStreaming, "On Disney+", "SE,337", false, 2), "movie:603");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "On Netflix");
            Assert.NotNull(session.Window.FindByAutomationId("discover-card-tv:1399"));
            Assert.Contains("GetSlider(TvStreaming,7)", requests.Calls);
            // Switched off by the administrator: not asked for, not drawn.
            Assert.False(Shows(session, "On Disney+"));
            Assert.DoesNotContain("GetSlider(MovieStreaming,8)", requests.Calls);
        });
    }

    [Fact]
    public void ANetworkCardOpensItsSeriesAPageAtATime()
    {
        var requests = Requests();
        requests.AddCompanyTitles(DiscoverKind.Tv, 213, "tv:1399");
        requests.Layout =
        [
            new DiscoverSlider(1, SliderKind.Networks, null, null, Enabled: true, Order: 0),
            new DiscoverSlider(2, SliderKind.Studios, null, null, Enabled: false, Order: 1),
        ];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Click(session, "rail-discover");
            PumpUntilShown(session, "Networks");
            // Named for what it opens; the logo is decoration.
            PumpUntilShown(session, "Netflix series");
            Assert.Null(session.Window.FindByAutomationId("company-movie-2"));   // Studios is switched off

            Click(session, "company-tv-213");
            Assert.Equal(ApertureView.DiscoverCompany, app.Current.View);
            Assert.Equal("tv:213", app.Current.Id);
            PumpUntilShown(session, "Crown of Ash");
            Assert.Contains("DiscoverCompany(Tv,213,1)", requests.Calls);
            Assert.True(Shows(session, "Netflix series"));   // the page's heading
        });
    }

    [Fact]
    public void ANameInTheCastOpensEverythingTheyAreIn()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "Fixture Actor as The Lead");
            Click(session, "cast-9603");
            Assert.Equal(ApertureView.DiscoverPerson, app.Current.View);
            PumpUntilShown(session, "Fixture Actor is a fixture actor.");
            PumpUntilShown(session, "The Lattice, film, 1999");
        });
    }

    [Fact]
    public void AWatchlistedTitleIsMarkedAndHasARowOfItsOwn()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "Add to your watchlist");
            Click(session, "discover-watchlist");
            Assert.Contains("Watchlist(movie:603)", requests.Calls);
            PumpUntilShown(session, "On your watchlist");

            Click(session, "rail-discover");
            PumpUntilShown(session, "Your watchlist");
        });
    }

    [Fact]
    public void SomeoneWhoMayChooseSendsTheServerQualityAndFolderTheyPicked()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.RequestAdvanced);
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "The Lattice is a fixture film.");
            Click(session, "discover-request-options");
            // The chips say what the server would use: its default profile and folder.
            PumpUntilShown(session, "Quality: HD-1080p");
            PumpUntilShown(session, "Folder: /media/movies");

            Click(session, "request-options-confirm");
            var sent = Assert.Single(requests.SentOptions);
            Assert.Equal(new RequestOptions(0, 4, "/media/movies"), sent);
        });
    }

    [Fact]
    public void SomeoneWhoMayNotChooseIsNotOfferedTheChoices()
    {
        Host(Library(), Requests(), (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "The Lattice is a fixture film.");
            Assert.Null(session.Window.FindByAutomationId("discover-request-options"));
        });
    }

    [Fact]
    public void AProblemIsReportedFromThePlayerAgainstTheRequestServersRecord()
    {
        var library = Library();
        // Stonereach, as Jellyfin scraped it: the TMDB id is what finds it on the request server.
        library.Update(library.Item("0123456789abcdef0123456789abcdef")! with { TmdbId = 1398 });
        var requests = Requests(RequestPermission.Request | RequestPermission.CreateIssues);
        var backend = new HultUI.Media.Testing.FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Play(library.Item("0123456789abcdef0123456789abcdef")!, TimeSpan.Zero);
            Pump(session, 10);
            Assert.NotNull(app.PlayingItem);

            app.ToggleReport();
            PumpUntilShown(session, "What's wrong with Stonereach?");
            Click(session, "report-type-audio");
            Assert.True(((TextAreaElement)session.Window.FindByAutomationId("report-message")!.Element).SpellCheck);
            session.Window.FindByAutomationId("report-message")!.Element.Focus();
            session.Window.TypeText("No sound after the first reel");
            Pump(session, 2);
            // Typing a space in the report is not the player's pause key.
            Assert.NotNull(app.PlayingItem);

            Click(session, "report-send");
            var issue = Assert.Single(requests.Reports);
            Assert.Equal(IssueType.Audio, issue.Type);
            Assert.Equal(100_000 + 1398, issue.MediaId);   // the server's record, not TMDB's number
            Assert.Equal("No sound after the first reel", issue.Message);
            Assert.False(app.ReportOpen);
        }, () => backend);
    }

    [Fact]
    public void ARequestThatArrivesIsAnnouncedOnceAndNotOnTheFirstLook()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.AutoApprove);
        requests.RequestAsync(new NewRequest(DiscoverKind.Movie, 603, [])).GetAwaiter().GetResult();
        requests.AddMovie(604, "The Lattice Reloaded", 2003, shelves: []);
        requests.RequestAsync(new NewRequest(DiscoverKind.Movie, 604, [])).GetAwaiter().GetResult();
        requests.Arrive("movie:604", "reloaded");   // already here before the first look
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");

            app.CheckArrivalsAsync().GetAwaiter().GetResult();
            Pump(session, 3);
            Assert.False(Shows(session, "is in your library"), "the first look announced what was already there");

            requests.Arrive("movie:603", "lattice");
            app.CheckArrivalsAsync().GetAwaiter().GetResult();
            PumpUntilShown(session, "The Lattice is in your library");

            // And only once.
            Pump(session, 400);   // past the toast
            app.CheckArrivalsAsync().GetAwaiter().GetResult();
            Pump(session, 3);
            Assert.False(Shows(session, "The Lattice is in your library"));
        });
    }

    [Fact]
    public void ASeasonYouAskedForIsOneToastNotTwo()
    {
        var library = Library();
        library.AddItem(new MediaItem { Id = "sev", Name = "Overtime", Kind = MediaKind.Series, TmdbId = 95396 }, "shows");
        library.AddSeason("sev", 1, 9, watched: 9, added: library.Made.AddDays(-700));
        library.AddSeason("sev", 2, 10, watched: 10, added: library.Made.AddDays(-300));
        library.AddSeason("sev", 3, 8, added: library.Made.AddDays(-2));
        var requests = Requests(RequestPermission.Request | RequestPermission.AutoApprove);
        requests.AddSeries(95396, "Overtime", 2022);
        requests.RequestAsync(new NewRequest(DiscoverKind.Tv, 95396, [3])).GetAwaiter().GetResult();
        Host(library, requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.CheckArrivalsAsync().GetAwaiter().GetResult();   // the first look records
            Pump(session, 3);

            requests.Arrive("tv:95396", "sev");
            app.CheckArrivalsAsync().GetAwaiter().GetResult();
            PumpUntilShown(session, "Overtime is in your library");

            // The season watch finds the same season: on the row, but not said again.
            app.LookForNewSeasons();
            Pump(session, 6);
            Assert.Equal("sev", Assert.Single(app.NewSeasonNotices).SeriesId);
            Assert.Equal(0, app.NewSeasonToasts);
        });
    }

    /// <summary>A library caught up on Done Show (two seasons, both watched, still running), and a
    /// request server that has its third season out — aired five days ago, nobody asking for it.</summary>
    private static (FakeMediaLibrary, FakeRequestServer) DoneShowWithASeasonOut(
        RequestPermission permissions = RequestPermission.Request)
    {
        var library = Library();
        library.AddItem(new MediaItem
        {
            Id = "done", Name = "Done Show", Kind = MediaKind.Series, TmdbId = 77, SeriesStatus = "Continuing",
            PrimaryImageTag = "tag-done",
        }, "shows");
        library.AddSeason("done", 1, 4, watched: 4, added: library.Made.AddDays(-500));
        library.AddSeason("done", 2, 4, watched: 4, added: library.Made.AddDays(-200));
        var requests = Requests(permissions);
        var today = DateOnly.FromDateTime(DateTime.Now);
        requests.AddSeries(77, "Done Show", 2020, Availability.PartiallyAvailable, "done", seasons:
        [
            // The server has lost track of season 1: a gap the picker would offer too, and this
            // card must not.
            new DiscoverSeason(1, "Season 1", 4, 2020, Availability.Unknown, Availability.Unknown) { AirDate = today.AddDays(-700) },
            new DiscoverSeason(2, "Season 2", 4, 2021, Availability.Available, Availability.Unknown) { AirDate = today.AddDays(-300) },
            new DiscoverSeason(3, "Season 3", 6, 2026, Availability.Unknown, Availability.Unknown) { AirDate = today.AddDays(-5) },
        ]);
        return (library, requests);
    }

    private static void LookForOut(HeadlessSession session, ApertureApp app)
    {
        app.OutLookPace = TimeSpan.Zero;
        app.LookForOutSeasonsAsync().GetAwaiter().GetResult();
        Pump(session, 6);
    }

    [Fact]
    public void ASeasonOutButNotInTheLibraryHasACard_WhoseMenuAsksForJustThatSeason()
    {
        var (library, requests) = DoneShowWithASeasonOut();
        Host(library, requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            LookForOut(session, app);

            Assert.NotNull(session.Window.FindByAutomationId("out-season-done"));
            Assert.True(Shows(session, "Season 3 · 6 episodes"));
            Assert.True(Shows(session, "Not in library"));
            Assert.Equal(1, app.OutLooks);

            var card = Assert.Single(app.OutSeasonCards);
            var request = app.CardMenu(card.Series).Single(m => m.Label == "Request Season 3…");
            request.Action!();
            Pump(session, 6);
            Assert.Equal((ApertureView.DiscoverTitle, "tv:77"), (app.Current.View, app.Current.Id));
            Assert.Equal(new[] { 3 }, app.SeasonPick.Order());

            // Asked for: the card has been acted on, and leaves the row.
            app.MakeRequest(new NewRequest(DiscoverKind.Tv, 77, [3]), "Done Show");
            Pump(session, 6);
            Assert.Empty(app.OutSeasonCards);
        });
    }

    [Fact]
    public void AnOutSeasonDismissedIsNotSaidAgain_AndSomeoneWhoMayNotAskSeesNone()
    {
        var (library, requests) = DoneShowWithASeasonOut();
        Host(library, requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            LookForOut(session, app);
            var card = Assert.Single(app.OutSeasonCards);

            app.CardMenu(card.Series).Single(m => m.Label == "Dismiss").Action!();
            Pump(session, 4);
            Assert.Empty(app.OutSeasonCards);
            Assert.Null(session.Window.FindByAutomationId("out-season-done"));

            LookForOut(session, app);
            Assert.Empty(app.OutSeasonCards);
        });

        var (again, viewOnly) = DoneShowWithASeasonOut(RequestPermission.None);
        Host(again, viewOnly, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            LookForOut(session, app);
            Assert.Empty(app.OutSeasonCards);
            Assert.DoesNotContain(viewOnly.Calls, c => c.StartsWith("GetDetail", StringComparison.Ordinal));
        });
    }

    // ── The watchlist on Home ────────────────────────────────────────────

    [Fact]
    public void TheWatchlistHasARowOnHomeWhoseTitlesOpen()
    {
        var requests = Requests();
        requests.AddToWatchlist("movie:603");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your watchlist");
            Assert.Equal(ApertureView.Home, app.Current.View);

            Click(session, "discover-card-movie:603");
            Assert.Equal(ApertureView.DiscoverTitle, app.Current.View);
            Assert.Equal("movie:603", app.Current.Id);
        });
    }

    [Fact]
    public void AWatchlistLongerThanAPageHasSeeAllOnHome()
    {
        var requests = Requests();
        requests.SliderPageSize = 1;
        requests.AddMovie(604, "The Lattice Reloaded", 2003, shelves: []);
        requests.AddToWatchlist("movie:603");
        requests.AddToWatchlist("movie:604");
        // Discover's layout has no watchlist row: the list is the user's, and opens anyway.
        requests.Layout = [new DiscoverSlider(1, SliderKind.PopularMovies, null, null, Enabled: true, Order: 0)];
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "See all of Your watchlist");
            Click(session, "row-watchlist-see-all");
            Assert.Equal(ApertureView.DiscoverAll, app.Current.View);
            Assert.Equal(ApertureApp.WatchlistRouteId, app.Current.Id);
            PumpUntilShown(session, "The Lattice, film, 1999");
            Click(session, "see-all-view-more");
            PumpUntilShown(session, "The Lattice Reloaded, film, 2003");
            Assert.Contains("GetWatchlist(p2)", requests.Calls);
            Assert.False(Shows(session, "That row is gone"));
            // The row's menu is still there beside it.
            app.GoBack();
            Pump(session);
            Assert.NotNull(session.Window.FindByAutomationId("row-watchlist-menu"));
        });
    }

    [Fact]
    public void AWatchlistThatFitsItsFirstPageHasNoSeeAllOnHome()
    {
        var requests = Requests();
        requests.AddToWatchlist("movie:603");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your watchlist");
            Pump(session);
            Assert.Null(session.Window.FindByAutomationId("row-watchlist-see-all"));
            Assert.NotNull(session.Window.FindByAutomationId("row-watchlist-menu"));
        });
    }

    [Fact]
    public void AWatchlistTitleTheLibraryHasComesFirst()
    {
        var requests = Requests();
        requests.AddToWatchlist("movie:603");    // not in the library
        requests.AddToWatchlist("movie:1398");   // Stonereach: arrived, playable now
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your watchlist");
            Assert.Equal(["movie:1398", "movie:603"], app.HomeWatchlist.Select(i => i.Key));
        });
    }

    [Fact]
    public void AnEmptyWatchlistDrawsNoRow()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            Pump(session, 4);
            Assert.Contains("GetWatchlist", requests.Calls);
            Assert.False(Shows(session, "Your watchlist"));
        });
    }

    [Fact]
    public void TheWatchlistRowMovesAndHidesLikeAnyOther()
    {
        var requests = Requests();
        requests.AddToWatchlist("movie:603");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your watchlist");
            app.SetHomeRowHidden(ApertureApp.WatchlistRowKey, true);
            Pump(session);
            Assert.Null(session.Window.FindByAutomationId("discover-card-movie:603"));
            // Hidden, not forgotten: the footer offers it back.
            PumpUntilShown(session, "Show Your watchlist");
            Assert.Contains(ApertureApp.WatchlistRowKey, app.Settings.Data.HiddenHomeRows);
        });
    }

    [Fact]
    public void AddingToTheWatchlistPutsItOnHome()
    {
        var requests = Requests();
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Navigate(new Route(ApertureView.DiscoverTitle, "movie:603", "The Lattice"));
            PumpUntilShown(session, "Add to your watchlist");
            Click(session, "discover-watchlist");
            PumpUntilShown(session, "On your watchlist");

            Click(session, "rail-home");
            PumpUntilShown(session, "Your watchlist");
        });
    }
    // ── Issues ───────────────────────────────────────────────────────────

    [Fact]
    public void ReadersGetEveryonesIssuesAndReportersTheirOwn()
    {
        // Filing a report is not reading everyone's: a reporter's door is their own reports.
        Host(Library(), Requests(RequestPermission.Request | RequestPermission.CreateIssues), (session, app) =>
        {
            PumpUntilShown(session, "Your reports");
            Assert.Null(session.Window.FindByAutomationId("rail-issues"));
            Assert.NotNull(session.Window.FindByAutomationId("rail-your-reports"));
        });
        Host(Library(), Requests(RequestPermission.ViewIssues | RequestPermission.CreateIssues), (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            Assert.NotNull(session.Window.FindByAutomationId("rail-issues"));
            Assert.Null(session.Window.FindByAutomationId("rail-your-reports"));
        });
        // Neither, for someone who may only ask for things.
        Host(Library(), Requests(), (session, app) =>
        {
            PumpUntilShown(session, "Requests");
            Assert.Null(session.Window.FindByAutomationId("rail-issues"));
            Assert.Null(session.Window.FindByAutomationId("rail-your-reports"));
        });
    }

    [Fact]
    public void AReporterSeesOnlyTheirOwnReportsResolvedOnesIncluded()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.CreateIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture", byId: 1, by: "tester");
        requests.AddIssue("tv:1399", IssueType.Subtitles, "Wrong subtitles", 2, 3, IssueStatus.Resolved, byId: 1, by: "tester");
        requests.AddIssue("movie:1398", IssueType.Audio, "No sound");   // anna's
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your reports");
            Click(session, "rail-your-reports");
            Assert.Equal(ApertureView.Issues, app.Current.View);
            PumpUntilShown(session, "The Lattice, picture problem, reported by tester, open");
            // All of them by default: a resolve is news to whoever reported it.
            PumpUntilShown(session, "Crown of Ash, subtitles problem, S2 E3, reported by tester, resolved");
            Assert.False(Shows(session, "Stonereach"), "someone else's report was on a reporter's list");
            // The first look calls nothing new.
            Assert.False(Shows(session, ", new"), "the first look called a report new");
            // Their own is theirs to add to.
            Click(session, "issue-" + blocky.Id);
            PumpUntilShown(session, "Blocky picture");
            Assert.NotNull(session.Window.FindByAutomationId("issue-reply"));
        });
    }

    [Fact]
    public void AnAnswerToAReportIsNewsUntilItsReporterReadsIt()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.CreateIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture", byId: 1, by: "tester");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your reports");
            Pump(session);
            Assert.False(Shows(session, "Your reports, 1 new"));

            requests.AddComment(blocky.Id, "Swapped the file — try it now");
            app.CheckMyIssues();
            PumpUntilShown(session, "Your reports, 1 new");
            PumpUntilShown(session, "Your report on The Lattice has an answer");

            Click(session, "rail-your-reports");
            PumpUntilShown(session, "The Lattice, picture problem, reported by tester, open, 1 reply, new");

            Click(session, "issue-" + blocky.Id);
            PumpUntilShown(session, "Swapped the file — try it now");
            Pump(session);
            Assert.False(Shows(session, "Your reports, 1 new"), "reading the answer left the badge up");

            // Looking again says nothing more.
            app.CheckMyIssues();
            Pump(session);
            Assert.False(Shows(session, "Your reports, 1 new"));
        });
    }

    [Fact]
    public void AReportersOwnReplyIsNotTheirNewsButAResolveIs()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.CreateIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture", byId: 1, by: "tester");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your reports");
            app.Navigate(new Route(ApertureView.Issue, blocky.Id.ToString(), "The Lattice"));
            PumpUntilShown(session, "Blocky picture");
            Assert.True(((TextAreaElement)session.Window.FindByAutomationId("issue-reply")!.Element).SpellCheck);
            session.Window.FindByAutomationId("issue-reply")!.Element.Focus();
            session.Window.TypeText("Only in the dark scenes");
            Pump(session, 2);
            Click(session, "issue-send");
            Assert.Contains($"CommentOnIssue({blocky.Id},Only in the dark scenes)", requests.Calls);
            PumpUntilShown(session, "Only in the dark scenes");

            app.CheckMyIssues();
            Pump(session);
            Assert.False(Shows(session, "Your reports, 1 new"), "the reporter's own reply counted as news");

            // Someone else resolving it is.
            app.GoBack();
            requests.User = new RequestUser(2, FakeRequestServer.OtherUser, RequestPermission.ManageIssues);
            requests.SetIssueStatusAsync(blocky.Id, IssueStatus.Resolved).GetAwaiter().GetResult();
            requests.User = new RequestUser(1, "tester", RequestPermission.Request | RequestPermission.CreateIssues);
            app.CheckMyIssues();
            PumpUntilShown(session, "Your report on The Lattice was resolved");
            PumpUntilShown(session, "Your reports, 1 new");
        });
    }

    [Fact]
    public void WhatAReporterHasReadIsKeptWithTheirRequestServerAccount()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.CreateIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture", byId: 1, by: "tester");
        requests.AddComment(blocky.Id, "Looking into it");   // answered before the first look
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Your reports");
            Pump(session);
            var account = app.Settings.RequestServerFor("test-server-id")!;
            // The first look records what is there, answer included, without calling it new.
            var seen = Assert.Single(account.SeenIssues!);
            Assert.Equal((blocky.Id, 2, false), (seen.Id, seen.Comments, seen.Resolved));
            Assert.False(Shows(session, "Your reports, 1 new"));

            requests.AddComment(blocky.Id, "Fixed");
            app.CheckMyIssues();
            PumpUntilShown(session, "Your reports, 1 new");
            app.Navigate(new Route(ApertureView.Issue, blocky.Id.ToString(), "The Lattice"));
            PumpUntilShown(session, "Fixed");
            Pump(session);
            Assert.Equal(3, Assert.Single(account.SeenIssues!).Comments);
        }, setup: settings => settings.RememberRequestServer(new RequestServerAccountData
        {
            JellyfinServerId = "test-server-id",
            Address = "http://jellyseerr.test:5055",
            Auth = RequestServerAuth.Session,
            UserId = 1,
            UserName = "tester",
        }, "session-cookie"));
    }

    [Fact]
    public void NewsSaysWhatChanged()
    {
        var issue = new MediaIssue
        {
            Id = 4, Type = IssueType.Audio, Status = IssueStatus.Resolved, Kind = DiscoverKind.Movie, TmdbId = 603,
            Title = "The Lattice",
            Comments = [new IssueComment(1, "a", 1, "tester", default), new IssueComment(2, "b", 2, "anna", default)],
        };
        var filed = new SeenIssue { Id = 4, Comments = 1, Resolved = false };
        Assert.Equal("Your report on The Lattice was answered and resolved", ApertureApp.NewsPhrase(issue, filed));
        Assert.Equal("Your report on The Lattice was resolved",
            ApertureApp.NewsPhrase(issue, new SeenIssue { Id = 4, Comments = 2 }));
        Assert.Equal("Your report on The Lattice was reopened",
            ApertureApp.NewsPhrase(issue with { Status = IssueStatus.Open }, new SeenIssue { Id = 4, Comments = 2, Resolved = true }));
        Assert.Equal("Your report on The Lattice has an answer",
            ApertureApp.NewsPhrase(issue with { Status = IssueStatus.Open }, filed));
    }

    [Fact]
    public void AnIssueManagerSeesOpenReportsOnTheRailAndResolvesOneFromTheList()
    {
        var requests = Requests(RequestPermission.ManageIssues | RequestPermission.Request);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture");
        requests.AddIssue("tv:1399", IssueType.Subtitles, "Wrong subtitles", 2, 3, IssueStatus.Resolved);
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues, 1 open");

            Click(session, "rail-issues");
            Assert.Equal(ApertureView.Issues, app.Current.View);
            PumpUntilShown(session, "The Lattice, picture problem, reported by anna, open");
            // The list starts at the open ones.
            Assert.False(Shows(session, "Crown of Ash"), "a resolved report was on the open list");

            Click(session, $"issue-{blocky.Id}-resolve");
            Assert.Contains($"SetIssueStatus({blocky.Id},Resolved)", requests.Calls);
            // Resolving does not also open the report under the button.
            Assert.Equal(ApertureView.Issues, app.Current.View);
            PumpUntilShown(session, "No open reports");
            Assert.False(Shows(session, "1 open"), "the badge still counted the resolved report");

            Click(session, "issues-filter-resolved");
            PumpUntilShown(session, "Crown of Ash, subtitles problem, S2 E3, reported by anna, resolved");
            PumpUntilShown(session, "The Lattice, picture problem, reported by anna, resolved");
        });
    }

    [Fact]
    public void AReportOpensWithItsConversationAndAnAnswerIsSentAndResolved()
    {
        var requests = Requests(RequestPermission.ManageIssues);
        var subs = requests.AddIssue("tv:1399", IssueType.Subtitles, "Subtitles are for the wrong episode", 2, 3);
        requests.AddComment(subs.Id, "It's episode 4's", byId: 2);
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            Click(session, "rail-issues");
            PumpUntilShown(session, "1 reply");
            Click(session, "issue-" + subs.Id);
            Assert.Equal(ApertureView.Issue, app.Current.View);
            PumpUntilShown(session, "Subtitles are for the wrong episode");
            PumpUntilShown(session, "It's episode 4's");

            session.Window.FindByAutomationId("issue-reply")!.Element.Focus();
            session.Window.TypeText("Replaced them");
            Pump(session, 2);
            Assert.Equal("Replaced them", session.Window.FindByAutomationId("issue-reply")!.Value);
            Click(session, "issue-resolve");
            // The answer first, then the status — and the button said both.
            var answer = requests.Calls.IndexOf($"CommentOnIssue({subs.Id},Replaced them)");
            var resolve = requests.Calls.IndexOf($"SetIssueStatus({subs.Id},Resolved)");
            Assert.True(answer >= 0 && resolve > answer, string.Join("\n", requests.Calls));
            PumpUntilShown(session, "tester, just now: Replaced them");
            Assert.Equal(IssueStatus.Resolved, requests.Issue(subs.Id)!.Status);
            // The box is empty again, and the page offers the way back.
            Assert.Equal("", session.Window.FindByAutomationId("issue-reply")!.Value ?? "");
            Assert.NotNull(session.Window.FindByAutomationId("issue-reopen"));
        });
    }

    [Fact]
    public void AReaderWhoCannotManageSeesTheConversationButCannotAnswer()
    {
        var requests = Requests(RequestPermission.ViewIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            Assert.False(Shows(session, "1 open"), "the rail counted reports this user cannot act on");
            app.Navigate(new Route(ApertureView.Issue, blocky.Id.ToString(), "The Lattice"));
            PumpUntilShown(session, "Blocky picture");
            Assert.NotNull(session.Window.FindByAutomationId("issue-read-only"));
            Assert.Null(session.Window.FindByAutomationId("issue-reply"));
            Assert.Null(session.Window.FindByAutomationId("issue-resolve"));
        });
    }

    [Fact]
    public void AReportThatWillNotLoadSaysSoRatherThanSpinning()
    {
        var requests = Requests(RequestPermission.ManageIssues);
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            app.Navigate(new Route(ApertureView.Issue, "999", null));
            PumpUntilShown(session, "This report didn't load");
            // A missing report is not a lost session.
            Assert.NotNull(app.RequestServer);
        });
    }

    [Fact]
    public void AReportAboutATitleInTheLibraryOpensTheLibrarysPage()
    {
        var requests = Requests(RequestPermission.ManageIssues);
        var report = requests.AddIssue("movie:1398", IssueType.Audio, "No sound");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            app.Navigate(new Route(ApertureView.Issue, report.Id.ToString(), "Stonereach"));
            PumpUntilShown(session, "No sound");
            Click(session, "issue-open-library");
            Assert.Equal(ApertureView.Detail, app.Current.View);
            Assert.Equal("0123456789abcdef0123456789abcdef", app.Current.Id);
        });
    }

    // ── Typing ───────────────────────────────────────────────────────────

    /// <summary>The builds a burst of keys makes, after they and two frames have run.</summary>
    private static int Builds(HeadlessSession session, ApertureApp app, Action keys)
    {
        int before = app.Builds;
        keys();
        Pump(session, 2);
        return app.Builds - before;
    }

    private static bool Enabled(HeadlessSession session, string automationId) =>
        session.Window.FindByAutomationId(automationId)?.Element is HultUI.Core.Elements.ButtonElement { IsEnabled: true };

    /// <summary>The reply box reads only whether the reply holds anything: Reply turns on, Resolve
    /// says "Reply and resolve". A character builds the view when that flips and nothing otherwise;
    /// each one built the window, 135 KB (plan 17 round 10). What is sent is what was typed.</summary>
    [Fact]
    public void AReplyCharacter_BuildsOnlyWhenTheReplyStartsOrStopsHoldingAnything()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.ManageIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture", byId: 2, by: "anna");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            app.Navigate(new Route(ApertureView.Issue, blocky.Id.ToString(), "The Lattice"));
            PumpUntilShown(session, "Blocky picture");
            session.Window.FindByAutomationId("issue-reply")!.Element.Focus();
            Pump(session);
            Assert.False(Enabled(session, "issue-send"));

            Assert.Equal(1, Builds(session, app, () => session.Window.TypeText("O")));
            Assert.True(Enabled(session, "issue-send"));
            Assert.True(Shows(session, "Reply and resolve"));
            Assert.Equal(0, Builds(session, app, () => session.Window.TypeText("nly at nightx")));
            Assert.Equal(0, Builds(session, app, () => session.Window.PressKey(HultUI.Core.Events.KeyCode.Backspace)));
            Assert.Equal(1, Builds(session, app, () =>
            {
                session.Window.PressKey(HultUI.Core.Events.KeyCode.A, HultUI.Core.Events.KeyModifiers.Ctrl);
                session.Window.PressKey(HultUI.Core.Events.KeyCode.Delete);
            }));
            Assert.False(Enabled(session, "issue-send"));
            Assert.False(Shows(session, "Reply and resolve"));
            Assert.Equal(0, Builds(session, app, () => session.Window.TypeText("  ")));   // blank says nothing
            Assert.False(Enabled(session, "issue-send"));
            Assert.Equal(1, Builds(session, app, () => session.Window.TypeText("Only at night")));
            Assert.True(Enabled(session, "issue-send"));

            Click(session, "issue-send");
            Assert.Contains($"CommentOnIssue({blocky.Id},Only at night)", requests.Calls);
        });
    }

    /// <summary>The report's message is the reply's case: Send reads whether it holds anything (and
    /// a kind is picked), so a character builds the view only when that flips.</summary>
    [Fact]
    public void AReportCharacter_BuildsOnlyWhenTheMessageStartsOrStopsHoldingAnything()
    {
        var library = Library();
        library.Update(library.Item("0123456789abcdef0123456789abcdef")! with { TmdbId = 1398 });
        var requests = Requests(RequestPermission.Request | RequestPermission.CreateIssues);
        var backend = new HultUI.Media.Testing.FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        Host(library, requests, (session, app) =>
        {
            PumpUntilShown(session, "Films");
            app.Play(library.Item("0123456789abcdef0123456789abcdef")!, TimeSpan.Zero);
            Pump(session, 10);
            app.ToggleReport();
            PumpUntilShown(session, "What's wrong with Stonereach?");
            Click(session, "report-type-audio");
            session.Window.FindByAutomationId("report-message")!.Element.Focus();
            Pump(session);
            Assert.False(Enabled(session, "report-send"));

            Assert.Equal(1, Builds(session, app, () => session.Window.TypeText("N")));
            Assert.True(Enabled(session, "report-send"));
            Assert.Equal(0, Builds(session, app, () => session.Window.TypeText("o sound")));
            // Backspace erases here, and neither goes back nor stops the film.
            Assert.Equal(0, Builds(session, app, () => session.Window.PressKey(HultUI.Core.Events.KeyCode.Backspace)));
            Assert.Equal("No soun", session.Window.FindByAutomationId("report-message")!.Value);
            Assert.NotNull(app.PlayingItem);
            Assert.Equal(1, Builds(session, app, () =>
            {
                session.Window.PressKey(HultUI.Core.Events.KeyCode.A, HultUI.Core.Events.KeyModifiers.Ctrl);
                session.Window.PressKey(HultUI.Core.Events.KeyCode.Delete);
            }));
            Assert.False(Enabled(session, "report-send"));
            Assert.Equal(1, Builds(session, app, () => session.Window.TypeText("No sound after the first reel")));

            Click(session, "report-send");
            Assert.Equal("No sound after the first reel", Assert.Single(requests.Reports).Message);
        }, () => backend);
    }

    /// <summary>Backspace in a text field erases and stays on the page: it went back as well, out of
    /// Search or away from a half-written reply (question 27 (a); since af1546ff). Outside a field
    /// it still goes back, and so does Escape from a field.</summary>
    [Fact]
    public void BackspaceInAField_ErasesAndStays_AndOnThePageGoesBack()
    {
        var requests = Requests(RequestPermission.Request | RequestPermission.ManageIssues);
        var blocky = requests.AddIssue("movie:603", IssueType.Video, "Blocky picture", byId: 2, by: "anna");
        Host(Library(), requests, (session, app) =>
        {
            PumpUntilShown(session, "Issues");
            app.Navigate(new Route(ApertureView.Search));
            Pump(session);
            var search = session.Window.FindByAutomationId("search-input")!;
            search.Element.Focus();
            session.Window.TypeText("ab");
            Pump(session, 2);
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Backspace);
            Pump(session, 3);
            Assert.Equal(ApertureView.Search, app.Current.View);
            Assert.Equal("a", session.Window.FindByAutomationId("search-input")!.Value);

            app.Navigate(new Route(ApertureView.Issue, blocky.Id.ToString(), "The Lattice"));
            PumpUntilShown(session, "Blocky picture");
            session.Window.FindByAutomationId("issue-reply")!.Element.Focus();
            session.Window.TypeText("ab");
            Pump(session, 2);
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Backspace);
            Pump(session, 3);
            Assert.Equal(ApertureView.Issue, app.Current.View);
            Assert.Equal("a", session.Window.FindByAutomationId("issue-reply")!.Value);

            // Escape from the reply goes back, to Search.
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Escape);
            Pump(session, 3);
            Assert.Equal(ApertureView.Search, app.Current.View);

            // Backspace with no field focused goes back, to Home.
            session.Window.Window.ClearFocus();
            Pump(session, 2);
            session.Window.PressKey(HultUI.Core.Events.KeyCode.Backspace);
            Pump(session, 3);
            Assert.Equal(ApertureView.Home, app.Current.View);
        });
    }
}
