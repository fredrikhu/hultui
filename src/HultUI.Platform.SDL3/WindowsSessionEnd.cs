using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Localization;
using HultUI.Core.Platform;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Hears Windows sign out and shut down, which SDL does not pass on: <c>WM_QUERYENDSESSION</c> asks every
/// top-level window, and <c>WM_ENDSESSION</c> says what came of it (docs/design/SESSION-END.md).
///
/// <para><b>A window of its own, on a thread of its own.</b> Windows ends the process as soon as its windows
/// have returned from <c>WM_ENDSESSION</c>. Taken on the UI thread, everything the app does at its end would
/// have to happen inside that message, with no loop running: no <c>await</c>, and never what follows
/// <c>Application.Run</c>. Here the UI thread does it in its own time while this thread keeps Windows
/// waiting. The app's own windows agree at once (<c>DefWindowProc</c>), and one no is enough.</para>
///
/// <para><b>The question is answered within four seconds</b>, and long work is waited for in the end instead.
/// An app that still holds the question after five seconds is ended within 50 ms of its answer, or of
/// "Shut down anyway", and an installer no longer listens to it. In the end, with a reason text, Windows
/// waits (all seen in a virtual machine, 2027-01-02).</para>
///
/// <para>The window is never shown, and not a message-only one, which is not asked. Windows lets a hidden
/// window block only with a reason text.</para>
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsSessionEnd : IDisposable
{
    /// <summary>How long the process has to go by itself once the app has closed: what follows
    /// <c>Application.Run</c>. Windows ends it then. What it gives an app without a window at all.</summary>
    internal static int ExitMs = 5000;

    /// <summary>How long a message of Windows' goes without an answer or a reason text. Windows gives it
    /// five seconds.</summary>
    internal static int AnswerMs = 4000;

    // The window's procedure runs on the thread that made it, which has one watch.
    [ThreadStatic] private static WindowsSessionEnd? t_watch;

    private readonly ISessionEndFollower _follower;
    private readonly AutoResetEvent _changed = new(false);
    private volatile bool _disposed;
    private volatile nint _window;
    private SessionEndAsk? _ask;      // the last one; this thread only
    private string? _shown;

    public WindowsSessionEnd(ISessionEndFollower follower)
    {
        _follower = follower;
        new Thread(Run, maxStackSize: 256 * 1024) { IsBackground = true, Name = "HultUI session end" }.Start();
    }

    /// <summary>The window Windows asks; 0 until the thread has made it. For tests.</summary>
    internal nint Window => _window;

    /// <summary>The app is gone: whatever Windows waits for, it need not. Any thread.</summary>
    public void Dispose()
    {
        _disposed = true;
        _changed.Set();
    }

    private void Run()
    {
        t_watch = this;
        nint window = CreateWindowExW(0, "STATIC", null, WS_POPUP, 0, 0, 0, 0, 0, 0, 0, 0);
        if (window == 0) return;
        if (SetWindowSubclass(window, &Proc, SubclassId, 0))
        {
            _window = window;
            WaitUntil(() => _disposed);
            _window = 0;
            RemoveWindowSubclass(window, &Proc, SubclassId);
        }
        DestroyWindow(window);
    }

    /// <summary>Waits, taking messages meanwhile: Windows may end the session while its question is still
    /// open, and a broadcast (<c>WM_SETTINGCHANGE</c>) must not hang its sender.</summary>
    private void WaitUntil(Func<bool> done, int timeoutMs = Timeout.Infinite)
    {
        long end = timeoutMs == Timeout.Infinite ? long.MaxValue : Environment.TickCount64 + timeoutMs;
        nint changed = _changed.SafeWaitHandle.DangerousGetHandle();
        while (!done())
        {
            uint wait = INFINITE;
            if (end != long.MaxValue)
            {
                long left = end - Environment.TickCount64;
                if (left <= 0) return;
                wait = (uint)left;
            }
            MsgWaitForMultipleObjectsEx(1, &changed, wait, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
            MSG message;
            while (PeekMessageW(&message, 0, 0, 0, PM_REMOVE)) DispatchMessageW(&message);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Proc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (t_watch is { } watch)
        {
            switch (message)
            {
                case WM_QUERYENDSESSION:
                    return watch.Asked((uint)lParam) ? 1 : 0;
                case WM_ENDSESSION:
                    if (wParam != 0) watch.Ends((uint)lParam);
                    else watch.Stays();
                    return 0;
            }
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private bool Asked(uint flags)
    {
        bool forced = (flags & ENDSESSION_CRITICAL) != 0;
        if (!forced) ShowNothing();   // the last question's
        var ask = Begin(flags, canBlock: !forced);
        _follower.SessionEndAsked(ask);
        // Forced, no answer counts, and Windows ends an app that takes over a second to give one. What
        // the app waits for it waits for when the session ends.
        if (forced) return true;
        // Another message may come while this one waits: the end itself, or the question again.
        WaitUntil(() => Show(ask) && ask.IsAnswered || _ask != ask || _disposed, AnswerMs);
        if (_ask != ask || _disposed) return true;
        // It objects to nothing and has work to finish, which the end waits for. The reason stays up.
        if (ask.Waits) return true;
        if (ask.IsAnswered && !ask.IsBlocked)
        {
            ShowNothing();
            return true;
        }
        // The reason stays for as long as the app blocks: Windows shows it after this returns. An app
        // that has not heard the question yet, busy on its UI thread, may have something to lose.
        if (!ask.IsBlocked) Show(HultUIStrings.Current.SessionEndBusy);
        return false;
    }

    private void Ends(uint flags)
    {
        var ask = Begin(flags, canBlock: false);
        _follower.SessionEnds(ask);
        // Without a reason text Windows ends the process after five seconds.
        WaitUntil(() => Show(ask) && ask.IsAnswered || _disposed, AnswerMs);
        if (_shown is null && !ask.IsAnswered && !_disposed) Show(HultUIStrings.Current.SessionEndBusy);
        WaitUntil(() => Show(ask) && ask.IsAnswered || _disposed);
        // The app has saved and closed its windows, and Run returns. Once this returns Windows ends the
        // process at once; it gets a while to go by itself.
        WaitUntil(static () => false, ExitMs);
    }

    private void Stays()
    {
        _ask = null;
        ShowNothing();
        _follower.SessionStays();
    }

    private SessionEndAsk Begin(uint flags, bool canBlock)
    {
        // Two flags may be set at once: an installer's request is about this app alone.
        var reason = (flags & ENDSESSION_CLOSEAPP) != 0 ? SessionEndReason.CloseApp
            : (flags & ENDSESSION_LOGOFF) != 0 ? SessionEndReason.SignOut
            : SessionEndReason.ShutDown;
        return _ask = new SessionEndAsk(reason, canBlock, () => _changed.Set());
    }

    /// <summary>Puts the ask's text on Windows' shutdown screen. Only the window's own thread may.</summary>
    private bool Show(SessionEndAsk ask)
    {
        if (ask.Text is { } text) Show(text);
        return true;
    }

    private void Show(string text)
    {
        if (text == _shown) return;
        // Beyond this Windows cuts it off.
        ShutdownBlockReasonCreate(_window, text.Length > MaxReason ? text[..(MaxReason - 1)] + "…" : text);
        _shown = text;
    }

    private void ShowNothing()
    {
        if (_shown is null) return;
        ShutdownBlockReasonDestroy(_window);
        _shown = null;
    }

    // ──── Win32 ────

    private const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016;
    private const uint ENDSESSION_CLOSEAPP = 0x1, ENDSESSION_CRITICAL = 0x40000000, ENDSESSION_LOGOFF = 0x80000000;
    private const uint WS_POPUP = 0x80000000;
    private const uint INFINITE = 0xFFFFFFFF, QS_ALLINPUT = 0x04FF, MWMO_INPUTAVAILABLE = 4, PM_REMOVE = 1;
    private const int MaxReason = 255;   // MAX_STR_BLOCKREASON, 256 with its zero
    private const nuint SubclassId = 0x48554C53; // "HULS"

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint Window;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32", ExactSpelling = true)]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wake, uint flags);

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(MSG* message, nint hwnd, uint first, uint last, uint remove);

    [DllImport("user32", ExactSpelling = true)]
    private static extern nint DispatchMessageW(MSG* message);

    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShutdownBlockReasonCreate(nint hwnd, string reason);

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShutdownBlockReasonDestroy(nint hwnd);

    [DllImport("comctl32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id, nuint data);

    [DllImport("comctl32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id);

    [DllImport("comctl32", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
