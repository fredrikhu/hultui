using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI;

// The keyboard focus (docs/FOCUS.md): moving it by Tab, by a D-pad's arrows (docs/design/DPAD-FOCUS.md) and
// by a press, scrolling it into view, keeping it when its element goes, and the ring drawn around it.
public sealed partial class Window
{
    // Whether the keyboard is in use: set by Tab and any other key press, cleared by a pointer
    // press. The focus visual is gated on it: clicking a control focuses it too, and a ring
    // that lights up on every click reads as something being stuck rather than as an aid.
    private bool _focusFromKeyboard;
    // The last frame drew the focus ring: a focus that leaves its element takes it away.
    private bool _focusRingDrawn;
    // D-pad focus (ArrowKeysMoveFocus): on, and where the focused element was in the window as the
    // last frame left it, for the focus to stay there when the element leaves (KeepFocus).
    private bool _arrowKeysMoveFocus;
    private Rect _lastFocusBox;
    private bool _hasLastFocusBox;
    // The focus is to be scrolled into view after the next layout (RevealMovedFocus): on a D-pad
    // whatever took it (_revealFocus), on any window what a keyboard move gave it to (MoveFocus).
    private bool _revealFocus;
    private Element? _revealFocusOf;

    /// <summary>Shows or hides the keyboard's cues, the mnemonics' underlines
    /// (<see cref="FocusManager.MnemonicCues"/>), redrawing the window when they change and it shows
    /// a mnemonic. A window that shows none draws nothing for a bare Alt, as for a bare Shift or
    /// Ctrl: every press and release of Alt drew a frame of the same pixels in every app (plan 17
    /// round 19). A label with a mnemonic that comes later draws its cue as it is drawn.</summary>
    private void SetMnemonicCues(bool show)
    {
        if (_focusManager.MnemonicCues == show) return;
        _focusManager.MnemonicCues = show;
        if (_focusManager.MnemonicsDrawn) _root?.MarkPaintDirty();
    }

    /// <summary>Moves keyboard focus programmatically (same path as click/Tab focus).</summary>
    internal void SetFocus(Element? element) => _focusManager.SetFocus(element);

    /// <summary>
    /// Moves keyboard focus one step through the tree, exactly as Tab and Shift+Tab do
    /// — the focus ring is shown, a newly focused text element is given the clipboard, and
    /// after the next layout the element is scrolled into view in each scroll view it is in,
    /// by the least scroll. Returns false when focus did not move.
    /// </summary>
    /// <param name="forward">Tab order direction; false is Shift+Tab.</param>
    /// <param name="wrap">
    /// Whether the end of the tree returns to the other end. True is a window's
    /// behaviour, and the default, because Tab has nowhere else to go. A host embedding
    /// this tree in its own tab order passes false and reads the return value: false
    /// means the tree is exhausted and focus should leave for whatever the host has
    /// next.
    /// </param>
    public bool MoveFocus(bool forward, bool wrap = true)
    {
        if (FocusScope() is not { } scope) return false;
        // An overlay is a closed loop: there is no host tab order to hand over to from inside
        // a dialog, so its end always returns to its start.
        if (scope != _root) wrap = true;

        bool moved = forward
            ? _focusManager.MoveFocusNext(scope, wrap)
            : _focusManager.MoveFocusPrevious(scope, wrap);
        if (!moved) return false;

        // The element that took the focus has the clipboard: the move went through
        // OnFocusChanged, which hands it to text elements as they gain focus.
        _focusFromKeyboard = true;
        // Scrolled into view after the next layout, on every window, as a browser scrolls what Tab
        // focuses: Tab walked into a scroll view's hidden part and the typing went where nothing
        // showed it (Organizer's own-food editor). Read after the move, so a focus handler that
        // handed the focus on is followed to where it went.
        _revealFocusOf = _focusManager.FocusedElement;
        return true;
    }

    /// <summary>
    /// Whether the arrow keys move the focus, as a TV remote's D-pad does: an Up, Down, Left or Right
    /// with no modifier that nothing used (neither <see cref="ElementEvent.Handled"/> nor
    /// <see cref="ElementEvent.StopPropagation"/>) moves the focus to the nearest focusable element
    /// that way, and scrolls it into view. A window that does this also keeps the focus: something
    /// has it as soon as anything can take it, a focused element a rebuild replaces hands it to what
    /// is nearest where it was, and the focus ring shows without a key first.
    /// <para>On by default where a D-pad is how the device is navigated (an Android TV), off
    /// elsewhere. Controls keep the arrows they use; on a D-pad a slider leaves Up and Down, and a
    /// closed dropdown or date picker leaves them too, opening on Enter. docs/design/DPAD-FOCUS.md.</para>
    /// </summary>
    public bool ArrowKeysMoveFocus
    {
        get => _arrowKeysMoveFocus;
        set
        {
            if (_arrowKeysMoveFocus == value) return;
            _arrowKeysMoveFocus = value;
            _focusManager.ArrowKeysMoveFocus = value;
            _hasLastFocusBox = false;
            if (value) _focusFromKeyboard = true;
            _root?.MarkPaintDirty();
        }
    }

    /// <summary>The platform's default for <see cref="ArrowKeysMoveFocus"/>, read as each window is
    /// made: true on Android where the device is navigated by a D-pad and has no touch screen (a TV,
    /// a set-top box). <c>HultUIActivity</c> sets it before the app runs.</summary>
    internal static bool DefaultArrowKeysMoveFocus { get; set; }

    /// <summary>A bare arrow nothing used, with <see cref="ArrowKeysMoveFocus"/> on: the focus to the
    /// nearest element that way in the scope Tab walks, or to its first stop when nothing has it. False
    /// when nothing is that way.</summary>
    private bool MoveFocusInDirection(FocusDirection direction)
    {
        if (FocusScope() is not { } scope) return false;
        var focused = _focusManager.FocusedElement;
        // Through a text's links in the order they are read, as Android's own text does, then out of it.
        if (LinkNodes.MoveWithin(scope, focused, forward: direction is FocusDirection.Down or FocusDirection.Right))
        {
            _focusFromKeyboard = true;
            RevealInScrollViews(focused!);
            return true;
        }
        var next = focused is not null && OverlayIndexOf(focused) != -2 && Encloses(scope, focused)
            ? FocusTraversal.FindInDirection(scope, focused, direction)
            : FocusTraversal.FindFirstReachable(scope);
        return FocusByArrow(next, direction);
    }

    private bool FocusByArrow(Element? next, FocusDirection direction)
    {
        if (next is null) return false;
        _focusManager.SetFocus(next, direction is FocusDirection.Down or FocusDirection.Right
            ? FocusReason.Next : FocusReason.Previous);
        _focusFromKeyboard = true;
        RevealInScrollViews(next);
        return true;
    }

    /// <summary>An arrow key or a D-pad brings the focus in from a control of the host's at
    /// <paramref name="from"/>, in this window's coordinates: to the nearest element that way, or to the
    /// nearest of all when none is. False when nothing here takes the focus. <see cref="FocusEdge"/> is
    /// for Tab, which comes in at an end.</summary>
    internal bool FocusFrom(Rect from, KeyCode arrow) =>
        DirectionOf(arrow) is { } direction && FocusScope() is { } scope && FocusByArrow(
            FocusTraversal.FindInDirection(scope, from, direction) ?? FocusTraversal.FindNearest(scope, from), direction);

    private static bool Encloses(Element outer, Element inner)
    {
        for (Element? e = inner; e is not null; e = e.Parent)
            if (ReferenceEquals(e, outer)) return true;
        return false;
    }

    /// <summary>The direction of a key down that is a bare arrow (CapsLock and NumLock aside), else null.</summary>
    private static FocusDirection? ArrowDirection(InputEvent.KeyInput key)
    {
        if ((key.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
            return null;
        return DirectionOf(key.KeyCode);
    }

    private static FocusDirection? DirectionOf(KeyCode key) => key switch
    {
        KeyCode.Up => FocusDirection.Up,
        KeyCode.Down => FocusDirection.Down,
        KeyCode.Left => FocusDirection.Left,
        KeyCode.Right => FocusDirection.Right,
        _ => null,
    };

    /// <summary>
    /// Scrolls <paramref name="element"/> into view in each scroll view it is in, innermost first, by
    /// the least scroll: down and, where the content is wider than the view, across. Layout is
    /// unscrolled, so the inner views' offsets, as the walk passes them, are taken off its place in
    /// each outer view's content (as <see cref="RevealFocusAboveKeyboard"/> does), and the sticky
    /// shifts and transforms of it and its ancestors are put on, as the renderer does: in a zoomed
    /// view the box is the one drawn. An element in a sticky one that is stuck is held in that view on
    /// that axis, and the view does not scroll for it: Tab to a button in a toolbar stuck at the top
    /// would otherwise take a long form back to its start. An <see cref="IRevealHost"/> on the way (a
    /// diagram that pans its camera) brings it into view its own way, and the walk goes on for the host.
    /// </summary>
    private void RevealInScrollViews(Element element) =>
        // Of a text with links, the one the keyboard is on.
        RevealInScrollViews(element, LinkNodes.Of(element) is { } links && links.BoxOf(links.Current) is { } link
            ? link : element.Layout.AbsoluteBorderBox);

    /// <param name="element">What to show, or what holds it.</param>
    /// <param name="box">What of <paramref name="element"/> to show, in its layout space. The walk keeps in it
    /// where that is drawn, in the space of the element the walk is at.</param>
    private void RevealInScrollViews(Element element, Rect box)
    {
        bool heldX = false, heldY = false;
        for (Element? e = element; e is not null; e = e.Parent)
        {
            if (!ReferenceEquals(e, element))
            {
                if (e is IRevealHost host && host.Reveal(element, box))
                {
                    RevealInScrollViews(e);
                    return;
                }
                if (e is ScrollViewElement view)
                {
                    var content = view.Layout.AbsoluteContentBox;
                    // A list's header is at the top of its viewport already: across only.
                    if (!heldY && !view.InHeader(element))
                    {
                        // The part of the view a soft keyboard covers shows nothing.
                        float covered = CoveredByKeyboard(view);
                        view.ScrollRangeIntoView(box.Y - content.Y, Math.Min(box.Height, content.Height - covered) + covered);
                    }
                    if (!heldX && view.ContentWidth > content.Width)
                        view.ScrollRangeIntoViewHorizontal(view.FromContentStart(box), Math.Min(box.Width, content.Width));
                    box = box.Translate(-view.ScrollShiftX, -view.ScrollOffsetY);
                    heldX = heldY = false;
                }
            }
            // Out into its parent's space: its transform, then its sticky shift (which moves it against
            // the view outside it), as drawing applies them.
            if (e.HasTransform) box = Element.MapRect(box, e.TransformMatrix);
            if (e.PositionRead.Type == PositionType.Sticky)
            {
                var shift = e.StickyShift;
                box = box.Translate(shift.X, shift.Y);
                heldX |= shift.X != 0;
                heldY |= shift.Y != 0;
            }
        }
    }

    /// <summary>
    /// After the layout, the focus scrolled into view (<see cref="RevealInScrollViews"/>): on a
    /// D-pad whatever took it, however it did; on any window what a keyboard move gave it to
    /// (<see cref="MoveFocus"/>: Tab, Shift+Tab, <see cref="FocusEdge"/>), while it still has it. A
    /// press, <see cref="Element.Focus"/> and an overlay giving the focus back scroll nothing on
    /// their own: what was pressed is in view, and an app's choice or a return to where the user
    /// was keeps the scroll they left. docs/FOCUS.md, "Scrolled into view".
    /// </summary>
    private void RevealMovedFocus()
    {
        bool any = _revealFocus;
        var movedTo = _revealFocusOf;
        _revealFocus = false;
        _revealFocusOf = null;
        if (!any && movedTo is null) return;
        if (FocusedElement is not { } focused || OverlayIndexOf(focused) == -2) return;
        // A key's move is followed only while the focus is where it went: a press since then put it
        // on what the user pressed, which they can see.
        if (any || ReferenceEquals(focused, movedTo)) RevealInScrollViews(focused);
    }

    // The text control whose caret moved since the last layout, to be shown after the next (RevealCaret), and
    // whether it is without the focus too.
    private Element? _followCaretOf;
    private bool _followCaretUnfocused;

    void ICaretFollower.FollowCaret(Element control, bool unfocused)
    {
        // One without the focus (a log an app writes to) does not take the place of the one typed in.
        if (_followCaretOf is not null && !unfocused && !ReferenceEquals(control, FocusedElement)) return;
        _followCaretOf = control;
        _followCaretUnfocused = unfocused;
    }

    /// <summary>
    /// After the layout, the caret an edit or a key moved, in view in each scroll view round its control, by
    /// the least scroll: a page follows the text typed into a field that grows with it, as a browser's does.
    /// The focus is asked for here and not at the edit, as one made from a menu or a toolbar comes before the
    /// field has the focus back.
    /// </summary>
    private void RevealCaret()
    {
        if (_followCaretOf is not { } control) return;
        _followCaretOf = null;
        if (!_followCaretUnfocused && !ReferenceEquals(control, FocusedElement)) return;
        if (OverlayIndexOf(control) == -2) return;
        if (((IFollowedCaret)control).CaretToFollow() is { } caret) RevealInScrollViews(control, caret);
    }

    /// <summary>
    /// With <see cref="ArrowKeysMoveFocus"/> on, once a frame has laid out: notes where the focused
    /// element is, or, with nothing focused in the window, gives the focus to what is nearest where the
    /// last focused element was (a rebuild replaced it: a banner inserted above a button, a form
    /// swapped for a code), or to the scope's first stop when nothing had it. Nothing is chosen while
    /// nothing can take it (a page still loading): the next frame asks again.
    /// </summary>
    private void KeepFocus()
    {
        var focused = _focusManager.FocusedElement;
        if (FocusScope() is not { } scope) return;
        bool live = focused is not null && OverlayIndexOf(focused) != -2;
        if (live && Encloses(scope, focused!))
        {
            _lastFocusBox = focused!.WindowBorderBox;
            _hasLastFocusBox = true;
            return;
        }
        // Behind a modal overlay that opened without taking the focus: into it, at its first stop.
        // Otherwise the element that had it left: what is nearest where it was.
        var next = !live && _hasLastFocusBox
            ? FocusTraversal.FindNearest(scope, _lastFocusBox)
            : FocusTraversal.FindFirstReachable(scope);
        if (next is null) return;
        _focusManager.SetFocus(next);
        _lastFocusBox = next.WindowBorderBox;
        _hasLastFocusBox = true;
        RevealInScrollViews(next);
    }

    /// <summary>
    /// Gives focus to the first (or last) focusable element, for a host handing keyboard
    /// focus into an embedded tree. Returns false when nothing in the tree is focusable.
    /// </summary>
    public bool FocusEdge(bool first)
    {
        if (_root is null) return false;
        _focusManager.SetFocus(null);
        _focusManager.TabFrom = null;   // at the end, not from the last press
        return MoveFocus(forward: first, wrap: true);
    }

    /// <summary>Drops keyboard focus, so no element keeps a caret or focus ring — what a
    /// host calls when its control loses focus to something else in the form.</summary>
    public void ClearFocus() => _focusManager.ClearFocus();

    private void OnFocusChanged(Element? element)
    {
        // The ring is the window's own drawing, so no element of the tree asks for the frame that
        // moves it. Input brings one anyway; a focus moved from a callback or a timer does not.
        if (_focusRingDrawn || element is { ShowsFocusVisual: true } || LinkNodes.Of(element) is not null)
            _root?.MarkPaintDirty();

        // Where the focus is now, for KeepFocus should a rebuild take the element before the frame
        // ends: a key moved it since the last frame noted it.
        if (_arrowKeysMoveFocus && element is not null)
        {
            _lastFocusBox = element.WindowBorderBox;
            _hasLastFocusBox = true;
            // Scrolled into view after the next layout, however it took the focus: an app's own choice
            // (a series page's first season) sat half under the screen's edge on a TV.
            _revealFocus = true;
        }

        UpdateTooltipFocus(element);

        // A selectable label copies through the window's clipboard too, however it took the focus:
        // Tab and a press handed it over, but Element.Focus() and a reader's focus request did not,
        // and Ctrl+C and the menu's Copy copied nothing. It takes no text input (the chain below).
        if (element is TextElement { Selectable: true } label)
            label.Clipboard = Clipboard;

        switch (element)
        {
            case TextInputElement textInput:
                textInput.Clipboard = Clipboard;
                textInput.TextInputHost = TextInputHost;
                break;
            case TextAreaElement textArea:
                textArea.Clipboard = Clipboard;
                textArea.TextInputHost = TextInputHost;
                break;
            case ITextServicesClient client:
                client.Clipboard = Clipboard;
                client.TextInputHost = TextInputHost;
                break;
        }
        // On a D-pad a field the keyboard's arrows reach waits for OK before its keyboard comes up; a
        // press (a mouse on a TV, a finger) still asks at once.
        _textInputOpenFor = !_arrowKeysMoveFocus || !_focusFromKeyboard ? element : null;
        ResolveTextInput();

        // Focus moved to another field while the keyboard is up (Next, a tap on a field under it):
        // the new one is scrolled above it after the next layout.
        if (_keyboardInset > 0 && element is not null && element.TakesTypedText)
        {
            _revealAboveKeyboard = true;
            element.MarkPaintDirty();
        }

        if (_accessibilityBridge.IsActive)
        {
            var (previous, focused) = MoveA11yFocus(element);
            // While an open menu holds the reader's focus, the bridge hears where the element focus is
            // when the menu closes (UpdateA11yMenuFocus): a command chosen from a menu bar's menu gives
            // the focus back to what had it before the bar, and the bar in between is no stop to tell.
            if (_a11yMenuFocus is null) TellA11yFocus(focused, previous);
        }
    }

    void IPreFrameHost.FocusAndReveal(Element element)
    {
        // A form that was sent: a reader says the field the focus goes to with its error, and the others' as
        // the user gets to them. Announced too, the first was said twice and the rest in one go.
        _announcements.RemoveAll(a => a.Source is FieldElement);
        element.Focus();
        // Shown as Tab's is, wherever the user pressed last: they did not choose this one.
        _focusFromKeyboard = true;
        _revealFocusOf = _focusManager.FocusedElement;
    }

    /// <summary>A press's focus move: to <paramref name="focusTarget"/>, or off everything when it is
    /// null (a press on nothing focusable). The mouse's at its press; a finger's at its tap, or as a
    /// long press or a capture takes it (<see cref="TakeTouchPressFocus"/>). Tab goes on from
    /// <paramref name="pressed"/>, what the press hit, at <paramref name="at"/> in its tree.</summary>
    private void FocusForPress(Element? focusTarget, int button, Element pressed, Point at)
    {
        // What a reader hears of the move waits for the click (BeginA11yPressHold).
        bool focusedAlready = focusTarget is not null && ReferenceEquals(focusTarget, _focusManager.FocusedElement);
        if (!focusedAlready && _accessibilityBridge.IsActive)
            BeginA11yPressHold(button);
        _focusManager.SetFocus(focusTarget, FocusReason.Pointer);
        _focusManager.Pressed(pressed, at);
        if (focusedAlready) TextInputAgain(focusTarget!);

        // Provide clipboard to text inputs when focused
        if (focusTarget is TextInputElement textInput)
            textInput.Clipboard = Clipboard;
        else if (focusTarget is TextAreaElement textArea)
            textArea.Clipboard = Clipboard;
        else if (focusTarget is ITextServicesClient client)
            client.Clipboard = Clipboard;
        else if (focusTarget is TextElement selectableLabel && selectableLabel.Selectable)
            selectableLabel.Clipboard = Clipboard;
    }

    /// <summary>
    /// Walks from the hit target up through ancestors to find the nearest focusable element, or the one
    /// a label is for (<see cref="TextElement.LabelFor{T}"/>).
    /// Returns null if no focusable ancestor exists (clicking on non-interactive area clears focus).
    /// <paramref name="at"/> is where the press is, in the target's tree: a text focusable for its links
    /// alone takes the focus on one of them, and leaves a press beside them to what it is in, a list's
    /// row say. Null when that is not known: not such a text, then.
    /// </summary>
    private static Element? FindFocusableAncestor(Element? target, Point? at)
    {
        var current = target;
        while (current is not null)
        {
            if (current.IsFocusable && (LinkNodes.Of(current) is not { OnlyStops: true } links || at is { } p && links.At(p) >= 0))
                return current;
            if (current.Labelled is { IsFocusable: true } field)
                return field;
            current = current.Parent;
        }
        return null;
    }

    /// <summary>The tree Tab walks: the overlay holding the focus, unless a modal one is above
    /// it; else the topmost modal overlay; else the main tree.</summary>
    private Element? FocusScope()
    {
        int modal = TopmostModalIndex();
        int holding = _focusManager.FocusedElement is { } focused ? OverlayIndexOf(focused) : -1;
        if (holding >= 0 && holding >= modal) return _overlays[holding].Content;
        if (modal >= 0) return _overlays[modal].Content;
        return _root;
    }

    /// <summary>Where a key goes: the focused element — unless a modal overlay is open and the
    /// focus is not in it or above it (nothing focused, or something behind it focused from
    /// code), in which case the modal overlay has it, and nothing behind the dialog acts on it.</summary>
    private Element? KeyTarget()
    {
        var focused = _focusManager.FocusedElement;
        int modal = TopmostModalIndex();
        if (modal >= 0 && (focused is null || OverlayIndexOf(focused) < modal))
            return _overlays[modal].Content;
        return focused ?? _root;
    }

    /// <summary>
    /// The two-ring focus visual around whatever has focus, unless it shows the focus its own way.
    ///
    /// <para>Drawn by the window rather than by the element, because it sits <i>outside</i> the
    /// element's bounds: an element painting it into its own subtree would have it clipped by
    /// any scroll view or overflow-hidden ancestor, and covered by whatever is painted after it.
    /// Everything else about it is the theme's business.</para>
    ///
    /// <para>Rings are drawn from the control's edge outwards — the thin inner one first, then
    /// the thick outer one around it. Skia centres a stroke on the path, so each rect is
    /// inflated to put the band where it belongs, and the corner radius is inflated with it so
    /// the rings stay concentric with the control instead of squaring off at the corners.</para>
    ///
    /// <para>It goes round the part of the element that shows: a long text scrolled half away is ringed at
    /// the view's edge, not across the toolbar above it, and one scrolled right out has none. At the
    /// window's edge, where there is no room outside, the rings are drawn inside.</para>
    /// </summary>
    private void RenderFocusVisual(IRenderContext ctx, Element focused)
    {
        var fv = Application.Theme.FocusVisual;
        if (fv.KeyboardOnly && !_focusFromKeyboard) return;

        // The link in a text the keyboard is on has the ring, whatever the text itself asks for.
        if (LinkNodes.Of(focused) is { Current: >= 0 } links && RenderLinkRings(ctx, focused, links, fv)) return;
        if (!focused.ShowsFocusVisual) return;
        RenderFocusRings(ctx, focused, focused.WindowBorderBox, focused is BoxElement b ? b.CornerRadius.TopLeft : 0f, fv);
    }

    /// <summary>The focus visual round each line of the link in <paramref name="focused"/> the keyboard is
    /// on. False, drawing nothing, for one that is not drawn (past the end of a label cut short): the ring
    /// goes round the whole text then, so where the keyboard is still shows.</summary>
    private bool RenderLinkRings(IRenderContext ctx, Element focused, LinkNodes links, FocusVisualTheme fv)
    {
        _focusBoxes.Clear();
        links.AddFocusBoxes(_focusBoxes);
        foreach (var box in _focusBoxes) RenderFocusRings(ctx, focused, focused.LayoutToWindow(box), 0f, fv);
        return _focusBoxes.Count > 0;
    }

    private readonly List<Rect> _focusBoxes = [];

    /// <summary>The two rings of the focus visual round the part of <paramref name="box"/> that shows, in the
    /// window: <paramref name="focused"/> or a link in it.</summary>
    private void RenderFocusRings(IRenderContext ctx, Element focused, Rect box, float radius, FocusVisualTheme fv)
    {
        for (var e = focused.Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement) box = box.Intersect(e.WindowBorderBox);
        float reach = fv.Margin + fv.InnerThickness + fv.OuterThickness;
        box = box.Intersect(new Rect(reach, reach, PlatformWindow.LayoutWidth - reach * 2, PlatformWindow.LayoutHeight - reach * 2));
        if (box.Width <= 0 || box.Height <= 0) return;

        float innerMid = fv.Margin + fv.InnerThickness / 2f;
        float outerMid = fv.Margin + fv.InnerThickness + fv.OuterThickness / 2f;

        _focusRingDrawn = true;
        Draw(innerMid, fv.InnerThickness, fv.InnerColor);
        Draw(outerMid, fv.OuterThickness, fv.OuterColor);

        void Draw(float inflate, float thickness, Color color)
        {
            var rect = new Rect(
                box.X - inflate, box.Y - inflate,
                box.Width + inflate * 2f, box.Height + inflate * 2f);
            ctx.DrawRoundedRect(rect, new CornerRadius(radius > 0 ? radius + inflate : 0f),
                Color.Transparent, color, new Thickness(thickness));
        }
    }
}
