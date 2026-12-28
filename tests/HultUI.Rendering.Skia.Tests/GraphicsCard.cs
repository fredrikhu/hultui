using System.Runtime.InteropServices;
using Vortice.Vulkan;
using static Vortice.Vulkan.Vulkan;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>A device and its queue as a game engine would have them, with no window and no engine: by Direct3D 12, by
/// Vulkan or by OpenGL.</summary>
internal abstract class GraphicsCard : IDisposable
{
    public abstract string Name { get; }

    public abstract SkiaCardContext NewContext();

    /// <summary>The host is on this thread, until it leaves it: with OpenGL only one thread has its context.</summary>
    public virtual void ToThisThread() { }
    public virtual void LeaveThisThread() { }

    /// <summary>The rules of the API that were broken since the last call, each once; null where nobody checks.</summary>
    public abstract List<string>? Broken();

    public abstract void Dispose();

    /// <summary>All there are to draw on here, as <see cref="Open"/> takes them: Windows' own card in software, and each
    /// that the computer has, by each API it knows.</summary>
    public static List<string> All()
    {
        List<string> all = [];
        if (OperatingSystem.IsWindows()) all.Add($"d3d12 {Direct3DCard.Software}");
        foreach (int number in Direct3DCard.OfThisComputer()) all.Add($"d3d12 {number}");
        for (int number = 0; number < VulkanCard.Count; number++) all.Add($"vulkan {number}");
        all.AddRange(OpenGLCard.OfThisComputer());
        return all;
    }

    public static GraphicsCard Open(string card)
    {
        if (card.StartsWith("opengl", StringComparison.Ordinal))
            return OpenGLCard.Open(card) ?? throw new InvalidOperationException($"{card} did not open");
        var parts = card.Split(' ');
        int number = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        GraphicsCard? opened = parts[0] == "vulkan"
            ? VulkanCard.Open(number)
            : Direct3DCard.Open(number, checkedByWindows: Direct3DCard.CanBeChecked);
        return opened ?? throw new InvalidOperationException($"{card} did not open");
    }
}

/// <summary>A Vulkan device. With Khronos' validation layer, wherever that is installed, which also follows the order in
/// which the card may do things.</summary>
internal sealed unsafe class VulkanCard : GraphicsCard
{
    private const string Layer = "VK_LAYER_KHRONOS_validation", Reports = "VK_EXT_debug_utils", Settings = "VK_EXT_validation_features";

    private static readonly nint Loader = Load();

    /// <summary>The loader's <c>vkGetInstanceProcAddr</c>, or 0 on a computer without Vulkan.</summary>
    private static nint Load()
    {
        foreach (string name in OperatingSystem.IsWindows() ? ["vulkan-1.dll"] : new[] { "libvulkan.so.1" })
            if (NativeLibrary.TryLoad(name, out nint library) && vkInitialize() == VkResult.Success)
                return NativeLibrary.GetExport(library, "vkGetInstanceProcAddr");
        return 0;
    }

    private static int? _count;

    /// <summary>How many cards this computer's Vulkan has.</summary>
    public static int Count
    {
        get
        {
            if (_count is { } known) return known;
            if (Loader == 0) return (_count = 0).Value;
            var instance = NewInstance(withLayer: false, 0);
            if (instance.IsNull) return (_count = 0).Value;
            // It stays, and with it the drivers. One of them (WSL's, by Direct3D 12) is asked to tidy up after each thread that
            // has used it, and when it was unloaded by then the process crashes.
            _count = Cards(instance).Length;
            return _count.Value;
        }
    }

    private static readonly uint LayerVersion = Loader == 0 ? 0 : VersionOfLayer();

    public static bool CanBeChecked => LayerVersion != 0;

    /// <summary>Before 1.3.283 the layer takes a copy to a part of a linear image for one beside it, where no barrier of ours
    /// is, and reports each: ImageRangeEncoder starts from the size it has asked for. Ubuntu 24.04 has 1.3.275. There the card
    /// has no linear images, and all else is checked as elsewhere.</summary>
    private static bool LayerMisplacesLinear => CanBeChecked && LayerVersion < new VkVersion(1, 3, 283);

    private readonly VkInstance _instance;
    private readonly VkPhysicalDevice _physical;
    private VkDevice _device;
    private readonly VkQueue _queue;
    private readonly uint _family;
    private readonly ulong _reports;
    private readonly GCHandle _said;
    private readonly List<string> _broken = [];

    public override string Name { get; }
    public nint Device => _device.Handle;

    public static VulkanCard? Open(int number) => number < Count ? new VulkanCard(number) : null;

    private VulkanCard(int number)
    {
        _said = GCHandle.Alloc(_broken);
        _instance = NewInstance(CanBeChecked, GCHandle.ToIntPtr(_said));
        if (CanBeChecked)
        {
            var reports = ReportsTo(GCHandle.ToIntPtr(_said));
            ulong made;
            Check(((delegate* unmanaged<VkInstance, VkDebugUtilsMessengerCreateInfoEXT*, void*, ulong*, VkResult>)
                Of(_instance, "vkCreateDebugUtilsMessengerEXT"))(_instance, &reports, null, &made));
            _reports = made;
        }
        _physical = Cards(_instance)[number];
        VkPhysicalDeviceProperties about;
        ((delegate* unmanaged<VkPhysicalDevice, VkPhysicalDeviceProperties*, void>)Of(_instance, "vkGetPhysicalDeviceProperties"))(_physical, &about);
        Name = Marshal.PtrToStringUTF8((nint)about.deviceName) + ", Vulkan";

        uint count = 0;
        var families = (delegate* unmanaged<VkPhysicalDevice, uint*, VkQueueFamilyProperties*, void>)Of(_instance, "vkGetPhysicalDeviceQueueFamilyProperties");
        families(_physical, &count, null);
        var found = new VkQueueFamilyProperties[count];
        fixed (VkQueueFamilyProperties* to = found) families(_physical, &count, to);
        _family = (uint)Array.FindIndex(found, f => (f.queueFlags & VkQueueFlags.Graphics) != 0);

        float first = 1;
        var queues = new VkDeviceQueueCreateInfo { queueFamilyIndex = _family, queueCount = 1, pQueuePriorities = &first };
        var info = new VkDeviceCreateInfo { queueCreateInfoCount = 1, pQueueCreateInfos = &queues };
        VkDevice device;
        Check(((delegate* unmanaged<VkPhysicalDevice, VkDeviceCreateInfo*, void*, VkDevice*, VkResult>)Of(_instance, "vkCreateDevice"))(_physical, &info, null, &device));
        _device = device;
        VkQueue queue;
        ((delegate* unmanaged<VkDevice, uint, uint, VkQueue*, void>)Of("vkGetDeviceQueue"))(_device, _family, 0, &queue);
        _queue = queue;
    }

    public override SkiaCardContext NewContext()
    {
        delegate* unmanaged<VkInstance, byte*, nint> withoutLinear = &FindButLinear;
        return new SkiaVulkanContext(_instance.Handle, _physical.Handle, _device.Handle, _queue.Handle, _family,
            LayerMisplacesLinear ? (nint)withoutLinear : Loader);
    }

    private static nint _imageLimits;

    [UnmanagedCallersOnly]
    private static nint FindButLinear(VkInstance instance, byte* name)
    {
        nint found = ((delegate* unmanaged<VkInstance, byte*, nint>)Loader)(instance, name);
        if (Marshal.PtrToStringUTF8((nint)name) != "vkGetPhysicalDeviceImageFormatProperties") return found;
        _imageLimits = found;
        return (nint)(delegate* unmanaged<VkPhysicalDevice, VkFormat, VkImageType, VkImageTiling, uint, uint, void*, VkResult>)&LimitsButLinear;
    }

    [UnmanagedCallersOnly]
    private static VkResult LimitsButLinear(VkPhysicalDevice card, VkFormat format, VkImageType type, VkImageTiling tiling, uint usage, uint flags,
        void* limits) =>
        tiling == VkImageTiling.Linear ? VkResult.ErrorFormatNotSupported
            : ((delegate* unmanaged<VkPhysicalDevice, VkFormat, VkImageType, VkImageTiling, uint, uint, void*, VkResult>)_imageLimits)(
                card, format, type, tiling, usage, flags, limits);

    /// <summary>A context whose card takes no more work while <see cref="Fails"/>, as one that was lost.</summary>
    public SkiaVulkanContext NewContextThatFails()
    {
        delegate* unmanaged<VkInstance, byte*, nint> through = &FindInInstance;
        return new SkiaVulkanContext(_instance.Handle, _physical.Handle, _device.Handle, _queue.Handle, _family, (nint)through);
    }

    public static bool Fails { get; set; }
    private static nint _findInDevice, _submit;

    [UnmanagedCallersOnly]
    private static nint FindInInstance(VkInstance instance, byte* name)
    {
        nint found = ((delegate* unmanaged<VkInstance, byte*, nint>)Loader)(instance, name);
        if (Marshal.PtrToStringUTF8((nint)name) != "vkGetDeviceProcAddr") return found;
        _findInDevice = found;
        return (nint)(delegate* unmanaged<VkDevice, byte*, nint>)&FindInDevice;
    }

    [UnmanagedCallersOnly]
    private static nint FindInDevice(VkDevice device, byte* name)
    {
        nint found = ((delegate* unmanaged<VkDevice, byte*, nint>)_findInDevice)(device, name);
        if (Marshal.PtrToStringUTF8((nint)name) != "vkQueueSubmit") return found;
        _submit = found;
        return (nint)(delegate* unmanaged<VkQueue, uint, VkSubmitInfo*, VkFence, VkResult>)&SubmitOrFail;
    }

    [UnmanagedCallersOnly]
    private static VkResult SubmitOrFail(VkQueue queue, uint count, VkSubmitInfo* submits, VkFence fence) =>
        Fails ? VkResult.ErrorDeviceLost : ((delegate* unmanaged<VkQueue, uint, VkSubmitInfo*, VkFence, VkResult>)_submit)(queue, count, submits, fence);

    public override List<string>? Broken()
    {
        if (!CanBeChecked) return null;
        lock (_broken)
        {
            List<string> said = [.. _broken.Distinct()];
            _broken.Clear();
            return said;
        }
    }

    public void CloseDevice()
    {
        if (!_device.IsNull) ((delegate* unmanaged<VkDevice, void*, void>)Of("vkDestroyDevice"))(_device, null);
        _device = default;
    }

    public override void Dispose()
    {
        CloseDevice();
        if (_reports != 0)
            ((delegate* unmanaged<VkInstance, ulong, void*, void>)Of(_instance, "vkDestroyDebugUtilsMessengerEXT"))(_instance, _reports, null);
        ((delegate* unmanaged<VkInstance, void*, void>)Of(_instance, "vkDestroyInstance"))(_instance, null);
        _said.Free();
    }

    /// <summary>The host's own work, on the thread it always comes from.</summary>
    public void HostSubmits() =>
        Check(((delegate* unmanaged<VkQueue, uint, VkSubmitInfo*, VkFence, VkResult>)Of("vkQueueSubmit"))(_queue, 0, null, VkFence.Null));

    /// <summary>What the layer has for a fault: an image of no size.</summary>
    public void BreakARule()
    {
        var info = new VkImageCreateInfo
        {
            imageType = VkImageType.Image2D, format = VkFormat.R8G8B8A8Unorm, extent = new VkExtent3D(0, 0, 1), mipLevels = 1, arrayLayers = 1,
            samples = VkSampleCountFlags.Count1, usage = VkImageUsageFlags.Sampled,
        };
        VkImage image;
        if (((delegate* unmanaged<VkDevice, VkImageCreateInfo*, void*, VkImage*, VkResult>)Of("vkCreateImage"))(_device, &info, null, &image) == VkResult.Success)
            ((delegate* unmanaged<VkDevice, VkImage, void*, void>)Of("vkDestroyImage"))(_device, image, null);
    }

    /// <summary>The top left of an image, as a host reads it: from the layout it is given, or as Godot takes an image that
    /// is new to it.</summary>
    public byte[] Read(ulong image, int width, int height, bool asNew)
    {
        ulong size = (ulong)width * (ulong)height * 4;
        var bufferInfo = new VkBufferCreateInfo { size = size, usage = VkBufferUsageFlags.TransferDst };
        VkBuffer buffer;
        Check(((delegate* unmanaged<VkDevice, VkBufferCreateInfo*, void*, VkBuffer*, VkResult>)Of("vkCreateBuffer"))(_device, &bufferInfo, null, &buffer));
        VkMemoryRequirements needs;
        ((delegate* unmanaged<VkDevice, VkBuffer, VkMemoryRequirements*, void>)Of("vkGetBufferMemoryRequirements"))(_device, buffer, &needs);
        VkPhysicalDeviceMemoryProperties has;
        ((delegate* unmanaged<VkPhysicalDevice, VkPhysicalDeviceMemoryProperties*, void>)Of(_instance, "vkGetPhysicalDeviceMemoryProperties"))(_physical, &has);
        const VkMemoryPropertyFlags wanted = VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent;
        int type = 0;
        while ((needs.memoryTypeBits & (1u << type)) == 0 || (has.memoryTypes[type].propertyFlags & wanted) != wanted) type++;
        var allocate = new VkMemoryAllocateInfo { allocationSize = needs.size, memoryTypeIndex = (uint)type };
        VkDeviceMemory memory;
        Check(((delegate* unmanaged<VkDevice, VkMemoryAllocateInfo*, void*, VkDeviceMemory*, VkResult>)Of("vkAllocateMemory"))(_device, &allocate, null, &memory));
        Check(((delegate* unmanaged<VkDevice, VkBuffer, VkDeviceMemory, ulong, VkResult>)Of("vkBindBufferMemory"))(_device, buffer, memory, 0));

        var poolInfo = new VkCommandPoolCreateInfo { queueFamilyIndex = _family };
        VkCommandPool pool;
        Check(((delegate* unmanaged<VkDevice, VkCommandPoolCreateInfo*, void*, VkCommandPool*, VkResult>)Of("vkCreateCommandPool"))(_device, &poolInfo, null, &pool));
        var commandInfo = new VkCommandBufferAllocateInfo { commandPool = pool, level = VkCommandBufferLevel.Primary, commandBufferCount = 1 };
        VkCommandBuffer commands;
        Check(((delegate* unmanaged<VkDevice, VkCommandBufferAllocateInfo*, VkCommandBuffer*, VkResult>)Of("vkAllocateCommandBuffers"))(_device, &commandInfo, &commands));
        var begin = new VkCommandBufferBeginInfo { flags = VkCommandBufferUsageFlags.OneTimeSubmit };
        Check(((delegate* unmanaged<VkCommandBuffer, VkCommandBufferBeginInfo*, VkResult>)Of("vkBeginCommandBuffer"))(commands, &begin));
        if (asNew)
        {
            var barrier = new VkImageMemoryBarrier
            {
                srcAccessMask = 0, dstAccessMask = VkAccessFlags.TransferRead, oldLayout = VkImageLayout.Undefined,
                newLayout = VkImageLayout.TransferSrcOptimal, srcQueueFamilyIndex = ~0u, dstQueueFamilyIndex = ~0u, image = new VkImage(image),
                subresourceRange = new VkImageSubresourceRange(VkImageAspectFlags.Color, 0, 1, 0, 1),
            };
            ((delegate* unmanaged<VkCommandBuffer, VkPipelineStageFlags, VkPipelineStageFlags, uint, uint, void*, uint, void*, uint, VkImageMemoryBarrier*, void>)
                Of("vkCmdPipelineBarrier"))(commands, VkPipelineStageFlags.AllCommands, VkPipelineStageFlags.Transfer, 0, 0, null, 0, null, 1, &barrier);
        }
        var region = new VkBufferImageCopy
        {
            imageSubresource = new VkImageSubresourceLayers(VkImageAspectFlags.Color, 0, 0, 1), imageExtent = new VkExtent3D(width, height, 1),
        };
        ((delegate* unmanaged<VkCommandBuffer, VkImage, VkImageLayout, VkBuffer, uint, VkBufferImageCopy*, void>)Of("vkCmdCopyImageToBuffer"))(
            commands, new VkImage(image), VkImageLayout.TransferSrcOptimal, buffer, 1, &region);
        Check(((delegate* unmanaged<VkCommandBuffer, VkResult>)Of("vkEndCommandBuffer"))(commands));
        var submit = new VkSubmitInfo { commandBufferCount = 1, pCommandBuffers = &commands };
        Check(((delegate* unmanaged<VkQueue, uint, VkSubmitInfo*, VkFence, VkResult>)Of("vkQueueSubmit"))(_queue, 1, &submit, VkFence.Null));
        Check(((delegate* unmanaged<VkQueue, VkResult>)Of("vkQueueWaitIdle"))(_queue));

        void* mapped;
        Check(((delegate* unmanaged<VkDevice, VkDeviceMemory, ulong, ulong, uint, void**, VkResult>)Of("vkMapMemory"))(_device, memory, 0, size, 0, &mapped));
        var read = new Span<byte>(mapped, (int)size).ToArray();
        ((delegate* unmanaged<VkDevice, VkCommandPool, void*, void>)Of("vkDestroyCommandPool"))(_device, pool, null);
        ((delegate* unmanaged<VkDevice, VkBuffer, void*, void>)Of("vkDestroyBuffer"))(_device, buffer, null);
        ((delegate* unmanaged<VkDevice, VkDeviceMemory, void*, void>)Of("vkFreeMemory"))(_device, memory, null);
        return read;
    }

    // ──── Vulkan ────

    private static VkInstance NewInstance(bool withLayer, nint said)
    {
        // As Godot 4.8 does: it asks for 1.2.
        var app = new VkApplicationInfo { apiVersion = VkVersion.Version_1_2 };
        using var layers = new VkStringArray(withLayer ? [Layer] : Array.Empty<string>());
        using var extensions = new VkStringArray(withLayer ? [Reports, Settings] : Array.Empty<string>());
        var order = VkValidationFeatureEnableEXT.SynchronizationValidation;
        var reports = ReportsTo(said);
        var features = new VkValidationFeaturesEXT { enabledValidationFeatureCount = 1, pEnabledValidationFeatures = &order, pNext = &reports };
        var info = new VkInstanceCreateInfo
        {
            pApplicationInfo = &app, enabledLayerCount = layers.Length, ppEnabledLayerNames = layers, enabledExtensionCount = extensions.Length,
            ppEnabledExtensionNames = extensions, pNext = withLayer ? &features : null,
        };
        VkInstance instance;
        return vkCreateInstance(&info, &instance) == VkResult.Success ? instance
            : withLayer ? throw new InvalidOperationException("No Vulkan instance with the validation layer.") : default;
    }

    private static VkDebugUtilsMessengerCreateInfoEXT ReportsTo(nint said) => new()
    {
        messageSeverity = VkDebugUtilsMessageSeverityFlagsEXT.Error,
        messageType = VkDebugUtilsMessageTypeFlagsEXT.Validation | VkDebugUtilsMessageTypeFlagsEXT.General,
        pfnUserCallback = &OnReport, pUserData = (void*)said,
    };

    [UnmanagedCallersOnly]
    private static uint OnReport(VkDebugUtilsMessageSeverityFlagsEXT severity, VkDebugUtilsMessageTypeFlagsEXT kind,
        VkDebugUtilsMessengerCallbackDataEXT* data, void* said)
    {
        var broken = (List<string>)GCHandle.FromIntPtr((nint)said).Target!;
        lock (broken) broken.Add(Marshal.PtrToStringUTF8((nint)data->pMessage) ?? "");
        return 0;
    }

    private static VkPhysicalDevice[] Cards(VkInstance instance)
    {
        var list = (delegate* unmanaged<VkInstance, uint*, VkPhysicalDevice*, VkResult>)Of(instance, "vkEnumeratePhysicalDevices");
        uint count = 0;
        if (list(instance, &count, null) < 0) return [];
        var cards = new VkPhysicalDevice[count];
        fixed (VkPhysicalDevice* to = cards) list(instance, &count, to);
        return cards;
    }

    /// <summary>0 without the layer.</summary>
    private static uint VersionOfLayer()
    {
        uint count = 0;
        if (vkEnumerateInstanceLayerProperties(&count, null) != VkResult.Success || count == 0) return 0;
        var layers = new VkLayerProperties[count];
        fixed (VkLayerProperties* to = layers)
        {
            vkEnumerateInstanceLayerProperties(&count, to);
            for (int i = 0; i < count; i++)
                if (Marshal.PtrToStringUTF8((nint)to[i].layerName) == Layer) return layers[i].specVersion;
        }
        return 0;
    }

    private static nint Of(VkInstance instance, string name)
    {
        nint utf8 = Marshal.StringToCoTaskMemUTF8(name);
        nint found = ((delegate* unmanaged<VkInstance, byte*, nint>)Loader)(instance, (byte*)utf8);
        Marshal.FreeCoTaskMem(utf8);
        return found != 0 ? found : throw new InvalidOperationException($"This Vulkan has no {name}.");
    }

    private nint Of(string name) => Of(_instance, name);

    private static void Check(VkResult result)
    {
        if (result < 0) throw new InvalidOperationException($"Vulkan: {result}");
    }
}
