using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Aperture;
using Aperture.Core;
using Aperture.Core.Testing;
using Aperture.Theme;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Styling;
using HultUI.Headless;
using Xunit;
using Xunit.Abstractions;

namespace Aperture.Tests;

/// <summary>
/// The page Back returns to, kept while away (plan 17 round 19, question 79: ApertureApp.KeptPage.cs). Back
/// to Home or a library's grid made the whole page again, 285 to 297 elements and about 290 KB, where opening
/// the film's page was 13 to 135 KB. Now the page left is kept out of the window, one page at a time, and
/// shown again on Back: its build hands back everything that did not change, and draws what a full build
/// draws. It is let go of on a sign-out, a scale or theme change and a refresh.
/// </summary>
[Collection("ApertureProcessWide")]
public class KeptPageTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;
    private static readonly object Marked = new();

    /// <summary>Back to Home builds no shelf: the page is the one left, the cursor's card the one opened,
    /// ringed and with the keyboard, and the frame is the frame Back drew when it made Home again. (A card
    /// the ring moved onto or off with no build is made again by the next build of its page, on screen or
    /// on the way back: a build first, here, as a picture or a load landing gives one.)</summary>
    [Fact]
    public void BackToHome_ShowsThePageItLeft_AsAFullBuildDrawsIt()
    {
        Host((session, app, _) =>
        {
            Keys(session, KeyCode.Right);
            Keys(session, KeyCode.Down);
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var home = View(session, ApertureView.Home);
            var opened = Focused(session);
            Assert.StartsWith("card-", opened.AutomationId);
            int shelves = app.HomeShelvesMade, shown = app.PagesShownAgain;

            Keys(session, KeyCode.Enter);
            Assert.Equal(ApertureView.Detail, app.Current.View);
            Assert.Equal(ApertureView.Home, app.KeptRoute?.View);
            Keys(session, KeyCode.Escape);

            Assert.Equal(ApertureView.Home, app.Current.View);
            Assert.Equal(shown + 1, app.PagesShownAgain);
            Assert.Same(home, View(session, ApertureView.Home));
            Assert.Equal(shelves, app.HomeShelvesMade);
            Assert.Null(app.KeptRoute);
            Assert.Same(opened, Focused(session));
            Assert.True(opened.Outline.Width > 0, "the card Back landed on has no ring");
            var kept = Pixels(session);

            // The same Back with Home made again, as before round 19.
            Keys(session, KeyCode.Enter);
            DropKeptPage(app);
            Keys(session, KeyCode.Escape);
            Assert.NotSame(home, View(session, ApertureView.Home));
            Assert.True(app.HomeShelvesMade > shelves, "Back made no shelf with nothing kept");
            Assert.Equal(opened.AutomationId, Focused(session).AutomationId);
            AssertSameFrame(kept, Pixels(session), "Back to the kept Home");
        });
    }

    /// <summary>Back to a library scrolled off its first screen makes no row: the list is the one left,
    /// where it was scrolled, the opened card ringed and with the keyboard, and the frame is the one a
    /// Back that made the grid again drew. Escape, the mouse's back button and the rail opening the same
    /// library show it again too.</summary>
    [Fact]
    public void BackToAGrid_ShowsTheListItLeft_AsAFullBuildDrawsIt()
    {
        Host((session, app, _) =>
        {
            OpenFilms(session);
            Keys(session, KeyCode.Right);
            for (int i = 0; i < 10; i++) Keys(session, KeyCode.Down);
            Rerender(app);
            Rest(session);
            var grid = Grid(session);
            float scrolled = grid.ScrollOffsetY;
            Assert.True(scrolled > 0, "ten Downs left the grid at the top");
            var opened = Focused(session);
            int rows = app.GridRowsMade, shown = app.PagesShownAgain;

            Keys(session, KeyCode.Enter);
            Assert.Equal(ApertureView.Library, app.KeptRoute?.View);
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            LandedOnTheOpenedCard("Back", 1);
            var kept = Pixels(session);

            Keys(session, KeyCode.Enter);
            Keys(session, KeyCode.Escape);
            LandedOnTheOpenedCard("Escape", 2);

            Keys(session, KeyCode.Enter);
            session.Window.MouseDown(400, 300, MouseButton.Back);
            session.Window.MouseUp(400, 300, MouseButton.Back);
            Rest(session);
            LandedOnTheOpenedCard("the mouse's back button", 3);

            app.Navigate(new Route(ApertureView.Settings));
            Rest(session);
            session.Window.FindByAutomationId("rail-films")!.Click();
            Rest(session);
            LandedOnTheOpenedCard("the rail", 4);

            // The same Back with the grid made again, as before round 19.
            Keys(session, KeyCode.Enter);
            DropKeptPage(app);
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            Assert.NotSame(grid, Grid(session));
            Assert.Equal(scrolled, Grid(session).ScrollOffsetY);
            Assert.True(app.GridRowsMade > rows, "Back made no row with nothing kept");
            AssertSameFrame(kept, Pixels(session), "Back to the kept grid");

            void LandedOnTheOpenedCard(string how, int times)
            {
                Assert.Equal(ApertureView.Library, app.Current.View);
                Assert.Equal(shown + times, app.PagesShownAgain);
                Assert.Same(grid, Grid(session));
                Assert.Equal(rows, app.GridRowsMade);
                Assert.True(scrolled == grid.ScrollOffsetY, $"{how} landed at {grid.ScrollOffsetY}, not at {scrolled}");
                Assert.Same(opened, Focused(session));
                Assert.True(opened.Outline.Width > 0, $"after {how} the card has no ring");
            }
        });
    }

    /// <summary>A picture that lands while its page is away goes into its card there, and Back shows it:
    /// the waits of the kept page are kept with it, and the card is handed back, picture and all.</summary>
    [Fact]
    public void APictureThatLandsWhileAway_IsOnItsCardOnBack()
    {
        var art = new Artwork(open: false);
        Host((session, app, _) =>
        {
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var card = Focused(session);
            var home = View(session, ApertureView.Home);
            Assert.False(HasPicture(card), "the picture came before its gate opened");
            var waiting = HomeCards(home).Where(c => !HasPicture(c)).ToList();
            Assert.True(waiting.Count > 3, $"{waiting.Count} cards wait for a picture");

            Keys(session, KeyCode.Enter);
            Assert.Equal(ApertureView.Home, app.KeptRoute?.View);
            art.Open();
            session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
            Rest(session);
            Assert.All(waiting, c => Assert.True(HasPicture(c), $"{c.AutomationId}'s picture did not go into it while away"));

            int shelves = app.HomeShelvesMade;
            Keys(session, KeyCode.Escape);
            Assert.Same(home, View(session, ApertureView.Home));
            Assert.Equal(shelves, app.HomeShelvesMade);
            Assert.Same(card, Focused(session));
            Assert.All(waiting, c => Assert.True(c.IsHosted && HasPicture(c), $"{c.AutomationId} is not back with its picture"));
            Assert.Equal((0, 0), app.ArtWaitCounts);
        }, art);
    }

    /// <summary>The pictures of a kept grid that the poster cache's count cap pushed out while it was away
    /// (and so disposed) are asked for again as it comes back, and land in place: no tile stays empty, no
    /// row is made, one request each, and the frame is a full build's. The cap is 400 pictures (plan 17
    /// round 20: 400 film pages of a fake library emptied all 42 tiles); here it is 8 while away.</summary>
    [Fact]
    public void PicturesTheCacheLetGoOfWhileAway_AreAskedForAgain_AndLandInTheKeptGrid()
    {
        var art = new Artwork(open: true);
        Host((session, app, _) =>
        {
            OpenFilms(session);
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var grid = Grid(session);
            var opened = Focused(session);
            int rows = app.GridRowsMade, shown = app.PagesShownAgain;

            Keys(session, KeyCode.Enter);
            Assert.Equal(ApertureView.Library, app.KeptRoute?.View);
            var pictures = Pictures(app.KeptRoot!);
            Assert.True(pictures.Count > 20, $"the kept grid shows {pictures.Count} pictures");

            // Two more film pages with room for 8 pictures: their pictures push out the grid's, and the
            // second page's asks dispose them.
            var cap = typeof(PosterCache).GetField("_cap", BindingFlags.NonPublic | BindingFlags.Instance)!;
            object full = cap.GetValue(app.Posters)!;
            cap.SetValue(app.Posters, 8);
            foreach (var id in new[] { "m200", "m201" })
            {
                app.Navigate(new Route(ApertureView.Detail, id, "Film"));
                session.PumpUntil(() => session.Window.FindByAutomationId("detail-play") is not null && app.Posters.PendingCount == 0,
                    TimeSpan.FromSeconds(10));
                Rest(session);
            }
            cap.SetValue(app.Posters, full);
            // What the last landings pushed out is disposed by the next ask; now, to count it.
            app.Posters.DisposeEvictedNow();
            int lost = pictures.Count(p => p.Source is { IsLoaded: false });
            Assert.True(lost > 20, $"{lost} of the kept grid's {pictures.Count} pictures were disposed while away");

            int requests = art.Requests;
            session.Window.FindByAutomationId("rail-films")!.Click();
            session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
            Rest(session);
            Assert.Equal(shown + 1, app.PagesShownAgain);
            Assert.Same(grid, Grid(session));
            Assert.Equal(rows, app.GridRowsMade);
            Assert.All(pictures, p => Assert.True(p.IsHosted && p.Source is { IsLoaded: true },
                $"{(p.Parent?.Parent as BoxElement)?.AutomationId} came back without its picture"));
            Assert.Equal(lost, art.Requests - requests);
            Assert.Equal((0, 0), app.ArtWaitCounts);
            Assert.Same(opened, Focused(session));
            var kept = Pixels(session);

            // The same Back with the grid made again, as before round 19.
            Keys(session, KeyCode.Enter);
            DropKeptPage(app);
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            Assert.NotSame(grid, Grid(session));
            AssertSameFrame(kept, Pixels(session), "the kept grid with its pictures asked for again");
        }, art);
    }

    /// <summary>A grid kept while the window was resized to fewer columns comes back with the keyboard on the
    /// cursor's card, ringed, as a grid made again does. The build of the grid on screen makes its rows again
    /// for the new columns in the frame, and let go of the card it had handed the keyboard to when that card
    /// moved to another row (the last of the first row: 7 columns to 6, or the sixth to 5), so the keyboard
    /// went nowhere.</summary>
    [Theory]
    [InlineData(6, 1300)]
    [InlineData(5, 1100)]
    public void AGridKeptWhileTheWindowWasResized_GivesTheCursorsCardTheKeyboardOnBack(int rights, int width)
    {
        Host((session, app, _) =>
        {
            try
            {
                OpenFilms(session);
                for (int i = 0; i < rights; i++) Keys(session, KeyCode.Right);
                Rerender(app);
                Rest(session);
                var grid = Grid(session);
                var opened = Focused(session).AutomationId;
                Assert.Equal($"card-m{rights:000}", opened);
                int shown = app.PagesShownAgain;

                Keys(session, KeyCode.Enter);
                Assert.Equal(ApertureView.Library, app.KeptRoute?.View);
                session.Window.SetClientSize(width, 900);
                Rest(session);
                Keys(session, KeyCode.Left, KeyModifiers.Alt);
                Assert.Equal(shown + 1, app.PagesShownAgain);
                Assert.Same(grid, Grid(session));
                var focused = session.Window.Window.FocusedElement as BoxElement;
                Assert.True(focused is { IsHosted: true }, $"Back left the keyboard on {focused?.AutomationId ?? "nothing"}");
                Assert.Equal(opened, focused!.AutomationId);
                Assert.True(focused.Outline.Width > 0, "the card Back landed on has no ring");

                // The same Back with the grid made again, as before round 19.
                Keys(session, KeyCode.Enter);
                DropKeptPage(app);
                Keys(session, KeyCode.Left, KeyModifiers.Alt);
                Assert.NotSame(grid, Grid(session));
                Assert.Equal(opened, Focused(session).AutomationId);
            }
            finally
            {
                session.Window.SetClientSize(1440, 900);
                session.PumpFrames(2);
            }
        });
    }

    /// <summary>Between Home and a library by Back, Forward, Escape and the rail, the two swap: the page arrived at
    /// is the one kept, shown again with its cursor's card ringed and with the keyboard, and the page left is kept in
    /// its place, so one page is still all that is kept and no way back makes a shelf or a row. Before plan 17 round
    /// 20 the page left took the kept page's place first, so each of these made the page arrived at again (headless:
    /// Back to Home 186 KB and 176 elements, Forward to the grid 295 KB and 287). The frames are a full build's.</summary>
    [Fact]
    public void HomeAndALibrary_SwapTheKeptPage_SoEachWayShowsThePageLeft()
    {
        Host((session, app, _) =>
        {
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var home = View(session, ApertureView.Home);
            var homeCard = Focused(session);
            OpenFilms(session);
            Assert.Equal(ApertureView.Home, app.KeptRoute?.View);
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var films = View(session, ApertureView.Library);
            var grid = Grid(session);
            var gridCard = Focused(session);
            Assert.StartsWith("card-m", gridCard.AutomationId);
            int shelves = app.HomeShelvesMade, rows = app.GridRowsMade, shown = app.PagesShownAgain;

            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            OnHome("Back", 1);
            var homeFrame = Pixels(session);
            Keys(session, KeyCode.Right, KeyModifiers.Alt);
            OnFilms("Forward", 2);
            var filmsFrame = Pixels(session);
            Keys(session, KeyCode.Escape);
            OnHome("Escape", 3);
            Keys(session, KeyCode.Right, KeyModifiers.Alt);
            OnFilms("Forward again", 4);
            session.Window.FindByAutomationId("rail-home")!.Click();
            Rest(session);
            OnHome("the rail", 5);
            session.Window.FindByAutomationId("rail-films")!.Click();
            Rest(session);
            OnFilms("the rail", 6);

            // The same two pages made again, as before round 20.
            DropKeptPage(app);
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            Assert.NotSame(home, View(session, ApertureView.Home));
            Assert.Equal(homeCard.AutomationId, Focused(session).AutomationId);
            AssertSameFrame(homeFrame, Pixels(session), "Home shown again by a swap");
            DropKeptPage(app);
            Keys(session, KeyCode.Right, KeyModifiers.Alt);
            Assert.NotSame(grid, Grid(session));
            Assert.Equal(gridCard.AutomationId, Focused(session).AutomationId);
            AssertSameFrame(filmsFrame, Pixels(session), "the grid shown again by a swap");

            void OnHome(string how, int times)
            {
                Assert.Equal(ApertureView.Home, app.Current.View);
                Assert.Equal(shown + times, app.PagesShownAgain);
                Assert.Same(home, View(session, ApertureView.Home));
                Assert.Equal(shelves, app.HomeShelvesMade);
                Assert.Same(films, app.KeptRoot);
                Assert.Same(homeCard, Focused(session));
                Assert.True(homeCard.Outline.Width > 0, $"after {how} Home's card has no ring");
            }

            void OnFilms(string how, int times)
            {
                Assert.Equal(ApertureView.Library, app.Current.View);
                Assert.Equal(shown + times, app.PagesShownAgain);
                Assert.Same(grid, Grid(session));
                Assert.Equal(rows, app.GridRowsMade);
                Assert.Same(home, app.KeptRoot);
                Assert.Same(gridCard, Focused(session));
                Assert.True(gridCard.Outline.Width > 0, $"after {how} the grid's card has no ring");
            }
        });
    }

    /// <summary>A page shown again by a swap has what a page shown again from a film's page has (plan 17 round 20,
    /// step 3): the pictures the poster cache let go of while it was away (here, with room for 8, while the grid it
    /// swapped with walked down) are asked for again, one request each, and every tile has its picture; the cursor's
    /// card has the keyboard and its ring. The frame is a full build's.</summary>
    [Fact]
    public void HomeShownAgainByASwap_AsksAgainForItsLostPictures_AndRingsItsCursorsCard()
    {
        var art = new Artwork(open: true);
        Host((session, app, _) =>
        {
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var home = View(session, ApertureView.Home);
            var card = Focused(session);
            var pictures = Pictures(home);
            Assert.True(pictures.Count > 10, $"Home shows {pictures.Count} pictures");
            OpenFilms(session);
            Assert.Equal(ApertureView.Home, app.KeptRoute?.View);

            // The grid's new rows ask for pictures with room for 8: theirs push out Home's.
            var cap = typeof(PosterCache).GetField("_cap", BindingFlags.NonPublic | BindingFlags.Instance)!;
            object full = cap.GetValue(app.Posters)!;
            cap.SetValue(app.Posters, 8);
            for (int i = 0; i < 6; i++) Keys(session, KeyCode.Down);
            session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
            Rest(session);
            cap.SetValue(app.Posters, full);
            app.Posters.DisposeEvictedNow();
            int lost = pictures.Count(p => p.Source is { IsLoaded: false });
            Assert.True(lost > 10, $"{lost} of Home's {pictures.Count} pictures were disposed while away");

            int requests = art.Requests, shown = app.PagesShownAgain;
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
            Rest(session);
            Assert.Equal(shown + 1, app.PagesShownAgain);
            Assert.Same(home, View(session, ApertureView.Home));
            Assert.Equal(ApertureView.Library, app.KeptRoute?.View);
            // A card whose picture was lost no longer shows what it was made with, so its shelf makes it again,
            // as a full build would; the picture it waits for is the one asked for again, not a second request.
            var images = Descendants(home).OfType<ImageElement>().Where(i => i.Fit == ImageFit.Cover).ToList();
            Assert.All(images, i => Assert.True(i.Source is { IsLoaded: true },
                $"{(i.Parent?.Parent as BoxElement)?.AutomationId} came back without its picture"));
            Assert.Equal(pictures.Count, images.Count);
            Assert.Equal(lost, art.Requests - requests);
            Assert.Equal(card.AutomationId, Focused(session).AutomationId);
            Assert.True(Focused(session).Outline.Width > 0, "the card the swap landed on has no ring");
            var kept = Pixels(session);

            // The same Back with Home made again, as before round 20.
            Keys(session, KeyCode.Right, KeyModifiers.Alt);
            DropKeptPage(app);
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            Assert.NotSame(home, View(session, ApertureView.Home));
            Rest(session);   // the cards' tooltip, which the keyboard brings, is in both frames
            AssertSameFrame(kept, Pixels(session), "Home shown again by a swap with its pictures asked for again");
        }, art);
    }

    /// <summary>The same for a grid swapped out for Home, whose rows are not made again: the pictures the poster cache
    /// let go of while Home showed (here, with room for 8, while a shelf of Home turned its page) are asked for
    /// again as Forward shows the grid, one request each, and land in place with no row made; the cursor's card has
    /// the keyboard and its ring, and the frame is a full build's.</summary>
    [Fact]
    public void TheGridShownAgainByASwap_AsksAgainForItsLostPictures_AndRingsItsCursorsCard()
    {
        var art = new Artwork(open: true);
        Host((session, app, _) =>
        {
            OpenFilms(session);
            Keys(session, KeyCode.Right);
            Rerender(app);
            Rest(session);
            var grid = Grid(session);
            var card = Focused(session);
            var pictures = Pictures(View(session, ApertureView.Library));
            Assert.True(pictures.Count > 20, $"the grid shows {pictures.Count} pictures");
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            Assert.Equal(ApertureView.Library, app.KeptRoute?.View);

            // Home's shelf of the latest films turns its page with room for 8 pictures: its new cards' pictures push
            // out the grid's.
            var cap = typeof(PosterCache).GetField("_cap", BindingFlags.NonPublic | BindingFlags.Instance)!;
            object full = cap.GetValue(app.Posters)!;
            cap.SetValue(app.Posters, 8);
            Keys(session, KeyCode.Down);
            for (int i = 0; i < 8; i++) Keys(session, KeyCode.Right);
            session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
            Rest(session);
            cap.SetValue(app.Posters, full);
            app.Posters.DisposeEvictedNow();
            int lost = pictures.Count(p => p.Source is { IsLoaded: false });
            Assert.True(lost > 20, $"{lost} of the grid's {pictures.Count} pictures were disposed while away");

            int requests = art.Requests, rows = app.GridRowsMade, shown = app.PagesShownAgain;
            Keys(session, KeyCode.Right, KeyModifiers.Alt);
            session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
            Rest(session);
            Assert.Equal(shown + 1, app.PagesShownAgain);
            Assert.Same(grid, Grid(session));
            Assert.Equal(ApertureView.Home, app.KeptRoute?.View);
            Assert.Equal(rows, app.GridRowsMade);
            Assert.All(pictures, p => Assert.True(p.IsHosted && p.Source is { IsLoaded: true },
                $"{(p.Parent?.Parent as BoxElement)?.AutomationId} came back without its picture"));
            Assert.Equal(lost, art.Requests - requests);
            Assert.Same(card, Focused(session));
            Assert.True(card.Outline.Width > 0, "the card the swap landed on has no ring");
            var kept = Pixels(session);

            // The same Forward with the grid made again, as before round 20.
            Keys(session, KeyCode.Left, KeyModifiers.Alt);
            DropKeptPage(app);
            Keys(session, KeyCode.Right, KeyModifiers.Alt);
            Assert.NotSame(grid, Grid(session));
            Rest(session);   // the cards' tooltip, which the keyboard brings, is in both frames
            AssertSameFrame(kept, Pixels(session), "the grid shown again by a swap with its pictures asked for again");
        }, art);
    }

    /// <summary>A grid swapped out for Home while the window was resized to fewer columns comes back on Forward with
    /// the keyboard on the cursor's card, ringed, as it does on Back from a film's page (plan 17 round 20, step 3).</summary>
    [Theory]
    [InlineData(6, 1300)]
    [InlineData(5, 1100)]
    public void AGridSwappedOutWhileTheWindowWasResized_GivesTheCursorsCardTheKeyboardOnForward(int rights, int width)
    {
        Host((session, app, _) =>
        {
            try
            {
                OpenFilms(session);
                for (int i = 0; i < rights; i++) Keys(session, KeyCode.Right);
                Rerender(app);
                Rest(session);
                var grid = Grid(session);
                var opened = Focused(session).AutomationId;
                Assert.Equal($"card-m{rights:000}", opened);
                int shown = app.PagesShownAgain;

                Keys(session, KeyCode.Left, KeyModifiers.Alt);
                Assert.Equal(ApertureView.Library, app.KeptRoute?.View);
                session.Window.SetClientSize(width, 900);
                Rest(session);
                Keys(session, KeyCode.Right, KeyModifiers.Alt);
                Assert.Equal(shown + 2, app.PagesShownAgain);
                Assert.Same(grid, Grid(session));
                var focused = session.Window.Window.FocusedElement as BoxElement;
                Assert.True(focused is { IsHosted: true }, $"Forward left the keyboard on {focused?.AutomationId ?? "nothing"}");
                Assert.Equal(opened, focused!.AutomationId);
                Assert.True(focused.Outline.Width > 0, "the card Forward landed on has no ring");
            }
            finally
            {
                session.Window.SetClientSize(1440, 900);
                session.PumpFrames(2);
            }
        });
    }

    /// <summary>A page kept by a swap is let go of as any kept page is, on a sign-out, a move to a screen of another
    /// scale, a change of theme and a refresh: nothing holds it after a full collection, and Forward makes it again.
    /// (Another library, sort or filter cannot reach a grid kept behind Home: opening another library keeps Home in
    /// its place.)</summary>
    [Theory]
    [InlineData("sign-out")]
    [InlineData("scale")]
    [InlineData("theme")]
    [InlineData("refresh")]
    public void APageKeptByASwap_IsLetGoOf(string what)
    {
        Host((session, app, _) =>
        {
            try
            {
                OpenFilms(session);
                var grid = Grid(session);
                Keys(session, KeyCode.Left, KeyModifiers.Alt);
                Assert.Equal(ApertureView.Library, app.KeptRoute?.View);
                var kept = Weak(app);
                int shown = app.PagesShownAgain;

                switch (what)
                {
                    case "sign-out":
                        app.SignOut(keepAccount: true);
                        Rest(session);
                        Assert.Equal(ApertureStage.Connect, app.Stage);
                        Assert.Null(app.KeptRoute);
                        break;
                    case "scale":
                        session.Window.SetScale(1.5f);
                        Rest(session);
                        Assert.Null(app.KeptRoute);
                        Forward();
                        break;
                    case "theme":
                        session.Application.Theme = Halide.ToHultTheme();
                        Forward();
                        break;
                    case "refresh":
                        app.Refresh();
                        Rest(session);
                        Assert.Null(app.KeptRoute);
                        Forward();
                        break;
                }
                Assert.Equal(shown, app.PagesShownAgain);
                grid = null;
                Collect();
                Assert.False(kept.IsAlive, $"the page kept by a swap outlived a {what}");

                void Forward()
                {
                    Keys(session, KeyCode.Right, KeyModifiers.Alt);
                    session.PumpUntil(() => Descendants(Root(session)).Any(e => e.AutomationId == "card-m001"), TimeSpan.FromSeconds(10));
                    Rest(session);
                    Assert.Equal(ApertureView.Library, app.Current.View);
                    Assert.NotSame(grid, Grid(session));
                }
            }
            finally
            {
                session.Window.SetScale(1f);
                session.PumpFrames(2);
            }
        });
    }

    /// <summary>A sign-out, a move to a screen of another scale and a change of theme let the kept page go:
    /// nothing holds it after a full collection, and Back (or the next session) makes the page again.</summary>
    [Theory]
    [InlineData("sign-out")]
    [InlineData("scale")]
    [InlineData("theme")]
    public void TheKeptPage_IsLetGoOf(string what)
    {
        Host((session, app, _) =>
        {
            try
            {
                app.Navigate(new Route(ApertureView.Settings));
                Rest(session);
                Assert.Equal(ApertureView.Home, app.KeptRoute?.View);
                var kept = Weak(app);
                int shown = app.PagesShownAgain;

                switch (what)
                {
                    case "sign-out":
                        app.SignOut(keepAccount: true);
                        Rest(session);
                        Assert.Equal(ApertureStage.Connect, app.Stage);
                        break;
                    case "scale":
                        session.Window.SetScale(1.5f);
                        Rest(session);
                        Assert.Null(app.KeptRoute);
                        Keys(session, KeyCode.Escape);
                        break;
                    case "theme":
                        session.Application.Theme = Halide.ToHultTheme();
                        Keys(session, KeyCode.Escape);
                        break;
                }
                Assert.Null(app.KeptRoute);
                Assert.Equal(shown, app.PagesShownAgain);
                Collect();
                Assert.False(kept.IsAlive, $"the kept page outlived a {what}");
            }
            finally
            {
                session.Window.SetScale(1f);
                session.PumpFrames(2);
            }
        });
    }

    /// <summary>What changed while the page was away is on it when it comes back. A refresh, and a film
    /// marked watched on its own page (which refreshes), let the kept page go, and Back makes Home again
    /// with the new data; a setting every card shows (titles under posters) is patched into the kept page
    /// by its build, which draws what a full build draws.</summary>
    [Fact]
    public void APageWhoseDataChangedWhileAway_IsBuiltAgain_OrPatched()
    {
        Host((session, app, library) =>
        {
            Keys(session, KeyCode.Right);
            Assert.Equal("resume-m003", Focused(session).AutomationId);   // Continue watching's film
            var before = View(session, ApertureView.Home);
            int shown = app.PagesShownAgain;

            Keys(session, KeyCode.Enter);
            Assert.Equal(("m003", ApertureView.Home), (app.Current.Id, app.KeptRoute?.View));
            session.Window.FindByAutomationId("detail-watched")!.Click();
            session.PumpUntil(() => library.Item("m003")!.Played, TimeSpan.FromSeconds(5));
            Rest(session);
            Assert.Null(app.KeptRoute);
            Keys(session, KeyCode.Escape);
            Assert.Equal(shown, app.PagesShownAgain);
            Assert.NotSame(before, View(session, ApertureView.Home));
            // "Marked watched" stays up until its hold and its fade end on the session's clock, which a Rest
            // moves by as many frames as its 250 ms of real time pump: 18 here, where 154 of the toast's 156
            // frames had passed at the full build's frame below, and a frame or two more on CI's windows-2025
            // runner, where it faded between the two frames. Its time runs out before them, on the session's
            // clock in quarter seconds: a wait of one 1/60 s frame a pump took about 156 renders of Home at
            // 1440×900, and a slow windows-2025 runner did not get through them in 10 s of real time.
            for (int step = 0; step < 40 && app.Toasts.IsShowing; step++)
                session.PumpFrame(TimeSpan.FromMilliseconds(250));
            Assert.False(app.Toasts.IsShowing, "the toast is still up after 10 s of the session's clock");

            // A setting every card shows, changed while Home is away: the kept page comes back with it.
            Keys(session, KeyCode.Right);
            app.Navigate(new Route(ApertureView.Settings));
            Rest(session);
            var home = app.KeptRoot;
            Assert.NotNull(home);
            app.Settings.Data.ShowCardTitles = false;
            Rerender(app);
            Rest(session);
            Keys(session, KeyCode.Escape);
            Assert.Equal(shown + 1, app.PagesShownAgain);
            Assert.Same(home, View(session, ApertureView.Home));
            Assert.DoesNotContain(Descendants(home!).OfType<TextElement>(), t => t.Content.StartsWith("Shelf film", StringComparison.Ordinal));
            var patched = Pixels(session);

            app.Navigate(new Route(ApertureView.Settings));
            Rest(session);
            DropKeptPage(app);
            Keys(session, KeyCode.Escape);
            Assert.NotSame(home, View(session, ApertureView.Home));
            AssertSameFrame(patched, Pixels(session), "the patched Home");
        });
    }

    /// <summary>Open and Back across many pages keeps one page: Home, the same elements every time, and no
    /// item's page after it is left.</summary>
    [Fact]
    public void OpenAndBack_AcrossManyPages_KeepsOnePage()
    {
        Host((session, app, _) =>
        {
            var home = View(session, ApertureView.Home);
            int shown = app.PagesShownAgain;
            var pages = new List<WeakReference>();
            for (int i = 0; i < 24; i++)
            {
                app.Navigate(new Route(ApertureView.Detail, $"x0{i % 7:00}", "Shelf film"));
                session.PumpUntil(() => session.Window.FindByAutomationId("detail-play") is not null, TimeSpan.FromSeconds(5));
                session.PumpFrames(2);
                pages.Add(WeakView(session, ApertureView.Detail));
                Assert.Equal(ApertureView.Home, app.KeptRoute?.View);
                Keys(session, KeyCode.Escape);
                Assert.Same(home, View(session, ApertureView.Home));
            }
            Assert.Equal(shown + 24, app.PagesShownAgain);
            Rest(session);
            Collect();
            // The last one is held by the ref its first verb takes the keyboard through, until another
            // item's page is built (as before round 19).
            Assert.All(pages[..^1], p => Assert.False(p.IsAlive, "an item's page outlived its Back"));
        });
    }

    /// <summary>
    /// Plan 17's suite scenario (l), here because the perf suite hosts no app (as (j) and (k) are
    /// HomeShelfTurnTests and ArtworkLandingTests): Home, a library, a film, Back, Back, then Forward and Back
    /// twice between Home and the library, each step counted: UI-thread bytes from the key to the end of its frame,
    /// and elements made (in the window after that frame and in neither the window nor the kept page before). The
    /// table goes to the test's output (<c>--logger "console;verbosity=detailed"</c>). It guards round 20's swap:
    /// between Home and the library each way makes no element and allocates under half the full build of Home the
    /// second Back makes (headless: 183 KB and 176 elements; before the swap, Forward to the grid 295 KB and 287
    /// elements, Back to Home 183–186 KB and 176).
    /// </summary>
    [Fact]
    public void TheWalk_HomeLibraryFilmBackBack_ThenBackAndForwardTwice_MakesNothingBetweenHomeAndTheLibrary()
    {
        Host((session, app, _) =>
        {
            var steps = new List<(string Name, double Kb, int Made, int Builds)>();
            Step("the library by the rail", () => session.Window.FindByAutomationId("rail-films")!.Click());
            Step("a film from the grid", () => session.Window.PressKey(KeyCode.Enter));
            var back = Step("Back to the library", () => session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt));
            var fullHome = Step("Back to Home", () => session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt));
            var swaps = new[]
            {
                Step("Forward to the library", () => session.Window.PressKey(KeyCode.Right, KeyModifiers.Alt)),
                Step("Back to Home", () => session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt)),
                Step("Forward to the library", () => session.Window.PressKey(KeyCode.Right, KeyModifiers.Alt)),
                Step("Back to Home", () => session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt)),
            };
            foreach (var (name, kb, made, builds) in steps)
                _output.WriteLine(FormattableString.Invariant($"{name,-26} {kb,7:0.0} KB {made,4} made {builds,2} builds"));

            Assert.True(back.Made <= 5, $"Back to the kept library made {back.Made} elements");
            Assert.True(fullHome.Made > 100, $"Home made again made only {fullHome.Made} elements");
            Assert.All(swaps, s =>
            {
                Assert.True(s.Made <= 5, $"{s.Name} made {s.Made} elements");
                Assert.True(s.Kb < fullHome.Kb / 2, $"{s.Name} allocated {s.Kb:0.0} KB, against {fullHome.Kb:0.0} for Home made again");
            });

            (string Name, double Kb, int Made, int Builds) Step(string name, Action input)
            {
                var seen = new ConditionalWeakTable<Element, object>();
                Mark(Root(session));
                if (app.KeptRoot is { } kept) Mark(kept);
                int builds = app.Builds;
                long before = GC.GetAllocatedBytesForCurrentThread();
                input();
                for (int i = 0; i < 20 && !session.PumpFrame(); i++) { }
                double kb = (GC.GetAllocatedBytesForCurrentThread() - before) / 1024.0;
                var step = (name, kb, Descendants(Root(session)).Count(e => !seen.TryGetValue(e, out var mark)), app.Builds - builds);
                steps.Add(step);
                session.PumpUntil(() => app.Posters.PendingCount == 0, TimeSpan.FromSeconds(10));
                Rest(session);
                return step;

                void Mark(Element e)
                {
                    seen.AddOrUpdate(e, Marked);
                    foreach (var child in e.Children) Mark(child);
                }
            }
        });
    }

    // ── Reading the screen ───────────────────────────────────────────────

    private static Element View(HeadlessSession session, ApertureView view) =>
        Descendants(Root(session)).Single(e => e.Key == "view-" + view);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference WeakView(HeadlessSession session, ApertureView view) => new(View(session, view));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Weak(ApertureApp app) => new(app.KeptRoot);

    private static ScrollViewElement Grid(HeadlessSession session) =>
        Descendants(Root(session)).OfType<ScrollViewElement>().Single(e => e.AutomationId == "library-grid");

    private static BoxElement Focused(HeadlessSession session) =>
        Assert.IsAssignableFrom<BoxElement>(session.Window.Window.FocusedElement);

    private static List<BoxElement> HomeCards(Element home) =>
        Descendants(home).OfType<BoxElement>()
            .Where(e => e.AutomationId?.StartsWith("card-", StringComparison.Ordinal) == true).ToList();

    /// <summary>The picture elements under a root that draw their picture (a cover fit).</summary>
    private static List<ImageElement> Pictures(Element root) =>
        Descendants(root).OfType<ImageElement>().Where(i => i.Fit == ImageFit.Cover && i.Source is { IsLoaded: true }).ToList();

    /// <summary>A card drawing its picture (a cover fit), not the placeholder glyph.</summary>
    private static bool HasPicture(BoxElement card) =>
        Descendants(card).OfType<ImageElement>().Any(i => i.Fit == ImageFit.Cover && i.Source is { IsLoaded: true });

    /// <summary>The two frames are the same bytes; if not, how many pixels differ and where.</summary>
    private static void AssertSameFrame(byte[] expected, byte[] actual, string what)
    {
        if (expected.AsSpan().SequenceEqual(actual)) return;
        const int width = 1440;
        int differ = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int i = 0; i + 3 < Math.Min(expected.Length, actual.Length); i += 4)
        {
            if (expected.AsSpan(i, 4).SequenceEqual(actual.AsSpan(i, 4))) continue;
            differ++;
            int x = i / 4 % width, y = i / 4 / width;
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        Assert.Fail($"{what} draws another frame than a full build: {differ} pixels differ in x {left}–{right}, y {top}–{bottom}");
    }

    /// <summary>The window's frame, with the pointer out of it (a hover look or a tooltip is the pointer's,
    /// not the page's) and no toast up: a toast's fades run on the session's clock, which a Rest moves by as
    /// many frames as the machine pumps in its 250 ms, so two frames with one up differ on one machine and
    /// not on another.</summary>
    private static byte[] Pixels(HeadlessSession session)
    {
        session.Window.MouseLeaveWindow();
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        Assert.False(Descendants(Root(session)).OfType<ToastElement>().Any(), "a toast is up in the frame");
        using var image = session.Window.CapturePixels();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
        return bitmap.Bytes;
    }

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(session.Window.Window)!;

    // ── Driving ──────────────────────────────────────────────────────────

    private static void Keys(HeadlessSession session, KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        session.Window.PressKey(key, modifiers);
        Rest(session);
    }

    private static void OpenFilms(HeadlessSession session)
    {
        session.Window.FindByAutomationId("rail-films")!.Click();
        session.PumpUntil(() => Descendants(Root(session)).Any(e => e.AutomationId == "card-m001"), TimeSpan.FromSeconds(10));
        Rest(session);
    }

    /// <summary>Lets the page go as if nothing were kept, for the full build the kept page is held to.</summary>
    private static void DropKeptPage(ApertureApp app) =>
        typeof(ApertureApp).GetMethod("DropKeptPage", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, null);

    private static void Rerender(ApertureApp app) =>
        typeof(ApertureApp).GetMethod("Rerender", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, null);

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    /// <summary>Pumps for a while in real time: loads and artwork come back on the thread pool.</summary>
    private static void Rest(HeadlessSession session)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < 250) { session.PumpFrame(); Thread.Sleep(5); }
        session.PumpFrames(2);
    }

    // ── Hosting ──────────────────────────────────────────────────────────

    /// <summary>Home of four shelves (Continue watching, the latest in Films and in two libraries of seven)
    /// and a library of 300 films, at 1440×900.</summary>
    private static void Host(Action<HeadlessSession, ApertureApp, FakeMediaLibrary> body, Artwork? artwork = null)
    {
        var library = new FakeMediaLibrary()
            .AddLibrary("movies", "Films", LibraryKind.Movies);
        for (int i = 0; i < 300; i++)
            library.AddMovie($"m{i:000}", $"Film number {i:000}", "movies", 1950 + i % 70, 80 + i % 60,
                resume: i == 3 ? TimeSpan.FromMinutes(20) : null);
        for (int l = 0; l < 2; l++)
        {
            library.AddLibrary($"lib{l}", $"Shelf {l}", LibraryKind.Movies);
            for (int i = 0; i < 7; i++)
                library.AddMovie($"x{l}{i:00}", $"Shelf film {l}-{i:00}", $"lib{l}", 1960 + i, 90 + i);
        }
        library.ResumeIds.Add("m003");

        using var session = HeadlessSession.Create(1440, 900);
        var settingsPath = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"), "settings.json");
        ApertureApp? app = null;
        try
        {
            var settings = new ApertureSettings(new InMemoryCredentialStore(), settingsPath);
            app = new ApertureApp(session.Application, session.Window.Window, settings, library,
                posterHttp: new HttpClient(artwork ?? new Artwork(open: true)));
            // No tooltips: one opens for what has the keyboard after half a second on the session's clock, which a
            // Rest moves by as many frames as the machine pumps, and with one open Escape closes it and does not go back.
            session.Application.Theme = session.Application.Theme.With(new TooltipTheme { ShowDelay = 1e6f });
            session.Application.SetRoot(app.Mount());
            session.PumpUntil(() => Descendants(Root(session)).Any(e => e.AutomationId == "card-x100"), TimeSpan.FromSeconds(10));
            Rest(session);
            body(session, app, library);
        }
        finally
        {
            app?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(settingsPath)!, true); } catch (IOException) { }
        }
    }

    /// <summary>A small picture for every artwork request, a colour per item, once the gate is open; until
    /// then every request waits.</summary>
    private sealed class Artwork(bool open) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _gate = Gate(open);
        private int _requests;

        private static TaskCompletionSource Gate(bool open)
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (open) gate.SetResult();
            return gate;
        }

        public void Open() => _gate.TrySetResult();

        /// <summary>The requests made so far.</summary>
        public int Requests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _requests);
            await _gate.Task.WaitAsync(ct).ConfigureAwait(false);
            var path = request.RequestUri!.AbsolutePath;
            uint hash = 2166136261;
            foreach (char c in path) hash = (hash ^ c) * 16777619;
            using var bitmap = new SkiaSharp.SKBitmap(40, 60);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            canvas.Clear(new SkiaSharp.SKColor((byte)(40 + hash % 180), (byte)(40 + hash / 180 % 180), 90));
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(data.ToArray()) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return response;
        }
    }
}
