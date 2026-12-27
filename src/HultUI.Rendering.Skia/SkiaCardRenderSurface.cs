using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Draws on the graphics card into a texture that a host shows: a game engine, with the engine's own device and queue, so
/// no pixel passes through the processor.
///
/// <para>The host copies <see cref="Texture"/> after each <see cref="Present"/> in work it submits to the same queue
/// later. Nothing has to be waited for. With Direct3D 12 no state has to be agreed on, since the texture has "simultaneous
/// access"; with Vulkan its layout is TRANSFER_SRC_OPTIMAL after a Present, and has to be so again at the next.</para>
/// </summary>
/// <remarks>A texture of its own, and not one of the host's: with Direct3D 12 Skia asks for a view of what it paints into
/// without naming a format, and an engine makes its textures typeless. Godot 4.8 lost its device that way
/// (spikes/GodotHello/README.md).</remarks>
public sealed class SkiaCardRenderSurface : IRenderSurface, ISkiaFrameCapture
{
    /// <summary>The texture's sides are whole multiples of this, so a surface that grows a little in every frame gets a
    /// new texture only now and then.</summary>
    private const int Step = 256;

    private readonly SkiaCardContext _context;
    private readonly SkiaTextServices _text;
    private readonly bool _ownsText;
    private readonly Action<SkiaCardTexture> _letGo;
    private readonly SkiaRenderContext _renderContext = new();
    private SkiaCardTarget? _target;
    private bool _disposed;

    /// <param name="context">The device, shared by every surface on it. The caller keeps it and disposes it, after its
    /// surfaces.</param>
    /// <param name="letGo">Takes a texture this surface is done with, when it needs a larger one or is disposed. The
    /// host disposes it once the card has finished the host's own work that reads it: only the host knows when that
    /// is.</param>
    /// <param name="text">As for <see cref="SkiaRasterRenderSurface"/>: text services to share, which stay the
    /// caller's. Null builds some, which the surface disposes with itself.</param>
    public SkiaCardRenderSurface(SkiaCardContext context, Action<SkiaCardTexture> letGo, SkiaTextServices? text = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(letGo);
        _context = context;
        _letGo = letGo;
        _ownsText = text is null;
        _text = text ?? new SkiaTextServices();
        _renderContext.SetPipeline(_text.Pipeline);
        _renderContext.SetCard(context);
    }

    public IRenderContext RenderContext => _renderContext;
    public IMeasureContext MeasureContext => _text.MeasureContext;

    /// <summary>The picture's size in pixels: the top left part of <see cref="Texture"/>.</summary>
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    /// <summary>What holds the picture, of its size or larger; null before the first <see cref="Resize"/>. Another one
    /// after a Resize that needed it.</summary>
    public SkiaCardTexture? Texture => _target?.Texture;

    public void Resize(int widthPx, int heightPx, float scaleFactor)
    {
        if (widthPx <= 0 || heightPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthPx), $"Surface size must be positive ({widthPx}x{heightPx}).");
        // The scale is the frame's (BeginFrame), and no pixel depends on it before.
        if (widthPx == PixelWidth && heightPx == PixelHeight) return;

        int width = RoundUp(widthPx), height = RoundUp(heightPx);
        // Kept while the picture fits and fills a quarter of it: a game that leaves full screen gets the memory back.
        bool fits = Texture is { } now && width <= now.Width && height <= now.Height
            && 4L * width * height >= (long)now.Width * now.Height;
        if (!fits)
        {
            // Made before the old one goes: when the card has no room, the surface is as it was.
            var made = _context.NewTarget(width, height);
            DropTarget();
            _target = made;
        }
        PixelWidth = widthPx;
        PixelHeight = heightPx;

        // Skia keeps the clip from frame to frame, and the render context goes back to it as each begins. In pixels:
        // the frame's scale comes after it.
        var canvas = _target!.Surface.Canvas;
        canvas.RestoreToCount(1);
        canvas.Save();
        canvas.ResetMatrix();
        canvas.ClipRect(SKRect.Create(widthPx, heightPx));
        _renderContext.SetCanvas(canvas, canvas.SaveCount);
    }

    private static int RoundUp(int length) => (length + Step - 1) / Step * Step;

    private void DropTarget()
    {
        if (_target is not { } old) return;
        // What was painted and not presented goes with it, but Skia still holds it, for an image that will be gone.
        _context.Skia.Flush(submit: true, synchronous: false);
        _target = null;
        old.Drop();
        _letGo(old.Texture);
    }

    /// <summary>Has Skia work out what was drawn, which makes the shaders it needs, and submit it or not. The canvas has a
    /// Flush too, and that one always submits.</summary>
    internal void Flush(bool submit) => _context.Skia.Flush(submit, synchronous: false);

    /// <summary>Submits the frame. Once more without one between, the same picture is handed over again.</summary>
    public void Present()
    {
        Flush(submit: true);
        _target?.HandOver(PixelWidth, PixelHeight);
    }

    /// <inheritdoc />
    public SKImage PresentCapturing()
    {
        Present();
        return _target is { } target
            ? SkiaFrameCapture.Copy(target.Surface, PixelWidth, PixelHeight)
            : throw new InvalidOperationException("Surface not initialized: call Resize first.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _renderContext.Dispose();
        DropTarget();
        if (_ownsText) _text.Dispose();
    }
}
