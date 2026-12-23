using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.WebView;

/// <summary>
/// Shows a <see cref="WebViewController"/>'s page: draws its frames, tells the engine
/// where the page is, and forwards pointer, focus and — for engines that take them — keys
/// and text. It has no size of its own; give it one (<c>FlexGrow</c>, <c>Width</c>/<c>Height</c>).
/// </summary>
/// <remarks>
/// <para><b>Placement.</b> Each draw works out where the page is in its window's device
/// pixels — scroll and overlay position included — and reports a change after the frame,
/// never from inside it. The frame is drawn one device pixel per pixel from the top-left
/// and clipped to the element: during a resize the page's previous frame shows, uncropped
/// or short, rather than stretched.</para>
/// <para><b>Lifetime.</b> Listening starts at the first draw while hosted and stops on
/// unmount, or when a frame finds the element no longer hosted — the same rules as
/// <c>VideoElement</c>, for the same reasons (rebuild twins mount without unmounting;
/// <c>SetRoot</c> unmounts nothing). Unmounting hides the page; it keeps its state.</para>
/// <para><b>Focus.</b> Focusable, and focused by a press on it. Tab into it lands on the
/// page's first stop, Shift+Tab on its last; tabbing out of the page moves focus on to
/// the window's next element.</para>
/// <para><b>Middle-click autoscroll</b> is the window's, as over any list (<see cref="MiddleClickAutoScroll"/>).</para>
/// </remarks>
public partial class WebViewElement : Element, IAccessibleContentSource, IAutoScrollable
{
    private WebViewController? _controller;
    private bool _listening;
    private WebViewPlacement? _placement;
    private bool _flushQueued;
    private WebPointerButtons _held;
    private string? _titleName;

    public WebViewElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = false;   // the page draws its own
        Role = AccessibilityRole.Group;
        OnOwn<PointerMoveEvent>(OnPointerMove);
        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<PointerUpEvent>(OnPointerUp);
        OnOwn<PointerCancelEvent>(OnPointerCancel);
        OnOwn<PointerLeaveEvent>(OnPointerLeave);
        OnOwn<ScrollEvent>(OnScroll);
        OnOwn<FocusEvent>(e => _controller?.Focus(e.Reason));
        OnOwn<BlurEvent>(_ => _controller?.Blur());
        OnOwn<KeyDownEvent>(OnKeyDown);
        OnOwn<KeyUpEvent>(OnKeyUp);
        OnOwn<TextInputEvent>(OnTextInput);
        OnOwn<TextEditingEvent>(OnTextEditing);
        OnOwn<DragEnterEvent>(e => Drag(WebDragAction.Enter, e.Position, e.DragData, e.Modifiers));
        OnOwn<DragOverEvent>(e => e.Accepted = Drag(WebDragAction.Over, e.Position, e.DragData, e.Modifiers));
        OnOwn<DragLeaveEvent>(e => Drag(WebDragAction.Leave, e.Position, e.DragData, e.Modifiers));
        OnOwn<DropEvent>(e => Drag(WebDragAction.Drop, e.Position, e.DragData, e.Modifiers));
    }

    public WebViewController? Controller
    {
        get => _controller;
        set
        {
            if (ReferenceEquals(_controller, value)) return;
            StopListening();
            _controller = value;
            _placement = null;
            if (value is not null)
            {
                ApplyTitle(value.Title);
                ApplyCursor(value.Cursor);
            }
            StartListening();
        }
    }

    public static WebViewElement New(WebViewController? controller = null, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new WebViewElement { Controller = controller }.WithOrigin(file, line);

    internal bool IsListening => _listening;

    /// <summary>Engines that take forwarded keys need the window's text input (and IME) while focused.</summary>
    protected internal override bool WantsTextInput => ForwardsKeys;

    /// <summary>The page's own accessibility tree, where the engine keeps one.</summary>
    internal override NativeAccessibleContent NativeAccessibleContent => _controller?.View.AccessibleContent ?? default;

    // ──── The page's tree as data (seam W11): an engine that hands it over, CEF ────

    IReadOnlyList<AccessibleContentNode> IAccessibleContentSource.AccessibleContent =>
        _controller is { } c ? c.View.AccessibleTree : [];

    float IAccessibleContentSource.AccessibleContentScale => OverlayHost is Window window ? window.DisplayScale : 1f;

    void IAccessibleContentSource.PerformAccessibleAction(int key, AccessibleContentAction action, string? value) =>
        _controller?.PerformAccessibleAction(key, action, value);

    private void OnAccessibleTreeChanged() =>
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Content);

    /// <summary>A page that has the keyboard itself gives it up while the view is disabled, and has it
    /// again when the view is enabled with the focus still on it.</summary>
    private protected override void OnTakesEditsChanged()
    {
        if (!IsFocused) return;
        if (TakesEdits) _controller?.Focus(FocusReason.Programmatic);
        else _controller?.Blur();
    }

    private bool ForwardsKeys =>
        _controller is { } c && (c.Capabilities & WebEngineCapabilities.NativeKeyboard) == 0;

    // ──── Lifetime ────

    protected override void OnMounted()
    {
        base.OnMounted();
        StartListening();
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        StopListening();
    }

    private void StartListening()
    {
        if (_listening || _controller is null || !IsHosted) return;
        _controller.FrameArrived += OnFrameArrived;
        _controller.CursorChanged += ApplyCursor;
        _controller.FocusLeaving += OnFocusLeaving;
        _controller.InputAreaChanged += OnInputAreaChanged;
        _controller.KeyFromPage += OnKeyFromPage;
        _controller.TitleChanged += ApplyTitle;
        _controller.AccessibleContentChanged += OnAccessibleContentChanged;
        _controller.AccessibleTreeChanged += OnAccessibleTreeChanged;
        _controller.ContextMenuToShow += ShowPageMenu;
        _controller.ScriptDialogToShow += ShowScriptDialog;
        _listening = true;
    }

    private void StopListening()
    {
        if (!_listening) return;
        var c = _controller!;
        c.FrameArrived -= OnFrameArrived;
        c.CursorChanged -= ApplyCursor;
        c.FocusLeaving -= OnFocusLeaving;
        c.InputAreaChanged -= OnInputAreaChanged;
        c.KeyFromPage -= OnKeyFromPage;
        c.TitleChanged -= ApplyTitle;
        c.AccessibleContentChanged -= OnAccessibleContentChanged;
        c.AccessibleTreeChanged -= OnAccessibleTreeChanged;
        c.ContextMenuToShow -= ShowPageMenu;
        c.ScriptDialogToShow -= ShowScriptDialog;
        _listening = false;
        _placement = null;
        c.SetVisible(false);
    }

    private void OnFrameArrived()
    {
        // Left behind without an unmount: the root swapped by SetRoot.
        if (!IsHosted) { StopListening(); return; }
        MarkPaintDirty();
    }

    // ──── Drawing and placement ────

    public override void Render(IRenderContext ctx)
    {
        StartListening();
        if (_controller is null || OverlayHost is not Window window) return;
        UpdatePlacement(window);
        ApplyInputArea(window);

        // Drawn even before the first frame, as a video is: that first visit is what tells a
        // GPU frame sink which kind of surface it is on, and so how the engine should deliver.
        var frames = _controller.Frames;
        var box = Layout.AbsoluteContentBox;
        var size = frames.IntrinsicSize;
        float scale = window.DisplayScale;
        var rect = size.Width > 0 && size.Height > 0
            ? new Rect(box.X, box.Y, size.Width / scale, size.Height / scale)
            : box;
        ctx.PushClip(box);
        ctx.DrawImage(frames, rect, ImageFit.Fill);
        ctx.Pop();
    }

    private void UpdatePlacement(Window window)
    {
        float scale = window.DisplayScale;
        var box = window.ContentBoxInWindow(this);
        // Edges snap and the size follows from them, as the renderer snaps fills: two
        // elements that touch in layout units touch in pixels too.
        int x = (int)MathF.Round(box.X * scale), y = (int)MathF.Round(box.Y * scale);
        int right = (int)MathF.Round((box.X + box.Width) * scale), bottom = (int)MathF.Round((box.Y + box.Height) * scale);
        var placement = new WebViewPlacement(window.NativeHandle, new PixelRect(x, y, right - x, bottom - y), scale)
        {
            WindowSystem = window.WindowSystem,
        };
        // Drawn is on screen: a page another element hid (a rebuild's twin that stopped) is shown
        // again, or its engine would keep it hidden, and WebView2's frames stopped, under this one.
        if (_placement == placement && !_controller!.NeedsShowing) return;
        _placement = placement;
        if (_flushQueued) return;
        // Never call into an engine from inside a draw: WebView2 answers a new size with
        // a synchronous round trip to its browser process. After the frame, then.
        _flushQueued = true;
        Application.InvokeOnMainThread(FlushPlacement);
    }

    private void FlushPlacement()
    {
        _flushQueued = false;
        if (!_listening || _placement is not { } placement || _controller is null) return;
        _controller.SetPlacement(placement);
        _controller.SetVisible(true);
    }

    // ──── The input method ────

    private PixelRect? _inputArea;

    /// <summary>The engine's event, delivered on the UI thread by the controller.</summary>
    private void OnInputAreaChanged(PixelRect area)
    {
        _inputArea = area;
        MarkPaintDirty();
    }

    /// <summary>
    /// While the page has the keyboard, the window's input method puts its candidate window at
    /// the page's caret or composition, as a text field's does at its caret.
    /// </summary>
    private void ApplyInputArea(Window window)
    {
        if (!IsFocused || !ForwardsKeys || _inputArea is not { } a) return;
        float scale = window.DisplayScale;
        var box = window.ContentBoxInWindow(this);
        window.TextInputHost.SetInputArea(new Rect(box.X + a.X / scale, box.Y + a.Y / scale, a.Width / scale, a.Height / scale), 0);
    }

    // ──── Pointer ────

    private float Scale => OverlayHost is Window w ? w.DisplayScale : 1f;

    private WebPointerInput At(PointerEvent e, WebPointerAction action) => At(e.Position, action, e.Modifiers);

    private WebPointerInput At(Point position, WebPointerAction action, KeyModifiers modifiers)
    {
        // Pointer positions are in the same space as ScreenContentBox — window-relative,
        // or overlay-relative inside an overlay — so no overlay offset here.
        var box = ScreenContentBox;
        float scale = Scale;
        return new WebPointerInput(action,
            (int)MathF.Floor((position.X - box.X) * scale), (int)MathF.Floor((position.Y - box.Y) * scale),
            Held: _held, Modifiers: modifiers);
    }

    private static WebPointerButtons ButtonOf(int button) => button switch
    {
        PointerEvent.LeftButton => WebPointerButtons.Left,
        PointerEvent.MiddleButton => WebPointerButtons.Middle,
        PointerEvent.RightButton => WebPointerButtons.Right,
        PointerEvent.BackButton => WebPointerButtons.Back,
        PointerEvent.ForwardButton => WebPointerButtons.Forward,
        _ => WebPointerButtons.None,
    };

    // A second finger reaches the capture holder too (docs/design/POINTER-IDENTITY.md §2): the
    // page hears the first only, as a mouse, until it is given touches of its own. The same in the
    // press, release and cancel.
    private void OnPointerMove(PointerMoveEvent e)
    {
        if (e.IsPrimary) _controller?.SendPointer(At(e, WebPointerAction.Move));
    }

    private void OnPointerDown(PointerDownEvent e)
    {
        if (_controller is null || !e.IsPrimary) return;
        // Held from press to release, so a drag-select that leaves the element keeps going.
        e.CapturePointer();
        e.StopPropagation = true;
        var button = ButtonOf(e.Button);
        if (button == WebPointerButtons.Middle && TakesAutoScroll)
        {
            // The window's autoscroll has this press. Whether it is the page's too is known at the
            // release, so it waits until then (OnPointerUp).
            _autoScrollAnchor = e.Position;
            _wheelCarryX = _wheelCarryY = 0f;
            _autoScrollRan = false;
            _withheldPress = (e.Position, Math.Max(1, e.ClickCount), e.Modifiers);
            return;
        }
        _held |= button;
        _controller.SendPointer(At(e, WebPointerAction.Down) with { Button = button, ClickCount = Math.Max(1, e.ClickCount) });
    }

    /// <summary>The system took the press. The page saw the press, so it hears the button come
    /// up, as a browser's page does when its window loses the pointer; a withheld middle press
    /// was never the page's.</summary>
    private void OnPointerCancel(PointerCancelEvent e)
    {
        if (!e.IsPrimary) return;
        _withheldPress = null;
        var button = ButtonOf(e.Button);
        if (_controller is null || (_held & button) == 0) return;
        _held &= ~button;
        _controller.SendPointer(At(e, WebPointerAction.Up) with { Button = button, ClickCount = 1 });
        e.StopPropagation = true;
    }

    private void OnPointerUp(PointerUpEvent e)
    {
        if (!e.IsPrimary) return;
        var button = ButtonOf(e.Button);
        if (button == WebPointerButtons.Middle && _withheldPress is { } press)
        {
            _withheldPress = null;
            e.StopPropagation = true;
            // An autoscroll that ran was the gesture's from press to release, and clicks nothing,
            // as in any list. Given the press and release, the page would make a middle click of
            // them — a link would open, and Linux would paste — whatever was under the release:
            // Chromium clicks the common ancestor of the two.
            if (_autoScrollRan || _controller is null) return;
            // One that never left the dead zone is a middle click, and the page's.
            _held |= button;
            _controller.SendPointer(At(press.At, WebPointerAction.Down, press.Modifiers) with { Button = button, ClickCount = press.Clicks });
            _held &= ~button;
            _controller.SendPointer(At(e, WebPointerAction.Up) with { Button = button, ClickCount = 1 });
            return;
        }
        // A release whose press the page never saw is not the page's: the press opened or
        // closed a menu over it, and the menu is gone by the time the button comes up.
        if (_controller is null || (_held & button) == 0) return;
        _held &= ~button;
        _controller.SendPointer(At(e, WebPointerAction.Up) with { Button = button, ClickCount = 1 });
        e.StopPropagation = true;
    }

    private void OnPointerLeave(PointerLeaveEvent e) => _controller?.SendPointer(At(e, WebPointerAction.Leave));

    // ──── Middle-click autoscroll ────

    private Point? _autoScrollAnchor;
    private float _wheelCarryX, _wheelCarryY;
    private bool _autoScrollRan;
    private (Point At, int Clicks, KeyModifiers Modifiers)? _withheldPress;

    /// <summary>Whether a middle press here is the window's autoscroll's: the window claims it
    /// for the innermost <see cref="IAutoScrollable"/> that will take it, and nothing inside a
    /// web view is an element, so that is this one exactly when this says so.</summary>
    private bool TakesAutoScroll => MiddleClickAutoScroll && ((IAutoScrollable)this).CanAutoScroll;

    /// <summary>
    /// The window's middle-button autoscroll over the page, as over any list: the press anchors
    /// it under the ring, and the pointer's distance from the anchor is a speed. The page hears
    /// it as wheel input at the anchor, so what scrolls is what the wheel would scroll there — a
    /// frame's or a scroller's of the page's own. On by default. Set it false where the page's
    /// own middle button matters (a map dragged with it, say): the page then has the button to
    /// itself, with no autoscroll at all — WebView2's own is turned off for every page, since it
    /// showed nothing (see <c>WebView2View.NoEngineAutoscroll</c>).
    /// </summary>
    /// <remarks>A middle click that never left the dead zone is the page's as before (a link
    /// opens): its press and release reach the page together, at the release. An autoscroll that
    /// ran is the gesture's from press to release, and the page hears none of it but the scrolling
    /// — no click comes of it, as none does in a list. Whether the
    /// page has anywhere to scroll is not knowable from here (as for the wheel), so a ready page
    /// always takes the gesture — and keeps it from a scroll view around it.</remarks>
    public bool MiddleClickAutoScroll { get; set; } = true;

    bool IAutoScrollable.CanAutoScroll => _controller is { State: WebViewState.Ready };

    /// <summary>The page keeps its own place. A rebuild that replaces the element mid-gesture
    /// shows the same page, so there is nothing to carry across.</summary>
    float IAutoScrollable.ScrollOffsetY { get => 0f; set { } }

    /// <summary>
    /// One frame of the gesture, as wheel input at the anchor. Both engines take a notch as 120
    /// units and only whole ones; the rest is carried to the next frame, so a crawl just past
    /// the dead zone still moves. True when input was sent — whether the page moved is the
    /// page's to know.
    /// </summary>
    bool IAutoScrollable.ScrollBy(float dx, float dy)
    {
        if (_controller is not { } c) return false;
        float perUnit = c.View.PixelsPerWheelNotch / 120f;
        if (!(perUnit > 0f)) return false;
        _wheelCarryX += dx / perUnit;
        _wheelCarryY += dy / perUnit;
        int ux = (int)_wheelCarryX, uy = (int)_wheelCarryY;   // toward zero; the rest carries
        _wheelCarryX -= ux;
        _wheelCarryY -= uy;
        if (ux == 0 && uy == 0) return false;

        // A rebuild that replaced the element mid-gesture left no anchor here: the middle of the page.
        var box = ScreenContentBox;
        var at = _autoScrollAnchor is { } anchor && box.Contains(anchor)
            ? anchor : new Point(box.X + box.Width / 2f, box.Y + box.Height / 2f);
        // One axis per event, as WebView2's wheel messages carry one. Further down the content is
        // the wheel turned toward the user, which is negative; no modifiers, or Ctrl held would zoom.
        if (uy != 0) c.SendPointer(At(at, WebPointerAction.Wheel, KeyModifiers.None) with { WheelY = -uy / 120f });
        if (ux != 0) c.SendPointer(At(at, WebPointerAction.Wheel, KeyModifiers.None) with { WheelX = -ux / 120f });
        _autoScrollRan = true;
        return true;
    }

    private void OnScroll(ScrollEvent e)
    {
        // Not a gesture that started on a page scrolling past (see ScrollEvent.IsFor).
        if (_controller is null || !e.IsFor(this)) return;
        // The page scrolls itself; an enclosing scroll view must not scroll as well. Whether the
        // page had anywhere to go is not knowable from here, so it keeps every axis.
        _controller.SendPointer(At(e.Position, WebPointerAction.Wheel, e.Modifiers) with { WheelX = e.DeltaX, WheelY = e.DeltaY });
        e.Consume(this, movedX: true, movedY: true);
    }

    // ──── Focus and keys ────

    private void OnFocusLeaving(bool forward)
    {
        if (!IsFocused || OverlayHost is not Window window) return;
        // Tab past the page's last stop: on to the window's next element. When there is
        // nowhere else to go, wrap inside the page instead of leaving focus nowhere.
        if (!window.MoveFocus(forward) || IsFocused)
            _controller?.Focus(forward ? FocusReason.Next : FocusReason.Previous);
    }

    /// <summary>
    /// A shortcut pressed inside a page that holds the keyboard itself. It never passed
    /// through the window, so it is dispatched here, from this element, and bubbles through
    /// the app's handlers as a key pressed on the element would. A handler that stops it keeps
    /// it from the page.
    /// </summary>
    private void OnKeyFromPage(WebKeyRequest request)
    {
        if (!IsHosted) return;
        ElementEvent e = request.IsDown
            ? new KeyDownEvent { Key = request.Key, Modifiers = request.Modifiers, IsRepeat = request.IsRepeat }
            : new KeyUpEvent { Key = request.Key, Modifiers = request.Modifiers };
        EventDispatcher.Dispatch(e, this);
        if (e.StopPropagation || e.Handled) request.Handled = true;
    }

    /// <summary>A key the application took on its way to the page: its release is the app's too.</summary>
    private KeyCode? _keptFromPage;

    private void OnKeyDown(KeyDownEvent e)
    {
        if (!ForwardsKeys) return;
        // Tab included: the page has a tab order of its own and says when it is done.
        e.StopPropagation = true;
        // A shortcut is the application's first, as WebView2's are (seam W5): offered to the
        // element's ancestors before the page sees it. Typing, arrows, Escape and Tab stay the
        // page's.
        if (WebKeys.IsShortcut(e.Key, e.Modifiers) && Parent is { } parent)
        {
            var offered = e.CopyUnhandled();
            EventDispatcher.Dispatch(offered, parent);
            if (offered.StopPropagation || offered.Handled)
            {
                _keptFromPage = e.Key;
                return;
            }
        }
        _controller!.SendKey(new WebKeyInput(true, e.Key, e.Modifiers, e.IsRepeat, e.ScanCode));
    }

    private void OnKeyUp(KeyUpEvent e)
    {
        if (!ForwardsKeys) return;
        e.StopPropagation = true;
        if (_keptFromPage == e.Key)
        {
            _keptFromPage = null;
            return;
        }
        _controller!.SendKey(new WebKeyInput(false, e.Key, e.Modifiers, ScanCode: e.ScanCode));
    }

    private void OnTextInput(TextInputEvent e)
    {
        if (!ForwardsKeys) return;
        _controller!.SendText(new WebTextInput(e.Text));
        e.StopPropagation = true;
    }

    private void OnTextEditing(TextEditingEvent e)
    {
        if (!ForwardsKeys) return;
        _controller!.SendText(new WebTextInput(e.Text, IsComposition: true, e.SegmentStart, e.SegmentLength));
        e.StopPropagation = true;
    }

    // ──── Title and cursor ────

    private void ApplyTitle(string title)
    {
        // The page's title names it for a screen reader, unless the app named it.
        if (AccessibleName is not null && AccessibleName != _titleName) return;
        var name = string.IsNullOrEmpty(title) ? null : title;
        AccessibleName = name;
        _titleName = name;
    }

    /// <summary>
    /// The engine found the page's own accessibility tree, or lost it. Nothing in the element
    /// tree changed, so the window would not look again by itself.
    /// </summary>
    private void OnAccessibleContentChanged() =>
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.NativeContent);

    private void ApplyCursor(CursorType cursor)
    {
        if (Inherited.Cursor == cursor) return;
        Inherited.Cursor = cursor;
        MarkStyleDirty();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not WebViewElement web) return;
        // The copy took the twin's name and cursor; the page's own win where they are the page's.
        _titleName = web._titleName;
        MiddleClickAutoScroll = web.MiddleClickAutoScroll;
        Controller = web.Controller;
        if (_controller is not null)
        {
            ApplyTitle(_controller.Title);
            ApplyCursor(_controller.Cursor);
        }
    }
}
