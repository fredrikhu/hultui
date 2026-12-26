using System.Runtime.InteropServices;
using HultUI.Rendering.Skia;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>
/// Drawing on the graphics card, with Godot's own Direct3D 12 device and queue. One for the game: made with its first
/// control, and ready a few seconds later, when the shaders are. Until then, and wherever there is none, the controls
/// are drawn in memory.
/// </summary>
/// <remarks>For Godot's main thread, which has to be its render thread too: Godot allows calls to its
/// <see cref="G.RenderingDevice"/> on no other.</remarks>
internal sealed class GodotDirect3D : IDisposable
{
    /// <summary>How many frames after its last use a texture is released. Godot has at most four on their way to the
    /// screen, and does not say which the card has finished.</summary>
    private const int FramesInFlight = 8;

    private readonly CancellationTokenSource _quit = new();
    private readonly Task<SkiaDirect3DContext> _making;
    private readonly Queue<(nint Texture, long Frame)> _leaving = [];

    private GodotDirect3D(G.RenderingDevice godot, nint device, nint adapter, nint queue)
    {
        Godot = godot;
        // A thread of its own, behind everything the game does: it works for seconds.
        var made = new TaskCompletionSource<SkiaDirect3DContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        _making = made.Task;
        new Thread(() =>
        {
            SkiaDirect3DContext? context = null;
            try
            {
                context = new SkiaDirect3DContext(device, adapter, queue);
                context.Prepare(_quit.Token);
                made.SetResult(context);
            }
            catch (Exception e)
            {
                context?.Dispose();
                made.SetException(e);
            }
        }) { IsBackground = true, Name = "HultUI shaders", Priority = ThreadPriority.BelowNormal }.Start();
    }

    /// <summary>Null where Godot does not draw with Direct3D 12, or does so on a thread of its own.</summary>
    public static GodotDirect3D? Open()
    {
        if (G.RenderingServer.GetCurrentRenderingDriverName() != "d3d12" || !G.RenderingServer.IsOnRenderThread()
            || G.RenderingServer.GetRenderingDevice() is not { } godot) return null;
        nint Get(G.RenderingDevice.DriverResource what) => (nint)godot.GetDriverResource(what, default, 0);
        nint device = Get(G.RenderingDevice.DriverResource.LogicalDevice), adapter = Get(G.RenderingDevice.DriverResource.PhysicalDevice),
            queue = Get(G.RenderingDevice.DriverResource.CommandQueue);
        return device == 0 || adapter == 0 || queue == 0 ? null : new GodotDirect3D(godot, device, adapter, queue);
    }

    public G.RenderingDevice Godot { get; }

    /// <summary>Its shaders are made and it can be drawn with; false again once something went wrong.</summary>
    public bool IsReady => _making.IsCompletedSuccessfully && !Failed;

    /// <summary>It will not be ready any more.</summary>
    public bool Failed { get; private set; }

    /// <summary>A surface on the card, while it <see cref="IsReady"/>.</summary>
    public SkiaDirect3DRenderSurface NewSurface(SkiaTextServices text) => new(_making.Result, LetGo, text);

    /// <summary>Something is wrong with the card, or its memory is full: the game goes on in ours.</summary>
    public void GiveUp(Exception why)
    {
        if (Failed) return;
        Failed = true;
        G.GD.PushWarning($"HultUI no longer draws on the graphics card, but in memory: {why.Message}");
    }

    /// <summary>Once in each of Godot's frames.</summary>
    public void Tidy()
    {
        if (_making.IsFaulted) GiveUp(_making.Exception.InnerException!);
        else if (_making.IsCompletedSuccessfully) _making.Result.Tidy();
        while (_leaving.TryPeek(out var old) && G.Engine.GetFramesDrawn() > old.Frame + FramesInFlight)
            Marshal.Release(_leaving.Dequeue().Texture);
    }

    // Godot holds no reference to a texture it was shown, and may be copying from it.
    private void LetGo(nint texture) => _leaving.Enqueue((texture, G.Engine.GetFramesDrawn()));

    /// <summary>The game ends, and no control is left.</summary>
    public void Dispose()
    {
        _quit.Cancel();
        try
        {
            // This waits for the card, and so for what Godot asked of it before.
            _making.GetAwaiter().GetResult().Dispose();
        }
        catch { /* never ready, and told of already, or it was in the middle of it */ }
        // One of a frame that Godot has not drawn yet is left to the end of the process: Godot still draws it, or may.
        foreach (var (texture, frame) in _leaving)
            if (G.Engine.GetFramesDrawn() > frame) Marshal.Release(texture);
        _leaving.Clear();
        _quit.Dispose();
    }
}

/// <summary>What Godot shows of a <see cref="SkiaDirect3DRenderSurface"/>: a texture of its own, and Skia's to copy from.</summary>
/// <remarks>
/// The copy cannot be left out in Godot 4.8. Its debug builds, the editor's among them, show no texture that Godot did
/// not make, and Skia cannot paint into one it did (<see cref="SkiaDirect3DRenderSurface"/>). It takes the card less than
/// 0.1 ms at 4K.
/// </remarks>
internal sealed class CardTexture(GodotDirect3D card) : IDisposable
{
    private const G.RenderingDevice.DataFormat Format = G.RenderingDevice.DataFormat.R8G8B8A8Unorm;

    private readonly G.RenderingDevice _godot = card.Godot;
    private nint _of;
    private G.Rid _from, _to;

    public G.Texture2Drd? Texture { get; private set; }

    /// <summary>Has Godot copy the picture in the frame it draws next. True when <see cref="Texture"/> is another one
    /// than before.</summary>
    public bool Copy(SkiaDirect3DRenderSurface drawn)
    {
        bool another = drawn.Texture != _of;
        if (another)
        {
            Free();
            uint width = (uint)drawn.TextureWidth, height = (uint)drawn.TextureHeight;
            using var format = new G.RDTextureFormat
            {
                Width = width, Height = height, Format = Format,
                UsageBits = G.RenderingDevice.TextureUsageBits.SamplingBit | G.RenderingDevice.TextureUsageBits.CanCopyToBit,
            };
            using var view = new G.RDTextureView();
            _to = _godot.TextureCreate(format, view);
            _from = _godot.TextureCreateFromExtension(G.RenderingDevice.TextureType.Type2D, Format, G.RenderingDevice.TextureSamples.Samples1,
                G.RenderingDevice.TextureUsageBits.SamplingBit | G.RenderingDevice.TextureUsageBits.CanCopyFromBit,
                (ulong)drawn.Texture, width, height, 1, 1);
            if (!_to.IsValid || !_from.IsValid) throw new InvalidOperationException($"Godot has no texture of {width}x{height} pixels.");
            Texture = new G.Texture2Drd { TextureRdRid = _to };
            _of = drawn.Texture;
        }
        _godot.TextureCopy(_from, _to, G.Vector3.Zero, G.Vector3.Zero, new G.Vector3(drawn.PixelWidth, drawn.PixelHeight, 1), 0, 0, 0, 0);
        return another;
    }

    private void Free()
    {
        Texture?.Dispose();
        Texture = null;
        if (_from.IsValid) _godot.FreeRid(_from);
        if (_to.IsValid) _godot.FreeRid(_to);
        (_of, _from, _to) = (0, default, default);
    }

    public void Dispose() => Free();
}
