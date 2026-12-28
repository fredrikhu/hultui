using System.Reflection;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Requests;
using Aperture.Core.Testing;
using Aperture.Theme;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Headless;
using HultUI.Media;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Aperture at a phone's size (plan 20 phase 5), with a phone's card sizes on
/// (<see cref="Halide.UsePhoneSizes"/>, which the Android build turns on for a screen under 600 DIP):
/// two posters across where one went, a film's page with no poster beside its title, and the
/// library's chips in a strip of their own. The Android-only parts (no caption buttons, no key hints)
/// read the platform, so a desktop test cannot reach them.
/// </summary>
public partial class ApertureAppHostTests
{
    private static void AtPhoneSize(Action<HeadlessSession, ApertureApp> body)
    {
        Halide.UsePhoneSizes();
        try { Host(Library(), body, width: 412, height: 915); }
        finally { Halide.UseDesktopSizes(); }
    }

    private static IEnumerable<AccessibilityNode> WithId(HeadlessSession session, string prefix) =>
        Walk(session.Window.AccessibilityTree).Where(n => n.AutomationId?.StartsWith(prefix, StringComparison.Ordinal) == true);

    [Fact]
    public void AtAPhonesSize_TwoPostersGoAcross_WhereOneDid()
    {
        Host(Library(), (session, app) => Assert.Equal(1, app.VisibleCards(Halide.PosterWidth)), width: 412, height: 915);
        AtPhoneSize((session, app) => Assert.Equal(2, app.VisibleCards(Halide.PosterWidth)));
    }

    [Fact]
    public void AtAPhonesSize_AFilmsPage_HasNoPosterBesideItsTitle()
    {
        AtPhoneSize((session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            session.Window.FindByAutomationId("card-m1")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();
            PumpUntilShown(session, "Stonereach is a fixture.");

            var play = session.Window.FindByAutomationId("detail-play")!;
            // The title's block, and so Play, starts at the page's edge, not beside a poster 150 wide.
            Assert.True(play.Node.BoundingRect.X < Halide.RailWidth + Halide.S4 + 8, $"Play at {play.Node.BoundingRect.X}");
            Assert.True(play.Node.BoundingRect.Right <= 412, "Play runs off the screen");
        });
    }

    /// <summary>The sign-in card at a Galaxy S25's 360 DIP and a Pixel's 411: it was 420 wide, and
    /// its Connect button half off the screen's edge. And at 206 x 457, the Pixel at a font size of
    /// 200 %, where the card is taller than the screen too: it scrolls to Connect.</summary>
    [Theory]
    [InlineData(206, 457)]
    [InlineData(360, 780)]
    [InlineData(411, 780)]
    public void AtAPhonesSize_TheSignInCard_FitsTheScreen(int width, int height)
    {
        Halide.UsePhoneSizes();
        try
        {
            Host(Library(), (session, app) =>
            {
                PumpUntilShown(session, "Films");
                app.SignOut(keepAccount: false);
                for (int i = 0; i < 6; i++) session.PumpFrame();

                Assert.True(Shows(session, "Sign in to your Jellyfin server."), session.Window.DumpAccessibilityTree());
                foreach (var id in new[] { "connect-address", "connect-password", "connect-submit" })
                {
                    var box = session.Window.FindByAutomationId(id)?.Node.BoundingRect
                        ?? throw new Xunit.Sdk.XunitException($"no {id}: {session.Window.DumpAccessibilityTree()}");
                    // Inside the card's padding, inside the page's margin: the card itself is not
                    // against the screen's edges (16 + 16).
                    Assert.True(box.X >= 2 * Halide.S4 - 0.5f && box.Right <= width - 2 * Halide.S4 + 0.5f,
                        $"{id} spans {box.X}..{box.Right} on a screen {width} wide");
                }

                var scroll = (ScrollViewElement)session.Window.FindByAutomationId("connect")!.Element!;
                scroll.ScrollBy(0, 1000);
                for (int i = 0; i < 30; i++) session.PumpFrame();
                var connect = session.Window.FindByAutomationId("connect-submit")!.Node.BoundingRect;
                Assert.True(connect.Bottom <= height, $"Connect ends at {connect.Bottom} on a screen {height} high");
            }, width: width, height: height);
        }
        finally { Halide.UseDesktopSizes(); }
    }

    /// <summary>Settings at a Galaxy S25's 360 DIP: Sign out and the request server's Connect ran
    /// off the right edge, a path's long file name ran past the card, and the quality chip read
    /// "10 Mb…". Everything stays on the screen, the chip whole. Also at 320, a small phone: the
    /// test's fonts are narrower than a phone's Roboto, so at 360 two of the three faults fit.</summary>
    [Theory]
    [InlineData(360)]
    [InlineData(320)]
    public void AtAPhonesSize_Settings_StaysOnTheScreen(int width)
    {
        Halide.UsePhoneSizes();
        try
        {
            Host(Library(), (session, app) =>
            {
                PumpUntilShown(session, "Films");
                app.SetMaxStreamingKbps(10_000);
                session.Window.FindByAutomationId("rail-settings")!.Click();
                for (int i = 0; i < 6; i++) session.PumpFrame();

                foreach (var id in new[] { "settings-refresh", "settings-signout", "settings-requests-connect", "settings-quality" })
                {
                    var box = session.Window.FindByAutomationId(id)?.Node.BoundingRect
                        ?? throw new Xunit.Sdk.XunitException($"no {id}: {session.Window.DumpAccessibilityTree()}");
                    Assert.True(box.Right <= width, $"{id} spans {box.X}..{box.Right} on a screen {width} wide");
                }
                // The longest value on the page: the season baseline's file, one unbroken name.
                var path = Walk(session.Window.AccessibilityTree).First(n => n.Name?.Contains("watch-", StringComparison.Ordinal) == true);
                Assert.True(path.BoundingRect.Right <= width, $"the path spans {path.BoundingRect.X}..{path.BoundingRect.Right}");
                // The chip is as wide as "10 Mbps" needs, not what a 130-wide label left it.
                var chip = session.Window.FindByAutomationId("settings-quality")!.Node.BoundingRect;
                Assert.True(chip.Width >= 60, $"the quality chip is {chip.Width} wide");
            }, width: width, height: 780);
        }
        finally { Halide.UseDesktopSizes(); }
    }

    [Fact]
    public void AtAPhonesSize_TheLibrarysChips_AreAStripOfTheirOwn()
    {
        AtPhoneSize((session, app) =>
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");

            var genre = session.Window.FindByAutomationId("filter-genre")!;
            var refresh = session.Window.FindByAutomationId("library-refresh")!;
            // Under the title's row, not beside it.
            Assert.True(genre.Node.BoundingRect.Y > refresh.Node.BoundingRect.Bottom - 1,
                $"genre at {genre.Node.BoundingRect.Y}, the title's row ends at {refresh.Node.BoundingRect.Bottom}");
            // In a strip that scrolls sideways.
            Assert.Contains(Walk(session.Window.AccessibilityTree), n => n.Role == AccessibilityRole.ScrollView
                && n.Children.Count > 0 && n.ScrollExtent is { } e && e.Content.Width > e.Viewport.Width);
        });
    }

    /// <summary>The shelf <paramref name="rowId"/>'s element: a plain box, which the accessibility tree
    /// does not publish.</summary>
    private static Element Shelf(ApertureApp app, string rowId) =>
        AllOf(app.Mount()).First(e => e.AutomationId == rowId);

    /// <summary>The cards on the shelf <paramref name="rowId"/> now, by automation id.</summary>
    private static List<string> ShelfCards(ApertureApp app, string rowId) =>
        AllOf(Shelf(app, rowId)).Select(e => e.AutomationId).OfType<string>()
            .Where(id => id.StartsWith("card-", StringComparison.Ordinal) || id.StartsWith("resume-", StringComparison.Ordinal)).ToList();

    /// <summary>A finger turns a shelf's page: swiped left past a quarter of the row, the next page;
    /// a short swipe springs back; towards a page there is not, nothing. A sideways swipe on a shelf
    /// did nothing, on the cards or the heading: only its buttons paged it (a Galaxy S25).</summary>
    [Fact]
    public void ASwipeOnAShelf_TurnsItsPage_AndAShortOneSpringsBack()
    {
        var library = Library();
        for (int i = 4; i <= 14; i++)
        {
            library.AddMovie("m" + i, "Film " + i, "movies", 2000 + i, 90, resume: TimeSpan.FromMinutes(i));
            library.ResumeIds.Add("m" + i);
        }
        Host(library, (session, app) =>
        {
            PumpUntilShown(session, "Continue watching");
            for (int i = 0; i < 4; i++) session.PumpFrame();
            var first = ShelfCards(app, "row-resume");
            Assert.True(first.Count > 0);
            var card = session.Window.FindByAutomationId(first[0])!.Node.BoundingRect;
            var shelf = Shelf(app, "row-resume").WindowBorderBox;
            float y = card.Y + card.Height / 2;
            void SwipeBy(float dx)
            {
                float from = dx < 0 ? shelf.Right - 20 : shelf.X + 20;
                session.Window.Swipe(new HultUI.Core.Primitives.Point(from, y), new HultUI.Core.Primitives.Point(from + dx, y),
                    TimeSpan.FromMilliseconds(600));
                for (int i = 0; i < 6; i++) session.PumpFrame(TimeSpan.FromMilliseconds(60));
            }

            SwipeBy(-shelf.Width * 0.1f);   // short and slow: back
            Assert.Equal(first, ShelfCards(app, "row-resume"));
            SwipeBy(shelf.Width * 0.5f);    // towards no page
            Assert.Equal(first, ShelfCards(app, "row-resume"));

            SwipeBy(-shelf.Width * 0.5f);
            var second = ShelfCards(app, "row-resume");
            Assert.NotEmpty(second);
            Assert.Empty(second.Intersect(first));
            Assert.Equal(ApertureView.Home, app.Current.View);   // the swipe opened no card

            SwipeBy(shelf.Width * 0.5f);   // and back
            Assert.Equal(first, ShelfCards(app, "row-resume"));
        });
    }

    /// <summary>A filter turned on moves no filter chip: Clear filters comes in on the side away from
    /// where the chips are held. On a phone it came in front of the strip's chips and pushed them all
    /// right, Favourites, just turned on, partly out of view (a Galaxy S25). On the desktop the bar
    /// holds them at its right end, and Clear comes in front.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TurningAFilterOn_MovesNoFilterChip(bool phone)
    {
        void Body(HeadlessSession session, ApertureApp app)
        {
            PumpUntilShown(session, "Films");
            session.Window.FindByAutomationId("rail-films")!.Click();
            PumpUntilShown(session, "Stonereach");
            string[] ids = ["filter-genre", "filter-unwatched", "filter-favourites"];
            var before = ids.Select(id => session.Window.FindByAutomationId(id)!.Node.BoundingRect.X).ToArray();
            Assert.Null(session.Window.FindByAutomationId("filter-clear"));

            session.Window.FindByAutomationId("filter-favourites")!.Click();
            for (int i = 0; i < 6; i++) session.PumpFrame();
            Assert.True(app.GridHasFilters);
            var after = ids.Select(id => session.Window.FindByAutomationId(id)!.Node.BoundingRect.X).ToArray();
            Assert.Equal(before, after);
            var clear = session.Window.FindByAutomationId("filter-clear")!.Node.BoundingRect;
            var favourites = session.Window.FindByAutomationId("filter-favourites")!.Node.BoundingRect;
            if (phone) Assert.True(clear.X >= favourites.Right, $"Clear at {clear.X}, Favourites ends at {favourites.Right}");
            else Assert.True(clear.Right <= before[0], $"Clear ends at {clear.Right}, Genre starts at {before[0]}");
        }

        if (phone) AtPhoneSize(Body);
        else Host(Library(), Body);
    }

    // ── Android's font size at 1.5 and 2.0 ───────────────────────────────
    //
    // A window zooms with the font size (plan 25 step 2.8b), so a Pixel's 411 x 914 has 274 x 610 units
    // at 1.5 and 206 x 457 at 2.0.

    /// <summary>Every page on a Pixel at font sizes 1.0, 1.5 and 2.0, and on a small phone at 1.0: each
    /// control is on the screen or scrolls on to it, whole and with nothing over it, and no text runs off
    /// the screen's sides.</summary>
    [Theory]
    [InlineData(411, 914)]
    [InlineData(360, 780)]
    [InlineData(274, 610)]
    [InlineData(206, 457)]
    public void AtALargeFontSize_EveryPagesControls_AreWithinReach(int width, int height)
    {
        AtFontSize(width, height, (session, app, backend) =>
        {
            var missing = new List<string>();
            foreach (var (page, open) in PhonePages)
            {
                open(session, app, backend);
                PumpAWhile(session);
                missing.AddRange(OutOfReach(session).Select(what => page + ": " + what));
            }
            Assert.True(missing.Count == 0, $"{missing.Count} out of reach at {width} x {height}:\n" + string.Join("\n", missing));
        });
    }

    // ── A phone on its side ──────────────────────────────────────────────
    //
    // A Pixel has 914 x 411 units then, 610 x 274 at a font size of 1.5 and 457 x 206 at 2.0; a Galaxy S25
    // has 780 x 360, 520 x 240 and 390 x 180. The player's bar alone takes 92 of the height.

    /// <summary>The player and what opens over it, on a phone on its side: every control is on the screen
    /// with nothing over it, and the title, what is open and the bar lie clear of each other. With the
    /// status bar, the navigation bar and the camera's cutout too, as an emulator has them (24 to 28, 24
    /// and 64 units at a font size of 1.0).</summary>
    [Theory]
    [InlineData(914, 411, 1f)]
    [InlineData(780, 360, 1f)]
    [InlineData(610, 274, 1.5f)]
    [InlineData(520, 240, 1.5f)]
    [InlineData(457, 206, 2f)]
    [InlineData(390, 180, 2f)]
    [InlineData(610, 274, 0f)]
    [InlineData(520, 240, 0f)]
    [InlineData(457, 206, 0f)]
    [InlineData(390, 180, 0f)]
    public void OnAPhoneOnItsSide_ThePlayersControls_AreWithinReach(int width, int height, float barsAtFontSize)
    {
        AtFontSize(width, height, (session, app, backend) =>
        {
            if (barsAtFontSize > 0f)
                session.Window.SetSafeArea(new Thickness(28f / barsAtFontSize, 0f, 24f / barsAtFontSize, 64f / barsAtFontSize));
            var wrong = new List<string>();
            foreach (var (page, open) in PhonePages.SkipWhile(p => p.Page != "The player"))
            {
                open(session, app, backend);
                PumpAWhile(session);
                wrong.AddRange(OutOfReach(session).Concat(OverlapsOverTheFilm(session)).Select(what => page + ": " + what));
            }
            app.DismissUpNext();
            PumpAWhile(session);
            if (TitleStrip(session) is null) wrong.Add("The title strip did not come back when the card went");
            Assert.True(wrong.Count == 0, $"{wrong.Count} wrong at {width} x {height}, bars at {barsAtFontSize}:\n" + string.Join("\n", wrong));
        });
    }

    /// <summary>The title strip gives way only where there is no room for both, and is back when what it
    /// gave way to is closed.</summary>
    [Theory]
    [InlineData(520, 240, true)]
    [InlineData(457, 206, false)]
    public void OnAPhoneOnItsSide_TheTitleGivesWayToTheSoundsSync_WhereBothDoNotFit(int width, int height, bool both)
    {
        AtFontSize(width, height, (session, app, backend) =>
        {
            foreach (var (_, open) in PhonePages.Where(p => p.Page is "The player" or "The sound's sync"))
            {
                open(session, app, backend);
                PumpAWhile(session);
            }
            Assert.Equal(both, TitleStrip(session) is not null);

            session.Window.PressKey(KeyCode.Escape);
            PumpAWhile(session);
            Assert.Null(session.Window.FindByAutomationId("video-timing-strip"));
            Assert.NotNull(TitleStrip(session));
        });
    }

    /// <summary>The system's bars come while the card is up, and take its room beside the title: the window
    /// is the size it was, and the card and the title are laid out again.</summary>
    [Fact]
    public void WhenTheSystemsBarsCome_TheTitleGivesWayToTheUpNextCard()
    {
        AtFontSize(457, 206, (session, app, backend) =>
        {
            foreach (var (_, open) in PhonePages.Where(p => p.Page is "The queue" or "What is up next"))
            {
                open(session, app, backend);
                PumpAWhile(session);
            }
            Assert.NotNull(TitleStrip(session));
            session.Window.SetSafeArea(new Thickness(14f, 0f, 12f, 0f));
            PumpAWhile(session);
            Assert.Null(TitleStrip(session));
            Assert.Equal([], OverlapsOverTheFilm(session));

            session.Window.SetSafeArea(default);   // full screen
            PumpAWhile(session);
            Assert.NotNull(TitleStrip(session));
        });
    }

    /// <summary>A split screen's divider changes the height alone: the card is laid out again for it.</summary>
    [Fact]
    public void WhenTheWindowGetsLow_TheUpNextCard_IsLaidOutAgain()
    {
        AtFontSize(457, 420, (session, app, backend) =>
        {
            foreach (var (_, open) in PhonePages.Where(p => p.Page is "The queue" or "What is up next"))
            {
                open(session, app, backend);
                PumpAWhile(session);
            }
            float Height() => session.Window.FindByAutomationId("up-next")!.Element.WindowBorderBox.Height;
            float tall = Height();
            session.Window.SetClientSize(457, 206);
            PumpAWhile(session);
            Assert.InRange(Height(), 40f, 54f);
            Assert.Equal([], OutOfReach(session).Concat(OverlapsOverTheFilm(session)));

            session.Window.SetClientSize(457, 420);
            PumpAWhile(session);
            Assert.Equal(tall, Height());
        });
    }

    private static Element? TitleStrip(HeadlessSession session) => session.Window.FindByAutomationId("player-back")?.Element.Parent;

    /// <summary>What lies over the film and on something else there: the title strip, the player's timing
    /// strip, the card for what is up next, the skip button, and the bar.</summary>
    private static IEnumerable<string> OverlapsOverTheFilm(HeadlessSession session)
    {
        var over = new List<(string What, Rect Box)>();
        var sheet = session.Window.FindByAutomationId("video-player")!.Element.WindowBorderBox;
        if (TitleStrip(session) is { } title) over.Add(("the title strip", title.WindowBorderBox));
        foreach (var id in new[] { "video-timing-strip", "up-next", "player-skip", "video-controls" })
            if (session.Window.FindByAutomationId(id) is { } found) over.Add((id, found.Element.WindowBorderBox));
        foreach (var (what, box) in over)
        {
            if (box.Y < sheet.Y - 0.5f || box.X < sheet.X - 0.5f || box.Right > sheet.Right + 0.5f)
                yield return $"{what} at {box.X:0.#}..{box.Right:0.#}, from {box.Y:0.#} is out of the player, {sheet.X:0.#}..{sheet.Right:0.#} from {sheet.Y:0.#}";
            foreach (var (other, otherBox) in over)
                if (box.Y < otherBox.Y && box.Bottom > otherBox.Y + 0.5f)
                    yield return $"{what} ends at {box.Bottom:0.#}, {other} starts at {otherBox.Y:0.#}";
        }
    }

    /// <summary>The font size changed in Android's settings while the app is open: the page on screen is
    /// fitted to what the window has left, the cards made for the wider one too, and is as it was when the
    /// font size is.</summary>
    [Fact]
    public void WhenTheFontSizeChanges_TheOpenPage_IsFittedAgain()
    {
        AtFontSize(411, 914, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpAWhile(session);
            Rect Card() => session.Window.FindByAutomationId("card-m10")!.Element.WindowBorderBox;
            var before = Card();
            Assert.Equal(120f, before.Width);

            session.SetTextScale(1.5f);
            PumpAWhile(session);
            Assert.Equal(274f, session.Window.Window.LayoutWidth, 0.5f);
            // Two across still: 95 wide each, where 120 left the second one half off the screen.
            Assert.Equal(95f, Card().Width);
            Assert.Equal([], OutOfReach(session));

            session.SetTextScale(1f);
            PumpAWhile(session);
            session.Window.FindByAutomationId("rail-films")!.Focus();   // the check above scrolled the grid
            app.Navigate(new Route(ApertureView.Library, "shows", "Series"));
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpAWhile(session);
            Assert.Equal(before, Card());
        });
    }

    /// <summary>The app's pages, and what opens over them.</summary>
    private static readonly (string Page, Action<HeadlessSession, ApertureApp, FakeMediaBackend> Open)[] PhonePages =
    [
        ("Home", (_, app, _) => app.Refresh()),
        ("Home, a row hidden", (_, app, _) => app.SetHomeRowHidden(ApertureApp.FavouritesRowKey, true)),
        ("Continue watching", Page(ApertureView.ContinueWatching)),
        ("Next up", Page(ApertureView.NextUp)),
        ("The library", Page(ApertureView.Library, "movies", "Films")),
        ("The library, filtered", (_, app, _) => app.SetGridFavouritesOnly(true)),
        ("The library, as a list", (_, app, _) => { app.ClearGridFilters(); app.SetLayout(LibraryLayout.List); }),
        ("A film", (_, app, _) => { app.SetLayout(LibraryLayout.Grid); app.Navigate(new Route(ApertureView.Detail, "m2", "Soldrift")); }),
        ("The download sheet", (session, _, _) => ClickInView(session, "detail-download")),
        ("The film's metadata", (session, app, _) => { session.Window.PressKey(KeyCode.Escape); app.ShowMetadata(app.Library!.GetItemAsync("m2").Result.Value); }),
        ("Refreshing it", (session, _, _) =>
        {
            ClickInView(session, "metadata-refresh");
            PumpAWhile(session);
            ClickInView(session, "refresh-replace");
        }),
        ("A series", (session, app, _) => { session.Window.PressKey(KeyCode.Escape); app.Navigate(new Route(ApertureView.Detail, "s3", "Low Tide")); }),
        ("A season", Page(ApertureView.Detail, "s3-s2", "Season 2")),
        ("An episode", Page(ApertureView.Detail, "e1", "I Went to Market")),
        ("A person", Page(ApertureView.Person, "p1", "Ilya Marten")),
        ("Favourites", Page(ApertureView.Favourites)),
        ("Search", Page(ApertureView.Search)),
        ("Search, with results", (_, app, _) => app.SetSearchTerm("low")),
        ("Settings", Page(ApertureView.Settings)),
        ("Discover", Page(ApertureView.Discover)),
        ("A Discover row in full", (session, _, _) => ClickInView(session, IdEndingIn(session, "-see-all"))),
        ("Genres", Page(ApertureView.DiscoverGenres, "movie", "Genres")),
        ("A genre", (_, app, _) => app.OpenGenre(new DiscoverGenre(28, "Action", DiscoverKind.Movie, null))),
        ("Studios", Page(ApertureView.DiscoverCompanies, "movie", "Studios")),
        ("A studio", Page(ApertureView.DiscoverCompany, "movie:2", "A studio")),
        ("A film to request", Page(ApertureView.DiscoverTitle, "movie:1000", "Harbour Lights")),
        ("Its request's options", (session, _, _) => ClickInView(session, "discover-request-options")),
        ("A series to request", Page(ApertureView.DiscoverTitle, "tv:2002", "Low Tide")),
        ("Its seasons to choose", (session, _, _) => ClickInView(session, "discover-request")),
        ("A person in Discover", Page(ApertureView.DiscoverPerson, "10000", "Fixture Actor")),
        ("Requests", Page(ApertureView.Requests)),
        ("Issues", Page(ApertureView.Issues)),
        ("An issue", (session, app, _) => app.OpenIssue(((FakeRequestServer)app.RequestServer!).Issue(1)!)),
        ("Downloads", Page(ApertureView.Downloads)),
        ("Signing out with downloads", (_, app, _) => app.AskSignOut()),
        ("The player", (session, app, _) =>
        {
            session.Window.PressKey(KeyCode.Escape);
            PumpAWhile(session);
            app.Play(((FakeMediaLibrary)app.Library!).Item("m2")!, TimeSpan.Zero);
        }),
        ("The sound's sync", (session, _, _) =>
        {
            // Its button's menu holds Sync… alone, with one sound track.
            session.Window.FindByAutomationId("video-audio")!.Focus();
            foreach (var _ in new[] { "open the menu", "pick" })
            {
                session.Window.PressKey(KeyCode.Enter);
                session.PumpFrame();
            }
            Assert.NotNull(session.Window.FindByAutomationId("video-timing-strip"));
        }),
        ("The chapters", (session, app, _) => { session.Window.PressKey(KeyCode.Escape); app.ToggleChapters(); }),
        ("A report from the player", (_, app, _) => { app.CloseChapters(); app.ToggleReport(); }),
        ("An intro to skip", (session, app, _) =>
        {
            app.ToggleReport();
            app.StopPlayback(report: false);
            var library = (FakeMediaLibrary)app.Library!;
            library.Segments["m3"] = [new MediaSegment(SegmentKind.Intro, TimeSpan.Zero, TimeSpan.FromMinutes(1))];
            app.Play(library.Item("m3")!, TimeSpan.Zero);
            PumpAWhile(session);
            Assert.NotNull(session.Window.FindByAutomationId("player-skip"));
        }),
        ("The queue", (session, app, _) =>
        {
            app.StopPlayback(report: false);
            var library = (FakeMediaLibrary)app.Library!;
            app.PlayQueue([.. Enumerable.Range(1, 6).Select(e => library.Item("s3-s2e" + e)!)], "Low Tide · Season 2");
            PumpAWhile(session);
            app.ToggleQueue();
        }),
        ("What is up next", (session, app, backend) =>
        {
            app.CloseQueue();
            backend.Raise(new BackendEvent.EndReached());
        }),
        ("Whether anyone is still watching", (session, app, backend) =>
        {
            for (int i = 0; i < ApertureApp.AutoPlaysBeforeAsking; i++)
            {
                app.PlayUpNext();   // as the countdown would
                PumpAWhile(session);
                backend.Raise(new BackendEvent.EndReached());
                PumpAWhile(session);
            }
            Assert.True(app.UpNextIsAsking);
        }),
    ];

    private static Action<HeadlessSession, ApertureApp, FakeMediaBackend> Page(ApertureView view, string? id = null, string? title = null) =>
        (_, app, _) => app.Navigate(new Route(view, id, title));

    private static string IdEndingIn(HeadlessSession session, string end) =>
        Walk(session.Window.AccessibilityTree).First(n => n.AutomationId?.EndsWith(end, StringComparison.Ordinal) == true).AutomationId!;

    /// <summary>Frames enough for a page's loads, which land from other threads.</summary>
    private static void PumpAWhile(HeadlessSession session)
    {
        for (int i = 0; i < 12; i++)
        {
            session.PumpFrame();
            Thread.Sleep(2);
        }
    }

    /// <summary>What a person could not use or read on the page: a control that no scrolling brings on to
    /// the screen whole, or that something else covers there; a text that runs off the screen's sides.</summary>
    private static List<string> OutOfReach(HeadlessSession session)
    {
        var window = session.Window.Window;
        var elementAt = typeof(HultUI.Window).GetMethod("ElementAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var missing = new List<string>();
        // What lies over the page is what there is to reach: the page under it waits until it is closed.
        var layer = Layers.Select(id => session.Window.FindByAutomationId(id)?.Element).FirstOrDefault(e => e is not null);
        foreach (var found in session.Window.FindAll(n => n.IsEnabled && (IsOperated(n.Role) || IsRead(n.Role) && n.Name is { Length: > 0 })))
        {
            var element = found.Element;
            if (element.Id != found.Node.ElementId || !element.IsHosted) continue;   // a list's row, one the list let go of
            if (layer is not null && !IsWithin(element, layer)) continue;
            bool scrolled = false;
            for (var up = element.Parent; up is not null; up = up.Parent)
            {
                if (up is not ScrollViewElement scroll) continue;
                var (x, y) = (scroll.ScrollOffsetX, scroll.ScrollOffsetY);
                scroll.ScrollIntoView(element);
                scroll.ScrollRangeIntoViewHorizontal(element.Layout.AbsoluteBorderBox.X - scroll.Layout.AbsoluteContentBox.X,
                    element.Layout.AbsoluteBorderBox.Width);
                scrolled |= x != scroll.ScrollOffsetX || y != scroll.ScrollOffsetY;
            }
            if (scrolled) session.PumpFrame();
            if (!element.IsHosted) continue;
            foreach (var beside in element.Parent?.Children ?? [])
                if (LiesOn(beside, element))
                    missing.Add($"{found.Role} \"{found.Name}\" ({found.AutomationId}) lies on {beside.GetType().Name} \"{beside.AccessibleName}\" ({beside.AutomationId})");

            var box = element.WindowBorderBox;
            string what = $"{found.Role} \"{found.Name}\" ({found.AutomationId}) at {box.X:0.#}..{box.Right:0.#}, {box.Y:0.#}..{box.Bottom:0.#}";
            if (box.X < -0.5f || box.Right > window.LayoutWidth + 0.5f || box.Width < 1f) missing.Add(what + " is off the sides");
            else if (!IsOperated(found.Role)) continue;
            else if (box.Y < -0.5f || box.Bottom > window.LayoutHeight + 0.5f) missing.Add(what + " is off the top or bottom");
            else
            {
                var hit = (Element?)elementAt.Invoke(window, [new Point(box.X + box.Width / 2, box.Y + box.Height / 2)]);
                var over = hit;
                while (over is not null && !ReferenceEquals(over, element)) over = over.Parent;
                if (over is null) missing.Add($"{what} is under {hit?.GetType().Name} \"{hit?.AccessibleName}\" ({hit?.AutomationId})");
            }
        }
        return missing;
    }

    /// <summary>Whether two boxes laid out beside each other overlap.</summary>
    private static bool LiesOn(Element one, Element other)
    {
        if (ReferenceEquals(one, other) || one.Position.Type == PositionType.Absolute || other.Position.Type == PositionType.Absolute)
            return false;
        var shared = one.WindowBorderBox.Intersect(other.WindowBorderBox);
        return shared.Width > 1f && shared.Height > 1f;
    }

    /// <summary>What opens over a whole page or over the film, and is closed before the rest is used.</summary>
    private static readonly string[] Layers = ["download-sheet", "refresh-dialog", "signout-question", "report", "chapters", "queue"];

    private static bool IsWithin(Element element, Element layer)
    {
        for (Element? up = element; up is not null; up = up.Parent)
            if (ReferenceEquals(up, layer)) return true;
        return false;
    }

    private static bool IsOperated(AccessibilityRole role) => role is AccessibilityRole.Button or AccessibilityRole.Link
        or AccessibilityRole.TextInput or AccessibilityRole.ComboBox or AccessibilityRole.Slider or AccessibilityRole.Checkbox
        or AccessibilityRole.RadioButton or AccessibilityRole.Switch or AccessibilityRole.Tab;

    private static bool IsRead(AccessibilityRole role) => role is AccessibilityRole.Label or AccessibilityRole.Heading;

    /// <summary>The app with a phone's sizes in a window of <paramref name="width"/> x
    /// <paramref name="height"/> units, with everything it can have: a request server and its whole rail,
    /// downloads at every stage, a backend that plays.</summary>
    private static void AtFontSize(int width, int height, Action<HeadlessSession, ApertureApp, FakeMediaBackend> body,
        HttpMessageHandler? artwork = null, float scale = 1f)
    {
        var library = Library();
        for (int i = 4; i <= 20; i++)
            library.AddMovie("m" + i, i == 4 ? "The Long Way Round the Harbour" : "Film " + i, "movies", 1980 + i, 90 + i,
                resume: i < 10 ? TimeSpan.FromMinutes(i) : null);
        for (int i = 4; i < 10; i++) library.ResumeIds.Add("m" + i);
        library.NextUpIds.Add("s1e1");
        library.Update(library.Item("m2")! with
        {
            TmdbId = 990, Genres = ["Science Fiction", "Drama"], OfficialRating = "PG-13", CommunityRating = 7.9f,
            People = [new MediaPerson("p1", "Ilya Marten", PersonKind.Actor, "The Pilot", null),
                      new MediaPerson("p3", "Noor Castellan", PersonKind.Actor, "The Doctor", null),
                      new MediaPerson("p2", "Lev Ostrander", PersonKind.Director, null, null),
                      new MediaPerson("p4", "Marguerite van der Aalst", PersonKind.Writer, null, null)],
        });
        library.IsAdministrator = true;
        library.Metadata["m2"] = LongMetadata(library.Item("m2")!);
        library.AddItem(new MediaItem
        {
            Id = "s3", Name = "Low Tide", Kind = MediaKind.Series, TmdbId = 2002, ProductionYear = 2019, PrimaryImageTag = "tag-s3",
            SeriesStatus = "Continuing", Overview = "A fixture series with a season out that nobody has fetched.",
        }, "shows");
        library.AddSeason("s3", 1, 6, watched: 6, added: library.Made.AddDays(-900));
        library.AddSeason("s3", 2, 6, watched: 2, added: library.Made.AddDays(-2));

        var requests = new FakeRequestServer(user: new RequestUser(1, "tester", RequestPermission.Admin));
        for (int i = 0; i < 9; i++)
            requests.AddMovie(1000 + i, i == 0 ? "Harbour Lights" : "Requestable " + i, 2010 + i, Availability.Unknown, null,
                DiscoverShelf.Trending, DiscoverShelf.PopularMovies);
        requests.AddMovie(990, "Soldrift", 1972, Availability.Available, "m2", DiscoverShelf.Trending);
        requests.AddSeries(2002, "Low Tide", 2019, Availability.PartiallyAvailable, "s3",
        [
            new DiscoverSeason(1, "Season 1", 6, 2019, Availability.Available, Availability.Unknown),
            new DiscoverSeason(2, "Season 2", 6, 2022, Availability.Available, Availability.Unknown),
            new DiscoverSeason(3, "Season 3", 8, 2026, Availability.Unknown, Availability.Unknown),
            new DiscoverSeason(4, "Season 4", 8, 2027, Availability.Unknown, Availability.Unknown),
        ], DiscoverShelf.PopularSeries);
        for (int i = 0; i < 4; i++) requests.AddToWatchlist("movie:" + (1001 + i));
        requests.AddGenre(DiscoverKind.Movie, 28, "Action", "movie:1000", "movie:1001");
        requests.AddGenre(DiscoverKind.Movie, 878, "Science Fiction", "movie:1002");
        requests.AddCompanyTitles(DiscoverKind.Movie, 2, "movie:1000", "movie:1001");
        requests.AddPendingRequest("movie:1004");
        requests.AddPendingRequest("tv:2002", [3]);
        requests.AddRequest("movie:1003", RequestStatus.Approved);
        requests.SetDownloads("movie:1003", [new DownloadProgress("Requestable.3.2160p.mkv", 8_000_000_000, 2_600_000_000,
            "downloading", TimeSpan.FromMinutes(23), null)]);
        var issue = requests.AddIssue("tv:2002", IssueType.Subtitles, "The subtitles run about a scene behind.", 1, 4);
        requests.AddComment(issue.Id, "Found it: the file was named for another episode.", 1, "tester");
        requests.AddIssue("movie:990", IssueType.Audio, "No sound after the first reel.", by: "sam", byId: 3);

        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(167) };
        backend.AudioTracks.Add(new MediaTrack(1, "English", "eng"));
        backend.SubtitleTracks.Add(new MediaTrack(5, "English", "eng"));

        Halide.UsePhoneSizes();
        using var session = HeadlessSession.Create(width, height, scale);
        var folder = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"));
        var root = Path.Combine(folder, "Downloads");
        ApertureApp? app = null;
        try
        {
            foreach (var id in new[] { "m1", "m3" }) PutDownload(root, library, id);
            var catalog = new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N"));
            foreach (var (id, state) in new[] { ("m5", DownloadState.Paused), ("m6", DownloadState.Failed), ("m7", DownloadState.Queued) })
                catalog.Add(new DownloadRecord
                {
                    Item = DownloadedItem.From(library.Item(id)!), Detailed = true, State = state, Bytes = 40_000_000,
                    TotalBytes = 1_500_000_000, Error = state == DownloadState.Failed ? "the server closed the connection" : null,
                });
            app = new ApertureApp(session.Application, session.Window.Window,
                new ApertureSettings(new InMemoryCredentialStore(), Path.Combine(folder, "settings.json")), library, () => backend,
                posterHttp: new HttpClient(artwork ?? new NoArtworkHandler()), requests: requests,
                // On mobile data, so the queued download waits and offers to use it.
                downloads: new DownloadQueueTests.FakePlatform(root) { IsMetered = true, Free = 38_000_000_000 },
                downloadHttp: new DownloadQueueTests.FakeFileServer(FileBytes(1000)));
            session.Application.SetRoot(app.Mount());
            PumpAWhile(session);
            body(session, app, backend);
        }
        finally
        {
            app?.Dispose();
            Halide.UseDesktopSizes();
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
