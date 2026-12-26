using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Godot;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace GodotHello;

/// <summary>
/// HultUI painted by the graphics card, with Godot's own Direct3D 12 device and queue, so that no pixel passes
/// through the processor. Everything runs on Godot's main thread, which is its render thread as projects are set
/// up; another thread model would need RenderingServer.CallOnRenderThread around all of it.
/// </summary>
/// <remarks>
/// Skia paints into a texture made here, and Godot copies it into the one it shows. The texture has "simultaneous
/// access", which Godot's driver leaves out of its barriers and which goes back to the common state by itself after
/// every submission, so the two never have to agree on a state. The copy cannot be left out in Godot 4.8:
/// <list type="bullet">
/// <item>Skia cannot paint into a texture of Godot's. Godot makes them all typeless, and Skia asks for a render
/// target view without naming a format, which costs the game its device (DXGI_ERROR_INVALID_CALL).</item>
/// <item>Godot cannot show a texture of ours: its debug builds, the editor's among them, refuse a Texture2Drd over
/// one they did not allocate (_texture_create_shared_from_slice in its Direct3D 12 driver).</item>
/// </list>
/// </remarks>
internal sealed unsafe class Direct3DSurface : IRenderSurface
{
    // What HultUI.Rendering.Skia's own surfaces do and one outside it cannot. A real surface would live there.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetCanvas")]
    private static extern void SetCanvas(SkiaRenderContext context, SKCanvas canvas, int baseSaveCount);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetPipeline")]
    private static extern void SetPipeline(SkiaRenderContext context, HultUI.Text.TextPipeline pipeline);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetGpuContext")]
    private static extern void SetGpuContext(SkiaRenderContext context, GRContext gpu);

    private const RenderingDevice.DataFormat Format = RenderingDevice.DataFormat.R8G8B8A8Unorm;
    private const uint DxgiFormat = 28;   // DXGI_FORMAT_R8G8B8A8_UNORM

    private readonly RenderingDevice _godot;
    private readonly SkiaTextServices _text;
    private readonly SkiaRenderContext _renderContext = new();
    private readonly GRContext _skia;
    private readonly Direct3D _d3d;
    private GRBackendTexture? _backend;
    private SKSurface? _surface;
    private nint _own;           // the texture Skia paints into
    private Rid _ownRid;         // the same, as Godot knows it
    private static readonly Queue<(ulong Frame, nint Resource)> Leaving = [];

    private Direct3DSurface(RenderingDevice godot, SkiaTextServices text)
    {
        _godot = godot;
        _text = text;
        nint device = (nint)godot.GetDriverResource(RenderingDevice.DriverResource.LogicalDevice, default, 0);
        nint adapter = (nint)godot.GetDriverResource(RenderingDevice.DriverResource.PhysicalDevice, default, 0);
        nint queue = (nint)godot.GetDriverResource(RenderingDevice.DriverResource.CommandQueue, default, 0);
        if (device == 0 || adapter == 0 || queue == 0) throw new InvalidOperationException("Godot gave no Direct3D 12 device.");
        _d3d = new Direct3D(device);
        _skia = GRContext.CreateDirect3D(new GRD3DBackendContext { Device = device, Adapter = adapter, Queue = queue })
            ?? throw new InvalidOperationException("Skia has no Direct3D 12 here.");
        SetPipeline(_renderContext, text.Pipeline);
        SetGpuContext(_renderContext, _skia);
    }

    /// <summary>Null where Godot does not draw with Direct3D 12: the control then takes another route.</summary>
    public static Direct3DSurface? Create(SkiaTextServices text) =>
        RenderingServer.GetRenderingDevice() is { } godot && RenderingServer.GetCurrentRenderingDriverName() == "d3d12"
            ? new Direct3DSurface(godot, text) : null;

    /// <summary>What the debug layer says of the game so far; null unless it runs with --gpu-validation, whose
    /// messages Godot does not print. With <paramref name="fault"/> it is first given something to say.</summary>
    public static List<string>? ValidationMessages(bool fault)
    {
        if (RenderingServer.GetRenderingDevice() is not { } godot || RenderingServer.GetCurrentRenderingDriverName() != "d3d12") return null;
        var d3d = new Direct3D((nint)godot.GetDriverResource(RenderingDevice.DriverResource.LogicalDevice, default, 0));
        if (fault)
        {
            try { d3d.CreateTexture(0, 16, 999); }
            catch (InvalidOperationException) { }
        }
        return d3d.Messages();
    }

    /// <summary>Megabytes of the graphics card's memory this process uses; -1 without Direct3D 12.</summary>
    public static double MemoryInUse()
    {
        if (RenderingServer.GetRenderingDevice() is not { } godot || RenderingServer.GetCurrentRenderingDriverName() != "d3d12") return -1;
        nint adapter = (nint)godot.GetDriverResource(RenderingDevice.DriverResource.PhysicalDevice, default, 0);
        Guid iid = new("645967a4-1392-4310-a798-8053ce3e93fd");   // IDXGIAdapter3
        if (Marshal.QueryInterface(adapter, in iid, out nint adapter3) < 0) return -1;
        ulong* info = stackalloc ulong[4];   // budget, in use, two about reservations
        ((delegate* unmanaged[Stdcall]<nint, uint, int, ulong*, int>)(*(nint**)adapter3)[14])(adapter3, 0, 0, info);
        Marshal.Release(adapter3);
        return info[1] / 1e6;
    }

    public IRenderContext RenderContext => _renderContext;
    public IMeasureContext MeasureContext => _text.MeasureContext;
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    /// <summary>The texture Godot shows. Another one after each Resize.</summary>
    public Rid Texture { get; private set; }

    /// <summary>Milliseconds this thread spent in the last frame's hand-over: Skia's flush and submit.</summary>
    public double LastSubmitMs { get; private set; }

    /// <summary>Waits in Present for the graphics card to finish. For measuring only.</summary>
    public static bool WaitForPaint { get; set; }

    public void Resize(int widthPx, int heightPx, float scaleFactor)
    {
        Free();
        PixelWidth = widthPx;
        PixelHeight = heightPx;

        using var format = new RDTextureFormat
        {
            Width = (uint)widthPx,
            Height = (uint)heightPx,
            Format = Format,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyToBit,
        };
        Texture = _godot.TextureCreate(format, new RDTextureView());
        _own = _d3d.CreateTexture(widthPx, heightPx, DxgiFormat);
        _ownRid = _godot.TextureCreateFromExtension(RenderingDevice.TextureType.Type2D, Format, RenderingDevice.TextureSamples.Samples1,
            RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyFromBit,
            (ulong)_own, (ulong)widthPx, (ulong)heightPx, 1, 1);

        _backend = new GRBackendTexture(widthPx, heightPx, new GRD3DTextureResourceInfo
        {
            Resource = _own,
            ResourceState = 0,   // common, which is what Skia finds in every frame
            Format = DxgiFormat,
            SampleCount = 1,
            LevelCount = 1,
        });
        _surface = SKSurface.Create(_skia, _backend, GRSurfaceOrigin.TopLeft, 1, SKColorType.Rgba8888)
            ?? throw new InvalidOperationException("Skia cannot paint into the texture.");
        SetCanvas(_renderContext, _surface.Canvas, 1);
    }

    /// <summary>Once a frame: frees the textures Godot has certainly finished copying from.</summary>
    public static void FreeOld()
    {
        while (Leaving.TryPeek(out var old) && (ulong)Engine.GetFramesDrawn() > old.Frame + 8) Marshal.Release(Leaving.Dequeue().Resource);
    }

    public void Present()
    {
        long start = Stopwatch.GetTimestamp();
        _surface!.Canvas.Flush();
        _skia.Flush(submit: true, synchronous: WaitForPaint);
        LastSubmitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>Once a frame. Skia keeps what it made for sizes that are gone, blurred shadows above all, up to its
    /// limit of 268 MB; what no frame has used for two seconds goes.</summary>
    public void Tidy() => _skia.PurgeUnusedResources(2000);

    /// <summary>Has Godot copy the painted texture in the frame it is about to draw.</summary>
    public void HandOver()
    {
        if (WaitForPaint) _godot.CaptureTimestamp("HultUI copy");
        _godot.TextureCopy(_ownRid, Texture, Vector3.Zero, Vector3.Zero, new Vector3(PixelWidth, PixelHeight, 1), 0, 0, 0, 0);
        if (WaitForPaint) _godot.CaptureTimestamp("HultUI copied");
    }

    /// <summary>Milliseconds the graphics card spent on Godot's copy a few frames ago, measured while
    /// <see cref="WaitForPaint"/> is on; null when that frame had none.</summary>
    public double? CopyMs()
    {
        ulong from = 0, to = 0;
        for (uint i = 0; i < _godot.GetCapturedTimestampsCount(); i++)
        {
            if (_godot.GetCapturedTimestampName(i) == "HultUI copy") from = _godot.GetCapturedTimestampGpuTime(i);
            if (_godot.GetCapturedTimestampName(i) == "HultUI copied") to = _godot.GetCapturedTimestampGpuTime(i);
        }
        return from > 0 && to > from ? (to - from) / 1e6 : null;
    }

    /// <summary>What Skia keeps for the next frames. With <paramref name="letGo"/> it first frees all it can.</summary>
    public string Kept(bool letGo = false)
    {
        if (letGo)
        {
            _skia.Flush(submit: true, synchronous: true);
            _skia.PurgeResources();
        }
        _skia.GetResourceCacheUsage(out int count, out long bytes);
        return $"Skia keeps {count} things of {bytes / 1e6:0} MB, limit {_skia.GetResourceCacheLimit() / 1e6:0}; {Leaving.Count} textures leaving";
    }

    /// <summary>The painted pixels, RGBA and premultiplied, read back from the graphics card. Waits for it.</summary>
    public byte[] ReadPixels(int x, int y, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        fixed (byte* to = pixels)
            if (!_surface!.ReadPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul), (nint)to, width * 4, x, y))
                throw new InvalidOperationException("Nothing could be read back.");
        return pixels;
    }

    private void Free()
    {
        if (_surface is null) return;
        _skia.Flush(submit: true, synchronous: true);
        _surface.Dispose();
        _backend!.Dispose();
        _surface = null;
        _backend = null;
        _godot.FreeRid(_ownRid);
        // The frames Godot has not finished may still copy from it.
        Leaving.Enqueue(((ulong)Engine.GetFramesDrawn(), _own));
        _godot.FreeRid(Texture);
        Texture = default;
    }

    public void Dispose()
    {
        Free();
        _renderContext.Dispose();
        _skia.Dispose();
    }

    /// <summary>The one Direct3D 12 call that neither Skia nor Godot makes for us.</summary>
    private sealed class Direct3D(nint device)
    {
        private static nint Slot(nint com, int index) => (*(nint**)com)[index];

        [StructLayout(LayoutKind.Sequential)]
        private struct HeapProperties { public int Type, PageProperty, Pool; public uint CreationNode, VisibleNode; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ResourceDesc
        {
            public int Dimension;
            public ulong Alignment, Width;
            public uint Height;
            public ushort Depth, Mips;
            public uint Format, Samples, Quality;
            public int Layout, Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Message { public int Category, Severity, Id; public nint Text; public nuint Length; }

        /// <summary>What Windows' debug layer has recorded, or null without it.</summary>
        public List<string>? Messages()
        {
            Guid iid = new("0742a90b-c387-483f-b946-30a7e4e61458");   // ID3D12InfoQueue
            if (Marshal.QueryInterface(device, in iid, out nint queue) < 0) return null;
            var get = (delegate* unmanaged[Stdcall]<nint, ulong, Message*, nuint*, int>)Slot(queue, 5);
            ulong count = ((delegate* unmanaged[Stdcall]<nint, ulong>)Slot(queue, 8))(queue);
            var list = new List<string>();
            for (ulong i = 0; i < count; i++)
            {
                nuint size = 0;
                get(queue, i, null, &size);
                var bytes = new byte[size];
                fixed (byte* to = bytes)
                {
                    if (get(queue, i, (Message*)to, &size) < 0) continue;
                    var m = (Message*)to;
                    list.Add($"{m->Severity switch { 0 => "corruption", 1 => "error", 2 => "warning", _ => "info" }} {m->Id}: {Marshal.PtrToStringAnsi(m->Text)}");
                }
            }
            Marshal.Release(queue);
            return list;
        }

        public nint CreateTexture(int width, int height, uint format)
        {
            var heap = new HeapProperties { Type = 1 };   // DEFAULT
            var desc = new ResourceDesc
            {
                Dimension = 3, Width = (ulong)width, Height = (uint)height, Depth = 1, Mips = 1, Format = format, Samples = 1,
                Flags = 0x1 | 0x20,   // ALLOW_RENDER_TARGET, ALLOW_SIMULTANEOUS_ACCESS
            };
            Guid iid = new("696442be-a72e-4059-bc79-5b5c98040fad");
            nint made;
            int result = ((delegate* unmanaged[Stdcall]<nint, HeapProperties*, int, ResourceDesc*, int, void*, Guid*, nint*, int>)Slot(device, 27))(
                device, &heap, 0, &desc, 0, null, &iid, &made);
            return result >= 0 ? made : throw new InvalidOperationException($"CreateCommittedResource: 0x{result:x8}");
        }
    }
}
