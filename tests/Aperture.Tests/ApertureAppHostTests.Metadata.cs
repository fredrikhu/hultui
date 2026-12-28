using Aperture.Core;
using Aperture.Core.Testing;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Show metadata and Refresh metadata (ApertureApp.Metadata.cs, ApertureApp.MetadataRefresh.cs): who is
/// offered them and where, what the page says, what the dialog asks the server for, and the pages reading
/// themselves again when the server is done.
/// </summary>
public partial class ApertureAppHostTests
{
    private static FakeMediaLibrary LibraryWithMetadata(bool administrator = true)
    {
        var library = Library();
        library.IsAdministrator = administrator;
        library.Metadata["m1"] = new ItemMetadata
        {
            Item = library.Item("m1")!,
            OriginalTitle = "Stenvidd", Tagline = "Further than stone.", Tags = ["quarry", "slow cinema"], Studios = ["Northlight"],
            Ids = [new ProviderId("Imdb", "tt0000001")],
            Links = [new MetadataLink("IMDb", new Uri("https://www.imdb.com/title/tt0000001"))],
            Path = "/media/films/Stonereach.mkv",
            Files =
            [
                new MediaFile
                {
                    Container = "mkv", Size = 8_000_000_000, Path = "/media/films/Stonereach.mkv",
                    Tracks =
                    [
                        new MediaFileTrack(MediaTrackKind.Video) { Width = 1920, Height = 1080, Codec = "h264", Profile = "High" },
                        new MediaFileTrack(MediaTrackKind.Audio) { Language = "Swedish", Codec = "ac3", ChannelLayout = "5.1", Default = true },
                        new MediaFileTrack(MediaTrackKind.Subtitle) { Language = "English", Codec = "subrip" },
                    ],
                },
            ],
        };
        return library;
    }

    /// <summary>Metadata with something long in every place a narrow window has to break.</summary>
    private static ItemMetadata LongMetadata(MediaItem item) => new()
    {
        Item = item, OriginalTitle = "Den långa vägen runt hamnen och tillbaka igen", Tagline = "Nothing drifts for ever.",
        Released = new DateTimeOffset(1972, 3, 20, 0, 0, 0, TimeSpan.Zero), CriticRating = 92,
        Studios = ["Northlight Pictures International", "Studio Alder"], Countries = ["Sweden", "France"],
        Tags = ["space station", "memory", "based on a novel", "slow cinema"],
        Ids = [new ProviderId("Imdb", "tt0000001"), new ProviderId("TmdbCollection", "1022790")],
        Links = [new MetadataLink("IMDb", new Uri("https://www.imdb.com/title/tt0000001")), new MetadataLink("TheTVDB", new Uri("https://thetvdb.com/1"))],
        LockedFields = ["Overview", "OfficialRating"],
        Files =
        [
            new MediaFile
            {
                Name = "Soldrift.1972.Remux-2160p.HEVC.Dolby.Vision.TrueHD.Atmos.7.1", Container = "mkv", Size = 63_700_000_000, BitRate = 54_200_000,
                Path = "/media/films/Soldrift.(1972)/Soldrift.1972.Remux-2160p.HEVC.Dolby.Vision.TrueHD.Atmos.7.1-NOBODY.mkv",
                Tracks =
                [
                    new MediaFileTrack(MediaTrackKind.Video) { Width = 3840, Height = 1634, Codec = "hevc", Profile = "Main 10", FrameRate = 23.976, DynamicRange = "Dolby Vision with HDR10", BitDepth = 10, PixelFormat = "yuv420p10le" },
                    new MediaFileTrack(MediaTrackKind.Audio) { Language = "Swedish", Codec = "truehd", Profile = "Dolby TrueHD + Dolby Atmos", ChannelLayout = "7.1", Default = true },
                    new MediaFileTrack(MediaTrackKind.Subtitle) { Language = "English", Codec = "PGSSUB", Title = "For the hard of hearing", HearingImpaired = true },
                ],
            },
        ],
    };

    private static void OpenFilm(HeadlessSession session, ApertureApp app, string id = "m1", string name = "Stonereach")
    {
        app.Navigate(new Route(ApertureView.Detail, id, name));
        for (int i = 0; i < 10 && session.Window.FindByAutomationId("detail-more") is null; i++) session.PumpFrame();
        Assert.NotNull(session.Window.FindByAutomationId("detail-more"));
    }

    private static List<string?> MoreMenu(HeadlessSession session) =>
        [.. session.Window.FindByAutomationId("detail-more")!.Element.ContextMenuItems!().Select(i => i.Label)];

    // ── Who is offered what ──────────────────────────────────────────────

    [Fact]
    public void AnAdministrator_IsOfferedBoth_AndAnyoneElseTheMetadataAlone()
    {
        foreach (bool administrator in new[] { true, false })
        {
            var library = LibraryWithMetadata(administrator);
            Host(library, (session, app) =>
            {
                OpenFilm(session, app);
                string[] offered = administrator ? ["Show metadata", "Refresh metadata…"] : ["Show metadata"];
                Assert.Equal(offered, MoreMenu(session));
                Assert.Equal(offered, app.CardMenu(library.Item("m1")!).Select(i => i.Label).Where(l => l.Contains("metadata", StringComparison.Ordinal)));

                app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
                PumpUntilShown(session, "Soldrift");
                Assert.Equal(administrator, session.Window.FindByAutomationId("library-more") is not null);

                // Not by a way round the menus either.
                app.OpenRefreshDialog(new ApertureApp.RefreshTarget("m1", "Stonereach", MediaKind.Movie));
                Assert.Equal(administrator, app.OpenRefresh is not null);
            });
        }
    }

    /// <summary>A server that did not answer whether the user is an administrator is asked again with the
    /// next refresh of the data, not on every build.</summary>
    [Fact]
    public void AnAskThatFailed_IsMadeAgainWithTheNextRefresh()
    {
        var library = LibraryWithMetadata();
        library.AdministratorAsksToFail = 1;
        Host(library, (session, app) =>
        {
            session.PumpFrames(5);
            app.Navigate(new Route(ApertureView.Settings));
            session.PumpFrames(5);
            Assert.Equal(1, library.AdministratorAsks);
            Assert.False(app.CanRefreshMetadata);

            app.Refresh();
            session.PumpFrames(5);
            Assert.Equal(2, library.AdministratorAsks);
            Assert.True(app.CanRefreshMetadata);

            app.Refresh();
            session.PumpFrames(5);
            Assert.Equal(2, library.AdministratorAsks);   // answered
        });
    }

    // ── The page ─────────────────────────────────────────────────────────

    [Fact]
    public void ShowMetadata_OpensAPageWithAllOfIt_AndBackReturns()
    {
        Host(LibraryWithMetadata(), (session, app) =>
        {
            OpenFilm(session, app);
            session.Window.FindByAutomationId("detail-more")!.Element.ContextMenuItems!().Single(i => i.Label == "Show metadata").Action!();
            PumpUntilShown(session, "Further than stone.");

            foreach (var said in new[]
                     {
                         "Stenvidd", "Science Fiction", "quarry, slow cinema", "Northlight", "tt0000001", "MKV",
                         "1920 × 1080 · H.264 High", "Swedish · Dolby Digital 5.1", "English · SRT", "/media/films/Stonereach.mkv",
                     })
                Assert.True(Shows(session, said), $"\"{said}\" is not on the page.\n{session.Window.DumpAccessibilityTree()}");

            // The keyboard comes to the page, whose keys then scroll it.
            Assert.Equal("metadata-back", session.Window.Window.FocusedElement?.AutomationId);

            session.Window.PressKey(KeyCode.Escape);
            session.PumpFrames(3);
            Assert.Equal(new Route(ApertureView.Detail, "m1", "Stonereach"), app.Current);
        });
    }

    /// <summary>The page keys read the page from the button that has the keyboard as it opens.</summary>
    [Fact]
    public void ThePageKeys_ScrollThePage()
    {
        Host(LibraryWithMetadata(), (session, app) =>
        {
            app.ShowMetadata(app.Library!.GetItemAsync("m1").Result.Value);
            PumpUntilShown(session, "Further than stone.");
            var page = (ScrollViewElement)session.Window.FindByAutomationId("metadata")!.Element;
            Assert.Equal(0, page.ScrollOffsetY);
            session.Window.PressKey(KeyCode.PageDown);
            session.PumpFrames(30);
            Assert.True(page.ScrollOffsetY > 50, $"scrolled {page.ScrollOffsetY}");
        }, height: 500);
    }

    /// <summary>With a remote there is no Page Down, and nothing in the page to move to: the page itself is
    /// where Down goes, and there it scrolls. No link: a TV has nothing to open it in.</summary>
    [Fact]
    public void OnADPad_DownReadsThePage()
    {
        Host(LibraryWithMetadata(), (session, app) =>
        {
            app.ShowMetadata(app.Library!.GetItemAsync("m1").Result.Value);
            PumpUntilShown(session, "Further than stone.");
            session.PumpFrames(3);
            Assert.Null(session.Window.FindByAutomationId("metadata-link-0"));
            Assert.Equal("metadata-back", session.Window.Window.FocusedElement?.AutomationId);

            var page = (ScrollViewElement)session.Window.FindByAutomationId("metadata")!.Element;
            for (int i = 0; i < 4; i++)
            {
                session.Window.PressKey(KeyCode.Down);
                session.PumpFrames(20);
            }
            Assert.Same(page, session.Window.Window.FocusedElement);
            Assert.True(page.ScrollOffsetY > 50, $"scrolled {page.ScrollOffsetY}");
        }, width: 960, height: 540, dpad: true);
    }

    /// <summary>The values can be selected, and are not Tab stops for it: Tab goes from Refresh to the link.</summary>
    [Fact]
    public void Tab_GoesFromButtonToButton_PastTheValues()
    {
        Host(LibraryWithMetadata(), (session, app) =>
        {
            app.ShowMetadata(app.Library!.GetItemAsync("m1").Result.Value);
            PumpUntilShown(session, "Further than stone.");
            var stops = new List<string?>();
            for (int i = 0; i < 3; i++)
            {
                stops.Add(session.Window.Window.FocusedElement?.AutomationId);
                session.Window.PressKey(KeyCode.Tab);
                session.PumpFrames(2);
            }
            Assert.Equal(["metadata-back", "metadata-refresh", "metadata-link-0"], stops);
        });
    }

    /// <summary>Where a file is on the server is the administrator's to know, as in Jellyfin's own client.</summary>
    [Fact]
    public void Paths_AreForAnAdministrator()
    {
        Host(LibraryWithMetadata(administrator: false), (session, app) =>
        {
            app.ShowMetadata(app.Library!.GetItemAsync("m1").Result.Value);
            PumpUntilShown(session, "Further than stone.");
            Assert.False(Shows(session, "/media/films"));
            Assert.Null(session.Window.FindByAutomationId("metadata-refresh"));
        });
    }

    [Fact]
    public void ALink_OpensInTheBrowser()
    {
        var opened = new System.Collections.Concurrent.ConcurrentQueue<Uri>();
        var before = WebLink.Opener;
        WebLink.Opener = (url, _) => { opened.Enqueue(url); return null; };
        try
        {
            Host(LibraryWithMetadata(), (session, app) =>
            {
                app.ShowMetadata(app.Library!.GetItemAsync("m1").Result.Value);
                PumpUntilShown(session, "Further than stone.");
                session.Window.FindByAutomationId("metadata-link-0")!.Click();
                PumpUntil(session, () => !opened.IsEmpty, "the browser");
                Assert.Equal(new Uri("https://www.imdb.com/title/tt0000001"), Assert.Single(opened));
            });
        }
        finally { WebLink.Opener = before; }
    }

    [Fact]
    public void MetadataThatDoesNotLoad_IsSaidOnThePage()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Metadata, "gone", "Gone"));
            PumpUntilShown(session, "The metadata didn't load");
        });
    }

    // ── The dialog ───────────────────────────────────────────────────────

    [Fact]
    public void TheDialog_OpensOnTheScan_AndAsksForWhatIsChosen()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            void Open()
            {
                app.OpenRefreshDialog(new ApertureApp.RefreshTarget("m1", "Stonereach", MediaKind.Movie));
                session.PumpFrames(3);
            }
            void Press(string id)
            {
                session.Window.FindByAutomationId(id)!.Click();
                session.PumpFrames(3);
            }

            OpenFilm(session, app);
            Open();
            // A scan leaves the pictures alone, so nothing about them is asked.
            Assert.Null(session.Window.FindByAutomationId("refresh-images"));
            Press("refresh-confirm");
            Assert.Null(app.OpenRefresh);
            Assert.Equal(("m1", new MetadataRefresh(MetadataRefreshKind.Scan)), Assert.Single(library.Refreshes));

            Open();
            Press("refresh-replace");
            Press("refresh-images");
            Press("refresh-confirm");
            Assert.Equal(("m1", new MetadataRefresh(MetadataRefreshKind.ReplaceAll, ReplaceImages: true)), library.Refreshes[^1]);

            // Chosen and then left for a scan, the switch says nothing.
            Open();
            Press("refresh-missing");
            Press("refresh-trickplay");
            Assert.Equal(new MetadataRefresh(MetadataRefreshKind.Missing, ReplaceTrickplay: true), app.OpenRefresh!.Request);
            Press("refresh-scan");
            Assert.Equal(new MetadataRefresh(MetadataRefreshKind.Scan), app.OpenRefresh!.Request);
            Press("refresh-cancel");
            Assert.Null(app.OpenRefresh);
            Assert.Equal(2, library.Refreshes.Count);
        });
    }

    [Fact]
    public void ARefusal_IsSaid_AndNothingIsWaitedFor()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            OpenFilm(session, app);
            library.IsAdministrator = false;   // taken away since the app asked
            app.OpenRefreshDialog(new ApertureApp.RefreshTarget("m1", "Stonereach", MediaKind.Movie));
            session.PumpFrames(3);
            session.Window.FindByAutomationId("refresh-confirm")!.Click();
            session.PumpFrames(3);
            Assert.Equal("Only the server's administrators may refresh metadata", app.Toasts.Message);
            Assert.False(app.WatchingRefreshes);
        });
    }

    // ── The end of it ────────────────────────────────────────────────────

    private static void Look(HeadlessSession session, ApertureApp app)
    {
        _ = app.LookAtRefreshesAsync();   // what the timer does
        session.PumpFrames(5);
    }

    private static void Refresh(HeadlessSession session, ApertureApp app, FakeMediaLibrary library, string id, MetadataRefreshKind kind)
    {
        var item = library.Item(id)!;
        _ = app.RefreshMetadataAsync(library, ApertureApp.RefreshTarget.For(item), new MetadataRefresh(kind));
        session.PumpFrames(3);
        Assert.Equal($"The server is refreshing {item.Name}", app.Toasts.Message);
        Assert.True(app.WatchingRefreshes);
    }

    [Fact]
    public void WhenTheServerIsDone_ThePageReadsItselfAgain()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            OpenFilm(session, app);
            Refresh(session, app, library, "m1", MetadataRefreshKind.ReplaceAll);

            // Watched meanwhile: a change to the item, and not what is waited for.
            library.Update(library.Item("m1")! with { IsFavorite = true });
            Look(session, app);
            Assert.True(app.WatchingRefreshes);

            library.FinishRefresh(library.Item("m1")! with { Overview = "The quarry gives back what it took." });
            Look(session, app);
            PumpUntilShown(session, "The quarry gives back what it took.");
            Assert.Equal("Refreshed Stonereach", app.Toasts.Message);
            Assert.False(app.WatchingRefreshes);
        });
    }

    [Fact]
    public void TheMetadataPage_ReadsItselfAgainToo()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            app.ShowMetadata(library.Item("m1")!);
            PumpUntilShown(session, "Further than stone.");
            Refresh(session, app, library, "m1", MetadataRefreshKind.Missing);
            library.Metadata["m1"] = library.Metadata["m1"] with { Tagline = "As far as stone goes." };
            library.FinishRefresh(library.Item("m1")!);
            Look(session, app);
            PumpUntilShown(session, "As far as stone goes.");
        });
    }

    /// <summary>It lands by itself, seconds after it was asked for: the user is far down the list by then,
    /// and stays there, with every page of it that had loaded.</summary>
    [Fact]
    public void InALibrarysGrid_TheCardIsMadeAgainInPlace()
    {
        var library = LibraryWithMetadata();
        for (int i = 100; i < 400; i++) library.AddMovie("m" + i, "Film " + i, "movies", 1980, 90);
        Host(library, (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpUntilShown(session, "Film 100");
            session.Window.PressKey(KeyCode.End);
            session.PumpFrames(20);
            int cursor = app.CursorIndex, loaded = app.GridItems.Count;
            var last = app.CursorItem!;
            Assert.True(loaded > 200, $"{loaded} loaded");

            Refresh(session, app, library, last.Id, MetadataRefreshKind.ReplaceAll);
            library.FinishRefresh(library.Item(last.Id)! with { Name = last.Name + " (restored)" });
            Look(session, app);

            PumpUntilShown(session, last.Name + " (restored)");
            Assert.Equal(cursor, app.CursorIndex);
            Assert.Equal(loaded, app.GridItems.Count);

            // And its page, opened from there, is not the one read before.
            app.Navigate(new Route(ApertureView.Detail, last.Id, last.Name));
            PumpUntilShown(session, last.Name + " (restored)");
        });
    }

    /// <summary>A scan that finds nothing new leaves no mark on the server, so there is nothing to say of
    /// one; a full refresh always ends in one, and one not seen in two minutes is still queued.</summary>
    [Theory]
    [InlineData(MetadataRefreshKind.Scan, false)]
    [InlineData(MetadataRefreshKind.Missing, true)]
    public void ARefreshNotSeenDone_IsLetGoOf(MetadataRefreshKind kind, bool said)
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            OpenFilm(session, app);
            Refresh(session, app, library, "m1", kind);
            session.PumpFrames(400);   // the toast goes
            for (int i = 0; i < ApertureApp.RefreshLooks; i++)
            {
                Assert.True(app.WatchingRefreshes, $"let go of after {i} looks");
                _ = app.LookAtRefreshesAsync();
                session.PumpFrame();
            }
            Assert.False(app.WatchingRefreshes);
            Assert.Equal(said, app.Toasts.Message?.StartsWith("The server is still busy with Stonereach", StringComparison.Ordinal) == true);
        });
    }

    [Fact]
    public void AFilmTheScanFoundGone_IsSaid()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpUntilShown(session, "Stonereach");
            Refresh(session, app, library, "m1", MetadataRefreshKind.Scan);
            library.FailWith = new ApertureFailure(ApertureFailureKind.NotFound, "No such item", 404);
            Look(session, app);
            Assert.Equal("Stonereach is no longer in the library", app.Toasts.Message);
            Assert.False(app.WatchingRefreshes);
        });
    }

    /// <summary>Not over a film: the looks wait for it to stop.</summary>
    [Fact]
    public void WhileAFilmPlays_NothingIsLookedAt()
    {
        var library = LibraryWithMetadata();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        Host(library, (session, app) =>
        {
            OpenFilm(session, app);
            Refresh(session, app, library, "m1", MetadataRefreshKind.ReplaceAll);
            library.FinishRefresh(library.Item("m1")! with { Overview = "The quarry gives back what it took." });
            app.Play(library.Item("m2")!, TimeSpan.Zero);
            session.PumpFrames(5);
            Look(session, app);
            Assert.NotEqual("Refreshed Stonereach", app.Toasts.Message);
            Assert.True(app.WatchingRefreshes);

            app.StopPlayback(report: false);
            session.PumpFrames(5);
            Look(session, app);
            Assert.Equal("Refreshed Stonereach", app.Toasts.Message);
        }, () => backend);
    }

    [Fact]
    public void ALibrarysRefresh_IsAskedFor_AndNotWaitedFor()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpUntilShown(session, "Stonereach");
            session.PumpFrames(3);
            session.Window.FindByAutomationId("library-more")!.Element.ContextMenuItems!().Single().Action!();
            session.PumpFrames(3);
            session.Window.FindByAutomationId("refresh-confirm")!.Click();
            session.PumpFrames(3);
            Assert.Equal(("movies", new MetadataRefresh(MetadataRefreshKind.Scan)), Assert.Single(library.Refreshes));
            Assert.StartsWith("The server is going through Films.", app.Toasts.Message);
            Assert.False(app.WatchingRefreshes);
        });
    }

    [Fact]
    public void SigningOut_ForgetsWhatWasWaitedFor()
    {
        var library = LibraryWithMetadata();
        Host(library, (session, app) =>
        {
            OpenFilm(session, app);
            Refresh(session, app, library, "m1", MetadataRefreshKind.ReplaceAll);
            app.SignOut(keepAccount: false);
            session.PumpFrames(3);
            Look(session, app);
            Assert.False(app.WatchingRefreshes);
            Assert.False(app.CanRefreshMetadata);
        });
    }
}
