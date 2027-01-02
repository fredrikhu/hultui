using System.Runtime.InteropServices;
using HultUI.Core.DevTools;
using Vortice.Vulkan;

namespace HultUI.Platform.SDL3;

/// <summary>
/// What the host does when its device is lost: the driver restarted or was updated, or the GPU hung
/// and was reset. Vulkan says so with <c>VK_ERROR_DEVICE_LOST</c> from nearly any call, and from
/// then on from every one, except those that destroy. Nothing of the device can be used again, and a
/// device cannot be repaired: the window disposes this host and makes another, with an instance of
/// its own, which is also what lets the loader find a driver that was replaced
/// (<c>SDL3Window.TryRestoreGraphics</c>).
///
/// <para>So the host's part is to notice, whoever's call it was, and then to do nothing quietly: no
/// frame, no swapchain, no exception. Before this, an acquire that failed returned "no frame this
/// time" and the window never drew again, and any other call threw out of the frame and ended the
/// app.</para>
///
/// <para>A lost surface (<c>VK_ERROR_SURFACE_LOST_KHR</c>) and any other failure of a call a frame
/// cannot do without is treated the same: a driver on its way down answers with more than one
/// error, and starting over is the one answer to all of them.</para>
/// </summary>
internal sealed unsafe partial class SdlVulkanHost
{
    /// <summary>A Vulkan call failed. Out of <see cref="Create"/> it reaches the window, which
    /// falls back to another renderer; once the host runs, its own entry points catch it.</summary>
    private sealed class VulkanFailureException(string message) : InvalidOperationException(message);

    /// <summary>Whether the device has been lost. The host then draws nothing and is only good for
    /// disposing.</summary>
    public bool IsLost => LossReason is not null;

    /// <summary>The call that said so and what it answered, or null while the device lives.</summary>
    public string? LossReason { get; private set; }

    /// <summary>Made, with its first swapchain. Until then a failure is the window's to handle.</summary>
    private bool _running;

    private void Lose(string reason)
    {
        if (!_running || IsLost) return;
        LossReason = reason;
        StartupTrace.Mark($"vulkan device lost: {reason}");
    }

    /// <summary>Passes a result on, having looked whether it says the device is gone.</summary>
    private VkResult Noted(VkResult result, string what)
    {
        if (result is VkResult.ErrorDeviceLost or VkResult.ErrorSurfaceLostKHR) Lose($"{what}: {result}");
        return result;
    }

    private void Check(VkResult result, string what)
    {
        if (Noted(result, what) != VkResult.Success) throw new VulkanFailureException($"{what}: {result}");
    }

    /// <summary>
    /// Asks the driver whether the device is still there, for a window that draws nothing and would
    /// not find out. The queue is idle then, so the wait is no wait.
    /// </summary>
    public void LookForLoss()
    {
        if (!_running || _disposed || IsLost) return;
        Noted(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle");
    }

    // ──── Trying it: HULTUI_INPUT_SCRIPT=lose-graphics, Window.SimulateGraphicsLoss ────

    /// <summary>Which call finds a simulated loss.</summary>
    internal enum LossPoint
    {
        /// <summary>The renderer's submit, as most real losses are found: Skia gives its context up
        /// by itself, in the middle of a frame.</summary>
        Submit,
        Acquire,
        Present,
    }

    /// <summary>
    /// From now on the device answers that it is lost, at <paramref name="at"/>. It is not, so what
    /// the host and Skia then destroy is destroyed on a live device, as the real thing allows.
    /// </summary>
    public void SimulateLoss(LossPoint at = LossPoint.Submit)
    {
        switch (at)
        {
            case LossPoint.Submit: _vk.QueueSubmit = &LostSubmit; break;
            case LossPoint.Acquire: _vk.AcquireNextImage = &LostAcquire; break;
            case LossPoint.Present: _vk.QueuePresent = &LostPresent; break;
        }
    }

    [UnmanagedCallersOnly]
    private static VkResult LostSubmit(VkQueue queue, uint count, VkSubmitInfo* submits, VkFence fence) =>
        VkResult.ErrorDeviceLost;

    [UnmanagedCallersOnly]
    private static VkResult LostAcquire(VkDevice device, VkSwapchainKHR swapchain, ulong timeout,
        VkSemaphore semaphore, VkFence fence, uint* index) => VkResult.ErrorDeviceLost;

    [UnmanagedCallersOnly]
    private static VkResult LostPresent(VkQueue queue, VkPresentInfoKHR* present) => VkResult.ErrorDeviceLost;
}
