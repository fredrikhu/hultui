using System.Runtime.InteropServices;

namespace HultUI.Rendering.Skia;

/// <summary>What <see cref="SkiaVulkanContext"/> asks of Vulkan itself, on a device that is someone else's: images, and
/// copies between them.</summary>
/// <remarks>This assembly has no binding to Vulkan (<see cref="Core.Rendering.IVulkanSurfaceHost"/>), and needs these few
/// functions of it.</remarks>
internal sealed unsafe class VulkanDevice
{
    /// <summary>VK_FORMAT_R8G8B8A8_UNORM.</summary>
    public const uint Rgba8 = 37;

    /// <summary>VkImageLayout.</summary>
    public const int Undefined = 0, ColorAttachment = 2, TransferSource = 6, TransferTarget = 7;

    /// <summary>VkImageUsageFlags.</summary>
    public const uint UsedAsSource = 0x1, UsedAsTarget = 0x2, UsedInShaders = 0x4, UsedToPaint = 0x10;

    /// <summary>VkImageTiling.</summary>
    public const int Optimal = 0, Linear = 1;

    private const int NotReady = 1;
    private const uint AnyQueue = ~0u;

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageInfo
    {
        public int Type; public void* Next; public uint Flags; public int Dimensions; public uint Format, Width, Height, Depth, Mips, Layers;
        public int Samples, Tiling; public uint Usage; public int Sharing; public uint Families; public uint* FamilyList; public int Layout;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageLimits { public uint Width, Height, Depth, Mips, Layers; public int Samples; public ulong Size; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Needs { public ulong Size, Alignment; public uint MemoryTypes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo { public int Type; public void* Next; public ulong Size; public uint MemoryType; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryFor { public int Type; public void* Next; public ulong Image, Buffer; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PoolInfo { public int Type; public void* Next; public uint Flags, Family; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommandsInfo { public int Type; public void* Next; public ulong Pool; public int Level; public uint Count; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BeginInfo { public int Type; public void* Next; public uint Flags; public void* Inherited; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FenceInfo { public int Type; public void* Next; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SubmitInfo
    {
        public int Type; public void* Next; public uint Waits; public ulong* WaitFor; public uint* WaitAt; public uint Commands;
        public nint* CommandList; public uint Signals; public ulong* Signal;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ImageBarrier
    {
        public int Type; public void* Next; public uint FromAccess, ToAccess; public int From, To; public uint FromFamily, ToFamily; public ulong Image;
        public uint Aspect, Mip, Mips, Layer, Layers;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageCopy
    {
        public uint FromAspect, FromMip, FromLayer, FromLayers; public int FromX, FromY, FromZ;
        public uint ToAspect, ToMip, ToLayer, ToLayers; public int ToX, ToY, ToZ; public uint Width, Height, Depth;
    }

    // VkPipelineStageFlags and VkAccessFlags.
    private const uint StageCopy = 0x1000, StageAll = 0x10000;
    private const uint CopyRead = 0x800, CopyWrite = 0x1000, AnyRead = 0x8000, AnyWrite = 0x10000;

    private readonly nint _device, _physical, _queue;
    private readonly uint _family;
    private readonly delegate* unmanaged<nint, byte*, nint> _instanceFunction, _deviceFunction;
    private readonly nint _instance;
    private readonly delegate* unmanaged<nint, uint, int, int, uint, uint, ImageLimits*, int> _imageLimits;
    private readonly delegate* unmanaged<nint, ImageInfo*, void*, ulong*, int> _createImage;
    private readonly delegate* unmanaged<nint, ulong, void*, void> _destroyImage, _freeMemory, _destroyPool, _destroyFence;
    private readonly delegate* unmanaged<nint, ulong, Needs*, void> _imageNeeds;
    private readonly delegate* unmanaged<nint, MemoryInfo*, void*, ulong*, int> _allocate;
    private readonly delegate* unmanaged<nint, ulong, ulong, ulong, int> _bindImage;
    private readonly delegate* unmanaged<nint, PoolInfo*, void*, ulong*, int> _createPool;
    private readonly delegate* unmanaged<nint, CommandsInfo*, nint*, int> _allocateCommands;
    private readonly delegate* unmanaged<nint, BeginInfo*, int> _begin;
    private readonly delegate* unmanaged<nint, int> _end;
    private readonly delegate* unmanaged<nint, FenceInfo*, void*, ulong*, int> _createFence;
    private readonly delegate* unmanaged<nint, ulong, int> _fenceState;
    private readonly delegate* unmanaged<nint, uint, ulong*, int> _resetFences;
    private readonly delegate* unmanaged<nint, uint, ulong*, uint, ulong, int> _waitForFences;
    private readonly delegate* unmanaged<nint, uint, SubmitInfo*, ulong, int> _submit;
    private readonly delegate* unmanaged<nint, uint, uint, uint, uint, void*, uint, void*, uint, ImageBarrier*, void> _barrier;
    private readonly delegate* unmanaged<nint, ulong, int, ulong, int, uint, ImageCopy*, void> _copyImage;

    private readonly uint[] _memoryFlags;
    private readonly ulong _pool;
    private readonly Queue<Work> _running = [];
    private readonly Stack<Work> _free = [];

    private readonly record struct Work(nint Commands, ulong Fence, Action? Done);

    /// <summary>All of it the host's; the last is the Vulkan loader's <c>vkGetInstanceProcAddr</c>.</summary>
    public VulkanDevice(nint instance, nint physical, nint device, nint queue, uint family, nint getInstanceProcAddr)
    {
        (_instance, _physical, _device, _queue, _family) = (instance, physical, device, queue, family);
        _instanceFunction = (delegate* unmanaged<nint, byte*, nint>)getInstanceProcAddr;
        _deviceFunction = (delegate* unmanaged<nint, byte*, nint>)Function("vkGetDeviceProcAddr", ofDevice: false);
        _imageLimits = (delegate* unmanaged<nint, uint, int, int, uint, uint, ImageLimits*, int>)Function("vkGetPhysicalDeviceImageFormatProperties", false);
        _createImage = (delegate* unmanaged<nint, ImageInfo*, void*, ulong*, int>)Function("vkCreateImage");
        _destroyImage = (delegate* unmanaged<nint, ulong, void*, void>)Function("vkDestroyImage");
        _freeMemory = (delegate* unmanaged<nint, ulong, void*, void>)Function("vkFreeMemory");
        _destroyPool = (delegate* unmanaged<nint, ulong, void*, void>)Function("vkDestroyCommandPool");
        _destroyFence = (delegate* unmanaged<nint, ulong, void*, void>)Function("vkDestroyFence");
        _imageNeeds = (delegate* unmanaged<nint, ulong, Needs*, void>)Function("vkGetImageMemoryRequirements");
        _allocate = (delegate* unmanaged<nint, MemoryInfo*, void*, ulong*, int>)Function("vkAllocateMemory");
        _bindImage = (delegate* unmanaged<nint, ulong, ulong, ulong, int>)Function("vkBindImageMemory");
        _createPool = (delegate* unmanaged<nint, PoolInfo*, void*, ulong*, int>)Function("vkCreateCommandPool");
        _allocateCommands = (delegate* unmanaged<nint, CommandsInfo*, nint*, int>)Function("vkAllocateCommandBuffers");
        _begin = (delegate* unmanaged<nint, BeginInfo*, int>)Function("vkBeginCommandBuffer");
        _end = (delegate* unmanaged<nint, int>)Function("vkEndCommandBuffer");
        _createFence = (delegate* unmanaged<nint, FenceInfo*, void*, ulong*, int>)Function("vkCreateFence");
        _fenceState = (delegate* unmanaged<nint, ulong, int>)Function("vkGetFenceStatus");
        _resetFences = (delegate* unmanaged<nint, uint, ulong*, int>)Function("vkResetFences");
        _waitForFences = (delegate* unmanaged<nint, uint, ulong*, uint, ulong, int>)Function("vkWaitForFences");
        _submit = (delegate* unmanaged<nint, uint, SubmitInfo*, ulong, int>)Function("vkQueueSubmit");
        _barrier = (delegate* unmanaged<nint, uint, uint, uint, uint, void*, uint, void*, uint, ImageBarrier*, void>)Function("vkCmdPipelineBarrier");
        _copyImage = (delegate* unmanaged<nint, ulong, int, ulong, int, uint, ImageCopy*, void>)Function("vkCmdCopyImage");

        uint* memory = stackalloc uint[1 + 32 * 2 + 1 + 16 * 4];   // VkPhysicalDeviceMemoryProperties
        ((delegate* unmanaged<nint, uint*, void>)Function("vkGetPhysicalDeviceMemoryProperties", false))(physical, memory);
        _memoryFlags = new uint[memory[0]];
        for (int i = 0; i < _memoryFlags.Length; i++) _memoryFlags[i] = memory[1 + i * 2];

        var pool = new PoolInfo { Type = 39, Flags = 0x3, Family = family };   // short-lived, and begun again one by one
        ulong made;
        Check(_createPool(device, &pool, null, &made), "command pool");
        _pool = made;
    }

    /// <summary>The address of a function of Vulkan's, or 0.</summary>
    public nint Find(string name, bool ofDevice)
    {
        nint utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            nint found = ofDevice ? _deviceFunction(_device, (byte*)utf8) : 0;
            return found != 0 ? found : _instanceFunction(_instance, (byte*)utf8);
        }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    private nint Function(string name, bool ofDevice = true) =>
        Find(name, ofDevice) is var found and not 0 ? found : throw new InvalidOperationException($"This Vulkan has no {name}.");

    private static void Check(int result, string what)
    {
        if (result < 0) throw new InvalidOperationException($"The graphics card gave no {what} (Vulkan's {result}).");
    }

    /// <summary>An image with memory of its own in the card.</summary>
    public readonly record struct Image(ulong Handle, ulong Memory, ulong Size, int Tiling, uint Usage);

    /// <summary>Whether the card has images of this size whose rows lie one after the other.</summary>
    public bool HasLinear(int width, int height, uint usage)
    {
        ImageLimits limits;
        return _imageLimits(_physical, Rgba8, 1, Linear, usage, 0, &limits) == 0 && limits.Width >= width && limits.Height >= height;
    }

    public Image NewImage(int width, int height, int tiling, uint usage)
    {
        var info = new ImageInfo
        {
            Type = 14, Dimensions = 1, Format = Rgba8, Width = (uint)width, Height = (uint)height, Depth = 1, Mips = 1, Layers = 1, Samples = 1,
            Tiling = tiling, Usage = usage,
        };
        string what = $"image of {width}x{height} pixels";
        ulong image, memory = 0;
        Check(_createImage(_device, &info, null, &image), what);
        Needs needs;
        _imageNeeds(_device, image, &needs);
        var only = new MemoryFor { Type = 1000127001, Image = image };
        var allocation = new MemoryInfo { Type = 5, Next = &only, Size = needs.Size, MemoryType = MemoryType(needs.MemoryTypes) };
        int result = _allocate(_device, &allocation, null, &memory);
        if (result >= 0) result = _bindImage(_device, image, memory, 0);
        if (result < 0)
        {
            _destroyImage(_device, image, null);
            if (memory != 0) _freeMemory(_device, memory, null);
            Check(result, what);
        }
        return new Image(image, memory, needs.Size, tiling, usage);
    }

    private uint MemoryType(uint allowed)
    {
        // The card's own; Vulkan lists the better ones first.
        for (int i = 0; i < _memoryFlags.Length; i++)
            if ((allowed & (1u << i)) != 0 && (_memoryFlags[i] & 1) != 0) return (uint)i;
        return (uint)System.Numerics.BitOperations.TrailingZeroCount(allowed);
    }

    /// <summary>The card no longer uses it.</summary>
    public void Free(Image image)
    {
        _destroyImage(_device, image.Handle, null);
        _freeMemory(_device, image.Memory, null);
    }

    // ──── work of our own on the queue, from the host's thread ────

    /// <summary>Copies the top left part of <paramref name="from"/>, whose layout stays <paramref name="layout"/>, to
    /// <paramref name="to"/>, which has <see cref="TransferSource"/> after it.</summary>
    public void Copy(Image from, int layout, Image to, int width, int height)
    {
        var work = Begin();
        ImageBarrier* change = stackalloc ImageBarrier[2];
        change[0] = Change(from.Handle, layout, TransferSource, AnyWrite, CopyRead);
        // What was there is not kept. The host may still be copying from it.
        change[1] = Change(to.Handle, Undefined, TransferTarget, 0, CopyWrite);
        _barrier(work.Commands, StageAll, StageCopy, 0, 0, null, 0, null, 2, change);
        var copy = new ImageCopy { FromAspect = 1, FromLayers = 1, ToAspect = 1, ToLayers = 1, Width = (uint)width, Height = (uint)height, Depth = 1 };
        _copyImage(work.Commands, from.Handle, TransferSource, to.Handle, TransferTarget, 1, &copy);
        change[0] = Change(from.Handle, TransferSource, layout, 0, AnyRead | AnyWrite);
        change[1] = Change(to.Handle, TransferTarget, TransferSource, CopyWrite, AnyRead);
        _barrier(work.Commands, StageCopy, StageAll, 0, 0, null, 0, null, 2, change);
        End(work, null);
    }

    private static ImageBarrier Change(ulong image, int from, int to, uint fromAccess, uint toAccess) => new()
    {
        Type = 45, FromAccess = fromAccess, ToAccess = toAccess, From = from, To = to, FromFamily = AnyQueue, ToFamily = AnyQueue, Image = image,
        Aspect = 1, Mips = 1, Layers = 1,
    };

    /// <summary>Runs <paramref name="then"/>, in a later call here, once the card has done all that was submitted before.</summary>
    public void After(Action then) => End(Begin(), then);

    private Work Begin()
    {
        Tidy();
        if (!_free.TryPop(out var work))
        {
            var commands = new CommandsInfo { Type = 40, Pool = _pool, Count = 1 };
            nint made;
            Check(_allocateCommands(_device, &commands, &made), "command buffer");
            var fence = new FenceInfo { Type = 8 };
            ulong signal;
            Check(_createFence(_device, &fence, null, &signal), "fence");
            work = new Work(made, signal, null);
        }
        var begin = new BeginInfo { Type = 42, Flags = 1 };   // used once
        Check(_begin(work.Commands, &begin), "command buffer");
        return work;
    }

    private void End(Work work, Action? done)
    {
        Check(_end(work.Commands), "command buffer");
        nint commands = work.Commands;
        var submit = new SubmitInfo { Type = 4, Commands = 1, CommandList = &commands };
        int result = _submit(_queue, 1, &submit, work.Fence);
        if (result < 0)
        {
            // What was to follow does not: nobody can say any more when the card is done.
            _free.Push(work);
            Check(result, "time to copy a picture");
        }
        _running.Enqueue(work with { Done = done });
    }

    /// <summary>Ends what the card is done with.</summary>
    public void Tidy()
    {
        while (_running.TryPeek(out var work) && _fenceState(_device, work.Fence) != NotReady) EndOne();
    }

    private void EndOne()
    {
        var work = _running.Dequeue();
        ulong fence = work.Fence;
        _resetFences(_device, 1, &fence);
        _free.Push(work with { Done = null });
        work.Done?.Invoke();
    }

    /// <summary>Waits for all that was submitted to the queue, the host's work too.</summary>
    public void Finish()
    {
        try { End(Begin(), null); }
        catch (InvalidOperationException) { /* a lost card: the waits below end at once */ }
        while (_running.TryPeek(out var work))
        {
            ulong fence = work.Fence;
            _waitForFences(_device, 1, &fence, 1, ulong.MaxValue);
            EndOne();
        }
    }

    /// <summary>Waits for all of it, and gives back what this has. Images given out live on, and can still be freed.</summary>
    public void Close()
    {
        Finish();
        foreach (var work in _free) _destroyFence(_device, work.Fence, null);
        _free.Clear();
        _destroyPool(_device, _pool, null);
    }
}
