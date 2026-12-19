namespace ArchGraph;

sealed record Leaf(string Id, string Label, string? Cluster);
sealed record ClusterDef(string Id, string Label, string? Parent);

/// <summary>What one Lattice screen would show: leaves, nested containers, summed edges.</summary>
sealed class View(string name)
{
    public string Name { get; } = name;
    public readonly Dictionary<string, Leaf> Leaves = new();
    public readonly Dictionary<string, ClusterDef> Clusters = new();
    public readonly Dictionary<(string From, string To), int> Edges = new();
    /// <summary>The kinds of reference summed into each edge (filters and the layout comparison use them).</summary>
    public readonly Dictionary<(string From, string To), RefKind> EdgeKinds = new();

    public override string ToString() =>
        $"{Name}: {Leaves.Count} leaves, {Clusters.Count} containers (depth {Depth()}), {Edges.Count} edges ({Edges.Values.Sum()} references)";

    int Depth()
    {
        int max = 0;
        foreach (var c in Clusters.Values)
        {
            int d = 1;
            for (var p = c.Parent; p is not null; p = Clusters[p].Parent) d++;
            max = Math.Max(max, d);
        }
        return max;
    }

    /// <summary>
    /// Builds a view from a type graph. <paramref name="place"/> maps a type to the leaf it is drawn
    /// as and that leaf's container path (outermost first), or null to leave it out.
    /// </summary>
    public static View Build(string name, TypeGraph graph, Func<TypeNode, (string Leaf, string Label, (string Id, string Label)[] Path)?> place)
    {
        var view = new View(name);
        var leafOf = new Dictionary<string, string>();
        foreach (var t in graph.Types.Values)
        {
            if (place(t) is not { } p) continue;
            leafOf[t.Key] = p.Leaf;
            string? parent = null;
            foreach (var (id, label) in p.Path)
            {
                view.Clusters.TryAdd(id, new ClusterDef(id, label, parent));
                parent = id;
            }
            view.Leaves.TryAdd(p.Leaf, new Leaf(p.Leaf, p.Label, parent));
        }
        foreach (var ((from, to), e) in graph.Edges)
        {
            if (!leafOf.TryGetValue(from, out var a) || !leafOf.TryGetValue(to, out var b) || a == b) continue;
            view.Edges.TryGetValue((a, b), out var n);
            view.Edges[(a, b)] = n + e.Count;
            view.EdgeKinds.TryGetValue((a, b), out var k);
            view.EdgeKinds[(a, b)] = k | e.Kinds;
        }
        // A leaf no edge touches is still drawn in Lattice; keep them, the layout must cope.
        return view;
    }

    /// <summary>The same leaves and containers, only the edges <paramref name="keep"/> accepts.</summary>
    public View Filter(string name, Func<RefKind, int, bool> keep)
    {
        var v = new View(name);
        foreach (var (id, c) in Clusters) v.Clusters[id] = c;
        foreach (var (id, l) in Leaves) v.Leaves[id] = l;
        foreach (var (key, count) in Edges)
        {
            var kinds = EdgeKinds.GetValueOrDefault(key);
            if (!keep(kinds, count)) continue;
            v.Edges[key] = count;
            v.EdgeKinds[key] = kinds;
        }
        return v;
    }

    /// <summary>Container path for a namespace below an assembly: HultUI.Core.Layout → [HultUI.Core, Layout].</summary>
    public static (string Id, string Label)[] NamespacePath(string assembly, string ns, int maxDepth = int.MaxValue)
    {
        var path = new List<(string, string)> { ("asm:" + assembly, assembly) };
        var rest = ns.StartsWith(assembly, StringComparison.Ordinal) ? ns[assembly.Length..].TrimStart('.') : ns;
        if (rest.Length == 0) return [.. path];
        var parts = rest.Split('.');
        var id = "asm:" + assembly;
        for (int i = 0; i < parts.Length && i < maxDepth; i++)
        {
            id += "." + parts[i];
            path.Add(("ns:" + id, parts[i]));
        }
        return [.. path];
    }
}
