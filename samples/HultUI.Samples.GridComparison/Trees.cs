using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Headless;

namespace GridComparison;

/// <summary>A tree of one target: a root with a thousand children in a window of the viewport.</summary>
interface ITreeTarget
{
    /// <summary>Expands the root, brings the window up to date when <paramref name="frames"/> is
    /// set, collapses the root and brings the window up to date again. Returns the rows shown
    /// while expanded.</summary>
    int ExpandCollapse(bool frames);
}

/// <summary>The tree of FerroUI's comparison: a root (id 0, "Row 0") whose children are ids
/// 1000 down to 1, titled "Row {id}"; an entry is its id and title, indented 16 px a level,
/// 24 px high.</summary>
static class TreeData
{
    public static readonly RowData Root = new(0, "Row 0");

    public static List<RowData> Children() => RowSet.Descending.Make(1000);

    public static BoxElement Line(int depth, string id, string title)
    {
        var line = Flex.Row();
        line.Flex.AlignItems = AlignItems.Center;
        line.Box.Padding = new Thickness(0, 0, 0, 16f * depth);
        line.AddChild(Cell(id));
        line.AddChild(Cell(title));
        return line;
    }

    private static TextElement Cell(string text)
    {
        var cell = TextElement.New(text);
        cell.MaxLines = 1;
        cell.Flex.FlexShrink = 0;
        return cell;
    }
}

/// <summary>Both mounted trees: a session window of the viewport holding the tree's component.</summary>
abstract class HultTree : ITreeTarget
{
    private readonly HeadlessSession _session;
    private readonly HeadlessWindow _window;

    protected HultTree(HeadlessSession session, Component component)
    {
        _session = session;
        _window = session.CreateWindow("tree", Viewport.Width, Viewport.Height);
        _window.SetRoot(Flex.Column().FlexGrow(1)
            .FontFamily(Viewport.FontFamily).FontSize(Viewport.FontSize)
            .Children(component.Mount()));
        session.PumpFrame();
    }

    protected abstract void SetExpanded(bool open);
    protected abstract int Shown { get; }

    /// <summary>The tree's window, for <c>--shots</c>.</summary>
    public HeadlessWindow Window => _window;

    /// <summary>Expands or collapses the root and brings the window up to date.</summary>
    public void Show(bool expanded)
    {
        SetExpanded(expanded);
        _session.PumpFrame();
    }

    public int ExpandCollapse(bool frames)
    {
        SetExpanded(true);
        if (frames) Frames.Pump(_session);
        int count = Shown;
        SetExpanded(false);
        if (frames) Frames.Pump(_session);
        return count;
    }
}

/// <summary>
/// HultUI's <see cref="TreeView{T}"/> model over a <see cref="VirtualListElement{T}"/>: the folder
/// "0" holding the thousand entries, expanded through the model (its <c>onChanged</c> rebuilds
/// the owner), the rows the model's flattening. The counterpart of gpui-component's <c>Tree</c>.
/// </summary>
sealed class TreeViewTarget : HultTree
{
    private readonly Grid _grid;

    public TreeViewTarget(HeadlessSession session) : this(session, new Grid()) { }

    private TreeViewTarget(HeadlessSession session, Grid grid) : base(session, grid) => _grid = grid;

    protected override void SetExpanded(bool open) => _grid.Tree.SetExpanded(_grid.Tree.Roots[0], open);
    protected override int Shown => _grid.Rows.Count;

    sealed class Grid : Component
    {
        private readonly List<RowData> _items = TreeData.Children();
        public readonly TreeView<RowData> Tree;
        public List<TreeNode<RowData>> Rows = [];

        public Grid() => Tree = new TreeView<RowData>(MarkDirty);

        public override Element Build()
        {
            Tree.Bind(_items, static r => "0/" + r.Id);
            Rows = Tree.Rows();
            var list = VirtualListElement<TreeNode<RowData>>.New()
                .Items(Rows)
                .ItemHeight(Viewport.RowHeight)
                .RenderWith(static node => node.IsFolder
                    ? TreeData.Line(node.Depth, TreeData.Root.Id.ToString(), TreeData.Root.Title)
                    : TreeData.Line(node.Depth, node.Item.Id.ToString(), node.Item.Title));
            list.ShowScrollbarY = false;
            return list.FlexGrow(1);
        }
    }
}

/// <summary>
/// The least tree: a <see cref="VirtualListElement{T}"/> of the root and, when it is expanded,
/// its children, told with <see cref="VirtualListElement{T}.InvalidateRows"/>. The counterpart of
/// the <c>uniform_list</c> tree of FerroUI's comparison.
/// </summary>
sealed class ListTreeTarget : HultTree
{
    private readonly Grid _grid;

    public ListTreeTarget(HeadlessSession session) : this(session, new Grid()) { }

    private ListTreeTarget(HeadlessSession session, Grid grid) : base(session, grid) => _grid = grid;

    protected override void SetExpanded(bool open) => _grid.SetExpanded(open);
    protected override int Shown => _grid.Entries.Count;

    sealed class Grid : Component
    {
        private readonly List<RowData> _children = TreeData.Children();
        public readonly List<RowData> Entries = [TreeData.Root];
        private VirtualListElement<RowData>? _list;

        public void SetExpanded(bool open)
        {
            if (open == Entries.Count > 1) return;
            if (open) Entries.AddRange(_children);
            else Entries.RemoveRange(1, Entries.Count - 1);
            _list?.InvalidateRows();
        }

        public override Element Build()
        {
            _list = VirtualListElement<RowData>.New()
                .Items(Entries)
                .ItemHeight(Viewport.RowHeight)
                .RenderWith(static r => TreeData.Line(r.Id == 0 ? 0 : 1, r.Id.ToString(), r.Title));
            _list.ShowScrollbarY = false;
            return _list.FlexGrow(1);
        }
    }
}

/// <summary>The source-only scenarios: the models without a window or a frame.</summary>
static class Models
{
    /// <summary><c>expand_collapse_thousand_rows</c>: the root expanded and its rows flattened,
    /// then collapsed and flattened, in the <see cref="TreeView{T}"/> model alone.</summary>
    public sealed class Tree
    {
        private readonly TreeView<RowData> _tree = new(static () => { });

        public Tree() => _tree.Bind(TreeData.Children(), static r => "0/" + r.Id);

        public int ExpandCollapse()
        {
            _tree.SetExpanded(_tree.Roots[0], true);
            int count = _tree.Rows().Count;
            _tree.SetExpanded(_tree.Roots[0], false);
            return count + _tree.Rows().Count;
        }
    }

    /// <summary><c>sort_thousand_rows</c>: the <see cref="TableView{T}"/> model sorting 1,000 rows by
    /// the id, the direction flipped before each sort.</summary>
    public sealed class Sort
    {
        private readonly List<RowData> _rows = RowSet.Descending.Make(1000);
        private readonly TableView<RowData> _table;
        private bool _descending;

        public Sort() => _table = new TableView<RowData>(
        [
            new TableColumn<RowData> { Id = "id", Header = "ID", Width = 80, Text = static r => r.Id.ToString(),
                Compare = static (a, b) => a.Id.CompareTo(b.Id) },
            new TableColumn<RowData> { Id = "title", Header = "Title", Width = 100, Text = static r => r.Title },
        ], static () => { });

        public int Next()
        {
            _descending = !_descending;
            _table.SortBy("id", _descending ? SortDirection.Descending : SortDirection.Ascending);
            return _table.Sort(_rows)[0].Id;
        }
    }
}
