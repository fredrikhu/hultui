using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI.Diagrams;

/// <summary>
/// A camera over content larger than its viewport (DIAGRAMS.md §6): a scale and where the content's
/// top left is in the viewport, kept within reach of the content, with the input that moves it.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Ctrl and the wheel zoom at the pointer; the wheel and Shift with it pan;</item>
/// <item>+ and − zoom at the middle of the view (the characters, on any keyboard layout:
/// <see cref="KeyChord.Of(char, KeyModifiers)"/>), 0 fits it all, Ctrl and an arrow pans;</item>
/// <item>dragging pans (<see cref="BeginDrag"/>).</item>
/// </list>
/// The scale stays between <see cref="MinScale"/> and <see cref="MaxScale"/> (0.1 to 4), and at
/// least <see cref="KeepInView"/> pixels of the content stay on screen.
/// </remarks>
public sealed class ZoomPanController
{
    private TweenHandle _tween;
    private Point _dragFrom;
    private Point _dragOffset;
    private bool _dragging;

    /// <summary>The smallest scale.</summary>
    public float MinScale { get; set; } = 0.1f;

    /// <summary>The largest scale.</summary>
    public float MaxScale { get; set; } = 4f;

    /// <summary>How much of the content, in pixels, panning always leaves in view.</summary>
    public float KeepInView { get; set; } = 48f;

    /// <summary>How far one notch of the wheel pans, in pixels.</summary>
    public float WheelStep { get; set; } = 40f;

    /// <summary>How much one notch of the wheel with Ctrl zooms.</summary>
    public float WheelZoom { get; set; } = 1.2f;

    /// <summary>How long <see cref="ZoomTo"/> and the keys' zooms take, in seconds.</summary>
    public float Duration { get; set; } = 0.35f;

    /// <summary>Jump instead of animating. Null does what the user asked the desktop for
    /// (<see cref="Animate.ReducedMotion"/>); false animates for everyone.</summary>
    public bool? ReducedMotion { get; set; }

    public float Scale { get; private set; } = 1f;

    /// <summary>Where the content's top left is, in the viewport.</summary>
    public Point Offset { get; private set; }

    public Size Viewport { get; private set; }

    public Size Content { get; private set; }

    /// <summary>Whether a zoom is animating.</summary>
    public bool IsAnimating => !_tween.IsComplete;

    /// <summary>Raised whenever <see cref="Scale"/> or <see cref="Offset"/> changes.</summary>
    public event Action? Changed;

    /// <summary>A point in the viewport, in content coordinates.</summary>
    public Point ToContent(Point viewport) => new((viewport.X - Offset.X) / Scale, (viewport.Y - Offset.Y) / Scale);

    /// <summary>A point of the content, in the viewport.</summary>
    public Point ToViewport(Point content) => new(Offset.X + content.X * Scale, Offset.Y + content.Y * Scale);

    /// <summary>The part of the content the viewport shows, in content coordinates.</summary>
    public Rect Visible
    {
        get
        {
            var tl = ToContent(new Point(0, 0));
            return new Rect(tl.X, tl.Y, Viewport.Width / Scale, Viewport.Height / Scale);
        }
    }

    /// <summary>The viewport's size changed: the content stays where it was.</summary>
    public void SetViewport(Size viewport)
    {
        if (viewport == Viewport) return;
        Viewport = viewport;
        Apply(Scale, Offset);
    }

    public void SetContent(Size content)
    {
        if (content == Content) return;
        Content = content;
        Apply(Scale, Offset);
    }

    /// <summary>Zooms by <paramref name="factor"/>, keeping <paramref name="anchor"/> (in the
    /// viewport) where it is.</summary>
    public void ZoomAt(Point anchor, float factor, bool animate = false)
    {
        float to = Math.Clamp(TargetScale * factor, MinScale, MaxScale);
        var (fromScale, fromOffset) = (Scale, Offset);
        if (!_tween.IsComplete) { (fromScale, fromOffset) = (_targetScale, _targetOffset); _tween.Cancel(); }
        var c = new Point((anchor.X - fromOffset.X) / fromScale, (anchor.Y - fromOffset.Y) / fromScale);
        var offset = new Point(anchor.X - c.X * to, anchor.Y - c.Y * to);
        MoveTo(to, offset, animate);
    }

    /// <summary>Zooms by <paramref name="factor"/> at the middle of the viewport.</summary>
    public void ZoomBy(float factor, bool animate = false) =>
        ZoomAt(new Point(Viewport.Width / 2, Viewport.Height / 2), factor, animate);

    public void PanBy(float dx, float dy)
    {
        _tween.Cancel();
        Apply(Scale, new Point(Offset.X + dx, Offset.Y + dy));
    }

    /// <summary>One step of the keys' and the buttons' zoom: in for 1, out for -1.</summary>
    internal void Zoom(int direction) => ZoomBy(direction > 0 ? 1.25f : 1 / 1.25f, animate: true);

    /// <summary>A button's pan: shows a quarter of the view more, to the left for an
    /// <paramref name="x"/> of -1, the right for 1, and the same up and down. From where a move under
    /// way is going, so presses add up.</summary>
    internal void PanView(int x, int y)
    {
        var from = IsAnimating ? _targetOffset : Offset;
        MoveTo(TargetScale, new Point(from.X - x * Viewport.Width / 4, from.Y - y * Viewport.Height / 4), animate: true);
    }

    /// <summary>Shows all the content, centred, no larger than <paramref name="maxScale"/>.</summary>
    public void Fit(float padding = 24, float maxScale = 1, bool animate = false) =>
        ZoomTo(new Rect(0, 0, Content.Width, Content.Height), padding, maxScale, animate);

    /// <summary>Shows <paramref name="content"/> (in content coordinates) as large as fits, centred,
    /// no larger than <paramref name="maxScale"/>.</summary>
    public void ZoomTo(Rect content, float padding = 24, float maxScale = float.PositiveInfinity, bool animate = true)
    {
        if (Viewport.Width <= 0 || Viewport.Height <= 0) return;
        float w = MathF.Max(1, Viewport.Width - 2 * padding), h = MathF.Max(1, Viewport.Height - 2 * padding);
        float scale = Math.Clamp(MathF.Min(w / MathF.Max(1, content.Width), h / MathF.Max(1, content.Height)), MinScale, MathF.Min(MaxScale, maxScale));
        var offset = new Point(
            Viewport.Width / 2 - (content.X + content.Width / 2) * scale,
            Viewport.Height / 2 - (content.Y + content.Height / 2) * scale);
        MoveTo(scale, offset, animate);
    }

    /// <summary>Sets the camera outright.</summary>
    public void Set(float scale, Point offset)
    {
        _tween.Cancel();
        Apply(Math.Clamp(scale, MinScale, MaxScale), offset);
    }

    /// <summary>Moves the camera to <paramref name="scale"/> and <paramref name="offset"/>, as
    /// <see cref="ZoomTo"/> moves it when <paramref name="animate"/>.</summary>
    public void Set(float scale, Point offset, bool animate) => MoveTo(Math.Clamp(scale, MinScale, MaxScale), offset, animate);

    // ── Input ──

    /// <summary>The wheel at <paramref name="at"/> (in the viewport): Ctrl zooms there, otherwise it
    /// pans, and what it moved is consumed on <paramref name="owner"/> so the scrollers above leave
    /// it. False when it did nothing.</summary>
    public bool Scroll(ScrollEvent e, Point at, Element owner)
    {
        if (KeyChord.IsPrimaryHeld(e.Modifiers))
        {
            if (e.DeltaY == 0) return false;
            ZoomAt(at, MathF.Pow(WheelZoom, e.DeltaY));
            e.Consume(owner, movedX: true, movedY: true);
            return true;
        }
        if (!e.IsFor(owner)) return false;
        float dx = e.RemainingDeltaX * WheelStep, dy = e.RemainingDeltaY * WheelStep;
        if (dx == 0 && dy == 0) return false;
        var before = Offset;
        PanBy(dx, dy);
        bool movedX = Offset.X != before.X, movedY = Offset.Y != before.Y;
        e.Consume(owner, movedX, movedY);
        return movedX || movedY;
    }

    /// <summary>+, −, 0 and Ctrl with an arrow. True when the key was one of them.</summary>
    public bool Key(KeyDownEvent e)
    {
        if (ZoomIn.Matches(e)) { Zoom(1); return true; }
        if (ZoomOut.Matches(e)) { Zoom(-1); return true; }
        if (FitAll.Matches(e)) { Fit(animate: true); return true; }
        if (!KeyChord.IsPrimaryHeld(e.Modifiers) || (e.Modifiers & (KeyModifiers.Alt | KeyModifiers.Shift)) != 0) return false;
        const float step = 60;
        switch (e.Key)
        {
            case KeyCode.Left: PanBy(step, 0); return true;
            case KeyCode.Right: PanBy(-step, 0); return true;
            case KeyCode.Up: PanBy(0, step); return true;
            case KeyCode.Down: PanBy(0, -step); return true;
            default: return false;
        }
    }

    internal static readonly KeyChord ZoomIn = KeyChord.Of('+');
    internal static readonly KeyChord ZoomOut = KeyChord.Of('-');
    internal static readonly KeyChord FitAll = KeyChord.Of('0');

    /// <summary>The key that pans towards an arrow.</summary>
    internal static KeyChord PanKey(KeyCode arrow) => new(arrow, KeyModifiers.Ctrl);

    /// <summary>A drag starts at <paramref name="at"/> (in the viewport).</summary>
    public void BeginDrag(Point at)
    {
        _tween.Cancel();
        _dragging = true;
        _dragFrom = at;
        _dragOffset = Offset;
    }

    /// <summary>The drag has reached <paramref name="at"/>.</summary>
    public void DragTo(Point at)
    {
        if (!_dragging) return;
        Apply(Scale, new Point(_dragOffset.X + at.X - _dragFrom.X, _dragOffset.Y + at.Y - _dragFrom.Y));
    }

    public void EndDrag() => _dragging = false;

    public bool IsDragging => _dragging;

    // ── Moving ──

    private float _targetScale = 1f;
    private Point _targetOffset;

    private float TargetScale => !_tween.IsComplete ? _targetScale : Scale;

    private void MoveTo(float scale, Point offset, bool animate)
    {
        _tween.Cancel();
        offset = Clamp(scale, offset);
        if (!animate || (ReducedMotion ?? Animate.ReducedMotion) || Duration <= 0)
        {
            Apply(scale, offset);
            return;
        }
        // Through the middle of the view, the scale changing evenly on a log scale: a zoom that
        // looks steady rather than racing at one end.
        var mid = new Point(Viewport.Width / 2, Viewport.Height / 2);
        var c0 = ToContent(mid);
        var c1 = new Point((mid.X - offset.X) / scale, (mid.Y - offset.Y) / scale);
        float l0 = MathF.Log(Scale), l1 = MathF.Log(scale);
        _targetScale = scale;
        _targetOffset = offset;
        _tween = Animate.Value(0f, 1f, t =>
        {
            float s = MathF.Exp(l0 + (l1 - l0) * t);
            var c = new Point(c0.X + (c1.X - c0.X) * t, c0.Y + (c1.Y - c0.Y) * t);
            Apply(s, new Point(mid.X - c.X * s, mid.Y - c.Y * s), clamp: false);
        }).Duration(Duration).Ease(Easing.EaseInOutCubic).OnComplete(() => Apply(scale, offset)).Essential().Start();   // asked above
    }

    private Point Clamp(float scale, Point offset)
    {
        if (Viewport.Width <= 0 || Content.Width <= 0) return offset;
        float w = Content.Width * scale, h = Content.Height * scale;
        float keepX = MathF.Min(KeepInView, w), keepY = MathF.Min(KeepInView, h);
        return new Point(
            Math.Clamp(offset.X, keepX - w, Viewport.Width - keepX),
            Math.Clamp(offset.Y, keepY - h, Viewport.Height - keepY));
    }

    private void Apply(float scale, Point offset, bool clamp = true)
    {
        if (clamp) offset = Clamp(scale, offset);
        if (scale == Scale && offset == Offset) return;
        Scale = scale;
        Offset = offset;
        Changed?.Invoke();
    }
}
