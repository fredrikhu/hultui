using System.Net;
using System.Net.Http.Headers;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// The download queue against a fake server (docs/design/OFFLINE-DOWNLOADS.md §10): the bytes arrive
/// whole, a cut continues where it stopped, a file replaced on the server starts again, and what the
/// queue waits for (a session, room, a network that costs nothing) holds it without failing it.
/// </summary>
public sealed class DownloadQueueTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aperture-downloads-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static FakeMediaLibrary Server(int size, string id = "m1")
    {
        var library = new FakeMediaLibrary().AddLibrary("movies", "Films");
        library.AddMovie(id, "Stonereach", "movies", 1979, 162);
        library.Update(library.Item(id)! with { PrimaryImageTag = "p1", BackdropImageTag = "b1", Overview = "A fixture." });
        library.DownloadSizes[id] = size;
        return library;
    }

    private (DownloadQueue Queue, FakePlatform Platform) NewQueue(FakeFileServer files, FakeMediaLibrary library,
        FakePlatform? platform = null)
    {
        platform ??= new FakePlatform(_root);
        var catalog = new DownloadCatalog(_root, library.Server.Id, library.User.Id.ToString("N"));
        var queue = new DownloadQueue(catalog, platform, files)
        {
            RetryDelays = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)],
        };
        return (queue, platform);
    }

    private static async Task Until(Func<bool> condition, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) Assert.Fail("Timed out waiting for " + what);
            await Task.Delay(10);
        }
    }

    private static DownloadState? StateOf(DownloadQueue queue, string id = "m1") => queue.Catalog.Find(id)?.State;

    [Fact]
    public async Task ADownload_ArrivesWhole_WithItsPictures()
    {
        var files = new FakeFileServer(Bytes(300_000));
        var library = Server(300_000);
        var (queue, platform) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            Assert.True(queue.Enqueue(library.Item("m1")!));
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");

            var record = queue.Catalog.Find("m1")!;
            Assert.Equal("video.mkv", record.FileName);
            Assert.Equal(300_000, record.Bytes);
            Assert.Equal(files.Content, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.mkv")));
            Assert.False(File.Exists(queue.Catalog.PathOf("m1", "video.mkv.part")));
            Assert.True(record.HasPoster);
            Assert.True(record.HasBackdrop);
            // The session's header went with the request.
            Assert.All(files.Requests, r => Assert.Equal("MediaBrowser Token=\"test-token\"", r.Authorization));
            // Asked from a card, so the queue fetched the item in full for its page offline.
            Assert.Equal("A fixture.", record.Item.Overview);
            // The record turns Done a moment before the worker lets go of the machine, so wait for it.
            await Until(() => platform.AwakeHeld == 0, "the machine to be let go of");
            Assert.True(platform.AwakeTaken > 0, "the machine was not held awake while bytes moved");
        }
    }

    /// <summary>What the server marked to skip is kept, for a film watched without it.</summary>
    [Fact]
    public async Task ADownload_KeepsWhatTheServerMarkedToSkip()
    {
        var files = new FakeFileServer(Bytes(20_000));
        var library = Server(20_000);
        var intro = new MediaSegment(SegmentKind.Intro, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(90));
        library.Segments["m1"] = [intro];
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            Assert.True(queue.Enqueue(library.Item("m1")!));
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");

            var offline = new DownloadedLibrary(library.Server, library.User, queue.Catalog, new ProgressStore(queue.Catalog.Folder));
            Assert.Equal([intro], (await offline.GetSegmentsAsync("m1")).Value);
            Assert.Empty((await offline.GetSegmentsAsync("m9")).Value);
        }
    }

    [Fact]
    public async Task ACut_ContinuesFromTheBytesOnDisk()
    {
        var files = new FakeFileServer(Bytes(500_000)) { CutAfter = 200_000 };
        var library = Server(500_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download after the cut");

            var videos = files.Requests.Where(r => r.Path.EndsWith("/Download")).ToList();
            Assert.Equal(2, videos.Count);
            Assert.Null(videos[0].Range);
            Assert.Equal("bytes=200000-", videos[1].Range);
            Assert.Equal(files.ETag, videos[1].IfRange);
            Assert.Equal(files.Content, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.mkv")));
        }
    }

    [Fact]
    public async Task AFileReplacedOnTheServer_StartsAgain_RatherThanSplicing()
    {
        var files = new FakeFileServer(Bytes(400_000)) { CutAfter = 100_000 };
        var library = Server(400_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            // Between the cut and the retry the server's file changes: same length, new bytes.
            files.OnCut = () => files.Replace(Bytes(400_000, seed: 7), "\"v2\"");
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");

            var videos = files.Requests.Where(r => r.Path.EndsWith("/Download")).ToList();
            Assert.Equal("\"v1\"", videos[1].IfRange);
            Assert.Equal(HttpStatusCode.OK, videos[1].Answered);
            Assert.Equal(Bytes(400_000, seed: 7), await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.mkv")));
        }
    }

    [Fact]
    public async Task ARefusedSession_HoldsTheQueue_UntilANewOne()
    {
        var files = new FakeFileServer(Bytes(50_000)) { Status = HttpStatusCode.Unauthorized };
        var library = Server(50_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Wait == DownloadWait.SignIn, "the wait for sign-in");
            Assert.Equal(DownloadState.Queued, StateOf(queue));

            files.Status = null;
            var again = Server(50_000);
            queue.Attach(again);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download after signing in");
            Assert.Equal(DownloadWait.None, queue.Wait);
        }
    }

    [Fact]
    public async Task TooLittleRoom_HoldsTheQueue_BeforeAByteMoves()
    {
        var files = new FakeFileServer(Bytes(50_000));
        var library = Server(50_000);
        var platform = new FakePlatform(_root) { Free = 10_000 };
        var (queue, _) = NewQueue(files, library, platform);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Wait == DownloadWait.NoSpace, "the wait for room");
            Assert.DoesNotContain(files.Requests, r => r.Path.EndsWith("/Download"));
            Assert.Equal(DownloadState.Queued, StateOf(queue));

            platform.Free = null;
            queue.Retry("m1");
            await Until(() => StateOf(queue) == DownloadState.Done, "the download with room");
        }
    }

    [Fact]
    public async Task AMeteredNetwork_Waits_UnlessThisOneMayUseIt()
    {
        var files = new FakeFileServer(Bytes(50_000));
        var library = Server(50_000);
        var platform = new FakePlatform(_root) { IsMetered = true };
        var (queue, _) = NewQueue(files, library, platform);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Wait == DownloadWait.Metered, "the wait for Wi-Fi");
            Assert.Empty(files.Requests);

            queue.AllowMeteredFor("m1");
            await Until(() => StateOf(queue) == DownloadState.Done, "the download on mobile data");
        }
    }

    [Fact]
    public async Task ANetworkThatTurnsUnmetered_Unsaid_IsNoticed()
    {
        // Windows says nothing when a connection is set back to unmetered: the queue looks again.
        var files = new FakeFileServer(Bytes(50_000));
        var library = Server(50_000);
        var platform = new FakePlatform(_root) { IsMetered = true };
        var (queue, _) = NewQueue(files, library, platform);
        using (queue)
        {
            queue.MeteredRecheck = TimeSpan.FromMilliseconds(50);
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Wait == DownloadWait.Metered, "the wait for Wi-Fi");

            platform.IsMetered = false;
            await Until(() => StateOf(queue) == DownloadState.Done, "the download once the network costs nothing");
        }
    }

    [Fact]
    public async Task ANetworkTurningMetered_StopsTheRunningDownload_UntilItMayGoOn()
    {
        var files = new FakeFileServer(Bytes(400_000)) { HoldAfter = 150_000 };
        var library = Server(400_000);
        var (queue, platform) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Catalog.Find("m1")?.Bytes >= 150_000, "the first bytes");

            // Wi-Fi goes and mobile data takes over.
            platform.IsMetered = true;
            platform.RaiseNetworkChanged();
            await Until(() => queue.RunningId is null && queue.Wait == DownloadWait.Metered, "the wait for Wi-Fi");
            Assert.Equal(DownloadState.Queued, StateOf(queue));
            Assert.True(new FileInfo(queue.Catalog.PathOf("m1", "video.mkv.part")).Length >= 150_000);

            // The setting lets it go on, from where it stopped.
            files.HoldAfter = null;
            files.Release();
            queue.AllowMetered = true;
            await Until(() => StateOf(queue) == DownloadState.Done, "the download on mobile data");
            Assert.StartsWith("bytes=", files.Requests.Where(r => r.Path.EndsWith("/Download")).Last().Range);
            Assert.Equal(files.Content, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.mkv")));
        }
    }

    [Fact]
    public async Task TurningMobileDataOff_StopsADownloadUsingIt()
    {
        var files = new FakeFileServer(Bytes(400_000)) { HoldAfter = 150_000 };
        var library = Server(400_000);
        var platform = new FakePlatform(_root) { IsMetered = true };
        var (queue, _) = NewQueue(files, library, platform);
        using (queue)
        {
            queue.AllowMetered = true;
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Catalog.Find("m1")?.Bytes >= 150_000, "the first bytes");

            queue.AllowMetered = false;
            await Until(() => queue.RunningId is null && queue.Wait == DownloadWait.Metered, "the wait for Wi-Fi");
            Assert.Equal(DownloadState.Queued, StateOf(queue));
            files.Release();
        }
    }

    [Fact]
    public async Task Suspending_HoldsTheWholeQueue_AndLettingGoContinuesWhereItStopped()
    {
        var files = new FakeFileServer(Bytes(400_000)) { HoldAfter = 150_000 };
        var library = Server(400_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Catalog.Find("m1")?.Bytes >= 150_000, "the first bytes");

            queue.Suspended = true;
            // Told at once, before the worker has stopped: "between two downloads" now would have
            // Android try to start its download service again from the background.
            Assert.Equal(new DownloadQueueStatus(null, null, 1, DownloadWait.Suspended), queue.Status());
            Assert.False(DownloadNotice.For(queue.Status())!.Ongoing);
            await Until(() => queue.RunningId is null && queue.Wait == DownloadWait.Suspended, "the hold");
            // Held, not paused: it is still the queue's work, and goes on by itself.
            Assert.Equal(DownloadState.Queued, StateOf(queue));
            Assert.True(queue.HasWork);
            int asked = files.Requests.Count;
            await Task.Delay(100);
            Assert.Equal(asked, files.Requests.Count);

            files.HoldAfter = null;
            files.Release();
            queue.Suspended = false;
            await Until(() => StateOf(queue) == DownloadState.Done, "the download after the hold");
            Assert.StartsWith("bytes=", files.Requests.Where(r => r.Path.EndsWith("/Download")).Last().Range);
            Assert.False(queue.HasWork);
        }
    }

    [Fact]
    public async Task Removing_ARunningDownload_LetsGoOfItAndDeletesItsFiles()
    {
        var files = new FakeFileServer(Bytes(400_000)) { HoldAfter = 100_000 };
        var library = Server(400_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Catalog.Find("m1")?.Bytes >= 100_000, "the first bytes");

            var folder = queue.Catalog.ItemFolder("m1");
            Assert.True(Directory.Exists(folder));
            queue.Remove("m1");
            // The folder goes after the record does.
            await Until(() => queue.Catalog.Find("m1") is null && queue.RunningId is null && !Directory.Exists(folder), "the removal");
            files.Release();
        }
    }

    [Fact]
    public async Task Pausing_KeepsThePartialFile_AndResumingContinuesIt()
    {
        var files = new FakeFileServer(Bytes(400_000)) { HoldAfter = 150_000 };
        var library = Server(400_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Catalog.Find("m1")?.Bytes >= 150_000, "the first bytes");

            queue.Pause("m1");
            await Until(() => queue.RunningId is null, "the pause");
            Assert.Equal(DownloadState.Paused, StateOf(queue));
            Assert.True(new FileInfo(queue.Catalog.PathOf("m1", "video.mkv.part")).Length >= 150_000);

            files.HoldAfter = null;
            files.Release();
            queue.Resume("m1");
            await Until(() => StateOf(queue) == DownloadState.Done, "the resumed download");
            var videos = files.Requests.Where(r => r.Path.EndsWith("/Download")).ToList();
            Assert.StartsWith("bytes=", videos[^1].Range);
            Assert.Equal(files.Content, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.mkv")));
        }
    }

    [Fact]
    public async Task AFileGoneFromTheServer_Fails_AndSaysWhy()
    {
        var files = new FakeFileServer(Bytes(10_000)) { Status = HttpStatusCode.NotFound };
        var library = Server(10_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Failed, "the failure");
            Assert.Equal("It is no longer on the server", queue.Catalog.Find("m1")!.Error);
        }
    }

    [Fact]
    public async Task TheCatalogue_SurvivesARestart_AndARunThatDiedMidDownloadWaitsAgain()
    {
        var files = new FakeFileServer(Bytes(20_000));
        var library = Server(20_000);
        library.AddMovie("m2", "Soldrift", "movies");
        library.DownloadSizes["m2"] = 20_000;
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");
        }

        // A run that died with m2 running.
        var catalog = new DownloadCatalog(_root, library.Server.Id, library.User.Id.ToString("N"));
        catalog.Add(new DownloadRecord { Item = DownloadedItem.From(library.Item("m2")!), State = DownloadState.Running });

        var reopened = new DownloadCatalog(_root, library.Server.Id, library.User.Id.ToString("N"));
        Assert.Equal(DownloadState.Done, reopened.Find("m1")!.State);
        Assert.NotNull(reopened.VideoPath("m1"));
        Assert.Equal(DownloadState.Queued, reopened.Find("m2")!.State);
        Assert.Equal(["m1", "m2"], reopened.Snapshot().Select(r => r.ItemId));
    }

    [Fact]
    public async Task NoServer_WaitsForTheNetwork_AndBeginsWhenOneIsAttached()
    {
        var files = new FakeFileServer(Bytes(20_000));
        var library = Server(20_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Enqueue(library.Item("m1")!);
            await Until(() => queue.Wait == DownloadWait.Network, "the wait for a server");
            queue.Attach(library);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");
        }
    }

    // ── The downloads as a library ───────────────────────────────────────

    [Fact]
    public async Task TheDownloadedLibrary_PlaysTheFile_AndKeepsWhereTheViewerStopped()
    {
        var files = new FakeFileServer(Bytes(20_000));
        var library = Server(20_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");

            var progress = new ProgressStore(queue.Catalog.Folder);
            var offline = new DownloadedLibrary(library.Server, library.User, queue.Catalog, progress);

            var target = (await offline.StartPlaybackAsync("m1", TimeSpan.Zero)).Value;
            Assert.True(target.StreamUrl.IsFile);
            Assert.Equal(queue.Catalog.PathOf("m1", "video.mkv"), target.StreamUrl.LocalPath);
            Assert.Equal(TimeSpan.FromMinutes(162), target.Duration);

            await offline.ReportStoppedAsync(target, TimeSpan.FromMinutes(40));
            var item = (await offline.GetItemAsync("m1")).Value;
            Assert.Equal(TimeSpan.FromMinutes(40), item.ResumePosition);
            Assert.False(item.Played);

            // Kept on disk for the server (slice 3), across a restart.
            var again = new ProgressStore(queue.Catalog.Folder);
            Assert.Equal(TimeSpan.FromMinutes(40).Ticks, again.Get("m1")!.PositionTicks);

            // Past 90 % it counts as watched, and the resume point goes, as on the server.
            await offline.ReportStoppedAsync(target, TimeSpan.FromMinutes(150));
            item = (await offline.GetItemAsync("m1")).Value;
            Assert.True(item.Played);
            Assert.Null(item.ResumePosition);

            // The saved pictures stand in for the server's.
            Assert.True(offline.ImageUrl("m1", ImageKind.Primary, "p1")!.IsFile);
            Assert.True(offline.ImageUrl("m1", ImageKind.Backdrop, "b1")!.IsFile);
        }
    }

    [Fact]
    public void TheDownloadedLibrary_MakesUpASeriesAndASeason_FromTheEpisodesDownloaded()
    {
        var catalog = new DownloadCatalog(_root, "server", "user");
        foreach (var n in new[] { 2, 1 })
        {
            var id = "e" + n;
            Directory.CreateDirectory(catalog.ItemFolder(id));
            File.WriteAllBytes(catalog.PathOf(id, "video.mkv"), [1, 2, 3]);
            catalog.Add(new DownloadRecord
            {
                Item = new DownloadedItem
                {
                    Id = id, Name = "Episode " + n, Kind = MediaKind.Episode, SeriesId = "s1", SeriesName = "Brackwell",
                    SeasonId = "se1", ParentIndexNumber = 1, IndexNumber = n, RunTimeTicks = TimeSpan.FromMinutes(24).Ticks,
                },
                State = DownloadState.Done,
                FileName = "video.mkv",
            });
        }
        var offline = new DownloadedLibrary(new ServerInfo("http://x", "X", "1", "server"),
            new SignedInUser(Guid.NewGuid(), "u", "", null), catalog, new ProgressStore(catalog.Folder));

        var series = offline.GetItemAsync("s1").Result.Value;
        Assert.Equal(MediaKind.Series, series.Kind);
        Assert.Equal("Brackwell", series.Name);
        var seasons = offline.GetItemsAsync(new ItemQuery { ParentId = "s1" }).Result.Value.Items;
        Assert.Equal("se1", Assert.Single(seasons).Id);
        var episodes = offline.GetItemsAsync(new ItemQuery { ParentId = "se1" }).Result.Value.Items;
        Assert.Equal(["e1", "e2"], episodes.Select(e => e.Id));
        var next = offline.GetNextEpisodeAsync(episodes[0]).Result.Value;
        Assert.Equal("e2", next?.Id);
    }

    // ── Fixtures ─────────────────────────────────────────────────────────

    [Fact]
    public async Task ADownload_SavesTheServersSubtitleFiles_AndTheFilePlaysWithThem()
    {
        var files = new FakeFileServer(Bytes(20_000));
        var library = Server(20_000);
        library.AddSubtitle("m1", 3, "eng").AddSubtitle("m1", 4, null, "Forced", "ass");
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");

            var record = queue.Catalog.Find("m1")!;
            Assert.Equal(["subs/3.eng.srt", "subs/4.und.ass"], record.Subtitles.Select(s => s.File));
            Assert.Contains("/Subtitles/3/Stream.srt", await File.ReadAllTextAsync(queue.Catalog.PathOf("m1", "subs/3.eng.srt")));
            // The session's header went with them, as with the video: the address carries no key.
            Assert.All(files.Requests.Where(r => r.Path.Contains("/Subtitles/")),
                r => Assert.Equal("MediaBrowser Token=\"test-token\"", r.Authorization));

            var offline = new DownloadedLibrary(library.Server, library.User, queue.Catalog, new ProgressStore(queue.Catalog.Folder));
            var target = (await offline.StartPlaybackAsync("m1", TimeSpan.Zero)).Value;
            Assert.True(target.Downloaded);
            Assert.Equal(
                new (string, string, string?)[]
                {
                    (Path.GetFullPath(queue.Catalog.PathOf("m1", "subs/3.eng.srt")), "External", "eng"),
                    (Path.GetFullPath(queue.Catalog.PathOf("m1", "subs/4.und.ass")), "Forced", null),
                },
                target.Subtitles!.Select(s => (s.Location, s.Title, s.Language)));
        }
    }

    [Fact]
    public async Task ASubtitleTheServerRefuses_IsLeftOut_AndADroppedOneIsFetchedAgain()
    {
        var files = new FakeFileServer(Bytes(20_000)) { SubtitleStatus = HttpStatusCode.NotFound };
        var library = Server(20_000);
        library.AddSubtitle("m1", 3, "eng");
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.Attach(library);
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download");
            // The film is whole without it.
            Assert.Empty(queue.Catalog.Find("m1")!.Subtitles);
        }

        var files2 = new FakeFileServer(Bytes(20_000)) { SubtitleDrops = 1 };
        var library2 = Server(20_000, "m2");
        library2.AddSubtitle("m2", 5, "swe");
        var (queue2, _) = NewQueue(files2, library2);
        using (queue2)
        {
            queue2.Attach(library2);
            queue2.Enqueue(library2.Item("m2")!);
            await Until(() => StateOf(queue2, "m2") == DownloadState.Done, "the second download");
            Assert.Equal(["subs/5.swe.srt"], queue2.Catalog.Find("m2")!.Subtitles.Select(s => s.File));
            Assert.True(File.Exists(queue2.Catalog.PathOf("m2", "subs/5.swe.srt")));
        }
    }

    private static byte[] Bytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // ── Where downloads go (slice 5) ─────────────────────────────────────

    [Fact]
    public async Task NewDownloads_GoUnderTheNewRoot_AndTheCatalogueFindsThemThere()
    {
        var files = new FakeFileServer(Bytes(50_000));
        var library = Server(50_000);
        library.AddMovie("m2", "Soldrift", "movies", 1972, 167);
        library.DownloadSizes["m2"] = 50_000;
        var card = Path.Combine(_root, "Card");
        Directory.CreateDirectory(card);
        var (queue, _) = NewQueue(files, library);
        string folder;
        using (queue)
        {
            queue.Attach(library);
            Assert.True(queue.Enqueue(library.Item("m1")!));
            queue.NewRoot = card;
            Assert.True(queue.Enqueue(library.Item("m2")!));
            await Until(() => StateOf(queue) == DownloadState.Done && StateOf(queue, "m2") == DownloadState.Done, "both");

            Assert.Null(queue.Catalog.Find("m1")!.Root);
            Assert.Equal(card, queue.Catalog.Find("m2")!.Root);
            Assert.StartsWith(queue.Catalog.Folder, queue.Catalog.VideoPath("m1")!, StringComparison.Ordinal);
            Assert.StartsWith(queue.Catalog.FolderUnder(card), queue.Catalog.VideoPath("m2")!, StringComparison.Ordinal);
            Assert.Equal(files.Content, await File.ReadAllBytesAsync(queue.Catalog.VideoPath("m2")!));
            folder = queue.Catalog.ItemFolder("m2");
            Assert.StartsWith(card, folder, StringComparison.Ordinal);
        }

        // The catalogue stays in the account's own folder (saved as the queue closes); the next start
        // finds the other there, and deleting it clears its folder on the card.
        var again = new DownloadCatalog(_root, library.Server.Id, library.User.Id.ToString("N"));
        Assert.StartsWith(folder, again.VideoPath("m2")!, StringComparison.Ordinal);
        again.Remove("m2");
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void ANewRootThatIsTheDefault_IsNotWritten()
    {
        var library = Server(1000);
        var (queue, _) = NewQueue(new FakeFileServer(Bytes(1000)), library);
        using (queue)
        {
            // The device's own storage named as a root: the record says nothing, as before slice 5.
            queue.NewRoot = _root;
            Assert.True(queue.Enqueue(library.Item("m1")!));
            Assert.Null(queue.Catalog.Find("m1")!.Root);
        }
    }

    [Fact]
    public async Task AStorageThatIsGone_FailsTheDownload_SayingSo()
    {
        var files = new FakeFileServer(Bytes(1000));
        var library = Server(1000);
        var card = Path.Combine(_root, "Card");
        Directory.CreateDirectory(card);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.NewRoot = card;
            Assert.True(queue.Enqueue(library.Item("m1")!));
            // The card comes out before the download starts.
            Directory.Delete(card, recursive: true);
            queue.Attach(library);
            await Until(() => StateOf(queue) == DownloadState.Failed, "the failure");
            Assert.Equal("The storage it goes to is not there", queue.Catalog.Find("m1")!.Error);
            Assert.Empty(files.Requests);
        }
    }

    [Fact]
    public void SeveralItemsChoices_AddUp_WithTheFirstOnesTracks()
    {
        var first = new DownloadChoices(100, TimeSpan.FromMinutes(20), 720,
            [new DownloadTrack(1, "English", "eng", true)], [new DownloadTrack(4, "PGS", "eng", false)]);
        var second = new DownloadChoices(200, TimeSpan.FromMinutes(25), 1080,
            [new DownloadTrack(2, "Swedish", "swe", true)], []);
        var both = DownloadChoices.Combine([first, second]);
        Assert.Equal(300, both.OriginalSize);
        Assert.Equal(TimeSpan.FromMinutes(45), both.Runtime);
        Assert.Equal(1080, both.VideoHeight);
        Assert.Equal(first.AudioTracks, both.AudioTracks);
        // Nothing to burn in: one episode's picture subtitle is not the next one's.
        Assert.Empty(both.PictureSubtitles);

        // One size unknown: the total is unknown, not too small.
        var unknown = DownloadChoices.Combine([first, second with { OriginalSize = null }]);
        Assert.Null(unknown.OriginalSize);
        Assert.Equal(TimeSpan.FromMinutes(45), unknown.Runtime);
    }

    [Fact]
    public async Task ALibrarysSeveralItemsChoices_AskEachInTurn_AndOneMissingFailsTheLot()
    {
        IMediaLibrary library = Server(1000);
        ((FakeMediaLibrary)library).AddMovie("m2", "Soldrift", "movies", 1972, 167);
        var both = await library.GetDownloadChoicesAsync(["m1", "m2"]);
        Assert.True(both.Ok);
        Assert.Equal(TimeSpan.FromMinutes(162 + 167), both.Value.Runtime);
        Assert.False((await library.GetDownloadChoicesAsync(["m1", "gone"])).Ok);
    }

    [Fact]
    public async Task AServerThatNeverAnswers_FailsAsADroppedConnection_WithinTheDeadline_AndIsTriedAgain()
    {
        // The queue's client has no timeout of its own: a request whose answer never came held the queue at
        // 0 % until the app closed (plan 17 round 22: still Running at 0 bytes after 20 s).
        var files = new FakeFileServer(Bytes(100_000)) { UnansweredRequests = 1 };
        var library = Server(100_000);
        var (queue, _) = NewQueue(files, library);
        using (queue)
        {
            queue.StallTimeout = TimeSpan.FromMilliseconds(300);
            var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
            queue.Catalog.Changed += () =>
            {
                if (queue.Catalog.Find("m1") is { State: DownloadState.Queued, Error: { } error }) errors.Enqueue(error);
            };
            queue.Attach(library);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            queue.Enqueue(library.Item("m1")!);
            await Until(() => StateOf(queue) == DownloadState.Done, "the download, tried again", seconds: 10);

            // A network failure, waited out and tried again, not one that fails the download.
            Assert.Contains("The server did not answer", errors);
            Assert.Equal(2, files.Requests.Count(r => r.Path.EndsWith("/Download")));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
            Assert.Equal(files.Content, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.mkv")));
        }
    }

    [Fact]
    public async Task APlatformThatShowsNoProgress_IsAskedForNoStatus_WhileBytesMove_AndHearsTheQueueGoIdle()
    {
        // The desktop shows no progress outside the app (DesktopDownloads.ShowsProgress), and a status copies
        // every record, twice a second while bytes move. Android's notification still gets each one.
        foreach (bool shows in new[] { true, false })
        {
            var id = shows ? "m1" : "m2";
            var files = new FakeFileServer(Bytes(400_000)) { HoldAfter = 150_000 };
            var library = Server(400_000, id);
            var platform = new FakePlatform(_root) { ShowsProgress = shows };
            var (queue, _) = NewQueue(files, library, platform);
            using (queue)
            {
                queue.Attach(library);
                queue.Enqueue(library.Item(id)!);
                await Until(() => queue.Catalog.Find(id) is { Bytes: >= 150_000 }, "the bytes to move");
                // The last word on them comes up to half a second later.
                await Task.Delay(700);
                if (shows) Assert.True(platform.Shown > 0, "the notification heard nothing");
                else Assert.Equal(0, platform.Shown);
                Assert.Equal(DownloadState.Running, StateOf(queue, id));
                files.Release();
                await Until(() => StateOf(queue, id) == DownloadState.Done, "the download");
            }
            // Closed, the queue says it is idle either way: on Android the notification goes with it.
            Assert.Equal(DownloadQueueStatus.Idle, platform.LastShown);
        }
    }

    internal sealed class FakePlatform(string root) : IDownloadPlatform
    {
        private int _held;
        private int _taken;

        public string StorageRoot { get; } = root;
        public IReadOnlyList<DownloadStorage> Storages { get; set; } = [new DownloadStorage(root, "This device")];
        public long? Free { get; set; }
        public bool IsMetered { get; set; }
        public int AwakeHeld => Volatile.Read(ref _held);
        public int AwakeTaken => Volatile.Read(ref _taken);

        public event Action? NetworkChanged;
        public void RaiseNetworkChanged() => NetworkChanged?.Invoke();

        public long? FreeBytes(string path) => Free;

        public IDisposable KeepAwake()
        {
            Interlocked.Increment(ref _held);
            Interlocked.Increment(ref _taken);
            return new Release(() => Interlocked.Decrement(ref _held));
        }

        private int _shown;
        private DownloadQueueStatus? _lastShown;

        public void ShowProgress(DownloadQueueStatus status)
        {
            Interlocked.Increment(ref _shown);
            Volatile.Write(ref _lastShown, status);
        }

        /// <summary>True as Android's (a notification); false as the desktop's.</summary>
        public bool ShowsProgress { get; set; } = true;

        public int Shown => Volatile.Read(ref _shown);
        public DownloadQueueStatus? LastShown => Volatile.Read(ref _lastShown);

        private sealed class Release(Action action) : IDisposable
        {
            private Action? _action = action;
            public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
        }
    }

    /// <summary>A server's <c>/Items/{id}/Download</c> and its pictures: byte ranges, an ETag that
    /// <c>If-Range</c> is checked against, and a connection that can be cut or held part-way.</summary>
    internal sealed class FakeFileServer(byte[] content) : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly List<Seen> _requests = [];
        private TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _cut;

        public byte[] Content { get; private set; } = content;
        public string ETag { get; private set; } = "\"v1\"";

        /// <summary>The first answer's body breaks after this many bytes.</summary>
        public int? CutAfter { get; set; }

        /// <summary>Runs once, as the cut happens.</summary>
        public Action? OnCut { get; set; }

        /// <summary>The body stops after this many bytes until <see cref="Release"/>.</summary>
        public int? HoldAfter { get; set; }

        /// <summary>Every request to the file is answered with this, when set.</summary>
        public HttpStatusCode? Status { get; set; }

        /// <summary>Every request for a subtitle file is answered with this, when set.</summary>
        public HttpStatusCode? SubtitleStatus { get; set; }

        private int _subtitleDrops;

        /// <summary>This many subtitle requests fail as a dropped connection does, before any is answered.</summary>
        public int SubtitleDrops
        {
            set => Volatile.Write(ref _subtitleDrops, value);
        }

        private int _unanswered;

        /// <summary>This many requests for the file are never answered: no status, no headers, until the
        /// client gives up.</summary>
        public int UnansweredRequests
        {
            set => Volatile.Write(ref _unanswered, value);
        }

        private static async Task<HttpResponseMessage> Unanswered(CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            throw new OperationCanceledException(ct);
        }

        public IReadOnlyList<Seen> Requests
        {
            get { lock (_gate) return _requests.ToList(); }
        }

        public sealed record Seen(string Path, string? Range, string? IfRange, string? Authorization)
        {
            public HttpStatusCode Answered { get; set; }
        }

        public void Replace(byte[] content, string etag)
        {
            Content = content;
            ETag = etag;
        }

        public void Release() => _released.TrySetResult();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var seen = new Seen(path, request.Headers.Range?.ToString(),
                request.Headers.TryGetValues("If-Range", out var ifRange) ? ifRange.FirstOrDefault() : null,
                request.Headers.TryGetValues("Authorization", out var auth) ? auth.FirstOrDefault() : null);
            lock (_gate) _requests.Add(seen);

            if (path.Contains("/Images/"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF]) });

            if (path.Contains("/Subtitles/"))
            {
                if (Interlocked.Decrement(ref _subtitleDrops) >= 0) throw new HttpRequestException("The connection dropped");
                if (SubtitleStatus is { } refused) return Task.FromResult(new HttpResponseMessage(refused));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"1\n00:00:01,000 --> 00:00:02,000\n{path}\n"),
                });
            }

            if (Interlocked.Decrement(ref _unanswered) >= 0) return Unanswered(ct);

            if (Status is { } status)
            {
                seen.Answered = status;
                return Task.FromResult(new HttpResponseMessage(status));
            }

            var content = Content;
            long from = 0;
            var range = request.Headers.Range?.Ranges.FirstOrDefault();
            bool partial = range?.From is > 0 && (seen.IfRange is null || seen.IfRange == ETag);
            if (partial) from = range!.From!.Value;

            var body = content.AsMemory((int)from).ToArray();
            int? cutAt = null;
            if (CutAfter is { } cut && !_cut)
            {
                _cut = true;
                cutAt = cut;
            }
            var stream = new PartStream(body, cutAt, HoldAfter is { } hold ? (int)Math.Max(0, hold - from) : null,
                () => _released.Task, () => OnCut?.Invoke());
            var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new StreamContent(stream),
            };
            response.Content.Headers.ContentLength = body.Length;
            if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, content.Length - 1, content.Length);
            response.Headers.ETag = EntityTagHeaderValue.Parse(ETag);
            seen.Answered = response.StatusCode;
            return Task.FromResult(response);
        }

        /// <summary>A body that can break (an IOException, as a dropped socket) or wait part-way.</summary>
        private sealed class PartStream(byte[] body, int? cutAt, int? holdAt, Func<Task> released, Action onCut) : Stream
        {
            private int _at;

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (holdAt is { } hold && _at >= hold) await released().WaitAsync(ct).ConfigureAwait(false);
                if (cutAt is { } cut && _at >= cut)
                {
                    onCut();
                    throw new IOException("The connection was reset");
                }
                int limit = body.Length - _at;
                if (cutAt is { } c) limit = Math.Min(limit, c - _at);
                if (holdAt is { } h && _at < h) limit = Math.Min(limit, h - _at);
                int n = Math.Min(Math.Min(buffer.Length, 16 * 1024), limit);
                body.AsMemory(_at, n).CopyTo(buffer);
                _at += n;
                return n;
            }

            public override int Read(byte[] buffer, int offset, int count) =>
                ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => body.Length;
            public override long Position { get => _at; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
