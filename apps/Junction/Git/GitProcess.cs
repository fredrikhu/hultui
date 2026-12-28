using System.Diagnostics;
using System.Text;

namespace Junction.Git;

/// <summary>
/// Runs git CLI commands and captures output.
/// </summary>
public static class GitProcess
{
    // git emits UTF-8; without this .NET decodes stdout/stderr with the console's
    // ANSI code page, mangling any non-ASCII (accented names, box-drawing chars,
    // CJK) in diffs, logs, and status. No BOM so stdin patches stay byte-clean.
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    // Somewhere that is nobody's repository. Only the OS-level pin matters here: -C decides
    // where git looks for the repository, so this never affects what a command sees.
    private static readonly string NeutralDirectory = Path.GetTempPath();

    /// <summary>
    /// The program every git command runs: the real <c>git.exe</c> where Git for Windows put
    /// its launcher first on PATH, otherwise plain <c>git</c>, found the way it always was.
    ///
    /// <para>The installer puts <c>&lt;Git&gt;\cmd</c> on PATH, and the <c>git.exe</c> there is a
    /// launcher: it adjusts the environment and starts <c>&lt;Git&gt;\mingw64\bin\git.exe</c> as a
    /// second process. Every command paid for two process starts, and Junction runs a great
    /// many short commands — measured at 17 ms a call through the launcher against 8 ms
    /// direct, and a fifth of the test suite's time. Starting the real one directly loses
    /// nothing the launcher did that git does not do for itself: it still finds the global
    /// and system config, hooks and editors still get <c>sh</c>, and credential helpers still
    /// resolve.</para>
    ///
    /// <para>Anything else first on PATH — Git Bash's own <c>mingw64\bin</c>, a package
    /// manager's shim, a Linux <c>/usr/bin/git</c> — is left to the operating system's lookup,
    /// exactly as before.</para>
    /// </summary>
    internal static string Executable => _executable.Value;

    private static readonly Lazy<string> _executable = new(() =>
        OperatingSystem.IsWindows()
            ? ResolveExecutable(Environment.GetEnvironmentVariable("PATH"), File.Exists)
            : "git");

    /// <summary>The Windows lookup behind <see cref="Executable"/>, with the PATH and the file
    /// system passed in so a test can describe an installation without having one.</summary>
    internal static string ResolveExecutable(string? path, Func<string, bool> exists)
    {
        foreach (var entry in (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = entry.Trim().Trim('"').TrimEnd('\\', '/');
            if (dir.Length == 0 || !exists(Path.Combine(dir, "git.exe")))
                continue;

            // The first git.exe on PATH is the one Windows would start. Only the installer's
            // launcher is replaced, and only when the program it launches is where it should be.
            if (string.Equals(Path.GetFileName(dir), "cmd", StringComparison.OrdinalIgnoreCase)
                && Path.GetDirectoryName(dir) is { } root)
            {
                // x64, then arm64, then 32-bit installations.
                foreach (var bin in new[] { "mingw64", "clangarm64", "mingw32" })
                {
                    var real = Path.Combine(root, bin, "bin", "git.exe");
                    if (exists(real)) return real;
                }
            }
            return "git";
        }
        return "git";
    }

    /// <summary>
    /// The common part of launching git against a repository.
    ///
    /// <para>The repository is passed as <c>-C &lt;path&gt;</c> rather than as the process's
    /// working directory, because Windows pins a running process's current directory: while
    /// any git call was in flight, the folder it ran in could not be deleted, moved or
    /// renamed. Junction's loaders outlive the views that start them, so a repository stayed
    /// pinned after the user had moved on from it — and the test fixtures, which are ordinary
    /// repositories in the temp folder, could not be cleaned up on the way out.</para>
    ///
    /// <para><c>-C</c> is defined as changing to that directory before running, so commands
    /// behave identically, relative path arguments included — they still resolve against the
    /// repository. One difference is deliberate: a path that does not exist used to throw from
    /// <see cref="Process.Start(ProcessStartInfo)"/> and now comes back as an ordinary failed
    /// <see cref="GitResult"/>, which is what every caller already handles.</para>
    ///
    /// <para>On Windows git starts with no console at all (<see cref="ProcessStartInfo.StartDetached"/>, the
    /// <c>DETACHED_PROCESS</c> flag). git.exe is a console program and this app has no console, so
    /// <see cref="ProcessStartInfo.CreateNoWindow"/> alone gave every command a hidden console of its own: a
    /// conhost.exe started beside it, two processes a command (22 for 11). Measured from a GUI process on
    /// <c>rev-parse HEAD</c>, alternated, 800 runs a side: 22.1–22.4 → 14.3–14.4 ms a command (median), min
    /// 21.6 → 13.9. Its pipes, exit code and stopping it are unchanged; standard input it is not given reads
    /// as empty. Git needs no console with its output redirected, and starts its own children (ssh, hooks,
    /// helpers) without one when it has none. On Unix a detached start is a new session, so it is left
    /// alone there.</para>
    /// </summary>
    private static ProcessStartInfo StartInfo(string workingDirectory, string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Executable,
            WorkingDirectory = NeutralDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            StartDetached = OperatingSystem.IsWindows(),
        };

        if (!string.IsNullOrEmpty(workingDirectory))
        {
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(workingDirectory);
        }
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        if (!s_counted.IsEmpty && s_counted.TryGetValue(workingDirectory, out var counted))
            Interlocked.Increment(ref counted.Value);
        if (!s_before.IsEmpty && s_before.TryGetValue(workingDirectory, out var before))
            before(args);
        return psi;
    }

    /// <summary>Starts git, noting when it was asked to start and when it had.</summary>
    private static Process Start(ProcessStartInfo psi, out long started, out long launched)
    {
        started = Stopwatch.GetTimestamp();
        var process = Process.Start(psi)!;
        launched = Stopwatch.GetTimestamp();
        return process;
    }

    /// <summary>
    /// The command as a log or an error may say it: without what a person wrote in it (a commit, tag or
    /// stash message, the text or the author searched for) and without a remote's address, each left
    /// out as "…". A log is a file that gets passed on.
    /// </summary>
    internal static string CommandText(IReadOnlyList<string> args)
    {
        // Past the options before the command: "-c diff.autoRefreshIndex=false diff …".
        int at = 0;
        while (at < args.Count && args[at].StartsWith('-')) at += args[at] == "-c" ? 2 : 1;
        var command = at < args.Count ? args[at] : "";
        var sub = at + 1 < args.Count ? args[at + 1] : "";

        var said = new string[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            said[i] = i > at && args[i - 1] is "-m" or "--message" && command is "commit" or "tag" or "stash" or "merge" ? "…"
                : command == "clone" && i == at + 1 ? "…"
                : command == "remote" && sub is "add" or "set-url" && i > at + 2 ? "…"
                : arg.Length > 2 && arg[0] == '-' && arg[1] is 'S' or 'G' ? arg[..2] + "…"
                : arg.StartsWith("--author=", StringComparison.Ordinal) ? "--author=…"
                : arg.StartsWith("--grep=", StringComparison.Ordinal) ? "--grep=…"
                : arg.StartsWith("--message=", StringComparison.Ordinal) ? "--message=…"
                : arg;
        }
        return JunctionLog.WithoutAddresses(string.Join(' ', said));
    }

    /// <summary>Logs a command slow enough to notice (<see cref="JunctionLog"/>): its whole time from
    /// <paramref name="asked"/>, how much of that it waited for a thread (a run off the caller's thread)
    /// and how much starting the process took — which the virus scanner and the background sweep can
    /// make the larger part.</summary>
    private static void Log(string workingDirectory, string[] args, long asked, long started, long launched, int exitCode)
    {
        if (!JunctionLog.Slow(asked, out var ms)) return;
        var command = CommandText(args);
        if (command.Length > 160) command = command[..160] + "…";
        var queued = (long)Stopwatch.GetElapsedTime(asked, started).TotalMilliseconds;
        var start = (long)Stopwatch.GetElapsedTime(started, launched).TotalMilliseconds;
        JunctionLog.Write($"git {command} [{workingDirectory}] {ms} ms"
            + (queued > 0 ? $" (queued {queued} ms, start {start} ms)" : $" (start {start} ms)")
            + $" exit {exitCode}");
    }

    // The repositories a test does something in front of each git command against (BeforeRun).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Action<IReadOnlyList<string>>>
        s_before = new(StringComparer.Ordinal);

    /// <summary>For tests: calls <paramref name="hook"/> with the arguments of every git command
    /// started against <paramref name="repository"/> (the path as callers pass it), on the thread
    /// starting it and before it starts, until the handle is disposed. A command the hook runs
    /// against the same repository comes back through it.</summary>
    internal static IDisposable BeforeRun(string repository, Action<IReadOnlyList<string>> hook)
    {
        s_before[repository] = hook;
        return new Unhook(repository, hook);
    }

    private sealed class Unhook(string repository, Action<IReadOnlyList<string>> hook) : IDisposable
    {
        public void Dispose() => s_before.TryRemove(new KeyValuePair<string, Action<IReadOnlyList<string>>>(repository, hook));
    }

    // The repositories whose git commands a test counts (CountRuns), by the path as callers pass it.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Runtime.CompilerServices.StrongBox<int>>
        s_counted = new(StringComparer.Ordinal);

    /// <summary>For tests: from this call on, how many git commands start against
    /// <paramref name="repository"/>, every one of which comes through here.</summary>
    internal static System.Runtime.CompilerServices.StrongBox<int> CountRuns(string repository) =>
        s_counted.GetOrAdd(repository, _ => new System.Runtime.CompilerServices.StrongBox<int>());

    /// <summary>How long one async git invocation may run before it is killed. Git has no
    /// network timeout of its own, so a command against a remote that has gone away — a
    /// dropped VPN, a laptop that changed networks mid-fetch — waits forever. Forever was
    /// not confined to that one command either: callers hold their "a remote command is
    /// running" flag until this returns, so a single hung fetch refused every later fetch,
    /// pull and push for the rest of the session. Generous enough that a first fetch of a
    /// large repository over a slow link still finishes inside it.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(10);

    public static Task<GitResult> RunAsync(string workingDirectory, params string[] args)
        => RunAsync(workingDirectory, null, args);

    /// <summary>
    /// Runs a git command asynchronously. When <paramref name="askPassHandler"/>
    /// is non-null, SSH/git credential prompts are routed through it instead of
    /// the terminal. The handler receives the prompt text and should return the
    /// passphrase, or null to cancel.
    /// </summary>
    public static Task<GitResult> RunAsync(
        string workingDirectory,
        Func<string, Task<string?>>? askPassHandler,
        params string[] args)
        => RunAsync(workingDirectory, askPassHandler, DefaultTimeout, CancellationToken.None, args);

    /// <summary>
    /// As <see cref="RunAsync(string, Func{string, Task{string?}}?, string[])"/>, with an
    /// explicit budget and cancellation.
    ///
    /// <para>The body runs on the thread pool rather than on the caller's thread. An async
    /// method runs synchronously until its first yielding await, and the first one here is a
    /// read of the child's output — so <see cref="Process.Start(ProcessStartInfo)"/> used to
    /// run on whichever thread called in, which from a toolbar handler is the UI thread.
    /// Starting a process is not free under the load this app makes for itself: the
    /// background sweep keeps git running across every open repository, each fetch fans out
    /// into more of them, and the virus scanner meets every new git.exe. Measured between
    /// 30 ms and 620 ms — a frame the window could not paint and a stretch where hover went
    /// dead, all of it *before* the spinner that was meant to say "working" appeared.</para>
    /// </summary>
    public static Task<GitResult> RunAsync(
        string workingDirectory,
        Func<string, Task<string?>>? askPassHandler,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string[] args)
    {
        var asked = Stopwatch.GetTimestamp();
        return Task.Run(
            () => RunCoreAsync(workingDirectory, askPassHandler, timeout, cancellationToken, args, asked),
            CancellationToken.None);
    }

    private static async Task<GitResult> RunCoreAsync(
        string workingDirectory,
        Func<string, Task<string?>>? askPassHandler,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string[] args,
        long asked)
    {
        var psi = StartInfo(workingDirectory, args);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Utf8NoBom;
        psi.StandardErrorEncoding = Utf8NoBom;

        using var bridge = askPassHandler != null ? new AskPassBridge() : null;
        bridge?.ConfigureProcess(psi);

        using var process = Start(psi, out var started, out var launched);

        // Close stdin immediately so SSH can't read from the terminal.
        if (psi.RedirectStandardInput)
            process.StandardInput.Close();

        // Run output readers and askpass monitor concurrently.
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        if (bridge != null && askPassHandler != null)
            _ = bridge.MonitorAsync(process, askPassHandler);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout > TimeSpan.Zero)
            cts.CancelAfter(timeout);

        try
        {
            // Exit first, then the pipes. Waiting on the readers first — as this used to —
            // makes the budget unenforceable: a git that hangs never closes stdout, so the
            // read never completes and there is nothing left to time out. Both readers are
            // already in flight, so the pipes keep draining and a chatty command still
            // cannot fill a buffer and deadlock.
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The whole tree: fetch and push spawn ssh, and killing git alone leaves the
            // child holding the pipes open, so the reads below would never return.
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { /* ditto */ }

            var partial = (await Drain(stderrTask).ConfigureAwait(false)).Trim();
            var why = cancellationToken.IsCancellationRequested
                ? "was cancelled"
                : $"timed out after {timeout.TotalMinutes:N0} min";
            Log(workingDirectory, args, asked, started, launched, -1);
            return new GitResult(-1, "",
                $"git {CommandText(args)} {why} and was stopped."
                + (partial.Length > 0 ? $"\n{partial}" : ""));
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        Log(workingDirectory, args, asked, started, launched, process.ExitCode);
        return new GitResult(process.ExitCode, stdout, stderr);
    }

    /// <summary>Whatever a reader managed to collect, for the message a killed command
    /// leaves behind. Bounded, because this runs on the failure path and must not become a
    /// second place to hang: the pipe should close with the process, but the reason we are
    /// here at all is that something about this command did not behave.</summary>
    private static async Task<string> Drain(Task<string> reader)
    {
        try { return await reader.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch { return ""; }
    }

    public static GitResult Run(string workingDirectory, params string[] args)
        => RunWithEnv(workingDirectory, null, args);

    /// <summary>
    /// Same as <see cref="Run"/> but lets callers inject environment variables
    /// like <c>GIT_SEQUENCE_EDITOR</c> used to drive interactive rebase.
    /// </summary>
    public static GitResult RunWithEnv(string workingDirectory, Dictionary<string, string>? env, params string[] args)
    {
        var psi = StartInfo(workingDirectory, args);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Utf8NoBom;
        psi.StandardErrorEncoding = Utf8NoBom;

        if (env != null)
            foreach (var kv in env)
                psi.Environment[kv.Key] = kv.Value;

        using var process = Start(psi, out var started, out var launched);
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Log(workingDirectory, args, started, started, launched, process.ExitCode);
        return new GitResult(process.ExitCode, stdout, stderr);
    }

    /// <summary>
    /// Runs git and reads no more than <paramref name="maxChars"/> characters of what it writes. Output
    /// shorter than that comes back whole, as <see cref="Run"/> returns it, with <c>Whole</c> true. Longer
    /// output is not read past that point: git is stopped, the exit code is -1, and the output is what
    /// <paramref name="keep"/> keeps of what was read — it is given those characters and returns how many
    /// from the start to keep.
    ///
    /// <para>For output that can be far longer than what the caller shows, a commit's patch above all:
    /// reading and decoding all of it, and the strings made from it, were most of what loading it cost.
    /// What was read goes into a pooled buffer (<see cref="ReadBuffers"/>), so a stopped command leaves
    /// nothing behind but the part kept, and a whole one only its string.</para>
    /// </summary>
    public static (GitResult Result, bool Whole) RunUpTo(string workingDirectory, int maxChars,
        Func<ReadOnlySpan<char>, int> keep, params string[] args)
    {
        var psi = StartInfo(workingDirectory, args);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Utf8NoBom;
        psi.StandardErrorEncoding = Utf8NoBom;

        using var process = Start(psi, out var started, out var launched);
        // Read alongside: a git that fills the error pipe while the output is read would wait forever.
        var stderr = process.StandardError.ReadToEndAsync();
        var pool = ReadBuffers;
        var buffer = pool.Rent(Math.Min(maxChars, 16 * 1024));
        try
        {
            int length = 0;
            while (length < maxChars)
            {
                if (length == buffer.Length)
                {
                    var larger = pool.Rent(Math.Min(maxChars, buffer.Length * 2));
                    buffer.AsSpan(0, length).CopyTo(larger);
                    pool.Return(buffer);
                    buffer = larger;
                }
                int read = process.StandardOutput.Read(buffer, length, Math.Min(buffer.Length, maxChars) - length);
                if (read == 0)
                {
                    process.WaitForExit();
                    Log(workingDirectory, args, started, started, launched, process.ExitCode);
                    return (new GitResult(process.ExitCode, new string(buffer, 0, length),
                        stderr.GetAwaiter().GetResult()), true);
                }
                length += read;
            }

            var kept = new string(buffer, 0, Math.Clamp(keep(buffer.AsSpan(0, length)), 0, length));
            // Stopped where it is. Closing the pipe as well covers a git started through a launcher,
            // whose own child would otherwise go on writing into it.
            try { process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            process.StandardOutput.Close();
            process.WaitForExit();
            Log(workingDirectory, args, started, started, launched, -1);
            return (new GitResult(-1, kept, stderr.GetAwaiter().GetResult()), false);
        }
        finally { pool.Return(buffer); }
    }

    /// <summary>
    /// The buffers <see cref="RunUpTo"/> reads into, doubling from 16K characters to the 262,144 a commit's
    /// patch is read whole below: a pool of their own, two of each size for the whole process.
    ///
    /// <para>Not <see cref="System.Buffers.ArrayPool{T}.Shared"/>. It keeps the last array of each size a
    /// thread returned in that thread's own slots, and gives them up only when the thread retires or after two
    /// gen-2 collections at least 30 s apart — and this app has almost none. The detail loads run on whichever
    /// pool thread is free, so every thread that had read a long patch kept one of each, about 1 MB, half of it
    /// on the large object heap.</para>
    /// </summary>
    private static readonly System.Buffers.ArrayPool<char> ReadBuffers =
        System.Buffers.ArrayPool<char>.Create(maxArrayLength: 262_144, maxArraysPerBucket: 2);

    /// <summary>
    /// Runs git and returns stdout as raw bytes. Needed for blob content (images and
    /// other binaries) — <see cref="Run"/> decodes stdout as UTF-8, which corrupts
    /// any non-text payload.
    /// </summary>
    public static (bool Success, byte[] Stdout) RunBytes(string workingDirectory, params string[] args)
    {
        // No StandardOutputEncoding: we read BaseStream directly, undecoded.
        var psi = StartInfo(workingDirectory, args);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;

        using var process = Start(psi, out var started, out var launched);
        using var buffer = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(buffer);
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Log(workingDirectory, args, started, started, launched, process.ExitCode);
        return (process.ExitCode == 0, buffer.ToArray());
    }

    public static GitResult RunWithStdin(string workingDirectory, string stdin, params string[] args)
    {
        var psi = StartInfo(workingDirectory, args);
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Utf8NoBom;
        psi.StandardErrorEncoding = Utf8NoBom;
        psi.StandardInputEncoding = Utf8NoBom;

        using var process = Start(psi, out var started, out var launched);
        process.StandardInput.Write(stdin);
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Log(workingDirectory, args, started, started, launched, process.ExitCode);
        return new GitResult(process.ExitCode, stdout, stderr);
    }

    /// <summary>
    /// As <see cref="RunWithStdin(string, string, string[])"/>, for a command that answers as it
    /// reads (<c>check-ignore --stdin</c>): its output is read while the input is still being
    /// written, since a command whose output pipe is full stops reading, and a writer waiting on
    /// it would wait forever. Killed, with exit code -1, when it runs past
    /// <paramref name="timeout"/>.
    /// </summary>
    internal static GitResult RunWithStdin(string workingDirectory, string stdin, TimeSpan timeout, params string[] args)
    {
        var psi = StartInfo(workingDirectory, args);
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Utf8NoBom;
        psi.StandardErrorEncoding = Utf8NoBom;
        psi.StandardInputEncoding = Utf8NoBom;

        using var process = Start(psi, out var started, out var launched);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            process.StandardInput.Write(stdin);
            process.StandardInput.Close();
        }
        catch (IOException) { /* git stopped reading (a fatal error): its exit code says so */ }
        if (!process.WaitForExit(timeout))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            process.WaitForExit();
            Log(workingDirectory, args, started, started, launched, -1);
            return new GitResult(-1, "", $"git {CommandText(args)} timed out");
        }
        process.WaitForExit();
        Log(workingDirectory, args, started, started, launched, process.ExitCode);
        return new GitResult(process.ExitCode, stdout.Result, stderr.Result);
    }
}

public record GitResult(int ExitCode, string Stdout, string Stderr)
{
    public bool Success => ExitCode == 0;
    public string[] Lines => Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>
/// A read query git refused. Thrown by the queries that feed the views (the log, the
/// working-tree changes, a commit's files and diff, a tree listing) so that a refused
/// query is a failed load, which keeps the previous answer on screen, rather than an
/// empty one, which used to land as data — "no commits", "no changes" — and take the
/// selection with it. Git refuses these in ordinary use: <c>git diff</c> dies with
/// "cannot hash" on a file whose writer still holds it open, which is exactly when the
/// working-tree watcher asks.
/// </summary>
public sealed class GitCommandException : Exception
{
    public GitCommandException(IReadOnlyList<string> args, GitResult result)
        : base($"git {GitProcess.CommandText(args)} failed ({result.ExitCode}): {result.Stderr.Trim()}")
    {
        Args = args;
        Result = result;
    }

    public IReadOnlyList<string> Args { get; }
    public GitResult Result { get; }
}
