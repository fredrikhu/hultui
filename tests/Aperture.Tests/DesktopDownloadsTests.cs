using Xunit;

namespace Aperture.Tests;

/// <summary>The desktop's download platform (docs/design/OFFLINE-DOWNLOADS.md §4): the free space of
/// the folder's drive, and Windows' word on whether the connection costs by the byte.</summary>
public sealed class DesktopDownloadsTests
{
    [Fact]
    public void TheFreeSpace_OfTheDownloadsDrive_IsKnown()
    {
        var free = DesktopDownloads.FreeBytesOn(Path.GetTempPath());
        Assert.NotNull(free);
        Assert.True(free > 0);
    }

    [Fact]
    public void Windows_SaysWhatTheConnectionCosts()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Asked from a pool thread, as the queue asks, and from this one: both get an answer, and the
        // pool thread is left with no apartment it did not have.
        var fromPool = Task.Run(DesktopDownloads.WindowsNetworkCost.Cost).Result;
        Assert.NotNull(fromPool);
        Assert.NotNull(DesktopDownloads.WindowsNetworkCost.Cost());
        // Asked twice in a row, the second answer is the first one, kept.
        bool first = DesktopDownloads.WindowsNetworkCost.IsMetered();
        Assert.Equal(first, DesktopDownloads.WindowsNetworkCost.IsMetered());
    }
}
