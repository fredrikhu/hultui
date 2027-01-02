using HultUI.Core.Rendering;
using HultUI.Headless.Recording;

namespace HultUI.Headless;

/// <summary>Opt-in behaviour for a <see cref="HeadlessSession"/>.</summary>
public sealed class HeadlessOptions
{
    /// <summary>
    /// Captures every drawing call into <see cref="HeadlessWindow.RenderLog"/>
    /// for display-list snapshot testing. Rendering still happens normally, so
    /// pixel capture keeps working.
    /// </summary>
    public bool RecordDrawCalls { get; set; }

    /// <summary>For HultUI's own tests: what the recorded calls are drawn through on the way to the pixels.
    /// Requires <see cref="RecordDrawCalls"/>.</summary>
    internal Func<IRenderContext, IRenderContext>? DrawThrough { get; set; }

    /// <summary>
    /// Replaces real font measurement. Set to a
    /// <see cref="FixedMetricsMeasureContext"/> when snapshot baselines must
    /// match across operating systems — see that type for the trade-off.
    /// Requires <see cref="RecordDrawCalls"/>.
    /// </summary>
    public IMeasureContext? MeasureContextOverride { get; set; }

    /// <summary>
    /// Draws every piece of text in the fonts bundled with this assembly (DejaVu Sans in four
    /// styles and DejaVu Sans Mono, whatever family a style names), as glyph outlines through Skia's own path
    /// rasteriser, and never falls back to an installed font. A frame then comes out the same on
    /// Windows and Linux — the configuration <see cref="GoldenImage.Match(HeadlessWindow, string, GoldenTolerance?, string)"/> baselines are captured in.
    /// Text measures in the same fonts, so layout is the same too. A character the fonts lack
    /// (CJK, emoji) draws as the missing-glyph box.
    /// </summary>
    public bool PinnedText { get; set; }

    /// <summary>
    /// Paints every frame into a Skia picture that is thrown away, rasterizing nothing (see
    /// <see cref="Rendering.Skia.SkiaRasterRenderSurface.RecordOnly"/>): render times are then
    /// what painting costs the CPU of a GPU window, not CPU rasterization. For comparing frame
    /// costs with toolkits that paint into a scene or display list. The windows have no pixels:
    /// <see cref="HeadlessWindow.CapturePixels"/> and golden images do not work.
    /// </summary>
    public bool RecordOnly { get; set; }

    /// <summary>
    /// Simulated monitors, for testing and screenshotting multi-monitor behaviour on a machine
    /// with one screen (or none). With any, the session has a desktop:
    /// <c>Application.Monitors</c> lists them, <c>Window.Placement</c> and
    /// <c>Window.MoveToMonitor</c> move and resize the window's surface onto them, maximized
    /// fills a monitor's work area and full screen its bounds, and
    /// <see cref="HeadlessSession.SetMonitors"/> plugs and unplugs them. Bounds are in pixels,
    /// as on Windows; <see cref="HeadlessMonitors"/> builds common desks. Without any (the
    /// default), placement is only recorded, as before.
    /// </summary>
    public IReadOnlyList<Core.Platform.MonitorInfo>? Monitors { get; set; }

    /// <summary>
    /// Windows that behave like HultUI's windows on Windows — invisible resize borders, posted
    /// maximize and restore, window-moved events: see <see cref="HeadlessWindowsFrame"/>. Takes
    /// effect with <see cref="Monitors"/>. Null (the default) keeps the plain desktop above.
    /// </summary>
    public HeadlessWindowsFrame? WindowsFrame { get; set; }

    /// <summary>
    /// The desktop's light or dark preference the session starts with; NoPreference by default.
    /// <see cref="HeadlessSession.SetColorScheme"/> changes it.
    /// </summary>
    public Core.Platform.ColorScheme ColorScheme { get; set; }

    /// <summary>
    /// Whether the desktop asks for less motion when the session starts; it does not by default.
    /// <see cref="HeadlessSession.SetReducedMotion"/> changes it.
    /// </summary>
    public bool ReducedMotion { get; set; }

    /// <summary>
    /// The contrast the desktop asks for when the session starts; the usual one by default.
    /// <see cref="HeadlessSession.SetContrast"/> changes it.
    /// </summary>
    public Core.Platform.ContrastPreference Contrast { get; set; }

    /// <summary>
    /// The desktop's text size when the session starts, 1 by default. A window opens as much
    /// larger, as a real one does, so it starts with the layout size asked for (and no larger than
    /// the simulated monitor's work area, when there are <see cref="Monitors"/>).
    /// <see cref="HeadlessSession.SetTextScale"/> changes it.
    /// </summary>
    public float TextScale { get; set; } = 1f;

    /// <summary>
    /// Recording enabled with cross-platform deterministic text measurement:
    /// the configuration for snapshot baselines committed to a repo that CI
    /// runs on a different OS.
    /// </summary>
    public static HeadlessOptions DeterministicRecording() => new()
    {
        RecordDrawCalls = true,
        MeasureContextOverride = new FixedMetricsMeasureContext(),
    };

    /// <summary>
    /// Pixels that match across operating systems: the configuration for golden images
    /// (<see cref="GoldenImage.Match(HeadlessWindow, string, GoldenTolerance?, string)"/>) committed to a repo that CI renders on another OS.
    /// </summary>
    public static HeadlessOptions Golden() => new() { PinnedText = true };
}
