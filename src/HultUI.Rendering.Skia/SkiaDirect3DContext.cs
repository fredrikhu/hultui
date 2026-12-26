using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Skia on a Direct3D 12 device that someone else owns, a game engine's: what the
/// <see cref="SkiaDirect3DRenderSurface"/>s on that device share. Shaders, glyphs and pictures are on the card once,
/// however many surfaces draw with them.
/// </summary>
/// <remarks>For one thread at a time, as Skia's contexts are, and the host's queue stays the host's: what Skia submits
/// lands between the host's own submissions. Windows only.</remarks>
public sealed class SkiaDirect3DContext : IDisposable
{
    /// <summary>What no frame has drawn with for this long leaves the card. A menu closed and opened again finds its
    /// pictures there; a game gets the memory of one it left back.</summary>
    internal static readonly TimeSpan Unused = TimeSpan.FromSeconds(10);

    private static readonly long TidyTicks = Stopwatch.Frequency;

    private readonly Direct3D12DeviceForSkia _forSkia;
    private readonly GRD3DBackendContext _backend;
    private readonly DisposedImagePurge _disposedImages = new(SkiaImageSource.DrawnDisposals);
    private readonly Dictionary<SkiaImageSource, KeptPicture> _pictures = new(ReferenceEqualityComparer.Instance);
    private long _tidied = Stopwatch.GetTimestamp();

    private sealed class KeptPicture(SKImage of, SKImage? texture)
    {
        public readonly SKImage Of = of;
        /// <summary>Null for one the card has no texture large enough for: Skia draws that in pieces, from the image.</summary>
        public readonly SKImage? Texture = texture;
        public long Drawn;
    }

    /// <param name="device">The host's <c>ID3D12Device</c>.</param>
    /// <param name="adapter">The card it is on, an <c>IDXGIAdapter1</c>.</param>
    /// <param name="queue">The direct <c>ID3D12CommandQueue</c> the host draws with.</param>
    /// <exception cref="InvalidOperationException">Skia cannot draw there.</exception>
    public SkiaDirect3DContext(nint device, nint adapter, nint queue)
    {
        if (device == 0 || adapter == 0 || queue == 0)
            throw new InvalidOperationException("The host gave no Direct3D 12 device, card or queue.");
        Device = device;
        _forSkia = new Direct3D12DeviceForSkia(device);
        _backend = new GRD3DBackendContext { Device = _forSkia.Pointer, Adapter = adapter, Queue = queue };
        // Without stencil buffers. Skia gives one a sample quality that its targets do not have, which Direct3D 12 does
        // not allow, and at the first draw that wants one it makes every pipeline it has a second time, with a stencil:
        // about 100 ms. Masks do the same work.
        Skia = GRContext.CreateDirect3D(_backend, new GRContextOptions { AvoidStencilBuffers = true })
            ?? throw new InvalidOperationException("Skia cannot draw on this Direct3D 12 device.");
    }

    internal nint Device { get; }

    /// <summary>How many graphics pipelines Skia has made on this device.</summary>
    internal int Pipelines => _forSkia.Pipelines;

    internal GRContext Skia { get; }

    /// <summary>
    /// Makes the shaders HultUI's drawing needs, by drawing a page nobody sees (<see cref="SkiaShaderPage"/>). Some 200
    /// of them take two seconds, and six on a card that never made them before: Windows keeps them after that. Without
    /// it, each is made in the frame that first needs it, and a first dialog takes 30 ms or more.
    /// </summary>
    /// <remarks>On any thread, as long as no other uses this object until it returns: a host makes a context, prepares it
    /// while its game loads, and draws with it after. The page goes to the host's queue in small pieces, between the
    /// host's own work, which Direct3D 12 allows from every thread.</remarks>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> stopped it, a few milliseconds after
    /// it was asked to. What was made by then stays.</exception>
    public void Prepare(CancellationToken cancellation = default)
    {
        // On a surface like the ones that follow: Skia keeps its shaders by the kind of texture too, and one it makes
        // itself is another kind. With text services of its own, since the application's belong to the thread that lays
        // its text out.
        using var surface = new SkiaDirect3DRenderSurface(this, texture => Marshal.Release(texture));
        surface.Resize(SkiaShaderPage.Side, SkiaShaderPage.Side, 1f);
        SkiaShaderPage.Paint((SkiaRenderContext)surface.RenderContext, () =>
        {
            surface.Present();
            cancellation.ThrowIfCancellationRequested();
        });
    }

    /// <summary>How many still pictures are on the card.</summary>
    internal int KeptPictures => _pictures.Count;

    /// <summary>
    /// A still picture as a texture, with its smaller sizes from the start; null when it is disposed.
    /// </summary>
    /// <remarks>Left to itself, Skia uploads a picture when it is first drawn, and without them if it is not drawn small
    /// then. Drawn small later, it has the card make them, with a helper texture whose state Skia (m158) loses count of
    /// and then hands to the next picture: the debug layer's errors 538 and 527, and on some card wrong pixels.</remarks>
    internal SKImage? Textured(SkiaImageSource source)
    {
        if (source.Image is not { } image) return null;
        if (!_pictures.TryGetValue(source, out var kept) || kept.Of != image)
        {
            kept?.Texture?.Dispose();
            kept = new KeptPicture(image, image.ToTextureImage(Skia, mipmapped: true));
            _pictures[source] = kept;
        }
        kept.Drawn = Stopwatch.GetTimestamp();
        return kept.Texture ?? image;
    }

    /// <summary>
    /// Once in each of the host's frames, drawn or not: lets go of what nothing draws with any more. It looks once a
    /// second, and costs nothing in between.
    /// </summary>
    public void Tidy() => Tidy(Stopwatch.GetTimestamp());

    internal void Tidy(long now)
    {
        if (now - _tidied < TidyTicks) return;
        _tidied = now;
        foreach (var (source, kept) in _pictures)
        {
            if (source.IsLoaded && Stopwatch.GetElapsedTime(kept.Drawn, now) < Unused) continue;
            kept.Texture?.Dispose();
            _pictures.Remove(source);
        }
        Skia.PurgeUnusedResources((long)Unused.TotalMilliseconds);
        // The texture of a picture that was disposed is a spare from then on, and as large as it was.
        int disposals = SkiaImageSource.DrawnDisposals;
        if (!_disposedImages.IsDue(disposals, now)) return;
        Skia.PurgeUnlockedResources(scratchResourcesOnly: true);
        _disposedImages.Purged(disposals, now);
    }

    /// <summary>Waits until the card has done all that was asked of it. The surfaces go first.</summary>
    public void Dispose()
    {
        foreach (var kept in _pictures.Values) kept.Texture?.Dispose();
        _pictures.Clear();
        Skia.Flush(submit: true, synchronous: true);
        Skia.Dispose();
        _backend.Dispose();
        _forSkia.Dispose();
    }
}
