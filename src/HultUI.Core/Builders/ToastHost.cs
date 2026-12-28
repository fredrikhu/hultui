using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;

namespace HultUI.Core.Builders;

/// <summary>
/// Transient notices, bottom-centre: <see cref="Flash"/> shows a message that fades in, stays a
/// moment and fades out, or, when it offers a verb, stays until it is answered or closed. App
/// state, like <see cref="PaneSplitter"/>: the owner adds <see cref="Build"/> to its root on every
/// build, and the host calls back to rebuild when a toast appears, changes or goes.
/// The fades in between are written to the toast on screen, a repaint, not a rebuild.
/// </summary>
/// <remarks>
/// <para>Two apps had grown the same forty lines: a message field, a cancellation token, a
/// <c>Task.Delay</c>, an absolutely positioned strip with a pill in it. The clock here
/// is a tween rather than a task, so it runs on the frame loop's virtual time and a
/// headless test can pump exactly the seconds it means to; and the strip is looked
/// through by the pointer, so a toast over the bottom edge does not steal the clicks
/// meant for whatever sits there.</para>
///
/// <para>At most two are up: one with a verb, and above it one without. A plain notice used to
/// take the place of a question nobody had answered yet, and its verb with it.</para>
/// </remarks>
public sealed class ToastHost
{
    private readonly Action _onChanged;
    /// <summary>The toast without a verb. The two change places when a question follows up on a
    /// notice, so the pill on screen goes on as the question.</summary>
    private Slot _notice;
    /// <summary>The toast with a verb.</summary>
    private Slot _question;

    /// <param name="onChanged">Runs when a toast appears, changes or goes — normally the
    /// owner's <c>MarkDirty</c>. Not on the frames of a fade: those write the opacity of the
    /// toast on screen. They called it on every step, and the apps hand it the
    /// <c>MarkDirty</c> of their whole window, so a toast rebuilt the app on every frame of
    /// its fades (Junction: 23 builds and 4.5 MB for one toast).</param>
    public ToastHost(Action onChanged)
    {
        _onChanged = onChanged;
        _notice = new Slot(this, "a");
        _question = new Slot(this, "b");
        _clearFocus = ClearFocus;
    }

    /// <summary>The newest toast on screen: a notice, while one is up, came after the question
    /// under it.</summary>
    private Slot Newest => _notice.IsShowing ? _notice : _question;

    /// <summary>The newest message on screen, or null.</summary>
    public string? Message => Newest.Message;
    /// <summary>The newest toast's severity.</summary>
    public ToastSeverity Severity => Newest.Severity;
    /// <summary>The verb the newest toast offers, if any.</summary>
    public (string Label, Action Run)? Action => Newest.Action;
    public bool IsShowing => _notice.IsShowing || _question.IsShowing;
    /// <summary>Where the newest toast's fade is, 0..1.</summary>
    public float Opacity => Newest.Opacity;

    /// <summary>How long a plain toast stays. The time waits while the pointer is on it.</summary>
    public float Seconds { get; set; } = 1.7f;
    /// <summary>How long a toast with an action stays; null, the default, until it is answered,
    /// closed or replaced by another with an action. Give a time only where the action can be
    /// reached another way too: someone who reads or moves slowly may not get to it before it goes
    /// (WCAG 2.2.1). The time waits while the pointer is on the toast or the focus is in it.</summary>
    public float? ActionSeconds { get; set; }
    public float FadeInSeconds { get; set; } = 0.12f;
    public float FadeOutSeconds { get; set; } = 0.18f;
    /// <summary>Distance from the window's bottom edge.</summary>
    public float BottomMargin { get; set; } = 22f;
    /// <summary>Z-order of the strip among the root's children.</summary>
    public int ZIndex { get; set; } = 50;
    /// <summary>The least distance from the window's side edges.</summary>
    private const float SideMargin = 16f;
    /// <summary>Between a notice and the question under it.</summary>
    private const float StackGap = 8f;

    /// <summary>
    /// Shows <paramref name="message"/>. Without an <paramref name="action"/> it stays
    /// <see cref="Seconds"/>, in place of the last such toast and above one with an action that is
    /// still up. With one it stays <see cref="ActionSeconds"/>, by default until it is answered,
    /// in place of whatever was up. <paramref name="seconds"/> overrides either time.
    /// </summary>
    public void Flash(string message, ToastSeverity severity = ToastSeverity.None,
        (string Label, Action Run)? action = null, float? seconds = null)
    {
        if (action is null)
        {
            _notice.Show(message, severity, null, seconds ?? Seconds);
        }
        else
        {
            // The notice it follows ("Pushing…") makes way: in its place, where no question is up.
            if (_notice.IsShowing)
            {
                if (_question.IsShowing) _notice.TakeDown();
                else (_notice, _question) = (_question, _notice);
            }
            _question.Show(message, severity, action, seconds ?? ActionSeconds);
        }
        _onChanged();
    }

    /// <summary>Takes down whatever is up now, without the fade.</summary>
    public void Dismiss()
    {
        if (!IsShowing) return;
        _notice.TakeDown();
        _question.TakeDown();
        _onChanged();
    }

    /// <summary>
    /// The strip to add to the root on every build, or null when nothing is showing. It
    /// spans the window's bottom edge, centres the pills, and is keyed so a rebuild keeps
    /// it rather than remounting it mid-fade.
    /// </summary>
    public Element? Build()
    {
        var notice = _notice.Build();
        var question = _question.Build();
        if (notice is null && question is null)
        {
            _strip.Current = null;
            _lift = 0f;
            return null;
        }

        // Padded at the sides too, so a message too long for the window wraps inside it with a
        // margin, rather than running to the window's edges (a phone) and past them.
        var strip = Flex.Column(gap: StackGap)
            .Width(Dimension.Percent(100))
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, SideMargin, BottomMargin, SideMargin))
            .ZIndex(ZIndex);
        // The question at the bottom, where a notice coming or going does not move its buttons.
        if (notice is not null) strip.AddChild(notice);
        if (question is not null) strip.AddChild(question);
        strip.Position.Type = PositionType.Absolute;
        strip.Position.Left = Dimension.Px(0);
        strip.Position.Bottom = Dimension.Px(_lift);
        strip.IsHitTestVisible = false;
        strip.Key = "toast";
        return strip.WithRef(_strip);
    }

    // ──── Clear of the focus (WCAG 2.4.11) ────

    private readonly Ref<BoxElement> _strip = new();
    private readonly Action _clearFocus;
    /// <summary>How far the strip is above its place, for the control under it that has the focus.</summary>
    private float _lift;

    /// <summary>Moves the strip up from the control that has the focus while a toast hides half of it or
    /// more, and back once the focus is elsewhere. A question stays up until it is answered, and the keyboard
    /// went on to controls that nobody could see under it. A control larger than that shows beside the
    /// toast where the focus is.</summary>
    private void ClearFocus()
    {
        if (_strip.Current is not { IsHosted: true } strip) return;
        float lift = LiftOver(strip);
        if (Math.Abs(lift - _lift) < 0.5f) return;
        _lift = lift;
        strip.Position.Bottom = Dimension.Px(lift);
        strip.MarkLayoutDirty();
    }

    private float LiftOver(BoxElement strip)
    {
        if (strip.FocusManager?.FocusedElement is not { IsHosted: true } focused) return 0f;
        // On one of the toast's own buttons: it stays where the user reached it.
        for (var e = focused; ; e = e.Parent)
        {
            if (ReferenceEquals(e, strip)) return _lift;
            if (e.Parent is null)
            {
                // In a dialog, which lies over the toast.
                if (!ReferenceEquals(e, RootOf(strip))) return 0f;
                break;
            }
        }
        var control = focused.WindowBorderBox;
        bool hides = false;
        float top = float.MaxValue, bottom = float.MinValue;
        for (int i = 0; i < strip.Children.Count; i++)
        {
            var box = strip.Children[i].WindowBorderBox;
            var home = new Rect(box.X, box.Y + _lift, box.Width, box.Height);
            float wide = Math.Min(home.Right, control.Right) - Math.Max(home.X, control.X);
            float high = Math.Min(home.Bottom, control.Bottom) - Math.Max(home.Y, control.Y);
            hides |= wide > 0f && high > 0f && wide * high >= control.Width * control.Height / 2f;
            top = Math.Min(top, home.Y);
            bottom = Math.Max(bottom, home.Bottom);
        }
        // No further than the window's top.
        return hides ? Math.Clamp(bottom - control.Y + StackGap, 0f, Math.Max(0f, top)) : 0f;
    }

    private static Element RootOf(Element element)
    {
        while (element.Parent is { } parent) element = parent;
        return element;
    }

    /// <summary>One toast's state: what it says, its time, its fade and a finger's pull on it.</summary>
    private sealed class Slot
    {
        private readonly ToastHost _host;
        private readonly string _key;
        private readonly Action<float> _fadeStep;
        /// <summary>The toast on screen, whose opacity a fade step writes (a Ref follows it across
        /// the owner's rebuilds).</summary>
        private readonly Ref<ToastElement> _shown = new();
        private readonly Action<PanStartEvent> _panStart;
        private readonly Action<PanUpdateEvent> _panUpdate;
        private readonly Action<PanEndEvent> _panEnd;
        private readonly Action<float> _slideStep;
        private readonly Action _close;
        private readonly Action _heldChanged;
        private TweenHandle _hold;
        private TweenHandle _fade;
        private TweenHandle _slide;
        private float _opacity;
        private int _serial;
        /// <summary>The time it stays; null until it is answered or closed.</summary>
        private float? _holdSeconds;
        /// <summary>How far a finger has pulled the toast sideways, or where the slide back or away
        /// has it.</summary>
        private float _dragX;
        private bool _dragging;

        /// <summary>How far, as a share of its width, a toast is pulled before letting go sends it away.</summary>
        private const float SwipeFraction = 0.4f;
        /// <summary>A flick at least this fast (DIP a second) the way it is pulled sends it away from anywhere.</summary>
        private const float FlingSpeed = 600f;
        private const float SlideSeconds = 0.15f;

        public Slot(ToastHost host, string key)
        {
            _host = host;
            _key = key;
            _fadeStep = SetOpacity;
            _panStart = OnPanStart;
            _panUpdate = OnPanUpdate;
            _panEnd = OnPanEnd;
            _slideStep = SetDrag;
            _close = Close;
            _heldChanged = HeldChanged;
        }

        public string? Message { get; private set; }
        public ToastSeverity Severity { get; private set; }
        public (string Label, Action Run)? Action { get; private set; }
        public bool IsShowing => Message is not null;
        public float Opacity => _opacity;

        public void Show(string message, ToastSeverity severity, (string Label, Action Run)? action, float? seconds)
        {
            ++_serial;
            _hold.Cancel();
            _fade.Cancel();
            bool wasShowing = IsShowing;
            Message = message;
            Severity = severity;
            Action = action;
            // A replacement comes in where the toast belongs, not where a finger had pulled the last one.
            _slide.Cancel();
            _dragX = 0;
            _dragging = false;

            // A replacement while one is up does not blink: it goes on to whole from the level it
            // has, at the fade-in's pace. It used to keep that level, so one that came while the
            // first was fading in or out stayed half drawn for its whole hold (the fade it met was
            // cancelled above and nothing raised it again).
            if (!wasShowing) _opacity = 0f;
            FadeIn();
            _holdSeconds = seconds;
            StartHold();
        }

        /// <summary>To whole from the level it has, at the fade-in's pace.</summary>
        private void FadeIn()
        {
            if (_opacity >= 1f) return;
            _fade.Cancel();
            _fade = Animate.Value(_opacity, 1f, _fadeStep)
                .Duration(_host.FadeInSeconds * (1f - _opacity)).Ease(Easing.EaseOutQuad).Start();
        }

        /// <summary>The toast's time on screen, from now, after which it fades out. Not while the
        /// pointer is on it or the focus in it: the time starts as they leave.</summary>
        private void StartHold()
        {
            _hold.Cancel();
            if (_holdSeconds is not { } seconds || _shown.Current is { IsHeld: true }) return;
            int serial = _serial;
            // A timer: the loop wakes once, when it ends. A tween with this Duration and a setter
            // that changed nothing stepped every frame interval: 118 steps for a 2 s toast.
            _hold = Animate.After(seconds, () => { if (serial == _serial) FadeOut(serial); });
        }

        /// <summary>The pointer or the focus came to the toast, or left it. Caught as it fades out,
        /// it comes back whole.</summary>
        private void HeldChanged()
        {
            if (!IsShowing || _dragging) return;
            if (_shown.Current is { IsHeld: true })
            {
                _hold.Cancel();
                FadeIn();
            }
            else
            {
                StartHold();
            }
        }

        private void Close()
        {
            if (!IsShowing) return;
            TakeDown();
            _host._onChanged();
        }

        /// <summary>Down now, without the fade; the owner is told by the caller.</summary>
        public void TakeDown()
        {
            _serial++;
            _hold.Cancel();
            _fade.Cancel();
            _slide.Cancel();
            Clear();
            _shown.Current?.GiveBackFocus();
        }

        private void FadeOut(int serial)
        {
            _fade = Animate.Value(_opacity, 0f, _fadeStep)
                .Duration(_host.FadeOutSeconds)
                .OnComplete(() => { if (serial == _serial) { _hold.Cancel(); Clear(); _host._onChanged(); } })
                .Start();
        }

        /// <summary>A step of a fade: the level, and the toast on screen at it. A rebuild in the
        /// middle of a fade (the owner's, for anything) builds the toast at the level too.</summary>
        private void SetOpacity(float opacity)
        {
            _opacity = opacity;
            if (_shown.Current is { } toast) toast.Opacity = opacity * DragAlpha;
        }

        private void Clear()
        {
            Message = null;
            Action = null;
            Severity = ToastSeverity.None;
            _opacity = 0f;
            _dragX = 0;
            _dragging = false;
        }

        // ──── Swiped away ────
        //
        // A finger drags the toast sideways (OnPan: touch only, past the touch slop), and it fades as
        // it goes. Let go past SwipeFraction of its width, or flicked the way it is pulled, it slides
        // the rest of the way and is gone, as when closed; let go short of that, it slides back and has
        // its whole time again. While the finger holds it, it does not time out: a toast grabbed as it
        // began to fade comes back whole. A tap or a click closes it too (its close button, with an
        // action), so nobody has to drag (WCAG 2.5.1).

        private float PillWidth => Math.Max(1f, _shown.Current?.Layout.AbsoluteBorderBox.Width ?? 0f);

        /// <summary>How much of the toast's fade level shows at the distance it is pulled: all of it
        /// where it belongs, none a whole width away.</summary>
        private float DragAlpha => _dragX == 0 ? 1f : Math.Max(0f, 1f - Math.Abs(_dragX) / PillWidth);

        /// <summary>The toast at <paramref name="x"/> sideways of where it belongs, drawn there: a
        /// repaint, not a build.</summary>
        private void SetDrag(float x)
        {
            _dragX = x;
            if (_shown.Current is not { } toast) return;
            toast.Transform = x == 0 ? null : Transform2D.Translate(x, 0);
            toast.Opacity = _opacity * DragAlpha;
        }

        private void OnPanStart(PanStartEvent e)
        {
            if (!IsShowing) return;
            _dragging = true;
            _hold.Cancel();
            _slide.Cancel();
            // Held as it faded out (or still fading in): whole again.
            FadeIn();
        }

        private void OnPanUpdate(PanUpdateEvent e)
        {
            // A Flash while the finger is down puts the new toast where it belongs; that finger no
            // longer moves it.
            if (_dragging) SetDrag(e.Total.X);
        }

        private void OnPanEnd(PanEndEvent e)
        {
            if (!_dragging) return;
            _dragging = false;
            float width = PillWidth, vx = e.Velocity.X;
            bool away = !e.Cancelled && _dragX != 0
                && (Math.Abs(_dragX) >= width * SwipeFraction || (Math.Abs(vx) >= FlingSpeed && Math.Sign(vx) == Math.Sign(_dragX)));
            int serial = _serial;
            if (away)
            {
                _slide = Animate.Value(_dragX, Math.Sign(_dragX) * width, _slideStep)
                    .Duration(SlideSeconds).Ease(Easing.EaseOutQuad)
                    .OnComplete(() => { if (serial == _serial) Close(); })
                    .Start();
                return;
            }
            _slide = Animate.Value(_dragX, 0f, _slideStep).Duration(SlideSeconds).Ease(Easing.EaseOutQuad).Start();
            StartHold();
        }

        public ToastElement? Build()
        {
            if (Message is null)
            {
                _shown.Current = null;
                return null;
            }

            var toast = ToastElement.New(Message, Severity);
            toast.Key = _key;
            // A rebuild in the middle of a fade or a swipe builds the toast where they have it.
            toast.Opacity = _opacity * DragAlpha;
            if (_dragX != 0) toast.Transform = Transform2D.Translate(_dragX, 0);
            toast.OnPan(PanAxis.Horizontal, _panStart, _panUpdate, _panEnd);
            toast.WithRef(_shown);
            toast.OnClose = _close;
            toast.HeldChanged = _heldChanged;
            toast.MayCoverFocus = _host._clearFocus;
            if (Action is { } action)
            {
                toast.ActionLabel = action.Label;
                toast.OnAction = () => { Close(); action.Run(); };
            }
            return toast;
        }
    }
}
