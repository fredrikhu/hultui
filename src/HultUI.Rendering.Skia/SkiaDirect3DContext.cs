using System.Runtime.InteropServices;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>Skia on a host's Direct3D 12 device. Windows only.</summary>
/// <remarks>Direct3D 12 allows submitting from every thread, so <see cref="SkiaCardContext.Prepare"/> on another needs no
/// <see cref="SkiaCardContext.Serve"/>.</remarks>
public sealed class SkiaDirect3DContext : SkiaCardContext
{
    private readonly nint _device;
    private readonly Direct3D12DeviceForSkia _forSkia;
    private readonly GRD3DBackendContext _backend;

    /// <param name="device">The host's <c>ID3D12Device</c>.</param>
    /// <param name="adapter">The card it is on, an <c>IDXGIAdapter1</c>.</param>
    /// <param name="queue">The direct <c>ID3D12CommandQueue</c> the host draws with.</param>
    /// <exception cref="InvalidOperationException">Skia cannot draw there.</exception>
    public SkiaDirect3DContext(nint device, nint adapter, nint queue)
    {
        if (device == 0 || adapter == 0 || queue == 0)
            throw new InvalidOperationException("The host gave no Direct3D 12 device, card or queue.");
        _device = device;
        _forSkia = new Direct3D12DeviceForSkia(device);
        _backend = new GRD3DBackendContext { Device = _forSkia.Pointer, Adapter = adapter, Queue = queue };
        Skia = GRContext.CreateDirect3D(_backend, Options)
            ?? throw new InvalidOperationException("Skia cannot draw on this Direct3D 12 device.");
    }

    internal override GRContext Skia { get; }

    internal override int Pipelines => _forSkia.Pipelines;

    /// <summary>One texture, which Skia paints into and the host reads.</summary>
    private sealed class Target(SKSurface surface, GRBackendTexture backend, SkiaCardTexture texture) : SkiaCardTarget
    {
        public override SKSurface Surface => surface;
        public override SkiaCardTexture Texture => texture;

        // Skia holds the texture itself until the card has done what was asked of it.
        public override void Drop(Action<SkiaCardTexture> letGo)
        {
            surface.Dispose();
            backend.Dispose();
            letGo(texture);
        }
    }

    internal override SkiaCardTarget NewTarget(int width, int height)
    {
        nint made = Direct3D12.CreateSharedTarget(_device, width, height);
        var backend = new GRBackendTexture(width, height, new GRD3DTextureResourceInfo
        {
            Resource = made,
            ResourceState = 0,   // common
            Format = Direct3D12.Rgba8,
            SampleCount = 1,
            LevelCount = 1,
        });
        if (SKSurface.Create(Skia, backend, GRSurfaceOrigin.TopLeft, 1, SKColorType.Rgba8888) is { } surface)
            return new Target(surface, backend, new SkiaCardTexture((ulong)made, width, height, () => Marshal.Release(made)));
        backend.Dispose();
        Marshal.Release(made);
        throw new InvalidOperationException($"Skia cannot paint into a Direct3D 12 texture of {width}x{height} pixels.");
    }

    private protected override void DisposeDevice()
    {
        _backend.Dispose();
        _forSkia.Dispose();
    }
}
