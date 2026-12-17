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
}
