using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Stacks;
using Tempo.Core;
using Tempo.Core.Profiles;
using Tempo.Core.Reading;

namespace Tempo.NetTrace;

/// <summary>
/// Reads an EventPipe trace (<c>.nettrace</c>: <c>dotnet-trace collect</c>, BenchmarkDotNet's
/// <c>EventPipeProfiler</c>) into a profile, as the Speedscope converters do (spikes/TraceRead
/// §2): TraceEvent's <see cref="TraceLog"/>, then its thread-time pass
/// (<see cref="SampleProfilerThreadTimeComputer"/>), which weights each sample by the time to
/// its thread's next one and wraps the stacks in the frames <see cref="ProfileBuilder"/> strips.
/// So a trace and the Speedscope file made from it give the same tree. Names come from the
/// trace's own method events; no PDBs or symbol server are needed for managed frames.
///
/// <para><b>The <c>.etlx</c>.</b> <see cref="TraceLog"/> reads a file of its own, 2 to 3 times
/// the trace (its stream constructor is internal), which takes most of the time: 42 ms of the
/// spike's 2.3 MB trace under NativeAOT, 224 ms of the 31 MB one. It is kept in a cache folder,
/// keyed by the trace's path, size and time, so opening the trace again reads only that (6 to
/// 61 ms); the cache keeps two weeks and 2 GB.</para>
///
/// <para><b>NativeAOT.</b> TraceLog reads the etlx back with FastSerialization, which makes
/// nine of its types by name with <see cref="Activator.CreateInstance(Type)"/>; trimming removes
/// their constructors, and the exe then fails opening any trace. The
/// <see cref="DynamicDependencyAttribute"/>s on <see cref="ReadFile(string, string?)"/> keep
/// them (the spike's <c>TraceEvent.roots.xml</c>, as attributes, so an exe that uses this needs
/// nothing of its own). TraceEvent 4.0.2 has 28 <c>IFastSerializable</c> types; the nine are the
/// ones with a public parameterless constructor. The names are documentation-ID style, so a
/// nested type is <c>Outer.Inner</c>, not <c>Outer+Inner</c> (that one is "unresolved", IL2036).
/// tests/Tempo.NetTrace.Smoke proves it in CI.</para>
/// </summary>
public static class NetTraceReader
{
    private const string TraceEvent = "Microsoft.Diagnostics.Tracing.TraceEvent";

    /// <summary>Where the etlx files are kept by default: the temp folder's <c>Tempo/etlx</c>.</summary>
    public static string DefaultCacheFolder => Path.Combine(Path.GetTempPath(), "Tempo", "etlx");

    private static readonly TimeSpan CacheAge = TimeSpan.FromDays(14);
    private const long CacheBytes = 2L << 30;

    /// <summary>The trace at <paramref name="path"/> as a profile, its etlx in the default cache.</summary>
    public static Profile ReadFile(string path) => ReadFile(path, DefaultCacheFolder);

    /// <summary>The trace at <paramref name="path"/> as a profile, its etlx kept in
    /// <paramref name="cacheFolder"/>, or made in the temp folder and deleted when it is null.</summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Etlx.TraceCodeAddresses.ILToNativeMap", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.Clr.ClrTraceEventParserState", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.DynamicTraceEventParserState", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.ExternalTraceEventParserState", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.Kernel.CritSecTraceProviderState", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.Kernel.HeapTraceProviderState", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.Kernel.ThreadPoolTraceEventParserState", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.KernelToUserDriveMapping", TraceEvent)]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "Microsoft.Diagnostics.Tracing.Parsers.KernelTraceEventParserState", TraceEvent)]
    public static Profile ReadFile(string path, string? cacheFolder)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path)) throw new RunReadException($"{name} does not exist.");
        string? temporary = null;
        try
        {
            string etlx;
            if (cacheFolder is null)
            {
                etlx = temporary = Path.Combine(Path.GetTempPath(), $"tempo-{Guid.NewGuid():N}.etlx");
                TraceLog.CreateFromEventPipeDataFile(path, etlx);
            }
            else etlx = Cached(path, cacheFolder);

            TraceLog log;
            try { log = new TraceLog(etlx); }
            catch (Exception) when (temporary is null)
            {
                // A cached file half written by a process that died, or by another TraceEvent: make it again.
                File.Delete(etlx);
                etlx = Cached(path, cacheFolder!);
                log = new TraceLog(etlx);
            }
            using (log) return Read(log, path);
        }
        catch (RunReadException) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new RunReadException($"{name} could not be read as a trace: {e.Message}", e);
        }
        finally
        {
            if (temporary is not null) TryDelete(temporary);
        }
    }

    private static Profile Read(TraceLog log, string path)
    {
        var source = new MutableTraceEventStackSource(log) { OnlyManagedCodeStacks = true };
        new SampleProfilerThreadTimeComputer(log, null!) { IncludeEventSourceEvents = false }.GenerateThreadTimeStacks(source);

        var builder = new ProfileBuilder();
        var ids = new Dictionary<StackSourceFrameIndex, int>();
        var stack = new List<int>(64);
        int[] rootFirst = new int[64];
        source.ForEach(sample =>
        {
            stack.Clear();
            for (var at = sample.StackIndex; at != StackSourceCallStackIndex.Invalid; at = source.GetCallerIndex(at))
            {
                var frame = source.GetFrameIndex(at);
                if (!ids.TryGetValue(frame, out int id)) ids.Add(frame, id = builder.Intern(source.GetFrameName(frame, false)));
                stack.Add(id);
            }
            if (rootFirst.Length < stack.Count) rootFirst = new int[stack.Count * 2];
            for (int i = 0; i < stack.Count; i++) rootFirst[i] = stack[stack.Count - 1 - i];
            builder.Add("(no thread)", rootFirst.AsSpan(0, stack.Count), sample.Metric);
        });

        return new Profile
        {
            Source = path,
            Format = ProfileFormat.NetTrace,
            Title = Path.GetFileName(path),
            Unit = ProfileUnit.Milliseconds,
            Time = SpeedscopeReader.FileTime(path),
            Exporter = $"TraceEvent {typeof(TraceLog).Assembly.GetName().Version}",
            Threads = builder.Build(),
        };
    }

    /// <summary>The trace's etlx in <paramref name="folder"/>, made when it is not there.</summary>
    private static string Cached(string trace, string folder)
    {
        var info = new FileInfo(trace);
        string key = $"{Path.GetFullPath(trace)}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..20].ToLowerInvariant();
        string etlx = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(trace).Truncate(60)}-{hash}.etlx");
        if (File.Exists(etlx))
        {
            File.SetLastWriteTimeUtc(etlx, DateTime.UtcNow);
            return etlx;
        }
        Directory.CreateDirectory(folder);
        // Made under another name and moved into place, so a half-written file is never the cache's.
        string making = Path.Combine(folder, $"{hash}-{Guid.NewGuid():N}.making");
        try
        {
            TraceLog.CreateFromEventPipeDataFile(trace, making);
            File.Move(making, etlx, overwrite: true);
        }
        finally
        {
            TryDelete(making);
        }
        Prune(folder, keep: etlx);
        return etlx;
    }

    /// <summary>Drops etlx files not opened for <see cref="CacheAge"/>, then the oldest past <see cref="CacheBytes"/>.</summary>
    internal static void Prune(string folder, string? keep = null, DateTime? now = null)
    {
        try
        {
            var files = new DirectoryInfo(folder).EnumerateFiles("*.etlx").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            DateTime cutoff = (now ?? DateTime.UtcNow) - CacheAge;
            long total = 0;
            foreach (var f in files)
            {
                bool kept = keep is not null && string.Equals(f.FullName, Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase);
                total += f.Length;
                if (!kept && (f.LastWriteTimeUtc < cutoff || total > CacheBytes)) TryDelete(f.FullName);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Truncate(this string s, int length) => s.Length <= length ? s : s[..length];
}
