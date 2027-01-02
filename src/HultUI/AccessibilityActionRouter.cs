using System.Collections.Concurrent;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI;

/// <summary>
/// Platform-neutral router for accessibility actions (invoke a button, toggle a
/// checkbox, select a radio, set a value, move focus). Assistive-technology
/// callbacks arrive on non-UI threads on every platform — UIA worker threads on
/// Windows, the AT-SPI D-Bus receive thread on Linux — so each action is queued
/// and executed on the UI thread when <see cref="Window"/> drains it at the start
/// of the next frame.
/// </summary>
/// <remarks>
/// This is the logic that used to live inline in <see cref="UiaHostBridge"/>;
/// it was lifted here so the Linux AT-SPI bridge can trigger the same actions
/// through <see cref="IAccessibilityActionHost"/> without duplicating the
/// element-lookup, dispatch, and marshalling code.
/// </remarks>
internal sealed class AccessibilityActionRouter : IAccessibilityActionHost, IAccessibilityGeometryHost, IAccessibilityEditActions
{
    private readonly Window _window;
    private readonly ConcurrentQueue<Action> _pendingActions = new();

    public AccessibilityActionRouter(Window window) => _window = window;

    /// <summary>Device pixels per layout unit — bridges scale element bounds by this.</summary>
    public float Scale => _window.PlatformWindow.DisplayScale;

    public string WindowTitle => _window.Title;

    public bool IsWindowActive => _window.IsForeground;

    /// <summary>True when an action is queued but not yet run — folded into NeedsRender so an idle app wakes to drain it.</summary>
    public bool HasPendingActions => !_pendingActions.IsEmpty;

    /// <summary>Runs queued actions on the UI thread. Called once per frame by the Window.</summary>
    public void DrainPendingActions()
    {
        while (_pendingActions.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception e)
            {
                // Never let an AT client crash the UI loop.
                UnhandledExceptions.ReportOnly(e, UnhandledExceptionSource.AccessibilityAction,
                    "An action assistive technology asked for");
            }
        }
    }

    /// <summary>
    /// Queues an action for UI-thread execution (every action, and bridge-specific writes), and
    /// wakes the frame loop: the action is drained by the next frame (<see cref="HasPendingActions"/>
    /// asks for one), and an idle loop waits for a wake, or its next deadline, before it looks.
    /// </summary>
    public void Enqueue(Action action)
    {
        _pendingActions.Enqueue(action);
        Wake(WakeSource.A11yAction);
    }

    /// <summary>A bridge's <c>IsActive</c> may have changed off the UI thread (assistive technology
    /// switched on or off, a client attached): the loop wakes so the window looks again — the
    /// first frame of an attach builds the whole tree.</summary>
    public void ActiveChanged() => Wake(WakeSource.A11yClient);

    /// <summary>
    /// Wakes the loop through the thread pool, never from the calling thread: these calls come on
    /// assistive technology's threads, and a wake is an <c>SDL_PushEvent</c>, which waits for SDL's
    /// event-watcher lock; a frame drawn inside the watcher during a live resize holds it, and a
    /// frame must never wait for a thread that posts (docs/THREADING.md).
    /// </summary>
    private void Wake(WakeSource source)
    {
        Interlocked.Increment(ref _wakesAsked);
        ThreadPool.UnsafeQueueUserWorkItem(static s => s.App.WakeLoop(s.Source), (App: _window.Application, Source: source),
            preferLocal: false);
    }

    /// <summary>How many wakes this router has asked for, counted as each is asked, before its pool
    /// hop. For tests that a call asks for none: a wake that never comes cannot be waited for, and
    /// the platform's own count also takes wakes from every other thread.</summary>
    internal int WakesAsked => Volatile.Read(ref _wakesAsked);
    private int _wakesAsked;

    public Element? FindElement(ElementId id) => _window.FindElement(id);

    /// <summary>The element a reader's action goes to, or null when it is gone or not enabled
    /// (<see cref="Element.IsEnabled"/>, <see cref="Element.AccessibleEnabled"/>): a reader read it as
    /// unavailable, and a box the app marked so still ran its click handler when invoked.</summary>
    private Element? EnabledElement(ElementId id) =>
        FindElement(id) is { IsEnabledForAccessibility: true } element ? element : null;

    /// <summary>The list whose item a reader acts on, or null when it is gone or not enabled.</summary>
    private IAccessibleItemSource? EnabledList(ElementId listId) => EnabledElement(listId) as IAccessibleItemSource;

    // ──── IAccessibilityActionHost — the actions the platform bridges route to.

    /// <summary>A described node's action goes to its source (seam W11). True if it was one.</summary>
    private bool ToContent(ElementId id, AccessibleContentAction action, string? value = null)
    {
        if (!ContentNodeId.TryDecode(id, out var owner, out var key)) return false;
        EnabledElement(owner)?.ContentSource?.PerformAccessibleAction(key, action, value);
        return true;
    }

    public void InvokeElement(ElementId id) => Enqueue(() =>
    {
        if (ToContent(id, AccessibleContentAction.Invoke)) return;
        // A virtualized-list item has no element of its own; route its activation
        // back to the owning list by index (works even for off-screen items).
        if (VirtualItemId.TryDecode(id, out var listId, out var index))
        {
            EnabledList(listId)?.ActivateItem(index);
            return;
        }
        if (EnabledElement(id) is { } element)
        {
            EventDispatcher.DispatchDirect(ClickOn(element), element);
            // A field with the focus whose keyboard was put away (Android's Back) gets it back, as
            // a finger's press on it does (Window.ResolveTextInput).
            if (element.TakesTypedText) _window.TextInputAgain(element);
        }
    });

    public void EditCell(ElementId tableId, int row, int column) =>
        Enqueue(() => EnabledList(tableId)?.EditCell(row, column));

    public void ToggleElement(ElementId id) => Enqueue(() =>
    {
        if (ToContent(id, AccessibleContentAction.Toggle)) return;
        // Toggling a virtualized item is its activation: a menu choice is turned on by
        // being chosen, and the menu owns what that means.
        if (VirtualItemId.TryDecode(id, out var listId, out var index))
        {
            EnabledList(listId)?.ActivateItem(index);
            return;
        }
        // A checkbox, a switch or a toggling button (Element.AccessibleToggled) is toggled by
        // being pressed: the click runs its own handler and anything the app hung on the click.
        // A switch had no route here and its Toggle did nothing.
        var target = EnabledElement(id);
        if (target is CheckboxElement or ToggleSwitchElement or { AccessibleToggled: not null })
            EventDispatcher.DispatchDirect(ClickOn(target!), target);
    });

    public void SelectElement(ElementId id) => Enqueue(() =>
    {
        if (ToContent(id, AccessibleContentAction.Select)) return;
        // Selecting a virtualized-list item is its activation (single-select).
        if (VirtualItemId.TryDecode(id, out var listId, out var index))
        {
            EnabledList(listId)?.ActivateItem(index);
            return;
        }
        switch (EnabledElement(id))
        {
            // A radio is selected by its click, which also clears the rest of its group: set
            // directly, the group was left with two checked.
            case RadioButtonElement { IsChecked: false } rb:
                EventDispatcher.DispatchDirect(ClickOn(rb), rb);
                break;
            // One of a set that selects itself on click — a tab.
            case { AccessibleSelected: false } item:
                EventDispatcher.DispatchDirect(ClickOn(item), item);
                break;
        }
    });

    /// <summary>
    /// Opens or closes what the element opens. A dropdown and a date picker open on a press,
    /// not a click, so they are opened as Enter opens them; a submenu through its menu; anything
    /// else that says it opens (<see cref="Element.AccessibleExpanded"/>: an expander, a popover's
    /// anchor) by its click, when it is not already as asked.
    /// </summary>
    public void ExpandCollapseElement(ElementId id, bool expand) => Enqueue(() =>
    {
        if (ToContent(id, AccessibleContentAction.Invoke)) return;
        if (VirtualItemId.TryDecode(id, out var listId, out var index))
        {
            EnabledList(listId)?.SetItemExpanded(index, expand);
            return;
        }
        switch (EnabledElement(id))
        {
            case DropdownElement dropdown:
                dropdown.SetOpenFromAssistiveTool(expand);
                break;
            case DatePickerElement picker:
                if (expand) picker.OpenPopup();
                else picker.ClosePopup();
                break;
            case ComboBoxElement combo:
                combo.SetOpenFromAssistiveTool(expand);
                break;
            case { AccessibleExpanded: { } open } element when open != expand:
                EventDispatcher.DispatchDirect(ClickOn(element), element);
                break;
            // One that says nothing of being open but opens on its click: a chip that opens a menu
            // (Aperture's genre, view and quality). TalkBack's double tap on a combo box arrives
            // as an expand, and did nothing (a Galaxy S25).
            case { AccessibleExpanded: null } element when expand:
                // Focused first, as a finger's press focuses it: the menu it opens holds the
                // reader's focus while it is open, and gives it back here when it closes (the
                // window's UpdateA11yMenuFocus). Unfocused, TalkBack went to the window's first
                // element after a choice (Aperture's genre chip, a Galaxy S25).
                if (element.IsFocusable && !element.IsFocused) element.Focus();
                EventDispatcher.DispatchDirect(ClickOn(element), element);
                break;
        }
    });

    /// <summary>
    /// The click a reader's activation sends: at the element's middle, in window coordinates, as a
    /// finger's tap lands. A handler that places something by the click, such as a chip's menu,
    /// puts it beside the element. At (0, 0) it went to the window's corner.
    /// </summary>
    private static ClickEvent ClickOn(Element element)
    {
        var box = element.WindowBorderBox;
        return new ClickEvent { Position = new Point(box.X + box.Width / 2, box.Y + box.Height / 2) };
    }

    /// <summary>
    /// Scrolls the element into view in every scroll view that holds it, innermost first. A list
    /// item is scrolled into its list first (it may have no element); a link in a text brings the lines it
    /// is on into view, and any other described node its owner.
    /// </summary>
    public void ScrollElementIntoView(ElementId id) => Enqueue(() =>
    {
        Rect? part = null;
        if (ContentNodeId.TryDecode(id, out var owner, out var key))
        {
            id = owner;
            if (LinkNodes.Of(FindElement(owner)) is { } links)
            {
                links.Reveal(key);
                part = links.BoxOf(key);
            }
        }
        else if (VirtualItemId.TryDecode(id, out var listId, out var index))
        {
            if (FindElement(listId) is ScrollViewElement list and IAccessibleItemSource source
                && index >= 0 && index < source.ItemCount)
            {
                if (source.ItemRect(index) is { } cell)
                {
                    // Placed on both axes (a list in columns, rows wider than the list): its column,
                    // as the list reveals an index, and its row. Not a row that fills the list already: one
                    // wider than the list has no more of itself to show, and went from end to end with each
                    // row a reader walked to.
                    float left = list.ScrollOffsetX, right = left + list.Layout.AbsoluteContentBox.Width;
                    if (cell.X > left || cell.Right < right) list.ScrollRangeIntoViewHorizontal(cell.X, cell.Width);
                    list.ScrollRangeIntoView(cell.Y, cell.Height);
                }
                else
                {
                    var (top, height) = source.ItemBounds(index) ?? (index * source.ItemHeight, source.ItemHeight);
                    list.ScrollRangeIntoView(top, height);
                }
            }
            id = listId;
        }
        if (FindElement(id) is not { } element) return;
        RevealInScrollViews(element, part ?? element.Layout.AbsoluteBorderBox);
    });

    /// <summary>
    /// Scrolls <paramref name="element"/> into view in every scroll view that holds it, innermost first.
    /// Layout boxes are unscrolled at every level, so in an outer view the element stands at its layout
    /// place less the offsets of the views inside it: taken off as the walk passes them, as the window's
    /// own reveal does, and drawn through the transforms on the way. From the layout box alone, an outer
    /// view revealed a band the inner offsets away, and the inner view, the element in it, went off
    /// screen. An <see cref="IRevealHost"/> on the way brings it into view its own way, and the walk
    /// goes on for the host.
    /// </summary>
    /// <param name="box">What of the element to bring into view, in its layout space: all of it, or a link.</param>
    private static void RevealInScrollViews(Element element, Rect box)
    {
        if (element.HasTransform) box = Element.MapRect(box, element.TransformMatrix);
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IRevealHost host && host.Reveal(element, box))
            {
                RevealInScrollViews(parent, parent.Layout.AbsoluteBorderBox);
                return;
            }
            if (parent is ScrollViewElement view)
            {
                var content = view.Layout.AbsoluteContentBox;
                // A list's header is at the top of its viewport already: across only.
                if (!view.InHeader(element)) view.ScrollRangeIntoView(box.Y - content.Y, box.Height);
                view.ScrollRangeIntoViewHorizontal(box.X - content.X, box.Width);
                box = box.Translate(-view.ScrollOffsetX, -view.ScrollOffsetY);
            }
            if (parent.HasTransform) box = Element.MapRect(box, parent.TransformMatrix);
        }
    }

    // ──── Extra actions the Windows UIA host routes through the same queue.

    /// <summary>A range's value from assistive technology (AT-SPI's Value.CurrentValue): set
    /// through the element, which clamps it and tells its own change; nothing for a read-only one.</summary>
    public void SetRangeValue(ElementId id, double value) => Enqueue(() =>
    {
        if (EnabledElement(id) is IRangeValueElement range && !range.IsReadOnly)
            range.SetAccessibleValue(value);
    });

    public void SetValue(ElementId id, string value) => Enqueue(() =>
    {
        if (ToContent(id, AccessibleContentAction.SetValue, value)) return;
        switch (EnabledElement(id))
        {
            // As a paste over the whole value: undoable, refused where a paste is.
            case TextInputElement input: input.SetValueFromAssistiveTool(value); break;
            case TextAreaElement area: area.SetValueFromAssistiveTool(value); break;
            case RichTextEditorElement editor: editor.SetValueFromAssistiveTool(value); break;
        }
    });

    /// <summary>A reader's selection in a field or a selectable label (Android's set-selection, its moves by character and
    /// word; AT-SPI's caret and selection setters): offsets in the text the field offers a reader.</summary>
    public void SetSelection(ElementId id, int anchor, int caret, Action? done = null) => Enqueue(() =>
    {
        try
        {
            var element = EnabledElement(id);
            switch (element)
            {
                case TextInputElement input: input.SetSelectionFromAssistiveTool(anchor, caret); break;
                case TextAreaElement area: area.SetSelectionFromAssistiveTool(anchor, caret); break;
                case RichTextEditorElement editor: editor.SetSelectionFromAssistiveTool(anchor, caret); break;
                case TextElement { Selectable: true } label: _window.SelectInLabelFromAssistiveTool(label, anchor, caret); break;
            }
            // A bridge's thread reads the version taken last, and the frame's tree takes the next one
            // later in the frame.
            if (done is not null && element?.AccessibleTextSource is IVersionedAccessibleTextSource source)
                _ = source.CurrentVersion;
        }
        finally { done?.Invoke(); }
    });

    public void LongPress(ElementId id) => Enqueue(() => _window.LongPressFromAssistiveTool(id));

    public void Dismiss(ElementId id) => Enqueue(() => _window.DismissFromAssistiveTool(id));

    /// <summary>A reader's scroll (Android's scroll actions): what the element scrolls moves as a
    /// finger would move it, clamped to its content.</summary>
    public void ScrollBy(ElementId id, float dx, float dy) => Enqueue(() =>
    {
        if (FindElement(id) is IPanScrollable scrollable) scrollable.PanBy(dx, dy);
    });

    public void FocusElement(ElementId id) => RequestFocus(id);

    public void RequestFocus(ElementId id) => Enqueue(() =>
    {
        if (ToContent(id, AccessibleContentAction.Focus)) return;
        FindElement(id)?.Focus();
    });
}
