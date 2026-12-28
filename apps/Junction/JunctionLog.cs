using System.Diagnostics;
using System.Text.RegularExpressions;
using HultUI.Core.Storage;
using Junction.Git;

namespace Junction;

/// <summary>
/// Junction's diagnostics log, <c>%LOCALAPPDATA%\HultGit\junction.log</c> (the data folder elsewhere):
/// what took the process down, an element laid out before its style was resolved, and the git
/// commands, view loads and git actions slow enough to notice.
///
/// <para>Off until <see cref="Start"/>, which only the app's entry point calls, so a test run never
/// writes into the user's log. Slow means at least <see cref="SlowMs"/>: 200 ms, or
/// <c>JUNCTION_SLOW_MS</c> (0 logs everything).</para>
///
/// <para>It names repositories by their paths, and branches and files by their names. It leaves out what
/// a person wrote (commit messages, searches; see <see cref="GitProcess.CommandText"/>) and every
/// address (<see cref="WithoutAddresses"/>), which can hold a server's name, an account or a token.</para>
///
/// <para>A crash in native code (the GPU driver, SDL, Skia) never reaches managed code and leaves
/// no CRASH line; the lines before it still say what the app was doing.</para>
/// </summary>
internal static partial class JunctionLog
{
    private static string? s_path;
    private static readonly Lock s_lock = new();

    internal static readonly int SlowMs =
        int.TryParse(Environment.GetEnvironmentVariable("JUNCTION_SLOW_MS"), out var ms) && ms >= 0 ? ms : 200;

    /// <summary>Opens the log and starts listening for crashes.</summary>
    internal static void Start()
    {
        try
        {
            var folder = AppFolders.Data("HultGit");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "junction.log");
            // One rollover per start, at most ~2 × 5 MB on disk; rotate while running if a session outgrows it.
            if (File.Exists(path) && new FileInfo(path).Length > 5 << 20)
                File.Move(path, path + ".old", overwrite: true);
            s_path = path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;   // no log is no reason not to start
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write($"CRASH (terminating: {e.IsTerminating}) {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Write($"unobserved task exception {e.Exception}");
        // The element behind the null-font-family crash: laid out without a style pass.
        HultUI.Core.Styling.StyleResolver.UnresolvedAtLayout = Write;
        Write($"started, pid {Environment.ProcessId}, .NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
    }

    /// <summary>Whether the log is on: <see cref="Start"/> has opened it.</summary>
    internal static bool On => s_path != null;

    /// <summary>Whether what started at <paramref name="started"/> (<see cref="Stopwatch.GetTimestamp"/>)
    /// is slow enough to log, with how long it has taken. False while the log is off, so callers
    /// build no text for it.</summary>
    internal static bool Slow(long started, out long ms)
    {
        ms = Ms(started);
        return s_path != null && ms >= SlowMs;
    }

    internal static long Ms(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    internal static void Write(string line)
    {
        if (s_path is not { } path) return;
        try
        {
            lock (s_lock)
                File.AppendAllText(path,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {WithoutAddresses(line)}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A log that cannot be written must never take the app down with it.
        }
    }

    /// <summary><paramref name="text"/> with every URL and every <c>user@host</c>, a path after it
    /// included, as "&lt;address&gt;": git repeats a remote's in what it says of a failure. Not
    /// <c>stash@{0}</c> or <c>main@{upstream}</c>.</summary>
    internal static string WithoutAddresses(string text) => Address().Replace(text, "<address>");

    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9+.\-]*://[^\s'""<>]+|[^\s'""<>@/\\:=]+@[A-Za-z0-9][A-Za-z0-9.\-]*(:[^\s'""<>]*)?")]
    private static partial Regex Address();
}
