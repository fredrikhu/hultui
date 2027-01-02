using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>Which way a splitter's panes sit: side by side, or one above the other.</summary>
public enum SplitterAxis : byte
{
    /// <summary>Panes side by side; the handle is a vertical strip dragged left and right.</summary>
    Horizontal,
    /// <summary>Panes stacked; the handle is a horizontal strip dragged up and down.</summary>
    Vertical,
}

/// <summary>
/// The grip between two panes. It holds no size of its own — that is the
/// <see cref="Builders.PaneSplitter"/>'s, which builds one of these each time the owner
/// rebuilds — but it is the thing on screen: the resize cursor, the tint under the
/// pointer and while grabbed, a line along it while a click has picked it up, a focus ring, and
/// the arrow keys, which move the split without a mouse. Reads as a separator, with the sized
/// pane's size as its value, which a screen reader can set.
/// </summary>
public class SplitterHandleElement : Element, IRangeValueElement
{
    private bool _hover;
    private bool _focused;
    private float _thickness = 6f;
    private Color _hoverColor = new(79, 70, 229, 46);
    private Color _grabbedColor = new(79, 70, 229, 102);
    private Color _focusRingColor = new(59, 130, 246, 180);
    private float _keyStep = 10f;

    public SplitterAxis Axis { get; }

    /// <summary>The splitter this is a handle of, for its value; null for one an app made itself.</summary>
    internal Builders.PaneSplitter? Splitter { get; set; }

    // ── IRangeValueElement: the sized pane's size. A move lays the panes out, and the refresh of
    // the accessibility tree that follows a layout tells the new value. ──
    double IRangeValueElement.Value => Math.Round(Splitter?.Size ?? 0f);
    double IRangeValueElement.Minimum => Math.Round(Splitter?.Range.Min ?? 0f);
    double IRangeValueElement.Maximum => Math.Round(Splitter?.Range.Max ?? 0f);
    double IRangeValueElement.SmallChange => _keyStep;
    double IRangeValueElement.LargeChange => _keyStep * LargeStep;
    bool IRangeValueElement.IsReadOnly => Splitter is null;
    void IRangeValueElement.SetAccessibleValue(double value) => Splitter?.MoveTo((float)value);

    /// <summary>How many steps an arrow key moves with Shift held.</summary>
    private const float LargeStep = 5f;

    /// <summary>Set by the splitter while it follows the pointer, dragged or picked up.</summary>
    public bool IsGrabbed { get; set; }

    /// <summary>Set by the splitter while a click has picked it up
    /// (<see cref="Builders.PaneSplitter.IsPickedUp"/>): it draws a line along itself, in
    /// <see cref="GrabbedColor"/> made solid, else the theme's focus ring's colour.</summary>
    public bool IsPickedUp { get; set; }

    /// <summary>Explicit colours, which win over the theme's. For an app whose palette the
    /// theme does not describe.</summary>
    public Color? HoverColor { get; set; }
    public Color? GrabbedColor { get; set; }

    /// <summary>Runs on an arrow key along the axis, with the signed distance to move: positive towards the
    /// pane after the handle, which is the left one where a line starts on the right.</summary>
    public Action<float>? OnKeyStep { get; set; }
    /// <summary>Runs on Home (false) and End (true).</summary>
    public Action<bool>? OnKeyEnd { get; set; }

    internal override string? DefaultAccessibleName => HultUIStrings.Current.Resize;

    public SplitterHandleElement(SplitterAxis axis = SplitterAxis.Horizontal)
    {
        Axis = axis;
        IsFocusable = true;
        ExtendsHitArea = true;
        ShowsFocusVisual = false;   // draws its own
        Role = AccessibilityRole.Separator;
        Inherited.Cursor = axis == SplitterAxis.Horizontal ? CursorType.ResizeEW : CursorType.ResizeNS;
        OnOwn<PointerEnterEvent>(_ => { _hover = true; MarkPaintDirty(); });
        OnOwn<PointerLeaveEvent>(_ => { _hover = false; MarkPaintDirty(); });
        OnOwn<FocusEvent>(_ => { _focused = true; MarkPaintDirty(); });
        OnOwn<BlurEvent>(_ => { _focused = false; MarkPaintDirty(); });
        OnOwn<KeyDownEvent>(evt =>
        {
            if (!_focused) return;
            bool horizontal = Axis == SplitterAxis.Horizontal;
            float step = _keyStep * (evt.Modifiers.HasFlag(KeyModifiers.Shift) ? LargeStep : 1f);
            switch (AlongLine(evt.Key))
            {
                case KeyCode.Left when horizontal: OnKeyStep?.Invoke(-step); break;
                case KeyCode.Right when horizontal: OnKeyStep?.Invoke(step); break;
                case KeyCode.Up when !horizontal: OnKeyStep?.Invoke(-step); break;
                case KeyCode.Down when !horizontal: OnKeyStep?.Invoke(step); break;
                case KeyCode.Home: OnKeyEnd?.Invoke(false); break;
                case KeyCode.End: OnKeyEnd?.Invoke(true); break;
                default: return;
            }
            evt.StopPropagation = true;
        });
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        Splitter?.HandleLeft(this);
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        var t = theme.Splitter;
        // The thickness is all it measures; a theme that keeps it repaints the handle.
        bool resized = t.Thickness != _thickness;
        _thickness = t.Thickness;
        _keyStep = t.KeyStep;
        _hoverColor = t.Hover ?? WithAlpha(theme.Primary, 46);
        _grabbedColor = t.Grabbed ?? WithAlpha(theme.Primary, 102);
        _focusRingColor = theme.FocusRing;
        if (resized) MarkLayoutDirty();
    }

    private static Color WithAlpha(Color c, byte a) => new(c.R, c.G, c.B, a);

    // Thick along the axis it moves on; the other way it is whatever the row or column
    // stretches it to, like any leaf.
    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        Axis == SplitterAxis.Horizontal ? new Size(_thickness, 0f) : new Size(0f, _thickness);

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        if (IsGrabbed)
            ctx.DrawRect(box, GrabbedColor ?? _grabbedColor);
        else if (_hover && IsEffectivelyEnabled)
            ctx.DrawRect(box, HoverColor ?? _hoverColor);
        if (IsPickedUp)
        {
            const float line = 2f;
            var along = Axis == SplitterAxis.Horizontal
                ? new Rect(box.X + (box.Width - line) / 2f, box.Y, line, box.Height)
                : new Rect(box.X, box.Y + (box.Height - line) / 2f, box.Width, line);
            ctx.DrawRect(along, GrabbedColor is { } given ? WithAlpha(given, 255) : _focusRingColor);
        }
        if (_focused)
            ctx.DrawRoundedRect(box, new CornerRadius(2f), Color.Transparent, _focusRingColor, new Thickness(1.5f));
    }

    // What it copies below is paint and behaviour; its thickness is the theme's, and ApplyTheme
    // marks layout when that changes.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(SplitterHandleElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not SplitterHandleElement h) return;
        Splitter = h.Splitter;
        IsGrabbed = h.IsGrabbed;
        IsPickedUp = h.IsPickedUp;
        HoverColor = h.HoverColor;
        GrabbedColor = h.GrabbedColor;
        OnKeyStep = h.OnKeyStep;
        OnKeyEnd = h.OnKeyEnd;
    }
}
