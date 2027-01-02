using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI.Core.Localization;
using HultUI.Core.Platform;

namespace HultUI.Platform.SDL3;

// The app's own windows, on the UI thread. Windows' screen lists each window on screen, and an app that is
// refused for by a window nobody sees is listed twice: once with the reason and once without. So a window
// on screen that is asked refuses itself. It only ever refuses: what takes time is the hidden window's.
internal sealed unsafe partial class WindowsSessionEnd
{
    private const nuint AppSubclassId = 0x48554C45; // "HULE"

    /// <summary>How long after the question an app's other windows, and the hidden one, are asked the same.</summary>
    private const int SameQuestionMs = 5000;

    [ThreadStatic] private static WindowsSessionEnd? t_app;

    /// <summary>Whether the UI thread waits for messages with nothing of the app's under way. A message another
    /// process sends is delivered in many calls, some in the middle of the app's own work (a wait on a
    /// lock takes them, on an STA thread), and that is no time to ask about unsaved work: the hidden window
    /// asks then, through the loop.</summary>
    internal Func<bool> AtRest = static () => SDL3Window.AtRest;

    /// <summary>What a handler threw inside the message. Nothing may cross its native frames.</summary>
    internal Action<Exception> Failed = static _ => { };

    /// <summary>Has the loop make its next pass, for what a handler changed inside the message.</summary>
    internal Action Wake = static () => { };

    private readonly List<nint> _windows = [];   // UI thread
    private volatile nint _named;                // the first of them, whose title and icon the app goes by

    /// <summary>Has a window of the app's refuse for it while it is on screen. On the window's own thread.</summary>
    public void Follow(nint hwnd)
    {
        if (hwnd == 0) return;
        t_app = this;
        if (!SetWindowSubclass(hwnd, &AppProc, AppSubclassId, 0)) return;
        _windows.Add(hwnd);
        _named = _windows[0];
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint AppProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case WM_QUERYENDSESSION when t_app is { } watch && ((uint)lParam & ENDSESSION_CRITICAL) == 0:
                try
                {
                    if (watch.Refuses(hwnd, (uint)lParam)) return 0;
                }
                catch (Exception e)
                {
                    // It may have been about to refuse.
                    watch.Failed(e);
                    watch.Wake();
                    ShutdownBlockReasonCreate(hwnd, HultUIStrings.Current.SessionEndNotSaved);
                    return 0;
                }
                break;
            case WM_ENDSESSION when wParam == 0:
                ShutdownBlockReasonDestroy(hwnd);
                break;
            // An installer sends it to every window five seconds into the end. Taken for the user's, it closed an
            // app in the middle of its save. The app closes its windows itself when it is done.
            case WM_CLOSE when t_app is { _ending: true, _disposed: false }:
                return 0;
            case WM_NCDESTROY:
                RemoveWindowSubclass(hwnd, &AppProc, AppSubclassId);
                if (t_app is { } left && left._windows.Remove(hwnd))
                    left._named = left._windows is [var first, ..] ? first : 0;
                break;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private bool Refuses(nint hwnd, uint flags)
    {
        // Hidden in the tray it is not on Windows' screen, and may not refuse without being there.
        if (_disposed || !IsWindowVisible(hwnd)) return false;
        var ask = SameQuestion(hwnd);
        if (ask is null)
        {
            if (!AtRest()) return false;
            ask = Begin(hwnd, flags, canBlock: true);
            try { _follower.SessionEndAsked(ask); }   // answered when it returns, or waiting for work
            finally { Wake(); }
        }
        if (!ask.IsBlocked) return false;
        ShutdownBlockReasonCreate(hwnd, Fitting(ask.Text!));
        return true;
    }

    /// <summary>Gives the hidden window the app's title and icon, by which Windows' screen lists it.</summary>
    private void TakeName()
    {
        nint app = _named;
        if (app == 0) return;   // the title it was made with
        char* title = stackalloc char[256];
        // Not GetWindowText, which asks the UI thread and waits for it.
        if (InternalGetWindowText(app, title, 256) > 0) SetWindowTextW(_window, title);
        foreach (nint size in (ReadOnlySpan<nint>)[ICON_BIG, ICON_SMALL])
        {
            nint icon;
            if (SendMessageTimeoutW(app, WM_GETICON, size, 0, SMTO_ABORTIFHUNG, 200, &icon) == 0 || icon == 0)
                icon = GetClassLongPtrW(app, size == ICON_BIG ? GCLP_HICON : GCLP_HICONSM);
            if (icon != 0) DefWindowProcW(_window, WM_SETICON, size, icon);
        }
    }

    private const uint WM_NCDESTROY = 0x0082, WM_GETICON = 0x007F, WM_SETICON = 0x0080, SMTO_ABORTIFHUNG = 2;
    private const nint ICON_SMALL = 0, ICON_BIG = 1;
    private const int GCLP_HICON = -14, GCLP_HICONSM = -34;

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32", ExactSpelling = true)]
    private static extern int InternalGetWindowText(nint hwnd, char* text, int max);

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowTextW(nint hwnd, char* text);

    [DllImport("user32", ExactSpelling = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, nint lParam, uint flags, uint timeout, nint* result);

    [DllImport("user32", ExactSpelling = true)]
    private static extern nint GetClassLongPtrW(nint hwnd, int index);

    [DllImport("user32", ExactSpelling = true)]
    private static extern nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);
}
