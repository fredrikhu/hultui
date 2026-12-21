using HultUI.Core.Primitives;

namespace HultUI.Diagrams.Layout;

public sealed partial class LayeredPlacement
{
    /// <summary>
    /// Changes <paramref name="placed"/> for a container collapsed into a node or a node expanded
    /// into a container (an id that is one in <paramref name="before"/> and the other in
    /// <paramref name="after"/>), for nodes that changed size, and for edges that changed: everything
    /// else keeps its place (DIAGRAMS.md §4, steps 2 and 3).
    /// </summary>
    /// <remarks>
    /// <para>A collapsed container's node takes its top left; an expanded node's container grows from
    /// its top left, its content placed fresh (<see cref="Place"/> on what it holds). In each container
    /// around a change, what it holds is in bands, a row or a layer each: the items after the changed
    /// one in its band move by what its right edge moved, and the bands below by what its band's
    /// bottom moved, so order and gaps are kept and the gap closes or opens along the band. The
    /// container's frame keeps its top left and fits what it holds, and the same goes on in its
    /// parent, up to the top.</para>
    /// <para>Null for anything else (a node added or taken away, moved to another container, a title
    /// of another height), and when the bands would make two boxes overlap.</para>
    /// </remarks>
    public DiagramLayout? Update(DiagramView before, DiagramLayout placed, DiagramView after, DiagramSizes sizes)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(sizes);
        return new Change(this, before, placed, after, sizes).Apply();
    }

    private sealed class Change(LayeredPlacement p, DiagramView before, DiagramLayout placed, DiagramView after, DiagramSizes sizes)
    {
        private const string Top = "";
        private readonly HashSet<string> _toggled = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Rect> _rect = new(StringComparer.Ordinal);
        private readonly HashSet<string> _changed = new(StringComparer.Ordinal);
        private readonly HashSet<string> _retitled = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _kids = new(StringComparer.Ordinal);

        public DiagramLayout? Apply()
        {
            foreach (var n in after.Nodes)
                if (before.Container(n.Id) is not null) _toggled.Add(n.Id);
            foreach (var c in after.Containers)
                if (before.Node(c.Id) is not null) _toggled.Add(c.Id);
            if (!Matches()) return null;

            foreach (var c in after.Containers) Kids(c.Parent).Add(c.Id);
            foreach (var n in after.Nodes) Kids(n.Container).Add(n.Id);

            // Boxes before anything moves: kept ones where they were, changed ones at their top left.
            foreach (var n in after.Nodes)
            {
                if (Inside(after, n.Container)) continue;
                var size = Ceil(sizes.Node(n.Id));
                var was = _toggled.Contains(n.Id) ? placed.Containers[n.Id] : placed.Nodes[n.Id];
                _rect[n.Id] = new Rect(was.X, was.Y, size.Width, size.Height);
                if (_toggled.Contains(n.Id) || !Same(size, was)) _changed.Add(n.Id);
            }
            foreach (var c in after.Containers)
            {
                if (Inside(after, c.Parent)) continue;
                if (_toggled.Contains(c.Id))
                {
                    Expand(c.Id, placed.Nodes[c.Id]);
                    _changed.Add(c.Id);
                    continue;
                }
                var frame = placed.Containers[c.Id];
                var title = Ceil(sizes.Title(c.Id));
                var t0 = placed.Titles[c.Id];
                if (MathF.Abs(title.Height - t0.Height) > 0.5f) return null;
                if (MathF.Abs(MathF.Min(title.Width, frame.Width - 2 * p.Padding) - t0.Width) > 0.5f) _retitled.Add(c.Id);
                _rect[c.Id] = frame;
            }

            // Then each container around a change, deepest first, and the top.
            foreach (var c in after.Containers.Select(c => (c, d: Depth(c))).OrderByDescending(x => x.d).Select(x => x.c))
            {
                if (_toggled.Contains(c.Id) || Inside(after, c.Parent)) continue;
                var kids = Kids(c.Id);
                if (!_retitled.Contains(c.Id) && !kids.Any(_changed.Contains)) continue;
                if (!Shift(kids)) return null;
                var was = placed.Containers[c.Id];
                float right = was.X + p.Padding, bottom = was.Y + p.Padding;
                foreach (var k in kids)
                {
                    right = MathF.Max(right, _rect[k].Right);
                    bottom = MathF.Max(bottom, _rect[k].Bottom);
                }
                float titleW = MathF.Ceiling(sizes.Title(c.Id).Width);
                float w = MathF.Max(p.MinContainerWidth, MathF.Max(right - was.X, titleW + p.Padding) + p.Padding);
                float h = bottom - was.Y + p.Padding;
                _rect[c.Id] = new Rect(was.X, was.Y, w, h);
                if (!Same(new Size(w, h), was)) _changed.Add(c.Id);
            }
            var top = Kids(null);
            if (top.Any(_changed.Contains) && !Shift(top)) return null;

            float width = 0, height = 0;
            foreach (var k in top)
            {
                width = MathF.Max(width, _rect[k].Right);
                height = MathF.Max(height, _rect[k].Bottom);
            }
            var nodes = new Dictionary<string, Rect>(after.Nodes.Count, StringComparer.Ordinal);
            var containers = new Dictionary<string, Rect>(after.Containers.Count, StringComparer.Ordinal);
            var titles = new Dictionary<string, Rect>(after.Containers.Count, StringComparer.Ordinal);
            foreach (var n in after.Nodes) nodes[n.Id] = _rect[n.Id];
            foreach (var c in after.Containers)
            {
                var r = _rect[c.Id];
                containers[c.Id] = r;
                var title = sizes.Title(c.Id);
                titles[c.Id] = new Rect(r.X + p.Padding, r.Y + p.Padding, MathF.Min(MathF.Ceiling(title.Width), r.Width - 2 * p.Padding),
                    MathF.Ceiling(title.Height));
            }
            var skeleton = Skeleton.Of(after.Nodes.Count, Numbered(after), p.Strongest);
            return new DiagramLayout(nodes, containers, titles, new Size(MathF.Ceiling(width), MathF.Ceiling(height)), skeleton);
        }

        /// <summary>Whether everything outside what was toggled is in the same container on both sides.</summary>
        private bool Matches()
        {
            foreach (var n in after.Nodes)
            {
                if (Inside(after, n.Container) && !_toggled.Contains(n.Id)) continue;
                if (ParentBefore(n.Id) is not { } was || was != (n.Container ?? Top)) return false;
            }
            foreach (var c in after.Containers)
            {
                if (Inside(after, c.Parent) && !_toggled.Contains(c.Id)) continue;
                if (ParentBefore(c.Id) is not { } was || was != (c.Parent ?? Top)) return false;
            }
            foreach (var n in before.Nodes)
            {
                if (Inside(before, n.Container) || _toggled.Contains(n.Id)) continue;
                if (after.Node(n.Id) is not { } now || now.Container != n.Container) return false;
            }
            foreach (var c in before.Containers)
            {
                if (Inside(before, c.Parent) || _toggled.Contains(c.Id)) continue;
                if (after.Container(c.Id) is not { } now || now.Parent != c.Parent) return false;
            }
            return true;
        }

        /// <summary>The container an item of <c>before</c> was in (<see cref="Top"/> for none), or null
        /// when it was not there.</summary>
        private string? ParentBefore(string id) =>
            before.Node(id) is { } n ? n.Container ?? Top : before.Container(id) is { } c ? c.Parent ?? Top : null;

        /// <summary>Whether <paramref name="container"/> is a toggled container of <paramref name="view"/>
        /// or inside one: what is there is new (an expanded one's) or gone (a collapsed one's).</summary>
        private bool Inside(DiagramView view, string? container)
        {
            for (var c = container; c is not null; c = view.Container(c)?.Parent)
                if (_toggled.Contains(c)) return true;
            return false;
        }

        private List<string> Kids(string? container)
        {
            var key = container ?? Top;
            if (!_kids.TryGetValue(key, out var list)) _kids[key] = list = [];
            return list;
        }

        private int Depth(DiagramContainer c)
        {
            int d = 0;
            for (var x = c.Parent; x is not null; x = after.Container(x)!.Parent) d++;
            return d;
        }

        /// <summary>Places what expanded container <paramref name="id"/> holds afresh, as a view of its
        /// own, and grows its frame from <paramref name="from"/>'s top left to fit it.</summary>
        private void Expand(string id, Rect from)
        {
            bool In(string? c) { for (; c is not null; c = after.Container(c)?.Parent) if (c == id) return true; return false; }
            var nodes = after.Nodes.Where(n => In(n.Container))
                .Select(n => n.Container == id ? n with { Container = null } : n).ToList();
            var containers = after.Containers.Where(c => c.Id != id && In(c.Parent))
                .Select(c => c.Parent == id ? c with { Parent = null } : c).ToList();
            var held = new HashSet<string>(nodes.Select(n => n.Id), StringComparer.Ordinal);
            var edges = after.Edges.Where(e => held.Contains(e.From) && held.Contains(e.To));
            var inner = p.Place(new DiagramView(nodes, containers, edges), sizes);

            float cw = inner.Size.Width, ch = inner.Size.Height;
            var title = sizes.Title(id);
            float top = p.Padding + MathF.Ceiling(title.Height) + (title.Height > 0 && ch > 0 ? p.TitleGap : 0);
            float w = MathF.Max(p.MinContainerWidth, MathF.Max(cw, MathF.Ceiling(title.Width)) + 2 * p.Padding);
            float h = top + ch + p.Padding;
            _rect[id] = new Rect(from.X, from.Y, w, h);
            float ox = from.X + p.Padding + (cw < w - 2 * p.Padding ? (w - 2 * p.Padding - cw) / 2 : 0), oy = from.Y + top;
            foreach (var (k, r) in inner.Nodes) _rect[k] = new Rect(r.X + ox, r.Y + oy, r.Width, r.Height);
            foreach (var (k, r) in inner.Containers) _rect[k] = new Rect(r.X + ox, r.Y + oy, r.Width, r.Height);
        }

        /// <summary>Moves the items of one container for the changes among them: in each band (the
        /// items whose old boxes overlap from top to bottom), what comes after a changed item moves by
        /// what its right edge moved; each band below by what the bands above it grew. False when two
        /// boxes would overlap.</summary>
        private bool Shift(List<string> kids)
        {
            var old = kids.ToDictionary(k => k, Old, StringComparer.Ordinal);
            var byTop = kids.OrderBy(k => old[k].Y).ThenBy(k => old[k].X).ToList();
            var bands = new List<List<string>>();
            float bandBottom = float.NegativeInfinity;
            foreach (var k in byTop)
            {
                if (bands.Count == 0 || old[k].Y >= bandBottom - 0.01f)
                {
                    bands.Add([]);
                    bandBottom = old[k].Bottom;
                }
                bands[^1].Add(k);
                bandBottom = MathF.Max(bandBottom, old[k].Bottom);
            }

            float dy = 0;
            foreach (var band in bands)
            {
                float dx = 0, oldBottom = float.NegativeInfinity, newBottom = float.NegativeInfinity;
                foreach (var k in band.OrderBy(k => old[k].X))
                {
                    var o = old[k];
                    var r = _rect[k];
                    oldBottom = MathF.Max(oldBottom, o.Bottom);
                    newBottom = MathF.Max(newBottom, o.Y + r.Height);
                    Move(k, dx, dy);
                    dx += r.Width - o.Width;
                }
                dy += newBottom - oldBottom;
            }

            for (int i = 0; i < kids.Count; i++)
                for (int j = i + 1; j < kids.Count; j++)
                    if (Overlap(_rect[kids[i]], _rect[kids[j]])) return false;
            return true;
        }

        /// <summary>The box an item of <c>after</c> had in <c>before</c>: a toggled one's as the other kind.</summary>
        private Rect Old(string id)
        {
            bool node = after.Node(id) is not null;
            if (_toggled.Contains(id)) node = !node;
            return node ? placed.Nodes[id] : placed.Containers[id];
        }

        /// <summary>Moves an item, and everything in it.</summary>
        private void Move(string id, float dx, float dy)
        {
            if (dx == 0 && dy == 0) return;
            var r = _rect[id];
            _rect[id] = new Rect(r.X + dx, r.Y + dy, r.Width, r.Height);
            if (after.Container(id) is null) return;
            foreach (var k in Kids(id)) Move(k, dx, dy);
        }

        private static bool Overlap(Rect a, Rect b) =>
            a.X < b.Right - 0.01f && b.X < a.Right - 0.01f && a.Y < b.Bottom - 0.01f && b.Y < a.Bottom - 0.01f;

        private static Size Ceil(Size s) => new(MathF.Ceiling(s.Width), MathF.Ceiling(s.Height));

        private static bool Same(Size s, Rect r) => MathF.Abs(s.Width - r.Width) < 0.5f && MathF.Abs(s.Height - r.Height) < 0.5f;
    }
}
