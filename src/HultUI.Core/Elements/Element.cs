using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Core.Threading;

namespace HultUI.Core.Elements;

public abstract partial class Element
{
    // ──── Identity ────
    public ElementId Id { get; } = ElementId.New();
    public string? Key { get; set; }

    /// <summary>
    /// A name for the element, for debugging and for finding it. A control with no
    /// <see cref="AccessibleName"/> and no text of its own is named by it for screen readers, so a
    /// change tells them, as a change of <see cref="AccessibleName"/> does.
    /// </summary>
    public string? Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Name);
        }
    }
    private string? _name;

    /// <summary>
    /// Stable, non-localized identifier exposed to UI Automation as AutomationId.
    /// Unlike the accessible name, it's meant for test/automation selectors
    /// (e.g. FlaUI's <c>ByAutomationId</c>), so keep it constant across runs.
    /// A change reaches UI Automation with the next frame; no event is raised for it.
    /// </summary>
    public string? AutomationId
    {
        get => _automationId;
        set
        {
            if (_automationId == value) return;
            _automationId = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.AutomationId);
        }
    }
    private string? _automationId;

    // ──── Source origin (DevTools) ────
    // Storage is conditional, unlike the factory parameters that feed it: two extra
    // fields on every Element is real memory at 10k+ elements, and nothing on the
    // layout, style, render, or hit-test paths ever reads them.
#if HULTUI_ELEMENT_ORIGIN
    private string? _originFile;
    private int _originLine;
#endif

    /// <summary>
    /// Where this element was created — the source file and line of the factory call.
    /// Null when the build has origins compiled out (see <c>HultUIElementOrigin</c> in
    /// Directory.Build.targets) or when the element was constructed directly rather
    /// than through a factory.
    /// </summary>
    public ElementOrigin? Origin
    {
#if HULTUI_ELEMENT_ORIGIN
        get => _originFile is null ? null : new ElementOrigin(_originFile, _originLine);
#else
        get => null;
#endif
    }

    internal void SetOrigin(string? file, int line)
    {
#if HULTUI_ELEMENT_ORIGIN
        _originFile = file;
        _originLine = line;
#endif
    }

    /// <summary>
    /// Adopts <paramref name="source"/>'s origin during reconciliation. Usually a
    /// no-op — the same call site rebuilt — but a retained element can be reused for
    /// a different branch of a conditional build, and then its origin has moved.
    /// </summary>
    private void CopyOriginFrom(Element source)
    {
#if HULTUI_ELEMENT_ORIGIN
        _originFile = source._originFile;
        _originLine = source._originLine;
#endif
    }

    // ──── Tree structure ────
    public Element? Parent
    {
        get => _parent;
        internal set
        {
            _parent = value;
            bool disabled = value is { IsEffectivelyEnabled: false };
            if (disabled != _disabledAbove) DisabledAboveChanged(disabled);
        }
    }
    private Element? _parent;

    // Allocated on first child: roughly half of a real tree is leaves (text,
    // icons), and an empty List per leaf adds up at 10k+ elements.
    private ChildList? _children;
    public IReadOnlyList<Element> Children => (IReadOnlyList<Element>?)_children ?? [];

    /// <summary>
    /// <see cref="Children"/> in the order they are painted, and hit-tested from the back:
    /// by ZIndex, a sticky child after the others at its ZIndex, then in list order
    /// (<see cref="ZOrderHelper"/>). The renderer and the hit tester ask for it on every element
    /// of every frame and every pointer move, so it is worked out on the first ask and kept
    /// until the child list changes or a child's ZIndex or position type is set — a change
    /// layout never sees: a ZIndex written in a handler asks only for a repaint.
    /// </summary>
    internal IReadOnlyList<Element> ChildrenInZOrder
    {
        get
        {
            var children = _children;
            if (children is not { Count: > 1 })
                return Children;
            var order = children.ZOrder ??= ZOrderHelper.Order(children);
            return order.Length == 0 ? children : order;
        }
    }

    /// <summary>A child's ZIndex or position type was set (<see cref="PositionStyle"/>): the
    /// order <see cref="ChildrenInZOrder"/> keeps is worked out again on the next ask.</summary>
    internal void ChildZOrderChanged()
    {
        if (_children is { } children)
            children.ZOrder = null;
    }

    // ──── Layout input ────
    // Style objects are allocated on first write. Most elements never touch
    // Grid/GridItem/Position (and leaves often never touch Flex/Box), so eager
    // allocation dominated element-construction cost and GC churn in large
    // trees. Public getters keep the fluent API unchanged; hot read paths
    // (layout, render, hit test, style resolution) go through the *Read
    // accessors below, which fall back to a shared immutable default instead
    // of allocating. The defaults must never be mutated — reads only.
    private FlexStyle? _flex;
    private BoxStyle? _box;
    private PositionStyle? _position;
    private GridStyle? _grid;
    private GridItemStyle? _gridItem;

    public FlexStyle Flex => _flex ??= new();
    public BoxStyle Box => _box ??= new();
    public PositionStyle Position => _position ??= new(this);
    public GridStyle Grid => _grid ??= new();
    public GridItemStyle GridItem => _gridItem ??= new();

    internal FlexStyle FlexRead => _flex ?? FlexStyle.Default;
    internal BoxStyle BoxRead => _box ?? BoxStyle.Default;
    internal PositionStyle PositionRead => _position ?? PositionStyle.Default;
    internal GridStyle GridRead => _grid ?? GridStyle.Default;
    internal GridItemStyle GridItemRead => _gridItem ?? GridItemStyle.Default;

    // ──── Layout output ────

    private LayoutResult _layout;

    /// <summary>
    /// Where this element ended up: its box, in both local and absolute coordinates. Written
    /// by the layout pass, read by rendering, hit testing and app code.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// In a strict-lifetime build, when this element has been replaced by reconciliation —
    /// see <see cref="IsDetached"/>. Its layout was never computed and never will be, so the
    /// value would be a zero box or whatever the last pass left behind.
    /// </exception>
    public LayoutResult Layout
    {
        get
        {
#if HULTUI_STRICT_LIFETIME
            if (_detached) ThrowDetached(nameof(Layout));
#endif
            return _layout;
        }
        internal set
        {
            _layout = value;
            if (LayoutWatch.On) LayoutWatch.Wrote(this);
        }
    }

    /// <summary>
    /// What every ancestor scroll view subtracts from this element's position when painting
    /// and hit-testing.
    ///
    /// <para>A scroll view does not move its children — their layout boxes are computed once
    /// and stay where the content says they are. Scrolling is a translate applied at paint
    /// time and mirrored in the hit tester, so inside a scrolled view
    /// <see cref="LayoutResult.AbsoluteBorderBox"/> is not where the element appears.</para>
    /// </summary>
    public Point AncestorScrollOffset
    {
        get
        {
            float x = 0, y = 0;
            for (var parent = Parent; parent is not null; parent = parent.Parent)
                if (parent is ScrollViewElement scroll)
                {
                    x += scroll.ScrollShiftX;
                    y += scroll.ScrollOffsetY;
                }
            return new Point(x, y);
        }
    }

    /// <summary>
    /// Draw the theme's two-ring focus visual around this element while it has focus. On, so that
    /// whatever takes the focus shows it (WCAG 2.4.7).
    ///
    /// <para>Turn it off where the element shows the focus its own way, as a text box lights its
    /// underline and a list draws its cursor's row, or it is said twice. The visual is drawn
    /// <i>outside</i> the element, over what is beside it: in a tight row leave it a few pixels.</para>
    /// </summary>
    public bool ShowsFocusVisual { get => _showsFocusVisual ?? NeedsFocusVisual; set => _showsFocusVisual = value; }
    private bool? _showsFocusVisual;

    /// <summary><see cref="ShowsFocusVisual"/> until it is set: false for an element that shows its focus itself.</summary>
    private protected virtual bool NeedsFocusVisual => true;

    /// <summary>
    /// This element's border box in window coordinates — where it actually is on screen, with
    /// every ancestor's scroll applied. Inside an overlay it is relative to the overlay, which is
    /// the space the overlay's pointer events arrive in; <see cref="WindowBorderBox"/> is where it
    /// is in the window.
    ///
    /// <para>This is what anything positioning itself <i>against</i> an element wants: an
    /// overlay, a tooltip, a synthesized click. Using the layout box instead is silently
    /// correct until something scrolls and then silently wrong, which is how a dropdown ended
    /// up opening a third of a page away from the control it belongs to.</para>
    ///
    /// <para>Inside a scaled, moved or rotated subtree (<see cref="Transform"/>) it is where the box is
    /// drawn: scaled and moved with it, and under a rotation the rotated box's axis-aligned bounds, as a
    /// browser's <c>getBoundingClientRect</c> gives them.</para>
    /// </summary>
    public Rect ScreenBorderBox
    {
        get
        {
            if (ScreenTransform is { } m) return MapRect(Layout.AbsoluteBorderBox, m);
            var offset = AncestorScrollOffset;
            var stuck = StickyShiftWithAncestors;
            var box = Layout.AbsoluteBorderBox;
            return new Rect(box.X - offset.X + stuck.X, box.Y - offset.Y + stuck.Y, box.Width, box.Height);
        }
    }

    /// <summary><see cref="ScreenBorderBox"/> less this element's own border and padding.</summary>
    public Rect ScreenContentBox
    {
        get
        {
            if (ScreenTransform is { } m) return MapRect(Layout.AbsoluteContentBox, m);
            var offset = AncestorScrollOffset;
            var stuck = StickyShiftWithAncestors;
            var box = Layout.AbsoluteContentBox;
            return new Rect(box.X - offset.X + stuck.X, box.Y - offset.Y + stuck.Y, box.Width, box.Height);
        }
    }

    /// <summary>
    /// Where this element is in the window, overlay or not: <see cref="ScreenBorderBox"/> plus,
    /// inside an overlay, the overlay's place. What anything positioned in the window against an
    /// element wants — another overlay opened from it, a focus ring, a synthesized click. Using
    /// <see cref="ScreenBorderBox"/> for those is right in the main tree and in a dialog (whose
    /// overlay covers the window from its corner), and off by the overlay's offset in a popover:
    /// a dropdown in one opened that far away.
    /// </summary>
    public Rect WindowBorderBox
    {
        get
        {
            var box = ScreenBorderBox;
            var origin = TreeOrigin;
            return new Rect(box.X + origin.X, box.Y + origin.Y, box.Width, box.Height);
        }
    }

    /// <summary><see cref="WindowBorderBox"/> less this element's own border and padding.</summary>
    public Rect WindowContentBox
    {
        get
        {
            var box = ScreenContentBox;
            var origin = TreeOrigin;
            return new Rect(box.X + origin.X, box.Y + origin.Y, box.Width, box.Height);
        }
    }

    /// <summary><paramref name="box"/>, in the unscrolled layout space of
    /// <see cref="LayoutResult.AbsoluteBorderBox"/>, where it is in the window: a part of this element, as
    /// <see cref="WindowBorderBox"/> is the whole.</summary>
    internal Rect LayoutToWindow(Rect box)
    {
        var origin = TreeOrigin;
        if (ScreenTransform is { } m) return MapRect(box, m).Translate(origin.X, origin.Y);
        var offset = AncestorScrollOffset;
        var stuck = StickyShiftWithAncestors;
        return box.Translate(origin.X - offset.X + stuck.X, origin.Y - offset.Y + stuck.Y);
    }

    /// <summary>
    /// A point where this element's pointer events arrive (the window's space, or its overlay's)
    /// taken back into the unscrolled layout space of <see cref="LayoutResult.AbsoluteBorderBox"/>:
    /// the inverse of <see cref="ScreenBorderBox"/>'s shift. An editor that maps the pointer to a
    /// place in its text from its layout box needs it, or every scroll view above it moves the
    /// click by as far as it has scrolled. Inside a transformed subtree the transforms are undone too
    /// (<see cref="ScreenTransform"/>, inverted), so a click in a text box in a zoomed view lands on the
    /// character under it.
    /// </summary>
    internal Point PointerToLayout(Point pointer)
    {
        if (ScreenTransform is { } m)
        {
            // A transform of no size draws nothing to point at: the point stays where it is.
            if (!System.Numerics.Matrix3x2.Invert(m, out var inverse)) return pointer;
            var v = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(pointer.X, pointer.Y), inverse);
            return new Point(v.X, v.Y);
        }
        var offset = AncestorScrollOffset;
        var stuck = StickyShiftWithAncestors;
        return new Point(pointer.X + offset.X - stuck.X, pointer.Y + offset.Y - stuck.Y);
    }

    /// <summary><see cref="PointerToLayout"/> the other way: where a point of this element's layout space is
    /// drawn, in the space its pointer events arrive in.</summary>
    internal Point LayoutToPointer(Point layout)
    {
        if (ScreenTransform is { } m)
        {
            var v = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(layout.X, layout.Y), m);
            return new Point(v.X, v.Y);
        }
        var offset = AncestorScrollOffset;
        var stuck = StickyShiftWithAncestors;
        return new Point(layout.X - offset.X + stuck.X, layout.Y - offset.Y + stuck.Y);
    }

    /// <summary>Where the overlay this element is the root of sits in the window, kept by the
    /// host; zero for the main tree.</summary>
    internal Point OverlayOrigin { get; set; }

    private Point TreeOrigin
    {
        get
        {
            var top = this;
            while (top.Parent is { } parent) top = parent;
            return top.OverlayOrigin;
        }
    }

    /// <summary>
    /// How far a <see cref="PositionType.Sticky"/> element is moved from its place in the flow
    /// right now; zero for any other. Worked out from the nearest scroll view's offset each time
    /// it is asked — scrolling moves it, layout does not — and applied by the renderer, the hit
    /// tester and the accessibility tree alike, and by <see cref="ScreenBorderBox"/>.
    /// </summary>
    internal Point StickyShift
    {
        get
        {
            var pos = PositionRead;
            if (pos.Type != PositionType.Sticky || Parent is not { } parent) return default;
            ScrollViewElement? scroller = null;
            for (var e = parent; e is not null; e = e.Parent)
                if (e is ScrollViewElement sv) { scroller = sv; break; }
            if (scroller is null) return default;

            // The viewport, in the layout space the content is laid out in: the scroll view's
            // content box, moved along by how far it has scrolled.
            var view = scroller.Layout.AbsoluteContentBox;
            var box = Layout.AbsoluteBorderBox;
            // The parent's content box bounds it — unless the parent is the scroll view itself,
            // whose box is only the viewport: then the view says, and a plain one holds it across
            // everything that scrolls.
            var room = ReferenceEquals(parent, scroller) ? scroller.StickyRoom(box, view) : parent.Layout.AbsoluteContentBox;
            float across = scroller.ScrollShiftX;
            // From right to left the same, measured from the right: Left is the side a line starts on.
            float dx = parent.IsRightToLeft
                ? -Stick(-box.Right, -box.X, -(view.Right + across), -(view.X + across),
                    pos.Left, pos.Right, -room.Right, -room.X, view.Width)
                : Stick(box.X, box.Right, view.X + across, view.Right + across,
                    pos.Left, pos.Right, room.X, room.Right, view.Width);
            float dy = Stick(box.Y, box.Bottom, view.Y + scroller.ScrollOffsetY, view.Bottom + scroller.ScrollOffsetY,
                pos.Top, pos.Bottom, room.Y, room.Bottom, view.Height);
            return new Point(dx, dy);
        }
    }

    /// <summary>
    /// One axis of <see cref="StickyShift"/>: pushed in to the start inset while the viewport has
    /// passed the element's start, or back to the end inset while its end is beyond the
    /// viewport's — never out of the parent's content box.
    /// </summary>
    private static float Stick(float start, float end, float viewStart, float viewEnd,
        Dimension startInset, Dimension endInset, float roomStart, float roomEnd, float viewSize)
    {
        if (startInset.Resolve(viewSize) is { } s && start < viewStart + s)
            return MathF.Min(viewStart + s - start, MathF.Max(0f, roomEnd - end));
        if (endInset.Resolve(viewSize) is { } e && end > viewEnd - e)
            return MathF.Max(viewEnd - e - end, MathF.Min(0f, roomStart - start));
        return 0f;
    }

    /// <summary>The sticky shifts of this element and every ancestor: what moves it on screen
    /// besides the scroll views.</summary>
    private Point StickyShiftWithAncestors
    {
        get
        {
            float x = 0, y = 0;
            for (Element? e = this; e is not null; e = e.Parent)
            {
                if (e.PositionRead.Type != PositionType.Sticky) continue;
                var shift = e.StickyShift;
                x += shift.X;
                y += shift.Y;
            }
            return new Point(x, y);
        }
    }

    // ──── Lifetime ────

    private bool _detached;

    /// <summary>
    /// True once reconciliation has replaced this element with a live counterpart and
    /// discarded it.
    ///
    /// <para>Every rebuild constructs a fresh element tree. The reconciler patches that tree's
    /// values into the live one and throws the fresh elements away, so a reference to one is
    /// live for exactly one frame. Reading such an element's <see cref="Layout"/> gives
    /// geometry that was never computed, and writing its state — a scroll offset, a selection —
    /// changes nothing anyone will see. Neither fails on its own, which is what makes it an
    /// expensive mistake to find.</para>
    ///
    /// <para>Hold a <see cref="Reactivity.Ref{T}"/> instead: the reconciler repoints it at the
    /// live element on every patch. Inside an event handler, <c>e.CurrentTarget</c> is already
    /// the live element.</para>
    /// </summary>
    public bool IsDetached => _detached;

    /// <summary>
    /// Whether this element hangs off a root a window is showing. <see cref="OnMounted"/>
    /// means "got a parent", which the freshly built twin of a rebuild also does, so an
    /// element that drives its own animation asks this instead: a twin's root has no host,
    /// a discarded root and a removed subtree's top have had their host cleared, and only
    /// what is actually on screen says yes. A walk to the root, cheap enough for a
    /// per-frame check.
    ///
    /// <para>Removal unmounts the whole removed subtree, so <see cref="OnUnmounted"/> covers
    /// that exit. This check is for the two that never unmount: the twin, and a root
    /// dropped by <c>Window.SetRoot</c>.</para>
    /// </summary>
    public bool IsHosted => RootHost is not null;

    /// <summary>The host of the root this element hangs off, the window showing it, or null where
    /// <see cref="IsHosted"/> says no. The element's own <see cref="OverlayHost"/> is a copy the style
    /// pass made, which a <c>Window.SetRoot</c> does not clear. An overlay that has closed and still fades
    /// (<see cref="Exit"/>) has none: what is drawn of it is its picture, and a video in it that listened again as it
    /// was drawn would keep the display awake for good.</summary>
    internal IOverlayHost? RootHost
    {
        get
        {
            if (_detached) return null;
            var e = this;
            while (e.Parent is not null) e = e.Parent;
            return LeavingPicture.Count > 0 && e.Picture is not null ? null : e.OverlayHost;
        }
    }

    /// <summary>
    /// Whether a detached-element access throws. Compiled in for strict-lifetime builds only
    /// (Debug by default — see Directory.Build.targets), and switchable at runtime for a test
    /// that means to inspect a discarded element.
    /// </summary>
    public static bool StrictLifetimeChecks { get; set; } = true;

    /// <summary>
    /// Marks this element as replaced. Called by the reconciler on the freshly built element
    /// once its values have been patched into the live one.
    /// </summary>
    internal void MarkDetached() => _detached = true;

    /// <summary>
    /// Throws if this element has been replaced by reconciliation. For live-only state whose
    /// setter would otherwise accept the write and drop it.
    /// </summary>
    internal void ThrowIfDetached(string member)
    {
#if HULTUI_STRICT_LIFETIME
        if (_detached) ThrowDetached(member);
#endif
    }

#if HULTUI_STRICT_LIFETIME
    private void ThrowDetached(string member)
    {
        if (!StrictLifetimeChecks) return;

        string where = Origin is { } origin ? $" created at {origin}" : "";
        string? label = Name ?? AutomationId;
        string what = label is null ? "" : $" '{label}'";
        throw new InvalidOperationException(
            $"{GetType().Name}{what}{where} was replaced by reconciliation, so its "
            + $"{member} is meaningless — reads are stale and writes are dropped. "
            + "This element came from a build that has since been patched into the live tree "
            + "and discarded. Hold a Ref<T> and use its Current, or reach the live element "
            + "through an event's CurrentTarget. "
            + $"Set {nameof(Element)}.{nameof(StrictLifetimeChecks)} = false to allow it.");
    }
#endif

    // ──── Style / Inheritance ────
    private InheritedStyle? _inherited;
    public InheritedStyle Inherited => _inherited ??= new();
    internal InheritedStyle InheritedRead => _inherited ?? InheritedStyle.Default;
    public ResolvedInheritedStyle ResolvedInherited { get; internal set; }

    /// <summary>
    /// Called during style resolution to apply theme-dependent visual properties.
    /// Override in themed elements (Button, TextInput, etc.) to read from the theme.
    /// </summary>
    protected internal virtual void ApplyTheme(Theme theme) { }

    /// <summary>
    /// The window this element is in now has another display scale (it moved to a monitor at
    /// another scale, or the scale of its monitor changed). Called by the window on every
    /// element of its tree and its overlays, before its <c>Resized</c> event. An element that
    /// keeps what it made for the old scale lets it go here; most keep nothing.
    /// </summary>
    internal virtual void OnDisplayScaleChanged() { }

    /// <summary>
    /// The fonts the window's text resolves to changed (<c>Application.RegisterFont</c>): a family
    /// name may now find another face, though no style changed. Called by the window on every
    /// element of its tree and its overlays, each of which it then marks for layout. An element
    /// that keeps a face's measurements by style lets them go here; most keep nothing.
    /// </summary>
    internal virtual void OnFontsChanged() { }

    /// <summary>
    /// The text HultUI shows by itself is in another language now (<see cref="Localization.Strings.Use"/>).
    /// Called by the window on every element of its tree and its overlays, each of which it then marks
    /// for layout. A control that wrote such text into a part it keeps writes it again here; one that
    /// reads it as it measures, draws or is named has nothing to do.
    /// </summary>
    internal virtual void OnStringsChanged() { }

    // ──── Visual ────
    private float _opacity = 1f;
    public float Opacity
    {
        get => _opacity;
        set
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            if (_opacity == clamped) return;
            _opacity = clamped;
            MarkPaintDirty();
        }
    }

    /// <summary>
    /// What the renderer paints this subtree at: <see cref="Opacity"/>, dimmed further where a
    /// disabled part of the window begins (<see cref="IsEnabled"/>), which leaves
    /// <see cref="Opacity"/> as it is, the app's to set and animate. Only the topmost disabled
    /// element dims, so a disabled button in a disabled form is as dim as the form. And fainter while it
    /// comes or goes (<see cref="Enter"/>, <see cref="Exit"/>), which is not the app's opacity either.
    /// </summary>
    internal float RenderOpacity
    {
        get
        {
            float opacity = _disabled && !_disabledAbove ? _opacity * DisabledOpacity : _opacity;
            return _extras is { } extras ? opacity * extras.Level : opacity;
        }
    }

    /// <summary>How much of its colour the element keeps while disabled: as much as a disabled
    /// button in the theme.</summary>
    private protected virtual float DisabledOpacity => ((OverlayHost ?? LeavingPicture.Drawing?.Host)?.ActiveTheme ?? Theme.Light).Button.DisabledOpacity;

    // ──── Enabled ────

    /// <summary>
    /// False switches off this element and everything inside it: no press, click, key or typed text
    /// reaches a handler in it, Tab passes it, it is dimmed, and a reader is told it is unavailable.
    /// A field, a whole form, a button. True, the default, leaves it to the elements above: one inside
    /// a disabled element is off whatever its own setting (<see cref="IsEffectivelyEnabled"/>).
    /// <para>What stays: its tooltip shows, so it can say why; the wheel, a finger and the scrollbar
    /// scroll what scrolls in it; and the elements above it still hear the presses and keys, but not
    /// its click. The focus inside it stays where it is, for the element to have back when it is
    /// enabled again (a form disabled while it saves): until then its keys go to the elements above,
    /// and Tab goes on from there.</para>
    /// </summary>
    public bool IsEnabled
    {
        get => !_disabled;
        set
        {
            if (_disabled == !value) return;
            _disabled = !value;
            if (_disabledAbove) return;   // off with or without it
            EffectivelyEnabledChanged();
            MarkPaintDirty();
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsEnabled);
        }
    }
    private bool _disabled;

    /// <summary>Whether the element takes input: it and every element above it are enabled
    /// (<see cref="IsEnabled"/>).</summary>
    public bool IsEffectivelyEnabled => !(_disabled || _disabledAbove);

    // An element above is disabled: kept on each element as its parent or the setting above changes,
    // because every press, move and Tab asks.
    private bool _disabledAbove;

    private void DisabledAboveChanged(bool disabled)
    {
        _disabledAbove = disabled;
        if (!_disabled) EffectivelyEnabledChanged();
    }

    private void EffectivelyEnabledChanged()
    {
        bool disabled = !IsEffectivelyEnabled;
        if (_children is { } children)
            for (int i = 0; i < children.Count; i++)
                if (children[i]._disabledAbove != disabled) children[i].DisabledAboveChanged(disabled);
        // The hover and press styles come off with the pointer still there, and back.
        if (_interaction is { } s && (_hovered || _pressed))
        {
            s.Hovered = _hovered && !disabled;
            s.Pressed = _pressed && !disabled;
            s.Recompute(this, animate: false);
        }
        OnTakesEditsChanged();
        FocusManager?.NotifyEnabledChanged();
    }

    /// <summary>
    /// The <c>ReadOnly</c> of a field: its value can be read, selected and copied, and the user cannot
    /// change it. It has the focus and the pointer as any other, unlike a disabled one. Kept with what the
    /// element tells a reader, which is told it.
    /// </summary>
    private protected bool IsReadOnlyField
    {
        get => _semantics is { ReadOnly: true };
        set
        {
            if (IsReadOnlyField == value) return;
            _semantics = (_semantics ?? new()) with { ReadOnly = value };
            OnReadOnlyChanged();
        }
    }

    private protected virtual void OnReadOnlyChanged()
    {
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsReadOnly);
        MarkPaintDirty();   // its caret, or the part the keys are on
        if (_focused) FocusManager?.NotifyTextInputChanged();
        OnTakesEditsChanged();
    }

    /// <summary>Whether the user can change the value of the field this is.</summary>
    internal bool TakesEdits => IsEffectivelyEnabled && !IsReadOnlyField;

    /// <summary><see cref="TakesEdits"/> may have changed: a field ends an edit it was in the middle of. A
    /// press on a disabled one is ended for it, with a <see cref="PointerCancelEvent"/>.</summary>
    private protected virtual void OnTakesEditsChanged() { }

    /// <summary>This element, or the nearest above it that is enabled: where a press on it, its keys
    /// and its context menu go from. Null when the whole tree is disabled.</summary>
    internal Element? NearestEnabled
    {
        get
        {
            var e = this;
            while (e is { IsEffectivelyEnabled: false }) e = e._parent;
            return e;
        }
    }

    /// <summary>
    /// Whether assistive technology should offer this element as enabled: false when it is disabled
    /// (<see cref="IsEffectivelyEnabled"/>) or the app marked it unavailable
    /// (<see cref="AccessibleEnabled"/>).
    /// </summary>
    internal bool IsEnabledForAccessibility => _accessibleEnabled && IsEffectivelyEnabled;

    /// <summary>
    /// False marks an element unavailable to assistive technology, and changes nothing else: for a
    /// control the app draws and disables itself. <see cref="IsEnabled"/> is the setting that also
    /// stops the input, dims the element and covers what is inside it. This one is read as UIA's
    /// IsEnabled and AT-SPI's enabled and sensitive states, and a reader can no longer invoke, toggle,
    /// select, expand or set the value of the element.
    /// <para>As <c>aria-disabled</c>, the element keeps the focus, the pointer and the keys, so an app
    /// that marks it also stops its own handlers acting.</para>
    /// </summary>
    public bool AccessibleEnabled
    {
        get => _accessibleEnabled;
        set
        {
            if (_accessibleEnabled == value) return;
            _accessibleEnabled = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsEnabled);
        }
    }
    private bool _accessibleEnabled = true;

    /// <summary>
    /// A 2D transform (rotate/scale/translate) applied to this element and its
    /// subtree at render and hit-test time. Null = identity (no cost).
    /// </summary>
    private Transform2D? _transform;
    public Transform2D? Transform
    {
        get => _transform;
        set
        {
            if (Nullable.Equals(_transform, value)) return;
            bool had = HasTransform;
            _transform = value;
            HasTransform = value is { } t && !t.IsIdentity;
            MarkPaintDirty();
            // Where this element and everything under it shows moved, as a scroll moves a view's content:
            // a reader's highlight and the boxes its clicks aim at follow (on the coalesced schedule a
            // scroll's change goes on).
            if (had || HasTransform) NotifyAccessibilityPropertyChanged(AccessibilityProperties.BoundingRect);
        }
    }

    /// <summary>Whether <see cref="Transform"/> is set and not the identity: one field read for the
    /// walks that pass every element (drawing, hit testing, accessibility, <see cref="ScreenTransform"/>).</summary>
    internal bool HasTransform { get; private set; }

    /// <summary>This element's <see cref="Transform"/> as the matrix drawing concatenates, pivoting on
    /// the centre of its layout box. Only when <see cref="HasTransform"/>.</summary>
    internal System.Numerics.Matrix3x2 TransformMatrix
    {
        get
        {
            var b = Layout.AbsoluteBorderBox;
            return _transform!.Value.ToMatrix(b.X + b.Width * 0.5f, b.Y + b.Height * 0.5f);
        }
    }

    /// <summary>
    /// Where this element's layout space (<see cref="LayoutResult.AbsoluteBorderBox"/>'s) is drawn, in
    /// its tree's (the space <see cref="ScreenBorderBox"/> is in), when this element or an ancestor has
    /// a <see cref="Transform"/>: every transform, scroll view's offset and sticky shift on the way up,
    /// in the order drawing applies them. Null when none has a transform, as for almost every element:
    /// one field read per ancestor. Internal (docs/design/ELEMENT-TRANSFORM.md §7).
    /// </summary>
    internal System.Numerics.Matrix3x2? ScreenTransform
    {
        get
        {
            Element? e = this;
            while (e is not null && !e.HasTransform) e = e.Parent;
            if (e is null) return null;
            var m = System.Numerics.Matrix3x2.Identity;
            for (e = this; e is not null; e = e.Parent)
            {
                // Drawing pushes an element's sticky shift, then its transform, then (for its content)
                // a scroll view's offset: from the inside out, the offset of the view it is in comes last.
                if (e.HasTransform) m *= e.TransformMatrix;
                if (e.PositionRead.Type == PositionType.Sticky)
                {
                    var shift = e.StickyShift;
                    m *= System.Numerics.Matrix3x2.CreateTranslation(shift.X, shift.Y);
                }
                if (e.Parent is ScrollViewElement scroll)
                    m *= System.Numerics.Matrix3x2.CreateTranslation(-scroll.ScrollShiftX, -scroll.ScrollOffsetY);
            }
            return m;
        }
    }

    /// <summary>The axis-aligned box round <paramref name="r"/> mapped through <paramref name="m"/>: the
    /// rectangle itself for a scale and a move, the rotated one's bounds under a rotation.</summary>
    internal static Rect MapRect(Rect r, System.Numerics.Matrix3x2 m)
    {
        var a = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(r.X, r.Y), m);
        var b = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(r.Right, r.Y), m);
        var c = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(r.X, r.Bottom), m);
        var d = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(r.Right, r.Bottom), m);
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X));
        float minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float maxX = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
        float maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    // ──── Interaction state (hover / press / focus) ────
    private InteractionStyles? _interaction;
    private InteractionStyles Interaction => _interaction ??= new InteractionStyles();

    // Hover, press and focus are recorded for every element, not only those with interaction
    // styles: they used to live in the interaction state, which exists only once such a style
    // is registered, so an unstyled element read false while the pointer was over it or it
    // had focus. The state is not created on demand either — its first recompute snapshots
    // the element's visuals, and a later one would revert an app's own changes.
    private bool _hovered, _pressed, _focused;

    /// <summary>Its drawing threw and the application went on: it is not drawn until it changes
    /// (<see cref="Rendering.ElementRenderer.RetryChanged"/>).</summary>
    internal bool LeftOut;

    /// <summary>True while the pointer is over this element or a descendant. Its change marks
    /// nothing: an element that draws from it shows that with <c>.OnHover</c> or an enter or leave
    /// handler, which get the frame that draws it.</summary>
    public bool IsHovered => _hovered;
    /// <summary>True while the pointer is pressed on this element or a descendant.</summary>
    public bool IsPressed => _pressed;
    /// <summary>True while this element holds keyboard focus.</summary>
    public bool IsFocused => _focused;

    /// <summary>Whether this element draws something from its children's <see cref="IsHovered"/>
    /// (a list's tint under the row the pointer is on), so that a child's hover changes how it
    /// looks with nothing marked dirty. See <c>PointerState.DrawnHoverChanges</c>.</summary>
    internal virtual bool DrawsChildHover => false;

    /// <summary>Whether the pointer, now at <paramref name="window"/>, is still this hovered element's although
    /// it is over something else: on a tooltip the element shows itself (<see cref="IOverlayHost.ShowTooltip"/>),
    /// or on its way there. The window leaves the hover as it was then, so the tooltip can be read with a
    /// magnifier that follows the pointer (WCAG 1.4.13). A press still goes to what is under it.</summary>
    internal virtual bool HoldsHover(Point window) => false;

    internal void AddHoverStyle(Action<Element> style) => Interaction.OnHover += style;
    internal void AddPressedStyle(Action<Element> style) => Interaction.OnPressed += style;
    internal void AddFocusStyle(Action<Element> style) => Interaction.OnFocus += style;
    internal void AddTransition(Animation.TransitionProperty property, float seconds, Func<float, float> easing) =>
        Interaction.AddTransition(property, seconds, easing);

    // Called by the event pipeline (PointerState / FocusManager) when interaction
    // state changes; no-ops when the element has no interaction styling registered.
    internal void SetInteractionHovered(bool value)
    {
        _hovered = value;
        value &= IsEffectivelyEnabled;   // a disabled element does not light up
        if (_interaction is { } s && s.Hovered != value) { s.Hovered = value; s.Recompute(this, animate: true); }
        if (IsMenuEntry) NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
    }

    /// <summary>An entry directly in a menu an app draws with elements, which is selected to a
    /// reader while the pointer is on it. Not one in a menu bar: that bar's title has no selection.</summary>
    internal bool IsMenuEntry => Role == AccessibilityRole.MenuItem && Parent is { Role: AccessibilityRole.Menu };

    internal void SetInteractionPressed(bool value)
    {
        _pressed = value;
        value &= IsEffectivelyEnabled;
        if (_interaction is { } s && s.Pressed != value) { s.Pressed = value; s.Recompute(this, animate: true); }
    }
    internal void SetInteractionFocused(bool value)
    {
        if (_focused && !value && _refs is not null) LeaveField();
        _focused = value;
        if (_interaction is { } s && s.Focused != value) { s.Focused = value; s.Recompute(this, animate: true); }
    }

    // Called by the reconciler after a full patch: the visual props now hold the new
    // base, so re-snapshot it and re-apply whatever states are currently active
    // (without animating — a rebuild shouldn't trigger transitions).
    internal void RefreshInteractionAfterPatch()
    {
        if (_interaction is { } s) { s.InvalidateBase(); s.Recompute(this, animate: false); }
    }

    /// <summary>
    /// Changes the live element's own look with no build, such as moving a ring from one card to
    /// another (<see cref="Components.KeptElements{TState}.Live"/>), so that its hover, press and
    /// focus styles layer over the new look. Set directly instead, a background or border lasts only
    /// until the next of those states comes or goes: the element goes back to the look it was built
    /// with or first hovered with, which those styles keep to lay themselves over. Here the element
    /// takes that look back first, so a hover tint showing now does not stay in it, then
    /// <paramref name="change"/> runs, and the states that hold are applied again. With no such
    /// styles, <paramref name="change"/> just runs. A build's patch does all this itself.
    /// </summary>
    /// <param name="change">Sets the properties to change; a static lambda allocates nothing.</param>
    public void Restyle(Action<Element> change)
    {
        if (_interaction is { } s) s.Restyle(this, change);
        else change(this);
    }

    /// <summary>
    /// True for an element that creates its children itself rather than receiving them from
    /// a build — a virtualised list, whose rows are realized from a template during layout.
    /// The reconciler then leaves the live children alone when it patches the element: the
    /// incoming twin carries none, and clearing the live ones would unmount rows the element
    /// is about to put back, taking the keyboard focus inside one of them with it.
    /// </summary>
    internal virtual bool ManagesOwnChildren => false;

    /// <summary>What <see cref="Components.TreeDiffer.DeferRebuild"/> put off, for the elements that
    /// build what is in them.</summary>
    internal virtual void RunDeferredRebuild() { }

    /// <summary>
    /// Whether the platform's text input (the IME, and on SDL the text-input events at
    /// all) should be armed while this element has focus. Text boxes say yes; so does any
    /// other element that types, such as a number field. Without it a real window sends
    /// key downs only, and typed characters never arrive. A control outside the framework that
    /// takes the keyboard says yes too, a remote desktop view for one: on Windows a key's
    /// <see cref="Events.KeyDownEvent.Text"/> is known only while text input is armed, and
    /// with it AltGr, in <see cref="Events.KeyDownEvent.ModifierKeys"/> and
    /// <see cref="Events.KeyDownEvent.LayoutKey"/>.
    /// </summary>
    protected internal virtual bool WantsTextInput => false;

    /// <summary>
    /// Whether a key typed while this element has the keyboard types text into it, so a letter is
    /// typing, not a shortcut (<see cref="Events.KeyDownEvent.TargetTakesText"/>): an editable
    /// field, area or editor, a number field, a terminal. A read-only viewer does not.
    /// </summary>
    internal virtual bool TakesTypedText => WantsTextInput;

    /// <summary>What an element that <see cref="WantsTextInput"/> asks of the platform's text
    /// input, for a phone's keyboard: a number field asks for digits.</summary>
    internal virtual Platform.TextInputKind WantedInputKind => Platform.TextInputKind.Text;

    /// <summary>
    /// Content of this element that keeps its own accessibility tree — a web page's engine.
    /// The accessibility tree gives it to the node as
    /// <see cref="Accessibility.AccessibilityNode.NativeContent"/>. Empty by default.
    /// </summary>
    internal virtual Accessibility.NativeAccessibleContent NativeAccessibleContent => default;

    /// <summary>
    /// The key that moves to this element or opens it, for a reader (UI Automation's AccessKey, "Alt+f"):
    /// what the framework's own controls know of their keys, a menu bar's titles' mnemonics. The tree gives
    /// it to the node (<see cref="Accessibility.AccessibilityNode.AccessKey"/>). Null by default.
    /// </summary>
    internal virtual string? AccessibleAccessKey => null;

    /// <summary>
    /// The value a screen reader reads for an element the framework's own types do not cover:
    /// a terminal's visible screen. Read on the UI thread when the accessibility tree is
    /// rebuilt, which happens only while an assistive tool listens, and by the Windows bridge on
    /// its own thread when a reader asks; null (the default) is none. An element whose value
    /// changes calls <see cref="NotifyAccessibilityPropertyChanged"/> with
    /// <see cref="Accessibility.AccessibilityProperties.Value"/>.
    /// </summary>
    internal virtual string? AccessibleValue => null;

    /// <summary>
    /// The text a screen reader can move through by character, word and line, with a caret and
    /// a selection: UIA's text pattern and AT-SPI's Text interface. Read when the accessibility
    /// tree is built; the source itself is then read by the bridges on their own threads. An
    /// element whose text, caret or selection change calls
    /// <see cref="NotifyAccessibilityPropertyChanged"/> (any property) so the tree is rebuilt
    /// and the difference told. Null (the default) is none.
    /// </summary>
    internal virtual Accessibility.IAccessibleTextSource? AccessibleTextSource => null;

    /// <summary>
    /// What describes the content of this element with data (<see cref="Accessibility.IAccessibleContentSource"/>):
    /// the element itself when it is one (a web view), or the links in its text
    /// (<see cref="LinkNodes"/>). Null for none, and then its element children are walked.
    /// </summary>
    internal virtual Accessibility.IAccessibleContentSource? ContentSource => this as Accessibility.IAccessibleContentSource;

    /// <summary>
    /// Has a screen reader speak <paramref name="text"/>, without moving its focus: a status, a
    /// toast, a program's new output. Spoken only while one listens (nothing is queued for a
    /// reader that starts later), on Windows as a UI Automation notification and on Linux as an
    /// AT-SPI announcement. An element not in a window yet (one announcing as it mounts, in a
    /// tree still being built) says it once a window takes it; one removed first never does.
    /// </summary>
    /// <param name="text">What to say.</param>
    /// <param name="politeness">Whether to wait for the reader to finish what it is saying
    /// (the default), or to cut in.</param>
    public void Announce(string text, Accessibility.AnnouncementPoliteness politeness = Accessibility.AnnouncementPoliteness.Polite)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (OverlayHost is Accessibility.IAccessibilityAnnouncer announcer) announcer.Announce(this, text, politeness);
        else (MakeExtras().Announcements ??= []).Add((text, politeness));
    }

    // ──── Drag & Drop ────
    public bool Draggable { get; set; }

    // ──── Window Chrome ────
    public bool IsWindowDragRegion { get; set; }

    /// <summary>Marks the element as the window's maximize/restore button. On
    /// Windows this lets the custom frame report <c>HTMAXBUTTON</c> for the
    /// element's region so Windows 11 shows its Snap Layouts flyout on hover.</summary>
    public bool IsWindowMaximizeButton { get; set; }

    // ──── Overlay ────
    public IOverlayHost? OverlayHost
    {
        get => _overlayHost;
        internal set
        {
            _overlayHost = value;
            if (_extras is not { } extras || value is null) return;
            extras.Shown = true;
            // Said before the element was in a window: say it now that it is.
            if (extras.Announcements is { } pending && value is Accessibility.IAccessibilityAnnouncer announcer)
            {
                extras.Announcements = null;
                foreach (var (text, politeness) in pending) announcer.Announce(this, text, politeness);
            }
        }
    }

    private IOverlayHost? _overlayHost;

    // ──── Tooltip ────
    /// <summary>
    /// Text shown beside the element after the pointer has rested on it, or the keyboard's focus has
    /// come to it (or into it), for <see cref="Styling.TooltipTheme.ShowDelay"/>. It stays while either is
    /// there, or while the pointer is on the tooltip itself, and Escape closes it. A screen reader
    /// says it after the name, as <see cref="AccessibleDescription"/> when the element has none, and
    /// as the name of an element that has no name.
    /// </summary>
    public string? TooltipText
    {
        get => _tooltipText;
        set
        {
            if (_tooltipText == value) return;
            _tooltipText = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Description);
        }
    }
    private string? _tooltipText;

    // ──── Context Menu ────
    /// <summary>
    /// What the element's right-click menu holds, asked each time it opens; null when the element has
    /// no menu (the window then asks its ancestors). A text field or a selectable label answers with
    /// its own menu (Cut, Copy, Paste, Select All) until the app sets one; setting null takes that
    /// one away too.
    /// </summary>
    public Func<IReadOnlyList<ContextMenuItem>>? ContextMenuItems
    {
        get
        {
            var items = _contextMenuItems;
            return items is null ? OwnContextMenuItems() : ReferenceEquals(items, NoContextMenu) ? null : items;
        }
        set => _contextMenuItems = value ?? NoContextMenu;
    }

    /// <summary>
    /// The menu the app set: <see cref="NoContextMenu"/> when it set null, null when it set none.
    /// The element's own menu is not kept here but asked of the element (<see cref="OwnContextMenuItems"/>),
    /// so a rebuild, which hands the live element what the build set, leaves it to the live element.
    /// Kept here, the own menu the build's fresh copy made for itself came across with the patch and
    /// acted on that copy, out of the window: after one rebuild a field's Cut, Copy and Paste were
    /// off, and Select All selected the copy.
    /// </summary>
    private Func<IReadOnlyList<ContextMenuItem>>? _contextMenuItems;

    /// <summary>What an app's null is kept as: no menu, not even the element's own.</summary>
    private static readonly Func<IReadOnlyList<ContextMenuItem>> NoContextMenu = () => [];

    /// <summary>The element's own menu, on this element, for when the app set none; null when it has
    /// none. Asked each time the menu is read.</summary>
    private protected virtual Func<IReadOnlyList<ContextMenuItem>>? OwnContextMenuItems() => null;

    /// <summary>Drops a menu the app set, so the element's own one is served: a label made selectable
    /// after the app gave it a menu takes its own, as it always has.</summary>
    private protected void UseOwnContextMenu() => _contextMenuItems = null;

    /// <summary>
    /// The box, in window coordinates, that a context menu opened from the keyboard (the Menu
    /// key, Shift+F10) is placed against: below its bottom-left corner, or above its top-left
    /// corner when there is no room below. <see cref="WindowBorderBox"/> by default; a list
    /// answers the row of the item the keyboard is on (its current item, else its selected one), and a text
    /// field its caret.
    /// </summary>
    public virtual Rect ContextMenuAnchor => WindowBorderBox;

    /// <summary>
    /// Where a context menu opened from the keyboard on this element (the Menu key, Shift+F10,
    /// <c>Window.OpenContextMenu(element)</c>) is looked for from, when not here: a list answers the
    /// realized row of the item the keyboard is on, brought into view first when it is off screen,
    /// so the keys open the menu a right-click on that row opens — the row's own, else the nearest
    /// one above it, the list's among them. Null (the default): from this element.
    /// </summary>
    internal virtual Element? KeyboardContextMenuRow() => null;

    // ──── Focus ────
    /// <summary>Whether the element can take the keyboard focus. False while it is disabled
    /// (<see cref="IsEffectivelyEnabled"/>), whatever was set.</summary>
    public bool IsFocusable
    {
        get => _focusable && IsEffectivelyEnabled;
        set => _focusable = value;
    }
    private bool _focusable;

    /// <summary>Takes over what was set on <paramref name="source"/>: its <see cref="IsFocusable"/> is false
    /// while it is disabled, and would stay so here once this is enabled.</summary>
    private protected void TakeFocusable(Element source) => _focusable = source._focusable;

    /// <summary>
    /// Controls Tab traversal order, following HTML <c>tabindex</c> semantics:
    ///   <list type="bullet">
    ///     <item><c>&gt; 0</c>: visited first, ascending (ties broken by document order).</item>
    ///     <item><c>== 0</c> (default): visited after all positives, in document order.</item>
    ///     <item><c>&lt; 0</c>: focusable programmatically via <see cref="Focus"/> but skipped by Tab.</item>
    ///   </list>
    /// Has no effect unless <see cref="IsFocusable"/> is true, but on a scroll view: one with nothing to
    /// focus in it is a Tab stop, and a negative value keeps it out (docs/FOCUS.md, "Scrolling with the
    /// keys").
    /// </summary>
    public int TabIndex { get; set; }

    /// <summary>
    /// Asks for the platform's text input (typed characters, dead keys, the input method) while
    /// the keys go to this element or to anything inside it. Null (the default) asks for nothing
    /// and leaves the question to the parent. The window arms text input for the element that
    /// receives the keys: what a framework typing element asks for itself first (a TextInput, a
    /// TextArea, a number field, the rich text editor, the terminal, a web view that takes keys;
    /// a request set on one of those is ignored, so a password field is never armed as text),
    /// then its own request, then the nearest ancestor's request. Typed text arrives as
    /// <see cref="TextInputEvent"/> and composition as <see cref="TextEditingEvent"/>, dispatched
    /// to the focused element and bubbling to this one. An element armed only by this does not
    /// take typed text (<see cref="KeyDownEvent.TargetTakesText"/>): its keys match chords as before.
    /// </summary>
    public Platform.TextInputKind? AcceptsTextInput
    {
        get => _textInput?.Kind;
        set
        {
            if (_textInput?.Kind == value) return;
            (_textInput ??= new()).Kind = value;
            FocusManager?.NotifyTextInputChanged();
        }
    }

    /// <summary>
    /// Where the input method's candidate window goes while this element's
    /// <see cref="AcceptsTextInput"/> armed text input: a rectangle in this element's content box,
    /// in layout units. Null means the whole content box. The framework's own typing elements
    /// place it at their caret and ignore this.
    /// </summary>
    public Rect? TextInputArea
    {
        get => _textInput?.Area;
        set
        {
            if (_textInput?.Area == value) return;
            (_textInput ??= new()).Area = value;
            FocusManager?.NotifyTextInputChanged();
        }
    }

    // AcceptsTextInput and TextInputArea, made by the first set: few elements ask, and every element
    // carries the reference.
    private TextInputRequest? _textInput;

    private sealed class TextInputRequest
    {
        public Platform.TextInputKind? Kind;
        public Rect? Area;
    }

    internal FocusManager? FocusManager { get; set; }

    /// <summary>
    /// Programmatically focuses this element. The element must be focusable, or a scroll view that Tab
    /// stops at, and attached to a tree that has a <see cref="Events.FocusManager"/>.
    /// <para>It scrolls nothing into view on a desktop window, as a browser's
    /// <c>focus({ preventScroll: true })</c>: Tab does, a press and this do not. On a D-pad window
    /// (<c>Window.ArrowKeysMoveFocus</c>), or to a field while a soft keyboard is up, the window
    /// scrolls it in. docs/FOCUS.md, "Scrolled into view".</para>
    /// </summary>
    public void Focus()
    {
        if (!TakesFocus) return;

        // FocusManager may not have been propagated yet (e.g. element was
        // just added to the tree and style resolution hasn't run). Walk up
        // the parent chain to find it.
        var fm = FocusManager;
        if (fm is null)
        {
            for (var p = Parent; p is not null; p = p.Parent)
            {
                if (p.FocusManager is not null) { fm = p.FocusManager; break; }
            }
        }

        fm?.SetFocus(this);
    }

    /// <summary>Whether <see cref="Focus"/> moves the focus here.</summary>
    private protected virtual bool TakesFocus => IsFocusable;

    /// <summary>A control's own focus on a press: the mouse's at once. A finger's press may be a scroll
    /// starting, which must leave the focus where it is, and a phone's keyboard with it: the window
    /// moves the focus at the finger's tap, or as a long press or a capture takes the finger
    /// (docs/design/SOFT-KEYBOARD.md §14).</summary>
    private protected void FocusOnPress(PointerEvent evt)
    {
        if (evt.PointerType != PointerType.Touch) Focus();
    }

    // ──── Accessibility ────
    // The accessibility properties below tell the window when they change, as a checkbox's toggle
    // does: a component's rebuild patches them onto its elements, and patching a box, a text or a
    // canvas marks no layout, so a rebuild that changed only one of them was never told to a
    // screen reader. A change made while no reader listens costs a comparison.

    /// <summary>What the element is to a screen reader; <see cref="AccessibilityRole.None"/> (the
    /// default) lets the framework infer it from the kind of element. A change is told: UIA's
    /// ControlType, AT-SPI's role.</summary>
    public AccessibilityRole Role
    {
        get => _role;
        set
        {
            if (_role == value) return;
            _role = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Role);
        }
    }
    private AccessibilityRole _role = AccessibilityRole.None;

    /// <summary>
    /// Leaves this element and everything inside it out of what assistive technology is told, on
    /// every platform, as the web's <c>aria-hidden</c> does. It has no node in the accessibility tree,
    /// nothing a reader reaches by swiping, touch or its own commands, and its text names nothing
    /// around it. It is still drawn, and still takes the pointer and the keys.
    /// <para>For what a reader should not meet: a page covered by another (a player over the page
    /// it was opened from), or a decoration that is text. A change rebuilds the tree.</para>
    /// </summary>
    public bool AccessibilityHidden
    {
        get => _accessibilityHidden;
        set
        {
            if (_accessibilityHidden == value) return;
            _accessibilityHidden = value;
            NotifyAccessibilityPropertyChanged(nameof(AccessibilityHidden));
            MarkPaintDirty();   // a frame to tell it in
        }
    }
    private bool _accessibilityHidden;

    /// <summary>The name a screen reader says for the element, in place of one the framework
    /// works out from its content. A change is told: UIA's Name, AT-SPI's accessible-name.</summary>
    public string? AccessibleName
    {
        get => _accessibleName;
        set
        {
            if (_accessibleName == value) return;
            _accessibleName = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Name);
        }
    }
    private string? _accessibleName;

    /// <summary>
    /// The name a control gives itself when the app gave it none: what is chosen in it (a dropdown's
    /// choice, a picker's date), or what it is (a spinner's "Loading"). Asked whenever a name is, so it
    /// is in the language of the moment; the control tells a change of what it is made from as its own.
    /// Null for most. Written into <see cref="AccessibleName"/> it would replace a name the app gives
    /// ("Start date" read as "2026-09-15") and stay in the language it was made in.
    /// </summary>
    internal virtual string? DefaultAccessibleName => null;

    /// <summary>
    /// Expanded state for an expandable node (e.g. a tree item), exposed as the
    /// UIA ExpandCollapse pattern: <c>null</c> = not expandable, <c>true</c> =
    /// expanded, <c>false</c> = collapsed. Expand/Collapse from assistive tech
    /// reuse the element's click handler, so wire the node to toggle on click.
    /// A change is told: UIA's ExpandCollapseState, AT-SPI's expanded state.
    /// </summary>
    public bool? AccessibleExpanded
    {
        get => _accessibleExpanded;
        set
        {
            if (_accessibleExpanded == value) return;
            _accessibleExpanded = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsExpanded);
        }
    }
    private bool? _accessibleExpanded;

    /// <summary>
    /// Selected state for one of a set the user picks from — a tab: <c>null</c> = not
    /// selectable, <c>true</c> = the one selected. Exposed as UIA's SelectionItem and AT-SPI's
    /// selectable and selected states. Selecting it from assistive tech clicks it, so wire the
    /// element to select itself on click.
    /// </summary>
    public bool? AccessibleSelected
    {
        get => _accessibleSelected;
        set
        {
            if (_accessibleSelected == value) return;
            _accessibleSelected = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
        }
    }
    private bool? _accessibleSelected;

    /// <summary>
    /// On/off state for a control that is not a check box or a switch but toggles all the same —
    /// a toolbar's Bold button: <c>null</c> = not a toggle, <c>true</c> = pressed. Exposed as
    /// UIA's Toggle pattern and AT-SPI's checkable and checked states.
    /// </summary>
    public bool? AccessibleToggled
    {
        get => _accessibleToggled;
        set
        {
            if (_accessibleToggled == value) return;
            _accessibleToggled = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsToggled);
        }
    }
    private bool? _accessibleToggled;

    /// <summary>What a screen reader says after the name: UIA's HelpText, AT-SPI's description.
    /// A change is told.</summary>
    public string? AccessibleDescription
    {
        get => _semantics?.Description;
        set
        {
            if (AccessibleDescription == value) return;
            _semantics = (_semantics ?? new()) with { Description = value };
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Description);
        }
    }

    /// <summary>
    /// The heading's level, 1 for the page's title to 9; 0 (the default) for an element that is no
    /// heading. It makes the element a heading (<see cref="AccessibilityRole.Heading"/>) unless
    /// <see cref="Role"/> says it is something else. Told as UIA's HeadingLevel, as AT-SPI's
    /// <c>level</c> attribute, and on Android, which has no levels, as a heading. A change is told.
    /// </summary>
    /// <remarks>An element given the role <see cref="AccessibilityRole.Heading"/> and no level is told
    /// as level 2, as a browser tells such a heading (ARIA's default).</remarks>
    /// <exception cref="ArgumentOutOfRangeException">Less than 0 or more than 9, the most UI Automation
    /// has.</exception>
    public int HeadingLevel
    {
        get => _semantics?.HeadingLevel ?? 0;
        set
        {
            if (HeadingLevel == value) return;
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 9);
            _semantics = (_semantics ?? new()) with { HeadingLevel = (byte)value };
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.HeadingLevel);
        }
    }

    /// <summary>
    /// The language of the element's words and of everything inside it, as a language tag ("fr", "pt-BR",
    /// "zh-Hant"), where it is not the app's (<see cref="Localization.Strings.Language"/>): a quotation, a
    /// message, a field for a translation. Null, the default, takes the one above. A screen reader can then
    /// speak it with a voice for it: UIA's Culture, AT-SPI's Locale and <c>language</c>, a locale on
    /// Android's text. A field that checks spelling is held to it, which is all that it changes of what is drawn.
    /// A change is told.
    /// </summary>
    /// <exception cref="ArgumentException">Not a language tag: "fr_FR", for "fr-FR".</exception>
    public string? Language
    {
        get => _semantics?.Language;
        set
        {
            value = Localization.Strings.LanguageTag(value);
            if (Language == value) return;
            if (value is not null) s_languages = true;
            _semantics = (_semantics ?? new()) with { Language = value };
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Language);
            MarkPaintDirty();
        }
    }

    // Whether any element was ever given a language. Most apps give none, and every node made and every
    // one compared asks what language it is in: they then look no further than here.
    private static bool s_languages;

    /// <summary>The <see cref="Language"/> of the element or of the nearest one above it that has one; null
    /// for none.</summary>
    internal string? LanguageInForce
    {
        get
        {
            if (!s_languages) return null;
            for (Element? e = this; e is not null; e = e._parent)
                if (e._semantics?.Language is { } language) return language;
            return null;
        }
    }

    /// <summary>
    /// Whether the field has to be filled in, as a screen reader says it: UIA's IsRequiredForForm, AT-SPI's
    /// <c>required</c> state, and in the state TalkBack says. It checks nothing and draws nothing, so show
    /// it as well. A change is told.
    /// </summary>
    public bool AccessibleRequired
    {
        get => _semantics is { Required: true };
        set
        {
            if (AccessibleRequired == value) return;
            _semantics = (_semantics ?? new()) with { Required = value };
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsRequired);
        }
    }

    /// <summary>
    /// What is wrong with what the field holds, in words for its user ("Enter five digits."); null (or
    /// empty) when nothing is. A screen reader says that the field is invalid, and then this, before
    /// the <see cref="AccessibleDescription"/>: UIA's IsDataValidForForm and HelpText, AT-SPI's
    /// <c>invalid-entry</c> state and description, Android's error. It draws nothing, so show the message
    /// as well. A change is told.
    /// </summary>
    public string? AccessibleError
    {
        get => _semantics?.Error;
        set
        {
            if (value is "") value = null;
            if (AccessibleError == value) return;
            _semantics = (_semantics ?? new()) with { Error = value };
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Error);
        }
    }

    /// <summary>
    /// The text that labels this element (<see cref="TextElement.LabelFor{T}"/>), while it is in a tree; null
    /// for none. Found through the refs the element was built with, so an element without one, as most
    /// are, is asked nothing and no element is larger for it. A text that is a label has none itself.
    /// </summary>
    internal TextElement? LabelElement => _refs is null || _semantics?.LabelFor is not null ? null : FindLabel();

    private TextElement? FindLabel()
    {
        foreach (var r in _refs!)
            // The ref may be another element's by now: a later build gave it to one.
            if (r.Label is { IsMounted: true } label && ReferenceEquals(r.Target, this)) return label;
        return null;
    }

    /// <summary>The ref to the field this element labels: <see cref="TextElement.LabelFor{T}"/>.</summary>
    private protected IRef? LabelForRef
    {
        get => _semantics?.LabelFor;
        set
        {
            var was = LabelForRef;
            if (ReferenceEquals(was, value)) return;
            _semantics = (_semantics ?? new()) with { LabelFor = value };
            Relabel(was, value);
        }
    }

    /// <summary>Points the ref of the field this text labels at it, the live one after a patch, and takes
    /// it off the one it labelled. Tells it when they are two: of itself, not of the fields, since a ref
    /// points at the build's own copy of a field until the patch gets to it.</summary>
    private void Relabel(IRef? was, IRef? now)
    {
        if (now is not null) now.Label = (TextElement)this;
        if (ReferenceEquals(was, now)) return;
        if (was is not null && ReferenceEquals(was.Label, this)) was.Label = null;
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Label);
    }

    /// <summary>The columns of the rows this list is of, which make it a table to assistive technology;
    /// null for any other element.</summary>
    internal AccessibleColumns? AccessibleColumns
    {
        get => _semantics?.Columns;
        set
        {
            if (ReferenceEquals(AccessibleColumns, value)) return;
            // The columns' own object, when there is nothing else to say: a table is built again with it.
            _semantics = _semantics is null ? value!.Semantics : _semantics with { Columns = value };
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Columns);
        }
    }

    /// <summary>Makes a new element the cell of a row's <paramref name="column"/>th column
    /// (<see cref="AccessibleSemantics.Column"/>), which it is to assistive technology in a table's
    /// row.</summary>
    private protected void SetAccessibleColumn(int column) => _semantics = AccessibleColumns.CellAt(column);

    /// <summary>The rarely set part of what the element tells assistive technology; null while none of
    /// it is set.</summary>
    internal AccessibleSemantics? Semantics => _semantics;
    private AccessibleSemantics? _semantics;

    /// <summary>
    /// Set by <c>Window</c> on the root when a platform accessibility bridge is
    /// active — named rather than linked because Window lives in the HultUI
    /// assembly above this one, which Core does not reference.
    /// Descendants discover it by walking up <see cref="Parent"/>
    /// in <see cref="NotifyAccessibilityPropertyChanged"/>.
    /// </summary>
    internal IElementPropertyObserver? AccessibilityObserver { get; set; }

    /// <summary>
    /// Announces that an accessibility-visible property on this element changed
    /// (e.g. a checkbox was toggled, a text input's value was replaced). Walks
    /// up the parent chain to deliver to the root-scoped observer, if any.
    /// Use constants from <see cref="AccessibilityProperties"/> for the name.
    /// </summary>
    protected internal void NotifyAccessibilityPropertyChanged(string propertyName)
    {
        for (Element? current = this; current is not null; current = current.Parent)
        {
            if (current.AccessibilityObserver is { } observer)
            {
                observer.OnElementPropertyChanged(this, propertyName);
                return;
            }
        }
    }

    /// <summary>Takes a rebuilt element's <see cref="AccessibleSemantics"/>, the same object, and tells
    /// what differs, as the setters do.</summary>
    private void PatchSemantics(AccessibleSemantics? now)
    {
        var was = _semantics;
        if (ReferenceEquals(was, now)) return;
        _semantics = now;
        if (was?.Description != now?.Description)
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Description);
        if ((was?.HeadingLevel ?? 0) != (now?.HeadingLevel ?? 0))
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.HeadingLevel);
        if (was?.Language != now?.Language)
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Language);
            MarkPaintDirty();
        if ((was?.Required ?? false) != (now?.Required ?? false))
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsRequired);
        if (was?.Error != now?.Error)
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Error);
        if ((was?.ReadOnly ?? false) != (now?.ReadOnly ?? false))
            OnReadOnlyChanged();
        if (was?.LabelFor is not null || now?.LabelFor is not null)
            Relabel(was?.LabelFor, now?.LabelFor);
        if (!ReferenceEquals(was?.Columns, now?.Columns) || (was?.Column ?? 0) != (now?.Column ?? 0))
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Columns);
    }

    // ──── Refs ────
    // Refs registered via WithRef(). During PatchFrom the source element's
    // refs are repointed to the live (target) element so that handler
    // closures which captured the Ref always reach the in-tree element.
    internal List<IRef>? _refs;

    /// <summary>
    /// Register a <see cref="Ref{T}"/> on this element. The ref's
    /// <c>Current</c> is set to this element immediately, and will be
    /// updated to the live element when PatchFrom runs during reconciliation.
    /// </summary>
    public Element WithRef<T>(Ref<T> r) where T : Element
    {
        _refs ??= [];
        _refs.Add(r);
        r.Current = (T)this;
        return this;
    }

    /// <summary>Registers a ref of the framework's own, as <see cref="WithRef{T}"/> does a
    /// <see cref="Ref{T}"/>: it points at this element now and at the live one after a patch.
    /// <c>KeptElements</c>' weak refs.</summary>
    internal Element WithRef(IRef r)
    {
        _refs ??= [];
        _refs.Add(r);
        r.SetTarget(this);
        return this;
    }

    /// <summary>Makes <paramref name="link"/> the element's tie to the <see cref="FieldElement"/> it is in, in
    /// place of one it had: an app may keep a control and build the field round it anew.</summary>
    internal void SetFieldLink(FieldLink link)
    {
        _refs ??= [];
        int at = _refs.FindIndex(r => r is FieldLink);
        if (at < 0) _refs.Add(link);
        else _refs[at] = link;
        link.SetTarget(this);
    }

    private void LeaveField()
    {
        foreach (var r in _refs!)
            if (r is FieldLink link) link.Left = true;
    }

    /// <summary>The element this one is the label of (<see cref="TextElement.LabelFor{T}"/>), while it is in the
    /// window: where a press on the label puts the focus.</summary>
    internal Element? Labelled => _semantics?.LabelFor?.Target is Element { IsMounted: true } labelled ? labelled : null;

    // ──── Events ────
    /// <summary>
    /// This element's handlers for every kind of event, in one array, in the order they were
    /// registered (after a patch: the element's own, then the build's). The used slots come
    /// first; a slot with no <see cref="EventHandlerEntry.Kind"/> ends them. Null while there
    /// are none.
    ///
    /// <para>Nearly every handled element has one or two handlers, so finding an event's is a
    /// scan of a few slots. A dictionary of lists, with a closure around each handler to cast
    /// the event, cost 424 B for an element's first handler and 208 B for each other kind;
    /// a build makes its elements' handlers again on every key, and that was 18–28 KB a key in
    /// Junction, Vesper and Meridian. An entry holds the handler as the app typed it, and its
    /// <see cref="EventKind"/> runs it.</para>
    /// </summary>
    private EventHandlerEntry[]? _handlers;

    /// <summary>
    /// How many dispatches are currently walking this element's handlers. While it is
    /// non-zero, anything that changes them replaces the array instead of writing to it,
    /// so the walk in progress keeps seeing the handlers that were attached when it started.
    /// Nested because one dispatch can synchronously trigger another (a click handler that
    /// moves focus fires blur). Copy-on-write is what lets <see cref="RunHandlers"/> walk the
    /// live array with no per-event snapshot: pointer storms and drags dispatch continuously,
    /// and that snapshot was the highest-frequency allocation in the framework.
    /// </summary>
    private int _dispatchDepth;

    /// <summary>The handlers in use: up to the first slot with no kind.</summary>
    private static int CountOf(EventHandlerEntry[] items)
    {
        int count = 0;
        while (count < items.Length && items[count].Kind is not null)
            count++;
        return count;
    }

    private void AddEntry(in EventHandlerEntry entry)
    {
        var items = _handlers;
        int count = items is null ? 0 : CountOf(items);
        bool firstClick = ReferenceEquals(entry.Kind, EventKind<ClickEvent>.Instance) && !Listens(items, typeof(ClickEvent));
        // A handler can register another handler on the same element mid-dispatch, so a walk in
        // progress gets a copy to keep, as for every other change.
        if (items is null || count == items.Length || _dispatchDepth > 0)
        {
            var copy = new EventHandlerEntry[items is null ? 2 : count == items.Length ? count * 2 : items.Length];
            if (count > 0)
                Array.Copy(items!, copy, count);
            _handlers = items = copy;
        }
        items[count] = entry;
        if (firstClick) ClickHandlersChanged();
        if (ReferenceEquals(entry.Kind, EventKind<LayoutChangedEvent>.Instance)) StartsWatchingLayout();
    }

    /// <summary>
    /// A <see cref="LayoutChangedEvent"/> handler arrived: the event is switched on, and the element
    /// is laid out again so it hears its box even when nothing else moves it. One already in a
    /// window, given its first handler by a rebuild, would otherwise wait for the next resize.
    /// </summary>
    private void StartsWatchingLayout()
    {
        LayoutWatch.On = true;
        LayoutWatch.Forget(this);
        MarkLayoutDirty();
    }

    /// <summary>
    /// A box's click handler is what makes it a button to a reader when it has no role of its own
    /// (<see cref="AccessibilityTreeBuilder.InferRole"/>): its first one, and the last one a rebuild's
    /// patch drops, are told to the window, which walks the tree in place in the next frame and asks
    /// for that frame (a node added or gone, or made again with its new role). A handler added to a box
    /// already in a window was told only when something else walked or built the tree: a reader that
    /// came to the box first heard nothing there, and one that came after a scroll heard of it at the
    /// scroll's refresh (plan 17 round 13). An element in no window, as each one a build makes, finds no
    /// observer above it.
    /// </summary>
    private void ClickHandlersChanged()
    {
        if (this is BoxElement) NotifyAccessibilityPropertyChanged(AccessibilityProperties.ClickHandlers);
    }

    public void On<TEvent>(Action<TEvent> handler) where TEvent : ElementEvent
    {
        On(EventPhase.Bubble, handler);
    }

    public void On<TEvent>(EventPhase phase, Action<TEvent> handler) where TEvent : ElementEvent =>
        AddHandler(phase, handler, owned: false);

    /// <summary>
    /// Register an element-owned handler: part of this element's own machinery
    /// (constructor wiring, handlers on internally-built children). Owned handlers
    /// survive reconciliation; app handlers registered via <see cref="On{TEvent}(Action{TEvent})"/>
    /// are replaced by the incoming build's handlers in <see cref="PatchFrom"/>.
    /// </summary>
    internal void OnOwn<TEvent>(Action<TEvent> handler) where TEvent : ElementEvent =>
        AddHandler(EventPhase.Bubble, handler, owned: true);

    /// <summary>
    /// Registers a handler that promises to mark dirty itself whenever it changes
    /// anything visible. The input pipeline renders a frame whenever an ordinary
    /// handler ran (a handler may mutate without marking — the imperative-mutation
    /// safety net); a passive one is exempt, so a high-frequency listener that
    /// usually does nothing — a drag tracker on a surface root, gated on
    /// "is a drag active" — does not turn every pointer move over an idle window
    /// into a frame. Same reconciliation lifecycle as <see cref="On{TEvent}(Action{TEvent})"/>.
    /// </summary>
    public void OnPassive<TEvent>(Action<TEvent> handler) where TEvent : ElementEvent =>
        AddHandler(EventPhase.Bubble, handler, owned: false, passive: true);

    /// <summary>
    /// <see cref="OnPassive{TEvent}(Action{TEvent})"/> for a tracker that acts only while
    /// <paramref name="listening"/> says so — a splitter's or a pan's drag heard on a root, a row
    /// that extends a right-drag selection. It is asked before a <see cref="PointerMoveEvent"/>
    /// is made: a move that no handler on its way listens for is not made at all. On a root, a
    /// tracker without the condition made one on every move in the window, 64 bytes each, to do
    /// nothing. A move that is made still runs the handler, which decides for itself as before;
    /// any other event is made and runs it as for <see cref="OnPassive{TEvent}(Action{TEvent})"/>.
    /// Hand the same delegate to every build (a field, as <c>_listening ??= () => _dragging</c>),
    /// or each build makes one.
    /// </summary>
    public void OnPassive<TEvent>(Action<TEvent> handler, Func<bool> listening) where TEvent : ElementEvent =>
        AddEntry(new EventHandlerEntry(EventKind<TEvent>.Instance,
            (Action<TEvent>)new ListeningHandler<TEvent>(handler, listening).Invoke, EventPhase.Bubble, Owned: false, Passive: true));

    private void AddHandler<TEvent>(EventPhase phase, Action<TEvent> handler, bool owned, bool passive = false) where TEvent : ElementEvent =>
        AddEntry(new EventHandlerEntry(EventKind<TEvent>.Instance, handler, phase, owned, passive));

    /// <summary>
    /// Makes room for <paramref name="more"/> handlers after the ones the element has, in an array
    /// of exactly that many slots, for an element about to add several at once: added one at a
    /// time, the array is made at 2, 4 and then 8 slots on its way to 6. Replaces the array rather
    /// than writing to it, as every change does (a dispatch may be walking it).
    /// </summary>
    private protected void ReserveHandlers(int more)
    {
        var items = _handlers;
        int count = items is null ? 0 : CountOf(items);
        if (items is not null && items.Length - count >= more) return;
        var copy = new EventHandlerEntry[count + more];
        if (count > 0) Array.Copy(items!, copy, count);
        _handlers = copy;
    }

    internal bool HasEventHandler<TEvent>() where TEvent : ElementEvent => Listens(_handlers, typeof(TEvent));

    internal bool HasAnyEventHandlers => _handlers is not null;

    /// <summary><see cref="HasEventHandler{TEvent}"/>, but for the framework's own (<see cref="OnOwn{TEvent}"/>):
    /// whether the app does something with the event here.</summary>
    internal bool HasAppHandler<TEvent>() where TEvent : ElementEvent
    {
        if (_handlers is { } items)
            for (int i = 0; i < items.Length && items[i].Kind is { } kind; i++)
                if (!items[i].Owned && kind.Type == typeof(TEvent)) return true;
        return false;
    }

    /// <summary>Whether <paramref name="items"/> holds a handler for <paramref name="eventType"/>.</summary>
    private static bool Listens(EventHandlerEntry[]? items, Type eventType)
    {
        if (items is null) return false;
        for (int i = 0; i < items.Length; i++)
        {
            var kind = items[i].Kind;
            if (kind is null) break;
            if (kind.Type == eventType) return true;
        }
        return false;
    }

    /// <summary>
    /// Names of the event types this element has handlers for, for DevTools
    /// introspection ("why doesn't my click fire" is usually "nothing is listening").
    /// </summary>
    internal IEnumerable<string> HandlerEventNames
    {
        get
        {
            var names = new List<string>();
            if (_handlers is { } items)
            {
                for (int i = 0; i < items.Length && items[i].Kind is { } kind; i++)
                {
                    if (!names.Contains(kind.Type.Name))
                        names.Add(kind.Type.Name);
                }
            }
            return names;
        }
    }

    /// <summary>
    /// Hold this element's handlers still, and hand them back — null when it has none. While
    /// pinned, anything that changes them replaces the array instead of writing to it, so the
    /// returned array keeps exactly the handlers that were attached at this moment, whatever
    /// a rebuild does to the element in the meantime. It holds every kind of handler the
    /// element has; <see cref="InvokeHandlers(ElementEvent, EventPhase, EventHandlerEntry[])"/>
    /// runs the event's own, so they are looked through once, there.
    ///
    /// <para><see cref="EventDispatcher.Dispatch"/> pins the whole path up front, which is
    /// what makes "the handlers that were live when the event was dispatched" true for the
    /// ancestors as well as for the element in flight. Always paired with
    /// <see cref="UnpinHandlers"/> in a finally.</para>
    /// </summary>
    internal EventHandlerEntry[]? PinHandlers()
    {
        _dispatchDepth++;
        return _handlers;
    }

    /// <summary>Releases one <see cref="PinHandlers"/>.</summary>
    internal void UnpinHandlers() => _dispatchDepth--;

    internal void InvokeHandlers(ElementEvent evt, EventPhase phase)
    {
        var items = _handlers;
        if (items is null) return;

        // No snapshot. A handler can MarkDirty → synchronous rebuild → PatchFrom, which
        // swaps this element's app handlers mid-dispatch; _dispatchDepth makes every such
        // change replace the array rather than touch this one, so `items` still holds
        // exactly the handlers that were attached when dispatch started.
        _dispatchDepth++;
        try
        {
            RunHandlers(evt, phase, items);
        }
        finally
        {
            _dispatchDepth--;
        }
    }

    /// <summary>
    /// Runs the handlers a caller already pinned (see <see cref="PinHandlers"/>), which is
    /// how a bubbling dispatch reaches an ancestor: the handlers are the ones that ancestor had
    /// when the event started, not whatever an earlier handler in the same walk rebuilt it
    /// into.
    /// </summary>
    internal void InvokeHandlers(ElementEvent evt, EventPhase phase, EventHandlerEntry[]? pinned)
    {
        if (pinned is not null)
            RunHandlers(evt, phase, pinned);
    }

    /// <summary>Runs the handlers in <paramref name="items"/> for exactly the event's type, in
    /// order. Nothing changes the array while it runs (copy-on-write, see
    /// <see cref="_dispatchDepth"/>).</summary>
    private static void RunHandlers(ElementEvent evt, EventPhase phase, EventHandlerEntry[] items)
    {
        var type = evt.GetType();
        for (int i = 0; i < items.Length; i++)
        {
            ref readonly var entry = ref items[i];
            var kind = entry.Kind;
            if (kind is null)
                break;
            if (kind.Type != type || (entry.Phase != phase && phase != EventPhase.Target))
                continue;

            // Only handlers that may mutate without marking count toward the input
            // pipeline's "a handler ran, render a frame" safety net. Owned handlers
            // are the framework's own machinery and passive ones have promised to
            // mark dirty themselves — counting either turns a high-frequency no-op
            // listener (a drag tracker on a surface root) into a full frame per
            // pointer move over an idle window.
            if (!entry.Owned && !entry.Passive)
                EventDispatcher.HandlerInvocationCount++;
            kind.Invoke(entry.Handler, evt);
            if (evt.StopPropagation) break;
        }
    }

    // ──── Dirty tracking ────
    internal DirtyFlags DirtyFlags { get; set; } = DirtyFlags.All;

    // ──── Layout cache (used by LayoutEngine for subtree skipping) ────
    internal float CacheConstraintW;
    internal float CacheConstraintH;
    internal float? CacheForcedW;
    internal float? CacheForcedH;
    internal Size CacheResultSize;

    // ──── Measure cache (Phase 1 sizing without writing Layout) ────
    // Each ancestor's flex Phase 1 calls MeasureSize on this element. Without
    // this cache, that's O(depth) measure passes per frame — see LayoutEngine
    // and MeasureCache for the full rationale.
    internal MeasureCache MeasureCache;

    /// <summary>Where the layout engine filed this container's flex resolution from the measure
    /// pass, for its layout pass to take (LayoutEngine.TakePlan). Only good within one
    /// PerformLayout, and checked against the container there.</summary>
    internal int FlexPlan;

    /// <summary>
    /// Marks this element (and ancestors up to root) as needing layout on the next frame.
    /// Call this after directly mutating <see cref="Flex"/>, <see cref="Box"/>, or
    /// <see cref="Position"/> style properties at runtime — those property setters do not
    /// auto-invalidate, so the layout pass would otherwise see no reason to re-run.
    /// Most code does not need this: builder fluent calls happen before the first layout
    /// pass, and component rebuilds invalidate via PatchFrom. This is the escape hatch
    /// for imperative drag/animation/resize code that mutates styles directly.
    /// </summary>
    public void MarkLayoutDirty()
    {
        // The four Mark*Dirty methods are where every element mutation ends up — the
        // fluent setters, the imperative escape hatch, and the reconciler all funnel
        // here. Guarding them covers direct tree mutation the way the Signal setter
        // covers reactive state. Each walks to the root, so one thread-id comparison
        // is not measurable against the work already being done.
        UIThread.VerifyAccess("Element.MarkLayoutDirty");

        var current = (Element?)this;
        while (current is not null)
        {
            if ((current.DirtyFlags & DirtyFlags.Layout) != 0)
                break;
            current.DirtyFlags |= DirtyFlags.Layout;
            // Invalidate the cached MeasureSize result for this element and
            // every ancestor: the changed subtree may produce a different
            // outer size at the next Phase 1 cascade. The layout cache
            // (CacheConstraintW/H/...) is gated by DirtyFlags.Layout, so it's
            // already invalidated implicitly.
            current.MeasureCache.Invalidate();
            current = current.Parent;
        }
    }

    /// <summary>
    /// Marks this element (and ancestors up to root) as needing repaint on the next frame
    /// without re-running layout. Use after direct mutations that only affect appearance
    /// (background color, opacity, etc.) so the change is visible without a full layout pass.
    /// </summary>
    public void MarkPaintDirty()
    {
        UIThread.VerifyAccess("Element.MarkPaintDirty");

        var current = (Element?)this;
        while (current is not null)
        {
            if ((current.DirtyFlags & DirtyFlags.Paint) != 0)
                break;
            current.DirtyFlags |= DirtyFlags.Paint;
            current = current.Parent;
        }
    }

    /// <summary>
    /// Marks this element (and ancestors up to root) as having had a structural
    /// change to its children. Distinct from <see cref="MarkLayoutDirty"/>: only
    /// child add/remove/replace sets this, so the accessibility tree can rebuild
    /// on real structure changes without rebuilding on every resize or animation.
    /// </summary>
    internal void MarkChildrenDirty()
    {
        UIThread.VerifyAccess("Element.MarkChildrenDirty");

        var current = (Element?)this;
        while (current is not null)
        {
            if ((current.DirtyFlags & DirtyFlags.Children) != 0)
                break;
            current.DirtyFlags |= DirtyFlags.Children;
            current = current.Parent;
        }
    }

    /// <summary>
    /// Marks this element and its descendants as needing inherited style re-resolved on
    /// the next frame. Call this after directly mutating <see cref="Inherited"/> — those
    /// setters do not auto-invalidate, so the style pass would otherwise skip the subtree
    /// and every descendant would keep the value it resolved earlier.
    ///
    /// <para>This re-resolves; it does not re-measure. Anything that changes text metrics
    /// — <c>FontFamily</c>, <c>FontSize</c>, <c>FontWeight</c>, <c>FontSlant</c>,
    /// <c>LineHeight</c>, <c>LetterSpacing</c>, <c>TextAlign</c>, <c>TextDirection</c> —
    /// needs <see cref="MarkLayoutDirty"/> as well, or the text redraws at its old
    /// measured size. <c>TextColor</c>, <c>Decoration</c> and <c>Cursor</c> need only
    /// this call.</para>
    ///
    /// <para>Like <see cref="MarkLayoutDirty"/>, this is the escape hatch for imperative
    /// code. Builder chains run before the first style pass and component rebuilds
    /// invalidate through PatchFrom, so neither needs it.</para>
    /// </summary>
    public void MarkStyleDirty()
    {
        UIThread.VerifyAccess("Element.MarkStyleDirty");

        // Propagate down (inherited style may change for descendants)
        MarkStyleDirtyDown();
        // Propagate up so root knows style work is needed
        var current = Parent;
        while (current is not null)
        {
            if ((current.DirtyFlags & DirtyFlags.Style) != 0)
                break;
            current.DirtyFlags |= DirtyFlags.Style;
            current = current.Parent;
        }
    }

    // Once per subtree until the style pass. A rebuild patches top-down and every patch marks
    // style, so each level walked everything below it again: O(n × depth) a rebuild, 383,482
    // calls here for one key in Junction's 2,300-file search, now 60,731 (one per mark, and one
    // per element). StyleSubtree says the walk has been here and nothing unmarked has joined
    // since (see NoteChildJoined).
    private void MarkStyleDirtyDown()
    {
        if ((DirtyFlags & DirtyFlags.StyleSubtree) != 0) return;
        DirtyFlags |= DirtyFlags.Style | DirtyFlags.StyleSubtree;
        if (_children is null) return;
        foreach (var child in _children)
            if ((child.DirtyFlags & DirtyFlags.StyleSubtree) == 0)
                child.MarkStyleDirtyDown();
    }

    /// <summary>
    /// Marks this element for style, and its ancestors so the style pass reaches it, but not what
    /// is under it: the pass resolves the children too when this element's resolved style comes
    /// out different (StyleResolver), as they inherit it. For a change that is this element's own
    /// — a patch — and for an element mounting (every element that mounts marks itself). A change
    /// that reaches the subtree in another way (an ApplyTheme writing a part's inherited style, a
    /// style set on a live element) marks with <see cref="MarkStyleDirty"/>.
    /// </summary>
    internal void MarkStyleDirtySelf()
    {
        DirtyFlags |= DirtyFlags.Style;
        for (var e = Parent; e is not null && (e.DirtyFlags & DirtyFlags.Style) == 0; e = e.Parent)
            e.DirtyFlags |= DirtyFlags.Style;
    }

    /// <summary>
    /// <paramref name="child"/> has just been added here, and mounted if it was new. A new child
    /// comes out of mounting marked for style; one that was moved here keeps what it had, as it
    /// always has. If it has unmarked elements, this element no longer has a marked subtree, and
    /// neither has any ancestor that said so — they form one chain up from here.
    /// </summary>
    private void NoteChildJoined(Element child)
    {
        if (child._extendsHitArea || child.HasExtendedHitAreaBelow) NoteExtendedHitAreaBelow();
        if (child._extras is not null || _extras is not null || child.PassesMotion) JoinedWithMotion(child);
        // A child marked for style — one moved here from another parent (MovedUnder), or one
        // marked before it joined — is resolved only if the pass can reach it.
        if ((child.DirtyFlags & DirtyFlags.Style) != 0 && (DirtyFlags & DirtyFlags.Style) == 0)
            for (var e = this; e is not null && (e.DirtyFlags & DirtyFlags.Style) == 0; e = e.Parent)
                e.DirtyFlags |= DirtyFlags.Style;
        if ((DirtyFlags & DirtyFlags.StyleSubtree) == 0
            || (child.DirtyFlags & DirtyFlags.StyleSubtree) != 0)
            return;
        for (var e = this; e is not null && (e.DirtyFlags & DirtyFlags.StyleSubtree) != 0; e = e.Parent)
            e.DirtyFlags &= ~DirtyFlags.StyleSubtree;
    }

    /// <summary>
    /// <paramref name="child"/>, which was under <paramref name="from"/>, is joining
    /// <paramref name="to"/>. Under another parent it inherits from that parent, so it is resolved
    /// there: once, and its subtree only if its resolved style comes out different. A patch no
    /// longer marks the subtree it lands in, and nothing else would. Back under the parent it left
    /// (a build moved it out and the reconcile put it back) it inherits what it had.
    /// </summary>
    private static void MovedUnder(Element child, Element from, Element to)
    {
        if (!ReferenceEquals(from, to)) child.DirtyFlags |= DirtyFlags.Style;
    }

    // ──── Lifecycle ────
    protected virtual void OnMounted() { }
    protected virtual void OnUnmounted() { }

    // Whether OnMounted has fired more recently than OnUnmounted. Not the same as having a
    // parent: an element deep in a removed subtree keeps its parent and is unmounted.
    private bool _mounted;

    /// <summary>Whether <see cref="OnMounted"/> has fired more recently than <see cref="OnUnmounted"/>:
    /// in a tree, the freshly built twin of a rebuild included, and not in a removed subtree.
    /// HorizontalPan lets go of the cells it moves by it.</summary>
    internal bool IsMounted => _mounted;

    /// <summary>
    /// Mounts this element and anything under it that is not mounted, children first: the
    /// order a freshly built tree mounts in, since a builder adds each child to its parent
    /// before that parent has one of its own. A fresh subtree's children are all mounted
    /// already, so this reads only the direct children; it goes deeper only into a subtree
    /// coming back after a removal unmounted it.
    /// </summary>
    private void Mount()
    {
        if (_children is not null)
        {
            // By index: a component mounting can write signals that rebuild other parts of
            // the tree, and a foreach would throw on the change.
            for (int i = 0; i < _children.Count; i++)
                if (!_children[i]._mounted) _children[i].Mount();
        }
        _mounted = true;
        OnMounted();
        // A freshly mounted element has no resolved inherited style yet, so it would measure
        // with a zero font size (zero-height text) until some later restyle. Flag it so the next
        // frame's style pass resolves it before layout. Structural ops otherwise mark only
        // layout/children. Its children that mounted with it have flagged themselves above. A
        // child that was mounted already is one moved here — a persistent part a build placed
        // in this new container — and is not walked into: it is marked where it lands under
        // another live parent (MovedUnder), and in a container the reconcile adds whole it is
        // reached by that container's first resolve, which reaches every child. Marking this
        // subtree re-resolved the whole of every persistent child component on every rebuild of
        // its parent (Junction's chrome: 70 elements a key). When every child is claimed (all
        // fresh), so is this subtree, as a walk down would have left it.
        MarkStyleDirtySelf();
        if (EveryChildClaimed()) DirtyFlags |= DirtyFlags.StyleSubtree;
    }

    private bool EveryChildClaimed()
    {
        if (_children is null) return true;
        for (int i = 0; i < _children.Count; i++)
            if ((_children[i].DirtyFlags & DirtyFlags.StyleSubtree) == 0) return false;
        return true;
    }

    /// <summary>
    /// Unmounts this element and every mounted element under it, top down, so a component
    /// host stops rebuilding before the elements it built hear about it. The walk covers
    /// the whole subtree: the removal already cost a build of at least that size.
    /// </summary>
    private protected void Unmount()
    {
        if (_mounted)
        {
            _mounted = false;
            if (_extras is { } extras) ForgetMotion(extras);
            if (LayoutWatch.On) LayoutWatch.Forget(this);   // back in a tree, it hears its box anew
            OnUnmounted();
            // Its synthetic accessibility nodes (list items, described content) go with it:
            // their ids stop resolving rather than ever naming a newer element.
            Accessibility.AccessibleOwnerSlots.Release(Id);
        }
        if (_children is null) return;
        for (int i = 0; i < _children.Count; i++) // by index: see Mount
            _children[i].Unmount();
    }

    // ──── Tree mutation ────
    //
    // Lifecycle contract:
    //   OnMounted  fires when an element gets a parent while unmounted: the first time it
    //              enters a tree, or when it comes back after a removal. Everything under
    //              it that the removal unmounted mounts with it.
    //   OnUnmounted fires when an element permanently leaves a tree, and on every element
    //              under it: a component hosted three levels down has left too.
    //
    // When an element is *moved* (it is mounted and is added to a different parent),
    // neither lifecycle event fires — the element was never truly removed. This
    // prevents ComponentHost from tearing down its reactive Effect every time a parent
    // component rebuilds and passes the same child through a helper like
    // SplitPane.Build(). The builder moves the host into the new tree before the
    // reconciler removes the old one, so the old one no longer contains it.

    public void AddChild(Element child)
    {
        if (child.Parent is not null)
            DetachSilently(child, this);
        else if (_pendingMoves is { Count: > 0 } && _mounted)
            SettleMove(child, this);

        child.Parent = this;
        var children = _children ??= new();
        children.Add(child);
        children.ZOrder = null;
        MarkLayoutDirty();
        MarkChildrenDirty();

        if (!child._mounted)
            child.Mount();
        NoteChildJoined(child);
    }

    public void InsertChild(int index, Element child)
    {
        if (child.Parent is not null)
            DetachSilently(child, this);
        else if (_pendingMoves is { Count: > 0 } && _mounted)
            SettleMove(child, this);

        child.Parent = this;
        var children = _children ??= new();
        children.Insert(index, child);
        children.ZOrder = null;
        MarkLayoutDirty();
        MarkChildrenDirty();

        if (!child._mounted)
            child.Mount();
        NoteChildJoined(child);
    }

    public void RemoveChild(Element child)
    {
        int index = _children?.IndexOf(child) ?? -1;
        if (index >= 0)
        {
            _children!.RemoveAt(index);
            _children.ZOrder = null;
            var picture = child._extras is null && !child.PassesMotion ? null : LeavingPicture.Of(child, this);
            ClearFocusIfRemoved(child, index > 0 ? _children[index - 1] : null);
            child.Unmount();
            child.Parent = null;
            // The style pass copied the window onto every element it resolved; left in
            // place, it tells IsHosted this subtree is still on screen.
            child.OverlayHost = null;
            if (picture is not null) KeepPicture(picture);
            MarkLayoutDirty();
            MarkChildrenDirty();
        }
    }

    public void ReplaceChildren(params Element[] children)
    {
        // Take incoming children out of their current parents first. One that sits inside
        // a child about to leave is being moved, and must not be unmounted with it.
        foreach (var child in children)
        {
            if (child.Parent is not null && !ReferenceEquals(child.Parent, this))
                DetachSilently(child, this);
            else if (child.Parent is null && _pendingMoves is { Count: > 0 } && _mounted)
                SettleMove(child, this);
        }

        // Remove old children. Only unmount elements that are genuinely
        // leaving — not those that reappear in the new list.
        if (_children is { Count: > 0 } current)
        {
            // Asking whether an old child stays costs a search of the new list; with many of both
            // the new children are marked instead, and the marks taken off after. A set of them,
            // as before, was about 1 KB each time a list's window moved by a row (~40 children
            // either side): 1.7 KB of a 19.4 KB wheel notch in Vesper's reader (plan 17 round 18).
            bool marked = (long)current.Count * children.Length > SearchBeforeMarking;
            if (marked)
                foreach (var child in children) child._staying = true;
            Element? stayed = null;
            try
            {
                foreach (var old in current)
                {
                    LeavingPicture? picture = null;
                    if (!(marked ? old._staying : Array.IndexOf(children, old) >= 0))
                    {
                        if (old._extras is not null || old.PassesMotion) picture = LeavingPicture.Of(old, this);
                        ClearFocusIfRemoved(old, stayed);
                        old.Unmount();
                        old.OverlayHost = null; // see RemoveChild
                    }
                    else stayed = old;
                    old.Parent = null;
                    if (picture is not null) KeepPicture(picture);
                }
            }
            finally
            {
                if (marked)
                    foreach (var child in children) child._staying = false;
            }
            current.Clear();
        }

        // Add new children.
        var list = _children ??= new ChildList(children.Length);
        foreach (var child in children)
        {
            if (child.Parent is not null) // only an element listed twice
                DetachSilently(child, this);

            child.Parent = this;
            list.Add(child);

            if (!child._mounted)
                child.Mount();
            NoteChildJoined(child);
        }
        // After the adds: mounting a child can run a component's code, which may ask for the order.
        list.ZOrder = null;
        MarkLayoutDirty();
        MarkChildrenDirty();
    }

    /// <summary>Old × new children up to which <see cref="ReplaceChildren"/> searches the new
    /// list for each old child rather than marking the new ones.</summary>
    internal const int SearchBeforeMarking = 64;

    /// <summary>Set on each of the new children only while <see cref="ReplaceChildren"/> asks which
    /// old ones stay; false at any other time.</summary>
    private bool _staying;

    /// <summary>
    /// Removes <paramref name="child"/> from its current parent, on its way to
    /// <paramref name="to"/>, without firing lifecycle events. Used for element moves — the
    /// child is not leaving the tree, just changing parents.
    ///
    /// <para>A live child moved, during a component's build, into a tree that build is making
    /// (a container not mounted yet) is a persistent child component handed to its parent's
    /// next build, and nearly always goes back where it was. Its old parent is not marked for
    /// that: the reconcile that
    /// follows puts the child back without marking anything when it lands in the same place
    /// among the same siblings (<see cref="TryRestoreMoved"/>), and the old parent is marked as
    /// it always was when it does not (<see cref="SettleMove"/>, <see cref="FlushPendingMoves"/>).
    /// Marked at once, every build of an app shell holding child components told the window
    /// its structure had changed, and a listening screen reader got a whole new accessibility
    /// tree for each key that moved a selection.</para>
    /// </summary>
    private static void DetachSilently(Element child, Element to)
    {
        var from = child.Parent!;
        int index = from._children?.IndexOf(child) ?? -1;
        if (index >= 0)
        {
            from._children!.RemoveAt(index);
            from._children.ZOrder = null;
        }
        child.Parent = null;
        if (index >= 0 && Building > 0 && child._mounted)
            (_buildMoves ??= []).Add(new BuildMove(from, child, index, _buildSerial));
        if (index >= 0 && Building > 0 && from._mounted && child._mounted && !to._mounted)
        {
            (_pendingMoves ??= []).Add(new PendingMove(from, child, index));
            return;
        }
        from.MarkLayoutDirty();
        from.MarkChildrenDirty();
        if (!(_pendingMoves is { Count: > 0 } && to._mounted && SettleMove(child, to)))
            MovedUnder(child, from, to);
    }

    /// <summary>A live child a build moved into its fresh tree, the parent it left and its
    /// place there, until the reconcile puts it back or it lands somewhere else.</summary>
    private readonly record struct PendingMove(Element From, Element Child, int Index);

    [ThreadStatic] private static List<PendingMove>? _pendingMoves;

    // TryRestoreMoved's list of a parent's children before the build; empty between calls.
    [ThreadStatic] private static List<Element>? _restoreScratch;

    /// <summary>How many component builds are running on this thread (ComponentHost): only a
    /// move made inside one waits for the reconcile that follows it.</summary>
    [ThreadStatic] internal static int Building;

    // The number of the last component build begun on this thread. A move made during a build, or
    // during one nested in it, carries that build's number or a higher one.
    [ThreadStatic] private static long _buildSerial;

    /// <summary>How many component builds have begun on this thread. The performance suite reads it
    /// before and after a step to count the step's.</summary>
    internal static long BuildsBegun => _buildSerial;

    /// <summary>A move made while a component builds, in the order they were made: what
    /// <see cref="UndoMoves"/> takes back when the build throws. Unlike <see cref="PendingMove"/>
    /// it counts a move into a container the build has already put in its tree, too.</summary>
    private readonly record struct BuildMove(Element From, Element Child, int Index, long Build);

    [ThreadStatic] private static List<BuildMove>? _buildMoves;

    /// <summary><paramref name="child"/> joins a live parent the ordinary way: a move of it
    /// still pending is over, and the parent it left is marked, as a move always marked it.</summary>
    private static bool SettleMove(Element child, Element to)
    {
        var moves = _pendingMoves!;
        bool settled = false;
        for (int i = moves.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(moves[i].Child, child)) continue;
            moves[i].From.MarkLayoutDirty();
            moves[i].From.MarkChildrenDirty();
            MovedUnder(child, moves[i].From, to);
            moves.RemoveAt(i);
            settled = true;
        }
        return settled;
    }

    /// <summary>
    /// Puts back the children a build moved out of <paramref name="parent"/> when
    /// <paramref name="result"/> — what the reconcile made of its children — is the list it
    /// had before the build: the same elements in the same order. Nothing about the parent
    /// changed then, so nothing is marked for the move. False, with nothing done, otherwise.
    ///
    /// <para>A moved child's own marks are carried up from the parent it comes back to: a
    /// child that changed while it sat in the build's tree (a part rebuilt in the middle of its
    /// parent's build) marked that tree, not this one. Its style needs nothing more: back under
    /// the parent it left it inherits what it had, and the parent being reconciled was patched,
    /// which marked it and its ancestors for style.</para>
    /// </summary>
    internal static bool TryRestoreMoved(Element parent, ReadOnlySpan<Element> result)
    {
        var moves = _pendingMoves;
        if (moves is null || moves.Count == 0 || result.IsEmpty) return false;
        var current = parent._children;
        int count = current?.Count ?? 0;
        int moved = 0;
        foreach (var m in moves)
        {
            if (!ReferenceEquals(m.From, parent)) continue;
            if (ReferenceEquals(m.Child.Parent, parent)) return false;
            moved++;
        }
        if (moved == 0 || count + moved != result.Length) return false;

        // The children before the build: each moved one back at its place, the last moved
        // first, as each removal shifted the places of the ones after it. In a list kept for
        // the purpose, emptied after: a pass may ask this for every container it reconciles.
        var before = _restoreScratch ??= [];
        try
        {
            if (current is not null) before.AddRange(current);
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var m = moves[i];
                if (!ReferenceEquals(m.From, parent)) continue;
                if (m.Index > before.Count) return false;
                before.Insert(m.Index, m.Child);
            }
            for (int i = 0; i < before.Count; i++)
                if (!ReferenceEquals(before[i], result[i])) return false;
        }
        finally
        {
            before.Clear();
        }

        var carried = DirtyFlags.None;
        for (int i = moves.Count - 1; i >= 0; i--)
        {
            var m = moves[i];
            if (!ReferenceEquals(m.From, parent)) continue;
            // Out of the build's tree, which the reconcile is about to drop. From its end when it
            // is the last there, as it is when the build added the children in their order.
            if (m.Child.Parent?._children is { } fresh)
            {
                if (fresh.Count > 0 && ReferenceEquals(fresh[^1], m.Child)) fresh.RemoveAt(fresh.Count - 1);
                else fresh.Remove(m.Child);
                fresh.ZOrder = null;
            }
            m.Child.Parent = parent;
            carried |= m.Child.DirtyFlags;
        }
        // The moves out of this parent are over: dropped in one pass, keeping the others' order.
        int kept = 0;
        for (int i = 0; i < moves.Count; i++)
            if (!ReferenceEquals(moves[i].From, parent)) moves[kept++] = moves[i];
        moves.RemoveRange(kept, moves.Count - kept);
        var list = parent._children ??= new ChildList(result.Length);
        list.Clear();
        list.AddRange(result);
        list.ZOrder = null;

        CarryMarks(parent, carried);
        return true;
    }

    /// <summary>Marks <paramref name="parent"/> and what is above it with the marks a child that
    /// came back made in another tree.</summary>
    private static void CarryMarks(Element parent, DirtyFlags carried)
    {
        if ((carried & DirtyFlags.Layout) != 0) parent.MarkLayoutDirty();
        if ((carried & DirtyFlags.Children) != 0) parent.MarkChildrenDirty();
        if ((carried & DirtyFlags.Paint) != 0) parent.MarkPaintDirty();
        if ((carried & DirtyFlags.Style) != 0)
            for (var e = parent; e is not null && (e.DirtyFlags & DirtyFlags.Style) == 0; e = e.Parent)
                e.DirtyFlags |= DirtyFlags.Style;
    }

    /// <summary>
    /// Build number <paramref name="build"/> threw: every child it moved out of the live tree, and
    /// every one a build nested in it moved, goes back to the parent and the place it had. A child
    /// that landed in the live tree meanwhile (a part rebuilt in the middle of its parent's build)
    /// stays there.
    /// </summary>
    private static void UndoMoves(List<BuildMove> moves, long build)
    {
        // The last moved first, as each removal shifted the places of the ones after it.
        for (int i = moves.Count - 1; i >= 0 && moves[i].Build >= build; i--)
        {
            var (from, child, index, _) = moves[i];
            moves.RemoveAt(i);
            if (!child._mounted || !from._mounted || ReferenceEquals(Top(child), Top(from))) continue;
            if (child.Parent?._children is { } lost)
            {
                lost.Remove(child);
                lost.ZOrder = null;
            }
            child.Parent = from;
            var children = from._children ??= new();
            children.Insert(Math.Min(index, children.Count), child);
            children.ZOrder = null;
            CarryMarks(from, child.DirtyFlags);
            _pendingMoves?.RemoveAll(m => ReferenceEquals(m.Child, child) && ReferenceEquals(m.From, from));
        }
        // No reconcile follows a build that threw, so what is left marks its old parent now.
        if (Building == 0 && !Components.TreeDiffer.IsReconciling) FlushPendingMoves();

        static Element Top(Element e)
        {
            while (e.Parent is { } up) e = up;
            return e;
        }
    }

    /// <summary>A component's <c>Build()</c> begins; the number is for <see cref="EndBuild"/>.</summary>
    internal static long BeginBuild()
    {
        Building++;
        return ++_buildSerial;
    }

    /// <summary>Build number <paramref name="build"/> is over: <paramref name="built"/>, or it
    /// threw, and the children it had moved into the tree it was making go back where they were.</summary>
    internal static void EndBuild(long build, bool built)
    {
        Building--;
        if (_buildMoves is not { } moves) return;
        if (!built) UndoMoves(moves, build);
        // Kept while an outer build runs, which may yet throw and take this one's tree with it.
        if (Building == 0) moves.Clear();
    }

    /// <summary>Marks the old parent of every move no reconcile put back, as a move always
    /// marked it. The reconciler calls this when its outermost pass ends.</summary>
    internal static void FlushPendingMoves()
    {
        var moves = _pendingMoves;
        if (moves is null || moves.Count == 0) return;
        for (int i = 0; i < moves.Count; i++)
        {
            moves[i].From.MarkLayoutDirty();
            moves[i].From.MarkChildrenDirty();
            // Its style needs nothing: a child no reconcile moved again sits in a container the
            // reconcile added whole, which the style pass resolves for the first time, and so goes
            // on to resolve everything under it.
        }
        moves.Clear();
    }

    /// <summary>The focus leaves <paramref name="removed"/>, a child on its way out, and Tab goes on from where
    /// it was: past <paramref name="before"/>, the child before it that stays, or at the start of this
    /// element when there is none. So does the place of a press in it (<see cref="FocusManager.TabFrom"/>).</summary>
    private void ClearFocusIfRemoved(Element removed, Element? before)
    {
        var fm = FocusManager ?? removed.FocusManager;
        if (fm is null) return;
        bool tabFrom = fm.TabFrom is { } from && ContainsElement(removed, from.At);
        if (fm.FocusedElement is { } focused && ContainsElement(removed, focused))
        {
            fm.ClearFocus();
            tabFrom |= fm.FocusedElement is null;   // or a handler of the blur gave it to another
        }
        if (tabFrom) fm.TabFrom = before is null ? new TabPlace(this) : new TabPlace(before, After: true);
    }

    private static bool ContainsElement(Element root, Element candidate)
    {
        for (Element? current = candidate; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, root))
                return true;
        }
        return false;
    }

    // ──── Patching (used by TreeDiffer) ────
    internal virtual void PatchFrom(Element source)
    {
        // A themed control's look is written by the theme on every style pass, and the twin a
        // build hands over has never had one: its padding and border were the builder's, so the
        // copy below changed the live element's layout styles on every rebuild and the next style
        // pass changed them back. Themed the way the style pass will theme the live element, the
        // twin compares as what it is (PatchThemesTwin). With no window theme to hand the twin
        // keeps the builder's values, the copy finds them different, and the patch marks layout
        // as it always did.
        if (PatchThemesTwin && !ReferenceEquals(source, this) && source.GetType() == GetType()
            && OverlayHost?.ActiveTheme is { } theme)
            source.ApplyTheme(theme);

        Key = source.Key;
        Name = source.Name;
        CopyOriginFrom(source);
        // Copy styles without forcing allocation on either side: when the source
        // never touched a style and the target did, reset the target to defaults
        // (copying from the shared immutable default); when neither side has one,
        // there is nothing to do. Each says whether it changed anything.
        bool layoutChanged = false;
        if (source._flex is not null) layoutChanged |= Flex.CopyFrom(source._flex);
        else layoutChanged |= _flex?.CopyFrom(FlexStyle.Default) ?? false;
        if (source._box is not null) layoutChanged |= Box.CopyFrom(source._box);
        else layoutChanged |= _box?.CopyFrom(BoxStyle.Default) ?? false;
        if (source._position is not null) layoutChanged |= Position.CopyFrom(source._position);
        else layoutChanged |= _position?.CopyFrom(PositionStyle.Default) ?? false;
        if (source._grid is not null) layoutChanged |= Grid.CopyFrom(source._grid);
        else layoutChanged |= _grid?.CopyFrom(GridStyle.Default) ?? false;
        if (source._gridItem is not null) layoutChanged |= GridItem.CopyFrom(source._gridItem);
        else layoutChanged |= _gridItem?.CopyFrom(GridItemStyle.Default) ?? false;
        if (source._inherited is not null) Inherited.CopyFrom(source._inherited);
        else _inherited?.CopyFrom(InheritedStyle.Default);
        IsEnabled = source.IsEnabled;
        TakeFocusable(source);
        TabIndex = source.TabIndex;
        AcceptsTextInput = source.AcceptsTextInput;
        TextInputArea = source.TextInputArea;
        // Like focusability: an element built out of the pointer's reach once (a field shown off
        // until its checkbox is ticked) kept that for good, every later build asking for it back.
        IsHitTestVisible = source.IsHitTestVisible;
        ExtendsHitArea = source.ExtendsHitArea;
        // With the two above: an element patched from a build that asks for the ring kept the
        // one it was made with. Aperture's first library button, patched from the rail's spacer
        // once the libraries loaded, took Tab with no ring (2026-11-21).
        _showsFocusVisual = source._showsFocusVisual;
        Draggable = source.Draggable;
        IsWindowDragRegion = source.IsWindowDragRegion;
        IsWindowMaximizeButton = source.IsWindowMaximizeButton;
        TooltipText = source.TooltipText;
        // The menu the build set, if any; the element's own stays this element's (see _contextMenuItems).
        _contextMenuItems = source._contextMenuItems;
        _opacity = source._opacity;
        if (_extras is not null || source._extras is not null) (Enter, Exit) = (source.Enter, source.Exit);
        Transform = source.Transform;
        AccessibilityHidden = source.AccessibilityHidden;
        // Interaction config follows the latest build, like event handlers: overrides
        // are pure functions of the element, so the incoming build's config carries
        // across reconciliation — and an incoming element WITHOUT interaction clears
        // any stale config (a conditionally-attached hover style must disappear when
        // its condition stops holding). The base snapshot is refreshed and the active
        // states re-applied in RefreshInteractionAfterPatch, once all visual props
        // have been copied.
        if (source._interaction is { } sourceInteraction)
            Interaction.CopyConfigFrom(sourceInteraction);
        else
            _interaction?.ClearConfig();
        Role = source.Role;
        AccessibleName = source.AccessibleName;
        PatchSemantics(source._semantics);
        AutomationId = source.AutomationId;
        AccessibleExpanded = source.AccessibleExpanded;
        AccessibleSelected = source.AccessibleSelected;
        AccessibleToggled = source.AccessibleToggled;
        AccessibleEnabled = source.AccessibleEnabled;
        // App event handlers ARE copied: the incoming build is the source of truth,
        // so a retained element always runs the latest build's handlers (matching how
        // callback props like ButtonElement.Clicked already behave). Element-OWNED
        // handlers (constructor wiring registered via OnOwn) are kept instead — the
        // incoming element's owned closures capture the incoming (detached) instance.
        // Caveat for app code: a handler that captures a *sibling element* from its own
        // build now points at a detached element after the next patch — reach across
        // elements via Ref<T> (repointed below), never via captured element locals.
        CopyAppHandlersFrom(source);
        if (source._refs != null)
        {
            foreach (var r in source._refs)
                r.SetTarget(this);
            // The refs of the latest build are this element's: its label is found through them.
            bool same = CollectionsMarshal.AsSpan(_refs).SequenceEqual(CollectionsMarshal.AsSpan(source._refs));
            _refs = source._refs;
            if (!same && LabelElement is not null) NotifyAccessibilityPropertyChanged(AccessibilityProperties.Label);
        }

        // A rebuilt component patches every element it keeps, and marking each one's layout dirty
        // threw every measurement in the subtree away: editing one row of a thousand laid all
        // thousand out again. Its layout styles are compared above; what else a kind of element
        // copies is its own to judge, so only a kind that marks its own layout when that changes
        // (PatchMarksOwnLayout) is spared. Inherited style needs nothing here: the style pass
        // marks layout when a metric it resolves changes.
        if (layoutChanged || !PatchMarksOwnLayout)
            MarkLayoutDirty();
        MarkPaintDirty();
        // What a patch changes is this element's own: its inherited style, and what its
        // ApplyTheme reads. The style pass goes on to its children when its resolved style comes
        // out different, and every child the rebuild patched marks itself. Marking the subtree
        // re-resolved every kept row of a list, every persistent part and every element the
        // rebuild patched, on every key (Junction History: 314 of 314 resolves a key unchanged).
        MarkStyleDirtySelf();
    }

    /// <summary>
    /// Whether this kind of element's <see cref="PatchFrom"/> marks its layout dirty itself when
    /// something it copies changes the layout — through setters that do, or by checking. Then
    /// the base marks it only when a layout style changed, and a patch that changes nothing
    /// leaves the layout standing. An override answers for its own type only
    /// (<c>GetType() == typeof(...)</c>): a subclass copies more, and has to be checked on its own.
    /// </summary>
    private protected virtual bool PatchMarksOwnLayout => false;

    /// <summary>
    /// Whether <see cref="PatchFrom"/> themes the incoming twin before comparing it: for a kind
    /// whose <see cref="ApplyTheme"/> writes layout styles (padding, border, size) that the twin,
    /// fresh from a builder, does not have. The theme is the window's
    /// (<see cref="IOverlayHost.ActiveTheme"/>), the one the style pass applies. Such an
    /// ApplyTheme must touch nothing but the element and its own children, since it then runs
    /// on twins too, and must mark layout itself when it changes a size it writes — the patch
    /// no longer does it for every rebuild. Answers for its own type only, as
    /// <see cref="PatchMarksOwnLayout"/> does.
    /// </summary>
    private protected virtual bool PatchThemesTwin => false;

    /// <summary>
    /// Drop this element's app handlers and adopt the incoming build's, preserving
    /// element-owned (constructor-wired) handlers and their registration order:
    /// owned handlers always precede app handlers, both at creation and after a patch.
    /// </summary>
    private void CopyAppHandlersFrom(Element source)
    {
        var items = _handlers;
        var incoming = source._handlers;
        if (items is null && incoming is null)
            return;

        // A layout handler is app code, so a build that adds the first one is the element
        // starting to listen. Read before the array below is written over.
        bool hadLayoutHandler = LayoutWatch.On && Listens(items, typeof(LayoutChangedEvent));

        // Whether a click handler is there before and after: one coming or going is told
        // (ClickHandlersChanged), the box's own (owned) ones staying.
        var click = EventKind<ClickEvent>.Instance;
        bool hadClick = false, hasClick = false;
        int count = 0, owned = 0, added = 0;
        if (items is not null)
        {
            for (; count < items.Length && items[count].Kind is { } kind; count++)
            {
                bool isClick = ReferenceEquals(kind, click);
                hadClick |= isClick;
                if (items[count].Owned)
                {
                    owned++;
                    hasClick |= isClick;
                }
            }
        }
        if (incoming is not null)
        {
            for (int i = 0; i < incoming.Length && incoming[i].Kind is { } kind; i++)
            {
                if (incoming[i].Owned) continue;
                added++;
                hasClick |= ReferenceEquals(kind, click);
            }
        }

        int total = owned + added;
        if (total == 0)
        {
            _handlers = null;
            if (hadClick) ClickHandlersChanged();
            return;
        }

        // A rebuild patches every element it keeps, and nearly always hands each the handlers it
        // had, made again: the array stays, keeps the element's own and takes the build's. Making
        // the storage again cost 208 B a patched element with one click handler, 13 KB a key in
        // Vesper's Detail view. A dispatch walking the array gets a copy to keep instead.
        var target = items is not null && _dispatchDepth == 0 && total <= items.Length
            ? items
            : new EventHandlerEntry[Math.Max(2, total)];
        int at = 0;
        for (int i = 0; i < count; i++)
        {
            if (items![i].Owned)
                target[at++] = items[i];
        }
        if (incoming is not null)
        {
            for (int i = 0; i < incoming.Length && incoming[i].Kind is not null; i++)
            {
                if (!incoming[i].Owned)
                    target[at++] = incoming[i];
            }
        }
        if (ReferenceEquals(target, items) && count > at)
            Array.Clear(target, at, count - at);
        _handlers = target;
        if (hadClick != hasClick) ClickHandlersChanged();
        if (LayoutWatch.On && !hadLayoutHandler && Listens(target, typeof(LayoutChangedEvent))) StartsWatchingLayout();
    }

    // ──── Rendering ────
    public virtual void Render(IRenderContext ctx) { }

    /// <summary>
    /// The rect that <see cref="Render"/> paints inside, in the coordinates it paints in: the
    /// window's layout space, before this element's own <see cref="Transform"/>. Its children
    /// are not included. The border box unless the element paints beyond it — a shadow, an
    /// outline, text longer than its box — in which case it must say so here; null when it
    /// cannot tell.
    /// <para>An opacity group is drawn into an offscreen image the size of this rect unioned
    /// over its subtree, so whatever is painted outside it is cut off. Null makes the group
    /// as large as the clip, which is always right and on a raster surface slow.</para>
    /// </summary>
    public virtual Rect? PaintBounds(IRenderContext ctx) => Layout.AbsoluteBorderBox;

    /// <summary>
    /// Paints the element at <paramref name="opacity"/> without an offscreen group, when what
    /// it paints is a single shape: blending one shape at an opacity is the same as drawing it
    /// in a colour that much more transparent. Called only for an element with no children;
    /// returns false, having drawn nothing, when it paints more than one shape.
    /// </summary>
    internal virtual bool RenderWithOpacity(IRenderContext ctx, float opacity) => false;

    /// <summary>
    /// Whether <see cref="Render"/> does nothing but paint: nothing it keeps, starts or schedules
    /// is read by layout, hit-testing, accessibility or a later frame. A subtree in which every
    /// element says so is not drawn at all while its <see cref="RenderOpacity"/> is 0, as it would
    /// show nothing (ElementRenderer): a video player's hidden bar was drawn on every video frame.
    /// False unless a type says so of itself — a subclass's <see cref="Render"/> may do more — so a
    /// scroll view (its extent, a list's rows), a text field (the context it hit-tests with), a
    /// video or a web view (listening, placement) is always drawn.
    /// </summary>
    internal virtual bool RenderOnlyPaints => false;

    public virtual bool HitTest(Point point) =>
        Layout.AbsoluteBorderBox.Contains(point);

    /// <summary>
    /// Whether this element can itself be the target of a pointer. Its children still
    /// can: a full-width strip that centres a toast over the window's bottom edge must
    /// not steal the clicks meant for whatever sits under it, while the toast inside it
    /// stays clickable. CSS calls the same thing <c>pointer-events: none</c>.
    /// </summary>
    public bool IsHitTestVisible { get; set; } = true;

    /// <summary>
    /// Whether the element, where it is smaller than 24 × 24, takes the pointer up to that round its
    /// centre: a press, hover, the cursor and its tooltip, but not the wheel or a drop. What is
    /// drawn and laid out stays as it is. Something else that takes the pointer keeps its own box, and
    /// so does what lies over the rest (a popup, a positioned element); a clip cuts the area
    /// off; between two such elements the nearer one takes it. The small built-in controls set it
    /// (a checkbox, a radio button, a switch, a slider, a tab's close button, a splitter);
    /// set it on a small target of your own, for WCAG 2.5.8. docs/ELEMENTS.md, "Small targets".
    /// </summary>
    public bool ExtendsHitArea
    {
        get => _extendsHitArea;
        set
        {
            _extendsHitArea = value;
            if (value) Parent?.NoteExtendedHitAreaBelow();
        }
    }
    private bool _extendsHitArea;

    /// <summary>Whether an element under this one <see cref="ExtendsHitArea"/>, or has: the hit tester
    /// looks for one only where this says so. Never taken back, which costs a look and no more.</summary>
    internal bool HasExtendedHitAreaBelow { get; private set; }

    private void NoteExtendedHitAreaBelow()
    {
        for (var e = this; e is { HasExtendedHitAreaBelow: false }; e = e.Parent) e.HasExtendedHitAreaBelow = true;
    }

    /// <summary>Whether the pointer does something here, so a small neighbour's larger area gives way to
    /// it (<see cref="HitTester.PointerTarget"/>): a handler for a pointer event, a menu, a tooltip or a
    /// drag, and a label, whose click is its field's. The focus alone does not count: a page or a scroll
    /// view may take it.</summary>
    internal bool TakesPointer
    {
        get
        {
            if (Draggable || _tooltipText is not null || LabelForRef is not null) return true;
            // The app's menu. An element's own is a text field's or a selectable label's, which have handlers.
            if (_contextMenuItems is { } menu && !ReferenceEquals(menu, NoContextMenu)) return true;
            if (_handlers is not { } items) return false;
            for (int i = 0; i < items.Length && items[i].Kind is { } kind; i++)
                if (kind.IsPointer) return true;
            return false;
        }
    }

    /// <summary>Whether the element fills its box with something to see, so a press anywhere in it is on
    /// the element and not on what is behind the window (<see cref="HitTester.HasUiAt"/>). True unless a
    /// type says otherwise: a new kind of element then takes the presses of what is behind it, which
    /// shows at once, rather than letting them through, which does not. A box looks at its
    /// background; a label is no wider than its letters to the eye, but its box is; what only holds
    /// others says no.</summary>
    internal virtual bool FillsBox => true;

    // ──── Measurement (overridden by leaf elements) ────
    /// <summary>The shape this element's content has of its own — a picture's width over its
    /// height — or 0 for none. The layout keeps it when the app gives one side and leaves the
    /// other auto (see <see cref="BoxStyle.AspectRatio"/>, which takes precedence).</summary>
    internal virtual float NaturalAspectRatio => 0f;

    /// <summary>Whether this kind of element can have a <see cref="NaturalAspectRatio"/> at all —
    /// set by the ones that override it. Layout asks for the ratio on every measure of every
    /// element; this lets the rest answer with a field read instead of a virtual call.</summary>
    internal bool HasNaturalShape { get; private protected set; }

    /// <summary>Whether <see cref="MeasureContent"/> ignores the available height — set by text,
    /// which wraps at a width and is as tall as its lines. Layout then leaves the height out of
    /// the leaf's measure-cache key (when its box has no percentage height), so the measure pass,
    /// which offers a label unbounded height, and the layout pass, which offers it its line's,
    /// share one measurement. An override of MeasureContent that reads the height must not set
    /// this.</summary>
    internal bool MeasuresAtWidthOnly { get; private protected set; }

    /// <summary>Whether <see cref="MeasureContent"/> ignores the available height, and no more: unlike
    /// <see cref="MeasuresAtWidthOnly"/> it promises nothing about a forced height or where the
    /// baseline sits. True unless an override reads the height, which must clear it — a video,
    /// which scales down to the height offered, is the one that does. Everything else measures
    /// at a width or not at all: an empty box (a spacer), a control's own fixed parts, a chevron.
    /// Layout keeps such a leaf's measurement for any height offered (MeasureCache), and so the
    /// row or column around it can keep its own: keyed on the exact height, one spacer or chevron
    /// in a row had the row, and every container above it, measured again whenever the height on
    /// offer moved — each frame of an expander's animation, a vertical resize, a splitter drag.</summary>
    internal bool IgnoresAvailableHeight { get; private protected set; } = true;

    internal virtual Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        Size.Zero;

    /// <summary><see cref="MeasureContent(float, float, IMeasureContext)"/>, and the least available
    /// width from which it answers the same for every greater one: <paramref name="sameFromWidth"/>.
    /// Layout keeps the answer for all of those widths (MeasureCache). The default says NaN — the
    /// answer holds at <paramref name="availableWidth"/> only — which is always safe; text, whose
    /// one line is the same at any width it fits in, overrides it.</summary>
    internal virtual Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx,
        out float sameFromWidth)
    {
        sameFromWidth = float.NaN;
        return MeasureContent(availableWidth, availableHeight, ctx);
    }

    /// <summary>
    /// The narrowest content width below which this element's own content genuinely
    /// breaks, used by the automatic minimum size (docs/plans/13-min-content.md).
    /// Measuring at zero available width answers that for most leaves; text
    /// overrides it, because zero width wraps text at every character and reports
    /// the widest character rather than the widest word.
    /// </summary>
    internal virtual float MeasureMinContentWidth(IMeasureContext ctx) =>
        MeasureContent(0f, LayoutSpace.Unbounded, ctx).Width;

    /// <summary>
    /// The width this element's own content takes with no limit on it (content box): what a row
    /// gives an item that would otherwise widen into all the room offered (LayoutEngine.MaxContentWidth).
    /// +∞ for "not known without measuring at a width", which keeps the measurement the engine
    /// made before: a leaf answers only when its content's natural width does not depend on the
    /// room (a label's line, an empty spacer).
    /// </summary>
    internal virtual float MeasureMaxContentWidth(IMeasureContext ctx) => float.PositiveInfinity;

    /// <summary>
    /// Where this element's own first line of text sits: the distance from the top of its
    /// border box to the baseline, at the border-box size given — what
    /// <see cref="AlignItems.Baseline"/> lines items up by. Null for an element that draws no
    /// text of its own (a box, an image, a slider). Layout then takes a container's baseline
    /// from its first child, and gives a leaf without one a baseline at the bottom of its
    /// border box, as CSS does. An element that draws text must answer with where it really
    /// draws it — the same font, the same offsets — or the text it lines up with will not line up.
    /// </summary>
    internal virtual float? MeasureBaseline(Size borderBox, IMeasureContext ctx) => null;

    /// <summary>
    /// Whether a line starts on the right here (<see cref="LayoutDirection"/>). The layout has turned
    /// every box already; an element that draws parts of its own, or works out a place from the pointer,
    /// asks this, or has <see cref="FromStart"/> turn a part for it. Known once the element's style is
    /// resolved, so in a <see cref="Render"/>, not in a build.
    /// </summary>
    public bool IsRightToLeft => ResolvedInherited.IsRightToLeft;

    /// <summary>
    /// Where to draw a part of this element: <paramref name="part"/> is its place inside
    /// <paramref name="box"/> from left to right, and comes back mirrored in the box when a line starts
    /// on the right here. Written once for both: a mark 4 from the box's left edge is 4 from its right
    /// one then. Both in the same coordinates, such as this element's <c>Layout.AbsoluteContentBox</c>.
    /// </summary>
    public Rect FromStart(in Rect box, in Rect part) => IsRightToLeft ? part.MirroredIn(box) : part;

    /// <summary>A place across <paramref name="box"/>, or the one it is mirrored to: see
    /// <see cref="FromStart(in Rect, in Rect)"/>. Its own inverse, so it takes a pointer's place back to
    /// where it would be from left to right.</summary>
    public float FromStart(in Rect box, float x) => IsRightToLeft ? box.X + box.Right - x : x;

    /// <summary>A place across this element's content box, from its left edge
    /// (<see cref="Events.PointerEvent.LocalPosition"/>), as one from the side a line starts on, and back.</summary>
    internal float LocalFromStart(float x) => IsRightToLeft ? Layout.AbsoluteContentBox.Width - x : x;

    /// <summary>
    /// The arrow key by where it goes along a line: <see cref="Events.KeyCode.Right"/> for towards its end,
    /// whichever side that is on. Left and Right change places when a line starts on the right here, and
    /// any other key is itself. For keys that step through what is laid out along a line, as tabs are; a
    /// text caret moves by the letters instead.
    /// </summary>
    public KeyCode AlongLine(KeyCode key) => !IsRightToLeft ? key : key switch
    {
        KeyCode.Left => KeyCode.Right,
        KeyCode.Right => KeyCode.Left,
        _ => key,
    };

    /// <summary>A distance to the right, as one towards the end of a line here, or the other way round.</summary>
    internal float AlongLine(float right) => IsRightToLeft ? -right : right;

    /// <summary>Distance from the top of the border box to the top of the content box.</summary>
    private protected float ContentTop => BoxRead.BorderWidth.Top + BoxRead.Padding.Top;

    /// <summary>The content box a border box of <paramref name="borderBox"/> leaves.</summary>
    private protected Size ContentSizeOf(Size borderBox)
    {
        var spacing = BoxRead.BorderWidth + BoxRead.Padding;
        return new Size(Math.Max(0, borderBox.Width - spacing.Horizontal), Math.Max(0, borderBox.Height - spacing.Vertical));
    }
}

/// <summary>One handler on an element: the <see cref="Action{T}"/> it was registered as, for
/// events of <see cref="Kind"/>'s type, which runs it.</summary>
internal readonly record struct EventHandlerEntry(
    EventKind Kind, Delegate Handler, EventPhase Phase, bool Owned = false, bool Passive = false);

/// <summary>
/// What an element's handlers for one type of event share: the type they are filed under, and how
/// to run one with the event. One for each type of event (<see cref="EventKind{TEvent}.Instance"/>),
/// so a handler is stored as the app typed it, with no closure around it to cast the event.
/// </summary>
internal abstract class EventKind(Type type)
{
    public readonly Type Type = type;

    /// <summary>A press, a click, a hover, a finger's gesture: not the wheel, a key or a drop.</summary>
    public readonly bool IsPointer = type.IsSubclassOf(typeof(PointerEvent));

    /// <summary>Runs <paramref name="handler"/>, an <see cref="Action{T}"/> of this kind's type, with
    /// <paramref name="evt"/>, an event of exactly that type.</summary>
    public abstract void Invoke(Delegate handler, ElementEvent evt);
}

internal sealed class EventKind<TEvent>() : EventKind(typeof(TEvent)) where TEvent : ElementEvent
{
    public static readonly EventKind<TEvent> Instance = new();

    // Every entry of this kind is made with an Action<TEvent> (Element.AddHandler, OnPassive), so
    // the handler needs no cast; the event keeps its own.
    public override void Invoke(Delegate handler, ElementEvent evt) =>
        Unsafe.As<Action<TEvent>>(handler)((TEvent)evt);
}

/// <summary>Whether a handler wants events now: what a handler registered with a listening
/// condition is the target of (<see cref="ListeningHandler{TEvent}"/>).</summary>
internal interface IListeningHandler
{
    bool Listening { get; }
}

/// <summary>
/// A passive handler that acts only some of the time — a drag tracker on a root — with the
/// condition for it (<see cref="Element.OnPassive{TEvent}(Action{TEvent}, Func{bool})"/>). Only
/// asked before a pointer move is made (<see cref="Events.EventDispatcher.DispatchPointerMove"/>),
/// never to skip the handler: a move that is made still runs it. The entry's delegate points at
/// this rather than the entry carrying the condition, which kept a field on every handler entry
/// of every build: 8 bytes each, +3…5 % allocation on build-heavy perf-suite rows.
/// </summary>
internal sealed class ListeningHandler<TEvent>(Action<TEvent> handler, Func<bool> listening) : IListeningHandler
    where TEvent : ElementEvent
{
    public bool Listening => listening();

    public void Invoke(TEvent evt) => handler(evt);
}
