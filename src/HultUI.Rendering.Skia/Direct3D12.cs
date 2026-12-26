using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HultUI.Rendering.Skia;

/// <summary>What <see cref="SkiaDirect3DRenderSurface"/> asks of Direct3D 12 itself, through the device's own table of
/// functions: SkiaSharp has no wrapper of the API.</summary>
internal static unsafe class Direct3D12
{
    /// <summary>DXGI_FORMAT_R8G8B8A8_UNORM.</summary>
    public const uint Rgba8 = 28;

    public static readonly Guid Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");

    [StructLayout(LayoutKind.Sequential)]
    public struct HeapProperties { public int Type, PageProperty, Pool; public uint CreationNode, VisibleNode; }

    [StructLayout(LayoutKind.Sequential)]
    public struct ResourceDesc
    {
        public int Dimension;
        public ulong Alignment, Width;
        public uint Height;
        public ushort Depth, Mips;
        public uint Format, Samples, Quality;
        public int Layout, Flags;
    }

    public const int AllowRenderTarget = 0x1, AllowDepthStencil = 0x2, AllowSimultaneousAccess = 0x20;

    /// <summary>
    /// A texture to paint into that any queue may read at the same time: an <c>ID3D12Resource</c>, all zeros, that the
    /// caller releases.
    /// </summary>
    /// <remarks>"Simultaneous access" is what lets two that know nothing of each other share it. Such a texture is back
    /// in the common state after every submission, by itself, so neither has to be told what state the other left it in.</remarks>
    public static nint CreateSharedTarget(nint device, int width, int height)
    {
        var desc = new ResourceDesc
        {
            Dimension = 3, Width = (ulong)width, Height = (uint)height, Depth = 1, Mips = 1, Format = Rgba8, Samples = 1,
            Flags = AllowRenderTarget | AllowSimultaneousAccess,
        };
        var iid = Resource;
        nint made;
        int result = CreateCommitted(device, &desc, 0, null, &iid, &made);
        return result >= 0 ? made
            : throw new InvalidOperationException($"The graphics card gave no texture of {width}x{height} pixels (0x{result:X8}).");
    }

    /// <summary>A resource in the card's own memory with a heap to itself, all zeros.</summary>
    public static int CreateCommitted(nint device, ResourceDesc* desc, int state, void* clear, Guid* iid, nint* made)
    {
        var heap = new HeapProperties { Type = 1 };   // DEFAULT
        return ((delegate* unmanaged[Stdcall]<nint, HeapProperties*, int, ResourceDesc*, int, void*, Guid*, nint*, int>)
            (*(nint**)device)[27])(device, &heap, 0, desc, state, clear, iid, made);
    }
}

/// <summary>
/// The host's <c>ID3D12Device</c> as Skia gets it: every call goes to the device, but for one that Skia uses wrongly.
///
/// <para><b>What it puts right.</b> Skia (m158) places its render targets in heaps it shares among them, and draws into
/// some, a soft shadow's for one, without clearing or discarding them first. Direct3D 12 wants one of the two for a
/// placed target, whose compression data is otherwise what the last one there left: wrong pixels, on the cards that keep
/// such data. Here each gets a heap to itself, which comes zeroed and needs neither. The debug layer says so: error
/// 1422 without this, none with it (<c>SkiaDirect3DRenderSurfaceTests</c>).</para>
///
/// <para>It counts pipelines too: each is a few milliseconds of shader compiling, so how many a frame made says
/// whether they were prepared (<see cref="SkiaDirect3DContext.Prepare"/>).</para>
/// </summary>
/// <remarks>A COM object by hand: a pointer to a table of functions, and behind it what those need. It answers for
/// <c>ID3D12Device</c> and nothing newer, and Skia asks for nothing newer that it cannot do without. References are
/// counted on the device itself; the memory here goes with <see cref="Dispose"/>, after Skia.</remarks>
internal sealed unsafe class Direct3D12DeviceForSkia : IDisposable
{
    private const int Slots = 44;
    private const int CreateGraphicsPipelineState = 10, CreatePlacedResource = 29;

    [StructLayout(LayoutKind.Sequential)]
    private struct Object { public nint* Table; public nint Device; public int Pipelines; }

    private static readonly nint* Table = MakeTable();
    private static readonly Guid Unknown = new("00000000-0000-0000-c000-000000000046"),
        D3DObject = new("c4fec28f-7966-4e95-9f94-f431cb56c3b8"), D3DDevice = new("189819f1-1db6-4b57-be54-1821339b85f7");

    private Object* _object;

    public Direct3D12DeviceForSkia(nint device)
    {
        _object = (Object*)NativeMemory.AllocZeroed((nuint)sizeof(Object));
        _object->Table = Table;
        _object->Device = device;
    }

    public nint Pointer => (nint)_object;

    /// <summary>How many graphics pipelines Skia has had made.</summary>
    public int Pipelines => _object is null ? 0 : Volatile.Read(ref _object->Pipelines);

    public void Dispose()
    {
        NativeMemory.Free(_object);
        _object = null;
    }

    // ──── the two that do something ────

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnCreatePlacedResource(Object* self, nint heap, ulong offset, Direct3D12.ResourceDesc* desc, int state, void* clear, Guid* iid, nint* made) =>
        (desc->Flags & (Direct3D12.AllowRenderTarget | Direct3D12.AllowDepthStencil)) != 0
            ? Direct3D12.CreateCommitted(self->Device, desc, state, clear, iid, made)
            : ((delegate* unmanaged[Stdcall]<nint, nint, ulong, Direct3D12.ResourceDesc*, int, void*, Guid*, nint*, int>)Real(self, CreatePlacedResource))(
                self->Device, heap, offset, desc, state, clear, iid, made);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnCreateGraphicsPipelineState(Object* self, nint desc, nint iid, nint made)
    {
        Interlocked.Increment(ref self->Pipelines);
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int>)Real(self, CreateGraphicsPipelineState))(self->Device, desc, iid, made);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnQueryInterface(Object* self, Guid* iid, nint* made)
    {
        bool known = *iid == D3DDevice || *iid == D3DObject || *iid == Unknown;
        *made = known ? (nint)self : 0;
        if (known) Marshal.AddRef(self->Device);
        return known ? 0 : unchecked((int)0x80004002);   // E_NOINTERFACE
    }

    // ──── the rest, handed on ────
    //
    // By shape: how many arguments there are and how wide. P is a pointer or a handle, which is as wide as one.

    private static nint Real(Object* self, int slot) => (*(nint**)self->Device)[slot];

    private static nint* MakeTable()
    {
        var t = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(Direct3D12DeviceForSkia), Slots * sizeof(nint));
        t[0] = (nint)(delegate* unmanaged[Stdcall]<Object*, Guid*, nint*, int>)&OnQueryInterface;
        t[1] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint>)&AddRef;
        t[2] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint>)&Release;
        t[3] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&GetPrivateData;
        t[4] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, uint, nint, int>)&SetPrivateData;
        t[5] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, int>)&SetPrivateDataInterface;
        t[6] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, int>)&SetName;
        t[7] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint>)&GetNodeCount;
        t[8] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&CreateCommandQueue;
        t[9] = (nint)(delegate* unmanaged[Stdcall]<Object*, int, nint, nint, int>)&CreateCommandAllocator;
        t[10] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&OnCreateGraphicsPipelineState;
        t[11] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&CreateComputePipelineState;
        t[12] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint, int, nint, nint, nint, nint, int>)&CreateCommandList;
        t[13] = (nint)(delegate* unmanaged[Stdcall]<Object*, int, nint, uint, int>)&CheckFeatureSupport;
        t[14] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&CreateDescriptorHeap;
        t[15] = (nint)(delegate* unmanaged[Stdcall]<Object*, int, uint>)&GetDescriptorHandleIncrementSize;
        t[16] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint, nint, nuint, nint, nint, int>)&CreateRootSignature;
        t[17] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nuint, void>)&CreateConstantBufferView;
        t[18] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nuint, void>)&CreateShaderResourceView;
        t[19] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, nuint, void>)&CreateUnorderedAccessView;
        t[20] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nuint, void>)&CreateRenderTargetView;
        t[21] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nuint, void>)&CreateDepthStencilView;
        t[22] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nuint, void>)&CreateSampler;
        t[23] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint, nint, nint, uint, nint, nint, int, void>)&CopyDescriptors;
        t[24] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint, nuint, nuint, int, void>)&CopyDescriptorsSimple;
        t[25] = (nint)(delegate* unmanaged[Stdcall, MemberFunction]<Object*, uint, uint, nint, AllocationInfo>)&GetResourceAllocationInfo;
        t[26] = (nint)(delegate* unmanaged[Stdcall, MemberFunction]<Object*, uint, int, Direct3D12.HeapProperties>)&GetCustomHeapProperties;
        t[27] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, int, nint, int, nint, nint, nint, int>)&CreateCommittedResource;
        t[28] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&CreateHeap;
        t[29] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, ulong, Direct3D12.ResourceDesc*, int, void*, Guid*, nint*, int>)&OnCreatePlacedResource;
        t[30] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, int, nint, nint, nint, int>)&CreateReservedResource;
        t[31] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, uint, nint, nint, int>)&CreateSharedHandle;
        t[32] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&OpenSharedHandle;
        t[33] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, uint, nint, int>)&OpenSharedHandleByName;
        t[34] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint, nint, int>)&MakeResident;
        t[35] = (nint)(delegate* unmanaged[Stdcall]<Object*, uint, nint, int>)&Evict;
        t[36] = (nint)(delegate* unmanaged[Stdcall]<Object*, ulong, int, nint, nint, int>)&CreateFence;
        t[37] = (nint)(delegate* unmanaged[Stdcall]<Object*, int>)&GetDeviceRemovedReason;
        t[38] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, uint, uint, ulong, nint, nint, nint, nint, void>)&GetCopyableFootprints;
        t[39] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, int>)&CreateQueryHeap;
        t[40] = (nint)(delegate* unmanaged[Stdcall]<Object*, int, int>)&SetStablePowerState;
        t[41] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, nint, int>)&CreateCommandSignature;
        t[42] = (nint)(delegate* unmanaged[Stdcall]<Object*, nint, nint, nint, nint, nint, uint, nint, void>)&GetResourceTiling;
        t[43] = (nint)(delegate* unmanaged[Stdcall, MemberFunction]<Object*, Luid>)&GetAdapterLuid;
        return t;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AllocationInfo { public ulong Size, Alignment; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid { public uint Low; public int High; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Object* s) => ((delegate* unmanaged[Stdcall]<nint, uint>)Real(s, 1))(s->Device);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Object* s) => ((delegate* unmanaged[Stdcall]<nint, uint>)Real(s, 2))(s->Device);

    private static int PPP(Object* s, int slot, nint a, nint b, nint c) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int>)Real(s, slot))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetPrivateData(Object* s, nint a, nint b, nint c) => PPP(s, 3, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateCommandQueue(Object* s, nint a, nint b, nint c) => PPP(s, 8, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateComputePipelineState(Object* s, nint a, nint b, nint c) => PPP(s, 11, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateDescriptorHeap(Object* s, nint a, nint b, nint c) => PPP(s, 14, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateHeap(Object* s, nint a, nint b, nint c) => PPP(s, 28, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OpenSharedHandle(Object* s, nint a, nint b, nint c) => PPP(s, 32, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateQueryHeap(Object* s, nint a, nint b, nint c) => PPP(s, 39, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetPrivateData(Object* s, nint a, uint b, nint c) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, int>)Real(s, 4))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetPrivateDataInterface(Object* s, nint a, nint b) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Real(s, 5))(s->Device, a, b);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetName(Object* s, nint a) => ((delegate* unmanaged[Stdcall]<nint, nint, int>)Real(s, 6))(s->Device, a);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetNodeCount(Object* s) => ((delegate* unmanaged[Stdcall]<nint, uint>)Real(s, 7))(s->Device);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateCommandAllocator(Object* s, int a, nint b, nint c) =>
        ((delegate* unmanaged[Stdcall]<nint, int, nint, nint, int>)Real(s, 9))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateCommandList(Object* s, uint a, int b, nint c, nint d, nint e, nint f) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, int, nint, nint, nint, nint, int>)Real(s, 12))(s->Device, a, b, c, d, e, f);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CheckFeatureSupport(Object* s, int a, nint b, uint c) =>
        ((delegate* unmanaged[Stdcall]<nint, int, nint, uint, int>)Real(s, 13))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetDescriptorHandleIncrementSize(Object* s, int a) =>
        ((delegate* unmanaged[Stdcall]<nint, int, uint>)Real(s, 15))(s->Device, a);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateRootSignature(Object* s, uint a, nint b, nuint c, nint d, nint e) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, nuint, nint, nint, int>)Real(s, 16))(s->Device, a, b, c, d, e);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CreateConstantBufferView(Object* s, nint a, nuint b) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nuint, void>)Real(s, 17))(s->Device, a, b);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CreateShaderResourceView(Object* s, nint a, nint b, nuint c) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nuint, void>)Real(s, 18))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CreateUnorderedAccessView(Object* s, nint a, nint b, nint c, nuint d) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nuint, void>)Real(s, 19))(s->Device, a, b, c, d);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CreateRenderTargetView(Object* s, nint a, nint b, nuint c) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nuint, void>)Real(s, 20))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CreateDepthStencilView(Object* s, nint a, nint b, nuint c) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nuint, void>)Real(s, 21))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CreateSampler(Object* s, nint a, nuint b) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nuint, void>)Real(s, 22))(s->Device, a, b);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CopyDescriptors(Object* s, uint a, nint b, nint c, uint d, nint e, nint f, int g) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, uint, nint, nint, int, void>)Real(s, 23))(s->Device, a, b, c, d, e, f, g);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void CopyDescriptorsSimple(Object* s, uint a, nuint b, nuint c, int d) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nuint, nuint, int, void>)Real(s, 24))(s->Device, a, b, c, d);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static AllocationInfo GetResourceAllocationInfo(Object* s, uint a, uint b, nint c) =>
        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, uint, uint, nint, AllocationInfo>)Real(s, 25))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static Direct3D12.HeapProperties GetCustomHeapProperties(Object* s, uint a, int b) =>
        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, uint, int, Direct3D12.HeapProperties>)Real(s, 26))(s->Device, a, b);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateCommittedResource(Object* s, nint a, int b, nint c, int d, nint e, nint f, nint g) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, int, nint, int, nint, nint, nint, int>)Real(s, 27))(s->Device, a, b, c, d, e, f, g);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateReservedResource(Object* s, nint a, int b, nint c, nint d, nint e) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, int, nint, nint, nint, int>)Real(s, 30))(s->Device, a, b, c, d, e);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateSharedHandle(Object* s, nint a, nint b, uint c, nint d, nint e) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, nint, nint, int>)Real(s, 31))(s->Device, a, b, c, d, e);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OpenSharedHandleByName(Object* s, nint a, uint b, nint c) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, int>)Real(s, 33))(s->Device, a, b, c);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MakeResident(Object* s, uint a, nint b) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)Real(s, 34))(s->Device, a, b);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Evict(Object* s, uint a, nint b) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)Real(s, 35))(s->Device, a, b);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateFence(Object* s, ulong a, int b, nint c, nint d) =>
        ((delegate* unmanaged[Stdcall]<nint, ulong, int, nint, nint, int>)Real(s, 36))(s->Device, a, b, c, d);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetDeviceRemovedReason(Object* s) => ((delegate* unmanaged[Stdcall]<nint, int>)Real(s, 37))(s->Device);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void GetCopyableFootprints(Object* s, nint a, uint b, uint c, ulong d, nint e, nint f, nint g, nint h) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, ulong, nint, nint, nint, nint, void>)Real(s, 38))(s->Device, a, b, c, d, e, f, g, h);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetStablePowerState(Object* s, int a) => ((delegate* unmanaged[Stdcall]<nint, int, int>)Real(s, 40))(s->Device, a);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateCommandSignature(Object* s, nint a, nint b, nint c, nint d) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint, int>)Real(s, 41))(s->Device, a, b, c, d);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void GetResourceTiling(Object* s, nint a, nint b, nint c, nint d, nint e, uint f, nint g) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint, nint, uint, nint, void>)Real(s, 42))(s->Device, a, b, c, d, e, f, g);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall), typeof(CallConvMemberFunction)])]
    private static Luid GetAdapterLuid(Object* s) => ((delegate* unmanaged[Stdcall, MemberFunction]<nint, Luid>)Real(s, 43))(s->Device);
}
