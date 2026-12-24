using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A busy indicator: a ring of dots with the leading one at full colour and a fading
/// tail, turning for as long as the element is on screen. Drop it in a row beside the
/// label of whatever is waiting.
/// </summary>
/// <remarks>
/// The apps animated a rotated glyph with a phase field on the component and a
/// looping tween serviced after every build. Here the phase belongs to the element, the
/// tween starts from the first paint and stops itself once the element is no longer
/// hanging off a hosted root (see <see cref="Element.IsHosted"/>), so a rebuild has
/// nothing to service and a build that stops asking for the spinner stops the tween.
/// Dots rather than a rotated arc because the render context draws rounded rectangles
/// and nothing rotates them: eight circles need no transform and no arc primitive.
/// <para>For a user who asked the desktop for less motion (<see cref="Animate.ReducedMotion"/>) it does not
/// turn: the whole ring fades slowly down and up.</para>
/// <para>It is named "Loading" to a screen reader until the app says what is loading
/// (<see cref="Element.AccessibleName"/>), and the name is spoken once it has turned for a second:
/// a wait shorter than that is over before the words would be.</para>
/// </remarks>
public class SpinnerElement : Element, IRangeValueElement, IWindowClaimant
{
    private bool _spinning;
    private bool _pulsing;
    private float _phase;
    private TweenHandle _tween;
    private TweenHandle _say;
    private const float SaySeconds = 1f;
    // The window asked to say when the spinner leaves it while it turns.
    private IWindowClaimHost? _goneHost;
    private float? _requestedSize;

    /// <summary>Diameter of the ring; null takes the theme's size.</summary>
    public float Size { get; set; } = 16f;
    public Color Color { get; set; } = new(79, 70, 229);
    public int DotCount { get; set; } = 8;
    /// <summary>Seconds for one full turn.</summary>
    public float PeriodSeconds { get; set; } = 0.9f;
    /// <summary>Alpha of the dot furthest behind the leading one, 0..1.</summary>
    public float TailAlpha { get; set; } = 0.15f;

    /// <summary>Where the leading dot is, 0..1 of a turn, or of a pulse. For tests.</summary>
    public float Phase => _phase;

    public SpinnerElement()
    {
        Role = AccessibilityRole.ProgressBar;
    }

    internal override string? DefaultAccessibleName => HultUIStrings.Current.Loading;

    protected internal override void ApplyTheme(Theme theme)
    {
        var t = theme.Spinner;
        Size = _requestedSize ?? t.Size;
        Color = t.Color ?? theme.Primary;
        DotCount = t.DotCount;
        PeriodSeconds = t.PeriodSeconds;
        TailAlpha = t.TailAlpha;
    }

    public static SpinnerElement New(float? size = null, [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var s = new SpinnerElement { _requestedSize = size };
        if (size is { } px) s.Size = px;
        return s.WithOrigin(file, line);
    }

    private void Start()
    {
        if (_spinning || PeriodSeconds <= 0f || LeavingPicture.Drawing is not null) return;
        _spinning = true;
        Turn();
        _say = Animate.After(SaySeconds, () => { if (_spinning && IsHosted) Announce(AccessibleName ?? DefaultAccessibleName!); });
        // A closed overlay and a closed window keep their host, so the tick never sees those go.
        if (RootHost is IWindowClaimHost host)
        {
            _goneHost = host;
            host.TellWhenGone(this, true);
        }
    }

    private void Turn()
    {
        _tween.Cancel();
        _pulsing = Animate.ReducedMotion;
        _tween = Animate.Value(0f, 1f, v =>
            {
                if (!IsHosted) { Stop(); return; }
                if (_pulsing != Animate.ReducedMotion) { Turn(); v = 0f; }
                _phase = v;
                MarkPaintDirty();
            })
            .Duration(_pulsing ? BusyPulse.Seconds : PeriodSeconds)
            .Ease(Easing.Linear)
            .Loop()
            .Start();
    }

    /// <summary>Where it stopped: how the picture of one that fades out stands.</summary>
    private float _phaseLeft;

    private void Stop()
    {
        _tween.Cancel();
        _say.Cancel();
        _spinning = false;
        if (_phase != 0f) _phaseLeft = _phase;
        _phase = 0f;
        if (_goneHost is { } host)
        {
            _goneHost = null;
            host.TellWhenGone(this, false);
        }
    }

    /// <summary>Its overlay or its window closed, or <c>SetRoot</c> replaced its tree: it stops,
    /// and turns again from its next paint if it is shown again.</summary>
    void IWindowClaimant.LeftWindow()
    {
        _goneHost = null;   // the window has let go of it already
        Stop();
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        Stop();
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        new(Size, Size);

    /// <summary>Unbounded: a box smaller than the spinner still draws the whole spinner, centred.</summary>
    public override Rect? PaintBounds(IRenderContext ctx) => null;

    public override void Render(IRenderContext ctx)
    {
        Start();
        var box = Layout.AbsoluteContentBox;
        float phase = LeavingPicture.Drawing is null ? _phase : _phaseLeft;
        SpinnerRingPainter.Draw(ctx, box.X + box.Width / 2, box.Y + box.Height / 2, Size, Color, DotCount, phase, TailAlpha, _pulsing);
    }

    // ── IRangeValueElement: an indeterminate progress bar reports no value ──
    double IRangeValueElement.Value => 0;
    double IRangeValueElement.Minimum => 0;
    double IRangeValueElement.Maximum => 0;
    double IRangeValueElement.SmallChange => 0;
    double IRangeValueElement.LargeChange => 0;
    bool IRangeValueElement.IsReadOnly => true;
    void IRangeValueElement.SetAccessibleValue(double value) { }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is SpinnerElement s)
        {
            _requestedSize = s._requestedSize;
            Size = s.Size;
            Color = s.Color;
            DotCount = s.DotCount;
            PeriodSeconds = s.PeriodSeconds;
            TailAlpha = s.TailAlpha;
        }
    }
}
