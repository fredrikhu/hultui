<#
.SYNOPSIS
Native windows in which nothing has the focus: what a reader says when one comes to the front. No HultUI.
docs/plans/24-reader-vm.md, "A window with nothing focused".

.DESCRIPTION
nofocus-reference.ps1 forms|wpf|win32, each with the title "Weather report" and a line of text:
- forms: a Windows Forms form with a label only. A form focuses its first control, so it has none that could be.
- wpf: a WPF window with a text and a button. WPF focuses no control by itself; the window has the keyboard.
- win32: CreateWindowEx, a STATIC and a BUTTON, and DefWindowProc, which gives the keyboard to the window.

Closing the window (Alt+F4) hides it, and it comes to the front again by itself 5 s later, as a window that was
hidden in the tray does: Windows lets the program that got the last key take the foreground.
#>
param([ValidateSet('forms', 'wpf', 'win32')][string]$Kind = 'forms')
$title = 'Weather report'
$line = 'Rain until the evening.'

if ($Kind -eq 'forms') {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    [System.Windows.Forms.Application]::EnableVisualStyles()
    $form = New-Object System.Windows.Forms.Form -Property @{ Text = $title; Width = 700; Height = 400; StartPosition = 'CenterScreen' }
    $form.Controls.Add((New-Object System.Windows.Forms.Label -Property @{ Text = $line; Left = 30; Top = 30; Width = 400 }))
    $timer = New-Object System.Windows.Forms.Timer -Property @{ Interval = 5000 }
    $timer.Add_Tick({ $timer.Stop(); $form.Show(); $form.Activate() })
    $form.Add_FormClosing({ param($s, $e) $e.Cancel = $true; $form.Hide(); $timer.Start() })
    $form.Show()
    [System.Windows.Forms.Application]::Run((New-Object System.Windows.Forms.ApplicationContext))
}
elseif ($Kind -eq 'wpf') {
    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
    [xml]$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        Title="$title" Width="700" Height="400" WindowStartupLocation="CenterScreen">
  <StackPanel Margin="30" HorizontalAlignment="Left">
    <TextBlock Text="$line" Margin="0,0,0,20"/>
    <Button Content="Refresh" Padding="20,8"/>
  </StackPanel>
</Window>
"@
    $window = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($xaml))
    $timer = New-Object Windows.Threading.DispatcherTimer -Property @{ Interval = [TimeSpan]::FromSeconds(5) }
    $timer.Add_Tick({ $timer.Stop(); $window.Show(); [void]$window.Activate() })
    $window.Add_Closing({ param($s, $e) $e.Cancel = $true; $window.Hide(); $timer.Start() })
    $window.Show()
    [Windows.Threading.Dispatcher]::Run()
}
else {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class NoFocusReference {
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
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32")] static extern bool KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32")] static extern IntPtr LoadCursor(IntPtr i, IntPtr c);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);

    static readonly WndProc Proc = WindowProc;   // kept alive: the window calls it for its whole life

    static IntPtr WindowProc(IntPtr h, uint m, IntPtr w, IntPtr l) {
        if (m == 0x0010) { ShowWindow(h, 0); SetTimer(h, (IntPtr)1, 5000, IntPtr.Zero); return IntPtr.Zero; }          // WM_CLOSE
        if (m == 0x0113) { KillTimer(h, (IntPtr)1); ShowWindow(h, 5); SetForegroundWindow(h); return IntPtr.Zero; }     // WM_TIMER
        return DefWindowProc(h, m, w, l);
    }

    public static void Run(string title, string line) {
        IntPtr inst = GetModuleHandle(null);
        var wc = new WNDCLASSEX();
        wc.cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX)); wc.lpfnWndProc = Proc; wc.hInstance = inst;
        wc.hCursor = LoadCursor(IntPtr.Zero, (IntPtr)32512); wc.hbrBackground = (IntPtr)(15 + 1); wc.lpszClassName = "ReaderNoFocusReference";
        RegisterClassEx(ref wc);
        IntPtr hwnd = CreateWindowEx(0, "ReaderNoFocusReference", title, 0x00CF0000, 420, 300, 700, 400, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        CreateWindowEx(0, "STATIC", line, 0x50000000, 30, 30, 400, 22, hwnd, (IntPtr)1, inst, IntPtr.Zero);
        CreateWindowEx(0, "BUTTON", "Refresh", 0x50010000, 30, 70, 120, 36, hwnd, (IntPtr)2, inst, IntPtr.Zero);
        ShowWindow(hwnd, 5);
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
    }
}
'@
    [NoFocusReference]::Run($title, $line)
}
