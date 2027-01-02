using System.Diagnostics;
using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Skia on a graphics device that someone else owns, a game engine's: what the <see cref="SkiaCardRenderSurface"/>s on
/// that device share. Shaders, glyphs and pictures are on the card once, however many surfaces draw with them.
/// <see cref="SkiaDirect3DContext"/>, <see cref="SkiaVulkanContext"/> or <see cref="SkiaOpenGLContext"/>.
/// </summary>
/// <remarks>For one thread at a time, as Skia's contexts are, and the host's queue stays the host's: what Skia submits
/// lands between the host's own submissions.</remarks>
public abstract class SkiaCardContext : IDisposable
{
    /// <summary>What no frame has drawn with for this long leaves the card. A menu closed and opened again finds its
    /// pictures there; a game gets the memory of one it left back.</summary>
    internal static readonly TimeSpan Unused = TimeSpan.FromSeconds(10);

    private static readonly long TidyTicks = Stopwatch.Frequency;

    /// <summary>Without stencil buffers. Skia gives one a sample quality that its targets do not have, which Direct3D 12
    /// does not allow, and at the first draw that wants one it makes every pipeline it has a second time, with a stencil:
    /// about 100 ms. Masks do the same work.</summary>
    private protected static GRContextOptions Options => new() { AvoidStencilBuffers = true };

    private readonly DisposedImagePurge _disposedImages = new(SkiaImageSource.DrawnDisposals);
    private readonly Dictionary<IImageSource, KeptPicture> _pictures = new(ReferenceEqualityComparer.Instance);
    private long _tidied = Stopwatch.GetTimestamp();

    private sealed class KeptPicture(SKImage of, SKImage? texture)
    {
        public readonly SKImage Of = of;
        /// <summary>Null for one the card has no texture large enough for: Skia draws that in pieces, from the image.</summary>
        public readonly SKImage? Texture = texture;
        public long Drawn;
    }

    private protected SkiaCardContext() { }

    internal abstract GRContext Skia { get; }

    /// <summary>What went wrong on the card in the middle of a frame, if anything did. What was drawn since may show
    /// nothing, and the host is to draw elsewhere.</summary>
    public Exception? Failure { get; private protected set; }

    /// <summary>How many graphics pipelines Skia has made on this device.</summary>
    internal abstract int Pipelines { get; }

    /// <summary>What Skia paints into and the host reads.</summary>
    internal abstract SkiaCardTarget NewTarget(int width, int height);

    // Whose turn it is on this thread. With Direct3D 12 and Vulkan Skia and the host do not mind each other; an OpenGL
    // context belongs to a thread, and a thread has one.
    private int _uses, _thread;
    private bool _inFrame;

    /// <summary>It is Skia's turn, until as many calls of <see cref="Done"/>. Around everything that may reach the card.</summary>
    internal void Use()
    {
        // In this order, for HandBack on another thread.
        if (_uses == 0) Volatile.Write(ref _thread, Environment.CurrentManagedThreadId);
        Volatile.Write(ref _uses, _uses + 1);
        if (_uses == 1) Begin();
    }

    internal void Done()
    {
        if (_uses > 0 && --_uses == 0) End();
    }

    /// <summary>As <see cref="Use"/>, for all that is drawn until <see cref="EndFrame"/>. False when Skia cannot have its
    /// turn, and then nothing is to be drawn.</summary>
    internal virtual bool BeginFrame()
    {
        if (_inFrame) return true;
        _inFrame = true;
        Use();
        return true;
    }

    internal void EndFrame()
    {
        if (!_inFrame) return;
        _inFrame = false;
        Done();
    }

    /// <summary>
    /// The host's turn again, whatever happened. For a host to call after its surfaces have drawn: a frame that threw got
    /// as far as no <see cref="SkiaCardRenderSurface.Present"/>. Costs nothing after one that did, and does nothing while
    /// another thread has its turn (<see cref="Prepare"/>).
    /// </summary>
    public void HandBack()
    {
        if (Volatile.Read(ref _uses) == 0 || Volatile.Read(ref _thread) != Environment.CurrentManagedThreadId) return;
        _inFrame = false;
        _uses = 0;
        End();
    }

    private protected virtual void Begin() { }
    private protected virtual void End() { }

    /// <summary>This thread is not to use the context again.</summary>
    private protected virtual void LeaveThread() { }

    /// <summary>
    /// Makes the shaders HultUI's drawing needs, by drawing a page nobody sees (<see cref="SkiaShaderPage"/>). Some 200
    /// of them take two seconds, and more on a card that never made them before: its driver keeps them after that.
    /// Without it, each is made in the frame that first needs it, and a first dialog takes 30 ms or more.
    /// </summary>
    /// <remarks>On any thread, as long as no other uses this object until it returns, but for <see cref="Serve"/>: a host
    /// makes a context, prepares it while its game loads, and draws with it after. The page goes to the host's queue in
    /// small pieces, between the host's own work.</remarks>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> stopped it, a few milliseconds after
    /// it was asked to. What was made by then stays.</exception>
    public void Prepare(CancellationToken cancellation = default)
    {
        Use();
        try { PaintShaderPage(cancellation); }
        finally
        {
            Done();
            LeaveThread();
        }
    }

    private void PaintShaderPage(CancellationToken cancellation)
    {
        // On a surface like the ones that follow: Skia keeps its shaders by the kind of texture too, and one it makes
        // itself is another kind. With text services of its own, since the application's belong to the thread that lays
        // its text out.
        using var surface = new SkiaCardRenderSurface(this, texture => texture.Dispose());
        surface.Resize(SkiaShaderPage.Side, SkiaShaderPage.Side, 1f);
        int drawings = 0;
        SkiaShaderPage.Paint((SkiaRenderContext)surface.RenderContext, () =>
        {
            surface.Flush(submit: ++drawings % DrawingsAtATime == 0);
            cancellation.ThrowIfCancellationRequested();
        });
        surface.Flush(submit: true);
    }

    /// <summary>How much of the shader page is submitted at once.</summary>
    private protected virtual int DrawingsAtATime => 1;

    /// <summary>On the host's own thread, in each of its frames for as long as <see cref="Prepare"/> runs on another:
    /// does for it what only that thread may.</summary>
    public virtual void Serve() { }

    /// <summary>As <see cref="Serve"/>, until <paramref name="done"/> is over: for a host that ends while another thread
    /// prepares.</summary>
    public virtual void ServeUntil(Task done) => ((IAsyncResult)done).AsyncWaitHandle.WaitOne();

    /// <summary>How many still pictures are on the card.</summary>
    internal int KeptPictures => _pictures.Count;

    /// <summary>
    /// A still picture as a texture, with its smaller sizes from the start; null when it is disposed.
    /// </summary>
    /// <remarks>Left to itself, Skia uploads a picture when it is first drawn, and without them if it is not drawn small
    /// then. Drawn small later, it has the card make them, on Direct3D 12 with a helper texture whose state Skia (m158)
    /// loses count of and then hands to the next picture: the debug layer's errors 538 and 527, and on some card wrong
    /// pixels.</remarks>
    internal SKImage? Textured(SkiaImageSource source) => Textured(source, source.Image);

    /// <summary>What <paramref name="source"/> shows now, as a texture: the one of what it showed before, an
    /// animation's last frame, goes at once.</summary>
    internal SKImage? Textured(IImageSource source, SKImage? image)
    {
        if (image is null) return null;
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
        Use();
        try { LetGoOfUnused(now); }
        finally { Done(); }
    }

    private void LetGoOfUnused(long now)
    {
        foreach (var (source, kept) in _pictures)
        {
            if (source.IsLoaded && Stopwatch.GetElapsedTime(kept.Drawn, now) < Unused) continue;
            kept.Texture?.Dispose();
            _pictures.Remove(source);
        }
        Skia.PurgeUnusedResources((long)Unused.TotalMilliseconds);
        // The texture of a picture that was disposed is a spare from then on, and as large as it was.
        int disposals = SkiaImageSource.DrawnDisposals;
        if (_disposedImages.IsDue(disposals, now))
        {
            Skia.PurgeUnlockedResources(scratchResourcesOnly: true);
            _disposedImages.Purged(disposals, now);
        }
        TidyDevice();
    }

    private protected virtual void TidyDevice() { }

    /// <summary>Waits until the card has done all that was asked of it here.</summary>
    internal virtual void Finish()
    {
        Use();
        try { Flush(submit: true, synchronous: true); }
        finally { Done(); }
    }

    /// <summary>Waits until the card has done all that was asked of it. The surfaces go first.</summary>
    public void Dispose()
    {
        Use();
        try
        {
            foreach (var kept in _pictures.Values) kept.Texture?.Dispose();
            _pictures.Clear();
            Finish();
            DisposeSkia();
        }
        finally { Done(); }
        DisposeDevice();
    }

    private protected virtual void DisposeSkia() => Skia.Dispose();

    /// <summary>
    /// Has Skia forget what it believes is set on the card, before it asks anything of it. An app's own drawing may have used
    /// the host in the middle of Skia's turn, to load a picture for instance, and with OpenGL that changes settings which
    /// Skia would leave alone as already right.
    /// </summary>
    internal virtual void Forget() { }

    /// <summary>Has Skia work out what was drawn, and submit it or not.</summary>
    internal void Flush(bool submit, bool synchronous = false)
    {
        Forget();
        Skia.Flush(submit, synchronous);
    }

    private protected abstract void DisposeDevice();
}

/// <summary>A picture on the graphics card that a host shows: an <c>ID3D12Resource</c>, a <c>VkImage</c> or the number of an
/// OpenGL texture. Its colours are premultiplied sRGB, red first.</summary>
public sealed class SkiaCardTexture : IDisposable
{
    private Action? _release;

    internal SkiaCardTexture(ulong handle, int width, int height, Action release)
    {
        (Handle, Width, Height) = (handle, width, height);
        _release = release;
    }

    public ulong Handle { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>Gives it back to the card, which may no longer be reading it.</summary>
    public void Dispose()
    {
        _release?.Invoke();
        _release = null;
    }
}

/// <summary>A texture with Skia painting into it, or into another that is copied to it.</summary>
internal abstract class SkiaCardTarget
{
    public abstract SKSurface Surface { get; }
    public abstract SkiaCardTexture Texture { get; }

    /// <summary>A frame begins. True when <see cref="Surface"/> and <see cref="Texture"/> are others from now on.</summary>
    public virtual bool Begin() => false;

    /// <summary>What Skia has submitted is to be in the <see cref="Texture"/> when the host next reads it.</summary>
    public virtual void HandOver(int width, int height) { }

    /// <summary>All but the textures, each of which goes to <paramref name="letGo"/>: they are the host's to give back.
    /// Nothing is painted that was not submitted.</summary>
    public abstract void Drop(Action<SkiaCardTexture> letGo);
}
