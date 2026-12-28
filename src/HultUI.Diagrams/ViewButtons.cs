using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Diagrams;

/// <summary>
/// The buttons in the diagram's corner that zoom, fit and pan it (<see cref="DiagramSurfaceElement.Controls"/>):
/// what dragging and the wheel do, by clicks alone (WCAG 2.5.7). One Tab stop, with the arrows, Home and End
/// between the buttons.
/// </summary>
internal sealed class ViewButtons : BoxElement
{
    /// <summary>Square, with nothing round the glyph but the room to press.</summary>
    private static readonly ButtonStyle Look = new() { Size = 28, Padding = new Thickness(0), BorderWidth = new Thickness(0) };

    private readonly ButtonElement[] _buttons;

    public ViewButtons(ZoomPanController camera)
    {
        Role = AccessibilityRole.Group;
        Position.Type = PositionType.Absolute;
        Position.Right = Dimension.Px(12);
        Position.Bottom = Dimension.Px(12);
        // Over a surface too narrow for them all in a row, in several.
        Box.MaxWidth = Dimension.Percent(90);
        Flex.Direction = FlexDirection.Row;
        Flex.Wrap = FlexWrap.Wrap;
        Box.Padding = new Thickness(2);

        _buttons =
        [
            Make(ViewGlyph.Shape.Plus, () => camera.Zoom(1)),
            Make(ViewGlyph.Shape.Minus, () => camera.Zoom(-1)),
            Make(ViewGlyph.Shape.Corners, () => camera.Fit(animate: true)),
            Make(ViewGlyph.Shape.Left, () => camera.PanView(-1, 0)),
            Make(ViewGlyph.Shape.Right, () => camera.PanView(1, 0)),
            Make(ViewGlyph.Shape.Up, () => camera.PanView(0, -1)),
            Make(ViewGlyph.Shape.Down, () => camera.PanView(0, 1)),
        ];
        foreach (var button in _buttons) AddChild(button);
        Stop(0);
        ShowNames();
        OnOwn<KeyDownEvent>(OnKey);
    }

    private ButtonElement Make(ViewGlyph.Shape shape, Action act)
    {
        var button = Button.New(ButtonVariant.Ghost).Style(Look);
        button.AddChild(new ViewGlyph(shape));
        button.OnOwn<ClickEvent>(_ => act());
        button.OnOwn<FocusEvent>(_ => Stop(Array.IndexOf(_buttons, button)));
        return button;
    }

    private void ShowNames()
    {
        var words = DiagramStrings.Current;
        AccessibleName = words.ViewButtons;
        ReadOnlySpan<(string Name, KeyChord Key)> all =
        [
            (words.ZoomIn, ZoomPanController.ZoomIn), (words.ZoomOut, ZoomPanController.ZoomOut), (words.Fit, ZoomPanController.FitAll),
            (words.PanLeft, ZoomPanController.PanKey(KeyCode.Left)), (words.PanRight, ZoomPanController.PanKey(KeyCode.Right)),
            (words.PanUp, ZoomPanController.PanKey(KeyCode.Up)), (words.PanDown, ZoomPanController.PanKey(KeyCode.Down)),
        ];
        for (int i = 0; i < _buttons.Length; i++)
        {
            string keys = all[i].Key.ToDisplayString();
            _buttons[i].AccessibleName = all[i].Name;
            _buttons[i].AccessibleDescription = keys;
            _buttons[i].TooltipText = $"{all[i].Name} ({keys})";
        }
    }

    internal override void OnStringsChanged() => ShowNames();

    /// <summary>Tab comes to the button last used.</summary>
    private void Stop(int index)
    {
        for (int i = 0; i < _buttons.Length; i++) _buttons[i].TabIndex = i == index ? 0 : -1;
    }

    private void OnKey(KeyDownEvent e)
    {
        int at = Array.FindIndex(_buttons, b => b.IsFocused);
        if (e.Handled || at < 0 || e.Modifiers != KeyModifiers.None) return;
        int to = e.Key switch
        {
            KeyCode.Right or KeyCode.Down => (at + 1) % _buttons.Length,
            KeyCode.Left or KeyCode.Up => (at + _buttons.Length - 1) % _buttons.Length,
            KeyCode.Home => 0,
            KeyCode.End => _buttons.Length - 1,
            _ => -1,
        };
        if (to < 0) return;
        _buttons[to].Focus();
        e.Handled = true;
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        BackgroundColor = theme.Surface;
        BorderColor = theme.Border;
        Box.BorderWidth = new Thickness(1);
        CornerRadius = new CornerRadius(8);
    }
}

/// <summary>What is drawn on one of the <see cref="ViewButtons"/>: lines, so that it is there and sharp in
/// every font.</summary>
internal sealed class ViewGlyph : Element
{
    public enum Shape : byte { Plus, Minus, Corners, Left, Right, Up, Down }

    private readonly Shape _shape;
    private Color _color;

    public ViewGlyph(Shape shape)
    {
        _shape = shape;
        Box.Width = Dimension.Px(16);
        Box.Height = Dimension.Px(16);
        Flex.FlexShrink = 0;
        IsHitTestVisible = false;
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        _color = theme.TextColor;
        MarkPaintDirty();
    }

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        var b = Layout.AbsoluteContentBox;
        float x = b.X + b.Width / 2f, y = b.Y + b.Height / 2f;
        // Points as steps from the middle.
        void Line(float x0, float y0, float x1, float y1) =>
            ctx.DrawLine(new Point(x + x0, y + y0), new Point(x + x1, y + y1), _color, 1.5f);

        const float reach = 5, half = 4, rise = 2.5f;
        switch (_shape)
        {
            case Shape.Plus:
                Line(-reach, 0, reach, 0);
                Line(0, -reach, 0, reach);
                break;
            case Shape.Minus:
                Line(-reach, 0, reach, 0);
                break;
            case Shape.Corners:
                // The four corners of a frame, each two short lines.
                for (int i = 0; i < 4; i++)
                {
                    float sx = (i & 1) == 0 ? -1 : 1, sy = i < 2 ? -1 : 1;
                    Line(sx * reach, sy * reach, sx * 1.5f, sy * reach);
                    Line(sx * reach, sy * (reach + 0.75f), sx * reach, sy * 1.5f);
                }
                break;
            case Shape.Left:
                Line(rise, -half - 0.5f, -rise + 0.5f, 0);
                Line(-rise + 0.5f, 0, rise, half + 0.5f);
                break;
            case Shape.Right:
                Line(-rise, -half - 0.5f, rise - 0.5f, 0);
                Line(rise - 0.5f, 0, -rise, half + 0.5f);
                break;
            case Shape.Up:
                Line(-half - 0.5f, rise, 0, -rise + 0.5f);
                Line(0, -rise + 0.5f, half + 0.5f, rise);
                break;
            case Shape.Down:
                Line(-half - 0.5f, -rise, 0, rise - 0.5f);
                Line(0, rise - 0.5f, half + 0.5f, -rise);
                break;
        }
    }
}
