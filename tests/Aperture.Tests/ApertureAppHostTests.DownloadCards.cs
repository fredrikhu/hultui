using Aperture;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using HultUI.Core.Events;
using HultUI.Headless;
using HultUI.Media.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// The Downloads page keeps its finished downloads' cards (plan 17 round 22): it builds once a second while anything
/// downloads and on each state that moves, and it made every finished card again each time, from a fresh read of every
/// record. A card is now made again only when what it shows changed, and the finished downloads are read again only
/// when one of them, or a watch made offline, moved.
/// </summary>
public partial class ApertureAppHostTests
{
    /// <summary>The Downloads page with <paramref name="finished"/> finished films and a season of
    /// <paramref name="going"/> episodes on its way, the first held part-way (<see cref="HoldADownload"/>).</summary>
    private static void HostFinishedAndGoing(int finished, int going,
        Action<HeadlessSession, ApertureApp, FakeMediaLibrary, DownloadQueueTests.FakeFileServer> body)
    {
        var library = Library().AddSeason("s1", 2, going);
        for (int e = 1; e <= going; e++) library.DownloadSizes[$"s1-s2e{e}"] = 400_000;
        for (int i = 0; i < finished; i++) library.AddMovie($"f{i:000}", $"Film {i:000}", "movies", 1950 + i % 60, 90 + i % 50);
        var files = HeldFiles();
        HostDownloads(library, files, (session, app, _) =>
        {
            PumpUntil(session, () => app.Downloads is not null, "the account's downloads");
            HoldADownload(session, app, library, [.. Enumerable.Range(1, going).Select(e => $"s1-s2e{e}")]);
            app.Navigate(new Route(ApertureView.Downloads));
            PumpUntil(session, () => session.Window.FindByAutomationId($"resume-f{finished - 1:000}") is not null, "the last card");
            PumpFor(session, 300);
            body(session, app, library, files);
        }, prepare: (_, root) =>
        {
            for (int i = 0; i < finished; i++) PutDownload(root, library, $"f{i:000}");
        });
    }

    [Fact]
    public void TheDownloadsPage_MakesNoFinishedCardAgain_ForProgress_OrForAStateMovingOnItsWay()
    {
        HostFinishedAndGoing(60, 10, (session, app, _, _) =>
        {
            var queue = app.Downloads!;
            int made = app.DownloadCardsMade, reads = app.DownloadedItemsRead, builds = app.Builds;

            // Progress: the bars and the bytes, built at most once a second.
            int told = Ticks(session, queue, "s1-s2e1", 6, i => 150_000 + (i + 1) * 20_000);
            Assert.True(told >= 3, $"{told} ticks told");
            Assert.True(app.Builds > builds, "the page built for its progress");

            // A state that moves for a download on its way: a waiting episode paused, then resumed.
            builds = app.Builds;
            queue.Pause("s1-s2e5");
            PumpUntil(session, () => session.Window.FindByAutomationId("download-resume-s1-s2e5") is not null, "the row's Resume");
            queue.Resume("s1-s2e5");
            PumpUntil(session, () => session.Window.FindByAutomationId("download-pause-s1-s2e5") is not null, "the row's Pause");
            Assert.True(app.Builds > builds, "the page built for the states");

            Assert.Equal(made, app.DownloadCardsMade);
            Assert.Equal(reads, app.DownloadedItemsRead);
            Assert.Equal(60, Enumerable.Range(0, 60).Count(i => session.Window.FindByAutomationId($"resume-f{i:000}") is not null));
        });
    }

    [Fact]
    public void AFinishedDownloadThatChanges_ShowsItOnItsCard_AndTheOthersStay()
    {
        HostFinishedAndGoing(60, 2, (session, app, library, _) =>
        {
            var queue = app.Downloads!;
            int made = app.DownloadCardsMade;

            // Its details read again with a new name: no state moves, and the page's next build shows it.
            var renamed = DownloadedItem.From(library.Item("f003")! with { Name = "Film 003, renamed" });
            queue.Catalog.Update("f003", r => r.Item = renamed, save: false);
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-f003")!.Name!.StartsWith("Play Film 003, renamed", StringComparison.Ordinal),
                "the new name");
            Assert.Equal(made + 1, app.DownloadCardsMade);

            // Failed: out of the cards, and into the rows with what went wrong.
            queue.Catalog.Update("f006", r => { r.State = DownloadState.Failed; r.Error = "The file is gone"; });
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-f006") is null
                                     && session.Window.FindByAutomationId("download-retry-f006") is not null, "the failure");
            Assert.True(Shows(session, "Failed: The file is gone"));

            // Deleted: gone from the page.
            app.RemoveDownload("f010");
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-f010") is null, "the deletion");

            // The cards after the two that went moved up a place each and were made again; none before them was.
            Assert.Equal(58, Enumerable.Range(0, 60).Count(i => session.Window.FindByAutomationId($"resume-f{i:000}") is not null));
            Assert.InRange(app.DownloadCardsMade - made, 1 + 53, 1 + 53 + 49);
            Assert.StartsWith("Play Film 005,", session.Window.FindByAutomationId("resume-f005")!.Name);
        });
    }

    [Fact]
    public void Offline_AFinishedDownloadWatchedThere_ShowsWhereItWasLeftOnItsCard()
    {
        var library = Library();
        var backend = new FakeMediaBackend { Duration = TimeSpan.FromMinutes(162) };
        HostDownloads(library: null, new DownloadQueueTests.FakeFileServer([]), (session, app, _) =>
        {
            PumpUntil(session, () => app.IsOffline, "the offline start");
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-m1") is not null, "the downloaded card");
            Assert.StartsWith("Play Stonereach", session.Window.FindByAutomationId("resume-m1")!.Name);
            session.Window.FindByAutomationId("resume-m1")!.Click();
            PumpUntil(session, () => backend.Source is not null, "the player");
            PlayQuietly(session, backend, 3);
            session.PumpFrame();
            app.StopPlayback(report: true);
            // The watch is kept on the device (the progress store), not in the catalogue: the card says so.
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-m1")?.Name?.StartsWith("Resume Stonereach", StringComparison.Ordinal) == true,
                "the card's resume point");
        }, () => backend,
        prepare: (settings, root) =>
        {
            settings.Remember(library.Server, library.User);
            PutDownload(root, library, "m1");
            PutDownload(root, library, "m3");
        },
        connect: (_, _, _) => Task.FromResult(ApertureResult<IMediaLibrary>.Fail(ApertureFailureKind.Network, "unreachable")));
    }

    [Fact]
    public void TheKeyboardStaysOnAFinishedCard_WhenACardBeforeItGoes_AndWhenTheLastDownloadFinishes()
    {
        HostFinishedAndGoing(20, 1, (session, app, _, files) =>
        {
            // The page opens with the keyboard on its first card; three keys right, on the fourth.
            PumpUntil(session, () => Focused(session) == "resume-f000", "the keyboard on the first card");
            for (int i = 0; i < 3; i++)
            {
                session.Window.PressKey(KeyCode.Right);
                PumpFor(session, 100);
            }
            PumpUntil(session, () => Focused(session) == "resume-f003", "the keyboard on the fourth card");
            var card = FocusedElement(session);

            // A card before it deleted: the cards after it move up a place, and the keyboard stays on its own,
            // the same element. (Matched by place, it was the card that moved into the place: f004's.)
            app.RemoveDownload("f000");
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-f000") is null, "the deletion");
            PumpFor(session, 200);
            Assert.Same(card, FocusedElement(session));
            Assert.Equal("resume-f003", Focused(session));

            // The last download on its way finishes: the In progress part goes and its card comes.
            files.HoldAfter = null;
            files.Release();
            PumpUntil(session, () => session.Window.FindByAutomationId("resume-s1-s2e1") is not null
                                     && session.Window.FindByAutomationId("download-s1-s2e1") is null, "the download");
            PumpFor(session, 200);
            Assert.Same(card, FocusedElement(session));
            Assert.Equal("resume-f003", Focused(session));
        });
    }
}
