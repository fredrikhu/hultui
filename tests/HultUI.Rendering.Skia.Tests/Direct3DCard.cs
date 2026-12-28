using System.Runtime.InteropServices;
using HultUI.Testing;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>A Direct3D 12 device and queue with no window and no engine behind them: Windows' own software card (WARP),
/// which every Windows has, or one of the computer's.</summary>
internal sealed unsafe class Direct3DCard : GraphicsCard
{
    public nint Device { get; }
    public nint Adapter { get; }
    public nint Queue { get; }
    public override string Name { get; }

    private const int NotFound = unchecked((int)0x887A0002);

    /// <summary>The number of Windows' software card.</summary>
    public const int Software = -1;

    /// <summary>The computer's own cards that have Direct3D 12, by number; none in CI.</summary>
    public static List<int> OfThisComputer()
    {
        List<int> found = [];
        for (int i = 0; OperatingSystem.IsWindows() && i < 8; i++)
        {
            using var card = Open(i);
            // Windows lists its software card with the others.
            if (card is not null && !card.Name.StartsWith("Microsoft Basic Render", StringComparison.Ordinal)) found.Add(i);
        }
        return found;
    }

    /// <summary>Null where there is no such card, or none with Direct3D 12.</summary>
    /// <param name="card">A number from 0 up, or <see cref="Software"/>.</param>
    /// <param name="checkedByWindows">With the debug layer, which has to be installed ("Graphics Tools"), and says what
    /// breaks a rule of the API: <see cref="Broken"/>. It stays on for every device the process makes later.</param>
    public static Direct3DCard? Open(int card = Software, bool checkedByWindows = false)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (checkedByWindows)
        {
            Guid debugId = new("344488b7-6846-474b-b989-f027448245e0");
            nint debug;
            if (D3D12GetDebugInterface(&debugId, &debug) < 0) return null;
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(debug, 3))(debug);
            Marshal.Release(debug);
        }
        Guid factoryId = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");   // IDXGIFactory4
        nint factory;
        if (CreateDXGIFactory2(0, &factoryId, &factory) < 0) return null;
        Guid adapterId = new("29038f61-3839-4626-91fd-086879011a05");   // IDXGIAdapter1
        nint adapter;
        int found = card == Software
            ? ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(factory, 27))(factory, &adapterId, &adapter)
            : ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(factory, 12))(factory, (uint)card, &adapter);
        Marshal.Release(factory);
        if (found < 0) return found == NotFound ? null : throw new InvalidOperationException($"No card: 0x{found:X8}");
        Guid deviceId = new("189819f1-1db6-4b57-be54-1821339b85f7");
        nint device;
        if (D3D12CreateDevice(adapter, 0xb000, &deviceId, &device) >= 0) return new Direct3DCard(device, adapter);
        Marshal.Release(adapter);
        return null;
    }

    private Direct3DCard(nint device, nint adapter)
    {
        (Device, Adapter) = (device, adapter);
        int* desc = stackalloc int[4];   // direct, normal, no flags, the only card
        (desc[0], desc[1], desc[2], desc[3]) = (0, 0, 0, 0);
        Guid queueId = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
        nint queue;
        int made = ((delegate* unmanaged[Stdcall]<nint, int*, Guid*, nint*, int>)Slot(device, 8))(device, desc, &queueId, &queue);
        if (made < 0) throw new InvalidOperationException($"No queue: 0x{made:X8}");
        Queue = queue;
        char* text = stackalloc char[160];   // DXGI_ADAPTER_DESC, whose first field is the name, 128 letters
        ((delegate* unmanaged[Stdcall]<nint, char*, int>)Slot(adapter, 8))(adapter, text);
        Name = new string(text) + ", Direct3D 12";
    }

    /// <summary>Whether Windows' debug layer for Direct3D 12 ("Graphics Tools") is installed. Asking turns nothing on.</summary>
    public static bool CanBeChecked
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            Guid debugId = new("344488b7-6846-474b-b989-f027448245e0");
            nint debug;
            if (D3D12GetDebugInterface(&debugId, &debug) < 0) return false;
            Marshal.Release(debug);
            return true;
        }
    }

    /// <summary>How many hold on to a COM object, the caller left out.</summary>
    public static int Holders(nint com)
    {
        Marshal.AddRef(com);
        return Marshal.Release(com);
    }

    public override SkiaCardContext NewContext() => new SkiaDirect3DContext(Device, Adapter, Queue);

    /// <inheritdoc/>
    /// <remarks>By Windows' debug layer.</remarks>
    public override List<string>? Broken() => Direct3DMessages.Take(Device) is { } said ? Direct3DMessages.Broken(said) : null;

    public override void Dispose()
    {
        Marshal.Release(Queue);
        Marshal.Release(Device);
        Marshal.Release(Adapter);
    }

    private static nint Slot(nint com, int index) => (*(nint**)com)[index];

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory2(uint flags, Guid* iid, nint* made);

    [DllImport("d3d12.dll")]
    private static extern int D3D12CreateDevice(nint adapter, int featureLevel, Guid* iid, nint* made);

    [DllImport("d3d12.dll")]
    private static extern int D3D12GetDebugInterface(Guid* iid, nint* made);
}
