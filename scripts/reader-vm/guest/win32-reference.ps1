<#
.SYNOPSIS
The plain Win32 reference: a window made with CreateWindowEx (Windows PowerShell 5.1 and P/Invoke), with no
framework between the controls and UI Automation. docs/plans/24-reader-vm.md, section 7.2.

.DESCRIPTION
Windows Forms answers WM_GETOBJECT for its controls with an IAccessible of its own, so UIA sees a WinForms
TextBox through its MSAA proxy, with no Text pattern (native-reference.ps1). Here the controls are the
system's own classes, which UIA serves with its own proxies (the Edit proxy, with the Text pattern):
- a menu bar (CreateMenu, SetMenu): File, Edit, View;
- "Name": a STATIC label, then an empty EDIT (named by the label before it), focused at start;
- "Token": a STATIC label, then an EDIT with ES_PASSWORD (the system's mask character), one Tab on.
IsDialogMessage gives Tab between the edits.
#>
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Win32Reference {
    delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public uint cbSize, style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm; }
    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool IsDialogMessage(IntPtr h, ref MSG m);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32")] static extern void PostQuitMessage(int c);
    [DllImport("user32")] static extern IntPtr CreateMenu();
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr m, uint f, IntPtr id, string s);
    [DllImport("user32")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetFocus();
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32")] static extern IntPtr LoadCursor(IntPtr i, IntPtr c);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
    [DllImport("gdi32")] static extern IntPtr GetStockObject(int i);

    // Every user32 import is the W one: a Unicode window class with DefWindowProcA reads its title as ANSI ("W").
    static readonly WndProc Proc = WindowProc;   // kept alive: the window calls it for its whole life
    static IntPtr nameEdit, saved;

    static IntPtr WindowProc(IntPtr h, uint m, IntPtr w, IntPtr l) {
        if (m == 0x0002) { PostQuitMessage(0); return IntPtr.Zero; }                         // WM_DESTROY
        if (m == 0x0006 && ((long)w & 0xFFFF) == 0) saved = GetFocus();                      // WM_ACTIVATE, WA_INACTIVE
        if (m == 0x0007) { SetFocus(saved != IntPtr.Zero ? saved : nameEdit); return IntPtr.Zero; } // WM_SETFOCUS: back to the edit, as a dialog does
        return DefWindowProc(h, m, w, l);
    }

    public static void Run(string title) {
        IntPtr inst = GetModuleHandle(null);
        var wc = new WNDCLASSEX();
        wc.cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX)); wc.lpfnWndProc = Proc; wc.hInstance = inst;
        wc.hCursor = LoadCursor(IntPtr.Zero, (IntPtr)32512); wc.hbrBackground = (IntPtr)(15 + 1); wc.lpszClassName = "ReaderWin32Reference";
        RegisterClassEx(ref wc);

        IntPtr bar = CreateMenu();
        string[][] menus = { new[] { "&File", "&New", "E&xit" }, new[] { "&Edit", "&Copy", "&Paste" }, new[] { "&View", "&Refresh" } };
        int id = 100;
        foreach (var m in menus) {
            IntPtr pop = CreatePopupMenu();
            for (int i = 1; i < m.Length; i++) AppendMenu(pop, 0, (IntPtr)(++id), m[i]);   // MF_STRING
            AppendMenu(bar, 0x10, pop, m[0]);                                                // MF_POPUP
        }
        // WS_OVERLAPPEDWINDOW, WS_EX_CONTROLPARENT
        IntPtr hwnd = CreateWindowEx(0x00010000, "ReaderWin32Reference", title, 0x00CF0000, 420, 300, 680, 260, IntPtr.Zero, bar, inst, IntPtr.Zero);
        IntPtr font = GetStockObject(17);                                                    // DEFAULT_GUI_FONT
        // WS_CHILD | WS_VISIBLE (| WS_TABSTOP for the edits); ES_AUTOHSCROLL, ES_PASSWORD; WS_EX_CLIENTEDGE
        IntPtr l1 = CreateWindowEx(0, "STATIC", "Name", 0x50000000, 24, 36, 100, 22, hwnd, (IntPtr)1, inst, IntPtr.Zero);
        nameEdit = CreateWindowEx(0x200, "EDIT", "", 0x50010080, 140, 32, 360, 26, hwnd, (IntPtr)2, inst, IntPtr.Zero);
        IntPtr l2 = CreateWindowEx(0, "STATIC", "Token", 0x50000000, 24, 84, 100, 22, hwnd, (IntPtr)3, inst, IntPtr.Zero);
        IntPtr token = CreateWindowEx(0x200, "EDIT", "", 0x500100A0, 140, 80, 360, 26, hwnd, (IntPtr)4, inst, IntPtr.Zero);
        foreach (IntPtr c in new[] { l1, nameEdit, l2, token }) SendMessage(c, 0x0030, font, (IntPtr)1);   // WM_SETFONT
        ShowWindow(hwnd, 5);
        SetFocus(nameEdit);
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) {
            if (!IsDialogMessage(hwnd, ref msg)) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
        }
    }
}
'@
[Win32Reference]::Run('Win32 Reference')
