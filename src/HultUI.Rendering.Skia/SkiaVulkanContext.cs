using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Skia on a host's Vulkan device.
///
/// <para><b>One thread may use the queue at a time,</b> and Vulkan leaves it to its users to see to that. So the thread this
/// is made on, the host's, submits everything: while <see cref="SkiaCardContext.Prepare"/> runs on another, the host calls
/// <see cref="Serve"/> in each of its frames. Where the host itself submits to that queue from several threads, this is not
/// to be used: it has no part in the host's lock.</para>
///
/// <para><b>Layouts.</b> A Vulkan image is in a layout that all who use it have to know, and SkiaSharp (4.158) neither says
/// in which one Skia left an image nor takes a wish. So Skia paints into an image that the host never sees, its barriers
/// are watched for that image's layout, and a copy goes to the image the host does see.</para>
/// </summary>
public sealed unsafe class SkiaVulkanContext : SkiaCardContext
{
    /// <summary>VK_API_VERSION_1_1: what Skia needs, and it is told of no more. Nothing says what else the host turned on.</summary>
    private const uint Version = 1u << 22 | 1u << 12;

    private delegate int SubmitCall(nint queue, uint count, nint submits, ulong fence);
    private delegate int WaitCall(nint queue);
    private delegate void BarrierCall(nint commands, uint from, uint to, uint flags, uint memories, nint memory, uint buffers, nint buffer,
        uint images, VulkanDevice.ImageBarrier* image);
    private delegate int PipelinesCall(nint device, ulong cache, uint count, nint infos, nint allocator, nint made);

    private readonly VulkanDevice _vulkan;
    private readonly HostThread _host = new();
    private readonly GRVkExtensions _extensions;
    private readonly GRVkBackendContext _backend;
    // Skia's way to Vulkan, four functions of it through here. Held, since Skia has their addresses alone.
    private readonly Dictionary<string, (Delegate Ours, nint Address)> _through = [];
    private readonly GRVkGetProcedureAddressDelegate _find;
    private readonly delegate* unmanaged<nint, uint, nint, ulong, int> _submit;
    private readonly delegate* unmanaged<nint, int> _wait;
    private readonly delegate* unmanaged<nint, uint, uint, uint, uint, nint, uint, nint, uint, VulkanDevice.ImageBarrier*, void> _barrier;
    private readonly delegate* unmanaged<nint, ulong, uint, nint, nint, nint, int> _makePipelines;
    /// <summary>The images Skia paints into, and the layout it has put each in.</summary>
    private readonly Dictionary<ulong, int> _layouts = [];
    private int _pipelines;

    /// <param name="instance">The host's <c>VkInstance</c>, of Vulkan 1.1 or later.</param>
    /// <param name="physicalDevice">The card, a <c>VkPhysicalDevice</c>.</param>
    /// <param name="device">Its <c>VkDevice</c>.</param>
    /// <param name="queue">The <c>VkQueue</c> the host draws with, and only on this thread.</param>
    /// <param name="queueFamily">The number of its family.</param>
    /// <param name="getInstanceProcAddr">The Vulkan loader's <c>vkGetInstanceProcAddr</c>.</param>
    /// <exception cref="InvalidOperationException">Skia cannot draw there.</exception>
    public SkiaVulkanContext(nint instance, nint physicalDevice, nint device, nint queue, uint queueFamily, nint getInstanceProcAddr)
    {
        if (instance == 0 || physicalDevice == 0 || device == 0 || queue == 0 || getInstanceProcAddr == 0)
            throw new InvalidOperationException("The host gave no Vulkan instance, card, device or queue.");
        _vulkan = new VulkanDevice(instance, physicalDevice, device, queue, queueFamily, getInstanceProcAddr);
        _submit = (delegate* unmanaged<nint, uint, nint, ulong, int>)_vulkan.Find("vkQueueSubmit", true);
        _wait = (delegate* unmanaged<nint, int>)_vulkan.Find("vkQueueWaitIdle", true);
        _barrier = (delegate* unmanaged<nint, uint, uint, uint, uint, nint, uint, nint, uint, VulkanDevice.ImageBarrier*, void>)
            _vulkan.Find("vkCmdPipelineBarrier", true);
        _makePipelines = (delegate* unmanaged<nint, ulong, uint, nint, nint, nint, int>)_vulkan.Find("vkCreateGraphicsPipelines", true);
        Through<SubmitCall>("vkQueueSubmit", (queue, count, submits, fence) =>
        {
            int result = _host.IsHere ? _submit(queue, count, submits, fence) : SubmitThere(queue, count, submits, fence);
            if (result < 0) Failure ??= new InvalidOperationException($"The graphics card takes no more work (Vulkan's {result}).");
            return result;
        });
        Through<WaitCall>("vkQueueWaitIdle", queue => _host.Run(() => _wait(queue)));
        Through<BarrierCall>("vkCmdPipelineBarrier", OnBarrier);
        Through<PipelinesCall>("vkCreateGraphicsPipelines", (on, cache, count, infos, allocator, made) =>
        {
            Interlocked.Add(ref _pipelines, (int)count);
            return _makePipelines(on, cache, count, infos, allocator, made);
        });
        _find = (name, _, ofDevice) => _through.TryGetValue(name, out var ours) ? ours.Address : _vulkan.Find(name, ofDevice != 0);

        // Without these two Skia makes a context and then no surface. Of neither kind is anything needed.
        _extensions = GRVkExtensions.Create(_find, instance, physicalDevice, [], []);
        _backend = new GRVkBackendContext
        {
            VkInstance = instance, VkPhysicalDevice = physicalDevice, VkDevice = device, VkQueue = queue, GraphicsQueueIndex = queueFamily,
            MaxAPIVersion = Version, GetProcedureAddress = _find, Extensions = _extensions,
        };
        if (GRContext.CreateVulkan(_backend, Options) is { } skia)
        {
            Skia = skia;
            return;
        }
        Skia = null!;
        DisposeDevice();
        throw new InvalidOperationException("Skia cannot draw on this Vulkan device.");
    }

    /// <summary>Work of our own on the queue. It is done in the middle of the application's frame, which goes on without:
    /// <see cref="SkiaCardContext.Failure"/>.</summary>
    private void Submit(Action work) => _host.Run(() =>
    {
        try { work(); }
        catch (InvalidOperationException e) { Failure ??= e; }
        return 0;
    });

    private int SubmitThere(nint queue, uint count, nint submits, ulong fence) => _host.Run(() => _submit(queue, count, submits, fence));

    private void Through<T>(string name, T ours) where T : Delegate =>
        _through[name] = (ours, System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(ours));

    private void OnBarrier(nint commands, uint from, uint to, uint flags, uint memories, nint memory, uint buffers, nint buffer,
        uint images, VulkanDevice.ImageBarrier* image)
    {
        for (uint i = 0; i < images; i++)
            if (_layouts.ContainsKey(image[i].Image)) _layouts[image[i].Image] = image[i].To;
        _barrier(commands, from, to, flags, memories, memory, buffers, buffer, images, image);
    }

    internal override GRContext Skia { get; }

    internal override int Pipelines => Volatile.Read(ref _pipelines);

    /// <summary>The host serves once in a frame, so not after each of the page's 2,000 drawings.</summary>
    private protected override int DrawingsAtATime => 100;

    /// <inheritdoc/>
    public override void Serve() => _host.Serve();

    /// <summary>How often the host has done something for another thread. Each takes one of its frames.</summary>
    internal int Served => _host.Served;

    /// <inheritdoc/>
    public override void ServeUntil(Task done) => _host.ServeUntil(done);

    private protected override void TidyDevice() => _vulkan.Tidy();

    internal override void Finish()
    {
        base.Finish();
        _host.Run(() =>
        {
            _vulkan.Finish();
            return 0;
        });
    }

    /// <summary>The image Skia paints into, and the one the host reads.</summary>
    private sealed class Target(SkiaVulkanContext context, SKSurface surface, GRBackendTexture backend, VulkanDevice.Image painted,
        VulkanDevice.Image shown, SkiaCardTexture texture) : SkiaCardTarget
    {
        public override SKSurface Surface => surface;
        public override SkiaCardTexture Texture => texture;

        public override void HandOver(int width, int height)
        {
            if (context._layouts[painted.Handle] is not (var layout and not VulkanDevice.Undefined) || context.Failure is not null) return;
            // As Submit does it, without its closures: this is each frame.
            try { context._vulkan.Copy(painted, layout, shown, width, height); }
            catch (InvalidOperationException e) { context.Failure = e; }
        }

        public override void Drop(Action<SkiaCardTexture> letGo)
        {
            surface.Dispose();
            backend.Dispose();
            context._layouts.Remove(painted.Handle);
            var vulkan = context._vulkan;
            context.Submit(() => vulkan.After(() => vulkan.Free(painted)));
            letGo(texture);
        }
    }

    internal override SkiaCardTarget NewTarget(int width, int height)
    {
        var painted = _vulkan.NewImage(width, height, VulkanDevice.Optimal,
            VulkanDevice.UsedToPaint | VulkanDevice.UsedInShaders | VulkanDevice.UsedAsSource | VulkanDevice.UsedAsTarget);
        VulkanDevice.Image shown;
        try
        {
            // Row by row, as in memory. An engine takes an image it did not make for a new one, with nothing in it: Godot 4.8
            // begins with a change from UNDEFINED, in the frame that is to show it already. That may lose the picture where
            // the card keeps data beside it to compress it, and it keeps none for such an image. From the second
            // frame on nothing depends on it.
            const uint usage = VulkanDevice.UsedAsSource | VulkanDevice.UsedAsTarget | VulkanDevice.UsedInShaders;
            shown = _vulkan.NewImage(width, height, _vulkan.HasLinear(width, height, usage) ? VulkanDevice.Linear : VulkanDevice.Optimal, usage);
        }
        catch
        {
            _vulkan.Free(painted);
            throw;
        }
        var backend = new GRBackendTexture(width, height, new GRVkImageInfo
        {
            Image = painted.Handle,
            Alloc = new GRVkAlloc { Memory = painted.Memory, Size = painted.Size },
            ImageTiling = (uint)painted.Tiling,
            ImageLayout = VulkanDevice.Undefined,
            Format = VulkanDevice.Rgba8,
            ImageUsageFlags = painted.Usage,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = ~0u,   // any
        });
        _layouts[painted.Handle] = VulkanDevice.Undefined;
        if (SKSurface.Create(Skia, backend, GRSurfaceOrigin.TopLeft, 1, SKColorType.Rgba8888) is { } surface)
            return new Target(this, surface, backend, painted, shown,
                new SkiaCardTexture(shown.Handle, width, height, () => _vulkan.Free(shown)));
        _layouts.Remove(painted.Handle);
        backend.Dispose();
        _vulkan.Free(painted);
        _vulkan.Free(shown);
        throw new InvalidOperationException($"Skia cannot paint into a Vulkan image of {width}x{height} pixels.");
    }

    private protected override void DisposeDevice()
    {
        _host.Run(() =>
        {
            _vulkan.Close();
            return 0;
        });
        _backend.Dispose();
        _extensions.Dispose();
    }

    /// <summary>Has work done on the thread it was made on, for another that waits.</summary>
    private sealed class HostThread
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private readonly Lock _one = new();
        private readonly object _change = new();
        private Func<int>? _asked;
        private int _answer;
        private Exception? _failed;

        public int Served { get; private set; }

        public bool IsHere => Environment.CurrentManagedThreadId == _thread;

        public int Run(Func<int> work)
        {
            if (IsHere) return work();
            lock (_one)
            lock (_change)
            {
                _asked = work;
                Monitor.PulseAll(_change);
                while (_asked is not null) Monitor.Wait(_change);
                return _failed is null ? _answer : throw _failed;
            }
        }

        public void Serve()
        {
            lock (_change)
            {
                if (_asked is not { } work) return;
                Served++;
                _failed = null;
                try { _answer = work(); }
                catch (Exception e) { _failed = e; }   // for the one that asked
                _asked = null;
                Monitor.PulseAll(_change);
            }
        }

        public void ServeUntil(Task done)
        {
            while (!done.IsCompleted)
            {
                Serve();
                lock (_change)
                    if (_asked is null && !done.IsCompleted) Monitor.Wait(_change, 1);
            }
        }
    }
}
