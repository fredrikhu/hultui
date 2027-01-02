using System.Diagnostics;
using System.Globalization;

namespace DriverReset;

/// <summary>Every step before it is taken and after, on disk at once: what a process did last is the
/// question, and it may not live to say so.</summary>
internal static class Log
{
    private static StreamWriter s_file = StreamWriter.Null;

    public static void To(string path) =>
        s_file = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };

    public static string Now => DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    public static void Say(string text)
    {
        lock (s_file) s_file.WriteLine($"{Now} {text}");
    }

    /// <summary>What the main thread is in, and since when: every call of a frame sets it.</summary>
    public static string Doing
    {
        get => s_doing;
        set
        {
            s_doing = value;
            Volatile.Write(ref s_since, Stopwatch.GetTimestamp());
        }
    }

    private static volatile string s_doing = "";
    private static long s_since;

    /// <summary>Says when the main thread does not come back from a call, and when it does after all.
    /// The watcher looks for these lines.</summary>
    public static void Watch() => new Thread(() =>
    {
        long said = 0;
        while (true)
        {
            Thread.Sleep(250);
            long since = Volatile.Read(ref s_since);
            if (since == 0) continue;
            if (said != 0 && said != since)
            {
                Say($"FREE again after {Stopwatch.GetElapsedTime(said).TotalSeconds:0.0} s");
                said = 0;
            }
            else if (said == 0 && Stopwatch.GetElapsedTime(since).TotalSeconds > 4)
            {
                Say($"STUCK in {Doing}");
                said = since;
            }
        }
    }) { IsBackground = true }.Start();

    public static T Step<T>(string what, Func<T> call)
    {
        Say($"> {what}");
        Doing = what;
        long from = Stopwatch.GetTimestamp();
        var result = call();
        Doing = "";
        Say($"< {what}: {result} ({Stopwatch.GetElapsedTime(from).TotalMilliseconds:0} ms)");
        return result;
    }

    public static void Step(string what, Action call) => Step(what, () => { call(); return "done"; });
}
