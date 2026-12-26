using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Draws on the graphics card into a Direct3D 12 texture that a host shows: a game engine, with the engine's own device
/// and queue, so no pixel passes through the processor.
///
/// <para>The host copies <see cref="Texture"/> after each <see cref="Present"/>, or samples it, in work it submits to
/// the same queue later. Nothing has to be waited for, and no state agreed on: the texture has "simultaneous access".
/// Its colours are premultiplied sRGB, red first.</para>
/// </summary>
/// <remarks>A texture of its own, and not one of the host's: Skia asks for a view of what it paints into without naming
/// a format, and an engine makes its textures typeless. Godot 4.8 lost its device that way
/// (spikes/GodotHello/README.md).</remarks>
public sealed class SkiaDirect3DRenderSurface : IRenderSurface, ISkiaFrameCapture
{
    /// <summary>The texture's sides are whole multiples of this, so a surface that grows a little in every frame gets a
    /// new texture only now and then.</summary>
    private const int Step = 256;

    private readonly SkiaDirect3DContext _context;
    private readonly SkiaTextServices _text;
    private readonly bool _ownsText;
    private readonly Action<nint> _letGo;
    private readonly SkiaRenderContext _renderContext = new();
    private GRBackendTexture? _backend;
    private SKSurface? _surface;
    private bool _disposed;

    /// <param name="context">The device, shared by every surface on it. The caller keeps it and disposes it, after its
    /// surfaces.</param>
    /// <param name="letGo">Takes a texture this surface is done with, when it needs a larger one or is disposed. The
    /// host releases it (<see cref="System.Runtime.InteropServices.Marshal.Release"/>) once the card has finished the
    /// host's own work that reads it: only the host knows when that is.</param>
    /// <param name="text">As for <see cref="SkiaRasterRenderSurface"/>: text services to share, which stay the
    /// caller's. Null builds some, which the surface disposes with itself.</param>
    public SkiaDirect3DRenderSurface(SkiaDirect3DContext context, Action<nint> letGo, SkiaTextServices? text = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(letGo);
        _context = context;
        _letGo = letGo;
        _ownsText = text is null;
        _text = text ?? new SkiaTextServices();
        _renderContext.SetPipeline(_text.Pipeline);
        _renderContext.SetDirect3D(context);
    }

    public IRenderContext RenderContext => _renderContext;
    public IMeasureContext MeasureContext => _text.MeasureContext;

    /// <summary>The picture's size in pixels: the top left part of <see cref="Texture"/>.</summary>
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    /// <summary>The <c>ID3D12Resource</c> that holds the picture; 0 before the first <see cref="Resize"/>. Another one
    /// after a Resize that needed it.</summary>
    public nint Texture { get; private set; }

    /// <summary>The texture's own size, which is the picture's or larger.</summary>
    public int TextureWidth { get; private set; }
    public int TextureHeight { get; private set; }

    public void Resize(int widthPx, int heightPx, float scaleFactor)
    {
        if (widthPx <= 0 || heightPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthPx), $"Surface size must be positive ({widthPx}x{heightPx}).");
        // The scale is the frame's (BeginFrame), and no pixel depends on it before.
        if (widthPx == PixelWidth && heightPx == PixelHeight) return;

        int width = RoundUp(widthPx), height = RoundUp(heightPx);
        // Kept while the picture fits and fills a quarter of it: a game that leaves full screen gets the memory back.
        bool fits = width <= TextureWidth && height <= TextureHeight
            && 4L * width * height >= (long)TextureWidth * TextureHeight;
        if (!fits) MakeTexture(width, height);
        PixelWidth = widthPx;
        PixelHeight = heightPx;

        // Skia keeps the clip from frame to frame, and the render context goes back to it as each begins. In pixels:
        // the frame's scale comes after it.
        var canvas = _surface!.Canvas;
        canvas.RestoreToCount(1);
        canvas.Save();
        canvas.ResetMatrix();
        canvas.ClipRect(SKRect.Create(widthPx, heightPx));
        _renderContext.SetCanvas(canvas, canvas.SaveCount);
    }

    private static int RoundUp(int length) => (length + Step - 1) / Step * Step;

    private void MakeTexture(int width, int height)
    {
        // Made before the old one goes: when the card has no room, the surface is as it was.
        nint made = Direct3D12.CreateSharedTarget(_context.Device, width, height);
        var backend = new GRBackendTexture(width, height, new GRD3DTextureResourceInfo
        {
            Resource = made,
            ResourceState = 0,   // common
            Format = Direct3D12.Rgba8,
            SampleCount = 1,
            LevelCount = 1,
        });
        var surface = SKSurface.Create(_context.Skia, backend, GRSurfaceOrigin.TopLeft, 1, SKColorType.Rgba8888);
        if (surface is null)
        {
            backend.Dispose();
            System.Runtime.InteropServices.Marshal.Release(made);
            throw new InvalidOperationException($"Skia cannot paint into a Direct3D 12 texture of {width}x{height} pixels.");
        }
        DropTexture();
        (_backend, _surface, Texture, TextureWidth, TextureHeight) = (backend, surface, made, width, height);
    }

    // Skia holds the texture itself until the card has done what was asked of it.
    private void DropTexture()
    {
        if (_surface is null) return;
        _surface.Dispose();
        _backend!.Dispose();
        nint old = Texture;
        (_surface, _backend, Texture, TextureWidth, TextureHeight) = (null, null, 0, 0, 0);
        _letGo(old);
    }

    public void Present()
    {
        if (_surface is null) return;
        _surface.Canvas.Flush();
        _context.Skia.Flush(submit: true, synchronous: false);
    }

    /// <inheritdoc />
    public SKImage PresentCapturing()
    {
        Present();
        return _surface is { } surface
            ? SkiaFrameCapture.Copy(surface, PixelWidth, PixelHeight)
            : throw new InvalidOperationException("Surface not initialized: call Resize first.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _renderContext.Dispose();
        // What was painted and not presented goes with it: what Skia has not submitted, nothing will read.
        _context.Skia.Flush(submit: true, synchronous: false);
        DropTexture();
        if (_ownsText) _text.Dispose();
    }
}
