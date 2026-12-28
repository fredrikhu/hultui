using Aperture;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using HultUI.Headless;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// What a download's progress costs the pages (plan 17 round 22, scenario o): a progress tick comes about four
/// times a second on every page while bytes move, and only what shows progress may build for it. Each test holds
/// a download part-way, so no state moves, and makes the ticks itself by moving the record's bytes.
/// </summary>
public partial class ApertureAppHostTests
{
    /// <summary>Downloads of <paramref name="itemIds"/>, the first held part-way, its bytes at 150,000 of 400,000.</summary>
    private static void HoldADownload(HeadlessSession session, ApertureApp app, FakeMediaLibrary library, params string[] itemIds)
    {
        foreach (var id in itemIds) app.Downloads!.Enqueue(library.Item(id)!);
        PumpUntil(session, () => app.Downloads!.Catalog.Find(itemIds[0]) is { State: DownloadState.Running, Bytes: >= 150_000 },
            "the download to be held");
        // The queue's last word on the bytes that moved comes up to half a second after them.
        PumpFor(session, 800);
    }

    private static void PumpFor(HeadlessSession session, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            session.PumpFrame();
            Thread.Sleep(5);
        }
    }

    /// <summary>Progress with no state moving: the record's bytes set, and a quarter of a second for the queue
    /// to tell the pages each time. Returns how many ticks it told.</summary>
    private static int Ticks(HeadlessSession session, DownloadQueue queue, string itemId, int count, Func<int, long>? bytes = null)
    {
        int told = 0;
        void Count() => Interlocked.Increment(ref told);
        queue.Changed += Count;
        try
        {
            for (int i = 0; i < count; i++)
            {
                long? at = bytes?.Invoke(i);
                queue.Catalog.Update(itemId, r => r.Bytes = at ?? r.Bytes, save: false);
                PumpFor(session, 300);
            }
            PumpFor(session, 700);
        }
        finally
        {
            queue.Changed -= Count;
        }
        return Volatile.Read(ref told);
    }

    private static DownloadQueueTests.FakeFileServer HeldFiles() => new(FileBytes(400_000)) { HoldAfter = 150_000 };

    [Fact]
    public void AProgressTick_OnHome_CopiesNoRecord_AndBuildsNothing_TillAStateMoves()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 400_000;
        var files = HeldFiles();
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Home));
            PumpFor(session, 300);
            HoldADownload(session, app, library, "m1");
            var queue = app.Downloads!;

            int looks = app.DownloadStateLooks, builds = app.Builds;
            int told = Ticks(session, queue, "m1", 6);
            Assert.True(told >= 3, $"{told} ticks told");
            // Not a record copied for the states, not a build: Home shows no progress.
            Assert.Equal(looks, app.DownloadStateLooks);
            Assert.Equal(builds, app.Builds);

            // A state that moves is looked at, and Home builds for it (the card's downloaded mark).
            files.Release();
            PumpUntil(session, () => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the download");
            PumpUntil(session, () => app.IsDownloaded("m1"), "the downloaded mark");
            Assert.True(app.DownloadStateLooks > looks);
            Assert.True(app.Builds > builds);
        });
    }

    [Fact]
    public void ASeasonDownloading_BuildsItsPageForEachStateThatMoves_NotForProgress_AndShowsNoNotification()
    {
        var library = Library().AddSeason("s1", 2, 3);
        for (int e = 1; e <= 3; e++) library.DownloadSizes[$"s1-s2e{e}"] = 400_000;
        var files = HeldFiles();
        DownloadQueueTests.FakePlatform? platform = null;
        HostDownloads(library, files, (session, app, _) =>
        {
            OpenSeasonPage(session, app);
            HoldADownload(session, app, library, "s1-s2e1", "s1-s2e2", "s1-s2e3");
            PumpUntil(session, () => Shows(session, "Downloading · 0 of 3"), "the season's progress");
            var queue = app.Downloads!;

            // The season's button counts its episodes' states and their rows say which are downloaded:
            // progress moves neither, so the page does not build for it.
            int builds = app.Builds;
            int told = Ticks(session, queue, "s1-s2e1", 6, i => 150_000 + (i + 1) * 20_000);
            Assert.True(told >= 3, $"{told} ticks told");
            Assert.Equal(builds, app.Builds);
            Assert.True(Shows(session, "Downloading · 0 of 3"));

            // Each episode that finishes moves a state, and the page builds for it.
            files.Release();
            PumpUntil(session, () => Shows(session, "Downloading · 1 of 3") || Shows(session, "Downloading · 2 of 3")
                                     || Shows(session, "3 of 3 downloaded"), "the first episode counted");
            Assert.True(app.Builds > builds);
            PumpUntil(session, () => Shows(session, "3 of 3 downloaded"), "the season", seconds: 30);
            Assert.EndsWith(", downloaded", session.Window.FindByAutomationId("episode-s1-s2e1")!.Name);
            // The desktop's platform shows no progress outside the app: it was asked to show none.
            Assert.Equal(0, platform!.Shown);
        }, platform: root => platform = new DownloadQueueTests.FakePlatform(root) { ShowsProgress = false });
    }

    [Fact]
    public void AFilmDownloading_BuildsItsDownloadButtonAlone_WhenWhatItSaysMoves_AtMostOnceASecond()
    {
        var library = Library();
        library.DownloadSizes["m1"] = 400_000;
        var files = HeldFiles();
        HostDownloads(library, files, (session, app, _) =>
        {
            app.Navigate(new Route(ApertureView.Detail, "m1", "Stonereach"));
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download") is not null, "the Download button");
            var before = session.Window.FindByAutomationId("detail-download")!.Element.WindowBorderBox;
            HoldADownload(session, app, library, "m1");
            PumpUntil(session, () => Shows(session, "Downloading · 37 %"), "the percent");
            var queue = app.Downloads!;
            int builds = app.Builds, buttons = app.DownloadButtonBuilds;

            // Ticks that move nothing the button says build nothing at all.
            int told = Ticks(session, queue, "m1", 4);
            Assert.True(told >= 2, $"{told} ticks told");
            Assert.Equal(builds, app.Builds);
            Assert.Equal(buttons, app.DownloadButtonBuilds);

            // A percent that moves builds the button, not the page, and no more than once a second: four
            // ticks in a little under two seconds.
            Ticks(session, queue, "m1", 4, i => 200_000 + i * 4_000);
            PumpUntil(session, () => Shows(session, "Downloading · 53 %"), "the last percent");
            Assert.Equal(builds, app.Builds);
            Assert.InRange(app.DownloadButtonBuilds - buttons, 1, 3);
            // In the verb row where it was, the same size as the label it had (the same digits' width).
            var button = session.Window.FindByAutomationId("detail-download")!;
            Assert.Equal("Downloading · 53 %, Stonereach", button.Name);
            Assert.Equal(before.Y, button.Element.WindowBorderBox.Y);
            Assert.Equal(before.X, button.Element.WindowBorderBox.X);

            // A state that moves builds the page, as before.
            files.Release();
            PumpUntil(session, () => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the download");
            PumpUntil(session, () => session.Window.FindByAutomationId("detail-download")!.Name?.StartsWith("Downloaded", StringComparison.Ordinal) == true,
                "the button to say so");
            Assert.True(app.Builds > builds);
        });
    }
}
