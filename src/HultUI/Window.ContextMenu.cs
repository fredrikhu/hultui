using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI;

// Context menus, and the menus a control opens as one (OpenMenu): their flyouts, their keys, and which
// element's menu a press or the Menu key opens.
public sealed partial class Window
{
    // ──── Context menu state ────
    private OverlayHandle _contextMenuOverlay;
    private ContextMenuElement? _contextMenuElement;
    private Action<MenuCloseReason>? _contextMenuClosed;
    // ← and → for the menu's owner when the menu has no use for them (OpenMenu).
    private Action<int>? _contextMenuNavigate;
    // The flyouts open under the menu, outermost first: [0] is the flyout of a root item with
    // Children, [1] the flyout of an item in that, and so on. One level was all there was: a
    // third level never opened, by hover, click or →, and its parent item did nothing.
    private readonly List<(OverlayHandle Overlay, ContextMenuElement Menu)> _contextSubmenus = [];

    /// <summary>The menu the keyboard is in: the innermost flyout open, else the menu.</summary>
    private ContextMenuElement? DeepestContextMenu =>
        _contextSubmenus.Count > 0 ? _contextSubmenus[^1].Menu : _contextMenuElement;

    /// <summary>Whether a context menu is open: a video player's bar stays under one rather than
    /// fading from under the menu it opened.</summary>
    internal bool ContextMenuOpen => _contextMenuElement is not null;

    // ──── Context Menu ────

    /// <summary>Open <paramref name="target"/>'s context menu at <paramref name="pos"/>
    /// programmatically (e.g. from a left-click dropdown affordance), as if it had been
    /// right-clicked. No-op if the target (or an ancestor) has no context menu.</summary>
    public void OpenContextMenu(Element target, Point pos) => TryShowContextMenu(target, pos);

    /// <summary>
    /// Opens <paramref name="target"/>'s context menu (its own, or its nearest ancestor's) the
    /// way the Menu key does: against <see cref="Element.ContextMenuAnchor"/>, with the first
    /// item highlighted and mnemonics shown. A list opens the menu a right-click on the row of the
    /// item the keyboard is on opens (its current item, else its selected one), scrolled into view
    /// when it is off screen. False when no menu opened.
    /// </summary>
    public bool OpenContextMenu(Element target)
    {
        // A list's row first (KeyboardContextMenuRow), then up from it, as a right-click on it looks;
        // the list scrolls the row in to find it when it is off screen.
        var scroll = target as ScrollViewElement;
        float x = scroll?.ScrollOffsetX ?? 0f, y = scroll?.ScrollOffsetY ?? 0f;
        var row = target.KeyboardContextMenuRow();
        var (owner, itemsProvider) = FindContextMenuOwner(row ?? target);
        var items = owner is null || itemsProvider is null ? null : itemsProvider();
        if (items is not { Count: > 0 })
        {
            // Nothing opens: a list that scrolled to look goes back to where it was.
            if (scroll is not null && (scroll.ScrollOffsetX != x || scroll.ScrollOffsetY != y))
            {
                scroll.ScrollOffsetX = x;
                scroll.ScrollOffsetY = y;
            }
            return false;
        }
        ShowContextMenu(items, default, onClosed: null, anchor: target.ContextMenuAnchor);
        return true;
    }

    /// <summary>
    /// The keys that open the focused element's context menu when nothing handled them:
    /// Menu and Shift+F10 by default. An app with a remappable keymap sets its own; empty turns
    /// the framework's handling off. A key handler that stops the key or marks it handled keeps
    /// it for itself.
    /// </summary>
    public IReadOnlyList<KeyChord> ContextMenuKeys
    {
        get => _contextMenuKeys;
        set => _contextMenuKeys = value ?? throw new ArgumentNullException(nameof(value));
    }
    private IReadOnlyList<KeyChord> _contextMenuKeys = [new KeyChord(KeyCode.Menu), new KeyChord(KeyCode.F10, KeyModifiers.Shift)];

    private bool IsContextMenuKey(KeyDownEvent e)
    {
        var keys = _contextMenuKeys;
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Matches(e)) return true;
        return false;
    }

    /// <summary>
    /// A key pressed while a context menu is open, for its innermost level; true when the menu took
    /// it. Arrows, Home, End, PageUp, PageDown, Enter, Space, Esc, Backspace and Tab are the menu's;
    /// so is a character typed without Ctrl or Super — a mnemonic, else type-ahead — matched or not,
    /// and Alt with a character when an item has it as its mnemonic. Anything else (function keys,
    /// Ctrl and Super chords, Alt with no mnemonic) goes on, as a menu bar's F10 and Alt+letter need.
    /// </summary>
    private bool HandleMenuKey(InputEvent.KeyInput key)
    {
        var active = DeepestContextMenu!;
        int depth = _contextSubmenus.Count;
        bool chorded = (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Super)) != 0;
        bool alt = (key.Modifiers & KeyModifiers.Alt) != 0;
        long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        bool taken = true;
        switch (active.AlongLine(key.KeyCode))
        {
            case KeyCode.Up:
                active.MoveSelection(-1);
                break;
            case KeyCode.Down:
                active.MoveSelection(1);
                break;
            case KeyCode.Right:
                if (active.ItemAt(active.HoveredIndex) is { HasChildren: true })
                {
                    OnContextMenuHover(active, active.HoveredIndex);
                    if (_contextSubmenus.Count > depth) DeepestContextMenu!.MoveSelection(1);
                }
                // Nothing to open here: a menu bar moves to the next menu.
                else _contextMenuNavigate?.Invoke(1);
                break;
            case KeyCode.Left:
                if (depth > 0) CloseContextSubmenus(depth);
                else _contextMenuNavigate?.Invoke(-1);
                break;
            case KeyCode.Home:
                active.MoveToEdge(first: true);
                break;
            case KeyCode.End:
                active.MoveToEdge(first: false);
                break;
            // A page of a menu taller than the window, which scrolls; in one that fits, as Home and End.
            case KeyCode.PageUp:
                active.MovePage(-1);
                break;
            case KeyCode.PageDown:
                active.MovePage(1);
                break;
            case KeyCode.Enter or KeyCode.NumpadEnter:
                ActivateInMenu(active, depth);
                break;
            case KeyCode.Space when !chorded && !alt:
                if (active.IsTypingAhead(now))
                {
                    // A host that sends the space as text of its own (key.Text null) types it then.
                    if (key.Text is not null) TypeInMenu(active, ' ', alt: false, depth, now);
                    _previewStoppedText = key.Text;
                }
                else
                {
                    ActivateInMenu(active, depth);
                    // The space chose: its text, a host's own " " too, reaches nothing.
                    _previewStoppedText = key.Text ?? " ";
                }
                break;
            case KeyCode.Escape:
                if (depth > 0) CloseContextSubmenus(depth);
                else CloseContextMenu(MenuCloseReason.Escape);
                break;
            case KeyCode.Backspace:
                active.BackspaceTypeAhead();
                break;
            case KeyCode.Tab:
                break;
            default:
                var down = NewKeyDown(key, null);
                if (IsContextMenuKey(down)) break;
                // A key of a composition is the input method's, not a mnemonic or type-ahead.
                char typed = chorded || _composing ? '\0' : ContextMenuElement.TypedChar(down);
                if (typed == '\0' || char.IsControl(typed)) return false;
                // Text that comes on its own after the key (key.Text null: the WinForms host's
                // WM_CHAR, an input method's commit) is the menu's character: taken here, typed
                // then, once. An Alt chord brings no text, so it types from the key.
                if (key.Text is null && !alt) break;
                taken = TypeInMenu(active, typed, alt, depth, now);
                if (taken) _previewStoppedText = key.Text;
                break;
        }
        if (taken) ShowMenuMnemonics();
        return taken;
    }

    /// <summary>Enter in the menu: runs the highlighted item, or opens its submenu on its first entry.</summary>
    private void ActivateInMenu(ContextMenuElement menu, int depth)
    {
        menu.ActivateSelected();
        if (_contextSubmenus.Count > depth) DeepestContextMenu!.MoveSelection(1);
    }

    /// <summary>A character typed in the menu; false when it was not the menu's (Alt with no mnemonic).</summary>
    private bool TypeInMenu(ContextMenuElement menu, char typed, bool alt, int depth, long now)
    {
        var result = menu.HandleTypedKey(typed, alt, now);
        if (result == TypedKeyResult.NotHandled) return false;
        // A mnemonic that opened a submenu lands on its first entry, as Enter does.
        if (result == TypedKeyResult.Activated && _contextSubmenus.Count > depth)
            DeepestContextMenu!.MoveToEdge(first: true);
        return true;
    }

    /// <summary>Underlines the mnemonics in every open level: a key has been used in the menu.</summary>
    private void ShowMenuMnemonics()
    {
        if (_contextMenuElement is { } menu) menu.ShowMnemonics = true;
        for (int i = 0; i < _contextSubmenus.Count; i++) _contextSubmenus[i].Menu.ShowMnemonics = true;
    }

    /// <summary>
    /// Open a context menu of <paramref name="items"/> at <paramref name="pos"/>, for content
    /// that decides its menu itself and after the click that asked for it — a web page's
    /// engine answers a right-click a moment later, with the page's own items.
    /// </summary>
    /// <param name="items">What to show. Nothing opens for an empty list, and
    /// <paramref name="onClosed"/> still runs.</param>
    /// <param name="pos">The corner it opens from, in window coordinates: its top left one, or its top right
    /// one when the application is laid out from right to left.</param>
    /// <param name="onClosed">Runs once, when the menu has closed for any reason — an item
    /// chosen, a click outside, Escape, another menu opening — and after the chosen item's
    /// action, so an owner waiting for a choice can treat a close with none as a dismissal.</param>
    public void OpenContextMenu(IReadOnlyList<ContextMenuItem> items, Point pos, Action? onClosed = null)
    {
        if (items.Count == 0)
        {
            if (onClosed is not null) Application.InvokeOnMainThread(onClosed);
            return;
        }
        ShowContextMenu(items, pos, onClosed is null ? null : _ => onClosed());
    }

    /// <inheritdoc/>
    /// <remarks>The menu is a context menu with an owner: it is told why the menu closed, and
    /// gets ← and → when the menu has no submenu to close or open — which is how a menu bar
    /// walks from one menu to the next.</remarks>
    public void OpenMenu(IReadOnlyList<ContextMenuItem> items, Point position, MenuRequest? request = null)
    {
        if (items.Count == 0)
        {
            if (request?.Closed is { } closed) Application.InvokeOnMainThread(() => closed(MenuCloseReason.Dismissed));
            return;
        }
        ShowContextMenu(items, position, request?.Closed, direction: request?.LayoutDirection);
        _contextMenuNavigate = request?.Navigate;
        if (request?.HighlightFirst == true && _contextMenuElement is { } menu)
        {
            // Opened from the keyboard (a menu bar's Alt+letter, F10, Enter): underlined at once. On
            // the first item, whatever ShowContextMenu made current for a reader: a step from there
            // went to the second.
            menu.MoveToEdge(first: true);
            menu.ShowMnemonics = true;
        }
    }

    /// <inheritdoc/>
    public void CloseMenu() => CloseContextMenu(MenuCloseReason.Dismissed);

    private void TryShowContextMenu(Element target, Point pos)
    {
        var (owner, itemsProvider) = FindContextMenuOwner(target);
        if (owner is null || itemsProvider is null) return;

        var items = itemsProvider();
        if (items.Count == 0) return;
        ShowContextMenu(items, pos, onClosed: null);
    }

    /// <param name="items">The items.</param>
    /// <param name="pos">The corner it opens from, in window coordinates, the top one where a line starts in
    /// it; unused with <paramref name="anchor"/>.</param>
    /// <param name="onClosed">Told why the menu closed.</param>
    /// <param name="anchor">Opened from the keyboard: the box the menu goes below (above, when there
    /// is no room below), with its first item highlighted and its mnemonics shown.</param>
    /// <param name="direction">The menu's direction; null for the application's.</param>
    private void ShowContextMenu(IReadOnlyList<ContextMenuItem> items, Point pos, Action<MenuCloseReason>? onClosed, Rect? anchor = null,
        LayoutDirection? direction = null)
    {
        // Close any existing context menu first
        CloseContextMenu(MenuCloseReason.Replaced);
        _contextMenuClosed = onClosed;

        var theme = Application.Theme;
        var menuElement = new ContextMenuElement(items, theme.ContextMenu, () => CloseContextMenu(MenuCloseReason.Chosen), theme);
        menuElement.HoverChanged = index => OnContextMenuHover(menuElement, index);
        if (anchor is not null)
        {
            menuElement.MoveToEdge(first: true);
            menuElement.ShowMnemonics = true;
        }
        // With a reader on, a menu opened by the pointer or a reader's click holds the reader's
        // focus from the start (UpdateA11yMenuFocus), on its checked item, else its first. Opened with
        // nothing current, the focus went to the menu itself (TalkBack on Aperture's genre and
        // quality chips, a Galaxy S25); a long press's menu went there too before this.
        else if (Core.Accessibility.AccessibilityClients.Active) menuElement.MoveToChoice();
        _contextMenuElement = menuElement;
        bool rtl = (direction ?? Application.LayoutDirection) == LayoutDirection.Rtl;
        if (anchor is { } under) pos = new Point(rtl ? under.Right : under.X, under.Bottom);
        _contextMenuOverlay = Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = menuElement,
            X = pos.X,
            Y = pos.Y,
            Direction = direction,
            FromItsStart = true,
            DismissOnOutsideClick = true,
            FocusBefore = _focusManager.FocusedElement,
            TabFromBefore = _focusManager.TabFrom,
        });
        if (anchor is not { } a) return;

        // Laid out by Show: below the corner of the anchor a line starts at, above it when there is no
        // room below, and in from the window's edges.
        float w = menuElement.Layout.Width, h = menuElement.Layout.Height;
        float vw = PlatformWindow.LayoutWidth, vh = PlatformWindow.LayoutHeight;
        float x = Math.Clamp(rtl ? a.Right - w : a.X, 0, Math.Max(0, vw - w));
        float y = a.Bottom;
        if (y + h > vh) y = a.Y - h >= 0 ? a.Y - h : Math.Max(0, vh - h);
        UpdateOverlayPosition(_contextMenuOverlay, x, y);
    }

    /// <summary>The menu at <paramref name="level"/>: 0 the menu, 1 its open flyout, 2 that one's, and
    /// so on; null past the innermost open.</summary>
    private ContextMenuElement? ContextMenuAt(int level) =>
        level == 0 ? _contextMenuElement
        : level <= _contextSubmenus.Count ? _contextSubmenus[level - 1].Menu
        : null;

    /// <summary>The level of <paramref name="menu"/> (see <see cref="ContextMenuAt"/>), or -1 for a menu
    /// that is not open.</summary>
    private int ContextMenuLevel(ContextMenuElement menu)
    {
        if (ReferenceEquals(menu, _contextMenuElement)) return 0;
        for (int i = 0; i < _contextSubmenus.Count; i++)
            if (ReferenceEquals(_contextSubmenus[i].Menu, menu)) return i + 1;
        return -1;
    }

    /// <summary>Hover moved to an item of a menu at any level: open its flyout when it has children
    /// (beside the item), closing the flyouts deeper than its menu; close them when it has none.</summary>
    private void OnContextMenuHover(ContextMenuElement menu, int index)
    {
        int level = ContextMenuLevel(menu);
        if (level < 0) return;

        var item = menu.ItemAt(index);
        if (item is not { HasChildren: true })
        {
            CloseContextSubmenus(level + 1);
            return;
        }
        if (menu.PinnedIndex == index) return;   // this item's flyout is already open

        CloseContextSubmenus(level + 1);
        var theme = Application.Theme;
        var sub = new ContextMenuElement(item.Children!, theme.ContextMenu, () => CloseContextMenu(MenuCloseReason.Chosen), theme);
        sub.HoverChanged = i => OnContextMenuHover(sub, i);
        PinContextMenuItem(menu, index);

        var parent = level == 0 ? _contextMenuOverlay : _contextSubmenus[level - 1].Overlay;
        float parentX = 0, parentY = 0;
        foreach (var o in _overlays)
            if (o.Id == parent.Id) { parentX = o.X; parentY = o.Y; break; }
        // Slight overlap keeps the pointer inside a menu while crossing over; the first child row
        // lines up with the parent item. It opens at the side a line ends on; with no room there, on
        // the parent's other side (FlipEdge), as a deep menu near the window's edge does, rather than
        // over the parent.
        bool rtl = menu.IsRightToLeft;
        float right = parentX + menu.Layout.Width - 4, left = parentX + 4;
        var flyout = Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = sub,
            X = rtl ? left : right,
            Y = parentY + menu.ItemTop(index) - theme.ContextMenu.Padding.Top,
            FlipEdge = rtl ? right : left,
            FromItsStart = true,
            Direction = menu.ResolvedInherited.LayoutDirection,
            DismissOnOutsideClick = true,
            IsHitTestable = true,
            FocusBefore = _focusManager.FocusedElement,
            TabFromBefore = _focusManager.TabFrom,
        });
        _contextSubmenus.Add((flyout, sub));
    }

    /// <summary>Closes the flyouts at <paramref name="fromLevel"/> and deeper (1 is the menu's own
    /// flyout; see <see cref="ContextMenuAt"/>), innermost first, and unpins the item of the menu
    /// above them whose flyout that was.</summary>
    private void CloseContextSubmenus(int fromLevel)
    {
        if (fromLevel < 1 || fromLevel > _contextSubmenus.Count) return;
        for (int i = _contextSubmenus.Count - 1; i >= fromLevel - 1; i--)
        {
            CloseOverlay(_contextSubmenus[i].Overlay);
            _contextSubmenus.RemoveAt(i);
        }
        if (ContextMenuAt(fromLevel - 1) is { } parent) PinContextMenuItem(parent, -1);
    }

    /// <summary>Pins the entry of <paramref name="menu"/> whose flyout is open (-1: none). The entry's
    /// expanded state is its, so the menu's part of the accessibility tree is built again, in the frame
    /// the flyout's part comes or goes in (<see cref="TryRebuildOverlays"/>). It was told only because
    /// every flyout's opening and closing built the whole tree.</summary>
    private void PinContextMenuItem(ContextMenuElement menu, int index)
    {
        if (menu.PinnedIndex == index) return;
        menu.PinnedIndex = index;
        if (OverlayHolding(menu) is not { } entry) return;
        entry.A11yStale = true;
        _a11yOverlayRefreshPending = true;
    }

    private void CloseContextMenu(MenuCloseReason reason = MenuCloseReason.Dismissed)
    {
        CloseContextSubmenus(1);
        if (_contextMenuOverlay.IsValid)
        {
            CloseOverlay(_contextMenuOverlay);
            _contextMenuOverlay = default;
        }
        _contextMenuElement = null;
        _contextMenuNavigate = null;
        NotifyContextMenuClosed(reason);
    }

    /// <summary>
    /// Tells the owner of the menu that just closed. Posted, not called: a chosen item closes
    /// the menu first and runs its action after, and the owner must see the action before the
    /// close, or it would take every choice for a dismissal.
    /// </summary>
    private void NotifyContextMenuClosed(MenuCloseReason reason)
    {
        var closed = _contextMenuClosed;
        _contextMenuClosed = null;
        if (closed is not null) Application.InvokeOnMainThread(() => closed(reason));
    }

    private static (Element? owner, Func<IReadOnlyList<ContextMenuItem>>? itemsProvider) FindContextMenuOwner(Element? element)
    {
        var current = element?.NearestEnabled;
        while (current is not null)
        {
            if (current.ContextMenuItems is not null)
                return (current, current.ContextMenuItems);
            current = current.Parent;
        }
        return (null, null);
    }
}
