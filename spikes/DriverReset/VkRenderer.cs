using System.Runtime.InteropServices;
using HultUI.Platform.SDL3;
using SDL;
using Vortice.Vulkan;
using static SDL.SDL3;
using static Vortice.Vulkan.Vulkan;

namespace DriverReset;

/// <summary>An instance, device and swapchain for a window, made and destroyed in the order of
/// SdlVulkanHost, and an image of some size that a frame is copied from.</summary>
internal sealed unsafe class VkRenderer
{
    private const uint Side = 1024;

    public SDL_Window* Window { get; private init; }
    private readonly VulkanCommands _vk = new();
    private VkInstance _instance;
    private VkSurfaceKHR _surface;
    private VkPhysicalDevice _gpu;
    private uint _family;
    private VkDevice _device;
    private VkQueue _queue;
    private VkSwapchainKHR _swapchain;
    private VkImage[] _images = [];
    private VkExtent2D _extent;
    private VkCommandPool _pool;
    private VkCommandBuffer _commands;
    private VkFence _acquired, _done;
    private VkImage _image;
    private VkBuffer _buffer;
    private VkDeviceMemory _imageMemory, _bufferMemory;
    private delegate* unmanaged<VkCommandBuffer, VkImage, VkImageLayout, float*, uint, VkImageSubresourceRange*, void> _clear;
    private delegate* unmanaged<VkCommandBuffer, VkImage, VkImageLayout, VkImage, VkImageLayout, uint, VkImageBlit*, VkFilter, void> _blit;

    /// <summary>The call that failed, or null.</summary>
    public string? Lost { get; private set; }

    public static VkRenderer? Create(SDL_Window* window)
    {
        var made = new VkRenderer { Window = window };
        if (made.MakeInstance() && made.MakeDevice()) return made;
        made.Destroy();
        return null;
    }

    /// <summary>A new device of the instance there is.</summary>
    public bool MakeDeviceAgain()
    {
        DestroyDevice();
        Lost = null;
        return MakeDevice();
    }

    private static bool Ok(string what, Func<VkResult> call) => Log.Step(what, call) == VkResult.Success;

    private bool MakeInstance()
    {
        if (!Ok("vkInitialize", () => vkInitialize())) return false;
        uint count = 0;
        var wanted = SDL_Vulkan_GetInstanceExtensions(&count);
        var names = new string[count];
        for (int i = 0; i < count; i++) names[i] = Marshal.PtrToStringUTF8((nint)wanted[i]) ?? "";
        if (!Ok("vkCreateInstance", () =>
        {
            var app = new VkApplicationInfo { apiVersion = VkVersion.Version_1_2 };
            using var extensions = new VkStringArray(names);
            var info = new VkInstanceCreateInfo
            {
                pApplicationInfo = &app, enabledExtensionCount = extensions.Length, ppEnabledExtensionNames = extensions,
            };
            VkInstance instance;
            var result = vkCreateInstance(&info, &instance);
            _instance = instance;
            return result;
        })) return false;
        _vk.LoadInstance(_instance);
        return Log.Step("SDL_Vulkan_CreateSurface", () =>
        {
            ulong surface = 0;
            bool made = SDL_Vulkan_CreateSurface(Window, (VkInstance_T*)_instance.Handle, null, (VkSurfaceKHR_T**)&surface);
            _surface = new VkSurfaceKHR(surface);
            return made ? "made" : $"FAILED {SDL_GetError()}";
        }).StartsWith('m') && Ok("vkEnumeratePhysicalDevices", PickGpu);
    }

    private VkResult PickGpu()
    {
        uint count = 8;
        var all = stackalloc VkPhysicalDevice[8];
        var result = _vk.EnumeratePhysicalDevices(_instance, &count, all);
        if (result < 0) return result;
        var family = stackalloc VkQueueFamilyProperties[16];
        for (int i = 0; i < count; i++)
        {
            var about = new VkPhysicalDeviceProperties();
            _vk.GetPhysicalDeviceProperties(all[i], &about);
            uint families = 16;
            _vk.GetQueueFamilyProperties(all[i], &families, family);
            for (uint f = 0; f < families; f++)
            {
                uint shows = 0;
                if ((family[f].queueFlags & VkQueueFlags.Graphics) == 0
                    || _vk.GetSurfaceSupport(all[i], f, _surface, &shows) != VkResult.Success || shows == 0) continue;
                if (_gpu.IsNull || about.deviceType == VkPhysicalDeviceType.DiscreteGpu)
                {
                    (_gpu, _family) = (all[i], f);
                    Log.Say($"  {Marshal.PtrToStringUTF8((nint)about.deviceName)}");
                }
                break;
            }
        }
        return _gpu.IsNull ? VkResult.ErrorInitializationFailed : VkResult.Success;
    }

    private bool MakeDevice()
    {
        if (!Ok("vkCreateDevice", () =>
        {
            float priority = 1;
            var queue = new VkDeviceQueueCreateInfo { queueFamilyIndex = _family, queueCount = 1, pQueuePriorities = &priority };
            using var extensions = new VkStringArray(["VK_KHR_swapchain"]);
            var info = new VkDeviceCreateInfo
            {
                queueCreateInfoCount = 1, pQueueCreateInfos = &queue,
                enabledExtensionCount = extensions.Length, ppEnabledExtensionNames = extensions,
            };
            VkDevice device;
            var result = _vk.CreateDevice(_gpu, &info, 0, &device);
            _device = result == VkResult.Success ? device : default;
            return result;
        })) return false;
        _vk.LoadDevice(_device);
        _clear = (delegate* unmanaged<VkCommandBuffer, VkImage, VkImageLayout, float*, uint, VkImageSubresourceRange*, void>)
            _vk.Resolve("vkCmdClearColorImage", 0, _device.Handle);
        _blit = (delegate* unmanaged<VkCommandBuffer, VkImage, VkImageLayout, VkImage, VkImageLayout, uint, VkImageBlit*, VkFilter, void>)
            _vk.Resolve("vkCmdBlitImage", 0, _device.Handle);
        VkQueue made;
        _vk.GetDeviceQueue(_device, _family, 0, &made);
        _queue = made;
        return Ok("vkCreateSwapchainKHR", MakeSwapchain) && Ok("images and buffers", MakeMemory);
    }

    private VkResult MakeSwapchain()
    {
        var can = new VkSurfaceCapabilitiesKHR();
        var result = _vk.GetSurfaceCapabilities(_gpu, _surface, &can);
        if (result != VkResult.Success) return result;
        uint count = 32;
        var formats = stackalloc VkSurfaceFormatKHR[32];
        result = _vk.GetSurfaceFormats(_gpu, _surface, &count, formats);
        if (result < 0) return result;
        int w, h;
        SDL_GetWindowSizeInPixels(Window, &w, &h);
        _extent = can.currentExtent.width == uint.MaxValue ? new VkExtent2D((uint)w, (uint)h) : can.currentExtent;
        var info = new VkSwapchainCreateInfoKHR
        {
            surface = _surface, minImageCount = Math.Max(3, can.minImageCount),
            imageFormat = formats[0].format, imageColorSpace = formats[0].colorSpace, imageExtent = _extent,
            imageArrayLayers = 1, imageUsage = VkImageUsageFlags.TransferDst | VkImageUsageFlags.ColorAttachment,
            imageSharingMode = VkSharingMode.Exclusive, preTransform = can.currentTransform,
            compositeAlpha = VkCompositeAlphaFlagsKHR.Opaque, presentMode = VkPresentModeKHR.Fifo, clipped = true,
        };
        VkSwapchainKHR swapchain;
        result = _vk.CreateSwapchain(_device, &info, 0, &swapchain);
        if (result != VkResult.Success) return result;
        _swapchain = swapchain;
        count = 0;
        _vk.GetSwapchainImages(_device, swapchain, &count, null);
        _images = new VkImage[count];
        fixed (VkImage* images = _images) return _vk.GetSwapchainImages(_device, swapchain, &count, images);
    }

    private VkResult MakeMemory()
    {
        var poolInfo = new VkCommandPoolCreateInfo { queueFamilyIndex = _family, flags = VkCommandPoolCreateFlags.ResetCommandBuffer };
        VkCommandPool pool;
        var result = _vk.CreateCommandPool(_device, &poolInfo, 0, &pool);
        if (result != VkResult.Success) return result;
        _pool = pool;
        var commandInfo = new VkCommandBufferAllocateInfo { commandPool = pool, level = VkCommandBufferLevel.Primary, commandBufferCount = 1 };
        VkCommandBuffer commands;
        if ((result = _vk.AllocateCommandBuffers(_device, &commandInfo, &commands)) != VkResult.Success) return result;
        _commands = commands;
        var fenceInfo = new VkFenceCreateInfo();
        VkFence fence;
        if ((result = _vk.CreateFence(_device, &fenceInfo, 0, &fence)) != VkResult.Success) return result;
        _acquired = fence;
        if ((result = _vk.CreateFence(_device, &fenceInfo, 0, &fence)) != VkResult.Success) return result;
        _done = fence;

        var imageInfo = new VkImageCreateInfo
        {
            imageType = VkImageType.Image2D, format = VkFormat.R8G8B8A8Unorm, extent = new VkExtent3D(Side, Side, 1),
            mipLevels = 1, arrayLayers = 1, samples = VkSampleCountFlags.Count1, tiling = VkImageTiling.Optimal,
            usage = VkImageUsageFlags.TransferSrc | VkImageUsageFlags.TransferDst, sharingMode = VkSharingMode.Exclusive,
        };
        VkImage image;
        if ((result = _vk.CreateImage(_device, &imageInfo, 0, &image)) != VkResult.Success) return result;
        _image = image;
        var needs = new VkMemoryRequirements();
        _vk.GetImageMemoryRequirements(_device, image, &needs);
        if ((result = Allocate(needs, VkMemoryPropertyFlags.DeviceLocal, out _imageMemory)) != VkResult.Success) return result;
        if ((result = _vk.BindImageMemory(_device, image, _imageMemory, 0)) != VkResult.Success) return result;

        var bufferInfo = new VkBufferCreateInfo { size = 4, usage = VkBufferUsageFlags.TransferDst, sharingMode = VkSharingMode.Exclusive };
        VkBuffer buffer;
        if ((result = _vk.CreateBuffer(_device, &bufferInfo, 0, &buffer)) != VkResult.Success) return result;
        _buffer = buffer;
        _vk.GetBufferMemoryRequirements(_device, buffer, &needs);
        if ((result = Allocate(needs, VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent, out _bufferMemory)) != VkResult.Success)
            return result;
        return _vk.BindBufferMemory(_device, buffer, _bufferMemory, 0);
    }

    private VkResult Allocate(VkMemoryRequirements needs, VkMemoryPropertyFlags wanted, out VkDeviceMemory memory)
    {
        var all = new VkPhysicalDeviceMemoryProperties();
        _vk.GetMemoryProperties(_gpu, &all);
        uint type = 0;
        while (type < all.memoryTypeCount && ((needs.memoryTypeBits & 1u << (int)type) == 0
            || (all.memoryTypes[(int)type].propertyFlags & wanted) != wanted)) type++;
        var info = new VkMemoryAllocateInfo { allocationSize = needs.size, memoryTypeIndex = type };
        VkDeviceMemory made;
        var result = _vk.AllocateMemory(_device, &info, 0, &made);
        memory = made;
        return result;
    }

    private bool Fine(string what, VkResult result)
    {
        if (result >= 0) return true;
        Lost ??= $"{what}: {result}";
        return false;
    }

    /// <summary>A frame in one colour, and its pixel read back into <paramref name="read"/>.</summary>
    public bool Draw((byte R, byte G, byte B) color, out (byte, byte, byte) read)
    {
        read = default;
        uint index = 0;
        var fence = _acquired;
        if (!Fine(Log.Doing = "vkAcquireNextImageKHR", _vk.AcquireNextImage(_device, _swapchain, 2_000_000_000, default, fence, &index))) return false;
        if (!Fine(Log.Doing = "vkWaitForFences(acquire)", _vk.WaitForFences(_device, 1, &fence, 1, 2_000_000_000))) return false;
        if (!Fine("vkResetFences", _vk.ResetFences(_device, 1, &fence))) return false;

        var begin = new VkCommandBufferBeginInfo { flags = VkCommandBufferUsageFlags.OneTimeSubmit };
        _vk.BeginCommandBuffer(_commands, &begin);
        var target = _images[index];
        To(_image, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal);
        var range = new VkImageSubresourceRange(VkImageAspectFlags.Color, 0, 1, 0, 1);
        float* rgba = stackalloc float[] { color.R / 255f, color.G / 255f, color.B / 255f, 1 };
        _clear(_commands, _image, VkImageLayout.TransferDstOptimal, rgba, 1, &range);
        To(_image, VkImageLayout.TransferDstOptimal, VkImageLayout.TransferSrcOptimal);
        To(target, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal);
        var layers = new VkImageSubresourceLayers(VkImageAspectFlags.Color, 0, 0, 1);
        var blit = new VkImageBlit { srcSubresource = layers, dstSubresource = layers };
        blit.srcOffsets[1] = new VkOffset3D((int)Side, (int)Side, 1);
        blit.dstOffsets[1] = new VkOffset3D((int)_extent.width, (int)_extent.height, 1);
        _blit(_commands, _image, VkImageLayout.TransferSrcOptimal, target, VkImageLayout.TransferDstOptimal, 1, &blit, VkFilter.Nearest);
        To(target, VkImageLayout.TransferDstOptimal, VkImageLayout.PresentSrcKHR);
        var copy = new VkBufferImageCopy { imageSubresource = layers, imageExtent = new VkExtent3D(1, 1, 1) };
        _vk.CmdCopyImageToBuffer(_commands, _image, VkImageLayout.TransferSrcOptimal, _buffer, 1, &copy);
        _vk.EndCommandBuffer(_commands);

        var commands = _commands;
        var submit = new VkSubmitInfo { commandBufferCount = 1, pCommandBuffers = &commands };
        fence = _done;
        if (!Fine(Log.Doing = "vkQueueSubmit", _vk.QueueSubmit(_queue, 1, &submit, fence))) return false;
        if (!Fine(Log.Doing = "vkWaitForFences(frame)", _vk.WaitForFences(_device, 1, &fence, 1, 2_000_000_000))) return false;
        if (!Fine("vkResetFences", _vk.ResetFences(_device, 1, &fence))) return false;
        void* mapped;
        if (!Fine("vkMapMemory", _vk.MapMemory(_device, _bufferMemory, 0, 4, 0, &mapped))) return false;
        read = (((byte*)mapped)[0], ((byte*)mapped)[1], ((byte*)mapped)[2]);
        _vk.UnmapMemory(_device, _bufferMemory);

        var swapchain = _swapchain;
        var present = new VkPresentInfoKHR { swapchainCount = 1, pSwapchains = &swapchain, pImageIndices = &index };
        return Fine(Log.Doing = "vkQueuePresentKHR", _vk.QueuePresent(_queue, &present));
    }

    private void To(VkImage image, VkImageLayout from, VkImageLayout to)
    {
        var barrier = new VkImageMemoryBarrier
        {
            oldLayout = from, newLayout = to, image = image,
            srcAccessMask = VkAccessFlags.MemoryWrite, dstAccessMask = VkAccessFlags.MemoryRead | VkAccessFlags.MemoryWrite,
            srcQueueFamilyIndex = uint.MaxValue, dstQueueFamilyIndex = uint.MaxValue,
            subresourceRange = new VkImageSubresourceRange(VkImageAspectFlags.Color, 0, 1, 0, 1),
        };
        _vk.CmdPipelineBarrier(_commands, VkPipelineStageFlags.AllCommands, VkPipelineStageFlags.AllCommands, 0, 0, 0, 0, 0, 1, &barrier);
    }

    /// <summary>At rest: whether the device is still there.</summary>
    public bool Ask() => Fine(Log.Doing = "vkQueueWaitIdle", _vk.QueueWaitIdle(_queue));

    private void DestroyDevice()
    {
        if (_device.IsNull) return;
        Log.Step("vkDeviceWaitIdle", () => _vk.DeviceWaitIdle(_device));
        Log.Step("destroy images and buffers", () =>
        {
            _vk.DestroyImage(_device, _image, 0);
            _vk.FreeMemory(_device, _imageMemory, 0);
            _vk.DestroyBuffer(_device, _buffer, 0);
            _vk.FreeMemory(_device, _bufferMemory, 0);
            _vk.DestroyFence(_device, _acquired, 0);
            _vk.DestroyFence(_device, _done, 0);
            _vk.DestroyCommandPool(_device, _pool, 0);
        });
        Log.Step("vkDestroySwapchainKHR", () => _vk.DestroySwapchain(_device, _swapchain, 0));
        Log.Step("vkDestroyDevice", () => _vk.DestroyDevice(_device, 0));
        (_device, _swapchain, _image, _buffer, _imageMemory, _bufferMemory) = (default, default, default, default, default, default);
        (_acquired, _done, _pool) = (default, default, default);
    }

    public void Destroy()
    {
        DestroyDevice();
        if (!_surface.IsNull) Log.Step("vkDestroySurfaceKHR", () => _vk.DestroySurface(_instance, _surface, 0));
        if (!_instance.IsNull) Log.Step("vkDestroyInstance", () => _vk.DestroyInstance(_instance, 0));
        (_surface, _instance, _gpu) = (default, default, default);
    }
}
