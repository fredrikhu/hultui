using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Diagrams.Edges;

namespace HultUI.Diagrams;

// The elements a surface is made of, under the one that carries the camera (DIAGRAMS.md §3): the
// edge layer, then the container frames, each holding its title, its child frames and its nodes'
// hosts, then the selection ring and the tick placement waits for. All absolutely placed.

/// <summary>Places a child absolutely in its parent's content box, and sizes it.</summary>
internal static class Place
{
    public static void At(Element e, float x, float y)
    {
        var p = e.Position;
        var left = Dimension.Px(x);
        var top = Dimension.Px(y);
        if (p.Type == PositionType.Absolute && p.Left == left && p.Top == top) return;
        p.Type = PositionType.Absolute;
        p.Left = left;
        p.Top = top;
        e.MarkLayoutDirty();
    }

    public static void Size(Element e, float width, float height)
    {
        var w = Dimension.Px(width);
        var h = Dimension.Px(height);
        if (e.Box.Width == w && e.Box.Height == h) return;
        e.Box.Width = w;
        e.Box.Height = h;
        e.MarkLayoutDirty();
    }
}

/// <summary>Holds one item's element (a node's, or a container's title) and tells the surface its
/// size whenever layout gives it a new one.</summary>
internal sealed class ItemHost : Element
{
    public ItemHost(DiagramSurfaceElement surface, string id, bool title)
    {
        ItemId = id;
        IsTitle = title;
        Position.Type = PositionType.Absolute;
        OnOwn<LayoutChangedEvent>(e =>
        {
            if (e.SizeChanged) surface.Measured(this, new Size(e.Box.Width, e.Box.Height));
        });
        if (title) return;
        // A node is a focus target: Tab reaches the one stop the surface keeps, the arrows the rest.
        Role = AccessibilityRole.ListItem;
        IsFocusable = true;
        TabIndex = -1;
        ShowsFocusVisual = true;
        OnOwn<FocusEvent>(_ => surface.HostFocused(this));
    }

    /// <summary>The node's or container's id.</summary>
    public string ItemId { get; }

    public bool IsTitle { get; }

    public Element? Content => Children.Count > 0 ? Children[0] : null;

    /// <summary>Patches the element there with <paramref name="incoming"/>, or puts it there
    /// instead when the two are not the same kind.</summary>
    public void Show(Element incoming)
    {
        var current = Content;
        if (current is not null && HultUI.Core.Components.TreeDiffer.TryPatch(current, incoming)) return;
        if (current is not null) RemoveChild(current);
        InsertChild(0, incoming);   // before the stop of an edge the keys are on
    }
}

/// <summary>A container's frame: its tinted box, with its title, child frames and nodes in it. A
/// group to a screen reader, named by its title.</summary>
internal sealed class FrameElement : Element
{
    private DiagramTheme _theme = new();

    public FrameElement(DiagramSurfaceElement surface, string id)
    {
        ContainerId = id;
        Title = new ItemHost(surface, id, title: true);
        Position.Type = PositionType.Absolute;
        Role = AccessibilityRole.Group;
        // Reached with the arrows, where its title is; Space and Enter go to the app.
        IsFocusable = true;
        TabIndex = -1;
        ShowsFocusVisual = true;
        AddChild(Title);
    }

    public string ContainerId { get; }

    public ItemHost Title { get; }

    protected internal override void ApplyTheme(Theme theme)
    {
        _theme = theme.Get<DiagramTheme>();
        MarkPaintDirty();
    }

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        var b = Layout.AbsoluteBorderBox;
        if (b.Width <= 0 || b.Height <= 0) return;
        ctx.DrawRoundedRect(b, new CornerRadius(_theme.FrameRadius), _theme.FrameFill, _theme.FrameBorder, new Thickness(1));
    }
}

/// <summary>The edges: their lines and arrowheads under everything else, or (<c>labels</c>) their
/// counts over the frames, where a frame's fill or title cannot cover them. Not hit by the pointer:
/// the surface finds the edge under it (<see cref="DiagramSurfaceElement.EdgeAt"/>).</summary>
internal sealed class EdgeLayerElement : Element
{
    /// <summary>How wide the ring is on each side of the edge that has the focus, in the window's units
    /// when the diagram is zoomed out: scaled with it, the ring of a large diagram would not be seen.</summary>
    private const float RingWidth = 2;

    private readonly DiagramSurfaceElement _surface;
    private readonly bool _labels;
    private DiagramTheme _theme = new();
    private Color _ring;
    private CanvasPath?[] _arrows = [];
    private RoutedEdge[]? _arrowsFor;
    private string?[] _counts = [];

    public EdgeLayerElement(DiagramSurfaceElement surface, bool labels)
    {
        _surface = surface;
        _labels = labels;
        Position.Type = PositionType.Absolute;
        IsHitTestVisible = false;
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        _theme = theme.Get<DiagramTheme>();
        _ring = theme.FocusRing;
        MarkPaintDirty();
    }

    /// <summary>The counts are written once per route: written again in the new culture.</summary>
    internal override void OnStringsChanged() => Array.Clear(_counts);

    public override Rect? PaintBounds(IRenderContext ctx) => Layout.AbsoluteBorderBox;

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        if (_surface.ShownEdges is not { } shown || shown.Routes.Length != shown.View.Edges.Count) return;
        var (view, routes, skeleton) = shown;
        var box = Layout.AbsoluteContentBox;
        var c = ctx.CreateCanvasContext(box);
        try
        {
            float m = _surface.Margin;
            c.PushTransform(System.Numerics.Matrix3x2.CreateTranslation(m, m));
            if (!ReferenceEquals(_arrowsFor, routes))
            {
                _arrowsFor = routes;
                _arrows = new CanvasPath?[routes.Length];
                _counts = new string?[routes.Length];
            }
            var label = ResolvedInherited with
            {
                FontSize = _theme.LabelFontSize,
                TextColor = _theme.LabelText,
                FontWeight = FontWeight.Regular,
                TextAlign = TextAlign.Start,
            };
            var focused = _surface.FocusedEdge;
            float ring = RingWidth / MathF.Min(1, _surface.Camera.Scale);
            // The faded ones first, then the skeleton's over them, then the highlighted over all.
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < routes.Length; i++)
                {
                    var edge = view.Edges[i];
                    bool strong = skeleton[i];
                    bool? lit = _surface.IsHighlighted(edge);
                    if ((lit == true ? 2 : strong ? 1 : 0) != pass) continue;
                    var route = routes[i];
                    float width = Width(edge.Count);
                    var color = lit == true ? _theme.HighlightColor : strong ? _theme.EdgeColor : Fade(_theme.EdgeColor, _theme.FadedOpacity);
                    if (lit == false) color = Fade(color, _theme.DimmedOpacity);
                    if (!_labels)
                    {
                        var stroke = _surface.EdgeLookOf(edge) switch
                        {
                            EdgeLook.Dashed => StrokeStyle.Dashed(width, 6, 4) with { Join = LineJoin.Round },
                            EdgeLook.Dotted => StrokeStyle.Dotted(width) with { Join = LineJoin.Round },
                            _ => new StrokeStyle(width) { Cap = LineCap.Round, Join = LineJoin.Round },
                        };
                        var arrow = _arrows[i] ??= Arrow(route, width);
                        // The focus ring of an edge runs along its line and round its arrowhead.
                        if (focused is { } f && edge.From == f.From && edge.To == f.To)
                        {
                            c.StrokePath(route.Path, _ring, new StrokeStyle(width + 2 * ring) { Cap = LineCap.Round, Join = LineJoin.Round });
                            c.StrokePath(arrow, _ring, new StrokeStyle(2 * ring) { Join = LineJoin.Round });
                        }
                        c.StrokePath(route.Path, color, stroke);
                        c.FillPath(arrow, color);
                    }
                    else if ((lit == true || (strong && lit is null)) && edge.Count > 1 && route.Path.Length > 72)
                    {
                        string text = _counts[i] ??= edge.Count.ToString("N0", CultureInfo.CurrentCulture);
                        var size = ctx.MeasureText(text, label);
                        var at = route.Path.PointAt(0.5f);
                        var pill = new Rect(at.X - size.Width / 2 - 4, at.Y - size.Height / 2 - 1, size.Width + 8, size.Height + 2);
                        c.DrawRoundedRect(pill, new CornerRadius(pill.Height / 2), _theme.LabelBackground);
                        c.DrawTextLine(text, new Point(pill.X + 4, pill.Y + 1), label);
                    }
                }
        }
        finally
        {
            c.PopAll();
        }
    }

    /// <summary>An edge's width: the log of its count (the spike's SVGs), between the theme's two.</summary>
    internal float Width(int count) =>
        MathF.Min(_theme.MaxEdgeWidth, _theme.EdgeWidth * (1 + 0.6f * MathF.Log10(MathF.Max(1, count))));

    private static Color Fade(Color c, float opacity) => c with { A = (byte)MathF.Round(c.A * opacity) };

    private static CanvasPath Arrow(RoutedEdge route, float width)
    {
        float dx = route.Tip.X - route.Tail.X, dy = route.Tip.Y - route.Tail.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        var path = new CanvasPath();
        if (len < 0.01f) return path;
        float half = 3.5f + width / 2, ux = dx / len, uy = dy / len;
        return path.MoveTo(route.Tip)
            .LineTo(new Point(route.Tail.X - uy * half, route.Tail.Y + ux * half))
            .LineTo(new Point(route.Tail.X + uy * half, route.Tail.Y - ux * half))
            .Close();
    }
}

/// <summary>The ring around the selected node, over everything.</summary>
internal sealed class SelectionRingElement : Element
{
    private DiagramTheme _theme = new();

    public SelectionRingElement()
    {
        Position.Type = PositionType.Absolute;
        IsHitTestVisible = false;
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        _theme = theme.Get<DiagramTheme>();
        MarkPaintDirty();
    }

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        var b = Layout.AbsoluteBorderBox;
        if (b.Width <= 0 || b.Height <= 0) return;
        var c = ctx.CreateCanvasContext(b);
        try
        {
            c.DrawRoundedRectStroke(new Rect(1, 1, b.Width - 2, b.Height - 2), new CornerRadius(8), _theme.SelectedColor, 2);
        }
        finally
        {
            c.PopAll();
        }
    }
}

/// <summary>
/// Laid out after every host (the last child of the content): the surface nudges it when it wants
/// to place, and its box changing raises a layout event after the hosts' own, so the surface places
/// with every size the pass measured, in the same frame (LayoutChangedEvent).
/// </summary>
internal sealed class TickElement : Element
{
    public TickElement(DiagramSurfaceElement surface)
    {
        Position.Type = PositionType.Absolute;
        Position.Left = Dimension.Px(0);
        Position.Top = Dimension.Px(0);
        Box.Width = Dimension.Px(0);
        Box.Height = Dimension.Px(0);
        IsHitTestVisible = false;
        OnOwn<LayoutChangedEvent>(_ => surface.Ticked());
    }

    /// <summary>Changes its width by a pixel, so the next pass lays it out at a new box.</summary>
    public void Nudge()
    {
        Box.Width = Dimension.Px(Box.Width.Value == 0 ? 1 : 0);
        MarkLayoutDirty();
    }
}

/// <summary>A node as the surface draws one when the app gives no element: its label in a box.</summary>
internal sealed class DefaultNodeElement : BoxElement
{
    public DefaultNodeElement(string label)
    {
        this.Padding(new Thickness(6, 10)).CornerRadius(6);
        AddChild(Text.New(label).MaxLines(1).FontSize(13));
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        this.Border(new Thickness(1), theme.Border).Background(theme.Surface);
    }
}
