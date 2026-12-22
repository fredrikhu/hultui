// The WinUI reference: Windows' own XAML controls in a Win32 window (a XAML island), with their own UI
// Automation peers. No HultUI. docs/plans/24-reader-vm.md, section 7.3.
//
// It answers "what do Narrator and NVDA do with a native heading":
// - TextBlocks with AutomationProperties.HeadingLevel 1, 2, 3 and 2, each with a line of text and a button
//   under it; the first button has the focus at start;
// - a RichEditBox whose paragraphs are Heading 1, Heading 2 and body text;
// - "Open dialog": a ContentDialog with a title.

using System.Runtime.InteropServices;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;
using WinRT;

namespace WinUiReference;

internal static unsafe partial class Program
{
    private static IDesktopWindowXamlSourceNative2? s_island;
    private static IntPtr s_islandWindow;

    [STAThread]
    private static void Main()
    {
        using var manager = WindowsXamlManager.InitializeForCurrentThread();
        fixed (char* name = "WinUiReference")
        {
            var c = new WndClass { Proc = &WndProc, Instance = GetModuleHandleW(0), ClassName = name, Background = 6 };
            if (RegisterClassW(&c) == 0) throw new InvalidOperationException("RegisterClass failed");
        }
        IntPtr window = CreateWindowExW(0, "WinUiReference", "WinUI Reference", 0x00CF0000, 200, 80, 760, 900, 0, 0, GetModuleHandleW(0), 0);

        using var source = new DesktopWindowXamlSource();
        s_island = source.As<IDesktopWindowXamlSourceNative2>();
        s_island.AttachToWindow(window);
        s_island.GetWindowHandle(out s_islandWindow);
        var first = Content(out var page);
        source.Content = page;
        Fit(window);
        ShowWindow(s_islandWindow, 5);
        ShowWindow(window, 5);
        SetFocus(s_islandWindow);
        page.Loaded += (_, _) => first.Focus(FocusState.Programmatic);

        Msg msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            s_island.PreTranslateMessage(&msg, out int handled);
            if (handled != 0) continue;
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    private static Button Content(out FrameworkElement page)
    {
        var stack = new StackPanel { Padding = new Thickness(24), Spacing = 8 };
        var first = Section(stack, "Reports", AutomationHeadingLevel.Level1, "Numbers for the team.", "Refresh");
        Section(stack, "Sales", AutomationHeadingLevel.Level2, "Sales went up.", "Open sales");
        Section(stack, "By region", AutomationHeadingLevel.Level3, "North and south.", "Open regions");
        Section(stack, "Costs", AutomationHeadingLevel.Level2, "Costs went down.", "Open costs");

        var notes = new RichEditBox { Height = 160 };
        AutomationProperties.SetName(notes, "Notes");
        var document = notes.Document;
        document.SetText(TextSetOptions.None, "Meeting\rFirst line of text.\rDecisions\rSecond line of text.");
        Style(document, "Meeting", ParagraphStyle.Heading1, 20);
        Style(document, "Decisions", ParagraphStyle.Heading2, 16);
        document.Selection.SetRange(0, 0);
        stack.Children.Add(notes);

        var open = new Button { Content = "Open dialog" };
        open.Click += (_, _) => _ = new ContentDialog
        {
            XamlRoot = open.XamlRoot,
            Title = "Delete the report?",
            Content = "It cannot be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        }.ShowAsync();
        stack.Children.Add(open);

        page = new ScrollViewer { Content = stack };
        return first;
    }

    private static Button Section(StackPanel stack, string title, AutomationHeadingLevel level, string body, string button)
    {
        var heading = new TextBlock { Text = title, FontSize = 28 - 4 * (int)level };
        AutomationProperties.SetHeadingLevel(heading, level);
        stack.Children.Add(heading);
        stack.Children.Add(new TextBlock { Text = body });
        var b = new Button { Content = button };
        stack.Children.Add(b);
        return b;
    }

    private static void Style(ITextDocument document, string text, ParagraphStyle style, float size)
    {
        var range = document.GetRange(0, 0);
        range.FindText(text, 1000, FindOptions.None);
        var format = range.ParagraphFormat;
        format.Style = style;
        range.ParagraphFormat = format;
        range.CharacterFormat.Size = size;
    }

    private static void Fit(IntPtr window)
    {
        Rect r;
        GetClientRect(window, &r);
        SetWindowPos(s_islandWindow, 0, 0, 0, r.Right, r.Bottom, 0x40);
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(IntPtr window, uint message, nint w, nint l)
    {
        const uint size = 0x0005, setFocus = 0x0007, destroy = 0x0002;
        if (message == size && s_islandWindow != 0) Fit(window);
        else if (message == setFocus && s_islandWindow != 0) SetFocus(s_islandWindow);
        else if (message == destroy) PostQuitMessage(0);
        else return DefWindowProcW(window, message, w, l);
        return 0;
    }

    [ComImport, Guid("e3dcd8c7-3057-4692-99c3-7b7720afda31"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWindowXamlSourceNative2
    {
        void AttachToWindow(IntPtr parent);
        void GetWindowHandle(out IntPtr window);
        void PreTranslateMessage(Msg* message, out int handled);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public IntPtr Window; public uint Message; public nint W, L; public uint Time; public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClass
    {
        public uint Style;
        public delegate* unmanaged<IntPtr, uint, nint, nint, nint> Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
    }

    [LibraryImport("user32")] private static partial ushort RegisterClassW(WndClass* c);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [LibraryImport("user32")] private static partial nint DefWindowProcW(IntPtr window, uint message, nint w, nint l);
    [LibraryImport("user32")] private static partial int GetMessageW(Msg* message, IntPtr window, uint min, uint max);
    [LibraryImport("user32")] private static partial int TranslateMessage(Msg* message);
    [LibraryImport("user32")] private static partial nint DispatchMessageW(Msg* message);
    [LibraryImport("user32")] private static partial void PostQuitMessage(int code);
    [LibraryImport("user32")] private static partial int ShowWindow(IntPtr window, int command);
    [LibraryImport("user32")] private static partial IntPtr SetFocus(IntPtr window);
    [LibraryImport("user32")] private static partial int GetClientRect(IntPtr window, Rect* rect);
    [LibraryImport("user32")] private static partial int SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [LibraryImport("kernel32")] private static partial IntPtr GetModuleHandleW(nint name);
}
