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
    /// <summary>In a drill-down view, the rest of what lies outside in one frame, summed.</summary>
    Others,
}

/// <summary>A node of a view: a type, or a collapsed container, or an external assembly.</summary>
/// <param name="Container">The container it is drawn in, or null for the top level.</param>
/// <param name="FullName">The type's, namespace's or assembly's whole name, for a tooltip.</param>
/// <param name="TypeCount">How many types it stands for.</param>
/// <param name="Type">The type, for a type node.</param>
/// <param name="OutsideOf">In a drill-down view, for a node outside the container drilled into
/// (drawn for its references to what is inside), that container's id.</param>
public sealed record ViewNode(string Id, string Label, string? Container, ViewItemKind Kind, string FullName, int TypeCount, TypeNode? Type,
    string? OutsideOf = null)
{
    /// <summary>Whether it lies outside the container a drill-down view is drilled into.</summary>
    public bool Outside => OutsideOf is not null;
}

/// <summary>A container of a view: an assembly or a namespace.</summary>
/// <param name="Around">In a drill-down view, the container drilled into or one around it: drawn
/// open whatever the settings say, and not to be collapsed or drilled into from there.</param>
public sealed record ViewContainer(string Id, string Title, string? Parent, ViewItemKind Kind, string FullName, bool Around = false);

/// <summary>References between two nodes, summed: how many, and every kind among them.</summary>
public sealed record ViewEdge(string From, string To, int Count, RefKind Kinds);

/// <summary>
/// One picture of a type graph (plan 23 §1.1): the types and collapsed containers left after the
/// settings, in their containers, with the references between them summed to what is drawn. Plain
/// data, ordered by id, so building it again from the same graph and settings gives an equal
/// view; the app turns it into a diagram.
/// </summary>
/// <remarks>
/// <para><b>Drilled into a container</b> (DIAGRAMS.md §11, decision 4), a view shows that
/// container's contents as the settings have them, inside the frames of the containers around it.
/// What lies outside is folded as far as it can be while staying apart from the drilled
/// container: in a frame around it, each namespace beside the way in is one node, and a type
/// directly in that frame is itself; another assembly is one node. Those outside nodes are drawn
/// only when they reference something inside or are referenced by it, and only those edges are
/// drawn: the picture is the container and what it touches. The <see cref="MaxOutside"/> with the
/// most references are drawn; the rest in each frame are summed into one node.</para>
/// </remarks>
public sealed class LatticeView
{
    /// <summary>How many nodes outside a drilled container are drawn on their own. A solution's
    /// core assembly is used by nearly every other: a hundred neighbours would leave the container
    /// itself a speck in the middle of them.</summary>
    public const int MaxOutside = 12;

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

    /// <summary>The container this view is drilled into, when it was asked for one and there is
    /// something in it to show; null otherwise.</summary>
    public string? Drilled { get; private init; }

    /// <summary>
    /// The view of <paramref name="graph"/> under <paramref name="settings"/>; drilled into
    /// container <paramref name="drill"/> (an assembly's or a namespace's id) when it is given.
    /// The drilled container and the ones around it are drawn open whatever
    /// <see cref="ViewSettings.Collapsed"/> says of them.
    /// </summary>
    public static LatticeView Build(TypeGraph graph, ViewSettings settings, string? drill = null)
    {
        var containers = new Dictionary<string, ViewContainer>(StringComparer.Ordinal);
        var nodes = new Dictionary<string, (ViewNode Node, int Count)>(StringComparer.Ordinal);
        var nodeOfType = new Dictionary<int, string>();

        // Each type's home: its assembly, or the marked namespace nearest around it.
        var homes = new List<(TypeNode Type, ViewContainer Home)>();
        var byAssembly = graph.Types.Where(t => !t.IsExternal).GroupBy(t => t.Assembly, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var asm in graph.Assemblies)
        {
            string asmId = ViewIds.Assembly(asm.Name);
            if (settings.Excluded.Contains(asmId) || !byAssembly.TryGetValue(asm.Name, out var types)) continue;
            bool Marked(string ns) => settings.Containers.Contains(ViewIds.Namespace(asm.Name, ns));
            var asmContainer = new ViewContainer(asmId, asm.Name, null, ViewItemKind.Assembly, asm.Name);
            containers[asmId] = asmContainer;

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
                homes.Add((t, ContainerOf(t.Namespace)));
            }
        }

        // The drilled container and the ones around it.
        var around = new HashSet<string>(StringComparer.Ordinal);
        if (drill is not null && containers.TryGetValue(drill, out var drilled))
            for (var c = drilled; ; c = containers[c.Parent!])
            {
                around.Add(c.Id);
                if (c.Parent is null) break;
            }
        bool drilling = drill is not null;

        void Count(ViewNode node, TypeNode t)
        {
            int count = nodes.TryGetValue(node.Id, out var had) ? had.Count + 1 : 1;
            nodes[node.Id] = (count == 1 ? node : node with { TypeCount = count }, count);
            nodeOfType[t.Id] = node.Id;
        }

        foreach (var (t, home) in homes)
        {
            // Up from its home: the outermost collapsed container stands for it; drilled, the way
            // up stops at the drilled container (inside) or at a container around it (outside).
            ViewContainer? collapsed = null, below = null, met = null;
            bool inside = !drilling;
            for (ViewContainer c = home, prev = null!; ; prev = c, c = containers[c.Parent!])
            {
                if (drilling && c.Id == drill)
                {
                    inside = true;
                    break;
                }
                if (around.Contains(c.Id))
                {
                    (met, below) = (c, prev);
                    break;
                }
                if (settings.Collapsed.Contains(c.Id)) collapsed = c;
                if (c.Parent is null) break;
            }

            if (inside)
            {
                Count(collapsed is null
                    ? new ViewNode(ViewIds.Type(t), t.Name, home.Id, ViewItemKind.Type, t.FullName, 1, t)
                    : new ViewNode(collapsed.Id, collapsed.Title, collapsed.Parent, collapsed.Kind, collapsed.FullName, 1, null), t);
                continue;
            }
            // Outside: the namespace beside the way in, the type itself in a frame around it, or
            // another assembly whole.
            if (met is not null && below is null)
                Count(new ViewNode(ViewIds.Type(t), t.Name, met.Id, ViewItemKind.Type, t.FullName, 1, t, OutsideOf: drill), t);
            else if (met is not null)
                Count(new ViewNode(below!.Id, below.Title, below.Parent, below.Kind, below.FullName, 1, null, OutsideOf: drill), t);
            else
            {
                var asm = containers[ViewIds.Assembly(t.Assembly)];
                Count(new ViewNode(asm.Id, asm.Title, null, ViewItemKind.Assembly, asm.FullName, 1, null, OutsideOf: drill), t);
            }
        }

        if (settings.ShowExternal)
            foreach (var t in graph.Types)
            {
                if (!t.IsExternal) continue;
                string id = ViewIds.External(t.Assembly);
                if (settings.Excluded.Contains(id)) continue;
                Count(new ViewNode(id, t.Assembly, null, ViewItemKind.External, t.Assembly, 1, null, OutsideOf: drill), t);
            }

        var edges = new Dictionary<(string, string), (int Count, RefKind Kinds)>();
        foreach (var e in graph.Edges)
        {
            if ((e.Kind & settings.Kinds) == 0) continue;
            if (!nodeOfType.TryGetValue(e.From, out var a) || !nodeOfType.TryGetValue(e.To, out var b) || a == b) continue;
            // Drilled, the picture is what is inside and what it touches: not what lies outside among itself.
            if (drilling && nodes[a].Node.Outside && nodes[b].Node.Outside) continue;
            var had = edges.GetValueOrDefault((a, b));
            edges[(a, b)] = (had.Count + e.Count, had.Kinds | e.Kind);
        }

        if (drilling)
        {
            // An outside node with nothing to say about the inside is not drawn; of the rest, the
            // ones with the most references to and from it are, and the others in each frame
            // are summed into one node.
            var weight = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var ((a, b), (count, _)) in edges)
            {
                if (nodes[a].Node.Outside) weight[a] = weight.GetValueOrDefault(a) + count;
                if (nodes[b].Node.Outside) weight[b] = weight.GetValueOrDefault(b) + count;
            }
            foreach (var (id, (node, _)) in nodes.ToList())
                if (node.Outside && !weight.ContainsKey(id)) nodes.Remove(id);

            var folded = new Dictionary<string, string>(StringComparer.Ordinal);
            var rest = weight.OrderByDescending(w => w.Value).ThenBy(w => w.Key, StringComparer.Ordinal).Skip(MaxOutside)
                .Select(w => nodes[w.Key].Node);
            foreach (var group in rest.GroupBy(n => n.Container))
            {
                var members = group.ToList();
                string id = ViewIds.Others(group.Key);
                int types = members.Sum(m => m.TypeCount);
                string what = members.All(m => m.Kind == ViewItemKind.Assembly) ? " assemblies"
                    : members.All(m => m.Kind == ViewItemKind.Namespace) ? " namespaces"
                    : members.All(m => m.Kind == ViewItemKind.Type) ? " types"
                    : "";
                string names = string.Join(", ", members.Take(8).Select(m => m.FullName))
                    + (members.Count > 8 ? $" and {members.Count - 8} more" : "");
                nodes[id] = (new ViewNode(id, $"{members.Count} more{what}", group.Key, ViewItemKind.Others, names, types, null, OutsideOf: drill), types);
                foreach (var m in members)
                {
                    nodes.Remove(m.Id);
                    folded[m.Id] = id;
                }
            }
            if (folded.Count > 0)
            {
                var summed = new Dictionary<(string, string), (int Count, RefKind Kinds)>();
                foreach (var ((a, b), (count, kinds)) in edges)
                {
                    var key = (folded.GetValueOrDefault(a, a), folded.GetValueOrDefault(b, b));
                    var had = summed.GetValueOrDefault(key);
                    summed[key] = (had.Count + count, had.Kinds | kinds);
                }
                edges = summed;
            }
            foreach (var (type, id) in nodeOfType.ToList())
                if (folded.TryGetValue(id, out var into)) nodeOfType[type] = into;
                else if (!nodes.ContainsKey(id)) nodeOfType.Remove(type);
        }

        // Only the containers something is drawn in, and the ones around those; not the collapsed.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (n, _) in nodes.Values)
            for (var c = n.Container; c is not null && used.Add(c); c = containers[c].Parent) { }
        bool shown = drill is not null && nodes.Values.Any(n => !n.Node.Outside);

        int Depth(ViewContainer c)
        {
            int d = 0;
            for (var p = c.Parent; p is not null; p = containers[p].Parent) d++;
            return d;
        }
        return new LatticeView(
            nodes.Values.Select(n => n.Node).OrderBy(n => n.Id, StringComparer.Ordinal).ToList(),
            containers.Values.Where(c => used.Contains(c.Id)).OrderBy(Depth).ThenBy(c => c.Id, StringComparer.Ordinal)
                .Select(c => around.Contains(c.Id) ? c with { Around = true } : c).ToList(),
            edges.OrderBy(e => e.Key.Item1, StringComparer.Ordinal).ThenBy(e => e.Key.Item2, StringComparer.Ordinal)
                .Select(e => new ViewEdge(e.Key.Item1, e.Key.Item2, e.Value.Count, e.Value.Kinds)).ToList())
        {
            NodeOfType = nodeOfType,
            Drilled = shown ? drill : null,
        };
    }
}
