using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Events;
using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The two callbacks Windows makes into HultUI that no exception may leave: OLE's drag loop and the
/// modal size loop's live frame. What app code throws in them is told to
/// <c>Application.UnhandledException</c>, and written to stderr when nobody handles it (plan 25, A1).
/// Against a message-only window, which is never on the desktop.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsHiddenExceptionTests
{
    private const uint CopyAllowed = 1;

    private readonly List<UnhandledExceptionReport> _told = [];

    private enum Listening { No, NotHandling, Handling }

    [WindowsTheory]
    [InlineData((int)Listening.No)]
    [InlineData((int)Listening.NotHandling)]
    [InlineData((int)Listening.Handling)]
    public void ADragWhoseHandlerThrows_IsToldOrWritten_AndTheDropRefused(int listening)
    {
        // The four calls OLE makes, each with a handler that throws.
        var log = OnSta((Listening)listening, hwnd =>
        {
            using var target = WindowsDropTarget.Install(hwnd, _ => throw new InvalidOperationException("drop handler"), () => 1f);
            Assert.NotNull(target);
            var self = target.Pointer;
            var vtable = *(nint**)self;
            uint effect = CopyAllowed;
            Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, nint, uint, long, uint*, int>)vtable[3])(self, 0, 0, 0, &effect));
            Assert.Equal(0u, effect);
            effect = CopyAllowed;
            Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, uint, long, uint*, int>)vtable[4])(self, 0, 0, &effect));
            Assert.Equal(0u, effect);
            Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, int>)vtable[5])(self));
            effect = CopyAllowed;
            Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, nint, uint, long, uint*, int>)vtable[6])(self, 0, 0, 0, &effect));
            Assert.Equal(0u, effect);
        });
        Check((Listening)listening, UnhandledExceptionSource.DragAndDrop, times: 4, "drop handler", log);
    }

    [WindowsTheory]
    [InlineData((int)Listening.No)]
    [InlineData((int)Listening.NotHandling)]
    [InlineData((int)Listening.Handling)]
    public void ALiveFrameThatThrows_IsToldOrWritten(int listening)
    {
        var log = OnSta((Listening)listening, hwnd =>
        {
            using var watch = WindowsSizeMoveWatch.Install(hwnd, _ => { }, () => { },
                () => throw new InvalidOperationException("live frame handler"));
            Assert.NotNull(watch);
            SendMessageW(hwnd, WindowsSizeMoveWatch.LiveFrameMessage, 0, 0);
        });
        Check((Listening)listening, UnhandledExceptionSource.LiveResize, times: 1, "live frame handler", log);
    }

    private void Check(Listening listening, UnhandledExceptionSource source, int times, string what, string log)
    {
        Assert.Equal(listening == Listening.No ? 0 : times, _told.Count);
        Assert.All(_told, t => Assert.Equal((source, what), (t.Source, t.Exception.Message)));
        // Written unless it was handled. Other tests may write to stderr meanwhile.
        int written = log.Split("InvalidOperationException: " + what).Length - 1;
        Assert.Equal(listening == Listening.Handling ? 0 : times, written);
    }

    /// <summary>Runs <paramref name="act"/> with a message-only window on an STA thread, as OLE needs,
    /// and returns what it wrote to stderr.</summary>
    private string OnSta(Listening listening, Action<nint> act)
    {
        var log = new StringWriter();
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            nint hwnd = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, 0, 0);
            try
            {
                Assert.NotEqual(0, hwnd);
                act(hwnd);
            }
            catch (Exception e) { failed = e; }
            finally { DestroyWindow(hwnd); }
        });
        thread.SetApartmentState(ApartmentState.STA);

        var error = Console.Error;
        Console.SetError(TextWriter.Synchronized(log));
        if (listening != Listening.No)
            UnhandledExceptions.Listener = report => { _told.Add(report); return listening == Listening.Handling; };
        try
        {
            thread.Start();
            thread.Join();
        }
        finally
        {
            UnhandledExceptions.Listener = null;
            Console.SetError(error);
        }
        Assert.Null(failed);
        return log.ToString();
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);
}
