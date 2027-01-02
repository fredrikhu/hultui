using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace HultUI.UiTests;

/// <summary>
/// The Vulkan renderer on a real window, in a process of its own
/// (<c>HultUI.UiTests.VulkanProbe</c>). The renderer is chosen once per process, and the
/// Vulkan loader reads its fault-injection variables when it starts. The headless driver
/// renders through a raster surface and never touches this renderer, so a swapchain capture
/// is the only direct evidence that it draws, and a real driver the only way to reach the
/// fallback.
/// </summary>
[Collection("ui")]
public sealed class VulkanProbeTests
{
    /// <summary>Why a probe test skips: UI tests off or no Vulkan loader. Null when it may run.</summary>
    private static string? VulkanSkip =>
        !UiTestGate.Enabled ? UiTestGate.Reason
        : !NativeLibrary.TryLoad("vulkan-1.dll", out _) ? "No Vulkan loader (vulkan-1.dll)."
        : null;

    /// <summary>
    /// Why a probe test that plays a clip skips: as <see cref="VulkanSkip"/>, and also off Windows
    /// or without a libmpv. Without one the probe has nothing to play and exits 4, so the test
    /// must not get that far; returning early instead reported Passed in under a millisecond.
    /// </summary>
    private static string? VulkanVideoSkip =>
        VulkanSkip
        ?? (!OperatingSystem.IsWindows() ? "The probe's video modes run on Windows only."
            : !HultUI.Media.Mpv.MpvBackend.IsAvailable ? UiTestGate.NoMpvReason
            : null);

    /// <summary>Skips unless UI tests are on and a Vulkan loader is installed.</summary>
    internal sealed class VulkanUiFactAttribute : FactAttribute
    {
        public VulkanUiFactAttribute() => Skip = VulkanSkip;
    }

    /// <summary>The <see cref="TheoryAttribute"/> counterpart of <see cref="VulkanUiFactAttribute"/>.</summary>
    private sealed class VulkanUiTheoryAttribute : TheoryAttribute
    {
        public VulkanUiTheoryAttribute() => Skip = VulkanSkip;
    }

    /// <summary>A <see cref="VulkanUiFactAttribute"/> that also needs libmpv (<see cref="VulkanVideoSkip"/>).</summary>
    internal sealed class VulkanVideoUiFactAttribute : FactAttribute
    {
        public VulkanVideoUiFactAttribute() => Skip = VulkanVideoSkip;
    }

    /// <summary>The <see cref="TheoryAttribute"/> counterpart of <see cref="VulkanVideoUiFactAttribute"/>.</summary>
    private sealed class VulkanVideoUiTheoryAttribute : TheoryAttribute
    {
        public VulkanVideoUiTheoryAttribute() => Skip = VulkanVideoSkip;
    }

    /// <summary>
    /// <see cref="RunProbe"/> for a mode that plays a clip. This process found a libmpv (the
    /// attribute saw to that), so a probe that found none ran another search and played nothing:
    /// said plainly here, not left to the exit code.
    /// </summary>
    private static (int ExitCode, string Output) RunVideoProbe(Dictionary<string, string?> environment, string arguments)
    {
        var run = RunProbe(environment, arguments);
        Assert.False(run.Output.Contains("probe: no libmpv"),
            "this process found libmpv, the probe did not: it played nothing (HULTUI_MPV_PATH)\n" + run.Output);
        return run;
    }

    /// <summary>What the loader sees when every driver is filtered out: a driver, but no GPU.</summary>
    private static readonly Dictionary<string, string?> NoUsableGpu = new() { ["VK_LOADER_VENDOR_ID_FILTER"] = "0x1234" };

    [VulkanUiFact]
    public void AVulkanWindow_PresentsWhatItDrew()
    {
        string capture = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-probe-{Guid.NewGuid():N}.ppm");
        try
        {
            var run = RunProbe(new() { ["HULTUI_VULKAN_CAPTURE"] = capture });

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains(" vulkan device=", run.Output);
            Assert.True(File.Exists(capture), "no capture was written:\n" + run.Output);

            // The first frame to reuse a swapchain image, which is where stale state shows.
            var (width, height, pixels) = ReadPpm(capture);
            var left = Pixel(pixels, width, width / 4, height / 2);
            var right = Pixel(pixels, width, width * 3 / 4, height / 2);
            Assert.True(left is { R: > 200, G: < 60, B: < 60 }, $"left half was {left}, expected red");
            Assert.True(right is { R: < 60, G: < 60, B: > 200 }, $"right half was {right}, expected blue");
        }
        finally
        {
            File.Delete(capture);
        }
    }

    /// <summary>
    /// Two web pages side by side in one Vulkan window: two GPU sources, each rendering into a
    /// shared image of its own (seam W7). With one image per window the second was refused and
    /// its half of the window stayed empty.
    /// </summary>
    [VulkanUiFact]
    public void TwoGpuSources_InOneVulkanWindow_BothReachTheScreen()
    {
        if (!OperatingSystem.IsWindows()) return;
        string capture = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-webviews-{Guid.NewGuid():N}.ppm");
        try
        {
            var run = RunProbe(new()
            {
                ["HULTUI_VULKAN_CAPTURE"] = capture,
                // Counted from the swapchain build, frames drawn while the pages load included:
                // at 60 the capture came before they had drawn and showed an empty window. They
                // are ready in well under a second, some 40 frames at most.
                ["HULTUI_VULKAN_CAPTURE_FRAME"] = "300",
                ["HULTUI_STARTUP"] = "1",
            }, "--webviews");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: both pages drew", run.Output);
            Assert.True(File.Exists(capture), "no capture was written:\n" + run.Output);

            var (width, height, pixels) = ReadPpm(capture);
            var left = Pixel(pixels, width, width / 4, height / 2);
            var right = Pixel(pixels, width, width * 3 / 4, height / 2);
            Assert.True(left is { R: < 60, G: > 200, B: < 60 }, $"left page was {left}, expected green\n{run.Output}");
            Assert.True(right is { R: > 200, G: < 60, B: > 200 }, $"right page was {right}, expected magenta\n{run.Output}");
            // Both went through the shared-image path, not the pixel fallback that would pass
            // this test without the seam.
            Assert.Contains("vulkan interop: source 2 of this window", run.Output);
            // A disposed page gives its image back; the other keeps its own.
            Assert.Contains("vulkan interop: a source gave its image back (1 left)", run.Output);
            Assert.Contains("probe: done", run.Output);
        }
        finally
        {
            File.Delete(capture);
        }
    }

    /// <summary>
    /// A page and a video side by side in one Vulkan window: WebView2's capture and mpv's
    /// hidden GL context, each in a shared image of its own (seam W7). The clip is mpv's own
    /// lavfi colour source, so the capture is checked by pixel. Skipped where no libmpv is found.
    /// </summary>
    [VulkanVideoUiFact]
    public void APageAndAVideo_InOneVulkanWindow_BothReachTheScreen()
    {
        string capture = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-video-{Guid.NewGuid():N}.ppm");
        // Not the probe's lavfi colour source: the bundled LGPL libmpv has no lavfi ("unrecognized
        // file format", seen). Every build reads Y4M.
        string clip = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-video-{Guid.NewGuid():N}.y4m");
        try
        {
            WriteMagentaClip(clip);
            var run = RunVideoProbe(new()
            {
                ["HULTUI_VULKAN_CAPTURE"] = capture,
                ["HULTUI_VULKAN_CAPTURE_FRAME"] = "300",
                ["HULTUI_STARTUP"] = "1",
            }, $"--page-and-video \"--clip={clip}\"");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: the page and the video drew", run.Output);
            Assert.True(File.Exists(capture), "no capture was written:\n" + run.Output);
            var (width, height, pixels) = ReadPpm(capture);
            var page = Pixel(pixels, width, width / 4, height / 2);
            var video = Pixel(pixels, width, width * 3 / 4, height / 2);
            Assert.True(page is { R: < 60, G: > 200, B: < 60 }, $"the page was {page}, expected green\n{run.Output}");
            Assert.True(video is { R: > 200, G: < 60, B: > 200 }, $"the video was {video}, expected magenta\n{run.Output}");
            Assert.Contains("vulkan interop: source 2 of this window", run.Output);
        }
        finally
        {
            File.Delete(capture);
            File.Delete(clip);
        }
    }

    /// <summary>
    /// Twelve seconds of solid magenta, 320x240 at two frames a second, as Y4M: longer than the
    /// probe runs, so the capture is of a playing video rather than one that has ended. The
    /// planes are magenta in limited-range BT.601, which mpv assumes for an untagged clip this
    /// small: (255, 0, 255) is Y 106, Cb 202, Cr 222.
    /// </summary>
    private static void WriteMagentaClip(string path)
    {
        const int width = 320, height = 240, frames = 24;
        using var file = File.Create(path);
        file.Write(System.Text.Encoding.ASCII.GetBytes($"YUV4MPEG2 W{width} H{height} F2:1 Ip A1:1 C420jpeg\n"));
        var frame = new byte[width * height * 3 / 2];
        Array.Fill(frame, (byte)106, 0, width * height);
        Array.Fill(frame, (byte)202, width * height, width * height / 4);
        Array.Fill(frame, (byte)222, width * height * 5 / 4, width * height / 4);
        var marker = System.Text.Encoding.ASCII.GetBytes("FRAME\n");
        for (int i = 0; i < frames; i++)
        {
            file.Write(marker);
            file.Write(frame);
        }
    }

    /// <summary>
    /// A resize on the half-float swapchain under MAILBOX, the default on an HDR display, is
    /// drawn without the 100 ms wait. Handed over as <c>oldSwapchain</c>, the old swapchain made
    /// the first present after every rebuild wait about 100 ms on NVIDIA (610.62), and a resize
    /// took a median of 112 ms to draw; destroyed first, 29. A driver that never waited passes
    /// either way.
    /// </summary>
    [VulkanUiFact]
    public void AHalfFloatMailboxResize_IsNotHeldUpByTheSwapchainItReplaces()
    {
        if (!OperatingSystem.IsWindows()) return;   // the probe resizes through SetWindowPos
        const int resizes = 20;
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_F16"] = "1",
            ["HULTUI_VULKAN_PRESENT"] = "mailbox",
            ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
            ["HULTUI_STARTUP"] = "1",
        }, $"--resizes={resizes}");

        Assert.True(run.ExitCode == 0, run.Output);
        // A half-float MAILBOX rebuild per size, or the time below says nothing.
        Assert.Contains("vulkan present mode Mailbox", run.Output);
        int builds = System.Text.RegularExpressions.Regex.Matches(run.Output,
            @"vulkan swapchain \d+x\d+ x\d+ R16G16B16A16Sfloat").Count;
        Assert.True(builds > resizes, $"{builds} half-float swapchain builds for {resizes} resizes:\n{run.Output}");

        var time = System.Text.RegularExpressions.Regex.Match(run.Output, @"resizes, median ([\d.]+) ms");
        Assert.True(time.Success, run.Output);
        double median = double.Parse(time.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        // Halfway between the two: a destroy and a create cost about 34 ms, the wait 100 more.
        Assert.True(median < 70, $"a resize took a median of {median:0.0} ms to draw:\n{run.Output}");
    }

    /// <summary>
    /// <c>HULTUI_VULKAN_FIXED_EXTENT=1</c> keeps its over-allocated swapchain through a resize that
    /// stays inside the allocation. A swapchain larger than its window is SUBOPTIMAL on every
    /// present (NVIDIA 610), and answering that with a rebuild built the swapchain again after
    /// every frame: 57 ms a step of a drag, slower than no fixed extent at all. Here the window
    /// grows by 24×16 px a step through about two 256-px buckets in each direction. A surface
    /// without ONE_TO_ONE rebuilds for every size, as it should, and is not what this checks.
    /// </summary>
    [VulkanUiFact]
    public void AFixedExtentSwapchain_IsNotRebuiltAfterEveryFrame()
    {
        if (!OperatingSystem.IsWindows()) return;   // the probe resizes through SetWindowPos
        const int resizes = 16;
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_FIXED_EXTENT"] = "1",
            ["HULTUI_VULKAN_F16"] = null,
            ["HULTUI_VULKAN_PRESENT"] = null,
            ["HULTUI_STARTUP"] = "1",
        }, $"--resizes={resizes} --new-sizes");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("probe: done", run.Output);
        if (!run.Output.Contains("fixed extent available")) return;
        int builds = System.Text.RegularExpressions.Regex.Matches(run.Output, @"vulkan swapchain \d+x\d+ x\d+").Count;
        int oneToOne = System.Text.RegularExpressions.Regex.Matches(run.Output,
            @"vulkan swapchain \d+x\d+ x\d+ \S+ \(allocated \d+x\d+, one-to-one\)").Count;
        Assert.True(oneToOne == builds, $"{builds - oneToOne} of {builds} swapchains were not one-to-one:\n{run.Output}");
        // The start-up swapchain and one for each bucket crossed: four (2026-10-11). Rebuilt for
        // every SUBOPTIMAL, eighteen.
        Assert.True(builds < resizes / 2, $"{builds} swapchain builds for {resizes} resizes:\n{run.Output}");
    }

    /// <summary>
    /// A drag keeps an over-allocated swapchain, and its end rebuilds it at the window's size; a
    /// title-bar move builds nothing. Rebuilt for every size, the half-float swapchain was 32 ms of
    /// a 37 ms step in Aperture and Reel; kept, a drag rebuilds only when it crosses a 256-px
    /// bucket, and the end of the loop goes back to an exact swapchain, which keeps the
    /// compositor's direct path that video needs. A move runs the same loop and must not pay a
    /// rebuild at either end. Where the surface offers no ONE_TO_ONE, and in any present mode but
    /// MAILBOX, every size rebuilds and the end of the loop does nothing. The drag goes back the way
    /// it came before it ends, inside the swapchain it grew, where an 8-bit window keeps its render
    /// targets too.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("f16-mailbox")]
    [InlineData("8-bit")]
    [InlineData("fifo")]
    [InlineData("immediate")]
    public void ADrag_OverAllocatesTheSwapchain_AndItsEndRebuildsItExact(string variant)
    {
        if (!OperatingSystem.IsWindows()) return;   // Win32's size/move loop
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_F16"] = variant == "8-bit" ? "0" : "1",
            // Only MAILBOX shows a swapchain one-to-one: under FIFO it stalled for good, under
            // IMMEDIATE a drag's first one cost 172-196 ms (NVIDIA 610.62).
            ["HULTUI_VULKAN_PRESENT"] = variant switch { "8-bit" => null, "fifo" => "fifo", "immediate" => "immediate", _ => "mailbox" },
            ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
            ["HULTUI_STARTUP"] = "1",
        }, "--drag");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("probe: done", run.Output);
        var drag = System.Text.RegularExpressions.Regex.Match(run.Output,
            @"probe: drag (\d+) steps, (\d+) builds \((\d+) one-to-one\), (\d+) frames");
        var ended = System.Text.RegularExpressions.Regex.Match(run.Output,
            @"probe: drag ended, (\d+) builds \((\d+) one-to-one, last (\d+x\d+) (\w+)\), (\d+) frames, client (\d+x\d+)");
        var move = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: move (\d+) steps, (\d+) builds, (\d+) frames");
        Assert.True(drag.Success && ended.Success && move.Success, run.Output);
        int N(System.Text.RegularExpressions.Match m, int group) => int.Parse(m.Groups[group].Value);
        int steps = N(drag, 1), builds = N(drag, 2), oneToOne = N(drag, 3), frames = N(drag, 4);

        // Every step is drawn inside the loop, as ever: nothing else comes round there.
        Assert.True(frames >= steps, $"{frames} frames for {steps} steps of the drag:\n{run.Output}");
        // A move changes no size: no swapchain at either end of it.
        Assert.True(N(move, 2) == 0, $"a move built {N(move, 2)} swapchains:\n{run.Output}");

        if (variant == "fifo") Assert.Contains("vulkan present scaling: not under Fifo", run.Output);
        if (variant == "immediate") Assert.Contains("vulkan present scaling: not under Immediate", run.Output);
        if (!run.Output.Contains("fixed extent available"))
        {
            Assert.True(builds == steps && oneToOne == 0, $"{builds} builds ({oneToOne} one-to-one) for {steps} steps:\n{run.Output}");
            Assert.True(N(ended, 1) == 0, $"the end of a drag built {N(ended, 1)} swapchains:\n{run.Output}");
            return;
        }
        // The first step and each bucket crossed after it: three here, all one-to-one. Rebuilt for
        // every size, sixteen.
        Assert.True(builds >= 1 && builds == oneToOne, $"{builds} builds ({oneToOne} one-to-one) during the drag:\n{run.Output}");
        Assert.True(builds <= 4, $"{builds} swapchain builds for {steps} steps of a drag:\n{run.Output}");
        // Back the way it came, the swapchain is kept, and on an 8-bit one so is every render target
        // over its images: made at the size they were allocated at and clipped to the window, not
        // remade at each new window size: 96 bytes a step on 8-bit, 2,568 when it was (and on the
        // half-float swapchain, which keeps window-sized targets).
        var back = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: drag back (\d+) steps, (\d+) builds, (\d+) frames, (-?\d+) bytes a step");
        Assert.True(back.Success, run.Output);
        Assert.True(N(back, 2) == 0, $"the drag back built {N(back, 2)} swapchains:\n{run.Output}");
        if (variant == "8-bit")
            Assert.True(N(back, 4) < 1000, $"a step of the drag back allocated {N(back, 4)} bytes:\n{run.Output}");
        // One exact swapchain at the end, at the window's size, and its frame drawn at once.
        Assert.True(N(ended, 1) == 1 && N(ended, 2) == 0 && ended.Groups[4].Value == "exact",
            $"the end of the drag: {ended.Value}\n{run.Output}");
        Assert.Equal(ended.Groups[6].Value, ended.Groups[3].Value);
        Assert.True(N(ended, 5) >= 1, $"no frame was drawn when the drag ended:\n{run.Output}");
    }

    /// <summary>
    /// While a drag keeps its over-allocated swapchain, the half-float offscreen the frame is drawn
    /// through is kept too, made at the swapchain's size. Remade at every size, each kept step paid
    /// a new F16 surface, a synchronous submit to free the old one and a scratch purge: an 80-step
    /// drag made 82 offscreens for 5 swapchains (plan 17 round 4, vk-drag-kept-step-remakes). Each
    /// freed offscreen is followed by one scratch purge, which HULTUI_STARTUP=1 reports; the white
    /// scale is forced above 1 so the frame goes through the offscreen on any display. Only where
    /// the surface shows a swapchain one-to-one (MAILBOX): elsewhere every size rebuilds anyway.
    /// </summary>
    [VulkanUiFact]
    public void ADrag_KeepsTheHalfFloatOffscreen_WithItsSwapchain()
    {
        if (!OperatingSystem.IsWindows()) return;   // Win32's size/move loop
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_F16"] = "1",
            ["HULTUI_VULKAN_PRESENT"] = "mailbox",
            ["HULTUI_VULKAN_WHITE_SCALE"] = "2",
            ["HULTUI_VULKAN_SCALED_SPACE"] = null,
            ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
            ["HULTUI_STARTUP"] = "1",
        }, "--drag");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("probe: done", run.Output);
        if (!run.Output.Contains("fixed extent available")) return;
        var drag = System.Text.RegularExpressions.Regex.Match(run.Output,
            @"probe: drag (\d+) steps, (\d+) builds \((\d+) one-to-one\), (\d+) frames, (\d+) offscreens freed");
        Assert.True(drag.Success, run.Output);
        int steps = int.Parse(drag.Groups[1].Value), builds = int.Parse(drag.Groups[2].Value);
        int freed = int.Parse(drag.Groups[5].Value);
        // One a swapchain at most: kept for the steps the swapchain is kept. Remade per size, 16.
        Assert.True(freed <= builds, $"{freed} offscreens freed in {steps} steps with {builds} swapchain builds:\n{run.Output}");
    }

    /// <summary>
    /// Each step of a resize draws one frame, at its new size, before SetWindowPos returns. The
    /// event watch drew a whole frame for RESIZED and again for PIXEL_SIZE_CHANGED of the same
    /// size, and a growing step a third for the WM_PAINT of the area it exposed: 514 Skia and 217
    /// host submits in an 80-step drag on the half-float swapchain. Never none: nothing comes
    /// round again inside Win32's modal size loop, and a frame skipped there was the stretch.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("f16-mailbox")]
    [InlineData("8-bit")]
    public void EachStepOfAResize_DrawsOneFrame(string variant)
    {
        if (!OperatingSystem.IsWindows()) return;   // the probe resizes through SetWindowPos
        const int resizes = 16;
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_F16"] = variant == "f16-mailbox" ? "1" : "0",
            ["HULTUI_VULKAN_PRESENT"] = variant == "f16-mailbox" ? "mailbox" : null,
            ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
        }, $"--resizes={resizes} --new-sizes");

        Assert.True(run.ExitCode == 0, run.Output);
        var frames = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: (\d+) frames inside (\d+) resizes, (\d+) without one");
        Assert.True(frames.Success, run.Output);
        int inside = int.Parse(frames.Groups[1].Value), without = int.Parse(frames.Groups[3].Value);
        Assert.True(without == 0, $"{without} of {resizes} resizes drew no frame inside SetWindowPos:\n{run.Output}");
        Assert.True(inside == resizes, $"{inside} frames inside {resizes} resizes:\n{run.Output}");
    }

    /// <summary>
    /// A resize frees the half-float offscreen it replaces. Left to Skia's scratch pool, which
    /// keeps a texture for a later surface of exactly its size, every size the window passed
    /// through held its offscreen (width × height × 8 bytes) until the context's 256 MB budget
    /// pushed it out: 203 MB after a 40-step drag. The white scale is forced above 1 so the
    /// frame is drawn through the offscreen on any display that offers scRGB.
    /// </summary>
    [VulkanUiFact]
    public void AResize_FreesTheHalfFloatOffscreenItReplaces()
    {
        if (!OperatingSystem.IsWindows()) return;   // the probe resizes through SetWindowPos
        const int resizes = 10;
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_F16"] = "1",
            ["HULTUI_VULKAN_WHITE_SCALE"] = "2",
            ["HULTUI_VULKAN_SCALED_SPACE"] = null,
            ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
            ["HULTUI_STARTUP"] = "1",
        }, $"--resizes={resizes} --new-sizes");

        Assert.True(run.ExitCode == 0, run.Output);
        // Skia's cache after the first frame at each new size, the offscreen in use included.
        var purged = System.Text.RegularExpressions.Regex.Matches(run.Output,
            @"vulkan scratch purged in [\d.]+ ms with a (\d+)x(\d+) offscreen: skia cache ([\d.]+) MB");
        Assert.True(purged.Count >= resizes, $"{purged.Count} purges for {resizes} new sizes:\n{run.Output}");

        static double Mb(int width, int height) => width * (double)height * 8 / 1048576;
        // What Skia holds besides the offscreen in use.
        var besides = purged.Select(m => double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture)
            - Mb(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))).ToArray();
        double smallest = purged.Min(m => Mb(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
        // Kept, the old offscreens add up: 5 to 7 MB more with every size here.
        Assert.True(besides.Max() - besides[0] < smallest,
            $"Skia held {besides.Max() - besides[0]:0.0} MB more besides its offscreen after {resizes} new " +
            $"sizes than after the first, against {smallest:0.0} MB for one offscreen:\n{run.Output}");
    }

    /// <summary>
    /// Every swapchain image is reused many times, and each capture shows the frame just drawn.
    /// The renderer keeps one render target per swapchain image for the swapchain's life, which
    /// is right only while the host hands every acquired image back in the layout Skia left it
    /// in: kept without that, a three-image swapchain drew three frames and then black for ever.
    /// The fortieth frame of each swapchain is captured, after resizes and a minimize, so every
    /// image has been drawn into about a dozen times; a stale image would show an older number,
    /// a target over the wrong image another frame's.
    ///
    /// <para><b>A wrong layout does not show here.</b> With the host's acquire barrier left out,
    /// NVIDIA (610) drew every captured frame right, on both formats, while the validation layer
    /// reported <c>VUID-vkCmdDraw-None-09600</c> (the image in UNDEFINED or PRESENT_SRC_KHR where
    /// the render target expects COLOR_ATTACHMENT_OPTIMAL). So where the Khronos validation layer
    /// is installed, the run loads it (core and synchronisation) and must leave its log empty;
    /// the loader's line saying it forced the layer on is the proof it ran.</para>
    /// </summary>
    [VulkanUiTheory]
    [InlineData("f16-offscreen")]
    [InlineData("f16-scaled-space")]
    [InlineData("8-bit")]
    [InlineData("fifo")]
    [InlineData("immediate")]
    public void EveryCapture_OfAReusedImage_ShowsTheFrameJustDrawn(string variant)
    {
        string capture = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-counter-{Guid.NewGuid():N}.ppm");
        string validation = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-counter-{Guid.NewGuid():N}.log");
        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["HULTUI_VULKAN_CAPTURE"] = capture,
                ["HULTUI_VULKAN_CAPTURE_FRAME"] = "40",
                // Says whether the surface offers ONE_TO_ONE ("fixed extent available").
                ["HULTUI_STARTUP"] = "1",
                // Nothing happens here without the layer installed (the Vulkan SDK).
                ["VK_LOADER_LAYERS_ENABLE"] = "*validation*",
                ["VK_LAYER_VALIDATE_SYNC"] = "1",
                ["VK_LAYER_LOG_FILENAME"] = validation,
                ["VK_LOADER_DEBUG"] = "warn",
                ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
                ["HULTUI_VULKAN_SCALED_SPACE"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
                ["HULTUI_VULKAN_F16"] = null,
                ["HULTUI_VULKAN_WHITE_SCALE"] = null,
            };
            // A white scale above 1 sends the half-float frame through the offscreen (or the
            // scaled colour space) on any display.
            switch (variant)
            {
                case "f16-offscreen": environment["HULTUI_VULKAN_F16"] = "1"; environment["HULTUI_VULKAN_WHITE_SCALE"] = "2"; break;
                case "f16-scaled-space":
                    environment["HULTUI_VULKAN_F16"] = "1"; environment["HULTUI_VULKAN_WHITE_SCALE"] = "2";
                    environment["HULTUI_VULKAN_SCALED_SPACE"] = "1";
                    break;
                case "8-bit": environment["HULTUI_VULKAN_F16"] = "0"; break;
                case "fifo": environment["HULTUI_VULKAN_PRESENT"] = "fifo"; break;
                case "immediate": environment["HULTUI_VULKAN_PRESENT"] = "immediate"; break;
            }

            var run = RunProbe(environment, "--frame-counter");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            Assert.Contains(" vulkan device=", run.Output);
            var captures = System.Text.RegularExpressions.Regex.Matches(run.Output, @"probe: capture (right|WRONG)");
            // One a swapchain: the first, two resizes, the restore after a minimize, and where the
            // surface shows a swapchain one-to-one, a drag's (drawn into at four sizes) and the
            // exact one its end builds.
            int expected = !OperatingSystem.IsWindows() ? 1 : run.Output.Contains("fixed extent available") ? 6 : 4;
            Assert.True(captures.Count >= expected, $"{captures.Count} captures, expected {expected}:\n{run.Output}");
            Assert.DoesNotContain("probe: capture WRONG", run.Output);
            AssertImageCounts(run.Output);

            if (run.Output.Contains("\"VK_LAYER_KHRONOS_validation\" forced enabled"))
            {
                string reported = File.Exists(validation) ? File.ReadAllText(validation) : "";
                Assert.True(reported.Length == 0, "the validation layer reported:\n" +
                    (reported.Length > 4000 ? reported[..4000] : reported));
            }
        }
        finally
        {
            File.Delete(capture);
            File.Delete(validation);
        }
    }

    /// <summary>
    /// A GPU surface uploads a pixel frame once per version and draws that texture until the next,
    /// so a redraw with no new frame borrows nothing. Every redraw used to upload the whole frame
    /// again, and a pointer moving over a still remote desktop cost as much as one whose whole
    /// screen changed (half a core for a 4K frame, Landfall's spike 1). Two images of one sink, so
    /// the second of a frame draws the first's texture: one upload a new frame, whatever its size,
    /// none for a resized window, one when the image comes back after a frame off screen, and every
    /// saved frame shows the frame published last. That includes a frame published between drawing
    /// the two: the sink lends the second the frame it lent the first, which must not be kept under
    /// the newer version, or the newer frame would never be drawn. The software renderer reads the
    /// borrowed bytes on every draw, as before: it has nothing to upload.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("vulkan")]
    [InlineData("gl")]
    [InlineData("software")]
    public void APixelFrame_IsUploadedOncePerVersion(string renderer)
    {
        var run = RunProbe(new() { ["HULTUI_RENDERER"] = renderer == "software" ? "software" : null },
            renderer == "vulkan" ? "--pixel-uploads" : "--pixel-uploads --renderer=default");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("probe: done", run.Output);
        Assert.Contains(renderer switch { "vulkan" => " vulkan device=", "software" => " software window=", _ => " gl=\"" }, run.Output);
        Assert.Contains("probe: shown still=#C83C28 new=#3CC828 size=#283CC8 window=#283CC8 back=#283CC8 mid=#B43CC8", run.Output);
        Assert.Contains(renderer == "software"
            ? "probe: borrows still=60 new=22 size=22 window=60 back=2 mid=22"
            : "probe: borrows still=0 new=1 size=1 window=0 back=1 mid=2", run.Output);
    }

    /// <summary>
    /// A steady Vulkan frame allocates nothing, as a GL one does. Wrapping the swapchain image in
    /// a new render target and surface every frame cost 2,048 bytes a frame (1,819 on an 8-bit
    /// swapchain): an SKSurface, its SKCanvas and their handle-table entries, and on the
    /// half-float swapchain a snapshot SKImage of the offscreen.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("f16-offscreen")]
    [InlineData("8-bit")]
    public void ASteadyFrame_AllocatesNothing(string variant)
    {
        var run = RunProbe(new()
        {
            ["HULTUI_VULKAN_F16"] = variant == "8-bit" ? "0" : "1",
            ["HULTUI_VULKAN_WHITE_SCALE"] = variant == "8-bit" ? null : "2",
            ["HULTUI_VULKAN_SCALED_SPACE"] = null,
            ["HULTUI_A11Y"] = "0",
        }, "--frame-bytes");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains(" vulkan device=", run.Output);
        var bytes = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: ([\d.]+) bytes a frame");
        Assert.True(bytes.Success, run.Output);
        double perFrame = double.Parse(bytes.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(perFrame < 100, $"a steady frame allocated {perFrame:0.0} bytes:\n{run.Output}");
    }

    /// <summary>
    /// A steady video frame allocates next to nothing on the UI thread, and the picture keeps
    /// changing. The headless perf suite draws no GPU source, so this is that row on a real window:
    /// a 160×90 clip at 60 fps through mpv, nothing else on screen, the least of five rounds of 60
    /// frames. On the half-float swapchain a frame cost 395 bytes, on GL 157 (plan 17 round 4): a
    /// closure and its delegate in <c>GpuFrameSink.TryRenderFrame</c> (144 B, on both), and on
    /// Vulkan a new <c>GRBackendTexture</c> (finalizable, never disposed) and <c>SKImage</c> over the
    /// shared image every frame. The surface keeps that image now, so a wrapper gone stale would
    /// show one picture for ever: the clip gets brighter frame by frame, and the capture of the
    /// swapchain a resize builds after the rounds must be brighter than the one before them. An
    /// 8-bit swapchain also wrapped its image for each frame after one that drew a video, 2,331
    /// bytes in all (a barrier submitted when the frame began slowed mpv's draw); the host now owes
    /// that barrier until Skia's first submit and the frame keeps its target. A target kept without
    /// its barrier still draws right on NVIDIA, so the Vulkan runs load the validation layer where
    /// it is installed and must leave its log empty: left to the present, the barrier comes after
    /// Skia's work and the layer reports <c>VUID-vkCmdDraw-None-09600</c>.
    /// </summary>
    [VulkanVideoUiTheory]
    [InlineData("f16-mailbox")]
    [InlineData("8-bit")]
    [InlineData("gl")]
    public void ASteadyVideoFrame_AllocatesAlmostNothing_AndThePictureKeepsChanging(string variant)
    {
        string clip = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-ramp-{Guid.NewGuid():N}.y4m");
        string capture = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-ramp-{Guid.NewGuid():N}.ppm");
        string validation = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-ramp-{Guid.NewGuid():N}.log");
        try
        {
            WriteRampClip(clip);
            var environment = new Dictionary<string, string?>
            {
                ["HULTUI_VULKAN_CAPTURE"] = capture,
                // Past the frames drawn while the clip loads: the first capture shows the video.
                ["HULTUI_VULKAN_CAPTURE_FRAME"] = "120",
                ["HULTUI_A11Y"] = "0",
                ["HULTUI_VULKAN_F16"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
                ["HULTUI_VULKAN_WHITE_SCALE"] = null,
                // Nothing happens here without the layer installed (the Vulkan SDK).
                ["VK_LOADER_LAYERS_ENABLE"] = "*validation*",
                ["VK_LAYER_VALIDATE_SYNC"] = "1",
                ["VK_LAYER_LOG_FILENAME"] = validation,
                ["VK_LOADER_DEBUG"] = "warn",
            };
            string arguments = $"--video-frame-bytes \"--clip={clip}\"";
            switch (variant)
            {
                case "f16-mailbox": environment["HULTUI_VULKAN_F16"] = "1"; environment["HULTUI_VULKAN_PRESENT"] = "mailbox"; break;
                case "8-bit": environment["HULTUI_VULKAN_F16"] = "0"; break;
                case "gl": arguments += " --renderer=default"; break;
            }

            var run = RunVideoProbe(environment, arguments);

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            Assert.Contains("Gpu mode", run.Output);
            // mpv decoded the clip: its size, which only a loaded video has. GL has no capture to
            // show it by, so this is the GL run's evidence that a picture came at all.
            Assert.Contains("Width = 160, Height = 90", run.Output);
            var bytes = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: ([\d.]+) bytes a video frame");
            Assert.True(bytes.Success, run.Output);
            double perFrame = double.Parse(bytes.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            // 35 on the half-float swapchain, 13 on GL (2026-10-24); 8-bit 2,331 then, and as the
            // half-float one since 2026-10-26.
            Assert.True(perFrame < 100, $"a steady video frame allocated {perFrame:0.0} bytes:\n{run.Output}");

            if (variant == "gl") return;   // GL has no swapchain capture
            Assert.Contains(" vulkan device=", run.Output);
            var shown = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: video brightness (\d+) then (\d+)");
            Assert.True(shown.Success, run.Output);
            int before = int.Parse(shown.Groups[1].Value), after = int.Parse(shown.Groups[2].Value);
            // Two seconds or more of a ramp that climbs 219 levels in 15 s: 18 then 142 here.
            Assert.True(after > before + 20, $"the video's brightness went from {before} to {after}:\n{run.Output}");

            if (run.Output.Contains("\"VK_LAYER_KHRONOS_validation\" forced enabled"))
            {
                string reported = File.Exists(validation) ? File.ReadAllText(validation) : "";
                Assert.True(reported.Length == 0, "the validation layer reported:\n" +
                    (reported.Length > 4000 ? reported[..4000] : reported));
            }
        }
        finally
        {
            File.Delete(clip);
            File.Delete(capture);
            File.Delete(validation);
        }
    }

    /// <summary>
    /// On an HDR display the window draws through an 8-bit swapchain until an HDR video is on
    /// screen, rebuilds to the half-float one once when it appears, keeps it while the video is
    /// paused, and goes back to 8-bit once when it leaves (plan 17 round 12: at rest the half-float
    /// swapchain kept an NVIDIA thread waking ~96 times a second). The frame after each switch is
    /// drawn on the new swapchain without being asked for, and the video's highlights reach the
    /// half-float one above the UI's white. The clip is tagged PQ through mpv's format filter. On an
    /// SDR display nothing is rebuilt.
    /// </summary>
    [VulkanVideoUiFact]
    public void AnHdrVideo_SwitchesTheSwapchainToHalfFloat_OnceEachWay()
    {
        string clip = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-pq-{Guid.NewGuid():N}.y4m");
        string capture = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-pq-{Guid.NewGuid():N}.ppm");
        try
        {
            WritePqPatchClip(clip);
            var run = RunVideoProbe(new()
            {
                ["HULTUI_STARTUP"] = "1",
                ["HULTUI_VULKAN_CAPTURE"] = capture,
                // Past the frames a new swapchain draws before mpv has confirmed linear light.
                ["HULTUI_VULKAN_CAPTURE_FRAME"] = "40",
                ["HULTUI_MPV_OPTIONS"] = "vf=format=colormatrix=bt.2020-ncl:primaries=bt.2020:gamma=pq",
                ["HULTUI_VULKAN_F16"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
                ["HULTUI_VULKAN_WHITE_SCALE"] = null,
                ["HULTUI_VIDEO_HDR"] = null,
                ["HULTUI_A11Y"] = "0",
            }, $"--hdr-switch \"--clip={clip}\"");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            Assert.Contains("mpv picture: transfer pq, Hdr", run.Output);
            var builds = System.Text.RegularExpressions.Regex.Matches(run.Output, @"vulkan swapchain \d+x\d+ x\d+ (\w+)/")
                .Select(m => m.Groups[1].Value).ToList();
            if (!run.Output.Contains("hdrDisplay=on"))
            {
                Assert.True(builds.All(f => f != "R16G16B16A16Sfloat"), string.Join(", ", builds) + "\n" + run.Output);
                return;
            }

            // The start-up swapchain, the half-float one for the video, and 8-bit again: nothing else.
            Assert.True(builds.Count == 3 && builds[0] != "R16G16B16A16Sfloat" && builds[1] == "R16G16B16A16Sfloat"
                && builds[2] == builds[0], string.Join(", ", builds) + "\n" + run.Output);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(run.Output, "vulkan hdr picture shown: rebuilding for scRGB"));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(run.Output, "vulkan hdr picture gone: rebuilding for sRGB"));
            // In the trace's order (stderr): on with the video, kept while it is paused, off once it goes.
            int At(string mark) => run.Output.IndexOf(mark, StringComparison.Ordinal);
            int shown = At("probe: video shown"), toHalf = At("vulkan hdr picture shown"),
                paused = At("probe: video paused"), gone = At("probe: video gone"), back = At("vulkan hdr picture gone");
            Assert.True(shown >= 0 && shown < toHalf && toHalf < paused && paused < gone && gone < back, run.Output);

            // The frame owed to the new swapchain came without being asked: the frame that took the
            // video away, and the one drawn on the 8-bit swapchain after it.
            var unasked = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: (\d+) frames unasked after the video went");
            Assert.True(unasked.Success && int.Parse(unasked.Groups[1].Value) >= 2, run.Output);

            // The half-float swapchain's capture, after mpv confirmed linear light: highlights above
            // the UI's white, which an 8-bit or tone-mapped picture never has.
            var white = System.Text.RegularExpressions.Regex.Match(run.Output, @"sdrWhite=(\d+)nits");
            // In the probe's culture: a decimal comma here.
            var range = System.Text.RegularExpressions.Regex.Match(run.Output, @"scRGB range: min -?[\d.,]+ max ([\d.,]+)");
            Assert.True(white.Success && range.Success, run.Output);
            double whiteScale = double.Parse(white.Groups[1].Value) / 80.0;
            double max = double.Parse(range.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(max > whiteScale * 1.1, $"the half-float capture's brightest value was {max:0.00}, " +
                $"the UI's white {whiteScale:0.00}:\n{run.Output}");
        }
        finally
        {
            File.Delete(clip);
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(capture) + "*")) File.Delete(file);
        }
    }

    /// <summary>
    /// Twelve seconds at 30 frames a second, 320x180, as Y4M: the left half luma 235, which as PQ is
    /// 10,000 nits, the right half 120 (about 75), neutral chroma. Untagged it is an ordinary
    /// grey picture; tagged PQ, an HDR one whose left half tone-maps to the display's peak.
    /// </summary>
    private static void WritePqPatchClip(string path)
    {
        const int width = 320, height = 180, frames = 360;
        using var file = File.Create(path);
        file.Write(System.Text.Encoding.ASCII.GetBytes($"YUV4MPEG2 W{width} H{height} F30:1 Ip A1:1 C420jpeg\n"));
        var luma = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                luma[y * width + x] = (byte)(x < width / 2 ? 235 : 120);
        var chroma = new byte[width * height / 4];
        Array.Fill(chroma, (byte)128);
        var marker = System.Text.Encoding.ASCII.GetBytes("FRAME\n");
        for (int i = 0; i < frames; i++)
        {
            file.Write(marker);
            file.Write(luma);
            file.Write(chroma);
            file.Write(chroma);
        }
    }

    /// <summary>
    /// Fifteen seconds of grey, 160x90 at 60 frames a second, as Y4M, from black (luma 16) to white
    /// (235) in equal steps: longer than the probe runs, and every frame brighter than the last.
    /// </summary>
    private static void WriteRampClip(string path)
    {
        const int width = 160, height = 90, frames = 900;
        using var file = File.Create(path);
        file.Write(System.Text.Encoding.ASCII.GetBytes($"YUV4MPEG2 W{width} H{height} F60:1 Ip A1:1 C420jpeg\n"));
        var luma = new byte[width * height];
        var chroma = new byte[width * height / 4];
        Array.Fill(chroma, (byte)128);
        var marker = System.Text.Encoding.ASCII.GetBytes("FRAME\n");
        for (int i = 0; i < frames; i++)
        {
            Array.Fill(luma, (byte)(16 + 219 * i / (frames - 1)));
            file.Write(marker);
            file.Write(luma);
            file.Write(chroma);
            file.Write(chroma);
        }
    }

    /// <summary>
    /// Disposed images leave no textures behind. A GPU context keeps the texture it uploaded for
    /// an image after the image is gone, as a spare for a later texture of exactly that size,
    /// until its 256 MB budget pushes it out: eight 3840×2400 photos drawn and disposed held
    /// 176 MB that way. The surface purges the spares after the next frame. Four 2048×2048
    /// images are 64 MB of textures here; the purge must leave Skia less than one of them.
    /// </summary>
    [VulkanUiFact]
    public void DisposedImages_LeaveNoTexturesBehind()
    {
        var run = RunProbe(new() { ["HULTUI_STARTUP"] = "1" }, "--disposed-images");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("probe: done", run.Output);
        var purge = System.Text.RegularExpressions.Regex.Match(run.Output,
            @"vulkan scratch purged in [\d.]+ ms with a \d+x\d+ offscreen: skia cache ([\d.]+) MB in \d+ resources \(images were disposed\)");
        Assert.True(purge.Success, "no purge after the images were disposed:\n" + run.Output);
        double held = double.Parse(purge.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(held < 16, $"Skia held {held:0.0} MB after the purge; one image is 16 MB:\n{run.Output}");
        // Once: the frames after it disposed nothing more.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(run.Output, @"\(images were disposed\)"));
    }

    /// <summary>
    /// A window keeps one stencil once its size has rested, not one for every size it drew at.
    /// Skia attaches a stencil of a render target's size when a draw needs one (the cards' rounded
    /// clips here) and shares it by a key, which no scratch purge lets go: Aperture held 9 after
    /// 18 size changes through 9 sizes, 21.8 MB. The surface purges what the last frame did not
    /// draw with a second after the last change, from the loop's own deadline: the probe asks for
    /// display-colour events, so nothing else wakes its loop while it rests. The images on screen
    /// stay uploaded, and the frame after the purge is the frame before it, pixel for pixel. Under
    /// the validation layer where it is installed.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("8-bit")]
    [InlineData("f16-offscreen")]
    public void AfterSizeChangesRest_TheWindowKeepsOneStencil(string variant)
    {
        if (!OperatingSystem.IsWindows()) return;   // the probe resizes through user32
        string frames = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-rest-{Guid.NewGuid():N}");
        string validation = frames + ".log";
        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["HULTUI_STARTUP"] = "1",
                ["VK_LOADER_LAYERS_ENABLE"] = "*validation*",
                ["VK_LAYER_VALIDATE_SYNC"] = "1",
                ["VK_LAYER_LOG_FILENAME"] = validation,
                ["VK_LOADER_DEBUG"] = "warn",
                ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
                ["HULTUI_VULKAN_F16"] = variant == "8-bit" ? "0" : "1",
                ["HULTUI_VULKAN_WHITE_SCALE"] = variant == "8-bit" ? null : "2",
            };
            var run = RunProbe(environment, $"--size-rest --save-frame={frames}");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            (int Stencils, int Images) Stage(string stage)
            {
                var m = System.Text.RegularExpressions.Regex.Match(run.Output, $@"probe: {stage} stencils (\d+) images (\d+)");
                Assert.True(m.Success, $"no '{stage}' line:\n{run.Output}");
                return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
            }
            var settled = Stage("settled");
            var resized = Stage("resized");
            var rested = Stage("rested");
            // The cards need a stencil at every size, or this would prove nothing.
            Assert.True(resized.Stencils >= 4, $"{resized.Stencils} stencils after five new sizes:\n{run.Output}");
            Assert.Equal(1, rested.Stencils);
            Assert.Equal(settled.Images, rested.Images);

            // Once, a second after the last size, woken by its own deadline: not at the probe's post 2.5 s on.
            var purges = System.Text.RegularExpressions.Regex.Matches(run.Output, @"\[startup\] vulkan size rest purge .*t=\s*([\d.,]+) ms");
            Assert.True(purges.Count == 1, $"{purges.Count} purges:\n{run.Output}");
            var done = System.Text.RegularExpressions.Regex.Match(run.Output, @"\[startup\] probe sizes done .*t=\s*([\d.,]+) ms");
            Assert.True(done.Success, run.Output);
            static double Ms(string s) => double.Parse(s.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            double after = Ms(purges[0].Groups[1].Value) - Ms(done.Groups[1].Value);
            Assert.True(after is > 800 and < 1800, $"the purge came {after:0} ms after the last size:\n{run.Output}");

            Assert.Equal(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(frames + ".before.png")),
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(frames + ".after.png")));

            if (run.Output.Contains("\"VK_LAYER_KHRONOS_validation\" forced enabled"))
            {
                string reported = File.Exists(validation) ? File.ReadAllText(validation) : "";
                Assert.True(reported.Length == 0, "the validation layer reported:\n" +
                    (reported.Length > 4000 ? reported[..4000] : reported));
            }
        }
        finally
        {
            File.Delete(frames + ".before.png");
            File.Delete(frames + ".after.png");
            File.Delete(validation);
        }
    }

    /// <summary>
    /// A window at rest keeps the textures of what it draws, not of every picture it has drawn.
    /// Skia keeps a picture's texture while the picture lives, on screen or not, and staged uploads
    /// until a scratch purge: Aperture back at Home after a walk down its grid kept 59.85 MB. Once
    /// the window has drawn nothing for a rest (the probe shortens it to 1.5 s), the surface purges
    /// what its last frame did not draw with, once, from the loop's own deadline; never while frames
    /// keep coming. The pictures on screen stay uploaded, the frame after the purge is the frame
    /// before it, pixel for pixel, and the pictures purged come back from their pixels in the frame
    /// that shows them again. Under the validation layer where it is installed.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("8-bit")]
    [InlineData("f16-offscreen")]
    public void AfterARest_TheWindowPurgesOnce_AndDrawsTheSameFrame(string variant)
    {
        string frames = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-restpurge-{Guid.NewGuid():N}");
        string validation = frames + ".log";
        string[] saved = [".a.png", ".before.png", ".after.png", ".back.png"];
        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["HULTUI_STARTUP"] = "1",
                ["VK_LOADER_LAYERS_ENABLE"] = "*validation*",
                ["VK_LAYER_VALIDATE_SYNC"] = "1",
                ["VK_LAYER_LOG_FILENAME"] = validation,
                ["VK_LOADER_DEBUG"] = "warn",
                ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
                ["HULTUI_VULKAN_F16"] = variant == "8-bit" ? "0" : "1",
                ["HULTUI_VULKAN_WHITE_SCALE"] = variant == "8-bit" ? null : "2",
            };
            var run = RunProbe(environment, $"--rest-purge --save-frame={frames}");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            int Images(string stage)
            {
                var m = System.Text.RegularExpressions.Regex.Match(run.Output, $@"probe: {stage} stencils \d+ images (\d+)");
                Assert.True(m.Success, $"no '{stage}' line:\n{run.Output}");
                return int.Parse(m.Groups[1].Value);
            }
            // Frames kept coming, about one a display interval, and nothing was purged meanwhile.
            var drawn = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: frames (\d+) in (\d+) ms");
            Assert.True(drawn.Success, run.Output);
            Assert.True(int.Parse(drawn.Groups[1].Value) >= 60, $"too few frames to keep the purge off:\n{run.Output}");
            Assert.Equal(Images("second"), Images("frames"));
            // The six pictures off screen went; the two on screen stayed. Back on the first page, the
            // six are uploaded again.
            Assert.Equal(Images("second") - 6, Images("rested"));
            Assert.Equal(Images("second"), Images("back"));

            // Once, the rest after the last frame, woken by its own deadline.
            var purges = System.Text.RegularExpressions.Regex.Matches(run.Output, @"\[startup\] vulkan rest purge .*t=\s*([\d.,]+) ms");
            Assert.True(purges.Count == 1, $"{purges.Count} purges:\n{run.Output}");
            var done = System.Text.RegularExpressions.Regex.Match(run.Output, @"\[startup\] probe frames done .*t=\s*([\d.,]+) ms");
            Assert.True(done.Success, run.Output);
            static double Ms(string s) => double.Parse(s.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            double after = Ms(purges[0].Groups[1].Value) - Ms(done.Groups[1].Value);
            Assert.True(after is > 1450 and < 2500, $"the purge came {after:0} ms after the last frame:\n{run.Output}");

            static byte[] Hash(string path) => System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path));
            Assert.Equal(Hash(frames + ".before.png"), Hash(frames + ".after.png"));
            Assert.Equal(Hash(frames + ".a.png"), Hash(frames + ".back.png"));

            if (run.Output.Contains("\"VK_LAYER_KHRONOS_validation\" forced enabled"))
            {
                string reported = File.Exists(validation) ? File.ReadAllText(validation) : "";
                Assert.True(reported.Length == 0, "the validation layer reported:\n" +
                    (reported.Length > 4000 ? reported[..4000] : reported));
            }
        }
        finally
        {
            foreach (string suffix in saved) File.Delete(frames + suffix);
            File.Delete(validation);
        }
    }

    /// <summary>
    /// The first rest after a keyboard Back frees the page left, not only a rest after another
    /// frame. Skia lets go of what the frame before the last drew with when it sees that frame's work
    /// done, in the last frame's own flush, under a millisecond before Present. Drawn straight onto
    /// the swapchain, the purge reaches to the end of the last frame's submit, so those pictures go,
    /// and the home page's, which the last frame drew with, stay (Aperture back at Home after its
    /// grid: 102 resources and 21.37 MB kept became 58 and 14.46 MB). Cut at Present's start rounded
    /// up, the six pictures here mostly stayed. The half-float offscreen keeps that cut: its blit's
    /// submit can see the frame's own work done, and a cut after it purged the pictures on screen.
    /// Under the validation layer where it is installed.
    /// </summary>
    [VulkanUiFact]
    public void AfterABackAndARest_TheFirstPurgeFreesThePageLeft()
    {
        string validation = Path.Combine(Path.GetTempPath(), $"hultui-vulkan-restback-{Guid.NewGuid():N}.log");
        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["HULTUI_STARTUP"] = "1",
                ["VK_LOADER_LAYERS_ENABLE"] = "*validation*",
                ["VK_LAYER_VALIDATE_SYNC"] = "1",
                ["VK_LAYER_LOG_FILENAME"] = validation,
                ["VK_LOADER_DEBUG"] = "warn",
                ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
                ["HULTUI_VULKAN_F16"] = "0",
                ["HULTUI_VULKAN_WHITE_SCALE"] = null,
            };
            var run = RunProbe(environment, "--rest-purge-back");

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            int Images(string stage)
            {
                var m = System.Text.RegularExpressions.Regex.Match(run.Output, $@"probe: {stage} stencils \d+ images (\d+)");
                Assert.True(m.Success, $"no '{stage}' line:\n{run.Output}");
                return int.Parse(m.Groups[1].Value);
            }
            // The six pictures of the page left went at the first rest; the home page's two stayed.
            Assert.True(Images("left") - 6 == Images("rested"),
                $"{Images("left")} image textures after the Back, {Images("rested")} after the rest:\n{run.Output}");

            // Once, the rest after the Back's frame, woken by its own deadline.
            var purges = System.Text.RegularExpressions.Regex.Matches(run.Output, @"\[startup\] vulkan rest purge .*t=\s*([\d.,]+) ms");
            Assert.True(purges.Count == 1, $"{purges.Count} purges:\n{run.Output}");
            var back = System.Text.RegularExpressions.Regex.Match(run.Output, @"\[startup\] probe back .*t=\s*([\d.,]+) ms");
            Assert.True(back.Success, run.Output);
            static double Ms(string s) => double.Parse(s.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            double after = Ms(purges[0].Groups[1].Value) - Ms(back.Groups[1].Value);
            Assert.True(after is > 1450 and < 2500, $"the purge came {after:0} ms after the Back:\n{run.Output}");

            if (run.Output.Contains("\"VK_LAYER_KHRONOS_validation\" forced enabled"))
            {
                string reported = File.Exists(validation) ? File.ReadAllText(validation) : "";
                Assert.True(reported.Length == 0, "the validation layer reported:\n" +
                    (reported.Length > 4000 ? reported[..4000] : reported));
            }
        }
        finally
        {
            File.Delete(validation);
        }
    }

    /// <summary>
    /// A window that draws while minimized, then is restored and resized. On Windows a minimized
    /// Vulkan surface has no area, so the frame's swapchain went out of date and none could be
    /// built; the old one was dropped without being destroyed. Restored at the same size, the
    /// window drew 0 frames of 20 for ever, a resize failed with ErrorNativeWindowInUseKHR, and
    /// the loop retried a frame every display interval meanwhile (400 passes a second at 200 Hz).
    /// GL drew while minimized instead, every frame of an animation nobody could see. Now neither
    /// draws a minimized window, and the loop waits as if idle until the restore.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("gl")]
    [InlineData("f16-mailbox")]
    [InlineData("8-bit")]
    [InlineData("fifo")]
    public void AWindowThatDrewWhileMinimized_WaitsQuietly_AndDrawsOnceRestored(string variant)
    {
        if (!OperatingSystem.IsWindows()) return;   // the probe minimizes and resizes through user32
        var environment = new Dictionary<string, string?>
        {
            ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
            ["HULTUI_VULKAN_F16"] = null,
            ["HULTUI_VULKAN_PRESENT"] = null,
            ["HULTUI_STARTUP"] = "1",
        };
        string arguments = "--minimize";
        switch (variant)
        {
            case "gl": arguments += " --renderer=default"; break;
            case "f16-mailbox": environment["HULTUI_VULKAN_F16"] = "1"; environment["HULTUI_VULKAN_PRESENT"] = "mailbox"; break;
            case "8-bit": environment["HULTUI_VULKAN_F16"] = "0"; break;
            case "fifo": environment["HULTUI_VULKAN_PRESENT"] = "fifo"; break;
        }

        var run = RunProbe(environment, arguments);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("probe: done", run.Output);
        Assert.DoesNotContain("Exception", run.Output);
        if (variant == "gl") Assert.DoesNotContain(" vulkan device=", run.Output);
        else
        {
            Assert.Contains(" vulkan device=", run.Output);
            // The frames forced while minimized took the swapchain the window had.
            Assert.Contains("vulkan swapchain SKIPPED", run.Output);
        }
        const string halfFloat = @"vulkan swapchain \d+x\d+ x\d+ R16G16B16A16Sfloat";
        if (variant == "f16-mailbox") Assert.Matches(halfFloat, run.Output);
        if (variant == "8-bit") Assert.DoesNotMatch(halfFloat, run.Output);
        if (variant == "fifo") Assert.Contains("vulkan present mode Fifo", run.Output);

        var (minimizedPasses, minimizedFrames) = Stage(run.Output, "minimized");
        var (_, restoredFrames) = Stage(run.Output, "restored");
        var (_, resizedFrames) = Stage(run.Output, "resized");
        // The change made while minimized waits for the restore.
        Assert.True(minimizedFrames == 0, $"{minimizedFrames} frames drawn while minimized:\n{run.Output}");
        // An idle window's loop passes about 60 times a second. Retrying a frame every display
        // interval is two passes an interval: 400 at 200 Hz, 120 at 60.
        Assert.True(minimizedPasses < 100, $"{minimizedPasses} loop passes a second while minimized:\n{run.Output}");
        // A change every 33 ms: about 30 frames in the second after the restore, 15 after the resize.
        Assert.True(restoredFrames >= 10, $"{restoredFrames} frames in the second after the restore:\n{run.Output}");
        Assert.True(resizedFrames >= 5, $"{resizedFrames} frames in the half second after a resize:\n{run.Output}");
    }

    /// <summary>
    /// A video keeps playing in a minimized window, which is not drawn. The UI thread is mpv's
    /// render thread, so mpv waited 200 ms for each frame to be taken and then dropped it, and a
    /// player opened while minimized never loaded, its render context being made by a draw: in
    /// Reel the next file in the folder stayed silent until the restore. The window now takes
    /// the frames without drawing them, and lets a new player set up as a draw would.
    /// </summary>
    [VulkanVideoUiTheory]
    [InlineData("gl")]
    [InlineData("f16-mailbox")]
    [InlineData("8-bit")]
    public void AVideoInAMinimizedWindow_KeepsPlaying_AndANewOneLoads(string variant)
    {
        // Ten seconds at 30 fps: longer than the probe runs.
        string clip = HultUI.Media.Testing.TestClip.WriteTempY4m(160, 90, fps: 30, frames: 300);
        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["HULTUI_VULKAN_FIXED_EXTENT"] = null,
                ["HULTUI_VULKAN_F16"] = null,
                ["HULTUI_VULKAN_PRESENT"] = null,
            };
            string arguments = $"--minimized-video \"--clip={clip}\"";
            switch (variant)
            {
                case "gl": arguments += " --renderer=default"; break;
                case "f16-mailbox": environment["HULTUI_VULKAN_F16"] = "1"; environment["HULTUI_VULKAN_PRESENT"] = "mailbox"; break;
                case "8-bit": environment["HULTUI_VULKAN_F16"] = "0"; break;
            }

            var run = RunVideoProbe(environment, arguments);

            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: done", run.Output);
            Assert.DoesNotContain("Exception", run.Output);
            if (variant == "gl") Assert.DoesNotContain(" vulkan device=", run.Output);

            var minimized = System.Text.RegularExpressions.Regex.Match(run.Output,
                @"probe: minimized 1\.5 s, (\d+) frames dropped, played ([\d.]+) s");
            Assert.True(minimized.Success, run.Output);
            int dropped = int.Parse(minimized.Groups[1].Value);
            double played = double.Parse(minimized.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            // Unserved, mpv dropped 42 of the 45 frames here; served, none.
            Assert.True(dropped <= 1, $"mpv dropped {dropped} frames while minimized:\n{run.Output}");
            Assert.True(played >= 1.2, $"the video played {played:0.00} s of 1.5 while minimized:\n{run.Output}");

            var opened = System.Text.RegularExpressions.Regex.Match(run.Output,
                @"probe: opened while minimized, at (-?[\d.]+) s, still minimized (\w+)");
            Assert.True(opened.Success, run.Output);
            Assert.Equal("True", opened.Groups[2].Value);
            double reached = double.Parse(opened.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            // Unserved, it never loaded (-1); served, 1.33 s.
            Assert.True(reached >= 0.5, $"a player opened while minimized reached {reached:0.00} s in 1.5:\n{run.Output}");

            var restored = System.Text.RegularExpressions.Regex.Match(run.Output, @"probe: restored, (\d+) frames in 1 s");
            Assert.True(restored.Success, run.Output);
            Assert.True(int.Parse(restored.Groups[1].Value) >= 10, $"few frames after the restore:\n{run.Output}");
        }
        finally
        {
            File.Delete(clip);
        }
    }

    private static (int PassesPerSecond, int Frames) Stage(string output, string stage)
    {
        var match = System.Text.RegularExpressions.Regex.Match(output, $@"probe: {stage} (\d+) passes/s, (\d+) frames");
        Assert.True(match.Success, $"no '{stage}' line:\n{output}");
        return (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
    }

    /// <summary>
    /// A driver that cannot give a device here, as in a remote session, a VM or a filtered loader.
    /// SDL creates the Vulkan window without complaint, and the renderer then fails to start.
    /// </summary>
    [VulkanUiFact]
    public void WithADriverButNoUsableGpu_AnAppThatAskedForVulkanGetsGL()
    {
        var run = RunProbe(NoUsableGpu);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("The Vulkan renderer could not start", run.Output);
        AssertOnGL(run.Output);
    }

    /// <summary>No Vulkan driver at all. SDL refuses the Vulkan window itself.</summary>
    [VulkanUiFact]
    public void WithNoVulkanDriver_AnAppThatAskedForVulkanGetsGL()
    {
        string nowhere = Path.Combine(Path.GetTempPath(), "hultui-no-such-vulkan-driver.json");
        var run = RunProbe(new() { ["VK_DRIVER_FILES"] = nowhere, ["VK_ICD_FILENAMES"] = nowhere });

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("Vulkan window creation failed", run.Output);
        AssertOnGL(run.Output);
    }

    /// <summary>
    /// <c>HULTUI_RENDERER=vulkan</c> is how the design docs test the renderer, so a failure then
    /// is the answer, not a reason to hand back GL: a silent fallback would make every such run
    /// a false negative.
    /// </summary>
    [VulkanUiFact]
    public void WhenTheEnvironmentAskedForVulkan_AFailureIsNotHiddenByAFallback()
    {
        var run = RunProbe(new(NoUsableGpu) { ["HULTUI_RENDERER"] = "vulkan" });

        Assert.True(run.ExitCode != 0, "the probe exited cleanly:\n" + run.Output);
        Assert.Contains("no Vulkan physical device", run.Output);
        Assert.DoesNotContain("falling back to OpenGL", run.Output);
        Assert.DoesNotContain("probe: done", run.Output);
    }

    private static void AssertOnGL(string output)
    {
        Assert.Contains("probe: done", output);
        Assert.DoesNotContain(" vulkan device=", output);
        Assert.Contains("gfx: video=", output);
        Assert.Contains(" renderer=", output);   // the GL description names the GL renderer
    }

    /// <summary>
    /// <c>Window.SaveFrame</c> on each path a frame takes to the screen: GL's back buffer, an 8-bit
    /// swapchain and an scRGB one read back by the host, and the scRGB offscreen read by Skia.
    /// Every one has to come out as the frame looks, and the right way up: red top left, green
    /// bottom left, blue on the right.
    /// </summary>
    [VulkanUiTheory]
    [InlineData("gl")]
    [InlineData("vulkan-8bit")]
    [InlineData("vulkan-scrgb-offscreen")]
    [InlineData("vulkan-scrgb-scaled-space")]
    public void SaveFrame_WritesTheFrameAsItLooks_OnEveryPath(string path)
    {
        Dictionary<string, string?> environment = path switch
        {
            "gl" => new() { ["HULTUI_RENDERER"] = "gl" },
            "vulkan-8bit" => new() { ["HULTUI_VULKAN_F16"] = "0" },
            "vulkan-scrgb-offscreen" => new() { ["HULTUI_VULKAN_F16"] = "1", ["HULTUI_VULKAN_WHITE_SCALE"] = "3" },
            _ => new()
            {
                ["HULTUI_VULKAN_F16"] = "1", ["HULTUI_VULKAN_WHITE_SCALE"] = "3", ["HULTUI_VULKAN_SCALED_SPACE"] = "1",
            },
        };
        string png = Path.Combine(Path.GetTempPath(), $"hultui-save-frame-{Guid.NewGuid():N}.png");
        try
        {
            var run = RunProbe(environment, $"--save-frame=\"{png}\"");
            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Contains("probe: frame saved", run.Output);
            if (path != "gl") Assert.Contains(" vulkan device=", run.Output);

            using var frame = SkiaSharp.SKBitmap.Decode(png);
            Assert.NotNull(frame);
            var topLeft = frame.GetPixel(frame.Width / 4, frame.Height / 4);
            var right = frame.GetPixel(frame.Width * 3 / 4, frame.Height / 2);
            var bottomLeft = frame.GetPixel(frame.Width / 4, frame.Height * 3 / 4);
            Assert.True(topLeft is { Red: > 200, Green: < 60, Blue: < 60 }, $"top left was {topLeft}, expected red\n{run.Output}");
            Assert.True(right is { Red: < 60, Green: < 60, Blue: > 200 }, $"right half was {right}, expected blue\n{run.Output}");
            Assert.True(bottomLeft is { Red: < 60, Green: > 200, Blue: < 60 }, $"bottom left was {bottomLeft}, expected green\n{run.Output}");
        }
        finally
        {
            File.Delete(png);
        }
    }

    /// <summary>
    /// Every swapchain the run built has the images <c>VulkanSwapchainChoice.ImageCount</c> asks
    /// for, read from the start-up trace: on Windows the surface's minimum (never fewer than two)
    /// for the 8-bit swapchain under MAILBOX at the window's size, and one more than the minimum
    /// for the half-float one, for FIFO and IMMEDIATE, for the swapchain a drag over-allocates and
    /// everywhere off Windows (plan 17 round 18, question 74). The driver may make more than it was
    /// asked for, so a surface that answers with more fails here rather than being taken on trust.
    /// </summary>
    private static void AssertImageCounts(string output)
    {
        var mode = System.Text.RegularExpressions.Regex.Match(output, @"vulkan present mode (\w+)");
        Assert.True(mode.Success, output);
        bool mailbox = mode.Groups[1].Value == "Mailbox";
        var builds = System.Text.RegularExpressions.Regex.Matches(output,
            @"vulkan swapchain \d+x\d+ x(\d+) (\w+)/\S+( \(allocated \d+x\d+, one-to-one\))? \(surface (\d+)\.\.(\d+)\)");
        Assert.True(builds.Count > 0, "no swapchain line:\n" + output);
        foreach (System.Text.RegularExpressions.Match build in builds)
        {
            int images = int.Parse(build.Groups[1].Value);
            bool halfFloat = build.Groups[2].Value == "R16G16B16A16Sfloat";
            bool oneToOne = build.Groups[3].Success;
            int min = int.Parse(build.Groups[4].Value), max = int.Parse(build.Groups[5].Value);
            int wanted = OperatingSystem.IsWindows() && !halfFloat && mailbox && !oneToOne ? Math.Max(min, 2) : min + 1;
            if (max > 0) wanted = Math.Min(wanted, max);
            Assert.True(images == wanted, $"{build.Value}: {images} images, expected {wanted}\n{output}");
        }
    }

    /// <summary>
    /// Runs the probe with <paramref name="environment"/> on top of this process's, minus the
    /// variables that would change what is being tested. A null value removes one.
    /// </summary>
    internal static (int ExitCode, string Output) RunProbe(Dictionary<string, string?> environment, string arguments = "")
    {
        var start = new ProcessStartInfo(SamplePath.VulkanProbe(), arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // An app's request may fall back only when HULTUI_RENDERER has not asked.
        foreach (var name in new[] { "HULTUI_RENDERER", "HULTUI_VULKAN_CAPTURE", "HULTUI_VULKAN_CAPTURE_FRAME", "HULTUI_STARTUP",
                     "VK_LOADER_VENDOR_ID_FILTER", "VK_DRIVER_FILES", "VK_ICD_FILENAMES", "SDL_OPENGL_LIBRARY" })
            start.Environment.Remove(name);
        start.Environment["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"] = "0";   // do not take the foreground
        foreach (var (name, value) in environment)
        {
            if (value is null) start.Environment.Remove(name);
            else start.Environment[name] = value;
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("the probe did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("the probe did not exit within 60 s");
        }
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private static (int Width, int Height, byte[] Pixels) ReadPpm(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        int at = 0;
        string Token()
        {
            while (char.IsWhiteSpace((char)file[at])) at++;
            int from = at;
            while (!char.IsWhiteSpace((char)file[at])) at++;
            return System.Text.Encoding.ASCII.GetString(file, from, at - from);
        }
        Assert.Equal("P6", Token());
        int width = int.Parse(Token()), height = int.Parse(Token());
        Assert.Equal("255", Token());
        at++;   // the single whitespace byte before the pixels
        return (width, height, file[at..]);
    }

    private static (byte R, byte G, byte B) Pixel(byte[] pixels, int width, int x, int y)
    {
        int i = (y * width + x) * 3;
        return (pixels[i], pixels[i + 1], pixels[i + 2]);
    }
}
