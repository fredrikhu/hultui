using HultUI.Core.Animation;
using HultUI.Core.Components;
using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

// How an element comes and goes (docs/design/ENTER-EXIT.md).
public abstract partial class Element
{
    /// <summary>What few elements have, in a block of its own so that the others do not make room for it.</summary>
    private sealed class Extras
    {
        /// <summary>Announced before a window took the element.</summary>
        public List<(string Text, Accessibility.AnnouncementPoliteness Politeness)>? Announcements;

        public Motion Enter, Exit;
        /// <summary>How much of the element shows while it comes or goes.</summary>
        public float Level = 1f;
        /// <summary>Where its next Enter starts: at the level it had when it came back while it left.</summary>
        public float EnterFrom;
        /// <summary>A window has shown it since it last joined a tree, so it is not on its way in.</summary>
        public bool Shown;
        public TweenHandle Entering;

        /// <summary>The picture this element is the content of.</summary>
        public LeavingPicture? Picture;
        /// <summary>The pictures of children that have left this element.</summary>
        public List<LeavingPicture>? Leaving;
        /// <summary>A child has left with a picture here or further down, ever.</summary>
        public bool HadLeavingBelow;

        /// <summary>What the app says about it where content is split over pages (Element.Pages.cs).</summary>
        public Printing.PageRules Pages;
    }

    private Extras? _extras;
    private Extras MakeExtras() => _extras ??= new Extras { Shown = _overlayHost is not null };

    /// <summary>
    /// The animation the element comes with, when it joins a parent that is on screen already or is shown as an
    /// overlay: <c>Motion.Fade(0.12f)</c>. It takes input and is read from the first frame; only its picture
    /// fades. What comes in with it plays none of its own, and neither does a window's first content. None
    /// with the desktop's reduced motion. See docs/ANIMATIONS.md, "Enter and exit".
    /// </summary>
    public Motion Enter
    {
        get => _extras is { } extras ? extras.Enter : default;
        set { if (Enter != value) MakeExtras().Enter = value; }
    }

    /// <summary>
    /// The animation the element goes with, when it is removed from a parent that is on screen or its overlay
    /// closes: <c>Motion.Fade(0.12f)</c>. It is unmounted and out of the tree at once, as without one. Only
    /// its picture stays, at its last place, until the animation ends: the focus, the pointer, layout and
    /// screen readers cannot see it, and its siblings take its space at once. None with the desktop's reduced
    /// motion. See docs/ANIMATIONS.md, "Enter and exit".
    /// </summary>
    public Motion Exit
    {
        get => _extras is { } extras ? extras.Exit : default;
        set { if (Exit != value) MakeExtras().Exit = value; }
    }

    /// <summary>The element whose Enter and Exit are this one's: a component with none has its root's.</summary>
    internal Element MotionOwner
    {
        get
        {
            var e = this;
            while (e.PassesMotion && e.Enter.IsNone && e.Exit.IsNone && e._children is [var root]) e = root;
            return e;
        }
    }

    private bool PassesMotion => this is ComponentHost or ErrorBoundary;

    internal float MotionLevel => _extras is { } extras ? extras.Level : 1f;
    internal LeavingPicture? Picture => _extras?.Picture;
    internal List<LeavingPicture>? Leaving => _extras?.Leaving;

    /// <summary>Whether a child has left with a picture here or further down, ever: asked only while there are any
    /// (<see cref="LeavingPicture.Count"/>), of an element about to be skipped as out of view.</summary>
    internal bool HadLeavingBelow => _extras is { HadLeavingBelow: true };

    /// <summary>Whether it is drawn as the one with the focus: also in the picture of what left with it.</summary>
    private protected bool LooksFocused => _focused || ReferenceEquals(LeavingPicture.Drawing?.HadFocus, this);

    /// <summary>Paints the element at <paramref name="level"/> of its own opacity, 1 being all of it.</summary>
    internal virtual void ShowAt(float level)
    {
        if (_extras is null && level >= 1f) return;
        MakeExtras().Level = level;
        MarkPaintDirty();
    }

    internal void PictureIs(LeavingPicture? picture) => MakeExtras().Picture = picture;

    private void KeepPicture(LeavingPicture picture)
    {
        (MakeExtras().Leaving ??= []).Add(picture);
        for (var e = this; e is not null; e = e.Parent) e.MakeExtras().HadLeavingBelow = true;
        picture.Start(MarkPaintDirty);
    }

    internal void LetGoOf(LeavingPicture picture)
    {
        if (_extras is not { Leaving: { } leaving } extras) return;
        leaving.Remove(picture);
        if (leaving.Count == 0) extras.Leaving = null;
        MarkPaintDirty();
    }

    /// <summary><paramref name="child"/> has joined, and one of the two has something to do with motion.</summary>
    private void JoinedWithMotion(Element child)
    {
        var owner = child.MotionOwner;
        // It comes back while its picture is leaving: the same element, or a new one for the same key.
        if ((child.Picture ?? PictureOf(child)) is { } old)
        {
            float level = old.Level;
            old.End();
            if (owner._extras is { } back) back.EnterFrom = level;
        }
        if (owner._extras is { Shown: false, Enter.IsNone: false } && !ManagesOwnChildren && IsHosted) owner.StartEnter();
    }

    private LeavingPicture? PictureOf(Element child)
    {
        if (Leaving is not { } leaving) return null;
        foreach (var picture in leaving)
            if (IsBack(picture.Content, child)) return picture;
        return null;

        // A component that comes back has a new host, whose own key is new too.
        static bool IsBack(Element left, Element child) => left is ComponentHost was && child is ComponentHost now
            ? ReferenceEquals(was.Component, now.Component)
                || left.Key == child.Key && was.Component.GetType() == now.Component.GetType()
            : child.Key is not null && left.Key == child.Key && left.GetType() == child.GetType();
    }

    /// <summary>Plays <see cref="Enter"/>, on the element whose it is (<see cref="MotionOwner"/>).</summary>
    internal void StartEnter()
    {
        if (_extras is not { Enter.IsNone: false } extras) return;
        float from = extras.EnterFrom;
        extras.EnterFrom = 0f;
        extras.Shown = true;
        extras.Entering.Cancel();
        if (from >= 1f || Animate.ReducedMotion) return;
        ShowAt(from);
        extras.Entering = Animate.Value(from, 1f, ShowAt).MarkDirty(MarkPaintDirty)
            .Duration(extras.Enter.Seconds * (1f - from)).Start();
    }

    /// <summary>The element is unmounted: it takes nothing of this along, and lets go of what was leaving it.</summary>
    private void ForgetMotion(Extras extras)
    {
        extras.Announcements = null;   // gone before a window took it: a rebuild's twin
        extras.Shown = false;
        extras.EnterFrom = 0f;
        extras.Entering.Cancel();
        if (extras.Level < 1f) ShowAt(1f);
        while (extras.Leaving is [.., var last]) last.End();
    }
}
