# HultUI reader VM: writes down whose window has the foreground, each time it changes, until it is stopped.
# Windows PowerShell 5.1, in the guest's desktop session only. docs/plans/24-reader-vm.md, section 2.7.
#
# One JSON line per change, with the guest's clock as the step marks have it: { t, pid, process, class, title }.
# The runner reads it to know that a check's keys went to its app. It only looks: it activates nothing.

param([string]$Path = 'C:\harness\out\foreground.jsonl')

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
namespace ReaderGuest {
public static class Front {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    public static int Owner(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return (int)pid; }
    public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
    public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
}
}
'@

$last = [IntPtr]::Zero
while ($true) {
    $h = [ReaderGuest.Front]::GetForegroundWindow()
    # No window at all is the moment between two: the next look has the new one.
    if ($h -ne [IntPtr]::Zero -and $h -ne $last) {
        $last = $h
        $owner = [ReaderGuest.Front]::Owner($h)
        $line = @{ t = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds(); pid = $owner
                   process = [string](Get-Process -Id $owner -ErrorAction SilentlyContinue).Name
                   class = [ReaderGuest.Front]::Class($h); title = [ReaderGuest.Front]::Title($h) } | ConvertTo-Json -Compress
        [IO.File]::AppendAllText($Path, $line + "`n")
    }
    Start-Sleep -Milliseconds 50
}
