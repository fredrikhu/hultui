using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Icons;
using Lattice.Core;
using Lattice.Core.Views;
using Text = HultUI.Core.Builders.Text;

namespace Lattice;

internal enum RowKind { Assembly, Namespace, Type }

/// <summary>An item of the selection tree: an assembly, a namespace in it (under the nearest
/// namespace that encloses it), or a type. Built once per graph.</summary>
internal sealed class TreeItem(string id, RowKind kind, string label, string fullName, string assembly, TreeItem? parent)
{
    public string Id { get; } = id;
    public RowKind Kind { get; } = kind;
    public string Label { get; } = label;
    public string FullName { get; } = fullName;
    public string Assembly { get; } = assembly;
    public TreeItem? Parent { get; } = parent;
    public TypeNode? Type { get; init; }

    /// <summary>For an assembly: what it is for, which says whether a first view leaves it out.</summary>
    public AssemblyRole Role { get; init; }
    public List<TreeItem> Children { get; } = [];
    public int Depth => Parent is null ? 0 : Parent.Depth + 1;

    /// <summary>The types at or below it.</summary>
    public int TypeCount { get; set; }

    /// <summary>Everything below it, depth first.</summary>
    public IEnumerable<TreeItem> Below()
    {
        foreach (var c in Children)
        {
            yield return c;
            foreach (var d in c.Below()) yield return d;
        }
    }
}

/// <summary>A row the tree shows: an item at its depth.</summary>
internal sealed record TreeRow(TreeItem Item, bool Open);

public sealed partial class LatticeApp
{
    private const float TreeRowHeight = 26f;

    private readonly Ref<TextInputElement> _filterRef = new();
    private readonly Ref<VirtualListElement<TreeRow>> _treeRef = new();
    private List<TreeItem> _tree = [];
    private readonly Dictionary<string, TreeItem> _treeItems = new(StringComparer.Ordinal);
    private readonly HashSet<string> _treeOpen = new(StringComparer.Ordinal);
    private string _filter = "";
    private string? _treeCursor;

    internal IReadOnlyList<TreeItem> TreeRoots => _tree;

    internal TreeItem? TreeItem(string id) => _treeItems.GetValueOrDefault(id);

    /// <summary>A new graph's tree: assemblies open when there are three or fewer.</summary>
    private void ResetTree(TypeGraph graph)
    {
        _treeOpen.Clear();
        _filter = "";
        _treeCursor = null;
        RebuildTree(graph);
        if (_tree.Count <= 3)
            foreach (var root in _tree) _treeOpen.Add(root.Id);
    }

    /// <summary>The tree of a graph, keeping what is open.</summary>
    private void RebuildTree(TypeGraph graph)
    {
        _treeItems.Clear();
        _tree = [];
        var byAssembly = graph.Types.Where(t => !t.IsExternal).GroupBy(t => t.Assembly, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        // The code first, then its tests, benchmarks and samples; each in the order read.
        foreach (var (asm, role) in graph.Assemblies.Select(a => (a, AssemblyRoles.Of(a, _root))).OrderBy(x => x.Item2))
        {
            var root = Add(new TreeItem(ViewIds.Assembly(asm.Name), RowKind.Assembly, asm.Name, asm.Name, asm.Name, null)
            {
                Role = role,
            });
            _tree.Add(root);
            if (!byAssembly.TryGetValue(asm.Name, out var types)) continue;

            var spaces = types.Select(t => t.Namespace).Where(ns => Namespaces.IsContainer(asm.Name, ns))
                .ToHashSet(StringComparer.Ordinal);
            var spaceItems = new Dictionary<string, TreeItem>(StringComparer.Ordinal);
            TreeItem ItemOf(string ns)
            {
                if (!spaces.Contains(ns)) return root;
                if (spaceItems.TryGetValue(ns, out var item)) return item;
                var parentNs = Namespaces.Parent(asm.Name, ns, spaces.Contains);
                var parent = parentNs is null ? root : ItemOf(parentNs);
                item = Add(new TreeItem(ViewIds.Namespace(asm.Name, ns), RowKind.Namespace,
                    Namespaces.Title(ns, parent.FullName), ns, asm.Name, parent));
                parent.Children.Add(item);
                spaceItems[ns] = item;
                return item;
            }
            foreach (var ns in spaces.Order(StringComparer.Ordinal)) ItemOf(ns);
            foreach (var t in types)
            {
                var home = ItemOf(t.Namespace);
                home.Children.Add(Add(new TreeItem(ViewIds.Type(t), RowKind.Type, t.Name, t.FullName, asm.Name, home) { Type = t }));
            }
            Sort(root);
        }

        TreeItem Add(TreeItem item)
        {
            _treeItems[item.Id] = item;
            return item;
        }

        // Namespaces before types, each by name; and the types each holds, counted.
        static int Sort(TreeItem item)
        {
            item.Children.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind)
                : StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label) is var c and not 0 ? c
                : StringComparer.Ordinal.Compare(a.Id, b.Id));
            int count = item.Kind == RowKind.Type ? 1 : 0;
            foreach (var child in item.Children) count += Sort(child);
            return item.TypeCount = count;
        }
    }

    /// <summary>The rows the tree shows. With a filter, the items whose name holds it, with the
    /// items around them open so they can be seen.</summary>
    internal List<TreeRow> TreeRows()
    {
        var rows = new List<TreeRow>();
        var shown = new HashSet<TreeItem>();
        var forced = new HashSet<TreeItem>();
        if (_filter.Length == 0)
        {
            foreach (var root in _tree) Walk(root, null);
            return rows;
        }

        foreach (var item in _treeItems.Values)
        {
            if (!item.Label.Contains(_filter, StringComparison.OrdinalIgnoreCase)) continue;
            shown.Add(item);
            for (var p = item.Parent; p is not null; p = p.Parent)
            {
                shown.Add(p);
                forced.Add(p);
            }
        }
        foreach (var root in _tree) Walk(root, item => shown.Contains(item) || IsShownBelowAnOpenMatch(item));
        return rows;

        bool IsShownBelowAnOpenMatch(TreeItem item)
        {
            for (var p = item.Parent; p is not null; p = p.Parent)
                if (shown.Contains(p) && !forced.Contains(p) && _treeOpen.Contains(p.Id)) return true;
            return false;
        }

        void Walk(TreeItem item, Func<TreeItem, bool>? keep)
        {
            if (keep is not null && !keep(item)) return;
            bool open = item.Children.Count > 0 && (_treeOpen.Contains(item.Id) || (keep is not null && forced.Contains(item)));
            rows.Add(new TreeRow(item, open));
            if (!open) return;
            foreach (var child in item.Children) Walk(child, keep);
        }
    }

    internal void SetFilter(string text)
    {
        if (_filter == text) return;
        _filter = text;
        MarkDirty();
    }

    internal void SetTreeOpen(string id, bool open)
    {
        if (open ? !_treeOpen.Add(id) : !_treeOpen.Remove(id)) return;
        MarkDirty();
    }

    /// <summary>Whether an item is included: not left out itself, nor its assembly, nor (for a
    /// type) its namespace.</summary>
    internal bool IsIncluded(TreeItem item) => !_view.Excluded.Contains(item.Id);

    /// <summary>Whether something around the item leaves it out whatever its own box says.</summary>
    private bool IsLeftOutAround(TreeItem item)
    {
        if (item.Kind == RowKind.Assembly) return false;
        if (_view.Excluded.Contains(ViewIds.Assembly(item.Assembly))) return true;
        return item.Kind == RowKind.Type && item.Parent is { Kind: RowKind.Namespace } ns && _view.Excluded.Contains(ns.Id);
    }

    internal bool IsContainer(TreeItem item) => item.Kind == RowKind.Namespace && _view.Containers.Contains(item.Id);

    /// <summary>A row picked in the tree: the diagram selects the node it is drawn as.</summary>
    internal void PickRow(TreeItem item)
    {
        _treeCursor = item.Id;
        string? node = item.Kind == RowKind.Type && item.Type is { } t ? Lattice.NodeOfType.GetValueOrDefault(t.Id)
            : _diagram.Node(item.Id) is not null ? item.Id
            : null;
        Select(node);
        MarkDirty();
    }

    private Element Sidebar(Theme theme)
    {
        var column = Flex.Column(gap: 0).MinHeight(0)
            .Background(theme.Surface)
            .Border(new Thickness(0, 1, 0, 0), theme.Border)
            .AutomationId("lattice-sidebar");

        var head = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Padding(new Thickness(8, 8, 4, 10)).FlexShrink(0);
        var input = TextInput.New(_filter).FlexGrow(1).MinWidth(0)
            .PlaceholderText("Filter")
            .OnTextChanged(SetFilter)
            .AutomationId("lattice-filter");
        input.AccessibleName = "Filter the tree";
        input.WithRef(_filterRef);
        head.AddChild(input);
        column.AddChild(head);

        var rows = TreeRows();
        int cursor = _treeCursor is null ? -1 : rows.FindIndex(r => r.Item.Id == _treeCursor);
        var list = VirtualListElement<TreeRow>.New()
            .Items(rows)
            .ItemHeight(TreeRowHeight)
            .RenderWith(TreeRowElement)
            .AccessibleItemLabel(r => $"{r.Item.Label}, {KindName(r.Item)}")
            .SelectedIndex(cursor)
            .SelectionHighlight(theme.Primary with { A = 48 }, 4f)
            .HoverHighlight(theme.TextColor with { A = 14 }, 4f)
            .OnActivateItem(r => PickRow(r.Item))
            .OnKeyDown(e => OnTreeKey(e, rows))
            .FlexGrow(1)
            .MinHeight(0)
            .AccessibleName("What to include")
            .AutomationId("lattice-tree");
        list.IsFocusable = true;
        list.RowsAreComposite = true;
        list.Box.Padding = new Thickness(0, 12, 6, 4);
        list.WithRef(_treeRef);
        column.AddChild(list);
        return column;
    }

    private static string KindName(TreeItem item) => item.Kind switch
    {
        RowKind.Assembly => "assembly",
        RowKind.Namespace => "namespace",
        _ => item.Type is { } t ? TypeKindName(t) : "type",
    };

    internal static string TypeKindName(TypeNode t) => t.Kind switch
    {
        TypeKind.StaticClass => "static class",
        TypeKind.External => "external type",
        _ => t.Kind.ToString().ToLowerInvariant(),
    };

    private static string? RoleName(AssemblyRole role) => role switch
    {
        AssemblyRole.Test => "tests",
        AssemblyRole.Benchmark => "benchmarks",
        AssemblyRole.Sample => "sample",
        _ => null,
    };

    private Element TreeRowElement(TreeRow row)
    {
        var theme = _app.Theme;
        var item = row.Item;
        bool included = IsIncluded(item);
        bool around = IsLeftOutAround(item);
        var ink = !included || around ? theme.Secondary : theme.TextColor;

        var line = Flex.Row(gap: 4).AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, 4, 0, 4 + item.Depth * 14))
            .Height(TreeRowHeight)
            .OnClick(_ => PickRow(item));
        string? role = RoleName(item.Role);
        line.Tooltip(item.Kind == RowKind.Type ? $"{item.FullName} ({KindName(item)}, {item.Assembly})"
            : role is not null ? $"{item.FullName} ({role}: left out when the solution is first opened)" : item.FullName);

        if (item.Children.Count > 0)
        {
            var chevron = Button.New(ButtonVariant.Ghost)
                .OnClick(e => { SetTreeOpen(item.Id, !row.Open); e.Handled = true; })
                .AutomationId("lattice-tree-open");
            chevron.AddChild(Phosphor.Draw(row.Open ? "caret-down" : "caret-right", 12f, theme.Secondary));
            chevron.Box.Padding = new Thickness(2);
            chevron.AccessibleName = row.Open ? $"Close {item.Label}" : $"Open {item.Label}";
            line.AddChild(chevron);
        }
        else
        {
            line.AddChild(Box.New().Width(16).FlexShrink(0));
        }

        var check = Checkbox.New(included).OnCheckedChanged(on => SetIncluded(item.Id, on)).AutomationId("lattice-tree-include");
        check.AccessibleName = $"Include {item.Label}";
        line.AddChild(check);

        line.AddChild(Phosphor.Draw(item.Kind switch
        {
            RowKind.Assembly => "package",
            RowKind.Namespace => "folders",
            _ => "cube",
        }, 14f, item.Kind == RowKind.Type ? ink : theme.Primary));
        var label = Text.New(item.Label).TextColor(ink).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexShrink(1).MinWidth(0);
        if (item.Type is { IsPublic: false }) label.Italic();
        line.AddChild(label);
        line.AddChild(Flex.Row().FlexGrow(1));

        if (role is not null)
            line.AddChild(Text.New(role).FontSize(11f).TextColor(theme.Secondary).MaxLines(1).FlexShrink(0)
                .AutomationId("lattice-tree-role"));
        if (item.Kind != RowKind.Type)
            line.AddChild(Text.New(item.TypeCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                .FontSize(11f).TextColor(theme.Secondary).MaxLines(1).FlexShrink(0));

        if (item.Kind == RowKind.Namespace)
        {
            bool container = IsContainer(item);
            var frame = Button.New(ButtonVariant.Ghost)
                .OnClick(e => { SetContainer(item.Id, !container); e.Handled = true; })
                .AutomationId("lattice-tree-container");
            frame.AddChild(Phosphor.Draw("frame-corners", 14f, container ? theme.Primary : theme.Secondary with { A = 110 }));
            frame.Box.Padding = new Thickness(2);
            frame.Tooltip(container
                ? "Drawn as a frame: click to fold its types into the frame around it"
                : "Folded into the frame around it: click to draw it as a frame of its own");
            frame.AccessibleName = container ? $"Fold {item.Label} into its parent" : $"Draw {item.Label} as a frame";
            line.AddChild(frame);
        }
        return line;
    }

    /// <summary>Up and Down walk the rows, Left closes (or goes to the parent), Right opens,
    /// Space includes or leaves out, Enter picks.</summary>
    private void OnTreeKey(KeyDownEvent e, List<TreeRow> rows)
    {
        if (e.Modifiers != KeyModifiers.None || rows.Count == 0) return;
        int at = _treeCursor is null ? -1 : rows.FindIndex(r => r.Item.Id == _treeCursor);
        var current = at >= 0 ? rows[at] : null;
        int next = -2;
        switch (e.Key)
        {
            case KeyCode.Up: next = Math.Max(0, at - 1); break;
            case KeyCode.Down: next = Math.Min(rows.Count - 1, at + 1); break;
            case KeyCode.Home: next = 0; break;
            case KeyCode.End: next = rows.Count - 1; break;
            case KeyCode.Left when current is not null:
                if (current.Open) SetTreeOpen(current.Item.Id, false);
                else if (current.Item.Parent is { } parent) next = rows.FindIndex(r => r.Item == parent);
                break;
            case KeyCode.Right when current is not null:
                if (current.Item.Children.Count > 0 && !current.Open) SetTreeOpen(current.Item.Id, true);
                else if (current.Open && at + 1 < rows.Count) next = at + 1;
                break;
            case KeyCode.Space when current is not null:
                SetIncluded(current.Item.Id, !IsIncluded(current.Item));
                break;
            case KeyCode.Enter when current is not null:
                PickRow(current.Item);
                break;
            default:
                return;
        }
        e.Handled = true;
        if (next >= 0 && next != at)
        {
            _treeCursor = rows[next].Item.Id;
            _treeRef.Current?.ScrollIndexIntoView(next);
            MarkDirty();
        }
    }
}
