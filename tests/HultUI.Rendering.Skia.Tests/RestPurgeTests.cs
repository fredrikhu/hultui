using System.Diagnostics;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// When the Vulkan surface frees what its last frame did not draw with: once a rest, never while
/// frames keep coming, up to the end of the last frame's submit. The real-window halves are
/// <c>VulkanProbeTests.AfterARest_TheWindowPurgesOnce_AndDrawsTheSameFrame</c> and
/// <c>VulkanProbeTests.AfterABackAndARest_TheFirstPurgeFreesThePageLeft</c>.
/// </summary>
public class RestPurgeTests
{
    private static readonly long Second = Stopwatch.Frequency;
    private static readonly long Ms = Stopwatch.Frequency / 1000;

    [Fact]
    public void BeforeTheFirstFrame_NothingIsOwed()
    {
        var purge = new RestPurge(TimeSpan.FromSeconds(30));
        Assert.Equal(long.MaxValue, purge.DueAt);
        Assert.False(purge.TakeDue(100 * Second, out _));
    }

    [Fact]
    public void AFrame_IsPurgedAfterARest_Once()
    {
        var purge = new RestPurge(TimeSpan.FromSeconds(30));
        purge.Submitted(10 * Second);
        Assert.Equal(40 * Second, purge.DueAt);
        Assert.False(purge.TakeDue(40 * Second - 1, out _));
        Assert.True(purge.TakeDue(40 * Second, out long msNotUsed));
        Assert.Equal(30_000, msNotUsed);

        // Once: the next is owed only after the next frame.
        Assert.Equal(long.MaxValue, purge.DueAt);
        Assert.False(purge.TakeDue(100 * Second, out _));
        purge.Submitted(100 * Second);
        Assert.Equal(130 * Second, purge.DueAt);
    }

    [Fact]
    public void FramesThatKeepComing_PutItOffEveryTime()
    {
        // A video at 24 frames a second for two minutes.
        var purge = new RestPurge(TimeSpan.FromSeconds(30));
        long frame = Second / 24;
        for (long at = 10 * Second; at < 130 * Second; at += frame)
        {
            Assert.False(purge.TakeDue(at, out _));
            purge.Submitted(at);
            Assert.Equal(at + 30 * Second, purge.DueAt);
        }
    }

    [Fact]
    public void ThePurgedUpToTime_IsTheEndOfTheLastSubmit_OrWithinAMillisecondAfter()
    {
        // Rounded down to whole milliseconds, wherever in its millisecond the submit ended. What the
        // last frame drew with is let go only when the purge sees its work done, at "now".
        var purge = new RestPurge(TimeSpan.FromSeconds(10));
        for (long part = 0; part < 4; part++)
        {
            long submitted = 10 * Second + part * Ms / 4 + 1;
            purge.Submitted(submitted);
            long now = submitted + 10 * Second + Ms / 3;
            Assert.True(purge.TakeDue(now, out long msNotUsed));
            Assert.InRange(now - msNotUsed * Ms, submitted, submitted + Ms - 1);
        }
    }

    [Fact]
    public void ThroughTheOffscreen_ThePurgedUpToTime_IsNeverAfterTheFrameBegan()
    {
        // The blit's own submit can see the frame's work done and let go of what it drew with:
        // rounded up from Present's start, wherever in its millisecond the frame began.
        var purge = new RestPurge(TimeSpan.FromSeconds(10));
        for (long part = 0; part < 4; part++)
        {
            long began = 10 * Second + part * Ms / 4 + 1;
            purge.Presenting(began);
            long now = began + 10 * Second + Ms / 3;
            Assert.True(purge.TakeDue(now, out long msNotUsed));
            Assert.InRange(now - msNotUsed * Ms, began - Ms, began);
        }
    }

    [Fact]
    public void WhatTheLastFramesOwnFlushLetGo_Goes()
    {
        // A keyboard Back: the last frame's flush sees the frame before it done and lets go of the
        // page that frame drew, a fifth of a millisecond before the submit ends. The first rest
        // frees it, wherever in their millisecond the two fell (rounded up from the frame's start,
        // the page stayed until a rest after another frame).
        var purge = new RestPurge(TimeSpan.FromSeconds(10));
        for (long part = 0; part < 8; part++)
        {
            long submitted = 10 * Second + part * Ms / 8 + 1;
            long pageLetGo = submitted - Ms / 5;
            purge.Submitted(submitted);
            long now = submitted + 10 * Second + part * Ms / 7;
            Assert.True(purge.TakeDue(now, out long msNotUsed));
            Assert.True(pageLetGo < now - msNotUsed * Ms, $"part {part}: the page left was kept");
        }
    }
}
