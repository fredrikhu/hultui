using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>
/// What every chart with points shares (CHARTS.md §5, §6): one tab stop whose arrow keys move
/// between points, a hover highlight with a tooltip, click or Enter to select, and its points
/// published to screen readers as list items (<see cref="IAccessibleItemSource"/>), read lazily
/// by index. A chart keeps only what is transient: the hovered and the keyboard's point. The
/// data and the selection stay in the app, which a rebuild patches back in.
/// </summary>
public abstract class ChartElement : Element, IAccessibleItemSource
{
    private int _hovered = -1;
    private int _current = -1;
    private bool _focused;
    private OverlayHandle _tooltip;
    private int _tooltipPoint = -1;
    private bool _tooltipHeld;   // not shown for a popup that was open
    private TooltipElement? _tip;
    private Point? _pointer;   // in the window, while it is what shows the tooltip
    private bool _autoDescription;

    private protected ChartElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = false;   // the ring is on the point
        OnOwn<PointerMoveEvent>(e => SetHovered(PointAt(e.LocalPosition), e.LocalPosition));
        OnOwn<PointerLeaveEvent>(_ => SetHovered(-1, null));
        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<KeyDownEvent>(OnKeyDown);
        OnOwn<FocusEvent>(_ =>
        {
            _focused = true;
            if (_current < 0 || _current >= PointCount) _current = SelectedPoint >= 0 ? SelectedPoint : (PointCount > 0 ? 0 : -1);
            MarkPaintDirty();
        });
        OnOwn<BlurEvent>(_ =>
        {
            _focused = false;
            if (_tooltipPoint == _current && _hovered < 0) HideTooltip();
            MarkPaintDirty();
        });
    }

    /// <summary>This chart's own look over the theme's (<see cref="ChartTheme.Resolve"/>).</summary>
    public ChartStyle? Style { get; set; }

    /// <summary>The theme the chart was last styled with, this chart's <see cref="Style"/> laid over it.</summary>
    protected ChartTheme Theme { get; private set; } = new();

    /// <summary>The window's tooltip look, which the chart's tooltip shares.</summary>
    private protected TooltipTheme TooltipTheme { get; private set; } = new();

    /// <summary>The point under the pointer, or -1.</summary>
    public int HoveredPoint => _hovered;

    /// <summary>The point the arrow keys are on, or -1 before the chart first has focus.</summary>
    public int CurrentPoint => _current;

    /// <summary>Whether the chart has the keyboard focus, so it rings its current point.</summary>
    protected bool HasFocus => _focused;

    // ── What a kind of chart answers ──

    /// <summary>How many points the chart has, over all its series.</summary>
    private protected abstract int PointCount { get; }

    /// <summary>What point <paramref name="index"/> is, as a tooltip shows it and a screen reader
    /// reads it: "JsonSerialize, 1.24 µs ± 0.03 µs".</summary>
    private protected abstract string PointLabel(int index);

    /// <summary>Where point <paramref name="index"/> is, in the content box's own coordinates: the
    /// box a screen reader outlines, and what the tooltip is placed against.</summary>
    private protected abstract Rect PointRect(int index);

    /// <summary>Where the tooltip of point <paramref name="index"/> hangs from, in content-box
    /// coordinates: its top-left corner goes just below. Below the point's box by default.</summary>
    private protected virtual Point TooltipAnchor(int index)
    {
        var r = PointRect(index);
        return new Point(r.X, r.Bottom);
    }

    /// <summary>Whether the pointer goes down the chart from one point to the next, as over rows of bars, rather
    /// than along it: the tooltip opens beside the pointer then, not under it.</summary>
    private protected virtual bool PointsRunDown => false;

    /// <summary>The point at <paramref name="local"/> (content-box coordinates), or -1.</summary>
    private protected abstract int PointAt(Point local);

    /// <summary>Where an arrow key goes from <paramref name="current"/>; the same index for a key
    /// this chart does not move on.</summary>
    private protected abstract int Step(int current, KeyCode key);

    /// <summary>The selected point, or -1.</summary>
    private protected abstract int SelectedPoint { get; }

    /// <summary>Hands point <paramref name="index"/> to the app's select callback.</summary>
    private protected abstract void SelectPoint(int index);

    /// <summary>A sentence for screen readers when the app gives no description.</summary>
    private protected abstract string Describe();

    /// <summary>Where Home goes from <paramref name="current"/>: the first point by default.</summary>
    private protected virtual int HomePoint(int current) => 0;

    /// <summary>Where End goes from <paramref name="current"/>: the last point by default.</summary>
    private protected virtual int EndPoint(int current) => PointCount - 1;

    /// <summary>A key this kind of chart handles before the shared ones (the flame graph's
    /// Backspace); true when it did.</summary>
    private protected virtual bool OnChartKey(KeyDownEvent e) => false;

    /// <summary>Called when the keyboard's point moves to <paramref name="index"/>.</summary>
    private protected virtual void CurrentChanged(int index) { }

    // What screen readers are given. Every point by default; a chart with too many to list (the
    // flame graph) publishes a window of them and maps between the two.

    /// <summary>How many items screen readers are given.</summary>
    private protected virtual int ItemCount => PointCount;

    /// <summary>The point item <paramref name="item"/> is.</summary>
    private protected virtual int ItemPoint(int item) => item;

    /// <summary>The item point <paramref name="index"/> is, or -1 when it is not published.</summary>
    private protected virtual int PointItem(int index) => index;

    /// <summary>What item <paramref name="item"/> reads as: its point's label by default.</summary>
    private protected virtual string ItemLabel(int item) => PointLabel(ItemPoint(item));

    /// <summary>Draws the chart into its content box: <paramref name="canvas"/> draws in
    /// content-box coordinates, <paramref name="ctx"/> (for text with an ellipsis) in window
    /// coordinates offset by <paramref name="origin"/>.</summary>
    private protected abstract void Draw(IRenderContext ctx, ICanvasDrawingContext canvas, Point origin, Size size);

    // ── Theme, layout and drawing ──

    protected internal override void ApplyTheme(Theme theme)
    {
        var resolved = theme.Get<ChartTheme>().Resolve(Style);
        bool resized = resolved.BarBand != Theme.BarBand || resolved.GroupHeading != Theme.GroupHeading
            || resolved.Padding != Theme.Padding || resolved.TickFontSize != Theme.TickFontSize
            || resolved.LabelFontSize != Theme.LabelFontSize || resolved.FlameRowHeight != Theme.FlameRowHeight;
        Theme = resolved;
        TooltipTheme = theme.Tooltip;
        if (resized) MarkLayoutDirty();
        MarkPaintDirty();
    }

    /// <summary>Unbounded: error bars and markers at the plot's edge may reach past the box.</summary>
    public override Rect? PaintBounds(IRenderContext ctx) => null;

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        var box = Layout.AbsoluteContentBox;
        if (box.Width <= 0 || box.Height <= 0) return;
        var canvas = ctx.CreateCanvasContext(box);
        try
        {
            if (Theme.Background.A > 0) canvas.DrawRect(new Rect(0, 0, box.Width, box.Height), Theme.Background);
            Draw(ctx, canvas, new Point(box.X, box.Y), new Size(box.Width, box.Height));
        }
        finally
        {
            canvas.PopAll();
        }
    }

    /// <summary>Draws the hover tint, the focus ring and the selection ring over point
    /// <paramref name="index"/>'s <paramref name="rect"/>, as a chart's own drawing asks.</summary>
    private protected void DrawStates(ICanvasDrawingContext c, int index, Rect rect, float radius)
    {
        var r = new CornerRadius(radius);
        if (index == _hovered) c.DrawRoundedRect(rect, r, Theme.HoverColor);
        if (index == SelectedPoint) c.DrawRoundedRectStroke(Grow(rect, 1.5f), r, Theme.SelectedColor, 2f);
        if (_focused && index == _current) c.DrawRoundedRectStroke(Grow(rect, 3f), r, Theme.FocusColor, 2f);
    }

    private protected static Rect Grow(Rect r, float d) => new(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);

    protected override void OnMounted()
    {
        base.OnMounted();
        if (AccessibleDescription is null) _autoDescription = true;
        RefreshDescription();
    }

    protected override void OnUnmounted()
    {
        HideTooltip();
        base.OnUnmounted();
    }

    internal override void PatchFrom(Element source)
    {
        // The app's description, or ours: the rebuilt twin's is null when the app gave none.
        _autoDescription = source.AccessibleDescription is null;
        base.PatchFrom(source);
        if (source is ChartElement chart)
        {
            if (!ReferenceEquals(Style, chart.Style))
            {
                Style = chart.Style;
                if (OverlayHost?.ActiveTheme is { } theme) ApplyTheme(theme);
            }
        }
    }

    /// <summary>After a patch copied new data in: keep the hovered and current points in range,
    /// tell readers the count, and describe the chart again.</summary>
    private protected void DataChanged(int oldCount)
    {
        int count = PointCount;
        if (_hovered >= count) _hovered = -1;
        if (_current >= count) _current = count - 1;
        if (_tooltipPoint >= count) HideTooltip();
        else if (_tooltipPoint >= 0) ShowTooltip(_tooltipPoint);
        if (count != oldCount) NotifyAccessibilityPropertyChanged(AccessibilityProperties.ItemCount);
        RefreshDescription();
        MarkPaintDirty();
    }

    internal override void OnStringsChanged() => RefreshDescription();

    private void RefreshDescription()
    {
        if (_autoDescription) AccessibleDescription = Describe();
    }

    // ── Pointer and keys ──

    private void OnPointerDown(PointerDownEvent e)
    {
        if (e.Button != PointerEvent.LeftButton) return;
        int index = PointAt(e.LocalPosition);
        if (index < 0) return;
        if (index != _current) { _current = index; CurrentChanged(index); }
        SetHovered(index, e.LocalPosition);   // through the tooltip of another point
        SelectPoint(index);
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
    }

    private void OnKeyDown(KeyDownEvent e)
    {
        int count = PointCount;
        if (count == 0) return;
        int from = _current < 0 || _current >= count ? 0 : _current;
        int to;
        if (OnChartKey(e)) { e.Handled = true; return; }
        switch (e.Key)
        {
            case KeyCode.Home: to = HomePoint(from); break;
            case KeyCode.End: to = EndPoint(from); break;
            case KeyCode.Enter:
            case KeyCode.Space:
                SetCurrent(from);
                SelectPoint(from);
                MarkPaintDirty();
                e.Handled = true;
                return;
            default:
                to = Step(from, e.Key);
                if (to == from && _current == from) return;
                break;
        }
        SetCurrent(Math.Clamp(to, 0, count - 1));
        e.Handled = true;
    }

    /// <summary>Moves the keyboard's point to <paramref name="index"/>, revealing it and showing
    /// its tooltip.</summary>
    private protected void SetCurrent(int index)
    {
        if (index == _current) return;
        _current = index;
        CurrentChanged(index);
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
        RevealPoint(index);
        _pointer = null;
        ShowTooltip(index);
    }

    /// <summary>Scrolls the nearest scroll view above the chart the least that shows point
    /// <paramref name="index"/> whole: a long bar chart in a scrolled page follows the keys.</summary>
    private void RevealPoint(int index)
    {
        var rect = PointRect(index);
        for (var p = Parent; p is not null; p = p.Parent)
        {
            if (p is not ScrollViewElement view) continue;
            // Layout boxes are unscrolled, so the gap from the view's top is the offset in its content.
            float top = Layout.AbsoluteContentBox.Y + rect.Y - view.Layout.AbsoluteContentBox.Y;
            view.ScrollRangeIntoView(top, rect.Height);
            float left = Layout.AbsoluteContentBox.X + rect.X - view.Layout.AbsoluteContentBox.X;
            view.ScrollRangeIntoViewHorizontal(left, rect.Width);
            return;
        }
    }

    /// <param name="index">The point under the pointer, or -1.</param>
    /// <param name="at">Where the pointer is in the content box, or null when it has left the chart.</param>
    private void SetHovered(int index, Point? at)
    {
        if (index == _hovered && !(_tooltipHeld && index >= 0)) return;
        var content = WindowContentBox;
        _pointer = at is { } p ? new Point(content.X + p.X, content.Y + p.Y) : null;
        if (index != _hovered)
        {
            _hovered = index;
            MarkPaintDirty();
        }
        if (index >= 0) ShowTooltip(index);
        else HideTooltip();
    }

    // ── Tooltip ──

    private void ShowTooltip(int index)
    {
        if (OverlayHost is not { } host || index < 0 || index >= PointCount) return;
        HideTooltip();
        // Over a menu, or a popover on the chart, it would cover what was opened and take its Escape.
        if (host.HasPopupOpen(this))
        {
            _tooltipHeld = true;
            return;
        }
        var tt = TooltipTheme;
        var tip = new TooltipElement(PointLabel(index), tt);
        var at = TooltipAnchor(index);
        var content = WindowContentBox;
        float x = content.X + at.X;
        float y = content.Y + at.Y + tt.Gap;
        var rect = PointRect(index);
        var point = new Rect(content.X + rect.X, content.Y + rect.Y, rect.Width, rect.Height);
        var pointer = _pointer;
        // Escape closes it in the window, wherever the focus is: the pointer may be all that opened it.
        _tooltip = host.ShowTooltip(tip, (size, window) => ClearOf(pointer, new Rect(
            Math.Max(0f, Math.Min(x, window.Width - size.Width)),
            Math.Max(0f, Math.Min(y, window.Height - size.Height)), size.Width, size.Height), point, window),
            onDismissed: ForgetTooltip);
        _tip = tip;
        _tooltipPoint = index;
    }

    /// <summary>Where a tooltip that would go in <paramref name="box"/> goes, out of the way of
    /// <paramref name="pointer"/>. It holds a pointer that comes onto it (<see cref="HoldsHover"/>), so one that
    /// goes on to the next point must not meet it: over rows it is beside the pointer, and elsewhere above the
    /// point where the pointer is below it.</summary>
    private Point ClearOf(Point? pointer, Rect box, Rect point, Size window)
    {
        if (pointer is not { } p || p.X < box.X - PointerRoom || p.X > box.Right + PointerRoom) return new Point(box.X, box.Y);
        if (PointsRunDown)
        {
            float right = p.X + PointerRoom, left = p.X - PointerRoom - box.Width;
            return new Point(right + box.Width <= window.Width ? right : left >= 0f ? left : box.X, box.Y);
        }
        float above = point.Y - TooltipTheme.Gap - box.Height;
        return new Point(box.X, p.Y >= point.Bottom && above >= 0f ? above : box.Y);
    }
    private const float PointerRoom = 12f;

    /// <summary>The pointer is on the tooltip, or between it and its point.</summary>
    internal override bool HoldsHover(Point window)
    {
        if (!_tooltip.IsValid || _tip is not { } tip) return false;
        var box = tip.WindowBorderBox;
        var point = PointRect(_tooltipPoint);
        float from = WindowContentBox.Y + point.Y, to = from + point.Height;
        float top = box.Y >= to ? to : box.Y, bottom = box.Bottom <= from ? from : box.Bottom;
        return new Rect(box.X, top, box.Width, bottom - top).Contains(window);
    }

    private void HideTooltip()
    {
        if (_tooltip.IsValid && OverlayHost is { } host) host.CloseOverlay(_tooltip);
        ForgetTooltip();
    }

    private void ForgetTooltip()
    {
        _tooltip = default;
        _tip = null;
        _tooltipPoint = -1;
        _tooltipHeld = false;
    }

    /// <summary>The point the tooltip shows, or -1 when none is open.</summary>
    public int TooltipPoint => _tooltip.IsValid ? _tooltipPoint : -1;

    /// <summary>The text of the open tooltip, or null.</summary>
    public string? TooltipLabel => TooltipPoint >= 0 ? PointLabel(TooltipPoint) : null;

    // ── Screen readers ──

    int IAccessibleItemSource.ItemCount => ItemCount;

    float IAccessibleItemSource.ItemHeight => Theme.BarBand;

    Rect? IAccessibleItemSource.ItemRect(int index) =>
        index >= 0 && index < ItemCount ? PointRect(ItemPoint(index)) : null;

    int IAccessibleItemSource.SelectedIndex => SelectedPoint < 0 ? -1 : PointItem(SelectedPoint);

    int IAccessibleItemSource.CurrentIndex
    {
        get
        {
            int point = _current >= 0 ? _current : SelectedPoint;
            return point < 0 ? -1 : PointItem(point);
        }
    }

    string? IAccessibleItemSource.GetItemLabel(int index) =>
        index >= 0 && index < ItemCount ? ItemLabel(index) : null;

    void IAccessibleItemSource.ActivateItem(int index)
    {
        if (index < 0 || index >= ItemCount) return;
        index = ItemPoint(index);
        if (index != _current) { _current = index; CurrentChanged(index); }
        SelectPoint(index);
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
    }
}
