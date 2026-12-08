using Aperture.Core;
using Aperture.Core.Downloads;
using Xunit;

namespace Aperture.Tests;

/// <summary>Android's download notification (docs/design/OFFLINE-DOWNLOADS.md §4): what it says, and
/// whether the download service runs on for it.</summary>
public sealed class DownloadNoticeTests
{
    private static readonly DownloadedItem Film = new() { Id = "m1", Name = "Stonereach", Kind = MediaKind.Movie };

    private static readonly DownloadedItem Episode = new()
    {
        Id = "e1", Name = "The Crossing", Kind = MediaKind.Episode, SeriesName = "Harbour Lights",
        ParentIndexNumber = 1, IndexNumber = 3,
    };

    [Fact]
    public void NothingWaiting_ShowsNothing()
    {
        Assert.Null(DownloadNotice.For(DownloadQueueStatus.Idle));
    }

    [Fact]
    public void ARunningDownload_SaysHowFarItIs_AndWhatWaitsBehindIt()
    {
        var notice = DownloadNotice.For(new DownloadQueueStatus(Film, 0.426, 2, DownloadWait.None))!;
        Assert.Equal("Stonereach", notice.Title);
        Assert.Equal("Downloading · 42 % · 2 more waiting", notice.Text);
        Assert.Equal(42, notice.Percent);
        Assert.True(notice.Downloading);
        Assert.True(notice.Ongoing);

        var unsized = DownloadNotice.For(new DownloadQueueStatus(Episode, null, 0, DownloadWait.None))!;
        Assert.Equal("Harbour Lights · S1:E3", unsized.Title);
        Assert.Equal("Downloading", unsized.Text);
        Assert.Null(unsized.Percent);
    }

    [Fact]
    public void AWaitForTheNetwork_KeepsTheServiceRunning()
    {
        var wifi = DownloadNotice.For(new DownloadQueueStatus(null, null, 1, DownloadWait.Metered))!;
        Assert.Equal("1 download waiting for Wi-Fi", wifi.Title);
        Assert.True(wifi.Ongoing);
        Assert.False(wifi.Downloading);

        var network = DownloadNotice.For(new DownloadQueueStatus(null, null, 3, DownloadWait.Network))!;
        Assert.Equal("3 downloads waiting for the network", network.Title);
        Assert.True(network.Ongoing);
    }

    [Fact]
    public void AWaitOnlyTheViewerCanEnd_StopsTheService_WithALastWord()
    {
        foreach (var (wait, title) in new[]
                 {
                     (DownloadWait.SignIn, "Sign in to continue downloads"),
                     (DownloadWait.NoSpace, "Not enough space for downloads"),
                     (DownloadWait.Suspended, "Downloads paused"),
                 })
        {
            var notice = DownloadNotice.For(new DownloadQueueStatus(null, null, 2, wait))!;
            Assert.Equal(title, notice.Title);
            Assert.False(notice.Ongoing);
        }
        Assert.Equal("2 downloads waiting · open Aperture to continue",
            DownloadNotice.For(new DownloadQueueStatus(null, null, 2, DownloadWait.Suspended))!.Text);
    }
}
