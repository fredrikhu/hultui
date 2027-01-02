using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DriverReset;

/// <summary>Starts every variant, takes the stacks of one that gets stuck, and sums up.</summary>
internal static class Watcher
{
    private sealed record Child(Variant Variant, Process Process, string Log)
    {
        public bool Captured;
        public string Pixel = "";
    }

    public static int Run(string folder, int seconds, string? simulate, string[]? only)
    {
        Directory.CreateDirectory(folder);
        folder = Path.GetFullPath(folder);
        Log.To(Path.Combine(folder, "watcher.log"));
        if (OperatingSystem.IsWindows()) Native.SetProcessDpiAwarenessContext(-4);
        var variants = Variant.All.Where(v => only is null || only.Contains(v.Name));
        if (only?.Contains("stuck") == true) variants = variants.Append(new Variant("stuck", "tries the watcher"));
        var children = new List<Child>();
        foreach (var variant in variants)
        {
            string log = Path.Combine(folder, variant.Name + ".log");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (var argument in (string[])[$"--variant={variant.Name}", $"--place={children.Count}", $"--log={log}", $"--seconds={seconds}"])
                start.ArgumentList.Add(argument);
            if (simulate is not null) start.ArgumentList.Add($"--simulate={simulate}");
            // The driver's and SDL's own words.
            start.RedirectStandardError = start.RedirectStandardOutput = true;
            var process = Process.Start(start)!;
            process.OutputDataReceived += (_, line) => Said(variant, line.Data);
            process.ErrorDataReceived += (_, line) => Said(variant, line.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            children.Add(new Child(variant, process, log));
        }
        var ready = Stopwatch.StartNew();
        while (ready.Elapsed.TotalSeconds < 20 && children.Any(c => !c.Process.HasExited && !Lines(c).Any(l => l.Contains(" READY")))) Thread.Sleep(100);
        Log.Say("ALL READY");
        Console.WriteLine($"{Log.Now} all ready");

        if (OperatingSystem.IsWindows()) new Thread(Clock) { IsBackground = true }.Start();
        var ran = Stopwatch.StartNew();
        bool pixels = false;
        while (ran.Elapsed.TotalSeconds < seconds + 10 && children.Any(c => !c.Process.HasExited))
        {
            Thread.Sleep(500);
            foreach (var child in children)
            {
                if (child.Captured || child.Process.HasExited || !Lines(child).Any(l => l.Contains(" STUCK "))) continue;
                child.Captured = true;
                Log.Say($"{child.Variant.Name} is stuck");
                // A thread of its own each: taking the context of a thread that never leaves the kernel waits too.
                if (OperatingSystem.IsWindows())
                    TakeStacks(child, Path.Combine(folder, child.Variant.Name + ".stacks.txt"));
            }
            if (!pixels && ran.Elapsed.TotalSeconds > seconds - 5 && OperatingSystem.IsWindows())
            {
                pixels = true;
                foreach (var child in children) child.Pixel = child.Process.HasExited ? "gone" : Native.PixelOf(child.Process.Id);
            }
        }
        foreach (var child in children.Where(c => !c.Process.HasExited)) child.Process.Kill();

        var report = new StringBuilder();
        foreach (var child in children)
        {
            child.Process.WaitForExit(5000);
            var lines = Lines(child);
            report.AppendLine($"{child.Variant.Name}: {child.Variant.What}");
            report.AppendLine($"    exit {(child.Process.HasExited ? $"0x{child.Process.ExitCode:X}" : "none")}, shows {child.Pixel}");
            foreach (var line in lines.Where(l => l.Length > 13 && (l[13..].StartsWith("LOST") || l[13..].StartsWith("BACK")
                || l[13..].StartsWith("STUCK") || l[13..].StartsWith("FREE") || l[13..].StartsWith("RESULT") || l[13..].StartsWith("THREW"))))
                report.AppendLine("    " + line);
            if (lines.Length > 0 && !lines[^1].Contains("RESULT")) report.AppendLine("    last: " + lines[^1]);
        }
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Console.Write(report);
        return 0;
    }

    [SupportedOSPlatform("windows")]
    private static void TakeStacks(Child child, string path) =>
        new Thread(() => Stacks.Write(child.Process, path)) { IsBackground = true }.Start();

    private static void Said(Variant variant, string? line)
    {
        if (!string.IsNullOrWhiteSpace(line)) Log.Say($"{variant.Name} said: {line}");
    }

    private static string[] Lines(Child child)
    {
        try
        {
            using var file = new StreamReader(new FileStream(child.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return file.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>When the GPU was reset and when a new device works again, from Direct3D, which is known
    /// to come back in the same process.</summary>
    [SupportedOSPlatform("windows")]
    private static unsafe void Clock()
    {
        nint device = 0;
        bool failed = false;
        while (true)
        {
            if (device == 0)
            {
                int result = Native.D3D11CreateDevice(0, 1, 0, 0, 0, 0, 7, out device, 0, 0);
                if (result < 0)
                {
                    if (!failed) Log.Say($"Direct3D: no new device, 0x{result:X}");
                    failed = true;
                    Thread.Sleep(50);
                    continue;
                }
                Log.Say("Direct3D: a device");
                failed = false;
            }
            int reason = ((delegate* unmanaged<nint, int>)(*(nint**)device)[39])(device);
            if (reason != 0)
            {
                Log.Say($"Direct3D: device removed, 0x{reason:X}");
                Marshal.Release(device);
                device = 0;
            }
            Thread.Sleep(20);
        }
    }
}
