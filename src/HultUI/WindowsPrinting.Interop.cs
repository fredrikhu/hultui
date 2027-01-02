using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using HultUI.WindowsToasts;

// Windows' print dialog, its PDF reader and Direct2D through raw WinRT activation and COM, as WindowsToasts.Interop.cs
// does and for its reasons. Each interface declares its methods in the order of the Windows SDK's
// windows.graphics.printing.h, PrintManagerInterop.h, DocumentSource.h and windows.foundation.h, up to the last one HultUI
// calls; the IIDs come from the same headers. Direct2D's and Direct3D's are long and HultUI needs few of their methods, so
// those are called by their place (Com).
namespace HultUI.WindowsPrintDialog;

[GeneratedComInterface, Guid("c5435a42-8d43-4e7b-a68a-ef311e392087")]
internal partial interface IPrintManagerInterop : IInspectable
{
    void GetForWindow(nint window, in Guid iid, out nint manager);
    void ShowPrintUIForWindowAsync(nint window, in Guid iid, out nint operation);
}

[GeneratedComInterface, Guid("35a99955-e6ab-4139-9abd-b86a729b3598")]
internal partial interface IPrintManagerStatic2 : IInspectable
{
    void IsSupported(out byte supported);
}

[GeneratedComInterface, Guid("ff2a9694-8c99-44fd-ae4a-19d9aa9a0f0a")]
internal partial interface IPrintManager : IInspectable
{
    void add_PrintTaskRequested(IPrintTaskRequestedHandler handler, out long cookie);
    void remove_PrintTaskRequested(long cookie);
}

[GeneratedComInterface, Guid("d0aff924-a31b-454c-a7b6-5d0cc522fc16")]
internal partial interface IPrintTaskRequestedEventArgs : IInspectable
{
    void get_Request(out nint request);
}

[GeneratedComInterface, Guid("6ff61e2e-2722-4240-a67c-f364849a17f3")]
internal partial interface IPrintTaskRequest : IInspectable
{
    void get_Deadline(out long deadline);
    void CreatePrintTask(nint title, IPrintTaskSourceRequestedHandler handler, out nint task);
}

[GeneratedComInterface, Guid("f9f067be-f456-41f0-9c98-5ce73e851410")]
internal partial interface IPrintTaskSourceRequestedArgs : IInspectable
{
    void get_Deadline(out long deadline);
    void SetSource(IPrintDocumentSource source);
}

[GeneratedComInterface, Guid("61d80247-6cf6-4fad-84e2-a5e82e2d4ceb")]
internal partial interface IPrintTask : IInspectable
{
    void get_Properties(out nint properties);
    void get_Source(out nint source);
    void get_Options(out nint options);
    void add_Previewing(nint handler, out long cookie);
    void remove_Previewing(long cookie);
    void add_Submitting(nint handler, out long cookie);
    void remove_Submitting(long cookie);
    void add_Progressing(nint handler, out long cookie);
    void remove_Progressing(long cookie);
    void add_Completed(IPrintTaskCompletedHandler handler, out long cookie);
}

[GeneratedComInterface, Guid("5bcd34af-24e9-4c10-8d07-14c346ba3fce")]
internal partial interface IPrintTaskCompletedEventArgs : IInspectable
{
    void get_Completion(out PrintTaskCompletion completion);
}

internal enum PrintTaskCompletion { Abandoned, Canceled, Failed, Submitted }

/// <summary>Windows.Graphics.Printing.PrintPageDescription: the sheet as it lies and what the printer can print of it, in
/// 1/96 inch.</summary>
internal struct PrintPageDescription
{
    public float Width, Height;
    public float PrintableX, PrintableY, PrintableWidth, PrintableHeight;
    public uint DpiX, DpiY;
}

[GeneratedComInterface, Guid("1bdbb474-4ed1-41eb-be3c-72d18ed67337")]
internal partial interface IPrintTaskOptionsCore : IInspectable
{
    void GetPageDescription(uint page, out PrintPageDescription description);
}

[GeneratedComInterface, Guid("c1b71832-9e93-4e55-814b-3326a59efce1")]
internal partial interface IPrintTaskOptionsCoreProperties : IInspectable
{
    void put_MediaSize(int value);
    void get_MediaSize(out int value);
    void put_MediaType(int value);
    void get_MediaType(out int value);
    void put_Orientation(int value);
}

[GeneratedComInterface, Guid("62e69e23-9a1e-4336-b74f-3cc7f4cff709")]
internal partial interface IPrintTaskOptionsCoreUIConfiguration : IInspectable
{
    void get_DisplayedOptions(out nint options);
}

[GeneratedComInterface, Guid("eb9b1606-9a36-4b59-8617-b217849262e1")]
internal partial interface IPrintTaskOptions2 : IInspectable
{
    void get_PageRangeOptions(out nint options);
    void get_CustomPageRanges(out nint ranges);
}

[GeneratedComInterface, Guid("ce6db728-1357-46b2-a923-79f995f448fc")]
internal partial interface IPrintPageRangeOptions : IInspectable
{
    void put_AllowAllPages(byte value);
    void get_AllowAllPages(out byte value);
    void put_AllowCurrentPage(byte value);
    void get_AllowCurrentPage(out byte value);
    void put_AllowCustomSetOfPages(byte value);
}

[GeneratedComInterface, Guid("f8a06c54-6e7c-51c5-57fd-0660c2d71513")]
internal partial interface IPrintPageRange : IInspectable
{
    /// <summary>From 1.</summary>
    void get_FirstPageNumber(out int value);
    void get_LastPageNumber(out int value);
}

/// <summary>IVector&lt;PrintPageRange&gt;: its parameterized IID from the SDK header.</summary>
[GeneratedComInterface, Guid("1d314a18-2a16-542f-a986-1b7841b878aa")]
internal partial interface IPrintPageRangeVector : IInspectable
{
    void GetAt(uint index, out nint range);
    void get_Size(out uint size);
}

/// <summary>IVector&lt;HSTRING&gt;: its parameterized IID worked out as WinRT's type system says.</summary>
[GeneratedComInterface, Guid("98b9acc1-4b56-532e-ac73-03d5291cca90")]
internal partial interface IStringVector : IInspectable
{
    void GetAt(uint index, out nint value);
    void get_Size(out uint size);
    void GetView(out nint view);
    void IndexOf(nint value, out uint index, out byte found);
    void SetAt(uint index, nint value);
    void InsertAt(uint index, nint value);
    void RemoveAt(uint index);
    void Append(nint value);
    void RemoveAtEnd();
    void Clear();
}

/// <summary>The names of the options a dialog can show.</summary>
[GeneratedComInterface, Guid("b4483d26-0dd0-4cd4-baff-930fc7d6a574")]
internal partial interface IStandardPrintTaskOptionsStatic : IInspectable
{
    void get_MediaSize(out nint name);
    void get_MediaType(out nint name);
    void get_Orientation(out nint name);
    void get_PrintQuality(out nint name);
    void get_ColorMode(out nint name);
    void get_Duplex(out nint name);
    void get_Collation(out nint name);
    void get_Staple(out nint name);
    void get_HolePunch(out nint name);
    void get_Binding(out nint name);
    void get_Copies(out nint name);
}

[GeneratedComInterface, Guid("bbf68e86-3858-41b3-a799-55dd9888d475")]
internal partial interface IStandardPrintTaskOptionsStatic3 : IInspectable
{
    void get_CustomPageRanges(out nint name);
}

[GeneratedComInterface, Guid("433a0b5f-c007-4788-90f2-08143d922599")]
internal partial interface IPdfDocumentStatics : IInspectable
{
    void LoadFromFileAsync(nint file, out nint operation);
    void LoadFromFileWithPasswordAsync(nint file, nint password, out nint operation);
    void LoadFromStreamAsync(nint stream, out nint operation);
}

// ──── What HultUI implements: the pages (DocumentSource.h), and the handlers of the events above ────

/// <summary>Only a name for <see cref="IPrintDocumentPageSource"/>, which the same object is.</summary>
[GeneratedComInterface, Guid("dedc0c30-f1eb-47df-aae6-ed5427511f01")]
internal partial interface IPrintDocumentSource : IInspectable { }

[GeneratedComInterface, Guid("a96bb1db-172e-4667-82b5-ad97a252318f")]
internal partial interface IPrintDocumentPageSource
{
    void GetPreviewPageCollection(nint target, out IPrintPreviewPageCollection pages);
    void MakeDocument(nint options, nint target);
}

[GeneratedComInterface, Guid("0b31cc62-d7ec-4747-9d6e-f2537d870f2b")]
internal partial interface IPrintPreviewPageCollection
{
    void Paginate(uint page, nint options);
    void MakePage(uint page, float width, float height);
}

/// <summary>TypedEventHandler&lt;PrintManager, PrintTaskRequestedEventArgs&gt;.</summary>
[GeneratedComInterface, Guid("8a8cb877-70c5-54ce-8b42-d790e2914859")]
internal partial interface IPrintTaskRequestedHandler
{
    void Invoke(nint sender, nint args);
}

[GeneratedComInterface, Guid("6c109fa8-5cb6-4b3a-8663-f39cb02dc9b4")]
internal partial interface IPrintTaskSourceRequestedHandler
{
    void Invoke(nint args);
}

/// <summary>TypedEventHandler&lt;PrintTask, PrintTaskCompletedEventArgs&gt;.</summary>
[GeneratedComInterface, Guid("b0b02549-b9ad-5226-898a-7b563b46640c")]
internal partial interface IPrintTaskCompletedHandler
{
    void Invoke(nint sender, nint args);
}

/// <summary>IAsyncOperationCompletedHandler&lt;bool&gt;.</summary>
[GeneratedComInterface, Guid("c1d3d1a2-ae17-5a5f-b5a2-bdcc8844889a")]
internal partial interface IBooleanCompletedHandler
{
    void Invoke(nint operation, int status);
}

/// <summary>IAsyncOperationCompletedHandler&lt;PdfDocument&gt;.</summary>
[GeneratedComInterface, Guid("8d4950b3-629d-5d7d-84cc-04c0dcf7942b")]
internal partial interface IPdfDocumentCompletedHandler
{
    void Invoke(nint operation, int status);
}

[GeneratedComInterface, Guid("a4ed5c81-76c9-40bd-8be6-b1d90fb20ae7")]
internal partial interface IAsyncActionCompletedHandler
{
    void Invoke(nint operation, int status);
}

/// <summary>An object that COM may call on any thread has this, and...</summary>
[GeneratedComInterface, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
internal partial interface IAgileObject { }

/// <summary>...for who asks the older way, COM's own free-threaded marshaler behind this (objidl.h).</summary>
[GeneratedComInterface, Guid("00000003-0000-0000-c000-000000000046")]
internal partial interface IMarshal
{
    void GetUnmarshalClass(in Guid iid, nint instance, uint context, nint reserved, uint flags, out Guid classId);
    void GetMarshalSizeMax(in Guid iid, nint instance, uint context, nint reserved, uint flags, out uint size);
    void MarshalInterface(nint stream, in Guid iid, nint instance, uint context, nint reserved, uint flags);
    void UnmarshalInterface(nint stream, in Guid iid, out nint instance);
    void ReleaseMarshalData(nint stream);
    void DisconnectObject(uint reserved);
}

/// <summary>
/// What HultUI gives the print system is called on the print system's threads. Without saying that it may be, COM would
/// bring each call to the UI thread, which has the pages to make that the call waits for.
/// </summary>
[SupportedOSPlatform("windows")]
internal abstract partial class AgileObject : IAgileObject, IMarshal
{
    private IMarshal? _marshaler;

    private IMarshal Marshaler
    {
        get
        {
            if (_marshaler is { } made) return made;
            WinRt.Check(CoCreateFreeThreadedMarshaler(0, out nint unknown), "CoCreateFreeThreadedMarshaler");
            try
            {
                return _marshaler = (IMarshal)WinRt.Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.None);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
    }

    public void GetUnmarshalClass(in Guid iid, nint instance, uint context, nint reserved, uint flags, out Guid classId) =>
        Marshaler.GetUnmarshalClass(iid, instance, context, reserved, flags, out classId);

    public void GetMarshalSizeMax(in Guid iid, nint instance, uint context, nint reserved, uint flags, out uint size) =>
        Marshaler.GetMarshalSizeMax(iid, instance, context, reserved, flags, out size);

    public void MarshalInterface(nint stream, in Guid iid, nint instance, uint context, nint reserved, uint flags) =>
        Marshaler.MarshalInterface(stream, iid, instance, context, reserved, flags);

    public void UnmarshalInterface(nint stream, in Guid iid, out nint instance) => Marshaler.UnmarshalInterface(stream, iid, out instance);
    public void ReleaseMarshalData(nint stream) => Marshaler.ReleaseMarshalData(stream);
    public void DisconnectObject(uint reserved) => Marshaler.DisconnectObject(reserved);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateFreeThreadedMarshaler(nint outer, out nint marshaler);
}

/// <summary>A handler of any of the events: they are called alike. Disposed, it lets go of what it calls: Windows can keep a
/// print task, and with it these, long after the dialog has closed.</summary>
[GeneratedComClass, SupportedOSPlatform("windows")]
internal sealed partial class EventHandler(Action<nint> invoke) : AgileObject, IPrintTaskRequestedHandler, IPrintTaskCompletedHandler,
    IPrintTaskSourceRequestedHandler, IDisposable
{
    private volatile Action<nint>? _invoke = invoke;

    public void Invoke(nint sender, nint args) => _invoke?.Invoke(args);
    public void Invoke(nint args) => _invoke?.Invoke(args);
    public void Dispose() => _invoke = null;
}

/// <summary>A handler for the end of any asynchronous call.</summary>
[GeneratedComClass, SupportedOSPlatform("windows")]
internal sealed partial class CompletedHandler(Action completed) : AgileObject, IBooleanCompletedHandler, IPdfDocumentCompletedHandler,
    IAsyncActionCompletedHandler
{
    public void Invoke(nint operation, int status) => completed();
}

/// <summary>A reference to a COM object whose methods are called by their place in its table.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class Com(nint pointer) : IDisposable
{
    private nint _pointer = pointer;

    public static implicit operator nint(Com com) =>
        com._pointer != 0 ? com._pointer : throw new ObjectDisposedException(nameof(Com));

    public void* this[int place] => (*(void***)(nint)this)[place];

    public Com As(in Guid iid)
    {
        WinRt.Check(Marshal.QueryInterface(this, iid, out nint other), "QueryInterface");
        return new(other);
    }

    public void Dispose()
    {
        nint pointer = Interlocked.Exchange(ref _pointer, 0);
        if (pointer != 0) Marshal.Release(pointer);
        GC.SuppressFinalize(this);
    }

    ~Com() => Dispose();
}

/// <summary>A COM object that is let go of at the end of a <c>using</c>, and not when the garbage collector comes to it: an app
/// that rests collects nothing, and a print task holds the printer's handles.</summary>
internal sealed class ComRef<T>(T it) : IDisposable where T : class
{
    public T It => it;
    public void Dispose() => ((ComObject)(object)it).FinalRelease();
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsApi
{
    /// <summary>An object that is the caller's own, as <typeparamref name="T"/>.</summary>
    public static ComRef<T> Borrow<T>(nint pointer) where T : class =>
        new((T)WinRt.Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance));

    /// <summary>An object that was given to HultUI, as <typeparamref name="T"/>.</summary>
    public static ComRef<T> Take<T>(nint pointer) where T : class
    {
        try
        {
            return Borrow<T>(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>Waits for an asynchronous call to end, and throws what it failed with. Its result is then there
    /// (<see cref="Result"/>).</summary>
    /// <param name="handler">The IID of the handler this kind of call takes.</param>
    public static Task Completed(Com operation, Guid handler)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        nint unknown = WinRt.Wrappers.GetOrCreateComInterfaceForObject(new CompletedHandler(() =>
        {
            try
            {
                using var info = operation.As(new("00000036-0000-0000-c000-000000000046"));   // IAsyncInfo
                int wrong;
                WinRt.Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)info[8])(info, &wrong), "IAsyncInfo.ErrorCode");
                WinRt.Check(wrong, "An asynchronous call failed.");
                ended.TrySetResult();
            }
            catch (Exception e)
            {
                ended.TrySetException(e);
            }
        }), CreateComInterfaceFlags.None);
        try
        {
            WinRt.Check(Marshal.QueryInterface(unknown, handler, out nint completed), "QueryInterface");
            try
            {
                WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)operation[6])(operation, completed), "put_Completed");
            }
            finally
            {
                Marshal.Release(completed);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
        return ended.Task;
    }

    /// <summary>IAsyncOperation.GetResults, for an object.</summary>
    public static Com Result(Com operation)
    {
        nint result;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)operation[8])(operation, &result), "GetResults");
        return new(result);
    }

    /// <summary>IAsyncOperation.GetResults, for a boolean.</summary>
    public static bool Answer(Com operation)
    {
        byte result;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, byte*, int>)operation[8])(operation, &result), "GetResults");
        return result != 0;
    }

    /// <summary>The top-level window a control is in.</summary>
    public static nint RootOf(nint window) => GetAncestor(window, 2);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);
}
