using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Watch progress made offline, sent to the server once it answers (docs/design/OFFLINE-DOWNLOADS.md
/// §6): the later watch wins, a server out of reach keeps the records for the next round, and a play of
/// the downloaded file online is kept until the server has heard of it. Against the fake library only:
/// on the user's server every write moves a real resume point.
/// </summary>
public sealed class ProgressSyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aperture-sync-tests", Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 8, 20, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private (FakeMediaLibrary Library, DownloadCatalog Catalog, ProgressStore Progress, ProgressSync Sync) Setup()
    {
        var library = new FakeMediaLibrary().AddLibrary("movies", "Films");
        library.AddMovie("m1", "Stonereach", "movies", 1979, 162);
        library.AddMovie("m2", "Soldrift", "movies", 1972, 167);
        var catalog = new DownloadCatalog(_root, library.Server.Id, library.User.Id.ToString("N"));
        foreach (var id in new[] { "m1", "m2" })
        {
            Directory.CreateDirectory(catalog.ItemFolder(id));
            File.WriteAllBytes(catalog.PathOf(id, "video.mkv"), [1, 2, 3]);
            catalog.Add(new DownloadRecord
            {
                Item = DownloadedItem.From(library.Item(id)!), Detailed = true, State = DownloadState.Done, FileName = "video.mkv",
            });
        }
        var progress = new ProgressStore(catalog.Folder, _clock);
        return (library, catalog, progress, new ProgressSync(catalog, progress));
    }

    [Fact]
    public async Task AWatchMadeOffline_IsWritten_WhenTheServerHasNothingLater()
    {
        var (library, catalog, progress, sync) = Setup();
        library.Update(library.Item("m1")! with { LastPlayed = _clock.Now.AddDays(-3) });
        progress.Record("m1", TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(162));
        progress.Record("m2", TimeSpan.FromMinutes(160), TimeSpan.FromMinutes(167));

        var result = await sync.SyncAsync(library);

        Assert.Equal(new ProgressSyncResult(2, 0, Finished: true), result);
        Assert.Equal(
            [
                new FakeMediaLibrary.UserDataWrite("m1", TimeSpan.FromMinutes(40), false, _clock.Now),
                // Past 90 %: watched, and no resume point.
                new FakeMediaLibrary.UserDataWrite("m2", TimeSpan.Zero, true, _clock.Now),
            ],
            library.UserDataWrites);
        Assert.Equal(0, progress.Count);
        // The download remembers what the server now has, for the next time offline.
        Assert.Equal(TimeSpan.FromMinutes(40).Ticks, catalog.Find("m1")!.Item.ResumeTicks);
        Assert.True(catalog.Find("m2")!.Item.Played);
        Assert.Equal(TimeSpan.FromMinutes(40), library.Item("m1")!.ResumePosition);
    }

    [Fact]
    public async Task AWatchElsewhereSince_Stands_AndTheOfflineOneGoes()
    {
        var (library, catalog, progress, sync) = Setup();
        progress.Record("m1", TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(162));
        library.Update(library.Item("m1")! with
        {
            Played = false, ResumePosition = TimeSpan.FromMinutes(90), LastPlayed = _clock.Now.AddHours(1),
        });

        var result = await sync.SyncAsync(library);

        Assert.Equal(new ProgressSyncResult(0, 1, Finished: true), result);
        Assert.Empty(library.UserDataWrites);
        Assert.Null(progress.Get("m1"));
        Assert.Equal(TimeSpan.FromMinutes(90).Ticks, catalog.Find("m1")!.Item.ResumeTicks);
    }

    [Fact]
    public async Task AServerOutOfReach_KeepsTheRecords_ForTheNextRound()
    {
        var (library, _, progress, sync) = Setup();
        progress.Record("m1", TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(162));

        library.FailWith = new ApertureFailure(ApertureFailureKind.Network, "unreachable");
        Assert.Equal(new ProgressSyncResult(0, 0, Finished: false), await sync.SyncAsync(library));
        library.FailWritesWith = new ApertureFailure(ApertureFailureKind.Timeout, "no answer");
        Assert.Equal(new ProgressSyncResult(0, 0, Finished: false), await sync.SyncAsync(library));
        Assert.NotNull(progress.Get("m1"));

        library.FailWritesWith = null;
        Assert.Equal(new ProgressSyncResult(1, 0, Finished: true), await sync.SyncAsync(library));
        Assert.Null(progress.Get("m1"));
    }

    [Fact]
    public async Task AnItemGoneFromTheServer_IsLetGo()
    {
        var (library, _, progress, sync) = Setup();
        progress.Record("gone", TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(100));
        progress.Record("m1", TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(162));

        Assert.Equal(new ProgressSyncResult(1, 0, Finished: true), await sync.SyncAsync(library));
        Assert.Equal(0, progress.Count);
    }

    [Fact]
    public void AWatchRecordedMeanwhile_IsNotForgotten()
    {
        var (_, _, progress, _) = Setup();
        var first = progress.Record("m1", TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(162));
        _clock.Now = _clock.Now.AddMinutes(1);
        progress.Record("m1", TimeSpan.FromMinutes(41), TimeSpan.FromMinutes(162));

        progress.Forget("m1", first.WatchedAt);
        Assert.Equal(TimeSpan.FromMinutes(41).Ticks, progress.Get("m1")!.PositionTicks);
    }

    [Fact]
    public async Task PlayingTheFileOnline_TellsTheServer_AndTheDownloadRemembersTheSame()
    {
        var (library, catalog, progress, sync) = Setup();
        var record = catalog.Find("m1")!;
        var target = DownloadedLibrary.TargetOf(catalog, record, catalog.VideoPath("m1")!, TimeSpan.Zero);
        Assert.True(target.Downloaded);

        var result = await sync.ReportStoppedAsync(library, target, TimeSpan.FromMinutes(150), wasPlayed: false);

        Assert.True(result.Ok);
        Assert.Contains("ReportStopped(m1, at=2:30:00)", library.Calls);
        Assert.Null(progress.Get("m1"));
        Assert.True(catalog.Find("m1")!.Item.Played);
    }

    [Fact]
    public async Task PlayingTheFileOnBadWiFi_KeepsTheWatch_ForTheNextSync()
    {
        var (library, catalog, progress, sync) = Setup();
        var target = DownloadedLibrary.TargetOf(catalog, catalog.Find("m1")!, catalog.VideoPath("m1")!, TimeSpan.Zero);

        library.FailWith = new ApertureFailure(ApertureFailureKind.Network, "dropped");
        var result = await sync.ReportStoppedAsync(library, target, TimeSpan.FromMinutes(40), wasPlayed: false);

        Assert.False(result.Ok);
        Assert.Equal(TimeSpan.FromMinutes(40).Ticks, progress.Get("m1")!.PositionTicks);
        Assert.Equal(new ProgressSyncResult(1, 0, Finished: true), await sync.SyncAsync(library));
    }
}
