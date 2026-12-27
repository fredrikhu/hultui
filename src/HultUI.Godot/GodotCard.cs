using System.Runtime.InteropServices;
using HultUI.Rendering.Skia;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>
/// Drawing on the graphics card, with Godot's own Direct3D 12 or Vulkan device and queue, or beside its OpenGL. One for the
/// game: made with its first control, and ready up to a few seconds later, when the shaders are. Until then, and wherever
/// there is none, the controls are drawn in memory.
/// </summary>
/// <remarks>For Godot's main thread. With Direct3D 12 and Vulkan that has to be its render thread too: Godot allows calls to
/// its <see cref="G.RenderingDevice"/> on no other.</remarks>
internal sealed class GodotCard : IDisposable
{
    /// <summary>How many frames after its last use a texture is released. Godot has at most four on their way to the
    /// screen, and does not say which the card has finished.</summary>
    private const int FramesInFlight = 8;

    private readonly G.RenderingDevice? _godot;     // null with OpenGL
    private readonly SkiaCardContext _context;
    private readonly CancellationTokenSource _quit = new();
    private readonly Task _preparing;
    private readonly Queue<(SkiaCardTexture Texture, long Frame)> _leaving = [];

    private GodotCard(G.RenderingDevice? godot, SkiaCardContext context)
    {
        _godot = godot;
        _context = context;
        // A thread of its own, behind everything the game does: it works for seconds.
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _preparing = prepared.Task;
        new Thread(() =>
        {
            try
            {
                context.Prepare(_quit.Token);
                prepared.SetResult();
            }
            catch (Exception e) { prepared.SetException(e); }
        }) { IsBackground = true, Name = "HultUI shaders", Priority = ThreadPriority.BelowNormal }.Start();
    }

    /// <summary>Null where Godot draws with none of the three. With Direct3D 12 and Vulkan also where it does so on a thread of
    /// its own, or in a queue that other threads use; and with the OpenGL that Godot carries inside itself (ANGLE).</summary>
    public static GodotCard? Open()
    {
        try
        {
            string driver = G.RenderingServer.GetCurrentRenderingDriverName();
            if (driver.StartsWith("opengl3", StringComparison.Ordinal))
                return SkiaOpenGLContext.TryCreate(G.RenderingServer.IsOnRenderThread() ? null : OnGodotsThread) is { } openGL
                    ? new GodotCard(null, openGL) : null;
            if (!G.RenderingServer.IsOnRenderThread() || G.RenderingServer.GetRenderingDevice() is not { } godot) return null;
            return OnDevice(godot, driver) is { } context ? new GodotCard(godot, context) : null;
        }
        catch (Exception e)
        {
            G.GD.PushWarning($"HultUI draws in memory, and not on the graphics card: {e.Message}");
            return null;
        }
    }

    private static void OnGodotsThread(Action work) => G.RenderingServer.CallOnRenderThread(G.Callable.From(work));

    private static SkiaCardContext? OnDevice(G.RenderingDevice godot, string driver)
    {
        nint device = Get(godot, G.RenderingDevice.DriverResource.LogicalDevice), card = Get(godot, G.RenderingDevice.DriverResource.PhysicalDevice),
            queue = Get(godot, G.RenderingDevice.DriverResource.CommandQueue);
        if (device == 0 || card == 0 || queue == 0) return null;
        return driver switch
        {
            "d3d12" => new SkiaDirect3DContext(device, card, queue),
            "vulkan" when OnSharedQueues || !SharesItsQueue(godot) => new SkiaVulkanContext(
                Get(godot, G.RenderingDevice.DriverResource.TopmostObject), card, device, queue,
                (uint)Get(godot, G.RenderingDevice.DriverResource.QueueFamily), VulkanLoader.Find()),
            _ => null,
        };
    }

    private static nint Get(G.RenderingDevice godot, G.RenderingDevice.DriverResource what) => (nint)godot.GetDriverResource(what, default, 0);

    /// <summary>
    /// Whether Godot, on Vulkan, loads on the queue it draws with, as it does on a card that has only one kind: from
    /// whichever thread loads, and under a lock that nobody else can take. Vulkan allows one thread at a time in a queue,
    /// so HultUI has to stay out of that one.
    /// </summary>
    internal static bool SharesItsQueue(G.RenderingDevice godot)
    {
        nint instance = Get(godot, G.RenderingDevice.DriverResource.TopmostObject), card = Get(godot, G.RenderingDevice.DriverResource.PhysicalDevice);
        var families = VulkanLoader.QueueFamilies(instance, card);
        return families.Length == 0 || VulkanLoader.LoadingFamily(families) == Get(godot, G.RenderingDevice.DriverResource.QueueFamily);
    }

    /// <summary>For a test on a card with one queue, where nothing loads meanwhile.</summary>
    internal static bool OnSharedQueues { get; set; }

    /// <summary>Its shaders are made and it can be drawn with; false again once something went wrong.</summary>
    public bool IsReady => _preparing.IsCompletedSuccessfully && !Failed;

    /// <summary>It will not be ready any more.</summary>
    public bool Failed { get; private set; }

    /// <summary>A surface on the card, while it <see cref="IsReady"/>.</summary>
    public SkiaCardRenderSurface NewSurface(SkiaTextServices text) => new(_context, LetGo, text);

    /// <summary>What shows such a surface in Godot.</summary>
    public CardTexture NewTexture() => _godot is null ? new SharedTexture() : new CopiedTexture(_godot);

    /// <summary>What draws, for a test.</summary>
    internal SkiaCardContext Context => _context;

    /// <summary>HultUI has drawn, or failed to: Godot's own OpenGL is on this thread again.</summary>
    public void HandBack() => _context.HandBack();

    /// <summary>Godot takes a texture that is new to it for one with nothing in it, and Vulkan then need not keep what
    /// HultUI had put there.</summary>
    public bool MayLoseTheFirst => _context is SkiaVulkanContext;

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
        if (_preparing.IsFaulted) GiveUp(_preparing.Exception.InnerException!);
        else if (_context.Failure is { } why) GiveUp(why);
        else if (_preparing.IsCompleted) _context.Tidy();
        else _context.Serve();
        while (_leaving.TryPeek(out var old) && G.Engine.GetFramesDrawn() > old.Frame + FramesInFlight)
            _leaving.Dequeue().Texture.Dispose();
    }

    // Godot holds no reference to a texture it was shown, and may be copying from it.
    private void LetGo(SkiaCardTexture texture) => _leaving.Enqueue((texture, G.Engine.GetFramesDrawn()));

    /// <summary>The game ends, and no control is left.</summary>
    public void Dispose()
    {
        _quit.Cancel();
        _context.ServeUntil(_preparing);
        _ = _preparing.Exception;   // told of already, or it was in the middle of it
        // This waits for the card, and so for what Godot asked of it before.
        _context.Dispose();
        // One of a frame that Godot has not drawn yet is left to the end of the process: Godot still draws it, or may.
        foreach (var (texture, frame) in _leaving)
            if (G.Engine.GetFramesDrawn() > frame) texture.Dispose();
        _leaving.Clear();
        _quit.Dispose();
    }
}

/// <summary>What Godot shows of a <see cref="SkiaCardRenderSurface"/>.</summary>
internal abstract class CardTexture : IDisposable
{
    /// <summary>In the frame Godot draws next, <paramref name="material"/> has the picture for its parameter of that
    /// <paramref name="name"/>. True when that is another texture than before.</summary>
    public abstract bool Show(SkiaCardRenderSurface drawn, G.ShaderMaterial material, G.StringName name);

    /// <summary>Null for one that Godot has no object for.</summary>
    public virtual G.Texture? Texture => null;

    public abstract void Dispose();
}

/// <summary>With OpenGL: the very texture Skia paints into, or both of them.</summary>
/// <remarks>Godot's RenderingServer knows it under a number, and does not own it. No object of Godot's stands for such a
/// texture, so the material is told on the server too.</remarks>
internal sealed class SharedTexture : CardTexture
{
    private readonly List<(SkiaCardTexture Of, G.Rid Rid)> _known = [];
    private SkiaCardTexture? _shown;

    public override bool Show(SkiaCardRenderSurface drawn, G.ShaderMaterial material, G.StringName name)
    {
        if (drawn.Texture is not { } texture || texture == _shown) return false;
        G.Rid rid = default;
        foreach (var known in _known)
            if (known.Of == texture) rid = known.Rid;
        int old = 0;
        if (!rid.IsValid)
        {
            // Of another size: those before it are none of the surface's any more.
            if (_known is [var (first, _), ..] && (first.Width != texture.Width || first.Height != texture.Height)) old = _known.Count;
            rid = G.RenderingServer.TextureCreateFromNativeHandle(G.RenderingServer.TextureType.Type2D, G.Image.Format.Rgba8,
                texture.Handle, texture.Width, texture.Height, 1);
            if (!rid.IsValid) throw new InvalidOperationException($"Godot has no texture of {texture.Width}x{texture.Height} pixels.");
            _known.Add((texture, rid));
        }
        G.RenderingServer.MaterialSetParam(material.GetRid(), name, rid);
        _shown = texture;
        for (int i = 0; i < old; i++) G.RenderingServer.FreeRid(_known[i].Rid);
        _known.RemoveRange(0, old);
        return true;
    }

    // The texture itself is the surface's.
    public override void Dispose()
    {
        foreach (var (_, rid) in _known) G.RenderingServer.FreeRid(rid);
        _known.Clear();
        _shown = null;
    }
}

/// <summary>With Direct3D 12 and Vulkan: a texture of Godot's own, and Skia's to copy from.</summary>
/// <remarks>
/// The copy cannot be left out in Godot 4.8. Its debug builds, the editor's among them, show no texture that Godot did
/// not make, and Skia cannot paint into one it did (<see cref="SkiaCardRenderSurface"/>). It takes the card less than
/// 0.1 ms at 4K.
/// </remarks>
internal sealed class CopiedTexture(G.RenderingDevice godot) : CardTexture
{
    private const G.RenderingDevice.DataFormat Format = G.RenderingDevice.DataFormat.R8G8B8A8Unorm;

    private readonly G.RenderingDevice _godot = godot;
    private SkiaCardTexture? _of;
    private G.Rid _from, _to;
    private G.Texture2Drd? _texture;

    public override G.Texture? Texture => _texture;

    public override bool Show(SkiaCardRenderSurface drawn, G.ShaderMaterial material, G.StringName name)
    {
        bool another = Copy(drawn);
        if (another) GodotPicture.SetTexture(material, name, _texture!);
        return another;
    }

    /// <summary>Has Godot copy the picture in the frame it draws next. True when it has another texture for it than
    /// before.</summary>
    private bool Copy(SkiaCardRenderSurface drawn)
    {
        if (drawn.Texture is not { } texture) return false;
        bool another = texture != _of;
        if (another)
        {
            Free();
            uint width = (uint)texture.Width, height = (uint)texture.Height;
            using var format = new G.RDTextureFormat
            {
                Width = width, Height = height, Format = Format,
                UsageBits = G.RenderingDevice.TextureUsageBits.SamplingBit | G.RenderingDevice.TextureUsageBits.CanCopyToBit,
            };
            // Godot looks at it as the one and as the other.
            format.AddShareableFormat(Format);
            format.AddShareableFormat(G.RenderingDevice.DataFormat.R8G8B8A8Srgb);
            using var view = new G.RDTextureView();
            _to = _godot.TextureCreate(format, view);
            _from = _godot.TextureCreateFromExtension(G.RenderingDevice.TextureType.Type2D, Format, G.RenderingDevice.TextureSamples.Samples1,
                G.RenderingDevice.TextureUsageBits.SamplingBit | G.RenderingDevice.TextureUsageBits.CanCopyFromBit,
                texture.Handle, width, height, 1, 1);
            if (!_to.IsValid || !_from.IsValid) throw new InvalidOperationException($"Godot has no texture of {width}x{height} pixels.");
            _texture = new G.Texture2Drd { TextureRdRid = _to };
            _of = texture;
        }
        _godot.TextureCopy(_from, _to, G.Vector3.Zero, G.Vector3.Zero, new G.Vector3(drawn.PixelWidth, drawn.PixelHeight, 1), 0, 0, 0, 0);
        return another;
    }

    private void Free()
    {
        _texture?.Dispose();
        _texture = null;
        if (_from.IsValid) _godot.FreeRid(_from);
        if (_to.IsValid) _godot.FreeRid(_to);
        (_of, _from, _to) = (null, default, default);
    }

    public override void Dispose() => Free();
}

/// <summary>What HultUI has to know of Vulkan that Godot does not say.</summary>
internal static unsafe class VulkanLoader
{
    /// <summary>The system's <c>vkGetInstanceProcAddr</c>, or 0. Godot loaded the same library.</summary>
    public static nint Find()
    {
        string[] names = OperatingSystem.IsWindows() ? ["vulkan-1.dll"] : ["libvulkan.so.1", "libvulkan.so"];
        foreach (string name in names)
            if (NativeLibrary.TryLoad(name, out nint library) && NativeLibrary.TryGetExport(library, "vkGetInstanceProcAddr", out nint found))
                return found;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct QueueFamily { public uint Flags, Count, TimestampBits, Width, Height, Depth; }

    /// <summary>The kinds of queue the card has; none where Vulkan does not answer.</summary>
    public static QueueFamily[] QueueFamilies(nint instance, nint card)
    {
        nint loader = Find();
        if (loader == 0 || instance == 0 || card == 0) return [];
        nint name = Marshal.StringToCoTaskMemUTF8("vkGetPhysicalDeviceQueueFamilyProperties");
        var get = (delegate* unmanaged<nint, uint*, QueueFamily*, void>)
            ((delegate* unmanaged<nint, byte*, nint>)loader)(instance, (byte*)name);
        Marshal.FreeCoTaskMem(name);
        if (get == null) return [];
        uint count = 0;
        get(card, &count, null);
        var families = new QueueFamily[count];
        fixed (QueueFamily* to = families) get(card, &count, to);
        return families;
    }

    /// <summary>The family Godot 4.8 loads on: of those that can copy, the one with the lowest flags.</summary>
    internal static int LoadingFamily(ReadOnlySpan<QueueFamily> families)
    {
        const uint copies = 4;   // VK_QUEUE_TRANSFER_BIT
        int picked = -1;
        for (int i = 0; i < families.Length; i++)
            if (families[i].Count > 0 && (families[i].Flags & copies) != 0 && (picked < 0 || families[i].Flags < families[picked].Flags)) picked = i;
        return picked;
    }
}
