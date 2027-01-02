using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DriverReset;

/// <summary>A Direct3D 11 device that does nothing but say when the GPU was reset. Direct3D is another
/// driver in the same process than OpenGL and Vulkan, which NVIDIA has in one file, nvoglv64.dll.</summary>
internal sealed unsafe class Direct3D
{
    private nint _device;

    [SupportedOSPlatform("windows")]
    public static Direct3D? Create()
    {
        int result = Native.D3D11CreateDevice(0, 1, 0, 0, 0, 0, 7, out nint device, 0, 0);
        return result < 0 ? null : new Direct3D { _device = device };
    }

    /// <summary>ID3D11Device::GetDeviceRemovedReason.</summary>
    public int Reason => ((delegate* unmanaged<nint, int>)(*(nint**)_device)[39])(_device);

    public bool Removed => Reason != 0;

    public void Release() => Marshal.Release(_device);
}
