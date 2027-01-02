using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DriverReset;

[SupportedOSPlatform("windows")]
internal static unsafe partial class Native
{
    [LibraryImport("user32", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MessageBox(nint owner, string text, string title, uint type);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetProcessDpiAwarenessContext(nint context);
    [LibraryImport("user32")] private static partial nint SetWindowsHookExW(int kind, delegate* unmanaged<int, nint, nint, nint> hook, nint module, uint thread);
    [LibraryImport("user32")] private static partial nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [LibraryImport("kernel32")] private static partial uint GetCurrentThreadId();

    /// <summary>No window of this thread becomes the active one, a message box neither.</summary>
    public static void RefuseActivation() => SetWindowsHookExW(5, &Hook, 0, GetCurrentThreadId());   // WH_CBT

    [UnmanagedCallersOnly]
    private static nint Hook(int code, nint w, nint l) => code == 5 ? 1 : CallNextHookEx(0, code, w, l);   // HCBT_ACTIVATE

    [LibraryImport("user32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint more, string kind, string text, uint style, int x, int y, int w, int h,
        nint parent, nint menu, nint module, nint state);
    [LibraryImport("user32")] private static partial int GetClientRect(nint window, int* rect);
    [LibraryImport("user32")] private static partial int SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [LibraryImport("user32")] private static partial int FillRect(nint dc, int* rect, nint brush);
    [LibraryImport("gdi32")] private static partial nint CreateSolidBrush(uint color);
    [LibraryImport("gdi32")] private static partial int DeleteObject(nint thing);

    /// <summary>A child over the whole window. A static control lets the mouse through to its parent.</summary>
    public static nint Child(nint parent, bool layered, out string made)
    {
        int* r = stackalloc int[4];
        GetClientRect(parent, r);
        nint child = CreateWindowExW(layered ? 0x80000u : 0, "Static", "", 0x50000000, 0, 0, r[2], r[3], parent, 0, 0, 0);
        made = child != 0 ? $"{r[2]}x{r[3]}" : $"FAILED {Marshal.GetLastPInvokeError()}";
        if (child != 0 && layered) SetLayeredWindowAttributes(child, 0, 255, 2);
        return child;
    }

    public static void Fill(nint window, byte red, byte green, byte blue)
    {
        int* r = stackalloc int[4];
        GetClientRect(window, r);
        nint dc = GetDC(window), brush = CreateSolidBrush((uint)(red | green << 8 | blue << 16));
        FillRect(dc, r, brush);
        DeleteObject(brush);
        ReleaseDC(window, dc);
    }

    [LibraryImport("user32")] private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> each, nint state);
    [LibraryImport("user32")] private static partial int EnumChildWindows(nint of, delegate* unmanaged<nint, nint, int> each, nint state);
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, uint* process);
    [LibraryImport("user32")] private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32")] private static partial int IsHungAppWindow(nint window);
    [LibraryImport("user32")] private static partial int GetClassNameW(nint window, char* text, int length);
    [LibraryImport("user32")] private static partial nint SendMessageTimeoutW(nint window, uint message, nint w, char* l, uint flags, uint ms, nint* result);
    [LibraryImport("user32")] private static partial int GetWindowRect(nint window, int* rect);
    [LibraryImport("user32")] private static partial nint WindowFromPoint(long point);
    [LibraryImport("user32")] private static partial nint GetDC(nint window);
    [LibraryImport("user32")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32")] private static partial uint GetPixel(nint dc, int x, int y);

    [LibraryImport("kernel32", SetLastError = true)]
    public static partial nint OpenThread(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [LibraryImport("kernel32")] public static partial uint SuspendThread(nint thread);
    [LibraryImport("kernel32")] public static partial uint ResumeThread(nint thread);
    [LibraryImport("kernel32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetThreadContext(nint thread, byte* context);
    [LibraryImport("kernel32")] public static partial int CloseHandle(nint handle);

    [LibraryImport("dbghelp")] public static partial uint SymSetOptions(uint options);
    [LibraryImport("dbghelp", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SymInitializeW(nint process, string? path, [MarshalAs(UnmanagedType.Bool)] bool invade);
    [LibraryImport("dbghelp")] public static partial int SymCleanup(nint process);
    [LibraryImport("dbghelp")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SymFromAddr(nint process, ulong address, ulong* past, byte* symbol);
    [LibraryImport("dbghelp")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool StackWalk64(uint machine, nint process, nint thread, byte* frame, byte* context,
        nint read, nint functionTable, nint moduleBase, nint translate);
    public static nint DbgHelp(string name) => NativeLibrary.GetExport(s_dbghelp, name);
    private static readonly nint s_dbghelp = OperatingSystem.IsWindows() ? NativeLibrary.Load("dbghelp.dll") : 0;

    [LibraryImport("d3d11")]
    public static partial int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels, uint levelCount,
        uint sdk, out nint device, nint level, nint context);

    [ThreadStatic] private static List<nint>? t_found;

    [UnmanagedCallersOnly]
    private static int Add(nint window, nint state)
    {
        t_found!.Add(window);
        return 1;
    }

    private static List<nint> TopWindows(int process)
    {
        t_found = [];
        EnumWindows(&Add, 0);
        return t_found.FindAll(w =>
        {
            uint owner;
            GetWindowThreadProcessId(w, &owner);
            return owner == process;
        });
    }

    private static string Describe(nint window)
    {
        char* text = stackalloc char[1024];
        int length = GetClassNameW(window, text, 1024);
        string kind = new(text, 0, length);
        text[0] = '\0';
        nint result;
        nint answered = SendMessageTimeoutW(window, 0xD, 1023, text, 0x2, 200, &result);
        return $"{kind} {(IsWindowVisible(window) != 0 ? "shown" : "hidden")}{(IsHungAppWindow(window) != 0 ? ", not responding" : "")}: "
            + (answered != 0 ? new string(text) : "(no answer)");
    }

    /// <summary>Every window of the process with what it says, message boxes and their texts included.</summary>
    public static IEnumerable<string> WindowsOf(int process)
    {
        var lines = new List<string>();
        foreach (nint window in TopWindows(process))
        {
            lines.Add("window " + Describe(window));
            t_found = [];
            EnumChildWindows(window, &Add, 0);
            foreach (nint child in t_found) lines.Add("    " + Describe(child));
        }
        return lines;
    }

    /// <summary>What the screen shows in the middle of the process's window.</summary>
    public static string PixelOf(int process)
    {
        int* r = stackalloc int[4];
        foreach (nint window in TopWindows(process))
        {
            if (IsWindowVisible(window) == 0 || GetWindowRect(window, r) == 0 || r[2] - r[0] < 50) continue;
            int x = (r[0] + r[2]) / 2, y = (r[1] + r[3]) / 2;
            uint owner;
            GetWindowThreadProcessId(WindowFromPoint((long)y << 32 | (uint)x), &owner);
            nint dc = GetDC(0);
            uint pixel = GetPixel(dc, x, y);
            ReleaseDC(0, dc);
            return $"({pixel & 255}, {pixel >> 8 & 255}, {pixel >> 16 & 255})"
                + (owner == process ? "" : " (of another window above it)") + (IsHungAppWindow(window) != 0 ? ", not responding" : "");
        }
        return "no window";
    }
}
