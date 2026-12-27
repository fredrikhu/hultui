using System.Runtime.CompilerServices;
using System.Text;
using HultUI.Godot.Accessibility;
using G = global::Godot;
using Role = Godot.AccessibilityServer.AccessibilityRole;

namespace HultUI.Godot.Tests;

/// <summary>
/// Godot's accessibility elements and AccessKit behind them. It throws where AccessKit ends the game (accesskit_consumer,
/// Tree::update: a child twice, one it does not have, an element that is nobody's child, a focus it does not have), and
/// where Godot refuses with an error (freeing in an update, telling outside one, an element that is gone).
/// </summary>
internal sealed class FakeGodot : IGodotElements
{
    public sealed class Told
    {
        public GodotNode? Node;
        public GodotTextLine? Line;
        public float Scale = 1;
        public List<G.Rid> Children = [];
        public Action<GodotActions, GodotRequest>? Asked;
        public (G.Rid Line, int At, G.Rid ToLine, int To)? Selection;
    }

    private sealed class Element
    {
        /// <summary>Its text's lines, which Godot keeps and tells again with it.</summary>
        public readonly List<G.Rid> Lines = [];
        public G.Rid Field;
    }

    private static readonly G.Rid Own = Unsafe.BitCast<ulong, G.Rid>(1);
    private ulong _next = 2;
    private readonly Dictionary<G.Rid, Element> _elements = [];
    private Dictionary<G.Rid, Told>? _update;

    /// <summary>What a reader has.</summary>
    public Dictionary<G.Rid, Told> Tree { get; private set; } = [];
    public G.Rid Focus { get; private set; }
    public bool Queued { get; private set; }
    public bool IsListening { get; set; } = true;
    public bool ThroughAtSpi { get; init; }

    /// <summary>How many elements there are, and how many the last update told.</summary>
    public int Elements => _elements.Count;
    public int ToldLast { get; private set; }

    public void FollowFocus() { }

    public void QueueUpdate()
    {
        if (_update is not null) throw new InvalidOperationException("queued in an update: Godot takes it off the queue after");
        Queued = true;
    }

    /// <summary>Godot's part of a frame.</summary>
    public void Flush(GodotAccessibilityBridge bridge)
    {
        if (!Queued) return;
        Queued = false;
        _update = new() { [Own] = new Told() };
        var update = _update;
        try { bridge.Update(); }
        finally { _update = null; }
        foreach (var (rid, told) in update)
            if (_elements.TryGetValue(rid, out var element)) told.Children.AddRange(element.Lines);
        Take(update);
        ToldLast = update.Count - 1;
        Focus = bridge.Focus.IsValid ? bridge.Focus : Own;
        if (!Tree.ContainsKey(Focus)) throw new InvalidOperationException($"the focus is on {Focus}, which is not in the tree");
    }

    private void Take(Dictionary<G.Rid, Told> update)
    {
        var children = new HashSet<G.Rid>();
        foreach (var (rid, told) in update)
        {
            Tree[rid] = told;
            foreach (var child in told.Children)
                if (!children.Add(child)) throw new InvalidOperationException($"{child} is a child twice");
        }
        var reached = new Dictionary<G.Rid, Told>();
        var left = new Stack<G.Rid>([Own]);
        while (left.TryPop(out var rid))
        {
            if (!Tree.TryGetValue(rid, out var told)) throw new InvalidOperationException($"{rid} is a child, and was never told");
            if (!reached.TryAdd(rid, told)) throw new InvalidOperationException($"{rid} has two parents");
            foreach (var child in told.Children) left.Push(child);
        }
        foreach (var rid in update.Keys)
            if (!reached.ContainsKey(rid)) throw new InvalidOperationException($"{rid} was told, and is nobody's child");
        Tree = reached;
    }

    public G.Rid Create(Role role)
    {
        var rid = Unsafe.BitCast<ulong, G.Rid>(_next++);
        _elements.Add(rid, new Element());
        return rid;
    }

    public void Free(G.Rid rid)
    {
        if (_update is not null) throw new InvalidOperationException("freed in an update");
        if (!_elements.Remove(rid, out var element)) throw new InvalidOperationException($"{rid} is freed twice");
        foreach (var line in element.Lines) _elements.Remove(line);
        if (_elements.TryGetValue(element.Field, out var field)) field.Lines.Remove(rid);
    }

    private Told Begin(G.Rid rid)
    {
        if (_update is null) throw new InvalidOperationException("told outside an update");
        if (!_elements.ContainsKey(rid)) throw new InvalidOperationException($"{rid} is told, and is gone");
        return _update.TryGetValue(rid, out var told) ? told : _update[rid] = new Told();
    }

    public void TellTop(G.Rid top, G.Transform2D place, List<G.Rid> children, bool changed)
    {
        _update![Own].Children.Add(top);
        if (!changed) return;
        var told = Begin(top);
        (told.Scale, told.Children) = (place.X.X, Alive(children));
    }

    public void Tell(G.Rid rid, GodotNode node, List<G.Rid> children, Action<GodotActions, GodotRequest> asked)
    {
        var told = Begin(rid);
        if (told.Node is not null) throw new InvalidOperationException($"{rid} is told twice in an update");
        (told.Node, told.Asked, told.Children) = (node, asked, Alive(children));
    }

    private List<G.Rid> Alive(List<G.Rid> children)
    {
        foreach (var child in children)
            if (!_elements.ContainsKey(child)) throw new InvalidOperationException($"{child} is told as a child, and is gone");
        return [.. children];
    }

    public (G.Rid Element, float Width) AddLine(G.Rid field, int at, GodotTextLine line)
    {
        if (!_update!.ContainsKey(field)) throw new InvalidOperationException("a line in a field that is not told");
        var rid = Create(Role.Container);
        _elements[rid].Field = field;
        _elements[field].Lines.Insert(at, rid);
        Begin(rid).Line = line;
        return (rid, rid.Id);
    }

    public void MoveLine(G.Rid rid, float width, GodotTextLine line)
    {
        if (width != rid.Id) throw new InvalidOperationException($"{rid} is moved with the width of another");
        Begin(rid).Line = line;
    }

    public void Select(G.Rid field, G.Rid line, int at, G.Rid toLine, int to)
    {
        if (!_elements[field].Lines.Contains(line) || !_elements[field].Lines.Contains(toLine))
            throw new InvalidOperationException("selected in a line of another field");
        _update![field].Selection = (line, at, toLine, to);
    }

    // ──── a reader ────

    public IEnumerable<(G.Rid Rid, Told Told)> All()
    {
        var left = new Stack<G.Rid>([Own]);
        while (left.TryPop(out var rid))
        {
            var told = Tree[rid];
            yield return (rid, told);
            for (int i = told.Children.Count - 1; i >= 0; i--) left.Push(told.Children[i]);
        }
    }

    public (G.Rid Rid, Told Told) Find(string says) =>
        All().First(e => e.Told.Node is { } node && (node.Name == says || node.Value == says));

    public string Focused => Tree[Focus].Node is { } node ? Says(node) : "(the control)";

    public void Ask(string says, GodotActions action, GodotRequest request = default)
    {
        var (_, told) = Find(says);
        Assert.True(told.Node!.Actions.HasFlag(action), $"{says} offers no {action}, but {told.Node.Actions}");
        told.Asked!(action, request);
    }

    public static string Says(GodotNode node) =>
        $"{node.Role}{(node.Name.Length > 0 ? $" \"{node.Name}\"" : "")}{(node.Value.Length > 0 ? $" = \"{node.Value}\"" : "")}";

    /// <summary>What a reader finds, a line each. Containers with nothing to say are left out, as readers leave them.</summary>
    public string Read()
    {
        var text = new StringBuilder();
        Read(Own, 0);
        return text.ToString().TrimEnd('\n');

        void Read(G.Rid rid, int depth)
        {
            var told = Tree[rid];
            if (told.Line is { } line) text.Append(' ', depth * 2).Append('|').Append(line.Text).Append(line.Breaks ? "\\n\n" : "\n");
            else if (told.Node is { Role: not Role.Container } node)
            {
                text.Append(' ', depth * 2).Append(Says(node));
                if (node.Description.Length > 0) text.Append(" (").Append(node.Description).Append(')');
                if (node.RoleWords.Length > 0) text.Append(" as ").Append(node.RoleWords);
                if (node.Checked is { } on) text.Append(on ? " checked" : " unchecked");
                if (node.Selected is { } chosen) text.Append(chosen ? " selected" : " unselected");
                if (node.Expanded is { } open) text.Append(open ? " open" : " closed");
                if (node.Range is { } r) text.Append(FormattableString.Invariant($" {r.Value} of {r.Minimum}..{r.Maximum} by {r.Step}"));
                if (node.SetIndex >= 0) text.Append(" #").Append(node.SetIndex);
                if (node.SetSize >= 0) text.Append(" has ").Append(node.SetSize);
                if (node.States != 0) text.Append(" [").Append(node.States).Append(']');
                text.Append('\n');
                depth++;
            }
            foreach (var child in told.Children) Read(child, depth);
        }
    }
}
