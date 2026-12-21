namespace Lattice.Core.Views;

/// <summary>What a node of a view stands for.</summary>
public enum ViewItemKind
{
    Type,
    /// <summary>A collapsed namespace.</summary>
    Namespace,
    /// <summary>A collapsed assembly.</summary>
    Assembly,
    /// <summary>The types used from an assembly that was not read.</summary>
    External,
}

/// <summary>A node of a view: a type, or a collapsed container, or an external assembly.</summary>
/// <param name="Container">The container it is drawn in, or null for the top level.</param>
/// <param name="FullName">The type's, namespace's or assembly's whole name, for a tooltip.</param>
/// <param name="TypeCount">How many types it stands for.</param>
/// <param name="Type">The type, for a type node.</param>
public sealed record ViewNode(string Id, string Label, string? Container, ViewItemKind Kind, string FullName, int TypeCount, TypeNode? Type);

/// <summary>A container of a view: an assembly or a namespace.</summary>
public sealed record ViewContainer(string Id, string Title, string? Parent, ViewItemKind Kind, string FullName);

/// <summary>References between two nodes, summed: how many, and every kind among them.</summary>
public sealed record ViewEdge(string From, string To, int Count, RefKind Kinds);

/// <summary>
/// One picture of a type graph (plan 23 §1.1): the types and collapsed containers left after the
/// settings, in their containers, with the references between them summed to what is drawn. Plain
/// data, ordered by id, so building it again from the same graph and settings gives an equal
/// view; the app turns it into a diagram.
/// </summary>
public sealed class LatticeView
{
    private LatticeView(IReadOnlyList<ViewNode> nodes, IReadOnlyList<ViewContainer> containers, IReadOnlyList<ViewEdge> edges)
    {
        Nodes = nodes;
        Containers = containers;
        Edges = edges;
    }

    public IReadOnlyList<ViewNode> Nodes { get; }

    /// <summary>Outer containers before the ones inside them.</summary>
    public IReadOnlyList<ViewContainer> Containers { get; }

    public IReadOnlyList<ViewEdge> Edges { get; }

    /// <summary>The node each type was folded into, for the types that are shown.</summary>
    public IReadOnlyDictionary<int, string> NodeOfType { get; private init; } = new Dictionary<int, string>();

    public static LatticeView Build(TypeGraph graph, ViewSettings settings)
    {
        var containers = new Dictionary<string, ViewContainer>(StringComparer.Ordinal);
        var nodes = new Dictionary<string, (ViewNode Node, int Count)>(StringComparer.Ordinal);
        var nodeOfType = new Dictionary<int, string>();

        // Each assembly's containers: itself, and its marked namespaces.
        var byAssembly = graph.Types.Where(t => !t.IsExternal).GroupBy(t => t.Assembly, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var asm in graph.Assemblies)
        {
            string asmId = ViewIds.Assembly(asm.Name);
            if (settings.Excluded.Contains(asmId) || !byAssembly.TryGetValue(asm.Name, out var types)) continue;
            bool Marked(string ns) => settings.Containers.Contains(ViewIds.Namespace(asm.Name, ns));
            var asmContainer = new ViewContainer(asmId, asm.Name, null, ViewItemKind.Assembly, asm.Name);

            // A container for each marked namespace, and its parent.
            ViewContainer ContainerOf(string ns)
            {
                string? marked = Namespaces.IsContainer(asm.Name, ns) && Marked(ns) ? ns : Namespaces.Parent(asm.Name, ns, Marked);
                if (marked is null) return asmContainer;
                string id = ViewIds.Namespace(asm.Name, marked);
                if (containers.TryGetValue(id, out var c)) return c;
                var parent = ContainerOf(Namespaces.Parent(asm.Name, marked, Marked) ?? "");
                c = new ViewContainer(id, Namespaces.Title(marked, parent.FullName), parent.Id, ViewItemKind.Namespace, marked);
                containers[id] = c;
                return c;
            }

            foreach (var t in types)
            {
                if (settings.Excluded.Contains(ViewIds.Type(t)) || settings.Excluded.Contains(ViewIds.Namespace(asm.Name, t.Namespace))) continue;
                var home = ContainerOf(t.Namespace);
                // The outermost collapsed container on the way up stands for the type.
                ViewContainer? collapsed = null;
                for (var c = home; ; c = containers.TryGetValue(c.Parent!, out var up) ? up : asmContainer)
                {
                    if (settings.Collapsed.Contains(c.Id)) collapsed = c;
                    if (c.Parent is null) break;
                }
                string nodeId;
                if (collapsed is null)
                {
                    nodeId = ViewIds.Type(t);
                    nodes[nodeId] = (new ViewNode(nodeId, t.Name, home.Id, ViewItemKind.Type, t.FullName, 1, t), 1);
                }
                else
                {
                    nodeId = collapsed.Id;
                    int count = nodes.TryGetValue(nodeId, out var had) ? had.Count + 1 : 1;
                    nodes[nodeId] = (new ViewNode(nodeId, collapsed.Title, collapsed.Parent, collapsed.Kind, collapsed.FullName, count, null), count);
                }
                nodeOfType[t.Id] = nodeId;
            }
            containers.TryAdd(asmId, asmContainer);
        }

        if (settings.ShowExternal)
            foreach (var t in graph.Types)
            {
                if (!t.IsExternal) continue;
                string id = ViewIds.External(t.Assembly);
                if (settings.Excluded.Contains(id)) continue;
                int count = nodes.TryGetValue(id, out var had) ? had.Count + 1 : 1;
                nodes[id] = (new ViewNode(id, t.Assembly, null, ViewItemKind.External, t.Assembly, count, null), count);
                nodeOfType[t.Id] = id;
            }

        // Only the containers something is drawn in, and the ones around those; not the collapsed.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (n, _) in nodes.Values)
            for (var c = n.Container; c is not null && used.Add(c); c = containers[c].Parent) { }

        var edges = new Dictionary<(string, string), (int Count, RefKind Kinds)>();
        foreach (var e in graph.Edges)
        {
            if ((e.Kind & settings.Kinds) == 0) continue;
            if (!nodeOfType.TryGetValue(e.From, out var a) || !nodeOfType.TryGetValue(e.To, out var b) || a == b) continue;
            var had = edges.GetValueOrDefault((a, b));
            edges[(a, b)] = (had.Count + e.Count, had.Kinds | e.Kind);
        }

        int Depth(ViewContainer c)
        {
            int d = 0;
            for (var p = c.Parent; p is not null; p = containers[p].Parent) d++;
            return d;
        }
        return new LatticeView(
            nodes.Values.Select(n => n.Node).OrderBy(n => n.Id, StringComparer.Ordinal).ToList(),
            containers.Values.Where(c => used.Contains(c.Id)).OrderBy(Depth).ThenBy(c => c.Id, StringComparer.Ordinal).ToList(),
            edges.OrderBy(e => e.Key.Item1, StringComparer.Ordinal).ThenBy(e => e.Key.Item2, StringComparer.Ordinal)
                .Select(e => new ViewEdge(e.Key.Item1, e.Key.Item2, e.Value.Count, e.Value.Kinds)).ToList())
        {
            NodeOfType = nodeOfType,
        };
    }
}
