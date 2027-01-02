using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

// Windows' toast notifications through raw WinRT activation and source-generated COM
// (docs/design/NOTIFICATIONS.md §3): no CsWinRT projection, so HultUI stays net11.0 and NativeAOT
// generates nothing at run time. Each interface declares its methods in the order of the Windows
// SDK's windows.ui.notifications.h / windows.data.xml.dom.h, up to the last one HultUI calls;
// the IIDs come from the same headers.
namespace HultUI.WindowsToasts;

[SupportedOSPlatform("windows")]
internal static partial class WinRt
{
    public static readonly StrategyBasedComWrappers Wrappers = new();

    public static readonly Guid IidManagerStatics = new("50ac103f-d235-4598-bbef-98fe4d1a3ad4");
    public static readonly Guid IidToastFactory = new("04124b20-82c6-4229-b109-fd9ed4662b53");
    public static readonly Guid IidScheduledFactory = new("e7bed191-0bb9-4189-8394-31761b476fd7");

    /// <summary>A class's activation factory, as <typeparamref name="T"/>.</summary>
    public static T Factory<T>(string classId, Guid iid)
    {
        using var name = new HString(classId);
        Check(RoGetActivationFactory(name.Handle, iid, out nint factory), "RoGetActivationFactory " + classId);
        return Wrap<T>(factory);
    }

    /// <summary>A new instance of a class with a default constructor, as <typeparamref name="T"/>.</summary>
    public static T Activate<T>(string classId)
    {
        using var name = new HString(classId);
        Check(RoActivateInstance(name.Handle, out nint instance), "RoActivateInstance " + classId);
        return Wrap<T>(instance);
    }

    private static T Wrap<T>(nint unknown)
    {
        try
        {
            return (T)Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.None);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new COMException($"{what} (0x{hr:X8})", hr);
    }

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint classId, in Guid iid, out nint factory);

    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint classId, out nint instance);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int WindowsCreateString(string text, int length, out nint handle);

    [LibraryImport("combase.dll")]
    internal static partial int WindowsDeleteString(nint handle);

    [LibraryImport("combase.dll")]
    internal static unsafe partial char* WindowsGetStringRawBuffer(nint handle, out uint length);

    /// <summary>An HSTRING's text; deletes the handle, which the caller received and owns.</summary>
    public static unsafe string Take(nint handle)
    {
        if (handle == 0) return "";
        try
        {
            char* text = WindowsGetStringRawBuffer(handle, out uint length);
            return new string(text, 0, (int)length);
        }
        finally
        {
            WindowsDeleteString(handle);
        }
    }
}

/// <summary>A WinRT string for the length of one call.</summary>
[SupportedOSPlatform("windows")]
internal readonly struct HString : IDisposable
{
    public HString(string text)
    {
        WinRt.Check(WinRt.WindowsCreateString(text, text.Length, out var handle), "WindowsCreateString");
        Handle = handle;
    }

    /// <summary>The HSTRING; 0 for the empty string, which WinRT takes as one.</summary>
    public nint Handle { get; }

    public void Dispose()
    {
        if (Handle != 0) WinRt.WindowsDeleteString(Handle);
    }
}

[GeneratedComInterface, Guid("AF86E2E0-B12D-4c6a-9C5A-D7AA65101E90")]
internal partial interface IInspectable
{
    void GetIids(out uint count, out nint iids);
    void GetRuntimeClassName(out nint name);
    void GetTrustLevel(out int level);
}

[GeneratedComInterface, Guid("50ac103f-d235-4598-bbef-98fe4d1a3ad4")]
internal partial interface IToastNotificationManagerStatics : IInspectable
{
    void CreateToastNotifier(out IToastNotifier notifier);
    void CreateToastNotifierWithId(nint applicationId, out IToastNotifier notifier);
}

[GeneratedComInterface, Guid("7ab93c52-0e48-4750-ba9d-1a4113981847")]
internal partial interface IToastNotificationManagerStatics2 : IInspectable
{
    void get_History(out IToastNotificationHistory history);
}

[GeneratedComInterface, Guid("5caddc63-01d3-4c97-986f-0533483fee14")]
internal partial interface IToastNotificationHistory : IInspectable
{
    void RemoveGroup(nint group);
    void RemoveGroupWithId(nint group, nint applicationId);
    void RemoveGroupedTagWithId(nint tag, nint group, nint applicationId);
    void RemoveGroupedTag(nint tag, nint group);
    void Remove(nint tag);
    void Clear();
    void ClearWithId(nint applicationId);
}

[GeneratedComInterface, Guid("3bc3d253-2f31-4092-9129-8ad5abf067da")]
internal partial interface IToastNotificationHistory2 : IInspectable
{
    void GetHistory(out IToastNotificationVector toasts);
    void GetHistoryWithId(nint applicationId, out IToastNotificationVector toasts);
}

[GeneratedComInterface, Guid("75927b93-03f3-41ec-91d3-6e5bac1b38e7")]
internal partial interface IToastNotifier : IInspectable
{
    void Show(IToastNotification notification);
    void Hide(IToastNotification notification);
    void get_Setting(out int setting);
    void AddToSchedule(IScheduledToastNotification scheduled);
    void RemoveFromSchedule(IScheduledToastNotification scheduled);
    void GetScheduledToastNotifications(out IScheduledToastNotificationVector scheduled);
}

[GeneratedComInterface, Guid("f7f3a506-1e87-42d6-bcfb-b8c809fa5494")]
internal partial interface IXmlDocument : IInspectable { }

[GeneratedComInterface, Guid("6cd0e74e-ee65-4489-9ebf-ca43e87ba637")]
internal partial interface IXmlDocumentIO : IInspectable
{
    void LoadXml(nint xml);
}

[GeneratedComInterface, Guid("04124b20-82c6-4229-b109-fd9ed4662b53")]
internal partial interface IToastNotificationFactory : IInspectable
{
    void CreateToastNotification(IXmlDocument content, out IToastNotification toast);
}

[GeneratedComInterface, Guid("997e2675-059e-4e60-8b06-1760917c8b80")]
internal partial interface IToastNotification : IInspectable { }

[GeneratedComInterface, Guid("9dfb9fd1-143a-490e-90bf-b9fba7132de7")]
internal partial interface IToastNotification2 : IInspectable
{
    void put_Tag(nint value);
    void get_Tag(out nint value);
    void put_Group(nint value);
    void get_Group(out nint value);
    void put_SuppressPopup(byte value);
}

[GeneratedComInterface, Guid("e7bed191-0bb9-4189-8394-31761b476fd7")]
internal partial interface IScheduledToastNotificationFactory : IInspectable
{
    /// <param name="deliveryTime">Windows.Foundation.DateTime: 100 ns ticks since 1601 UTC, a FILETIME.</param>
    void CreateScheduledToastNotification(IXmlDocument content, long deliveryTime, out IScheduledToastNotification scheduled);
}

[GeneratedComInterface, Guid("79f577f8-0de7-48cd-9740-9b370490c838")]
internal partial interface IScheduledToastNotification : IInspectable { }

[GeneratedComInterface, Guid("a66ea09c-31b4-43b0-b5dd-7a40e85363b1")]
internal partial interface IScheduledToastNotification2 : IInspectable
{
    void put_Tag(nint value);
    void get_Tag(out nint value);
    void put_Group(nint value);
    void get_Group(out nint value);
    void put_SuppressPopup(byte value);
}

/// <summary>IVectorView&lt;ScheduledToastNotification&gt;: its parameterized IID from the SDK header.</summary>
[GeneratedComInterface, Guid("ba0aff1f-6a8a-5a7e-a9f7-505b6266a436")]
internal partial interface IScheduledToastNotificationVector : IInspectable
{
    void GetAt(uint index, out IScheduledToastNotification item);
    void get_Size(out uint size);
}

/// <summary>IVectorView&lt;ToastNotification&gt;: its parameterized IID from the SDK header.</summary>
[GeneratedComInterface, Guid("a819f3de-60aa-5159-8407-f0a7fb1f6832")]
internal partial interface IToastNotificationVector : IInspectable
{
    void GetAt(uint index, out IToastNotification item);
    void get_Size(out uint size);
}

// ──── A click on a toast: the COM activator (notificationactivationcallback.h) ────

[GeneratedComInterface, Guid("53E31837-6600-4A81-9395-75CFFE746F94")]
internal partial interface INotificationActivationCallback
{
    [PreserveSig]
    int Activate(nint appUserModelId, nint invokedArgs, nint data, uint count);
}

[GeneratedComInterface, Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(nint outer, in Guid iid, out nint instance);

    [PreserveSig]
    int LockServer(int doLock);
}
