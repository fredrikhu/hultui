<#
.SYNOPSIS
The terminal reference: a small shell in Windows' own console window (conhost) or in Windows Terminal, no HultUI.
docs/plans/24-reader-vm.md, section 7.8.

.DESCRIPTION
Answers "size" and Enter as the terminal sample's demo shell does, and writes every key it gets, with the guest's
clock, to C:\harness\out\keys.log: what a check asks is whether a Tab reaches the program at all.
- "console": this process leaves its hidden console and makes a new one, whose window is conhost's.
- "shell": in the console it was started in (Windows Terminal starts it so).
#>
param([ValidateSet('console', 'shell')][string]$Mode = 'console')
if ($Mode -eq 'console') {
    # Windows gives a new console to Windows Terminal unless the user chose the console host.
    $k = 'HKCU:\Console\%%Startup'
    if (-not (Test-Path -LiteralPath $k)) { New-Item -Path 'HKCU:\Console' -Name '%%Startup' -Force | Out-Null }
    foreach ($n in 'DelegationConsole', 'DelegationTerminal') {
        New-ItemProperty -LiteralPath $k -Name $n -Value '{B23D10C0-E52E-411E-9D5B-C09FDF709C7D}' -Force | Out-Null
    }
}
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
public static class ConsoleReference {
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
    struct INPUT_RECORD { [FieldOffset(0)] public ushort EventType; [FieldOffset(4)] public int KeyDown; [FieldOffset(8)] public ushort Repeat;
        [FieldOffset(10)] public ushort Key; [FieldOffset(12)] public ushort Scan; [FieldOffset(14)] public char Char; [FieldOffset(16)] public uint State; }
    [DllImport("kernel32")] static extern bool FreeConsole();
    [DllImport("kernel32")] static extern bool AllocConsole();
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool SetConsoleTitle(string s);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string n, uint access, uint share, IntPtr sa, uint how, uint flags, IntPtr t);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "ReadConsoleInputW")] static extern bool ReadConsoleInput(IntPtr h, out INPUT_RECORD r, uint n, out uint read);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "WriteConsoleW")] static extern bool WriteConsole(IntPtr h, string s, uint n, out uint written, IntPtr z);
    [DllImport("kernel32")] static extern bool SetConsoleMode(IntPtr h, uint mode);

    public static void Run(bool ownConsole, string log) {
        if (ownConsole) { FreeConsole(); AllocConsole(); }
        IntPtr input = CreateFile("CONIN$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        IntPtr output = CreateFile("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        SetConsoleTitle("Demo shell");
        SetConsoleMode(input, 0x80);
        Action<string> write = s => { uint n; WriteConsole(output, s, (uint)s.Length, out n, IntPtr.Zero); };
        write("demo:~$ ");
        var line = new StringBuilder();
        INPUT_RECORD r; uint read;
        while (ReadConsoleInput(input, out r, 1, out read)) {
            if (r.EventType != 1 || r.KeyDown == 0) continue;
            long t = (DateTime.UtcNow.Ticks - 621355968000000000L) / 10000;
            File.AppendAllText(log, t + " KEY vk=" + r.Key.ToString("x") + " state=" + r.State.ToString("x") + "\r\n");
            if (r.Key == 13) {
                write("\r\n" + (line.ToString() == "size" ? "126 columns x 36 rows\r\n" : "") + "demo:~$ ");
                line.Length = 0;
            }
            else if (r.Char >= ' ') { line.Append(r.Char); write(r.Char.ToString()); }
        }
    }
}
'@
[ConsoleReference]::Run($Mode -eq 'console', 'C:\harness\out\keys.log')
