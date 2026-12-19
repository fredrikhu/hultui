using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

namespace TraceRead.Bench;

// Three small benchmarks with the full JSON exporter; Program.cs adds the ShortRun job and the
// EventPipe CPU-sampling profiler, so one run produces every file shape Tempo has to read.

/// <summary>[Params]: how a parameterised case is named in the JSON and in its trace file.</summary>
[JsonExporterAttribute.Full]
public class ParamsBench
{
    [Params(100, 10_000)]
    public int N;

    [Params("a", "b c")]
    public string Label = "";

    private int[] _data = [];

    [GlobalSetup]
    public void Setup() => _data = Enumerable.Range(0, N).ToArray();

    [Benchmark]
    public long Sum()
    {
        long s = Label.Length;
        foreach (var x in _data) s += x;
        return s;
    }
}

/// <summary>[MemoryDiagnoser]: what the allocation and GC columns look like in the JSON.</summary>
[MemoryDiagnoser]
[JsonExporterAttribute.Full]
public class AllocBench
{
    [Benchmark(Baseline = true)]
    public List<string> Strings()
    {
        var list = new List<string>(64);
        for (int i = 0; i < 64; i++) list.Add(i.ToString());
        return list;
    }

    [Benchmark]
    public int[] Array() => new int[1024];
}

/// <summary>A deliberately hot inner method, so one stack stands out in the trace.</summary>
[JsonExporterAttribute.Full]
public class HotBench
{
    [Benchmark]
    public ulong Hot() => HotPath.Run(500);
}

public static class HotPath
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong Run(int rounds) => Middle(rounds) + Cold(rounds) + Local(rounds);

    // About three quarters of the work: a generic method over value types, so its name should
    // carry its exact instantiation (Hasher<Int32>.Mix<Int64>).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Middle(int rounds)
    {
        ulong acc = 0;
        for (int i = 0; i < rounds; i++) acc += Hasher<int>.Mix<long>(i, 96);
        return acc;
    }

    // About a fifth: the same generic code over reference types, which the JIT shares, so its
    // name may show __Canon instead of the type arguments.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Cold(int rounds)
    {
        ulong acc = 0;
        object key = "key";
        for (int i = 0; i < rounds; i++) acc += Hasher<string>.Mix<object>(key, 24);
        return acc;
    }

    // A local function: how a compiler-generated name reads in a trace.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Local(int rounds)
    {
        return Spin(rounds);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong Spin(int n)
        {
            ulong x = 0x9E3779B97F4A7C15;
            for (int i = 0; i < n * 8; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; }
            return x;
        }
    }
}

public sealed class Hasher<T>
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong Mix<TKey>(TKey key, int rounds)
    {
        ulong x = (ulong)(EqualityComparer<TKey>.Default.GetHashCode(key!) | 1) + (ulong)typeof(T).Name.Length;
        for (int i = 0; i < rounds; i++)
        {
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
        }
        return x;
    }
}
