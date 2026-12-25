using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>
/// A flame graph drawn as an icicle (CHARTS.md §4–§6): the root along the top, each frame's
/// callees below it, every frame as wide as its share of the root's weight. The tree is the app's
/// own, read through a children selector, and laid out once per profile.
/// <list type="bullet">
/// <item><b>Zoom.</b> Selecting a frame (a click, Enter, or the app's <see cref="Selected"/>)
/// tweens the view to that frame's width in about 250 ms, or jumps with
/// <see cref="ReducedMotion"/>. Its callers stay drawn across the top, faded: clicking one goes
/// back out to it, and Backspace goes out one level.</item>
/// <item><b>Keys.</b> Up goes to the caller, Down to the heaviest callee, Left and Right to the
/// next frame at the same level, Home to the root, End to the end of the heaviest path below.</item>
/// <item><b>Drawing.</b> Only frames at least a device pixel wide are drawn, and only those wide enough
/// for three characters and an ellipsis are labelled; rows outside the clip are skipped.</item>
/// <item><b>Search.</b> <see cref="Highlight"/> keeps the frames whose name contains the text in
/// colour and fades the rest.</item>
/// <item><b>Screen readers</b> are given the frames from the root to the current one, then its
/// callees, each with its level and shares: the whole tree is the app's call tree's to show.</item>
/// </list>
/// Built with <see cref="Chart.Flame{T}"/>.
/// </summary>
public sealed class FlameGraphElement<T> : ChartElement
{
    private T _root;
    private Func<T, IReadOnlyList<T>> _children;
    private Func<T, string>? _name;
    private Func<T, double>? _weight;
    private Func<T, double>? _self;
    private Func<T, string?>? _colorBy;
    private NumberAxis? _units;
    private string? _highlight;
    private T? _selected;
    private bool _hasSelected;
    private Action<T>? _onSelect;
    private bool? _reducedMotion;   // null: the desktop's

    // The tree, flattened in preorder, so a level's frames are in x order.
    private int _version;
    private int _treeVersion = -1;
    private T[] _nodes = [];
    private string[] _names = [];
    private int[] _parent = [];
    private int[] _depth = [];
    private double[] _start = [];
    private double[] _width = [];
    private double[] _total = [];
    private double[] _selfWeight = [];
    private int[] _heaviest = [];
    private int[] _childCount = [];
    private int[] _colorIndex = [];
    private int[][] _byDepth = [];
    private int _maxDepth = -1;
    private int _selectedIndex = -1;
    private int _selectedVersion = -1;
    private bool[] _matches = [];
    private string? _matchedFor;
    private int _matchCount;
    private double _matchShare;

    // The view: the part of the root's width shown, as fractions, and the frame zoomed to.
    private double _viewStart, _viewEnd = 1;
    private int _zoom;
    private TweenHandle _tween;
    private bool _zoomedOnce;

    // What screen readers are given: the path to the focused frame, then its callees.
    private readonly List<int> _items = [];
    private int _itemsFor = -2;
    private int _itemsVersion = -1;

    private Color _page = Color.White;
    private ChartTheme? _colorTheme;
    private readonly Dictionary<(int Color, int Shade, bool Faded), (Color Fill, Color Text)> _colors = [];

    internal FlameGraphElement(T root, Func<T, IReadOnlyList<T>> children)
    {
        _root = root;
        _children = children;
    }

    // ── The builder ──

    /// <summary>Each frame's name, drawn on it and read out.</summary>
    public FlameGraphElement<T> Label(Func<T, string> name) { _name = name; _version++; return this; }

    /// <summary>Each frame's total weight (its time, with its callees') and, optionally, its own.
    /// Without a self weight it is the total less the callees'. Without weights each leaf weighs
    /// one, as a count of stacks.</summary>
    public FlameGraphElement<T> Weight(Func<T, double> total, Func<T, double>? self = null)
    {
        _weight = total;
        _self = self;
        _version++;
        return this;
    }

    /// <summary>How weights read in tooltips and to screen readers
    /// (<see cref="NumberAxis.Duration"/> for times); without units, as shares only.</summary>
    public FlameGraphElement<T> Units(NumberAxis? units) { _units = units; _version++; return this; }

    /// <summary>What picks a frame's hue (its module): frames with the same key share it, the
    /// palette's colours in the order keys first appear. Levels shade it a little.</summary>
    public FlameGraphElement<T> ColorBy(Func<T, string?> key) { _colorBy = key; _version++; return this; }

    /// <summary>Keeps the frames whose name contains <paramref name="text"/> (any case) in colour
    /// and fades the rest; null or empty for none.</summary>
    public FlameGraphElement<T> Highlight(string? text) { _highlight = string.IsNullOrEmpty(text) ? null : text; return this; }

    /// <summary>The selected frame: the view zooms to it, and it is drawn ringed.</summary>
    public FlameGraphElement<T> Selected(T? frame) { _selected = frame; _hasSelected = frame is not null; _selectedVersion = -1; return this; }

    /// <summary>Called with the frame a click or Enter selects.</summary>
    public FlameGraphElement<T> OnSelect(Action<T> onSelect) { _onSelect = onSelect; return this; }

    /// <summary>Whether zooming jumps instead of tweening. Null, as when it is not called, does what the
    /// user asked the desktop for (<see cref="Animate.ReducedMotion"/>); false tweens for everyone.</summary>
    public FlameGraphElement<T> ReducedMotion(bool? reduced = true) { _reducedMotion = reduced; return this; }

    /// <summary>This chart's own look over the theme's.</summary>
    public FlameGraphElement<T> WithStyle(ChartStyle? style) { Style = style; return this; }

    // ── What the app and tests read ──

    /// <summary>How many frames the tree has.</summary>
    public int FrameCount { get { EnsureTree(); return _nodes.Length; } }

    /// <summary>How many levels deep the tree goes, the root's counted.</summary>
    public int Levels { get { EnsureTree(); return _maxDepth + 1; } }

    /// <summary>The frame the view is zoomed to: the root when it is not zoomed.</summary>
    public T ZoomedFrame { get { EnsureTree(); return _nodes.Length == 0 ? _root : _nodes[_zoom]; } }

    /// <summary>The part of the root's width shown, as fractions of it, mid-tween included.</summary>
    public (double Start, double End) View => (_viewStart, _viewEnd);

    /// <summary>How many frames match <see cref="Highlight"/>, and the share of the root's weight
    /// they cover (a match inside a match counted once).</summary>
    public (int Frames, double Share) HighlightMatches { get { EnsureMatches(); return (_matchCount, _matchShare); } }

    // ── The tree ──

    private void EnsureTree()
    {
        if (_treeVersion == _version) return;
        _treeVersion = _version;
        var nodes = new List<T>();
        var parent = new List<int>();
        var depth = new List<int>();
        var stack = new Stack<(T Node, int Parent, int Depth)>();
        stack.Push((_root, -1, 0));
        while (stack.Count > 0)
        {
            var (node, p, d) = stack.Pop();
            nodes.Add(node);
            parent.Add(p);
            depth.Add(d);
            int me = nodes.Count - 1;
            var kids = _children(node) ?? [];
            for (int i = kids.Count - 1; i >= 0; i--) stack.Push((kids[i], me, d + 1));
        }
        int n = nodes.Count;
        _nodes = [.. nodes];
        _parent = [.. parent];
        _depth = [.. depth];
        _names = new string[n];
        _total = new double[n];
        _selfWeight = new double[n];
        _start = new double[n];
        _width = new double[n];
        _heaviest = new int[n];
        _childCount = new int[n];
        _colorIndex = new int[n];
        _maxDepth = 0;
        for (int i = 0; i < n; i++)
        {
            _names[i] = _name?.Invoke(_nodes[i]) ?? _nodes[i]?.ToString() ?? "";
            _maxDepth = Math.Max(_maxDepth, _depth[i]);
            _heaviest[i] = -1;
            if (_parent[i] >= 0) _childCount[_parent[i]]++;
        }

        // Totals: given, or each leaf one and a frame the sum of its callees. Children come after
        // their parent in preorder, so a backward pass sees every callee before its caller.
        var childSum = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double total = _weight is null ? (_childCount[i] == 0 ? 1 : childSum[i]) : Math.Max(0, Finite(_weight(_nodes[i])));
            _total[i] = total;
            if (_parent[i] >= 0) childSum[_parent[i]] += total;
        }
        for (int i = 0; i < n; i++)
            _selfWeight[i] = _self is null ? Math.Max(0, _total[i] - childSum[i]) : Math.Max(0, Finite(_self(_nodes[i])));

        // Positions: a callee starts where the one before it ends; callees that outweigh their
        // caller (bad data) are scaled to fit inside it.
        double rootTotal = n == 0 ? 0 : _total[0];
        var next = new double[n];
        var scale = new double[n];
        for (int i = 0; i < n; i++)
        {
            int p = _parent[i];
            if (p < 0)
            {
                _start[i] = 0;
                _width[i] = rootTotal > 0 ? 1 : 0;
            }
            else
            {
                _start[i] = next[p];
                _width[i] = rootTotal > 0 ? _total[i] / rootTotal * scale[p] : 0;
                next[p] += _width[i];
                if (_heaviest[p] < 0 || _total[i] > _total[_heaviest[p]]) _heaviest[p] = i;
            }
            next[i] = _start[i];
            scale[i] = childSum[i] > _total[i] && childSum[i] > 0 ? _total[i] / childSum[i] : 1;
        }

        // Levels, in x order.
        var levels = new List<int>[_maxDepth + 1];
        for (int d = 0; d <= _maxDepth; d++) levels[d] = [];
        for (int i = 0; i < n; i++) levels[_depth[i]].Add(i);
        _byDepth = new int[_maxDepth + 1][];
        for (int d = 0; d <= _maxDepth; d++) _byDepth[d] = [.. levels[d]];

        // Hues by key, in the order keys first appear.
        var keys = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
        {
            string key = _colorBy?.Invoke(_nodes[i]) ?? "";
            if (!keys.TryGetValue(key, out int c)) keys[key] = c = keys.Count;
            _colorIndex[i] = c;
        }

        _selectedVersion = -1;
        _matchedFor = null;
        _matches = new bool[n];
        if (_zoom >= n) _zoom = 0;
    }

    private static double Finite(double v) => double.IsFinite(v) ? v : 0;

    private int SelectedIndex
    {
        get
        {
            EnsureTree();
            if (_selectedVersion == _version) return _selectedIndex;
            _selectedVersion = _version;
            _selectedIndex = -1;
            if (_hasSelected)
            {
                var cmp = EqualityComparer<T>.Default;
                for (int i = 0; i < _nodes.Length; i++)
                    if (cmp.Equals(_nodes[i], _selected)) { _selectedIndex = i; break; }
            }
            return _selectedIndex;
        }
    }

    private void EnsureMatches()
    {
        EnsureTree();
        if (_matchedFor == (_highlight ?? "")) return;
        _matchedFor = _highlight ?? "";
        _matchCount = 0;
        _matchShare = 0;
        for (int i = 0; i < _nodes.Length; i++)
        {
            bool match = _highlight is not null && _names[i].Contains(_highlight, StringComparison.OrdinalIgnoreCase);
            _matches[i] = match;
            if (!match) continue;
            _matchCount++;
            bool inside = false;
            for (int p = _parent[i]; p >= 0 && !inside; p = _parent[p]) inside = _matches[p];
            if (!inside) _matchShare += _width[i];
        }
    }

    // ── Zoom ──

    private bool IsAncestor(int a, int of)
    {
        for (int p = of; p >= 0; p = _parent[p])
            if (p == a) return true;
        return false;
    }

    /// <summary>Zooms the view to frame <paramref name="index"/>'s width.</summary>
    private void ZoomTo(int index, bool animate)
    {
        EnsureTree();
        if (index < 0 || index >= _nodes.Length || _width[index] <= 0) return;
        _zoom = index;
        double toStart = _start[index], toEnd = _start[index] + _width[index];
        _tween.Cancel();
        if (!animate || (_reducedMotion ?? Animate.ReducedMotion) || !IsMounted)
        {
            _viewStart = toStart;
            _viewEnd = toEnd;
            MarkPaintDirty();
            return;
        }
        double fromStart = _viewStart, fromEnd = _viewEnd;
        _tween = Animate.Value(0f, 1f, t =>
        {
            _viewStart = fromStart + (toStart - fromStart) * t;
            _viewEnd = fromEnd + (toEnd - fromEnd) * t;
            MarkPaintDirty();
        }).Duration(0.25f).Ease(Easing.EaseOutCubic).Essential().Start();   // asked above
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (!_zoomedOnce && SelectedIndex >= 0) ZoomTo(SelectedIndex, animate: false);
        _zoomedOnce = true;
    }

    protected override void OnUnmounted()
    {
        _tween.Cancel();
        base.OnUnmounted();
    }

    // ── Layout and drawing ──

    private float RowHeight => Theme.FlameRowHeight;

    /// <summary>One device pixel in layout units: a frame narrower than this is not drawn.</summary>
    private float DevicePixel => OverlayHost is IDisplayScaleHost { DisplayScale: > 0f and var s } ? 1 / s : 1;

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        EnsureTree();
        float width = float.IsFinite(availableWidth) ? Math.Max(160, availableWidth) : 480;
        return new Size(width, Theme.Padding * 2 + Math.Max(1, _maxDepth + 1) * RowHeight);
    }

    private Size ContentSize => new(Layout.AbsoluteContentBox.Width, Layout.AbsoluteContentBox.Height);

    private float PlotLeft => Theme.Padding;

    private float PlotWidth(Size size) => Math.Max(1, size.Width - 2 * Theme.Padding);

    /// <summary>Frame <paramref name="i"/>'s box in content coordinates under the current view,
    /// cut to the plot; zero wide when it is outside the view.</summary>
    private Rect FrameRect(int i, Size size)
    {
        double span = Math.Max(1e-12, _viewEnd - _viewStart);
        float w = PlotWidth(size);
        double x0 = (_start[i] - _viewStart) / span, x1 = (_start[i] + _width[i] - _viewStart) / span;
        float left = PlotLeft + (float)Math.Clamp(x0, 0, 1) * w, right = PlotLeft + (float)Math.Clamp(x1, 0, 1) * w;
        return new Rect(left, Theme.Padding + _depth[i] * RowHeight, Math.Max(0, right - left), RowHeight);
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        _page = theme.Background;
        base.ApplyTheme(theme);
    }

    private (Color Fill, Color Text) Colors(int i, bool faded)
    {
        if (!ReferenceEquals(_colorTheme, Theme))
        {
            _colorTheme = Theme;
            _colors.Clear();
        }
        bool caller = _zoom > 0 && i != _zoom && IsAncestor(i, _zoom);
        int shade = _depth[i] % 4;
        var key = (_colorIndex[i] % Math.Max(1, Theme.Series.Count), shade, faded || caller);
        if (_colors.TryGetValue(key, out var cached)) return cached;
        var hue = Theme.SeriesColor(key.Item1);
        bool darkPage = ColorContrast.Luminance(_page) < 0.4;
        var fill = ChartColors.Mix(hue, darkPage ? Color.Black : Color.White, shade * 0.1);
        if (key.Item3) fill = ChartColors.Mix(fill, _page, 0.7);
        var text = ColorContrast.Ratio(fill, Color.Black) >= ColorContrast.Ratio(fill, Color.White) ? new Color(15, 23, 42) : Color.White;
        if (key.Item3) text = ChartColors.Mix(text, fill, 0.35);
        return _colors[key] = (fill, text);
    }

    private protected override void Draw(IRenderContext ctx, ICanvasDrawingContext c, Point origin, Size size)
    {
        EnsureTree();
        EnsureMatches();
        if (_nodes.Length == 0 || _total[0] <= 0) return;
        float rowH = RowHeight;
        int firstRow = 0, lastRow = _maxDepth;
        if (ctx.ClipBounds is { } clip)
        {
            float top = clip.Y - origin.Y - Theme.Padding, bottom = clip.Bottom - origin.Y - Theme.Padding;
            firstRow = Math.Max(0, (int)MathF.Floor(top / rowH));
            lastRow = Math.Min(_maxDepth, (int)MathF.Floor(bottom / rowH));
        }
        var label = ResolvedInherited with
        {
            FontSize = Theme.TickFontSize,
            FontWeight = FontWeight.Regular,
            TextAlign = TextAlign.Start,
        };
        float minLabel = Theme.TickFontSize * 2.4f + 8;
        float textTop = (rowH - Theme.TickFontSize * 1.35f) / 2;
        bool searching = _highlight is not null;
        int selected = SelectedIndex;
        double span = Math.Max(1e-12, _viewEnd - _viewStart);
        float plotW = PlotWidth(size);
        float pixel = DevicePixel;

        for (int d = firstRow; d <= lastRow; d++)
        {
            var level = _byDepth[d];
            for (int k = FirstVisible(level); k < level.Length; k++)
            {
                int i = level[k];
                if (_start[i] >= _viewEnd) break;
                double x0 = (_start[i] - _viewStart) / span * plotW, x1 = (_start[i] + _width[i] - _viewStart) / span * plotW;
                if (x1 - x0 < pixel) continue;
                var r = FrameRect(i, size);
                if (r.Width < pixel) continue;
                var (fill, text) = Colors(i, searching && !_matches[i]);
                var box = new Rect(r.X, r.Y, Math.Max(1, r.Width - (r.Width > 3 ? 1 : 0)), rowH - 1);
                c.DrawRect(box, fill);
                if (box.Width >= minLabel)
                    ctx.DrawText(_names[i], new Rect(origin.X + box.X + 4, origin.Y + box.Y + textTop, box.Width - 8, rowH),
                        label with { TextColor = text }, TextOverflow.Ellipsis, 1);
                if (i == HoveredPoint || i == selected || (HasFocus && i == CurrentPoint))
                    DrawStates(c, i, box, 1);
            }
        }
    }

    /// <summary>The first frame in <paramref name="level"/> that ends past the view's start.</summary>
    private int FirstVisible(int[] level)
    {
        int lo = 0, hi = level.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            int i = level[mid];
            if (_start[i] + _width[i] <= _viewStart) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    // ── Points ──

    private protected override int PointCount { get { EnsureTree(); return _nodes.Length; } }

    /// <summary>In per cent, written as the weights beside it are.</summary>
    private string Share(double weight) => _total.Length == 0 || _total[0] <= 0
        ? "0 %"
        : (weight / _total[0] * 100).ToString(weight / _total[0] < 0.1 ? "0.0" : "0", _units?.CultureOverride ?? CultureInfo.CurrentCulture) + " %";

    private string Weights(int i)
    {
        string total = Share(_total[i]), self = Share(_selfWeight[i]);
        return _units is null ? ChartStrings.Current.FrameShares(total, self)
            : ChartStrings.Current.FrameWeights(_units.FormatValue(_total[i]), total, _units.FormatValue(_selfWeight[i]), self);
    }

    private protected override string PointLabel(int index)
    {
        EnsureTree();
        return index < 0 || index >= _nodes.Length ? "" : $"{_names[index]}: {Weights(index)}";
    }

    private protected override Rect PointRect(int index)
    {
        EnsureTree();
        return index < 0 || index >= _nodes.Length ? default : FrameRect(index, ContentSize);
    }

    private protected override bool PointsRunDown => true;

    private protected override int PointAt(Point local)
    {
        EnsureTree();
        var size = ContentSize;
        float plotW = PlotWidth(size);
        if (_nodes.Length == 0 || local.X < PlotLeft || local.X >= PlotLeft + plotW) return -1;
        // The frame under the point, or the nearest whose target the point is in: a narrow frame's, or one
        // in the row above or below, where the point's own row has none.
        const float reach = HitTester.MinTarget / 2;
        float pixel = DevicePixel, distance = float.MaxValue;
        int nearest = -1;
        double from = _viewStart + (local.X - reach - PlotLeft) / plotW * (_viewEnd - _viewStart);
        int first = Math.Max(0, (int)MathF.Floor((local.Y - reach - Theme.Padding) / RowHeight));
        int last = Math.Min(_maxDepth, (int)MathF.Floor((local.Y + reach - Theme.Padding) / RowHeight));
        for (int d = first; d <= last; d++)
        {
            var level = _byDepth[d];
            int lo = 0, hi = level.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                if (_start[level[mid]] + _width[level[mid]] <= from) lo = mid + 1;
                else hi = mid;
            }
            for (; lo < level.Length; lo++)
            {
                var box = FrameRect(level[lo], size);
                if (box.X > local.X + reach) break;
                if (box.Width < pixel || !HitTester.Widened(box).Contains(local)) continue;
                float dx = Math.Max(0, Math.Max(box.X - local.X, local.X - box.Right));
                float dy = Math.Max(0, Math.Max(box.Y - local.Y, local.Y - box.Bottom));
                // A point on the edge two frames share is the later one's, as its left and top edges are its own.
                if (dx * dx + dy * dy > distance) continue;
                nearest = level[lo];
                distance = dx * dx + dy * dy;
            }
        }
        return nearest;
    }

    private protected override int Step(int current, KeyCode key)
    {
        EnsureTree();
        switch (key)
        {
            case KeyCode.Up: return _parent[current] >= 0 ? _parent[current] : current;
            case KeyCode.Down: return _heaviest[current] >= 0 && _width[_heaviest[current]] > 0 ? _heaviest[current] : current;
            case KeyCode.Left:
            case KeyCode.Right:
            {
                var level = _byDepth[_depth[current]];
                int at = Array.IndexOf(level, current);
                int step = key == KeyCode.Left ? -1 : 1;
                for (int k = at + step; k >= 0 && k < level.Length; k += step)
                    if (_width[level[k]] > 0) return level[k];
                return current;
            }
            default: return current;
        }
    }

    private protected override int HomePoint(int current) => 0;

    private protected override int EndPoint(int current)
    {
        EnsureTree();
        int i = Math.Max(0, current);
        while (_heaviest[i] >= 0 && _width[_heaviest[i]] > 0) i = _heaviest[i];
        return i;
    }

    private protected override bool OnChartKey(KeyDownEvent e)
    {
        if (e.Key != KeyCode.Backspace || e.Modifiers != KeyModifiers.None) return false;
        EnsureTree();
        if (_zoom <= 0) return false;
        ZoomTo(_parent[_zoom], animate: true);
        return true;
    }

    private protected override void CurrentChanged(int index)
    {
        // A frame the keys reach outside the view: zoom out to the frame holding both.
        if (index >= 0 && index < _nodes.Length && !IsAncestor(index, _zoom) && !IsAncestor(_zoom, index))
        {
            int common = _zoom;
            while (common > 0 && !IsAncestor(common, index)) common = _parent[common];
            ZoomTo(common, animate: true);
        }
        RefreshItems();
    }

    private protected override int SelectedPoint => SelectedIndex;

    private protected override void SelectPoint(int index)
    {
        EnsureTree();
        if (index < 0 || index >= _nodes.Length) return;
        ZoomTo(index, animate: true);
        _onSelect?.Invoke(_nodes[index]);
    }

    private protected override string Describe()
    {
        EnsureTree();
        return ChartStrings.Current.FlameGraph(_nodes.Length, Levels, _units?.FormatValue(_total[0]));
    }

    // ── Screen readers: the path to the focused frame and its callees ──

    private int FocusedFrame => CurrentPoint >= 0 ? CurrentPoint : SelectedIndex >= 0 ? SelectedIndex : 0;

    private void EnsureItems()
    {
        EnsureTree();
        int focus = FocusedFrame;
        if (_itemsFor == focus && _itemsVersion == _version) return;
        _itemsFor = focus;
        _itemsVersion = _version;
        _items.Clear();
        if (_nodes.Length == 0) return;
        for (int p = focus; p >= 0; p = _parent[p]) _items.Add(p);
        _items.Reverse();
        for (int i = focus + 1; i < _nodes.Length && _depth[i] > _depth[focus]; i++)
            if (_parent[i] == focus) _items.Add(i);
    }

    private void RefreshItems()
    {
        int before = _items.Count;
        EnsureItems();
        if (_items.Count != before) NotifyAccessibilityPropertyChanged(AccessibilityProperties.ItemCount);
    }

    private protected override int ItemCount { get { EnsureItems(); return _items.Count; } }

    private protected override int ItemPoint(int item) { EnsureItems(); return item >= 0 && item < _items.Count ? _items[item] : -1; }

    private protected override int PointItem(int index) { EnsureItems(); return _items.IndexOf(index); }

    private protected override string ItemLabel(int item)
    {
        int i = ItemPoint(item);
        return i < 0 ? "" : ChartStrings.Current.FrameAtLevel(_names[i], _depth[i] + 1, Weights(i));
    }

    // ── Rebuilds ──

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(FlameGraphElement<T>);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not FlameGraphElement<T> s) return;
        int oldCount = PointCount;
        int oldSelected = SelectedIndex;
        int oldLevels = Levels;
        bool sameTree = EqualityComparer<T>.Default.Equals(_root, s._root) && ReferenceEquals(_children, s._children);
        bool sameData = sameTree && ReferenceEquals(_name, s._name) && ReferenceEquals(_weight, s._weight)
            && ReferenceEquals(_self, s._self) && ReferenceEquals(_colorBy, s._colorBy);
        _root = s._root;
        _children = s._children;
        _name = s._name;
        _weight = s._weight;
        _self = s._self;
        _colorBy = s._colorBy;
        _units = s._units;
        _highlight = s._highlight;
        _selected = s._selected;
        _hasSelected = s._hasSelected;
        _onSelect = s._onSelect;
        _reducedMotion = s._reducedMotion;
        if (!sameTree)
        {
            // A new profile starts zoomed out, or at its selection.
            _version++;
            _zoom = 0;
            _tween.Cancel();
            _viewStart = 0;
            _viewEnd = 1;
            if (SelectedIndex >= 0) ZoomTo(SelectedIndex, animate: false);
        }
        else
        {
            // The same tree, the zoom kept. New selectors (a lambda that captures is new each
            // build) are read again; the same ones are not, so a rebuild costs nothing here.
            if (!sameData) _version++;
            EnsureTree();
            _selectedVersion = -1;
            if (SelectedIndex >= 0 && SelectedIndex != oldSelected) ZoomTo(SelectedIndex, animate: true);
        }
        _matchedFor = null;
        if (Levels != oldLevels) MarkLayoutDirty();
        DataChanged(oldCount);
        RefreshItems();
    }
}
