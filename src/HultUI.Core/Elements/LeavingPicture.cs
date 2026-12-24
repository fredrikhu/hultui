using HultUI.Core.Animation;
using HultUI.Core.Components;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// An element that has left with an <see cref="Element.Exit"/>, drawn at its last place until the
/// animation ends (docs/design/ENTER-EXIT.md). Its parent holds it, beside its children; the window
/// holds an overlay's. The element is in no tree: layout, hit testing, the focus and readers never meet it.
/// </summary>
internal sealed class LeavingPicture
{
    /// <summary>How many there are. With none, which is nearly always, nobody has to look for one.</summary>
    internal static int Count { get; private set; }

    /// <summary>The one being drawn now. What drawing does besides painting, a list that makes rows or a
    /// spinner that starts to turn, is not done for it.</summary>
    internal static LeavingPicture? Drawing;

    /// <summary>What left.</summary>
    public readonly Element Content;
    /// <summary>The window it left, or whatever else showed it.</summary>
    public readonly IOverlayHost? Host;
    /// <summary>The parent it left; null for an overlay.</summary>
    public readonly Element? Parent;
    /// <summary>How much of it still shows, from 1 to 0.</summary>
    public float Level { get; private set; }

    /// <summary>An overlay's: its id, which is also its place in the order they opened in, and where it was.</summary>
    public int OverlayId { get; init; }
    public Point OverlayAt { get; init; }

    /// <summary>What had the focus as it left. The focus has gone on, and an empty field without it shows its
    /// placeholder, which would come up as the field fades.</summary>
    public Element? HadFocus { get; private init; }

    /// <summary>Among the parent's children in paint order, the one it is drawn before. Worked out as they are drawn.</summary>
    internal int Before;

    // The element whose Exit it is: Content, or the root a component built.
    private readonly Element _owner;
    private readonly Motion _exit;
    // Where the parent was, and how far Content stood from its place in the flow (a sticky one).
    private readonly Point _parentAt, _stuck;
    private TweenHandle _tween;
    private bool _over;
    // The components in a closed overlay that were to build while it leaves.
    private List<Element>? _missed;

    private LeavingPicture(Element content, Element owner, Motion exit, float level, Element? parent, IOverlayHost? host)
    {
        Content = content;
        _owner = owner;
        _exit = exit;
        Level = level;
        Parent = parent;
        Host = host;
        if (parent is null) return;
        var at = parent.Layout.AbsoluteBorderBox;
        _parentAt = new Point(at.X, at.Y);
        _stuck = content.StickyShift;
    }

    /// <summary>The picture to keep of <paramref name="content"/>, which is about to leave
    /// <paramref name="parent"/>; null for none. Asked before it leaves, as it is then still in its place.</summary>
    public static LeavingPicture? Of(Element content, Element parent)
    {
        if (parent.ManagesOwnChildren || content.LeftOut || content.OverlayHost is null) return null;
        return Exit(content) is var (owner, exit, level) && parent.RootHost is { } host
            ? new LeavingPicture(content, owner, exit, level, parent, host) { HadFocus = parent.FocusManager?.FocusedElement }
            : null;
    }

    /// <summary>The picture to keep of an overlay's <paramref name="content"/>; null for none.</summary>
    public static LeavingPicture? OfOverlay(Element content, IOverlayHost host, int id, Point at, Element? hadFocus) =>
        !content.LeftOut && Exit(content) is var (owner, exit, level)
            ? new LeavingPicture(content, owner, exit, level, null, host) { OverlayId = id, OverlayAt = at, HadFocus = hadFocus }
            : null;

    private static (Element Owner, Motion Exit, float Level)? Exit(Element content)
    {
        var owner = content.MotionOwner;
        float level = owner.MotionLevel;
        return owner.Exit is { IsNone: false } exit && level > 0f && !Animate.ReducedMotion ? (owner, exit, level) : null;
    }

    /// <summary>Starts the animation, once the element has left.</summary>
    /// <param name="repaint">Has what holds the picture drawn again.</param>
    public void Start(Action repaint)
    {
        Count++;
        Content.PictureIs(this);
        (Host as ILeavingHost)?.PictureKept(this);
        _owner.ShowAt(Level);
        // One that left in the middle of its Enter has less to go.
        _tween = Animate.Value(Level, 0f, level => { Level = level; _owner.ShowAt(level); })
            .MarkDirty(repaint).Duration(_exit.Seconds * Level).OnComplete(End).Start();
    }

    /// <summary>Lets go of it, whether the animation has ended or not.</summary>
    public void End()
    {
        if (_over) return;
        _over = true;
        _tween.Cancel();
        Count--;
        _owner.ShowAt(1f);
        Content.PictureIs(null);
        Parent?.LetGoOf(this);
        (Host as ILeavingHost)?.PictureGone(this);
        if (_missed is null) return;
        foreach (var builder in _missed) TreeDiffer.DeferRebuild(builder);
        _missed = null;
        TreeDiffer.DrainDeferred();
    }

    /// <summary>How far from its layout box it is drawn: it moves with its parent.</summary>
    public Point Shift
    {
        get
        {
            var at = Parent!.Layout.AbsoluteBorderBox;
            return new Point(at.X - _parentAt.X + _stuck.X, at.Y - _parentAt.Y + _stuck.Y);
        }
    }

    /// <summary>Whether <paramref name="sibling"/> is drawn over it when it comes last. The others have
    /// moved into its place, and the first opaque one would hide the fade.</summary>
    public bool IsUnder(Element sibling)
    {
        var (mine, its) = (Content.PositionRead, sibling.PositionRead);
        return its.ZIndex > mine.ZIndex
            || its.ZIndex == mine.ZIndex && its.Type != PositionType.Relative && mine.Type == PositionType.Relative;
    }

    /// <summary>
    /// Whether <paramref name="builder"/>, a component, is in an overlay that is leaving, and so waits with
    /// the build it was to run now. Closing an overlay unmounts nothing, and what a choice in a popover
    /// changes is often what the popover shows: it would change, or empty, as it fades.
    /// </summary>
    public static bool Holds(Element builder)
    {
        var top = builder;
        while (top.Parent is { } parent) top = parent;
        if (top.Picture is not { } picture) return false;
        if (picture._missed?.Contains(builder) != true) (picture._missed ??= []).Add(builder);
        return true;
    }
}

/// <summary>A window, which keeps count of the pictures in it: the animations belong to the application, and go
/// on when the window closes.</summary>
internal interface ILeavingHost
{
    void PictureKept(LeavingPicture picture);
    void PictureGone(LeavingPicture picture);
}
