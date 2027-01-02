using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace PenSample;

public sealed partial class DrawingPage : Component
{
    private static readonly Color Heading = Color.FromHex("#1E293B");
    private static readonly Color Muted = Color.FromHex("#64748B");
    private static readonly (string Name, Color Color)[] Inks =
    [
        ("Blue", Color.FromHex("#1D4ED8")), ("Red", Color.FromHex("#DC2626")),
        ("Green", Color.FromHex("#15803D")), ("Black", Color.FromHex("#0F172A")),
    ];

    private readonly CanvasElement _paper;
    private (Point At, PointerType Type, PenState? Pen)? _pointer;   // while it is over the paper
    private bool _pressed;

    public Drawing Drawing { get; } = new();

    [Reactive] public partial Color Ink { get; set; }

    public DrawingPage()
    {
        Ink = Inks[0].Color;
        _paper = Canvas.New(Draw).FlexGrow(1).Background(Color.White).BorderColor(Color.FromHex("#CBD5E1")).BorderWidth(1)
            .Cursor(CursorType.Crosshair)
            .AccessibleName("Paper")
            .OnPointerDown(Down)
            .OnPointerUp(e => { if (_pressed && e.IsPrimary) Lift(e, Drawing.End); })
            .OnPointerCancel(e => { if (_pressed && e.IsPrimary) Lift(e, Drawing.Cancel); })
            .OnPointerLeave(_ => { _pointer = null; _paper!.MarkPaintDirty(); })
            .ContextMenu(() =>
            [
                new ContextMenuItem { Label = "Undo", Action = () => Change(Drawing.Undo) },
                new ContextMenuItem { Label = "Clear", Action = () => Change(Drawing.Clear) },
            ]);
        _paper.On<PointerMoveEvent>(Moved);
    }

    public override Element Build() =>
        Flex.Column(gap: 16).Padding(24).Height(Dimension.Percent(100)).Background(Color.FromHex("#EEF2F7")).Children(
            Flex.Row(gap: 12).AlignItems(AlignItems.Center).FlexShrink(0).Children(
                Text.New("Draw").FontSize(24f).FontWeight(FontWeight.Bold).TextColor(Heading),
                Flex.Row(gap: 8).Children([.. Inks.Select(Swatch)]),
                Text.New("Width").TextColor(Muted),
                Slider.New(Drawing.Width, 2, 40).Width(160).AccessibleName("Width").OnValueChanged(v => Drawing.Width = (float)v),
                Box.New().FlexGrow(1),
                Button.New("Undo").OnClick(_ => Change(Drawing.Undo)),
                Button.New("Clear").OnClick(_ => Change(Drawing.Clear))),
            _paper);

    private Element Swatch((string Name, Color Color) ink) =>
        Button.New("").Width(32).Height(32)
            .Style(new ButtonStyle { Background = ink.Color, Border = Ink == ink.Color ? Color.FromHex("#F59E0B") : ink.Color, BorderWidth = new Thickness(4), Circular = true })
            .AccessibleName(ink.Name)
            .OnClick(_ => Drawing.Color = Ink = ink.Color);

    private void Change(Action change)
    {
        change();
        _paper.MarkPaintDirty();
    }

    // ──── Drawing ────

    private void Down(PointerDownEvent e)
    {
        // A second finger, or the palm of the hand that holds the pen.
        if (!e.IsPrimary || e.Button != PointerEvent.LeftButton) return;
        // Every move until the pen lifts comes here, wherever it goes, and no list scrolls for it.
        e.CapturePointer();
        _pressed = true;
        Note(e);
        Change(() => Drawing.Begin(e.LocalPosition, e.Pen));
    }

    private void Moved(PointerMoveEvent e)
    {
        if (!e.IsPrimary) return;
        Note(e);
        Change(() => { if (_pressed) Drawing.Move(e.LocalPosition, e.Pen); });
    }

    private void Lift(PointerEvent e, Action end)
    {
        _pressed = false;
        Note(e);
        Change(end);
    }

    private void Note(PointerEvent e) => _pointer = (e.LocalPosition, e.PointerType, e.Pen);

    private void Draw(ICanvasDrawingContext ctx)
    {
        ctx.PushClip(new Rect(0, 0, ctx.Bounds.Width, ctx.Bounds.Height));
        foreach (var stroke in Drawing.Strokes) stroke.Draw(ctx);

        if (_pointer is var (at, type, pen))
        {
            // Where the tip will land, and how wide the line is at its widest. A finger hides it.
            bool erases = pen is { IsEraser: true };
            if (type != PointerType.Touch)
                ctx.DrawCircleStroke(at, erases ? Drawing.EraserRadius : Drawing.Width / 2, Muted, 1);
            ctx.DrawText(Reading(type, pen), new Point(12, 12), Muted, 13);
        }
        else if (Drawing.Strokes.Count == 0)
            ctx.DrawText("Draw with a pen, a finger or the mouse.", new Point(12, 12), Muted, 13);
        ctx.Pop();
    }

    private static string Reading(PointerType type, PenState? pen) => pen is null
        ? $"{type}"
        : $"Pen   pressure {pen.Pressure:0.00}   tilt {pen.TiltX:0}°, {pen.TiltY:0}°   twist {pen.Twist:0}°"
            + (pen.IsEraser ? "   eraser" : "") + (pen.Buttons != PenButtons.None ? $"   {pen.Buttons}" : "");
}
