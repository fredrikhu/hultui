namespace HultUI.Diagrams;

/// <summary>A box in a diagram: a type, say, or a namespace drawn collapsed.</summary>
/// <param name="Id">Unique among the view's nodes and containers.</param>
/// <param name="Label">What it is called: rows of unconnected nodes are sorted by it, and the default
/// node element shows it.</param>
/// <param name="Container">The container it sits in, or null for the top level.</param>
public sealed record DiagramNode(string Id, string Label, string? Container = null)
{
    /// <summary>The app's own object for the node, for its node element to read.</summary>
    public object? Data { get; init; }
}

/// <summary>A frame that holds nodes and other containers: a namespace, an assembly.</summary>
/// <param name="Id">Unique among the view's nodes and containers.</param>
/// <param name="Title">Shown at its top by the default title element, and its accessible name.</param>
/// <param name="Parent">The container it sits in, or null for the top level.</param>
public sealed record DiagramContainer(string Id, string Title, string? Parent = null)
{
    /// <summary>The app's own object for the container.</summary>
    public object? Data { get; init; }
}

/// <summary>References from one node to another, summed to what the view shows.</summary>
/// <param name="From">The node the references are in.</param>
/// <param name="To">The node they refer to.</param>
/// <param name="Count">How many references the edge stands for: its width grows with it, and
/// placement follows the heaviest edges.</param>
public sealed record DiagramEdge(string From, string To, int Count = 1)
{
    /// <summary>The app's own value for the edge (the kinds of reference, say), for
    /// <c>EdgeStyle</c> to read.</summary>
    public object? Tag { get; init; }
}

/// <summary>
/// What a diagram shows: its nodes, the containers they sit in, and the edges between nodes. Plain
/// data the app builds; the surface lays it out.
/// </summary>
/// <remarks>
/// Checked when made: ids are unique across nodes and containers, every container named exists, a
/// container is not inside itself, and every edge joins two nodes of the view. An edge from a node to
/// itself is left out, and two edges between the same nodes become one, their counts added.
/// A view equal to the one shown (<see cref="SameShape"/>) keeps its layout when the surface is built
/// again with it.
/// </remarks>
public sealed class DiagramView
{
    private readonly Dictionary<string, int> _nodeIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _containerIndex = new(StringComparer.Ordinal);

    public DiagramView(IEnumerable<DiagramNode> nodes, IEnumerable<DiagramContainer>? containers = null,
        IEnumerable<DiagramEdge>? edges = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        Containers = containers?.ToArray() ?? [];
        for (int i = 0; i < Containers.Count; i++)
            if (!_containerIndex.TryAdd(Containers[i].Id, i))
                throw new ArgumentException($"Two containers have the id \"{Containers[i].Id}\".", nameof(containers));

        Nodes = nodes.ToArray();
        for (int i = 0; i < Nodes.Count; i++)
        {
            var n = Nodes[i];
            if (_containerIndex.ContainsKey(n.Id) || !_nodeIndex.TryAdd(n.Id, i))
                throw new ArgumentException($"Two items have the id \"{n.Id}\".", nameof(nodes));
            if (n.Container is { } c && !_containerIndex.ContainsKey(c))
                throw new ArgumentException($"Node \"{n.Id}\" is in container \"{c}\", which the view does not have.", nameof(nodes));
        }

        foreach (var c in Containers)
        {
            int steps = 0;
            for (string? p = c.Parent; p is not null; p = Containers[_containerIndex[p]].Parent)
            {
                if (!_containerIndex.ContainsKey(p))
                    throw new ArgumentException($"Container \"{c.Id}\" is in container \"{p}\", which the view does not have.", nameof(containers));
                if (p == c.Id || ++steps > Containers.Count)
                    throw new ArgumentException($"Container \"{c.Id}\" is inside itself.", nameof(containers));
            }
        }

        var merged = new List<DiagramEdge>();
        var at = new Dictionary<(string, string), int>();
        foreach (var e in edges ?? [])
        {
            if (!_nodeIndex.ContainsKey(e.From) || !_nodeIndex.ContainsKey(e.To))
                throw new ArgumentException($"Edge {e.From} → {e.To} joins a node the view does not have.", nameof(edges));
            if (e.From == e.To) continue;
            if (at.TryGetValue((e.From, e.To), out int k))
                merged[k] = merged[k] with { Count = merged[k].Count + e.Count };
            else
            {
                at[(e.From, e.To)] = merged.Count;
                merged.Add(e);
            }
        }
        Edges = merged;
    }

    /// <summary>An empty view.</summary>
    public static DiagramView Empty { get; } = new([]);

    public IReadOnlyList<DiagramNode> Nodes { get; }

    public IReadOnlyList<DiagramContainer> Containers { get; }

    public IReadOnlyList<DiagramEdge> Edges { get; }

    public DiagramNode? Node(string id) => _nodeIndex.TryGetValue(id, out int i) ? Nodes[i] : null;

    public DiagramContainer? Container(string id) => _containerIndex.TryGetValue(id, out int i) ? Containers[i] : null;

    internal int NodeIndex(string id) => _nodeIndex[id];

    internal int ContainerIndex(string id) => _containerIndex[id];

    internal bool HasNode(string id) => _nodeIndex.ContainsKey(id);

    /// <summary>Whether <paramref name="other"/> has the same nodes, containers and edges, in the
    /// same order: then a layout made for one fits the other. <see cref="DiagramNode.Data"/>,
    /// <see cref="DiagramContainer.Data"/> and <see cref="DiagramEdge.Tag"/> are compared too
    /// (with Equals); a label or title that changed may change a size, which the surface measures
    /// anyway.</summary>
    public bool SameShape(DiagramView? other) =>
        other is not null && (ReferenceEquals(this, other) ||
            (Nodes.SequenceEqual(other.Nodes) && Containers.SequenceEqual(other.Containers) && Edges.SequenceEqual(other.Edges)));

    public override string ToString() => $"{Nodes.Count} nodes, {Containers.Count} containers, {Edges.Count} edges";
}
