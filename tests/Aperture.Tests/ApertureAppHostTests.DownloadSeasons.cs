using Aperture;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using HultUI.Core.Accessibility;
using HultUI.Headless;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Slice 5 of downloads (docs/design/OFFLINE-DOWNLOADS.md §3, §7): a season's Download and its
/// menu, the mark on a downloaded card, the Downloads page's Delete watched, where new downloads go,
/// and the sign-out question that offers to delete them.
/// </summary>
public partial class ApertureAppHostTests
{
    /// <summary>The fixture with a second season of three 45-minute episodes, all with a size.</summary>
    private static FakeMediaLibrary SeasonLibrary()
    {
        var library = Library().AddSeason("s1", 2, 3);
        for (int e = 1; e <= 3; e++) library.DownloadSizes[$"s1-s2e{e}"] = 64_000;
        return library;
    }

    private static void OpenSeasonPage(HeadlessSession session, ApertureApp app)
    {
        app.Navigate(new Route(ApertureView.Detail, "s1-s2", "Season 2"));
        PumpUntil(session, () => session.Window.FindByAutomationId("detail-download-season") is not null, "the season's Download");
    }

    private static IReadOnlyList<HultUI.Core.Elements.ContextMenuItem> SeasonMenu(HeadlessSession session) =>
        session.Window.FindByAutomationId("detail-download-season")!.Element.ContextMenuItems!();

    /// <summary>The open question's button named <paramref name="label"/> (Dialog.Confirm's have no ids).</summary>
    private static void Answer(HeadlessSession session, string label)
    {
        PumpUntil(session, () => session.Window.FindByRole(AccessibilityRole.Button, label) is not null, "the question");
        session.Window.FindByRole(AccessibilityRole.Button, label)!.Click();
        session.PumpFrame();
    }

    [Fact]
    public void DownloadSeason_QueuesEachEpisodeInOrder_WithOneChoice_AndEachEpisodesOwnTrackInTheLanguage()
    {
        var library = SeasonLibrary();
        // The same language at a different index in each: a season's copy asks for it by language.
        library.DownloadChoices["s1-s2e1"] = new DownloadChoices(1_000_000_000, TimeSpan.FromMinutes(45), 1080,
            [new DownloadTrack(1, "English - Default", "eng", true), new DownloadTrack(2, "Japanese", "jpn", false)], []);
        library.DownloadChoices["s1-s2e2"] = new DownloadChoices(1_000_000_000, TimeSpan.FromMinutes(45), 1080,
            [new DownloadTrack(3, "Japanese", "jpn", false), new DownloadTrack(4, "English - Default", "eng", true)], []);
        // None in the language: the episode's default.
        library.DownloadChoices["s1-s2e3"] = new DownloadChoices(1_000_000_000, TimeSpan.FromMinutes(45), 1080,
            [new DownloadTrack(1, "English - Default", "eng", true)], [new DownloadTrack(6, "English - PGSSUB", "eng", false)]);
        var server = new SmallerCopyTests.FakeHlsServer(segments: 2);
        HostDownloads(library, server, (session, app, _) =>
        {
            OpenSeasonPage(session, app);
            Assert.True(Shows(session, "Download Season 2"));
            session.Window.FindByAutomationId("detail-download-season")!.Click();
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-confirm") is not null, "the sheet");
            Assert.True(Shows(session, "Brackwell · 3 episodes"));
            // The three originals together.
            PumpUntil(session, () => Shows(session, ApertureApp.Size(3_000_000_000)), "the season's size");

            session.Window.FindByAutomationId("download-quality-copy720")!.Click();
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-audio") is not null, "the copy's choices");
            Assert.True(Shows(session, "Audio: Japanese"));
            // Nothing burned in for a season: one episode's picture subtitle is not the next one's.
            Assert.Null(session.Window.FindByAutomationId("download-sheet-burn"));
            // Two hours fifteen of 720p.
            Assert.True(Shows(session, "about " + ApertureApp.Size(DownloadQualities.Estimate(DownloadQuality.Copy720, TimeSpan.FromMinutes(135))!.Value)));

            session.Window.FindByAutomationId("download-sheet-confirm")!.Click();
            PumpUntil(session, () => Enumerable.Range(1, 3).All(e => app.Downloads!.Catalog.Find($"s1-s2e{e}")?.State == DownloadState.Done),
                "the season", seconds: 30);
            var asked = library.CopyRequests.ToList();
            Assert.Equal(["s1-s2e1", "s1-s2e2", "s1-s2e3"], asked.Select(a => a.ItemId));
            Assert.Equal([2, 3, 1], asked.Select(a => a.Request.AudioStreamIndex));
            Assert.All(asked, a => Assert.Equal(DownloadQuality.Copy720, a.Request.Quality));
            Assert.All(asked, a => Assert.Null(a.Request.BurnSubtitleIndex));
            PumpUntil(session, () => Shows(session, "3 of 3 downloaded"), "the season's count");
        }, prepare: (settings, _) => settings.Data.PreferredAudioLanguage = "jpn");
    }

    [Fact]
    public void ASeasonPartlyDownloaded_SaysHowMany_ItsMenuDownloadsTheRest_AndDeletesThemAll()
    {
        var library = SeasonLibrary();
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(64_000));
        HostDownloads(library, files, (session, app, _) =>
        {
            OpenSeasonPage(session, app);
            PumpUntil(session, () => Shows(session, "1 of 3 downloaded"), "the season's count");
            // The downloaded episode says so; the others do not.
            PumpUntil(session, () => session.Window.FindByAutomationId("episode-s1-s2e1") is not null, "the episodes");
            Assert.EndsWith(", downloaded", session.Window.FindByAutomationId("episode-s1-s2e1")!.Name);
            Assert.DoesNotContain("downloaded", session.Window.FindByAutomationId("episode-s1-s2e2")!.Name);

            var menu = SeasonMenu(session);
            Assert.Equal(["Download the other 2…", "Delete the season's downloads"], menu.Select(i => i.Label));
            menu[0].Action!();
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-confirm") is not null, "the sheet");
            Assert.Equal(["s1-s2e2", "s1-s2e3"], app.OpenSheet!.Items.Select(i => i.Id));
            session.Window.FindByAutomationId("download-sheet-confirm")!.Click();
            PumpUntil(session, () => app.Downloads!.Catalog.Snapshot().Count(r => r.State == DownloadState.Done) == 3, "the rest");
            PumpUntil(session, () => Shows(session, "3 of 3 downloaded"), "the season's new count");
            Assert.DoesNotContain(SeasonMenu(session), i => i.Label.StartsWith("Download", StringComparison.Ordinal));

            SeasonMenu(session).Single(i => i.Label == "Delete the season's downloads").Action!();
            PumpUntilShown(session, "Delete the season's downloads?");
            Assert.True(Shows(session, "3 episodes of Season 2"));
            Answer(session, "Delete");
            PumpUntil(session, () => app.Downloads!.Catalog.Snapshot().Count == 0, "the deletion");
            PumpUntil(session, () => Shows(session, "Download Season 2"), "the season's Download back");
            Assert.False(Directory.Exists(app.Downloads!.Catalog.ItemFolder("s1-s2e1")));
        }, prepare: (_, root) => PutDownload(root, library, "s1-s2e1"));
    }

    [Fact]
    public void ASeasonDownloading_ItsMenuCancelsWhatIsOnItsWay()
    {
        var library = SeasonLibrary();
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(64_000)) { HoldAfter = 10_000 };
        HostDownloads(library, files, (session, app, _) =>
        {
            OpenSeasonPage(session, app);
            session.Window.FindByAutomationId("detail-download-season")!.Click();
            PumpUntil(session, () => session.Window.FindByAutomationId("download-sheet-confirm") is not null, "the sheet");
            session.Window.FindByAutomationId("download-sheet-confirm")!.Click();
            PumpUntil(session, () => app.Downloads!.IsDownloading, "the first episode to start");
            PumpUntil(session, () => Shows(session, "Downloading · 0 of 3"), "the season's progress");

            SeasonMenu(session).Single(i => i.Label == "Cancel the season's downloads").Action!();
            PumpUntil(session, () => app.Downloads!.Catalog.Snapshot().Count == 0, "the cancel");
            PumpUntil(session, () => Shows(session, "Download Season 2"), "the season's Download back");
            files.Release();
        });
    }

    [Fact]
    public void DownloadedCards_AreMarked_AndDeleteWatched_TakesOnlyTheWatched()
    {
        var library = Library();
        HostDownloads(library, new DownloadQueueTests.FakeFileServer(FileBytes(64)), (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpUntil(session, () => session.Window.FindByAutomationId("card-m3") is not null, "the films");
            Assert.EndsWith(", downloaded", session.Window.FindByAutomationId("card-m1")!.Name);
            Assert.EndsWith(", downloaded", session.Window.FindByAutomationId("card-m3")!.Name);
            Assert.DoesNotContain("downloaded", session.Window.FindByAutomationId("card-m2")!.Name);

            app.Navigate(new Route(ApertureView.Downloads));
            PumpUntil(session, () => session.Window.FindByAutomationId("downloads-delete-watched") is not null, "Delete watched");
            session.Window.FindByAutomationId("downloads-delete-watched")!.Click();
            PumpUntilShown(session, "Delete watched downloads?");
            Assert.True(Shows(session, "1 watched download, " + ApertureApp.Size(4096)));
            Answer(session, "Delete");
            PumpUntil(session, () => app.Downloads!.Catalog.Find("m3") is null, "the watched one to go");
            Assert.NotNull(app.Downloads!.Catalog.Find("m1"));
            PumpUntil(session, () => session.Window.FindByAutomationId("downloads-delete-watched") is null, "Delete watched to go");

            // The mark follows: the deleted one's card has none.
            PumpUntil(session, () => !app.IsDownloaded("m3"), "the set to forget it");
            app.Navigate(new Route(ApertureView.Library, "movies", "Films"));
            PumpUntil(session, () => session.Window.FindByAutomationId("card-m3") is { } card
                                     && card.Name?.EndsWith(", downloaded", StringComparison.Ordinal) == false, "the mark to go");
            Assert.EndsWith(", downloaded", session.Window.FindByAutomationId("card-m1")!.Name);
        }, prepare: (_, root) =>
        {
            PutDownload(root, library, "m1");
            PutDownload(root, library, "m3");
        });
    }

    [Fact]
    public void SettingsStorage_SendsNewDownloadsToTheChosenFolder_AndThoseMadeStayWhereTheyAre()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 64_000;
        var files = new DownloadQueueTests.FakeFileServer(FileBytes(64_000));
        ApertureSettings? kept = null;
        HostDownloads(library, files, (session, app, root) =>
        {
            var queue = app.Downloads!;
            var elsewhere = Path.Combine(Path.GetDirectoryName(root)!, "Elsewhere");
            string? openedOn = null;
            app.PickFolder = start =>
            {
                openedOn = start;
                return Task.FromResult<string?>(elsewhere);
            };

            app.Navigate(new Route(ApertureView.Settings));
            PumpUntil(session, () => session.Window.FindByAutomationId("settings-download-folder") is not null, "Change…");
            Assert.True(Shows(session, queue.Catalog.Folder));
            Assert.Null(session.Window.FindByAutomationId("settings-download-folder-default"));
            ClickInView(session, "settings-download-folder");
            PumpUntil(session, () => queue.NewRoot == elsewhere, "the new folder");
            Assert.Equal(queue.Catalog.Folder, openedOn);
            Assert.Equal(elsewhere, kept!.Data.DownloadFolder);
            PumpUntil(session, () => Shows(session, queue.Catalog.FolderUnder(elsewhere)), "the folder shown");
            Assert.True(Shows(session, "Downloads already made stay where they are"));

            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            DownloadFromPage(session);
            PumpUntil(session, () => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the download");
            Assert.Equal(elsewhere, queue.Catalog.Find("m1")!.Root);
            var video = queue.Catalog.VideoPath("m1")!;
            Assert.StartsWith(queue.Catalog.FolderUnder(elsewhere), video, StringComparison.Ordinal);
            Assert.Equal(files.Content, File.ReadAllBytes(video));

            // Back to the default: the one made stays where it is, and plays from there.
            app.Navigate(new Route(ApertureView.Settings));
            PumpUntil(session, () => session.Window.FindByAutomationId("settings-download-folder-default") is not null, "the way back");
            ClickInView(session, "settings-download-folder-default");
            PumpUntil(session, () => queue.NewRoot is null, "the default folder");
            Assert.Null(kept.Data.DownloadFolder);
            Assert.Equal(video, queue.Catalog.VideoPath("m1"));

            // Deleting it clears its folder in the other place.
            app.CardMenu(app.Library!.GetItemAsync("m1").Result.Value).Single(i => i.Label == "Delete download").Action!();
            PumpUntil(session, () => queue.Catalog.Find("m1") is null, "the deletion");
            Assert.False(Directory.Exists(Path.GetDirectoryName(video)));
        }, prepare: (settings, _) => kept = settings);
    }

    [Fact]
    public void AFolderChosenEarlier_IsWhereTheNextSessionsDownloadsGo()
    {
        var library = Library();
        string? chosen = null;
        HostDownloads(library, new DownloadQueueTests.FakeFileServer(FileBytes(64)), (session, app, root) =>
        {
            Assert.Equal(chosen, app.Downloads!.NewRoot);
        }, prepare: (settings, root) =>
        {
            chosen = Path.Combine(Path.GetDirectoryName(root)!, "Chosen");
            settings.Data.DownloadFolder = chosen;
        });
    }

    [Fact]
    public void SigningOutWithDownloads_Asks_AndKeepsThemUnlessToldToDelete()
    {
        foreach (bool delete in new[] { false, true })
        {
            var library = Library();
            string? videoPath = null;
            HostDownloads(library, new DownloadQueueTests.FakeFileServer(FileBytes(64)), (session, app, root) =>
            {
                videoPath = app.Downloads!.Catalog.VideoPath("m1");
                app.Navigate(new Route(ApertureView.Settings));
                PumpUntil(session, () => session.Window.FindByAutomationId("settings-signout") is not null, "Sign out");
                ClickInView(session, "settings-signout");
                PumpUntil(session, () => session.Window.FindByAutomationId("signout-question") is not null, "the question");
                Assert.True(Shows(session, "1 download (" + ApertureApp.Size(4096) + ") stays on this device"));

                // Cancel signs nobody out.
                session.Window.FindByAutomationId("signout-cancel")!.Click();
                PumpUntil(session, () => session.Window.FindByAutomationId("signout-question") is null, "the question to close");
                Assert.NotNull(app.Library);

                ClickInView(session, "settings-signout");
                PumpUntil(session, () => session.Window.FindByAutomationId("signout-question") is not null, "the question again");
                session.Window.FindByAutomationId(delete ? "signout-delete" : "signout-keep")!.Click();
                PumpUntil(session, () => app.Library is null, "the sign-out");
                Assert.Null(app.Downloads);

                var catalog = new DownloadCatalog(root, library.Server.Id, library.User.Id.ToString("N"));
                Assert.Equal(delete ? 0 : 1, catalog.Snapshot().Count);
                Assert.Equal(!delete, File.Exists(videoPath));
            }, prepare: (_, root) => PutDownload(root, library, "m1"));
            Assert.NotNull(videoPath);
        }
    }
}
