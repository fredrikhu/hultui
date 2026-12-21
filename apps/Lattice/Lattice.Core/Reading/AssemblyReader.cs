using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Lattice.Core.Reading;

/// <summary>
/// What has been read, by file: kept while the file's path, size and module version id stay the
/// same. Not by modification time, which a copy keeps (plan 23 §4.1). Safe to share between loads
/// on different threads.
/// </summary>
public sealed class AssemblyCache
{
    private readonly ConcurrentDictionary<string, (long Size, Guid Mvid, AssemblyContents Contents)> _entries =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private int _hits, _misses;

    /// <summary>Reads that were answered from the cache.</summary>
    public int Hits => _hits;

    /// <summary>Reads that had to scan the assembly.</summary>
    public int Misses => _misses;

    internal AssemblyContents GetOrRead(string path, ImmutableArray<byte> bytes, CancellationToken cancel)
    {
        var mvid = AssemblyScan.MvidOf(bytes);
        if (_entries.TryGetValue(path, out var e) && e.Size == bytes.Length && e.Mvid == mvid)
        {
            Interlocked.Increment(ref _hits);
            return e.Contents;
        }
        Interlocked.Increment(ref _misses);
        var contents = AssemblyScan.Read(path, bytes, cancel);
        _entries[path] = (bytes.Length, mvid, contents);
        return contents;
    }

    public void Clear() => _entries.Clear();
}

/// <summary>What a read found, and what it could not read.</summary>
/// <param name="NotAssemblies">Files that are not .NET assemblies (native libraries and the like),
/// apart from <paramref name="Problems"/>: in a bin folder they are expected.</param>
public sealed record ReadResult(TypeGraph Graph, IReadOnlyList<Problem> Problems, IReadOnlyList<Problem> NotAssemblies);

/// <summary>
/// Reads assemblies into a <see cref="TypeGraph"/> with <c>System.Reflection.Metadata</c> (plan 23
/// §4.1), several at once. A reference to a type in one of the assemblies read is matched by the
/// assembly's simple name; the rest point at external nodes. Blocking: call it off the UI thread.
/// </summary>
public sealed class AssemblyReader(AssemblyCache? cache = null)
{
    private readonly AssemblyCache _cache = cache ?? new AssemblyCache();

    public AssemblyCache Cache => _cache;

    public ReadResult Read(IEnumerable<string> paths, CancellationToken cancel = default)
    {
        var files = paths.Select(Path.GetFullPath).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        var read = new AssemblyContents?[files.Length];
        var problems = new Problem?[files.Length];
        var notAssemblies = new Problem?[files.Length];
        Parallel.For(0, files.Length, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            try
            {
                // Read whole, so the file is not held open while a build may want to write it.
                byte[] bytes = File.ReadAllBytes(files[i]);
                read[i] = _cache.GetOrRead(files[i], ImmutableCollectionsMarshal.AsImmutableArray(bytes), cancel);
            }
            catch (OperationCanceledException) { throw; }
            catch (NotAnAssemblyException ex) { notAssemblies[i] = new Problem(files[i], ex.Message); }
            catch (BadImageFormatException ex) { problems[i] = new Problem(files[i], ex.Message); }
            catch (IOException ex) { problems[i] = new Problem(files[i], ex.Message); }
            catch (UnauthorizedAccessException ex) { problems[i] = new Problem(files[i], ex.Message); }
        });
        var found = new List<Problem>(problems.OfType<Problem>());
        var graph = Build(read.OfType<AssemblyContents>(), found);
        return new ReadResult(graph, found, [.. notAssemblies.OfType<Problem>()]);
    }

    /// <summary>Puts assemblies' contents together, in the order given.</summary>
    internal static TypeGraph Build(IEnumerable<AssemblyContents> assemblies, List<Problem> problems)
    {
        var infos = new List<AssemblyInfo>();
        var used = new List<AssemblyContents>();
        var names = new Dictionary<string, AssemblyInfo>(StringComparer.Ordinal);
        foreach (var a in assemblies)
        {
            if (names.TryGetValue(a.Info.Name, out var first))
            {
                problems.Add(new Problem(a.Info.Path, $"another assembly named {a.Info.Name} was read already, from {first.Path}; this one is left out"));
                continue;
            }
            if (a.IsReferenceAssembly)
                problems.Add(new Problem(a.Info.Path, "a reference assembly: it has no method bodies, so calls, creations and uses in them are missing"));
            names[a.Info.Name] = a.Info;
            infos.Add(a.Info);
            used.Add(a);
        }

        var types = new List<TypeNode>();
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstId = new int[used.Count];
        for (int ai = 0; ai < used.Count; ai++)
        {
            firstId[ai] = types.Count;
            foreach (var t in used[ai].Types)
            {
                var node = new TypeNode(types.Count, used[ai].Info.Name, t.Namespace, t.Name, t.MetadataName, t.Kind, t.IsPublic);
                byKey[node.Key] = node.Id;
                types.Add(node);
            }
        }

        var edges = new Dictionary<(int, int, RefKind), int>();
        for (int ai = 0; ai < used.Count; ai++)
        {
            var a = used[ai];
            var resolved = new int[a.Targets.Length];
            for (int ti = 0; ti < a.Targets.Length; ti++)
            {
                var target = a.Targets[ti];
                string key = TypeGraph.KeyOf(target.Assembly, target.Namespace, target.MetadataName);
                if (byKey.TryGetValue(key, out int id)) resolved[ti] = id;
                // In an assembly that was read but not defined there (forwarded, or left out as
                // compiler-generated): nothing to point at.
                else if (names.ContainsKey(target.Assembly)) resolved[ti] = -1;
                else
                {
                    id = types.Count;
                    types.Add(new TypeNode(id, target.Assembly, target.Namespace, AssemblyScan.DisplayName(target.MetadataName),
                        target.MetadataName, TypeKind.External, IsPublic: true));
                    byKey[key] = id;
                    resolved[ti] = id;
                }
            }
            foreach (var r in a.References)
            {
                int from = firstId[ai] + r.From, to = resolved[r.Target];
                if (to < 0 || to == from) continue;
                var k = (from, to, r.Kind);
                edges[k] = edges.GetValueOrDefault(k) + r.Count;
            }
        }

        var list = edges.Select(e => new TypeEdge(e.Key.Item1, e.Key.Item2, e.Key.Item3, e.Value)).ToList();
        list.Sort(static (a, b) => a.From != b.From ? a.From.CompareTo(b.From) : a.To != b.To ? a.To.CompareTo(b.To) : a.Kind.CompareTo(b.Kind));
        return new TypeGraph(infos, types, list);
    }
}
