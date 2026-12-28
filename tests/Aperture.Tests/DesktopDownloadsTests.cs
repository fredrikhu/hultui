using Xunit;

namespace Aperture.Tests;

/// <summary>The desktop's download platform (docs/design/OFFLINE-DOWNLOADS.md §4): the free space of
/// the folder's drive, Windows' and NetworkManager's word on whether the connection costs by the byte,
/// and a hold on sleep that can be let go before the desktop has answered for it.</summary>
public sealed class DesktopDownloadsTests
{
    [Fact]
    public void TheDesktop_ShowsNoProgressOutsideTheApp()
    {
        // So the queue works out no status for it while bytes move (DownloadQueueTests). Not constructed: on
        // Linux that asks the system bus, which a CI container may not have.
        var desktop = (Aperture.Core.Downloads.IDownloadPlatform)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(DesktopDownloads));
        Assert.False(desktop.ShowsProgress);
    }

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
        // Asked from a pool thread, as the queue asks, and from this one: both get the same kind of
        // answer, so the pool thread's apartment is no obstacle. A machine whose Windows will not say
        // (a hosted CI runner) answers neither, and the queue then takes the network as free.
        var fromPool = Task.Run(DesktopDownloads.WindowsNetworkCost.Cost).Result;
        var here = DesktopDownloads.WindowsNetworkCost.Cost();
        Assert.Equal(here.HasValue, fromPool.HasValue);
        if (here is null) Assert.False(DesktopDownloads.WindowsNetworkCost.IsMetered());
        // Asked twice in a row, the second answer is the first one, kept.
        bool first = DesktopDownloads.WindowsNetworkCost.IsMetered();
        Assert.Equal(first, DesktopDownloads.WindowsNetworkCost.IsMetered());
    }

    [Theory]
    [InlineData(null, false)]   // no NetworkManager
    [InlineData(0u, false)]     // unknown
    [InlineData(1u, true)]      // yes: the person said so
    [InlineData(2u, false)]     // no
    [InlineData(3u, true)]      // guessed yes: a phone's hotspot
    [InlineData(4u, false)]     // guessed no
    public void NetworkManagersAnswer_IsMeteredOnlyWhenItSaysYes(uint? value, bool metered) =>
        Assert.Equal(metered, LinuxDownloadHost.MeteredFrom(value));

    [Fact]
    public async Task Linux_SaysWhetherTheConnectionIsMetered_OrThatItIsNot()
    {
        if (!OperatingSystem.IsLinux()) return;
        // A machine with no NetworkManager, or no system bus (a CI container), answers null, and the
        // queue takes the network as free. Bounded, so a bus that never answers fails here rather
        // than hanging the run.
        var raw = await Task.Run(LinuxDownloadHost.ReadMetered).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(LinuxDownloadHost.MeteredFrom(raw), LinuxDownloadHost.IsMetered());
    }

    [Fact]
    public async Task AHoldLetGoBeforeTheDesktopAnswers_IsReleasedWhenItDoes()
    {
        var answer = new TaskCompletionSource();
        int released = 0;
        var hold = new LinuxDownloadHost.Hold(() =>
        {
            answer.Task.Wait();
            return () => Interlocked.Increment(ref released);
        });

        hold.Dispose();
        hold.Dispose();
        Assert.Equal(0, released);

        answer.SetResult();
        await hold.Taken;
        await WaitFor(() => released > 0);
        await Task.Delay(50);
        Assert.Equal(1, released);
    }

    [Fact]
    public async Task AHoldNothingAnswered_OrThatFailed_HasNothingToRelease()
    {
        var none = new LinuxDownloadHost.Hold(() => null);
        var failed = new LinuxDownloadHost.Hold(() => throw new InvalidOperationException("no bus"));
        var failsToRelease = new LinuxDownloadHost.Hold(() => () => throw new InvalidOperationException("gone"));

        Assert.Null(await none.Taken);
        Assert.Null(await failed.Taken);
        none.Dispose();
        failed.Dispose();
        failsToRelease.Dispose();       // a service gone by then is not an error
        await Task.Delay(50);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(10);
    }
}
