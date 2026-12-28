using HultUI.Core.Primitives;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Layout.Layered;
using Microsoft.Msagl.Miscellaneous;
using MsaglPoint = Microsoft.Msagl.Core.Geometry.Point;

namespace HultUI.Diagrams.Layout;

/// <summary>
/// The surface's own placement (DIAGRAMS.md §4): bottom-up through the containers, the items of
/// each (its nodes, and its child containers as fixed boxes) that the skeleton's edges join are
/// laid out by MSAGL's layered layout, callers above what they call, and the items no such edge
/// touches are packed in rows below them, by name. A container is as big as what it holds, plus its
/// title and padding.
/// </summary>
/// <remarks>
/// Why not MSAGL for the whole view: it put a namespace's unconnected types in one long layer
/// (3,000 px for 60 nodes), and a re-layout after one change moved every node by hundreds of pixels
/// (spikes/ArchGraph/README.md). Laying each container out on its own keeps the others where they
/// are, and the rows keep the unconnected ones in a block.
/// </remarks>
public sealed partial class LayeredPlacement : IDiagramPlacement
{
    /// <summary>Between items side by side.</summary>
    public float Gap { get; init; } = 16;

    /// <summary>Between the layers of the layered part, and between it and the rows below.</summary>
    public float LayerGap { get; init; } = 40;

    /// <summary>Between the rows of unconnected items.</summary>
    public float RowGap { get; init; } = 12;

    /// <summary>Inside a container's frame, on every side.</summary>
    public float Padding { get; init; } = 12;

    /// <summary>Between a container's title and what it holds.</summary>
    public float TitleGap { get; init; } = 8;

    /// <summary>The narrowest a container is, even empty.</summary>
    public float MinContainerWidth { get; init; } = 80;

    /// <summary>How many of its heaviest outgoing edges a node's placement follows, after the
    /// transitive reduction (<see cref="Skeleton"/>); 0 follows all of the reduction.</summary>
    public int Strongest { get; init; } = 2;

    /// <summary>The width over height a block aims for: rows wrap at about this shape.</summary>
    public float Aspect { get; init; } = 1.6f;

    public DiagramLayout Place(DiagramView view, DiagramSizes sizes)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(sizes);
        return new Run(this, view, sizes).Place();
    }

    /// <summary>The view's edges by node index.</summary>
    private static (int From, int To, int Count)[] Numbered(DiagramView view)
    {
        var edges = new (int From, int To, int Count)[view.Edges.Count];
        for (int e = 0; e < edges.Length; e++)
            edges[e] = (view.NodeIndex(view.Edges[e].From), view.NodeIndex(view.Edges[e].To), view.Edges[e].Count);
        return edges;
    }

    /// <summary>
    /// The edges one level is laid out by. Between nodes, the skeleton's as they are. Where
    /// containers sit side by side, the edges summed into them get a skeleton of their own
    /// (<see cref="Skeleton"/>): the perf suite's twelve namespaces had 58 between them, all in
    /// cycles, which took MSAGL 40–60 ms and 31 MB to lay out; the 24 left take 2–4 ms and 4 MB.
    /// </summary>
    /// <param name="weights">The level's edges between items, with the references each sums.</param>
    /// <param name="nodes">Items below this are nodes, the rest containers.</param>
    internal static HashSet<(int, int)> Thinned(IReadOnlyDictionary<(int, int), int> weights, int nodes, int strongest)
    {
        bool containers = false;
        foreach (var (a, b) in weights.Keys) containers |= a >= nodes || b >= nodes;
        if (!containers) return [.. weights.Keys];
        var items = new Dictionary<int, int>();
        int Index(int item) => items.TryGetValue(item, out int i) ? i : items[item] = items.Count;
        var pairs = weights.Keys.ToList();
        var numbered = pairs.Select(e => (Index(e.Item1), Index(e.Item2), weights[e])).ToArray();
        var keep = Skeleton.Of(items.Count, numbered, strongest);
        var kept = new HashSet<(int, int)>();
        for (int e = 0; e < pairs.Count; e++)
            if (keep[e]) kept.Add(pairs[e]);
        return kept;
    }

    /// <summary>One placement. Items are numbered: nodes 0..n-1, containers n..n+m-1.</summary>
    private sealed class Run
    {
        private const int Root = -1;
        private readonly LayeredPlacement _p;
        private readonly DiagramView _view;
        private readonly DiagramSizes _sizes;
        private readonly int _n;
        private readonly int[] _parent;            // the container item an item sits in, or Root
        private readonly List<int>[] _children;    // by container index, then Root at the end
        private readonly HashSet<(int, int)>?[] _lifted;
        private readonly float[] _w, _h, _x, _y;   // size, and place relative to the parent's content
        private readonly float[] _contentTop;      // containers: where the content starts below the frame's top
        private readonly bool[] _skeleton;

        public Run(LayeredPlacement p, DiagramView view, DiagramSizes sizes)
        {
            _p = p;
            _view = view;
            _sizes = sizes;
            _n = view.Nodes.Count;
            int m = view.Containers.Count, items = _n + m;
            _parent = new int[items];
            _children = new List<int>[m + 1];
            for (int i = 0; i <= m; i++) _children[i] = [];
            _lifted = new HashSet<(int, int)>?[m + 1];
            _w = new float[items];
            _h = new float[items];
            _x = new float[items];
            _y = new float[items];
            _contentTop = new float[items];

            for (int c = 0; c < m; c++)
            {
                var parent = view.Containers[c].Parent;
                _parent[_n + c] = parent is null ? Root : _n + view.ContainerIndex(parent);
                Kids(_parent[_n + c]).Add(_n + c);
            }
            for (int i = 0; i < _n; i++)
            {
                var c = view.Nodes[i].Container;
                _parent[i] = c is null ? Root : _n + view.ContainerIndex(c);
                Kids(_parent[i]).Add(i);
            }

            var edges = Numbered(view);
            _skeleton = Skeleton.Of(_n, edges, p.Strongest);

            // Each skeleton edge joins two items at one level: in the lowest container holding both
            // ends, the items each end is in there, weighed by the references it sums.
            var weights = new Dictionary<(int, int), int>[m + 1];
            for (int e = 0; e < edges.Length; e++)
            {
                if (!_skeleton[e]) continue;
                var (a, b) = Lift(edges[e].From, edges[e].To);
                if (a == b) continue;
                var w = weights[Slot(_parent[a])] ??= [];
                w[(a, b)] = w.GetValueOrDefault((a, b)) + edges[e].Count;
            }
            for (int slot = 0; slot <= m; slot++)
                if (weights[slot] is { } w) _lifted[slot] = Thinned(w, _n, p.Strongest);
        }

        private int Slot(int container) => container == Root ? _children.Length - 1 : container - _n;

        private List<int> Kids(int container) => _children[Slot(container)];

        private string Label(int item) => item < _n ? _view.Nodes[item].Label : _view.Containers[item - _n].Title;

        /// <summary>The two items, side by side in one container, that nodes <paramref name="a"/> and
        /// <paramref name="b"/> are drawn in.</summary>
        private (int, int) Lift(int a, int b)
        {
            var above = new HashSet<int>();
            for (int x = a; x != Root; x = _parent[x]) above.Add(_parent[x]);
            // The lowest container over b that is over a too.
            int lca = Root, under = b;
            for (int x = b; x != Root; x = _parent[x])
            {
                if (above.Contains(_parent[x])) { lca = _parent[x]; under = x; break; }
            }
            int over = a;
            while (_parent[over] != lca) over = _parent[over];
            return (over, under);
        }

        public DiagramLayout Place()
        {
            var (w, h) = PlaceIn(Root);
            var nodes = new Dictionary<string, Rect>(_n, StringComparer.Ordinal);
            var containers = new Dictionary<string, Rect>(_view.Containers.Count, StringComparer.Ordinal);
            var titles = new Dictionary<string, Rect>(_view.Containers.Count, StringComparer.Ordinal);
            Absolute(Root, 0, 0, nodes, containers, titles);
            return new DiagramLayout(nodes, containers, titles, new Size(MathF.Ceiling(w), MathF.Ceiling(h)), _skeleton);
        }

        private void Absolute(int container, float ox, float oy, Dictionary<string, Rect> nodes, Dictionary<string, Rect> containers,
            Dictionary<string, Rect> titles)
        {
            foreach (int item in Kids(container))
            {
                float x = ox + _x[item], y = oy + _y[item];
                if (item < _n)
                {
                    nodes[_view.Nodes[item].Id] = new Rect(x, y, _w[item], _h[item]);
                    continue;
                }
                string id = _view.Containers[item - _n].Id;
                containers[id] = new Rect(x, y, _w[item], _h[item]);
                var title = _sizes.Title(id);
                titles[id] = new Rect(x + _p.Padding, y + _p.Padding, MathF.Min(MathF.Ceiling(title.Width), _w[item] - 2 * _p.Padding),
                    MathF.Ceiling(title.Height));
                Absolute(item, x + _p.Padding, y + _contentTop[item], nodes, containers, titles);
            }
        }

        /// <summary>Places what <paramref name="container"/> holds, relative to its content's top
        /// left, and gives back the content's size.</summary>
        private (float W, float H) PlaceIn(int container)
        {
            var items = Kids(container);
            foreach (int item in items)
            {
                if (item < _n)
                {
                    var s = _sizes.Node(_view.Nodes[item].Id);
                    _w[item] = MathF.Ceiling(s.Width);
                    _h[item] = MathF.Ceiling(s.Height);
                    continue;
                }
                var (cw, ch) = PlaceIn(item);
                var title = _sizes.Title(_view.Containers[item - _n].Id);
                float top = _p.Padding + MathF.Ceiling(title.Height) + (title.Height > 0 && ch > 0 ? _p.TitleGap : 0);
                _contentTop[item] = top;
                _w[item] = MathF.Max(_p.MinContainerWidth, MathF.Max(cw, MathF.Ceiling(title.Width)) + 2 * _p.Padding);
                _h[item] = top + ch + _p.Padding;
                // A content narrower than its title sits in the middle.
                if (cw < _w[item] - 2 * _p.Padding)
                {
                    float shift = (_w[item] - 2 * _p.Padding - cw) / 2;
                    foreach (int kid in Kids(item)) _x[kid] += shift;
                }
            }
            if (items.Count == 0) return (0, 0);

            var byLabel = items.OrderBy(Label, StringComparer.OrdinalIgnoreCase).ThenBy(Label, StringComparer.Ordinal).ToList();
            var lifted = _lifted[Slot(container)];
            var joined = new HashSet<int>();
            if (lifted is not null)
                foreach (var (a, b) in lifted) { joined.Add(a); joined.Add(b); }
            var connected = byLabel.Where(joined.Contains).ToList();
            var loose = byLabel.Where(i => !joined.Contains(i)).ToList();

            float blockW = 0, blockH = 0;
            var blockX = new Dictionary<int, float>();
            var blockY = new Dictionary<int, float>();
            if (connected.Count > 0) (blockW, blockH) = Layered(connected, lifted!, blockX, blockY);

            float area = 0, widest = 0;
            foreach (int i in loose)
            {
                area += (_w[i] + _p.Gap) * (_h[i] + _p.RowGap);
                widest = MathF.Max(widest, _w[i]);
            }
            float maxW = MathF.Max(blockW, MathF.Max(widest, MathF.Sqrt(area * _p.Aspect)));
            var rows = Wrap(loose, maxW);
            float width = blockW;
            foreach (var row in rows) width = MathF.Max(width, RowWidth(row));

            foreach (int i in connected)
            {
                _x[i] = MathF.Round((width - blockW) / 2 + blockX[i]);
                _y[i] = MathF.Round(blockY[i]);
            }
            float y = connected.Count > 0 && rows.Count > 0 ? blockH + _p.LayerGap : blockH;
            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                float x = (width - RowWidth(row)) / 2, h = 0;
                foreach (int i in row)
                {
                    _x[i] = MathF.Round(x);
                    _y[i] = MathF.Round(y);
                    x += _w[i] + _p.Gap;
                    h = MathF.Max(h, _h[i]);
                }
                y += h + (r < rows.Count - 1 ? _p.RowGap : 0);
            }
            return (width, y);
        }

        private float RowWidth(List<int> row)
        {
            float w = 0;
            foreach (int i in row) w += _w[i];
            return w + _p.Gap * (row.Count - 1);
        }

        private List<List<int>> Wrap(List<int> items, float maxW)
        {
            var rows = new List<List<int>>();
            var row = new List<int>();
            float w = 0;
            foreach (int i in items)
            {
                if (row.Count > 0 && w + _p.Gap + _w[i] > maxW)
                {
                    rows.Add(row);
                    row = [];
                    w = 0;
                }
                w += (row.Count > 0 ? _p.Gap : 0) + _w[i];
                row.Add(i);
            }
            if (row.Count > 0) rows.Add(row);
            return rows;
        }

        /// <summary>MSAGL's layered layout of <paramref name="items"/> as fixed boxes, with the
        /// edges between them; places relative to the block's top left, y down.</summary>
        private (float W, float H) Layered(List<int> items, HashSet<(int, int)> edges, Dictionary<int, float> x, Dictionary<int, float> y)
        {
            var g = new GeometryGraph();
            // MSAGL looks each cluster's settings up by its UserData, the root's too: null throws.
            g.RootCluster.UserData = "(root)";
            var nodeOf = new Dictionary<int, Node>();
            foreach (int i in items)
            {
                var node = new Node(CurveFactory.CreateRectangle(_w[i], _h[i], new MsaglPoint()), i);
                nodeOf[i] = node;
                g.Nodes.Add(node);
                g.RootCluster.AddChild(node);
            }
            // In a fixed order: the set's own order is not one.
            foreach (var (a, b) in edges.OrderBy(e => items.IndexOf(e.Item1)).ThenBy(e => items.IndexOf(e.Item2)))
                g.Edges.Add(new Edge(nodeOf[a], nodeOf[b]));
            var settings = new SugiyamaLayoutSettings
            {
                NodeSeparation = _p.Gap,
                LayerSeparation = _p.LayerGap,
                AspectRatio = _p.Aspect,
            };
            // Placement only: the edges are routed once, around everything, when all is placed.
            settings.EdgeRoutingSettings.EdgeRoutingMode = EdgeRoutingMode.StraightLine;
            LayoutHelpers.CalculateLayout(g, settings, null);
            var bb = g.BoundingBox;
            foreach (int i in items)
            {
                var b = nodeOf[i].BoundingBox;
                x[i] = (float)(b.Left - bb.Left);
                y[i] = (float)(bb.Top - b.Top);   // MSAGL's y grows up
            }
            return ((float)bb.Width, (float)bb.Height);
        }
    }
}
