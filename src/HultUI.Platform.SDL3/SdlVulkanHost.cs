using System.Runtime.InteropServices;
using HultUI.Core.DevTools;
using HultUI.Core.Rendering;
using SDL;
using Vortice.Vulkan;
using static SDL.SDL3;
using static Vortice.Vulkan.Vulkan;

namespace HultUI.Platform.SDL3;

/// <summary>
/// A Vulkan device and swapchain for an SDL window — the platform half of
/// <see cref="IVulkanSurfaceHost"/>, and phase 1 of <c>docs/design/HDR.md</c>.
///
/// <para><b>Synchronisation: measured, and left alone.</b> This used to wait the queue idle
/// after Skia submitted — a real stall, and the reason the class once said it cost a frame's
/// GPU work per frame. That half is gone: the present-transition submit signals a semaphore
/// and <c>vkQueuePresentKHR</c> waits on it, which is the ordering the drain was paying for.
/// What remains is the acquire, which still uses a <i>fence</i> because SkiaSharp 3.119.2
/// exposes no <c>GRFlushInfo</c> and no <c>GRBackendSemaphore</c> — the only native entry
/// points its binding has are <c>gr_direct_context_flush</c> and <c>flush_and_submit</c>,
/// neither taking flush info — so there is nothing to hand a semaphore to.</para>
///
/// <para><b>That fence costs 0.0064 ms a frame</b>, measured over 120 frames of continuous
/// animation paced to a 120 Hz display: six microseconds, or eight hundredths of one per
/// cent of the frame. Replacing it with a semaphore would move six microseconds from the CPU
/// to the GPU. The residual cost against the GL path is about 0.15 to 0.25 ms a frame, which
/// shows only on operations small enough for it to matter — <c>select row</c> 0.43 against
/// 0.59 ms, <c>clear</c> 0.27 against 0.41 — and is invisible on anything layout-bound
/// (<c>create 10,000</c>: 316.6 against 319.8). That is consistent with the things this
/// backend does that GL does not: command-buffer submits of its own around Skia's, because
/// there is no way to tell Skia an image's layout. The same binding limitation as the
/// semaphore, and not a stall.</para>
///
/// <para><b>Layouts at both ends of a frame.</b> The present transition moves the image to
/// PRESENT_SRC_KHR behind Skia's back, and when the renderer asks, a barrier moves the acquired
/// image back to COLOR_ATTACHMENT_OPTIMAL (<see cref="TransitionAcquiredImage"/>), the layout Skia
/// left it in, at the head of Skia's first submit of the frame. That is what lets the renderer keep
/// one render target per image for the swapchain's life rather than wrap every frame (2,048
/// bytes, an image view and a framebuffer a frame): see <see cref="SetSwapchainReleasing"/>.</para>
/// </summary>
internal sealed unsafe partial class SdlVulkanHost : IVulkanSurfaceHost, IVulkanPictureHost, IDisposable
{
    private const ulong NoTimeout = ulong.MaxValue;

    /// <summary>
    /// <c>HULTUI_VULKAN_F16</c> as an override rather than a switch: 1 forces the half-float
    /// surface on, 0 forces it off, and unset leaves the decision to the display and what is on
    /// it: half-float only while an HDR video is shown on an HDR display
    /// (<see cref="VulkanSwapchainChoice.WantsWideColor"/>). The override stays because a machine
    /// whose HDR state is reported wrongly should still be drivable, and because forcing it on an
    /// SDR display is how the conversion gets tested without changing monitor settings.
    /// </summary>
    private static readonly bool? WideColorOverride =
        Environment.GetEnvironmentVariable("HULTUI_VULKAN_F16") switch
        {
            "1" => true,
            "0" => false,
            _ => null,
        };

    /// <summary>
    /// <c>HULTUI_VULKAN_PRESENT</c> pins the present mode to <c>immediate</c>, <c>mailbox</c>
    /// or <c>fifo</c>; unset leaves the choice to <see cref="ChoosePresentMode"/>.
    ///
    /// <para>It exists to compare present modes. IMMEDIATE let the compositor stretch a
    /// window's old contents during an edge drag, which is why MAILBOX is the default. A mode
    /// this surface does not offer is ignored rather than fatal — the point is to compare, not
    /// to insist.</para>
    /// </summary>
    private static readonly VkPresentModeKHR? PresentModeOverride =
        Environment.GetEnvironmentVariable("HULTUI_VULKAN_PRESENT")?.ToLowerInvariant() switch
        {
            "immediate" => VkPresentModeKHR.Immediate,
            "mailbox" => VkPresentModeKHR.Mailbox,
            "fifo" => VkPresentModeKHR.Fifo,
            "fifo-relaxed" or "fiforelaxed" => VkPresentModeKHR.FifoRelaxed,
            _ => null,
        };

    /// <summary>
    /// Whether the swapchain is allocated larger than the window and presented un-scaled, through
    /// <c>VK_KHR_swapchain_maintenance1</c>. <b>By default only while the window is being sized by
    /// a drag</b> (Windows); <c>HULTUI_VULKAN_FIXED_EXTENT=1</c> always, <c>=0</c> never.
    ///
    /// <para>It does what it was built for. Rebuilding three half-float images for every size a
    /// dragged window passes through is what a resize costs — 32 of a 37 ms step in Aperture and
    /// Reel (GL apps take 4.6), 122 rebuilds and roughly 5 GB of allocation churn across one drag
    /// — and over-allocating to a 256-pixel bucket rebuilds only when a bucket is crossed. It also
    /// removes the resize stretch <i>structurally</i> rather than by racing: with ONE_TO_ONE the
    /// compositor has nothing to scale, and even IMMEDIATE, which stretched 18 frames in 150 with
    /// an exact-size swapchain, stretched 0 in 150 with this on.</para>
    ///
    /// <para><b>And it costs 4K HDR playback about 70% more CPU: 91–95 ms/s against 48–63</b>,
    /// measured three times against GL as a drift reference. A swapchain whose extent matches
    /// the window can be handed to the compositor directly; one that does not appears to lose
    /// that path and be copied instead. Video runs for hours and a drag lasts a second, so the
    /// swapchain is over-allocated only between the first size change inside Win32's modal
    /// size/move loop and the end of the loop, which rebuilds it at the window's exact size
    /// (<see cref="SizeMoveStarted"/>, <see cref="SizeMoveEnded"/>). A title-bar move runs the same
    /// loop and over-allocates nothing; snap and maximize do not run it and rebuild exact.</para>
    ///
    /// <para><b>A swapchain larger than its window is SUBOPTIMAL</b>, and NVIDIA (610) says so on
    /// every present. Answered with a rebuild, as an exact swapchain's SUBOPTIMAL is, this built
    /// the over-allocated swapchain again every frame: 57 ms a step of a drag against 37 without
    /// it. A one-to-one swapchain the window still fits now keeps going
    /// (<see cref="VulkanSwapchainChoice.KeepSuboptimal"/>).</para>
    /// </summary>
    private static readonly bool? FixedExtentOverride =
        Environment.GetEnvironmentVariable("HULTUI_VULKAN_FIXED_EXTENT") switch
        {
            "1" => true,
            "0" => false,
            _ => null,
        };

    /// <summary>Whether the instance got the surface-maintenance pair, so present-scaling
    /// capabilities can be asked for at all.</summary>
    private bool _surfaceMaintenanceEnabled;

    /// <summary>Whether the device got <c>swapchain_maintenance1</c> and the surface really
    /// offers ONE_TO_ONE with MIN gravity. Only then may the swapchain outsize the window.</summary>
    private bool _oneToOneAvailable;

    /// <summary>Whether the swapchain in use was built with ONE_TO_ONE scaling, and so may be
    /// larger than the window. Only such a swapchain may be kept by a resize or a SUBOPTIMAL.</summary>
    private bool _builtOneToOne;

    /// <summary>Win32's modal size/move loop, as the window reports it (Windows only; always
    /// <see cref="VulkanSwapchainChoice.SizeMoveLoop.None"/> elsewhere).</summary>
    private VulkanSwapchainChoice.SizeMoveLoop _sizeMoveLoop;

    /// <summary>Whether a swapchain built now is over-allocated and shown one-to-one; see
    /// <see cref="VulkanSwapchainChoice.OverAllocate"/>.</summary>
    private bool OverAllocating =>
        VulkanSwapchainChoice.OverAllocate(_oneToOneAvailable, FixedExtentOverride, _sizeMoveLoop);

    /// <summary>
    /// Win32's modal size/move loop started (<c>WM_ENTERSIZEMOVE</c>). Nothing is rebuilt here: the
    /// first size change inside the loop builds the over-allocated swapchain, so a move, which
    /// changes no size, costs nothing.
    /// </summary>
    public void SizeMoveStarted(VulkanSwapchainChoice.SizeMoveLoop loop) => _sizeMoveLoop = loop;

    /// <summary>Whether the window is inside Win32's modal size/move loop.</summary>
    public bool InSizeMoveLoop => _sizeMoveLoop != VulkanSwapchainChoice.SizeMoveLoop.None;

    /// <summary>
    /// The loop ended (<c>WM_EXITSIZEMOVE</c>). A swapchain the drag left over-allocated is rebuilt
    /// at the window's exact size, so the window presents on the compositor's direct path again
    /// (see <see cref="FixedExtentOverride"/>); the renderer's targets over its images go first, as
    /// for any rebuild. Returns whether it rebuilt, and so whether a frame is owed.
    /// </summary>
    public bool SizeMoveEnded()
    {
        _sizeMoveLoop = VulkanSwapchainChoice.SizeMoveLoop.None;
        if (_disposed || !VulkanSwapchainChoice.RebuildWhenSizeMoveEnds(!_swapchain.IsNull, _builtOneToOne, OverAllocating))
            return false;
        Rebuild(_widthPx, _heightPx, force: true);
        return !IsLost;
    }

    /// <summary>The extent the swapchain images were actually allocated at, which is at least
    /// the window's and may be larger. The window size is <see cref="_widthPx"/>.</summary>
    private int _allocWidthPx;
    private int _allocHeightPx;

    /// <summary>Whether this window's display is in HDR mode. Set by the window, which is
    /// the thing that can ask SDL, and refreshed when the window changes display.</summary>
    public bool DisplayIsHdr { get; set; }

    /// <summary>Whether an HDR picture is on screen, as the renderer last said
    /// (<see cref="SetHdrPictureShown"/>). None at start: a window opens on its chrome.</summary>
    private bool _hdrPictureShown;

    /// <summary>The wish changed the format, and the swapchain is rebuilt at the next acquire.</summary>
    private bool _formatSwitchOwed;

    /// <summary>The first present after such a rebuild is timed, for HULTUI_STARTUP.</summary>
    private bool _timeSwitchPresent;

    private bool WantsWideColor =>
        VulkanSwapchainChoice.WantsWideColor(WideColorOverride, DisplayIsHdr, _hdrPictureShown);

    /// <summary>
    /// Whether an HDR picture is on screen now, from the renderer after a frame that changed it. A
    /// change of wish that changes the format rebuilds the swapchain at the next acquire, so the
    /// frame drawn next is the first on the new one, and returns true: that frame is owed. An SDR
    /// display, or <c>HULTUI_VULKAN_F16</c>, wishes the same either way and asks the surface nothing.
    /// </summary>
    public bool SetHdrPictureShown(bool shown)
    {
        if (shown == _hdrPictureShown) return _formatSwitchOwed;
        _hdrPictureShown = shown;
        // No swapchain (a minimized window): the one built at the restore chooses with the new wish.
        if (_disposed || IsLost || _swapchain.IsNull) return false;
        bool rebuild;
        try
        {
            rebuild = !VulkanSwapchainChoice.FormatStillChosen(_formatChosenForWide, WantsWideColor)
                && ChooseFormat(out _, trace: false) != _format;
        }
        catch (VulkanFailureException e)
        {
            Lose(e.Message);
            return false;
        }
        _formatSwitchOwed = rebuild;
        StartupTrace.Mark($"vulkan hdr picture {(shown ? "shown" : "gone")}: " +
            (rebuild ? $"rebuilding for {(WantsWideColor ? "scRGB" : "sRGB")}" : "format unchanged"));
        return rebuild;
    }

    /// <summary>
    /// Whether the instance has <c>VK_EXT_swapchain_colorspace</c>. Without it
    /// <c>SRGB_NONLINEAR</c> is the only colour space a swapchain may use, whatever the surface
    /// lists — so scRGB is never chosen, however much it is wanted.
    /// </summary>
    private bool _colorSpaceExtensionEnabled;

    // VkImageUsageFlagBits, spelled out because getting these wrong is invisible: an
    // earlier version had 0x04 commented as TRANSFER_SRC when it is SAMPLED, and the
    // swapchain went without the one bit Skia actually requires.
    private const uint UsageTransferSrc = 0x01;
    private const uint UsageTransferDst = 0x02;
    private const uint UsageSampled = 0x04;
    private const uint UsageColorAttachment = 0x10;

    /// <summary>
    /// What the swapchain images are created with, and what Skia is told they have.
    ///
    /// <para><b>TRANSFER_SRC is not optional.</b> Skia refuses to make a surface over a
    /// render target without it — <c>SKSurface.Create</c> returns null and says nothing —
    /// and the bisect in spikes/HdrInterop proves it: identical in every other respect,
    /// 0x17 succeeds and 0x16 fails. COLOR_ATTACHMENT alone fails too.</para>
    /// </summary>
    private const uint SwapchainUsage =
        UsageColorAttachment | UsageTransferSrc | UsageTransferDst | UsageSampled;

    /// <summary>This host's Vulkan commands, resolved against its own instance and device —
    /// see <see cref="VulkanCommands"/> for why it is not shared.</summary>
    private readonly VulkanCommands _vk = new();

    private VkInstance _instance;
    private VkSurfaceKHR _surface;
    private VkPhysicalDevice _physicalDevice;
    private VkDevice _device;
    private VkQueue _queue;
    private uint _queueFamily;

    private VkSwapchainKHR _swapchain;
    private VkImage[] _images = [];

    /// <summary>Signalled when this image's frame has finished drawing; the present waits on
    /// it. One per image rather than one shared, because the previous frame's signal must not
    /// still be pending when the next frame wants to signal it — and re-acquiring an image is
    /// the point at which the presentation engine says its last use is done.</summary>
    private VkSemaphore[] _renderFinished = [];

    /// <summary>The layout-transition command buffer for each image, recorded fresh each
    /// frame. Kept rather than allocated and freed per frame: freeing a command buffer that
    /// may still be executing is undefined, and without the queue drain it often is.</summary>
    private VkCommandBuffer[] _presentCmd = [];

    /// <summary>The acquire barrier's command buffer for each image (<see cref="RecordAcquireBarrier"/>),
    /// kept for the same reason as <see cref="_presentCmd"/>.</summary>
    private VkCommandBuffer[] _acquireCmd = [];

    /// <summary>Called before the swapchain's images are destroyed; see
    /// <see cref="SetSwapchainReleasing"/>.</summary>
    private Action? _swapchainReleasing;

    private VkFormat _format = VkFormat.B8G8R8A8Unorm;

    /// <summary>The wide-colour wish <see cref="_format"/> was chosen for, so a resize that keeps the
    /// swapchain need not ask the surface again; null after a display change (see
    /// <see cref="VulkanSwapchainChoice.FormatStillChosen"/>).</summary>
    private bool? _formatChosenForWide;
    private VkColorSpaceKHR _colorSpace = VkColorSpaceKHR.SrgbNonLinear;
    private VkPresentModeKHR _presentMode = VkPresentModeKHR.Fifo;
    private VkCommandPool _pool;
    private VkFence _acquireFence;

    private uint _usage;
    private uint _acquiredIndex;
    private bool _haveAcquired;
    private int _widthPx;
    private int _heightPx;
    private bool _disposed;

    public nint Instance => _instance.Handle;
    public nint PhysicalDevice => _physicalDevice.Handle;
    public nint Device => _device.Handle;
    public nint GraphicsQueue => _queue.Handle;
    public uint GraphicsQueueFamily => _queueFamily;
    public uint ApiVersion => (uint)VkVersion.Version_1_2;
    public int ImageCount => _images.Length;
    public int WidthPx => _widthPx;
    public int HeightPx => _heightPx;

    public string DeviceName { get; private set; } = "";

    public string[] EnabledInstanceExtensions { get; private set; } = [];
    public string[] EnabledDeviceExtensions { get; private set; } = ["VK_KHR_swapchain"];

    /// <summary>
    /// What a device needs before an image of its can be handed to OpenGL — phase 4.
    ///
    /// <para>Asked for whenever the driver has them, not when a video is opened: a device
    /// cannot gain an extension afterwards, and whether this window will ever play one is
    /// not knowable at start-up. Unused, they cost nothing. The platform half differs
    /// because the handle does: Windows shares an <c>HANDLE</c> and Linux a file
    /// descriptor.</para>
    ///
    /// <para>Dedicated allocation is not formally required and is asked for anyway — every
    /// vendor's documentation wants it here, and the drivers that misbehave without it do so
    /// silently.</para>
    /// </summary>
    private static string[] InteropDeviceExtensions => OperatingSystem.IsWindows()
        ? ["VK_KHR_external_memory", "VK_KHR_external_memory_win32", "VK_KHR_dedicated_allocation"]
        : ["VK_KHR_external_memory", "VK_KHR_external_memory_fd", "VK_KHR_dedicated_allocation"];

    /// <summary>
    /// What ordering GL's writes against Vulkan's reads without stalling the CPU needs.
    ///
    /// <para>Asked for separately from the memory extensions and allowed to be absent: a driver
    /// that shares an image but not a semaphore still works, it just pays <c>glFinish</c> —
    /// which on a 4K decode is 0.74 to 5.33 ms a frame, so this is worth asking for.</para>
    /// </summary>
    private static string[] SemaphoreDeviceExtensions => OperatingSystem.IsWindows()
        ? ["VK_KHR_external_semaphore", "VK_KHR_external_semaphore_win32"]
        : ["VK_KHR_external_semaphore", "VK_KHR_external_semaphore_fd"];

    /// <summary>Whether the semaphore extensions were enabled too. False falls back to
    /// <c>glFinish</c>, which is correct and costs the CPU.</summary>
    private bool _semaphoreExtensionsEnabled;

    /// <summary>Whether every one of those was actually enabled. False means no interop, and
    /// a video on this window goes the software route instead.</summary>
    private bool _interopExtensionsEnabled;

    /// <summary>Kept alive for the renderer's lifetime — Skia holds the pointer.</summary>
    private nint _features2;
    public nint PhysicalDeviceFeatures2 => _features2;

    /// <summary>Set by the window, which is the thing that knows which display it is on.</summary>
    public float SdrWhiteScale { get; set; } = 1f;

    /// <summary>Set by the window, which knows which compositor it is under.</summary>
    public bool SdrIsGamma22 { get; set; }

    /// <summary>
    /// The display's peak luminance: set by the window from what the display reports, and
    /// overridden by <c>HULTUI_VULKAN_PEAK_NITS</c>.
    ///
    /// <para>Zero means "unknown" rather than "dark", and a producer told zero assumes rather
    /// than believes.</para>
    /// </summary>
    public float DisplayPeakNits
    {
        get => PeakOverride > 0f ? PeakOverride : _displayPeakNits;
        set => _displayPeakNits = value;
    }

    private float _displayPeakNits;

    private static readonly float PeakOverride =
        float.TryParse(Environment.GetEnvironmentVariable("HULTUI_VULKAN_PEAK_NITS"),
            System.Globalization.CultureInfo.InvariantCulture, out float nits) && nits > 0f
            ? nits : 0f;

    /// <inheritdoc />
    /// <remarks>
    /// <c>vkQueueSubmit</c> comes back as <see cref="RendererSubmit"/>, which puts an acquire barrier
    /// the renderer asked for and the host still owes ahead of the renderer's own work
    /// (<see cref="TransitionAcquiredImage"/>). Skia resolves it for its device, and every window has
    /// a device of its own, so the trampoline finds its host by the queue.
    /// </remarks>
    public nint GetProcedureAddress(string name, nint instance, nint device)
    {
        nint address = _vk.Resolve(name, instance, device);
        if (address == 0 || name != "vkQueueSubmit" || _queue.IsNull) return address;
        RendererQueues[_queue.Handle] = this;
        _rendererSubmitsPassHere = true;
        return (nint)(delegate* unmanaged<VkQueue, uint, VkSubmitInfo*, VkFence, VkResult>)&RendererSubmit;
    }

    /// <summary>The host of each queue the renderer submits on through <see cref="RendererSubmit"/>;
    /// a host leaves once its device is destroyed.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, SdlVulkanHost> RendererQueues = new();

    /// <summary>The renderer resolved <c>vkQueueSubmit</c> here, so an acquire barrier may be owed
    /// until its next submit.</summary>
    private bool _rendererSubmitsPassHere;

    /// <summary>The renderer's <c>vkQueueSubmit</c>, through its host's
    /// <see cref="SubmitForRenderer"/>. No managed exception may leave a function native code calls.</summary>
    [UnmanagedCallersOnly]
    private static VkResult RendererSubmit(VkQueue queue, uint submitCount, VkSubmitInfo* submits, VkFence fence)
    {
        try
        {
            // Always found: registered before the renderer could submit, gone only with the device.
            return RendererQueues.TryGetValue(queue.Handle, out var host)
                ? host.Noted(host.SubmitForRenderer(queue, submitCount, submits, fence), "vkQueueSubmit")
                : VkResult.ErrorInitializationFailed;
        }
        catch (Exception)
        {
            return VkResult.ErrorUnknown;
        }
    }

    /// <summary>
    /// The renderer's submit, with an owed acquire barrier as the first command buffer of its first
    /// batch: ahead of all the renderer's work in it, and no submit of its own. Its own submit just
    /// before, only where the batch cannot carry it (no batch, a long one, or a <c>pNext</c> chain,
    /// which may count the command buffers).
    ///
    /// <para><b>Carried, not submitted alone.</b> mpv's GL draw of a 1080p120 frame, the median of 600
    /// frames in four alternating runs on an 8-bit swapchain: 0.305–0.342 ms with the barrier in
    /// Skia's batch, 0.311–0.351 with it submitted alone just before, 0.309–0.336 with no barrier
    /// (the frame wrapped its own target), and 0.390–0.436 with it submitted when the frame began,
    /// before the draw.</para>
    /// </summary>
    private VkResult SubmitForRenderer(VkQueue queue, uint submitCount, VkSubmitInfo* submits, VkFence fence)
    {
        if (!_haveAcquired || _swapchain.IsNull || !_acquireBarrier.TakeOwed())
            return _vk.QueueSubmit(queue, submitCount, submits, fence);

        var recorded = RecordAcquireBarrier(_acquiredIndex, out var barrier);
        if (recorded != VkResult.Success) return recorded;

        const uint MostCarried = 8;
        if (submitCount == 0 || submitCount > MostCarried || submits[0].pNext != null
            || submits[0].commandBufferCount >= MostCarried)
        {
            var alone = new VkSubmitInfo { commandBufferCount = 1, pCommandBuffers = &barrier };
            var submitted = _vk.QueueSubmit(queue, 1, &alone, VkFence.Null);
            return submitted == VkResult.Success ? _vk.QueueSubmit(queue, submitCount, submits, fence) : submitted;
        }

        uint count = submits[0].commandBufferCount;
        var buffers = stackalloc VkCommandBuffer[(int)count + 1];
        buffers[0] = barrier;
        for (uint i = 0; i < count; i++) buffers[i + 1] = submits[0].pCommandBuffers[i];
        var batches = stackalloc VkSubmitInfo[(int)submitCount];
        for (uint i = 0; i < submitCount; i++) batches[i] = submits[i];
        batches[0].commandBufferCount = count + 1;
        batches[0].pCommandBuffers = buffers;
        return _vk.QueueSubmit(queue, submitCount, batches, fence);
    }

    public static SdlVulkanHost Create(SDL_Window* window, int widthPx, int heightPx, bool displayIsHdr)
    {
        var host = new SdlVulkanHost { DisplayIsHdr = displayIsHdr };
        try
        {
            host.Init(window, widthPx, heightPx);
        }
        catch
        {
            // A driver that is present but unusable fails partway, with an instance and a
            // surface already made. The window falls back to GL and is replaced, so whatever
            // was built has to go now: nothing else holds this host to dispose it later.
            host.Dispose();
            throw;
        }
        return host;
    }

    private void Init(SDL_Window* window, int widthPx, int heightPx)
    {
        Check(vkInitialize(), "vkInitialize");

        // SDL knows which instance extensions this window system needs — VK_KHR_surface plus
        // the platform one — and asking it is the only portable way to find out.
        uint extensionCount = 0;
        var sdlExtensions = SDL_Vulkan_GetInstanceExtensions(&extensionCount);
        if (sdlExtensions is null)
            throw new InvalidOperationException($"SDL_Vulkan_GetInstanceExtensions: {SDL_GetError()}");

        var names = new string[extensionCount];
        for (uint i = 0; i < extensionCount; i++)
            names[i] = Marshal.PtrToStringUTF8((nint)sdlExtensions[i]) ?? "";

        // Without VK_EXT_swapchain_colorspace, SRGB_NONLINEAR is the only colour space a
        // swapchain may legally use — drivers list the others regardless, which makes this
        // easy to leave out and then work by accident on one machine.
        //
        // Enabled whenever the loader has it, not only when wide colour is wanted now: an
        // instance cannot gain an extension later, and the window may be dragged onto an HDR
        // display at any point. An extension that goes unused costs nothing.
        _colorSpaceExtensionEnabled = HasInstanceExtension("VK_EXT_swapchain_colorspace");
        if (_colorSpaceExtensionEnabled)
            names = [.. names, "VK_EXT_swapchain_colorspace"];

        // For a swapchain whose extent may differ from the window's. Both are instance
        // extensions and both are needed: surface_maintenance1 defines the present-scaling
        // capabilities, and they are only reachable through the chained capability query that
        // get_surface_capabilities2 provides. Enabled whenever present, like the colour-space
        // one above — an instance cannot gain an extension later.
        if (HasInstanceExtension("VK_KHR_get_surface_capabilities2")
            && (HasInstanceExtension("VK_KHR_surface_maintenance1")
                || HasInstanceExtension("VK_EXT_surface_maintenance1")))
        {
            names = [.. names, "VK_KHR_get_surface_capabilities2"];
            names = [.. names, HasInstanceExtension("VK_KHR_surface_maintenance1")
                ? "VK_KHR_surface_maintenance1"
                : "VK_EXT_surface_maintenance1"];
            _surfaceMaintenanceEnabled = true;
        }
        EnabledInstanceExtensions = names;

        var appInfo = new VkApplicationInfo { apiVersion = VkVersion.Version_1_2 };
        using var extensions = new VkStringArray(names);
        var instanceInfo = new VkInstanceCreateInfo
        {
            pApplicationInfo = &appInfo,
            enabledExtensionCount = extensions.Length,
            ppEnabledExtensionNames = extensions,
        };
        VkInstance instance;
        Check(vkCreateInstance(&instanceInfo, &instance), "vkCreateInstance");
        _instance = instance;
        _vk.LoadInstance(instance);

        ulong surfaceHandle = 0;
        if (!SDL_Vulkan_CreateSurface(window, (VkInstance_T*)_instance.Handle, null,
                (VkSurfaceKHR_T**)&surfaceHandle))
            throw new InvalidOperationException($"SDL_Vulkan_CreateSurface: {SDL_GetError()}");
        _surface = new VkSurfaceKHR(surfaceHandle);

        PickPhysicalDevice();
        CreateDeviceAndQueue();
        BuildSwapchain(widthPx, heightPx);
        _running = true;
    }

    /// <summary>Whether the loader offers an instance extension, asked before the instance
    /// exists — which is the only time it can be asked and the only time it matters.</summary>
    private static bool HasInstanceExtension(string name)
    {
        uint count = 0;
        if (vkEnumerateInstanceExtensionProperties((byte*)null, &count, null) != VkResult.Success || count == 0)
            return false;

        var properties = stackalloc VkExtensionProperties[(int)count];
        if (vkEnumerateInstanceExtensionProperties((byte*)null, &count, properties) != VkResult.Success)
            return false;

        for (uint i = 0; i < count; i++)
        {
            var have = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)properties[i].extensionName);
            if (string.Equals(have, name, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>
    /// Re-chooses the surface format for the display the window is on now, rebuilding the
    /// swapchain only when the answer actually changed.
    ///
    /// <para>Dragging a window from an HDR monitor to an SDR one has to change the format,
    /// not merely the scale: scRGB on an SDR display is a different picture, and an 8-bit
    /// sRGB swapchain cannot carry HDR. The white level moves with it, because it is a
    /// property of the display and not of the machine.</para>
    /// </summary>
    public void DisplayChanged(bool isHdr, float sdrWhiteScale)
    {
        DisplayIsHdr = isHdr;
        SdrWhiteScale = sdrWhiteScale;
        // Another display may list other formats: the next resize that keeps the swapchain asks.
        _formatChosenForWide = null;

        // Against what the choice would actually produce, not against what was wanted.
        //
        // Comparing WantsWideColor with "is the format wide" says rebuild for ever on a
        // surface that has no wide format to give: X11 offers only SRGB_NONLINEAR, so with
        // HULTUI_VULKAN_F16=1 every display event decided it was still owed scRGB and rebuilt
        // the same 8-bit swapchain — three times at start-up, and resetting the capture
        // counter each time. Asking the surface costs one query and is the honest question.
        if (_disposed || IsLost) return;
        bool rebuilding;
        try
        {
            rebuilding = !_swapchain.IsNull && ChooseFormat(out _, trace: false) != _format;
        }
        catch (VulkanFailureException e)
        {
            Lose(e.Message);
            return;
        }
        StartupTrace.Mark($"vulkan display changed: hdr={isHdr} whiteScale={sdrWhiteScale:0.##} " +
            $"peak={(DisplayPeakNits > 0f ? $"{DisplayPeakNits:0}" : "unknown")} " +
            (rebuilding ? $"rebuilding for {(WantsWideColor ? "scRGB" : "sRGB")}" : "format unchanged"));
        if (rebuilding) RecreateSwapchain(_widthPx, _heightPx);
    }

    /// <summary>The first device with a queue that can both draw and present to this
    /// surface, preferring a discrete one. A queue that can do only one of the two is no
    /// use here and the separate-queue arrangement is not worth its complexity.</summary>
    private void PickPhysicalDevice()
    {
        uint count = 0;
        Check(_vk.EnumeratePhysicalDevices(_instance, &count, null), "vkEnumeratePhysicalDevices");
        if (count == 0) throw new InvalidOperationException("no Vulkan physical device");
        var devices = stackalloc VkPhysicalDevice[(int)count];
        Check(_vk.EnumeratePhysicalDevices(_instance, &count, devices), "vkEnumeratePhysicalDevices");

        VkPhysicalDevice best = default;
        uint bestFamily = 0;
        bool bestDiscrete = false;

        for (int i = 0; i < count; i++)
        {
            var candidate = devices[i];
            if (!TryFindPresentQueue(candidate, out uint family)) continue;

            var properties = new VkPhysicalDeviceProperties();
            _vk.GetPhysicalDeviceProperties(candidate, &properties);
            bool discrete = properties.deviceType == VkPhysicalDeviceType.DiscreteGpu;

            if (best.IsNull || (discrete && !bestDiscrete))
            {
                best = candidate;
                bestFamily = family;
                bestDiscrete = discrete;
                DeviceName = Marshal.PtrToStringUTF8((nint)properties.deviceName) ?? "(unnamed)";
            }
        }

        if (best.IsNull) throw new InvalidOperationException("no Vulkan device can present to this window");
        _physicalDevice = best;
        _queueFamily = bestFamily;
    }

    private bool TryFindPresentQueue(VkPhysicalDevice device, out uint family)
    {
        family = 0;
        uint count = 0;
        _vk.GetQueueFamilyProperties(device, &count, null);
        if (count == 0) return false;
        var families = stackalloc VkQueueFamilyProperties[(int)count];
        _vk.GetQueueFamilyProperties(device, &count, families);

        for (uint i = 0; i < count; i++)
        {
            if ((families[i].queueFlags & VkQueueFlags.Graphics) == 0) continue;
            uint supported = 0;
            if (_vk.GetSurfaceSupport(device, i, _surface, &supported) != VkResult.Success) continue;
            if (supported == 0) continue;
            family = i;
            return true;
        }
        return false;
    }

    private void CreateDeviceAndQueue()
    {
        float priority = 1f;
        var queueInfo = new VkDeviceQueueCreateInfo
        {
            queueFamilyIndex = _queueFamily,
            queueCount = 1,
            pQueuePriorities = &priority,
        };

        // Everything the driver will give us, so that a video can later share an image with
        // GL without the device having to be rebuilt — which it cannot be.
        var wanted = new List<string> { "VK_KHR_swapchain" };
        var missing = InteropDeviceExtensions.Where(name => !HasDeviceExtension(name)).ToArray();
        _interopExtensionsEnabled = missing.Length == 0;
        if (_interopExtensionsEnabled) wanted.AddRange(InteropDeviceExtensions);
        else StartupTrace.Mark($"vulkan interop unavailable: no {string.Join(", ", missing)}");

        var noSemaphore = SemaphoreDeviceExtensions.Where(name => !HasDeviceExtension(name)).ToArray();
        _semaphoreExtensionsEnabled = _interopExtensionsEnabled && noSemaphore.Length == 0;
        if (_semaphoreExtensionsEnabled) wanted.AddRange(SemaphoreDeviceExtensions);
        else if (_interopExtensionsEnabled)
            StartupTrace.Mark($"vulkan interop will use glFinish: no {string.Join(", ", noSemaphore)}");
        // A swapchain that may outsize its window. Needs the instance half (asked for during
        // Init), the device extension, AND its feature bit turned on explicitly — an extension
        // whose feature is left false is enabled in name only.
        string? maintenanceExtension =
            HasDeviceExtension("VK_KHR_swapchain_maintenance1") ? "VK_KHR_swapchain_maintenance1"
            : HasDeviceExtension("VK_EXT_swapchain_maintenance1") ? "VK_EXT_swapchain_maintenance1"
            : null;
        // On Windows unless HULTUI_VULKAN_FIXED_EXTENT=0, for the drag (see FixedExtentOverride);
        // elsewhere only when =1 asks, since nothing else there over-allocates. Enabled and not
        // chained into a swapchain, it changes nothing.
        bool wantMaintenance = _surfaceMaintenanceEnabled && maintenanceExtension is not null
            && (FixedExtentOverride ?? OperatingSystem.IsWindows())
            && OneToOnePresentMode();
        if (wantMaintenance) wanted.Add(maintenanceExtension!);
        EnabledDeviceExtensions = [.. wanted];

        var maintenanceFeature = new VkPhysicalDeviceSwapchainMaintenance1FeaturesKHR
        {
            swapchainMaintenance1 = true,
        };

        using var extensions = new VkStringArray(EnabledDeviceExtensions);
        var deviceInfo = new VkDeviceCreateInfo
        {
            pNext = wantMaintenance ? &maintenanceFeature : null,
            queueCreateInfoCount = 1,
            pQueueCreateInfos = &queueInfo,
            enabledExtensionCount = extensions.Length,
            ppEnabledExtensionNames = extensions,
        };
        VkDevice device;
        Check(_vk.CreateDevice(_physicalDevice, &deviceInfo, 0, &device), "vkCreateDevice");
        _device = device;
        _vk.LoadDevice(device);

        VkQueue queue;
        _vk.GetDeviceQueue(_device, _queueFamily, 0, &queue);
        _queue = queue;

        // Asked once, after the device: the answer cannot change for this surface, and the
        // swapchain build needs it every time.
        _oneToOneAvailable = wantMaintenance && SurfaceOffersOneToOne();

        // Skia reads this to build its caps. Queried after the device exists and kept in
        // unmanaged memory because Skia holds the pointer rather than copying.
        _features2 = System.Runtime.InteropServices.Marshal.AllocHGlobal(
            sizeof(VkPhysicalDeviceFeatures2));
        var features = (VkPhysicalDeviceFeatures2*)_features2;
        *features = new VkPhysicalDeviceFeatures2 { sType = VkStructureType.PhysicalDeviceFeatures2 };
        _vk.GetPhysicalDeviceFeatures2(_physicalDevice, features);

        var poolInfo = new VkCommandPoolCreateInfo
        {
            queueFamilyIndex = _queueFamily,
            flags = VkCommandPoolCreateFlags.ResetCommandBuffer,
        };
        VkCommandPool pool;
        Check(_vk.CreateCommandPool(_device, &poolInfo, 0, &pool), "vkCreateCommandPool");
        _pool = pool;

        var fenceInfo = new VkFenceCreateInfo();
        VkFence fence;
        Check(_vk.CreateFence(_device, &fenceInfo, 0, &fence), "vkCreateFence");
        _acquireFence = fence;
    }

    /// <summary>
    /// How much bigger than the window the swapchain is allowed to be allocated.
    ///
    /// <para>256 is a compromise, and both ends of it were measured. Smaller buckets rebuild more
    /// often, which is the cost being removed; larger ones waste memory, which is the other thing
    /// this renderer is already criticised for. At 1560x1140 in half-float, one bucket in each
    /// dimension is about 12 MB against a 42 MB swapchain, and it turns 122 rebuilds across a
    /// drag into a handful.</para>
    /// </summary>
    private const uint ExtentBucket = 256;

    /// <summary>
    /// Above this, a reported extent limit is treated as "no limit" rather than as a number.
    /// This driver answers 0xFFFFFFFE for <c>maxScaledImageExtent</c>, and arithmetic on that is
    /// how a clamp turns into an overflow.
    /// </summary>
    private const uint SaneExtentCeiling = 1u << 20;

    private static uint RoundUpToBucket(uint value) =>
        value == 0 ? 0 : ((value + ExtentBucket - 1) / ExtentBucket) * ExtentBucket;

    private void BuildSwapchain(int widthPx, int heightPx)
    {
        var capabilities = new VkSurfaceCapabilitiesKHR();
        Check(_vk.GetSurfaceCapabilities(_physicalDevice, _surface, &capabilities), "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");

        // currentExtent of 0xFFFFFFFF means "you choose", which is what Wayland says; every
        // other case is the compositor telling us the size and disagreeing with it fails.
        var extent = capabilities.currentExtent.width == uint.MaxValue
            ? new VkExtent2D(
                Math.Clamp((uint)widthPx, capabilities.minImageExtent.width, capabilities.maxImageExtent.width),
                Math.Clamp((uint)heightPx, capabilities.minImageExtent.height, capabilities.maxImageExtent.height))
            : capabilities.currentExtent;

        // A surface with no area — a minimized window on Windows — can have no swapchain. The
        // one it had is out of date, and it goes now, not merely forgotten: a swapchain nobody
        // destroys still owns the surface, so every later build failed with
        // ErrorNativeWindowInUseKHR, and the window never drew again. Destroyed rather than kept
        // to chain from, by every present mode: nothing is on screen to hand over. Every caller
        // has waited the device idle and dropped its acquired image (Init has no swapchain yet).
        // The size asked for is kept for the next build, which AcquireNextImage starts once the
        // surface has area again.
        if (extent.width == 0 || extent.height == 0)
        {
            StartupTrace.Mark($"vulkan swapchain SKIPPED (asked {widthPx}x{heightPx})");
            if (!_swapchain.IsNull) _vk.DestroySwapchain(_device, _swapchain, 0);
            _swapchain = VkSwapchainKHR.Null;
            _images = [];
            _builtOneToOne = false;
            if (widthPx > 0 && heightPx > 0)
            {
                _widthPx = widthPx;
                _heightPx = heightPx;
            }
            return;
        }

        // The window's own size, before any over-allocation. Everything the renderer draws is
        // sized by this; the images may be bigger.
        int windowWidth = (int)extent.width;
        int windowHeight = (int)extent.height;

        // Over-allocate to a bucket, so a drag crosses a boundary occasionally instead of
        // reallocating three half-float images for every size it passes through. Rounding up
        // costs at most one bucket in each dimension — about 12 MB at this size — and buys
        // roughly 5 GB of allocation churn back over a drag.
        bool oneToOne = OverAllocating;
        if (oneToOne)
        {
            uint bucketW = RoundUpToBucket(extent.width);
            uint bucketH = RoundUpToBucket(extent.height);

            // Clamped to the SCALED extent range, and deliberately not to
            // VkSurfaceCapabilitiesKHR.maxImageExtent. On Win32 that equals currentExtent, so
            // clamping to it pulled the bucket straight back to the window size and the whole
            // mechanism did nothing while appearing to work. With scaling chained, the spec
            // bounds imageExtent by min/maxScaledImageExtent instead — which is the point of
            // asking for the scaling capabilities at all.
            if (_minScaledWidth > 0) bucketW = Math.Max(bucketW, _minScaledWidth);
            if (_minScaledHeight > 0) bucketH = Math.Max(bucketH, _minScaledHeight);
            if (_maxScaledWidth is > 0 and < SaneExtentCeiling) bucketW = Math.Min(bucketW, _maxScaledWidth);
            if (_maxScaledHeight is > 0 and < SaneExtentCeiling) bucketH = Math.Min(bucketH, _maxScaledHeight);

            // A bucket smaller than the window would present a cropped picture, which is worse
            // than reallocating. Fall back to the exact size in that case.
            if (bucketW >= extent.width && bucketH >= extent.height)
                extent = new VkExtent2D(bucketW, bucketH);
        }

        // What the swapchain being replaced was, which decides how it is let go of below.
        var replacedFormat = _format;
        var replacedPresentMode = _presentMode;
        _format = ChooseFormat(out var colorSpace);
        _colorSpace = colorSpace;
        _formatChosenForWide = WantsWideColor;
        // Any build chooses with the wish as it is: a switch owed before it is done.
        _formatSwitchOwed = false;

        // A surface that cannot offer these is one this renderer cannot draw on, and saying
        // so here beats a null surface three call frames later.
        uint usage = SwapchainUsage & (uint)capabilities.supportedUsageFlags;
        if ((usage & (UsageColorAttachment | UsageTransferSrc)) != (UsageColorAttachment | UsageTransferSrc))
            throw new InvalidOperationException(
                $"this surface supports usage 0x{(uint)capabilities.supportedUsageFlags:X} — " +
                "Skia needs at least COLOR_ATTACHMENT and TRANSFER_SRC");
        _usage = usage;

        // The surface's minimum for the 8-bit swapchain under MAILBOX on Windows at the window's
        // size (two here), one more otherwise: see VulkanSwapchainChoice.ImageCount.
        var presentMode = ChoosePresentMode();
        uint imageCount = VulkanSwapchainChoice.ImageCount(OperatingSystem.IsWindows(),
            _format == VkFormat.R16G16B16A16Sfloat, presentMode, oneToOne,
            capabilities.minImageCount, capabilities.maxImageCount);

        var old = _swapchain;

        // Destroyed before its replacement exists, rather than handed over as oldSwapchain, where
        // handing it over stalls the next present: see VulkanSwapchainChoice.DestroyBeforeReplacing.
        // Safe here because every rebuild has already waited the device idle and dropped its
        // acquired image.
        if (!old.IsNull && VulkanSwapchainChoice.DestroyBeforeReplacing(
                OperatingSystem.IsWindows(), replacedFormat, replacedPresentMode))
        {
            _vk.DestroySwapchain(_device, old, 0);
            _swapchain = VkSwapchainKHR.Null;
            _images = [];
            old = VkSwapchainKHR.Null;
        }

        // Only chained when the swapchain is actually allowed to differ from the window. Asking
        // for ONE_TO_ONE says "show the top-left of the image at its true size and leave the
        // rest"; without it the platform default is STRETCH, which is the resize artefact.
        var scalingInfo = new VkSwapchainPresentScalingCreateInfoKHR
        {
            sType = VkStructureType.SwapchainPresentScalingCreateInfoKHR,
            scalingBehavior = VkPresentScalingFlagsKHR.OneToOne,
            presentGravityX = VkPresentGravityFlagsKHR.Min,
            presentGravityY = VkPresentGravityFlagsKHR.Min,
        };

        var info = new VkSwapchainCreateInfoKHR
        {
            pNext = oneToOne ? &scalingInfo : null,
            surface = _surface,
            minImageCount = imageCount,
            imageFormat = _format,
            imageColorSpace = colorSpace,
            imageExtent = extent,
            imageArrayLayers = 1,
            // What the surface allows of SwapchainUsage. Skia needs COLOR_ATTACHMENT and
            // TRANSFER_SRC, checked above; see SwapchainUsage.
            imageUsage = (VkImageUsageFlags)_usage,
            imageSharingMode = VkSharingMode.Exclusive,
            preTransform = capabilities.currentTransform,
            compositeAlpha = VkCompositeAlphaFlagsKHR.Opaque,
            presentMode = _presentMode = presentMode,
            clipped = true,
            oldSwapchain = old,
        };

        VkSwapchainKHR swapchain;
        Check(_vk.CreateSwapchain(_device, &info, 0, &swapchain), "vkCreateSwapchainKHR");
        _swapchain = swapchain;
        if (!old.IsNull) _vk.DestroySwapchain(_device, old, 0);

        uint got = 0;
        Check(_vk.GetSwapchainImages(_device, _swapchain, &got, null), "vkGetSwapchainImagesKHR");
        var images = new VkImage[got];
        fixed (VkImage* p = images)
            Check(_vk.GetSwapchainImages(_device, _swapchain, &got, p), "vkGetSwapchainImagesKHR");
        _images = images;

        CreatePerImageObjects();

        // Two sizes now, and keeping them apart is the whole discipline here: _widthPx is the
        // window, which is what gets drawn and presented, and _allocWidthPx is how big the
        // images really are. They are equal unless the swapchain was over-allocated.
        _widthPx = windowWidth;
        _heightPx = windowHeight;
        _allocWidthPx = (int)extent.width;
        _allocHeightPx = (int)extent.height;
        _builtOneToOne = oneToOne;
        StartupTrace.Mark($"vulkan swapchain {_widthPx}x{_heightPx} x{_images.Length} " +
            $"{_format}/{_colorSpace}" +
            (oneToOne ? $" (allocated {_allocWidthPx}x{_allocHeightPx}, one-to-one)" : "") +
            $" (surface {capabilities.minImageCount}..{capabilities.maxImageCount})");
        ResetCapture();
    }

    /// <summary>
    /// One semaphore and one command buffer per swapchain image, replacing the set the last
    /// swapchain had. Both are indexed by image, so an image that is still being presented
    /// never has its own reused underneath it.
    /// </summary>
    private void CreatePerImageObjects()
    {
        RetirePerImageObjects();

        int count = _images.Length;
        _renderFinished = new VkSemaphore[count];
        _presentCmd = new VkCommandBuffer[count];
        _acquireCmd = new VkCommandBuffer[count];

        var semaphoreInfo = new VkSemaphoreCreateInfo();
        var allocate = new VkCommandBufferAllocateInfo
        {
            commandPool = _pool,
            level = VkCommandBufferLevel.Primary,
            commandBufferCount = 1,
        };

        for (int i = 0; i < count; i++)
        {
            VkSemaphore semaphore;
            Check(_vk.CreateSemaphore(_device, &semaphoreInfo, 0, &semaphore), "vkCreateSemaphore");
            _renderFinished[i] = semaphore;

            VkCommandBuffer cmd;
            Check(_vk.AllocateCommandBuffers(_device, &allocate, &cmd), "vkAllocateCommandBuffers");
            _presentCmd[i] = cmd;
            Check(_vk.AllocateCommandBuffers(_device, &allocate, &cmd), "vkAllocateCommandBuffers");
            _acquireCmd[i] = cmd;
        }
    }

    /// <summary>
    /// Drops the per-image objects of a swapchain being replaced. The command buffers are freed
    /// now; the semaphores are retired, not destroyed.
    ///
    /// <para><b>Why they wait.</b> A present waits on its image's semaphore, and nothing in core
    /// Vulkan says when that wait is over. <c>vkDeviceWaitIdle</c> covers queue work, not the
    /// presentation engine. A rebuild comes straight after a present that returned SUBOPTIMAL
    /// or OUT_OF_DATE, and that present may still be waiting on a semaphore destroying it here
    /// would pull away. So they are destroyed only once the swapchain after them has presented
    /// a full round of its own images; each of those presents was acquired behind a fence wait,
    /// which is as late as the engine could still be using anything older.
    /// <c>swapchain_maintenance1</c>'s present fences would make that exact rather than
    /// conservative, but the extension is not there everywhere, and only its scaling is used.</para>
    /// </summary>
    private void RetirePerImageObjects()
    {
        // The caller has already waited the device idle, so no command buffer is executing.
        FreePresentCommandBuffers();
        if (_renderFinished.Length > 0)
            _retiredSemaphores.Add((_renderFinished, _images.Length + 1));
        _renderFinished = [];
    }

    /// <summary>Semaphores of replaced swapchains, each batch with the number of presents still
    /// to go before it may be destroyed. See <see cref="RetirePerImageObjects"/>.</summary>
    private readonly List<(VkSemaphore[] Semaphores, int PresentsToGo)> _retiredSemaphores = [];

    /// <summary>Counts a present that was queued against every retired batch, destroying the
    /// batches whose round is complete.</summary>
    private void CountPresentForRetired()
    {
        for (int i = _retiredSemaphores.Count - 1; i >= 0; i--)
        {
            var (semaphores, toGo) = _retiredSemaphores[i];
            if (--toGo > 0) { _retiredSemaphores[i] = (semaphores, toGo); continue; }
            foreach (var semaphore in semaphores)
                if (!semaphore.IsNull) _vk.DestroySemaphore(_device, semaphore, 0);
            _retiredSemaphores.RemoveAt(i);
        }
    }

    private void FreePresentCommandBuffers()
    {
        for (int i = 0; i < _presentCmd.Length; i++)
        {
            var cmd = _presentCmd[i];
            if (!cmd.IsNull) _vk.FreeCommandBuffers(_device, _pool, 1, &cmd);
        }
        _presentCmd = [];
        for (int i = 0; i < _acquireCmd.Length; i++)
        {
            var cmd = _acquireCmd[i];
            if (!cmd.IsNull) _vk.FreeCommandBuffers(_device, _pool, 1, &cmd);
        }
        _acquireCmd = [];
    }

    /// <summary>Everything per-image, retired or current, for a host being disposed after its
    /// device has been waited idle.</summary>
    private void DestroyPerImageObjects()
    {
        FreePresentCommandBuffers();
        foreach (var semaphore in _renderFinished)
            if (!semaphore.IsNull) _vk.DestroySemaphore(_device, semaphore, 0);
        _renderFinished = [];
        foreach (var (semaphores, _) in _retiredSemaphores)
            foreach (var semaphore in semaphores)
                if (!semaphore.IsNull) _vk.DestroySemaphore(_device, semaphore, 0);
        _retiredSemaphores.Clear();
    }

    /// <summary>
    /// How frames reach the screen, and deliberately not vsync.
    ///
    /// <para>The GL path sets <c>SDL_GL_SetSwapInterval(0)</c> and lets the framework decide
    /// when to draw: <c>Application</c> waits out the display interval itself, except when
    /// something asks to be unpaced — <c>FramePacing.Unlimited</c>, or the DevTools
    /// continuous-redraw mode. FIFO is vsync in the presentation engine, so it overrides
    /// that decision from underneath and pins the loop to the refresh rate however fast the
    /// framework wanted to go. Continuous redraw read exactly 120 on a 120 Hz display.</para>
    ///
    /// <para>MAILBOX is preferred, because it lets the renderer run ahead exactly as
    /// IMMEDIATE does — dropping frames nobody sees rather than pacing the loop — without
    /// tearing, and without the resize artefact below. FIFO is the last resort and the only
    /// mode an implementation must support.</para>
    ///
    /// <para><b>IMMEDIATE stretches during a resize, and that is why it is no longer
    /// preferred.</b> Measured on Windows: a bar drawn 300 device pixels wide was captured
    /// from the screen at 402 during a resize that grew the window by exactly that ratio, on
    /// 10 of 40 resizes. The compositor was scaling the previous swapchain's image into the
    /// larger window. GL never did it, and neither MAILBOX nor FIFO did it in the same test —
    /// so it is IMMEDIATE specifically, not Vulkan, and not frame timing: resize frames
    /// arrive every 26 ms on GL and 30 on Vulkan, near enough the same.</para>
    /// </summary>
    private VkPresentModeKHR ChoosePresentMode(bool trace = true)
    {
        uint count = 0;
        if (_vk.GetSurfacePresentModes(_physicalDevice, _surface, &count, null) != VkResult.Success || count == 0)
            return VkPresentModeKHR.Fifo;

        var modes = stackalloc VkPresentModeKHR[(int)count];
        if (_vk.GetSurfacePresentModes(_physicalDevice, _surface, &count, modes) != VkResult.Success)
            return VkPresentModeKHR.Fifo;

        // An override only counts if the surface actually offers it; asking for a mode the
        // implementation does not support is undefined, and silently getting a different
        // one than the trace claims would make the comparison this exists for worthless.
        var chosen = VulkanSwapchainChoice.PresentMode(new ReadOnlySpan<VkPresentModeKHR>(modes, (int)count),
            PresentModeOverride, out bool forced);
        if (trace)
        {
            if (PresentModeOverride is { } wanted && !forced)
                StartupTrace.Mark($"vulkan present mode {wanted} not offered, choosing instead");
            StartupTrace.Mark($"vulkan present mode {chosen}{(forced ? " (forced)" : "")}");
        }
        return chosen;
    }

    /// <summary>
    /// Whether this surface will present a swapchain larger than the window without scaling it.
    ///
    /// <para>Asked <b>per present mode</b>, which is the whole reason the chained query exists:
    /// the scaling a surface supports is a property of how it presents, so the answer for
    /// MAILBOX says nothing about FIFO. It is asked for the mode actually chosen.</para>
    ///
    /// <para>ONE_TO_ONE plus MIN gravity on both axes is the combination that means "show the
    /// top-left corner of the image at its true size". The default is
    /// <c>PRESENT_SCALING_STRETCH</c>, which is the resize artefact this is meant to remove,
    /// named in the specification.</para>
    /// </summary>
    private bool SurfaceOffersOneToOne()
    {
        if (_vk.GetSurfaceCapabilities2 is null) return false;

        var modeInfo = new VkSurfacePresentModeKHR
        {
            sType = VkStructureType.SurfacePresentModeKHR,
            presentMode = ChoosePresentMode(trace: false),
        };
        var surfaceInfo = new VkPhysicalDeviceSurfaceInfo2KHR
        {
            sType = VkStructureType.PhysicalDeviceSurfaceInfo2KHR,
            pNext = &modeInfo,
            surface = _surface,
        };
        var scaling = new VkSurfacePresentScalingCapabilitiesKHR
        {
            sType = VkStructureType.SurfacePresentScalingCapabilitiesKHR,
        };
        var caps = new VkSurfaceCapabilities2KHR
        {
            sType = VkStructureType.SurfaceCapabilities2KHR,
            pNext = &scaling,
        };
        if (_vk.GetSurfaceCapabilities2(_physicalDevice, &surfaceInfo, &caps) != VkResult.Success)
            return false;

        bool oneToOne = (scaling.supportedPresentScaling & VkPresentScalingFlagsKHR.OneToOne) != 0;
        bool gravity = (scaling.supportedPresentGravityX & VkPresentGravityFlagsKHR.Min) != 0
            && (scaling.supportedPresentGravityY & VkPresentGravityFlagsKHR.Min) != 0;

        // Unsigned, and this driver answers 0xFFFFFFFE — "no limit worth naming" rather than a
        // real bound, which read as -2 the first time it was printed as a signed int. Anything
        // past a sane ceiling is treated as unbounded instead of trusted arithmetically.
        _maxScaledWidth = scaling.maxScaledImageExtent.width;
        _maxScaledHeight = scaling.maxScaledImageExtent.height;
        _minScaledWidth = scaling.minScaledImageExtent.width;
        _minScaledHeight = scaling.minScaledImageExtent.height;

        StartupTrace.Mark($"vulkan present scaling: oneToOne={oneToOne} gravityMin={gravity} " +
            $"scaledExtent={scaling.minScaledImageExtent.width}x{scaling.minScaledImageExtent.height}" +
            $"..{_maxScaledWidth}x{_maxScaledHeight}" +
            (oneToOne && gravity ? " — fixed extent available" : " — rebuilding per resize"));
        return oneToOne && gravity;
    }

    /// <summary>Whether the present mode this surface will get may show a swapchain one-to-one
    /// (<see cref="VulkanSwapchainChoice.PresentModeAllowsOneToOne"/>). Under any other mode the
    /// extension is not even enabled, so the swapchain is exactly what it was before it existed.</summary>
    private bool OneToOnePresentMode()
    {
        var mode = ChoosePresentMode(trace: false);
        if (VulkanSwapchainChoice.PresentModeAllowsOneToOne(mode)) return true;
        StartupTrace.Mark($"vulkan present scaling: not under {mode} — rebuilding per resize");
        return false;
    }

    /// <summary>The largest extent this surface will present un-scaled. A swapchain may not be
    /// over-allocated past it, however much slack would be convenient.</summary>
    private uint _maxScaledWidth;
    private uint _maxScaledHeight;
    private uint _minScaledWidth;
    private uint _minScaledHeight;

    /// <summary>
    /// The swapchain format: scRGB half-float when <see cref="WantsWideColor"/> and the surface
    /// allows it, otherwise a plain 8-bit BGRA or RGBA in sRGB-nonlinear, matching the GL path.
    /// The <c>_SRGB</c> variants are deliberately not preferred: they would have the hardware
    /// do the encode, which is a different answer from the one the GL surface gives. The
    /// choice itself is <see cref="VulkanSwapchainChoice.SurfaceFormat"/>.
    /// </summary>
    /// <param name="colorSpace">The colour space that goes with the chosen format.</param>
    /// <param name="trace">False when the answer is only being compared against the current
    /// format rather than acted on, so that asking does not log. Every display event asks.</param>
    private VkFormat ChooseFormat(out VkColorSpaceKHR colorSpace, bool trace = true)
    {
        uint count = 0;
        Check(_vk.GetSurfaceFormats(_physicalDevice, _surface, &count, null), "vkGetPhysicalDeviceSurfaceFormatsKHR");
        var formats = stackalloc VkSurfaceFormatKHR[(int)count];
        if (count > 0)
            Check(_vk.GetSurfaceFormats(_physicalDevice, _surface, &count, formats), "vkGetPhysicalDeviceSurfaceFormatsKHR");

        // Half-float, linear light, 1.0 being SDR white — scRGB. Every colour the framework
        // has is 8-bit sRGB, so this is only correct because the renderer now tells Skia what
        // the destination is and lets it convert; before phase 2 it would have washed the
        // whole UI out. Without VK_EXT_swapchain_colorspace it is refused even when listed:
        // drivers list EXTENDED_SRGB_LINEAR regardless, so taking it from the list would be
        // invalid usage that happens to work on the machine it was written on.
        var chosen = VulkanSwapchainChoice.SurfaceFormat(new ReadOnlySpan<VkSurfaceFormatKHR>(formats, (int)count),
            WantsWideColor, _colorSpaceExtensionEnabled, out var wide);
        if (trace && wide == VulkanSwapchainChoice.WideColor.NoExtension)
            StartupTrace.Mark("vulkan wide colour asked for, but the instance has no VK_EXT_swapchain_colorspace");
        if (trace && wide == VulkanSwapchainChoice.WideColor.NotOffered)
            StartupTrace.Mark("vulkan wide colour asked for, surface has none");

        colorSpace = chosen.colorSpace;
        return chosen.format;
    }

    public VulkanFrameTarget? AcquireNextImage()
    {
        if (_disposed || IsLost) return null;
        try
        {
            var frame = Acquire();
            return IsLost ? null : frame;
        }
        catch (VulkanFailureException e)
        {
            Lose(e.Message);
            return null;
        }
    }

    private VulkanFrameTarget? Acquire()
    {
        // An HDR picture came on screen or left it (SetHdrPictureShown): the frame about to be drawn
        // is the first on a swapchain of the format that follows it. Destroyed first or handed over
        // as any rebuild is (VulkanSwapchainChoice.DestroyBeforeReplacing).
        if (_formatSwitchOwed && !_haveAcquired)
        {
            _formatSwitchOwed = false;
            StartupTrace.Mark($"vulkan format switch to {(WantsWideColor ? "scRGB" : "sRGB")}");
            Rebuild(_widthPx, _heightPx, force: true);
            _timeSwitchPresent = StartupTrace.Enabled;
        }
        // A window minimized and restored at the size it had gets no resize, so nothing else
        // asks for the swapchain its minimized surface went without (BuildSwapchain): without
        // this, acquire returned null for ever and the window never drew again.
        if (_swapchain.IsNull && !RebuildOnceSurfaceHasArea()) return null;
        if (_images.Length == 0) return null;
        if (_haveAcquired) return Current();

        uint index = 0;
        var fence = _acquireFence;
        var result = _vk.AcquireNextImage(_device, _swapchain, NoTimeout, VkSemaphore.Null, fence, &index);

        if (result is VkResult.ErrorOutOfDateKHR)
        {
            // The window changed under us. Rebuilding here rather than reporting an error
            // keeps the caller's "no frame this time" contract simple. Forced, because the
            // driver has already said these images are unusable — "the window still fits" is
            // not an argument against that, and honouring it would hang the window.
            Rebuild(_widthPx, _heightPx, force: true);
            return null;
        }
        // Not "no frame this time": the wait has no timeout, so whatever this is, it is no better
        // next time. It was taken for that, and a window whose device was lost never drew again.
        if (result is not (VkResult.Success or VkResult.SuboptimalKHR))
        {
            Lose($"vkAcquireNextImageKHR: {result}");
            return null;
        }

        // The fence is how this waits for the image without a semaphore to hand Skia — see
        // the note on the class.
        long before = AcquireStallTrace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Check(_vk.WaitForFences(_device, 1, &fence, 1, NoTimeout), "vkWaitForFences");
        Check(_vk.ResetFences(_device, 1, &fence), "vkResetFences");
        if (AcquireStallTrace) RecordAcquireStall(before);

        _acquiredIndex = index;
        _haveAcquired = true;
        _acquireBarrier.Reset();
        return Current();
    }

    /// <summary>Whether the image acquired now has had its barrier, or is owed it; see
    /// <see cref="TransitionAcquiredImage"/>.</summary>
    private AcquireBarrier _acquireBarrier;

    /// <inheritdoc />
    /// <remarks>
    /// <para>The present transition moved the image to PRESENT_SRC_KHR behind Skia's back, and a
    /// render target kept over it believes COLOR_ATTACHMENT_OPTIMAL, where Skia left it. A target
    /// kept without this once drew three frames and then black for ever (2026-09-25); on NVIDIA
    /// 610 every frame now comes out right without it, and only the validation layer says what
    /// is wrong (<c>VUID-vkCmdDraw-None-09600</c>) — undefined behaviour either way, which another
    /// driver need not forgive.</para>
    ///
    /// <para>From UNDEFINED, which is true of an image never presented and of one that was, and
    /// discards the contents — free, since every frame clears and overwrites the whole image. No
    /// semaphore: the acquire's fence has been waited, so the presentation engine is done with the
    /// image. A command buffer of its own, because SkiaSharp offers nothing to record into. Once per
    /// acquire: asked again for the same image it does nothing.</para>
    ///
    /// <para><b>Owed, not submitted, when asked.</b> Where Skia's submits pass the host
    /// (<see cref="GetProcedureAddress"/>), the barrier goes at the head of Skia's first submit after
    /// the request (<see cref="SubmitForRenderer"/>), or in a submit of its own at the present if
    /// Skia submitted nothing (<see cref="AcquireBarrier"/>). A video's GL draw and the host's
    /// hand-over of its image come before that submit, so the barrier lands after them: submitted
    /// before the draw, it slowed it. Before this, a frame straight onto an 8-bit swapchain after a
    /// video frame wrapped its image for itself instead of asking: 1,944 of the 2,030 bytes a
    /// 1080p120 video frame allocated, and an image view and a framebuffer.</para>
    /// </remarks>
    public bool TransitionAcquiredImage()
    {
        if (!_haveAcquired || _swapchain.IsNull || IsLost) return false;
        if (!_acquireBarrier.Ask(canDefer: _rendererSubmitsPassHere)) return true;
        var submitted = SubmitAcquireBarrier(_acquiredIndex);
        if (submitted != VkResult.Success) Lose($"acquire barrier: {submitted}");
        return !IsLost;
    }

    /// <summary>Records and submits the acquire barrier for <paramref name="imageIndex"/>, alone.</summary>
    private VkResult SubmitAcquireBarrier(uint imageIndex)
    {
        var recorded = RecordAcquireBarrier(imageIndex, out var cmd);
        if (recorded != VkResult.Success) return recorded;
        var submit = new VkSubmitInfo { commandBufferCount = 1, pCommandBuffers = &cmd };
        return _vk.QueueSubmit(_queue, 1, &submit, VkFence.Null);
    }

    /// <summary>Records the acquire barrier for <paramref name="imageIndex"/> into its command
    /// buffer, for a submit of its own or the renderer's. Returns the first failure rather than
    /// throwing: <see cref="SubmitForRenderer"/> runs inside a call from native code.</summary>
    private VkResult RecordAcquireBarrier(uint imageIndex, out VkCommandBuffer recorded)
    {
        var cmd = _acquireCmd[imageIndex];
        recorded = cmd;
        var begin = new VkCommandBufferBeginInfo { flags = VkCommandBufferUsageFlags.OneTimeSubmit };
        var began = _vk.BeginCommandBuffer(cmd, &begin);
        if (began != VkResult.Success) return began;

        var barrier = new VkImageMemoryBarrier
        {
            sType = VkStructureType.ImageMemoryBarrier,
            srcAccessMask = VkAccessFlags.None,
            dstAccessMask = VkAccessFlags.ColorAttachmentRead | VkAccessFlags.ColorAttachmentWrite,
            oldLayout = VkImageLayout.Undefined,
            newLayout = VkImageLayout.ColorAttachmentOptimal,
            srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
            dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
            image = _images[imageIndex],
            subresourceRange = new VkImageSubresourceRange(VkImageAspectFlags.Color, 0, 1, 0, 1),
        };
        _vk.CmdPipelineBarrier(cmd, VkPipelineStageFlags.ColorAttachmentOutput,
            VkPipelineStageFlags.ColorAttachmentOutput, VkDependencyFlags.None, 0, 0, 0, 0, 1, &barrier);

        return _vk.EndCommandBuffer(cmd);
    }

    /// <inheritdoc />
    /// <remarks>This host does both: <see cref="TransitionAcquiredImage"/>, and the call at the top
    /// of every rebuild and of <see cref="Dispose"/>.</remarks>
    public bool SetSwapchainReleasing(Action? beforeImagesGo)
    {
        _swapchainReleasing = beforeImagesGo;
        return true;
    }

    /// <summary>
    /// <c>HULTUI_VULKAN_ACQUIRE_TRACE=1</c> reports what the acquire wait actually costs.
    ///
    /// <para>The acquire waits on a fence because SkiaSharp exposes nothing to hand a semaphore
    /// to. Measured at 0.0064 ms a frame (see the class note), so it stays; this is for
    /// measuring it again on another driver.</para>
    /// </summary>
    private static readonly bool AcquireStallTrace =
        Environment.GetEnvironmentVariable("HULTUI_VULKAN_ACQUIRE_TRACE") == "1";

    private long _stallTicks;
    private int _stallFrames;

    private void RecordAcquireStall(long before)
    {
        _stallTicks += System.Diagnostics.Stopwatch.GetTimestamp() - before;
        if (++_stallFrames < 120) return;

        double ms = _stallTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Console.Error.WriteLine($"[vulkan] acquire wait: {ms / _stallFrames:0.0000} ms a frame " +
            $"over {_stallFrames} frames ({ms:0.0} ms total)");
        _stallTicks = 0;
        _stallFrames = 0;
    }

    private VulkanFrameTarget Current() => new(
        _images[_acquiredIndex].Handle,
        (uint)_format,
        // Undefined: the contents are about to be overwritten, and claiming the present layout
        // would have Skia skip a transition it still needs to make. A renderer that keeps a
        // render target over the image asks for TransitionAcquiredImage instead.
        Layout: 0,
        _widthPx, _heightPx, (int)_acquiredIndex, _usage, (uint)_colorSpace)
    {
        // Only a one-to-one swapchain may outsize its window (MAILBOX, during a drag).
        AllocatedWidthPx = _builtOneToOne && (_allocWidthPx > _widthPx || _allocHeightPx > _heightPx) ? _allocWidthPx : 0,
        AllocatedHeightPx = _builtOneToOne && (_allocWidthPx > _widthPx || _allocHeightPx > _heightPx) ? _allocHeightPx : 0,
    };

    public void PresentAcquiredImage()
    {
        if (_disposed || IsLost) return;
        try
        {
            PresentAcquired();
        }
        catch (VulkanFailureException e)
        {
            Lose(e.Message);
        }
    }

    private void PresentAcquired()
    {
        if (!_haveAcquired || _swapchain.IsNull)
        {
            // Nothing to present — the swapchain was rebuilt since the acquire — but a video
            // drawn this frame still took its shared image, and GL must get it back.
            FlushOwedRelease();
            DestroyForgottenSlots();
            return;
        }

        // Still owed: the renderer submitted nothing after asking. The capture and the present
        // transition both expect the image in the layout the barrier gives.
        if (_acquireBarrier.TakeOwed()) Check(SubmitAcquireBarrier(_acquiredIndex), "acquire barrier");

        // The capture reads the image on the CPU, so it is the one thing here that still has
        // to wait for the GPU. Diagnostic only, and off unless asked for.
        CaptureIfAsked(_images[_acquiredIndex]);

        // Skia leaves the image as a colour attachment; the presentation engine requires
        // PRESENT_SRC_KHR, and there is no binding call to ask Skia for the transition.
        //
        // No queue drain before this any more. The barrier's source stage is
        // COLOR_ATTACHMENT_OUTPUT, which is an execution dependency against everything Skia
        // submitted earlier on the same queue — ordering that Vulkan already guarantees and
        // that vkQueueWaitIdle was paying for twice.
        var done = TransitionToPresent(_images[_acquiredIndex], _acquiredIndex);

        uint index = _acquiredIndex;
        var swapchain = _swapchain;
        var present = new VkPresentInfoKHR
        {
            // …and this is what replaces the drain: presentation waits for that submit to
            // signal rather than for the whole queue to fall idle. Without a wait semaphore
            // a present is not ordered against prior queue work at all.
            waitSemaphoreCount = 1,
            pWaitSemaphores = &done,
            swapchainCount = 1,
            pSwapchains = &swapchain,
            pImageIndices = &index,
        };
        long presentStart = _timeSwitchPresent ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var result = _vk.QueuePresent(_queue, &present);
        if (_timeSwitchPresent)
        {
            _timeSwitchPresent = false;
            StartupTrace.Mark($"vulkan first present after the format switch: " +
                $"{System.Diagnostics.Stopwatch.GetElapsedTime(presentStart).TotalMilliseconds:0.0} ms, {result}");
        }
        _haveAcquired = false;
        if (result is VkResult.Success or VkResult.SuboptimalKHR) CountPresentForRetired();

        // SUBOPTIMAL is what a swapchain larger than its window is, so one built for that and
        // still wanted keeps going while the window fits; see FixedExtentOverride.
        if (result is VkResult.ErrorOutOfDateKHR
            || (result is VkResult.SuboptimalKHR && !VulkanSwapchainChoice.KeepSuboptimal(_builtOneToOne,
                OverAllocating, _widthPx, _heightPx, _allocWidthPx, _allocHeightPx)))
            Rebuild(_widthPx, _heightPx, force: true);
        else if (result is not (VkResult.Success or VkResult.SuboptimalKHR))
            Lose($"vkQueuePresentKHR: {result}");

        if (IsLost) return;
        // A source that went away gives its image back here, where no frame is recording.
        DestroyForgottenSlots();
    }

    private readonly List<VkSemaphore> _presentReleases = [];

    /// <summary>Records and submits the transition to PRESENT_SRC_KHR, returning the
    /// semaphore it signals when that work is done.</summary>
    private VkSemaphore TransitionToPresent(VkImage image, uint imageIndex)
    {
        var cmd = _presentCmd[imageIndex];
        var begin = new VkCommandBufferBeginInfo { flags = VkCommandBufferUsageFlags.OneTimeSubmit };
        Check(_vk.BeginCommandBuffer(cmd, &begin), "vkBeginCommandBuffer");

        var barrier = new VkImageMemoryBarrier
        {
            sType = VkStructureType.ImageMemoryBarrier,
            srcAccessMask = VkAccessFlags.ColorAttachmentWrite,
            dstAccessMask = VkAccessFlags.None,
            oldLayout = VkImageLayout.ColorAttachmentOptimal,
            newLayout = VkImageLayout.PresentSrcKHR,
            srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
            dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
            image = image,
            subresourceRange = new VkImageSubresourceRange(VkImageAspectFlags.Color, 0, 1, 0, 1),
        };
        _vk.CmdPipelineBarrier(cmd, VkPipelineStageFlags.ColorAttachmentOutput,
            VkPipelineStageFlags.BottomOfPipe, VkDependencyFlags.None, 0, 0, 0, 0, 1, &barrier);

        // The last submit of the frame, so the shared images go back to GL here if drawn.
        _presentReleases.Clear();
        ReleaseInteropImages(cmd, _presentReleases);

        Check(_vk.EndCommandBuffer(cmd), "vkEndCommandBuffer");

        int count = 1 + _presentReleases.Count;
        var signals = stackalloc VkSemaphore[count];
        signals[0] = _renderFinished[imageIndex];
        for (int i = 1; i < count; i++) signals[i] = _presentReleases[i - 1];
        var submit = new VkSubmitInfo
        {
            commandBufferCount = 1,
            pCommandBuffers = &cmd,
            signalSemaphoreCount = (uint)count,
            pSignalSemaphores = signals,
        };
        Check(_vk.QueueSubmit(_queue, 1, &submit, VkFence.Null), "vkQueueSubmit");
        return signals[0];
    }

    /// <summary>
    /// Resizes the presented area, rebuilding the swapchain only when it has to.
    ///
    /// <para><b>The whole point of the over-allocation is this early return.</b> When the images
    /// are already big enough for the new window size, nothing is reallocated: the window size is
    /// simply recorded, and the next frame draws into the same images and presents a smaller
    /// top-left region of them. A drag that only shrinks the window never rebuilds at all, and
    /// one that grows rebuilds when it crosses a bucket. Only while the swapchain is built
    /// one-to-one and still wanted so — during a drag, or always with
    /// <c>HULTUI_VULKAN_FIXED_EXTENT=1</c>: otherwise every new size rebuilds.</para>
    ///
    /// <para>No device wait either, because nothing is being destroyed — that wait was there to
    /// make it safe to throw the old images away.</para>
    /// </summary>
    public void RecreateSwapchain(int widthPx, int heightPx) =>
        Rebuild(widthPx, heightPx, force: false);

    /// <param name="force">Set when the driver has told us the swapchain is out of date, which
    /// no amount of "the window still fits" may override — the images have to be replaced
    /// whatever their size. Without this, an OUT_OF_DATE on the over-allocated path would be
    /// answered by doing nothing, acquire would keep failing, and the window would never draw
    /// again.</param>
    private void Rebuild(int widthPx, int heightPx, bool force)
    {
        if (_disposed || IsLost) return;
        try
        {
            RebuildSwapchain(widthPx, heightPx, force);
        }
        catch (VulkanFailureException e)
        {
            Lose(e.Message);
        }
    }

    private void RebuildSwapchain(int widthPx, int heightPx, bool force)
    {
        // A swapchain built one-to-one is not optional here. Without ONE_TO_ONE the presented
        // extent must equal the window's, so skipping a rebuild because the window merely got
        // SMALLER would leave an oversized swapchain being scaled — the artefact, reintroduced.
        // Leaving this check out also made HULTUI_VULKAN_FIXED_EXTENT=0 a dishonest "before": it
        // kept the skipping and lost only the scaling that justifies it.
        if (VulkanSwapchainChoice.CanKeepSwapchain(force, _builtOneToOne && OverAllocating, !_swapchain.IsNull,
                widthPx, heightPx, _allocWidthPx, _allocHeightPx)
            && FormatUnchanged())
        {
            _widthPx = widthPx;
            _heightPx = heightPx;
            return;
        }

        // Every way the images go passes here (or through Dispose): the renderer's render
        // targets over them go first.
        _swapchainReleasing?.Invoke();
        Check(_vk.DeviceWaitIdle(_device), "vkDeviceWaitIdle");
        _haveAcquired = false;
        _acquireBarrier.Reset();
        BuildSwapchain(widthPx, heightPx);
    }

    /// <summary>Whether the format would be chosen again, asking the surface only when the answer
    /// it gave last may no longer hold (<see cref="VulkanSwapchainChoice.FormatStillChosen"/>).</summary>
    private bool FormatUnchanged()
    {
        if (VulkanSwapchainChoice.FormatStillChosen(_formatChosenForWide, WantsWideColor)) return true;
        if (ChooseFormat(out _, trace: false) != _format) return false;
        _formatChosenForWide = WantsWideColor;
        return true;
    }

    /// <summary>
    /// Builds the swapchain a surface with no area went without, once it has area again, and
    /// says whether there is one now. While the window stays minimized this costs one
    /// capabilities query and no device wait, so a frame asked of it stays cheap.
    /// </summary>
    private bool RebuildOnceSurfaceHasArea()
    {
        var capabilities = new VkSurfaceCapabilitiesKHR();
        if (Noted(_vk.GetSurfaceCapabilities(_physicalDevice, _surface, &capabilities),
                "vkGetPhysicalDeviceSurfaceCapabilitiesKHR") != VkResult.Success)
            return false;
        // 0xFFFFFFFF is "you choose" (Wayland): then the window's own size is the area.
        bool hasArea = capabilities.currentExtent.width == uint.MaxValue
            ? _widthPx > 0 && _heightPx > 0
            : capabilities.currentExtent.width > 0 && capabilities.currentExtent.height > 0;
        if (!hasArea) return false;
        Rebuild(_widthPx, _heightPx, force: true);
        return !_swapchain.IsNull;
    }

    public void Dispose()
    {
        if (_disposed) return;
        // A renderer still holding targets over the images lets them go first. The window
        // disposes its surface before this host, which unsubscribes, so this is a backstop.
        _swapchainReleasing?.Invoke();
        _swapchainReleasing = null;
        _disposed = true;

        // The pointer checks matter only after an Init that threw inside LoadDevice; everything
        // else below was created after LoadDevice finished, so its own null checks cover it.
        if (!_device.IsNull && _vk.DeviceWaitIdle is not null && _vk.DestroyDevice is not null)
        {
            _vk.DeviceWaitIdle(_device);
            // Before the pool and the device: the shared image is bound to both, and the GL
            // context that also names it outlives neither.
            DisposeInterop();
            DestroyPerImageObjects();
            if (!_acquireFence.IsNull) _vk.DestroyFence(_device, _acquireFence, 0);
            if (!_pool.IsNull) _vk.DestroyCommandPool(_device, _pool, 0);
            if (!_swapchain.IsNull) _vk.DestroySwapchain(_device, _swapchain, 0);
            _vk.DestroyDevice(_device, 0);
        }
        // Only now: the backstop call at the top can still flush the renderer's work through
        // RendererSubmit. A later device may get the same queue handle, so only this host's entry goes.
        if (_rendererSubmitsPassHere)
            RendererQueues.TryRemove(new KeyValuePair<nint, SdlVulkanHost>(_queue.Handle, this));
        // Guarded because Dispose also cleans up after an Init that threw, which can be before
        // LoadInstance resolved these.
        if (!_surface.IsNull && _vk.DestroySurface is not null) _vk.DestroySurface(_instance, _surface, 0);
        if (!_instance.IsNull && _vk.DestroyInstance is not null) _vk.DestroyInstance(_instance, 0);
        if (_features2 != 0) System.Runtime.InteropServices.Marshal.FreeHGlobal(_features2);
    }
}
