using HultUI.Core.Events;
using HultUI.Core.Rendering;

namespace HultUI;

// What the window does when its graphics are lost (docs/THREADING.md, When the graphics driver
// restarts): the driver restarted or was updated, or the GPU hung and was reset. The platform window
// finds it (IPlatformWindow.GraphicsLost) and makes new graphics; this tells the sources that drew on
// the old ones, decides when to try, and draws the window again.
public sealed partial class Window
{
    // How long to wait before each further try, in ms; the last one repeats. A reset GPU is back at
    // once or within a second. A driver being installed is gone for some ten seconds, and then each
    // try costs a driver load on the UI thread, which still answers input meanwhile.
    private static readonly int[] GraphicsRetryMs = [100, 250, 500, 1000, 2000, 5000];

    /// <summary>Tries since the graphics were lost; they count on until the new ones have lasted
    /// <see cref="GraphicsSettledMs"/>, so a GPU that is lost again with every frame is not remade
    /// at the display's rate.</summary>
    private int _graphicsTries;

    private const int GraphicsSettledMs = 5000;

    /// <summary>When the next try is due, on the platform's clock; 0 when none waits.</summary>
    private long _graphicsRetryAt;

    private long _graphicsRestoredAt;

    /// <summary>The sources have been told, and the platform has nothing of the old graphics to draw
    /// on: nothing may be asked of the surface until there are new ones.</summary>
    private bool _graphicsReleased;

    /// <summary>The graphics are lost and the next try is not due: nothing can be drawn, and the frame
    /// loop waits for the try rather than for the next frame.</summary>
    internal bool WaitsForGraphics =>
        _graphicsRetryAt != 0 && Application.Platform.TimeProvider.GetTimestamp() < _graphicsRetryAt;

    /// <summary>
    /// Makes this window lose its graphics as a restart of the graphics driver would, to try what an
    /// app does then, its own GPU content above all (<see cref="IGpuImageSource"/>,
    /// <see cref="IGpuFrameRenderer"/>). The next frames find the loss, tell every source in the
    /// window, make new graphics and draw everything again. Nothing outside the window notices. A
    /// window drawn without a GPU ignores it, but for a headless one, which goes through the same steps.
    /// UI thread.
    /// <para>Without changing the app: <c>HULTUI_INPUT_SCRIPT=lose-graphics@3000</c>.</para>
    /// </summary>
    public void SimulateGraphicsLoss()
    {
        PlatformWindow.SimulateGraphicsLoss();
        _root?.MarkPaintDirty();
    }

    /// <summary>Whether the window can be drawn now, making new graphics first if its own were lost.
    /// Inside a frame, before its drawing.</summary>
    private bool GraphicsReady()
    {
        if (!PlatformWindow.GraphicsLost) return true;
        if (WaitsForGraphics) return false;

        long now = Application.Platform.TimeProvider.GetTimestamp();
        long ms = Application.Platform.TimeProvider.TimestampFrequency / 1000;
        if (!_graphicsReleased)
        {
            if (_graphicsRestoredAt == 0 || now - _graphicsRestoredAt > GraphicsSettledMs * ms) _graphicsTries = 0;
            else if (_graphicsTries > 1 && _graphicsRetryAt == 0)
            {
                // Lost again as soon as it was made: as if the try had failed.
                _graphicsRetryAt = now + RetryDelayMs() * ms;
                return false;
            }
            ReleaseLostGraphics();
        }

        _graphicsTries++;
        if (!PlatformWindow.TryRestoreGraphics())
        {
            _graphicsRetryAt = now + RetryDelayMs() * ms;
            return false;
        }
        _graphicsRetryAt = 0;
        _graphicsReleased = false;
        _graphicsRestoredAt = now;
        return true;
    }

    private int RetryDelayMs() => GraphicsRetryMs[Math.Clamp(_graphicsTries - 1, 0, GraphicsRetryMs.Length - 1)];

    /// <summary>Tells the GPU image sources that drew on this window's surface that what they made
    /// there is gone (<see cref="IGpuImageSource.GraphicsLost"/>): those in its trees, and every
    /// <see cref="GpuFrameSink"/> wherever it is.</summary>
    private void ReleaseLostGraphics()
    {
        _graphicsReleased = true;
        if (PlatformWindow.Surface is not IExternalGLSurface surface) return;
        var sources = new List<IGpuImageSource>();
        if (_root is not null) CollectGpuSources(_root, sources);
        for (int i = 0; i < _overlays.Count; i++) CollectGpuSources(_overlays[i].Content, sources);
        GpuFrameSink.CollectDrawnOn(surface, sources);
        if (sources.Count == 0) return;

        PlatformWindow.MakeCurrent();
        foreach (var source in sources)
            UnhandledExceptions.Call(() => source.GraphicsLost(surface), UnhandledExceptionSource.Draw);
    }
}
