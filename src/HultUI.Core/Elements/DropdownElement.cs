using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A single-select dropdown: a focusable control showing the current choice, opening a
/// list in an overlay anchored beneath itself. The list is the context-menu machinery,
/// so it looks and navigates like every other popup in the app.
///
/// <para><b>Keyboard.</b> Focus stays on the control while the list is open (the W3C
/// combobox pattern), so every key is handled here rather than in the window's key pump:
/// Enter, Space, Down or Alt+Down open; Up/Down move; Home/End jump; PageUp/PageDown go a
/// page; a typed character jumps to the first item starting with what was typed; Enter or
/// Space commit; Escape closes without changing the selection.</para>
///
/// <para><b>Sizing.</b> The control measures to its widest item so it does not resize
/// when the selection changes; the open list is at least as wide as the control. A list
/// that fits the window is as tall as its items. One taller than the window is as tall as
/// the room above or below the control, whichever is more, and scrolls, to the selection as
/// it opens and to each item a key moves to; it ran past the window's edge. A dropdown is
/// still for choosing among a screenful of options: a few hundred deserve a searchable
/// picker (a combo box).</para>
/// </summary>
public class DropdownElement : Element
{
    private const string CheckMark = "✓"; // ✓

    private IReadOnlyList<string> _items = [];
    private int _selectedIndex = -1;
    private bool _focused;
    private bool _open;
    private OverlayHandle _popupHandle;
    private ContextMenuElement? _popup;
    // The host the list is open in, and where it was last put: kept for a list whose control left
    // the tree, which closes it after the frame (PlacePopup).
    private IOverlayHost? _popupHost;
    private Point _popupAt;
    private bool _closingDetached;

    // Set when the host dismissed the popup because of a press on the control itself:
    // that press's own PointerDown arrives right after the dismissal and must read as
    // "close" (which already happened), not "open again". A press elsewhere clears it
    // through Blur, so it cannot swallow a later, legitimate open. A dismissal with no press
    // (the window was deactivated, a frame press, DismissPopups) is cleared after the next frame.
    private bool _suppressOpenFromDismiss;
    // A finger's press, kept for its tap: the list opens at the tap, so a scroll that starts on the
    // dropdown leaves it shut (SOFT-KEYBOARD.md §15).
    private bool _tapToggles;

    private Color _background = Color.White;
    private Color _borderColor = new(226, 232, 240);
    private float _borderWidth = 1f;
    private float _focusBorderWidth = 1.5f;
    private Color _textColor = new(15, 23, 42);
    private Color _placeholderColor = new(148, 163, 184);
    private Color _chevronColor = new(100, 116, 139);
    private Color _focusRingColor = new(59, 130, 246, 180);
    private float _cornerRadius = 6f;
    private Thickness _padding = new(6, 10);
    private float _fontSize = 13f;
    private float _minWidth = 120f;
    private float _chevronGap = 8f;
    private float _popupGap = 2f;
    private ChevronShape _chevronShape = ChevronShape.Triangle;
    private float _chevronStroke = 1f;

    /// <summary>The options, in display order. Setting a new list clamps the selection
    /// and closes an open list, whose rows would otherwise be stale.</summary>
    public IReadOnlyList<string> Items
    {
        get => _items;
        set
        {
            if (ReferenceEquals(_items, value)) return;
            _items = value ?? [];
            if (_selectedIndex >= _items.Count) SelectedIndex = _items.Count - 1;
            if (_open) ClosePopup();
            MarkLayoutDirty();
        }
    }

    /// <summary>Index into <see cref="Items"/>, or -1 for no selection (the control
    /// shows <see cref="Placeholder"/>). Setting it does not raise
    /// <see cref="OnSelectionChanged"/> — that is reserved for the user's choice.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = Math.Max(-1, Math.Min(value, _items.Count - 1));
            if (_selectedIndex == clamped) return;
            _selectedIndex = clamped;
            MarkPaintDirty();
            // The node is made again: the choice is its value, and its name too when the app gave
            // none (AccessibilityTreeBuilder.ResolveName). Writing the choice into AccessibleName
            // replaced the name an app gave, "Group of computer X" read as "b".
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
        }
    }

    /// <summary>The selected option's text, or null when nothing is selected.</summary>
    public string? SelectedItem =>
        _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    /// <summary>Shown (in the placeholder colour) while nothing is selected.</summary>
    public string Placeholder { get => _placeholder ?? HultUIStrings.Current.DropdownPlaceholder; set => _placeholder = value; }
    private string? _placeholder;

    internal override string? DefaultAccessibleName => SelectedItem ?? Placeholder;

    /// <summary>Runs when the user commits a different option — not when
    /// <see cref="SelectedIndex"/> is set from code, and not when the same option is
    /// picked again.</summary>
    public Action<int>? OnSelectionChanged { get; set; }

    /// <summary>True while the list is open.</summary>
    public bool IsOpen => _open;

    public DropdownElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = false;   // draws its own
        Role = AccessibilityRole.ComboBox;
        AccessibleExpanded = false;
        Inherited.Cursor = CursorType.Pointer;

        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<ClickEvent>(OnTap);
        OnOwn<FocusEvent>(_ => { _focused = true; MarkPaintDirty(); });
        OnOwn<BlurEvent>(_ =>
        {
            _focused = false;
            _suppressOpenFromDismiss = false;
            ClosePopup();
            MarkPaintDirty();
        });
        OnOwn<KeyDownEvent>(OnKeyDown);
    }

    public static DropdownElement New(IReadOnlyList<string> items, int selectedIndex = -1,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var dd = new DropdownElement { Items = items };
        dd.SelectedIndex = selectedIndex;
        return (DropdownElement)dd.WithOrigin(file, line);
    }

    /// <summary>Fluent registration of <see cref="OnSelectionChanged"/>.</summary>
    public DropdownElement Changed(Action<int> handler)
    {
        OnSelectionChanged = handler;
        return this;
    }

    /// <summary>
    /// This dropdown's own look, laid over the theme's — see <see cref="DropdownStyle"/>.
    /// Compared by reference, so hand the same instance each build.
    /// </summary>
    public DropdownStyle? Style
    {
        get => _style;
        set
        {
            if (ReferenceEquals(_style, value)) return;
            _style = value;
            MarkStyleDirty();
        }
    }
    private DropdownStyle? _style;

    protected internal override void ApplyTheme(Theme theme)
    {
        var dt = theme.Dropdown.Resolve(_style);
        _background = dt.Background;
        _borderColor = dt.BorderColor;
        _borderWidth = dt.BorderWidth;
        _focusBorderWidth = dt.FocusBorderWidth;
        _textColor = dt.TextColor;
        _placeholderColor = dt.PlaceholderTextColor;
        _chevronColor = dt.ChevronColor;
        _cornerRadius = dt.CornerRadius;
        _padding = dt.Padding;
        _fontSize = dt.FontSize;
        _minWidth = dt.MinWidth;
        _chevronGap = dt.ChevronGap;
        _popupGap = dt.PopupGap;
        _chevronShape = dt.ChevronShape;
        _chevronStroke = dt.ChevronStrokeWidth;
        _focusRingColor = theme.FocusRing;
    }

    // ──── Open / close ────

    /// <summary>Opens or closes the list as Enter and Escape do: what UIA's ExpandCollapse
    /// pattern does to a dropdown, and TalkBack's double tap.</summary>
    /// <remarks>Opening takes the focus, as Enter has it: the open list then holds the reader's
    /// focus with its chosen item current, as an open menu's does (the window's
    /// UpdateA11yMenuFocus, through <see cref="OpenList"/>). Opened without it, TalkBack's next
    /// swipe went on past the dropdown to what follows it on the page, the list being an overlay at
    /// the tree's end (a Galaxy S25, plan 20).</remarks>
    internal void SetOpenFromAssistiveTool(bool open)
    {
        if (open)
        {
            if (!IsFocused) Focus();
            OpenPopup();
        }
        else ClosePopup();
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.Button != 0) return;
        _tapToggles = false;
        if (_suppressOpenFromDismiss)
        {
            // This press closed the popup via the host's outside-click dismissal,
            // which runs before the press is dispatched to us.
            _suppressOpenFromDismiss = false;
            return;
        }
        if (evt.PointerType == PointerType.Touch)
        {
            _tapToggles = true;
            return;
        }
        Toggle();
    }

    private void OnTap(ClickEvent evt)
    {
        if (evt.PointerType != PointerType.Touch || !_tapToggles) return;
        _tapToggles = false;
        Toggle();
    }

    private void Toggle()
    {
        if (_open) ClosePopup();
        else OpenPopup();
    }

    private void OpenPopup()
    {
        if (_open || OverlayHost is null || _items.Count == 0) return;

        var menuTheme = OverlayHost.ActiveTheme?.ContextMenu ?? new ContextMenuTheme();
        var rows = new ContextMenuItem[_items.Count];
        for (int i = 0; i < _items.Count; i++)
        {
            int index = i;
            rows[i] = new ContextMenuItem
            {
                Label = _items[i],
                Glyph = i == _selectedIndex ? CheckMark : null,
                Action = () => Commit(index),
            };
        }

        var popup = new ContextMenuElement(rows, menuTheme, ClosePopup, OverlayHost.ActiveTheme)
        {
            // A combo box's list, as a reader expects one: a List of ListItems, not a menu.
            Role = AccessibilityRole.List,
        };
        // At least as wide as the control, so the open list reads as its extension.
        popup.Box.MinWidth = Dimension.Px(Layout.Width);
        // A list taller than the window is as tall as the room above or below the control, so it
        // leaves the control in sight, and scrolls; one that fits is as it was.
        popup.RoomFor = RoomBeside;
        popup.SetHoveredIndex(_selectedIndex);

        // Anchored: the host asks where the list goes every frame it is open, so it follows the
        // control when the window changes size or the page under it scrolls. It stayed where it
        // opened, a window's resize away from its control.
        _popupHost = OverlayHost;
        _closingDetached = false;
        // Set first: the host places the list as it shows it, and a list cut to the room beside
        // the control is placed by its own rule (PlacePopup).
        _popup = popup;
        _popupHandle = OverlayHost.ShowAnchoredOverlay(popup, this, PlacePopup,
            dismissOnOutsideClick: true, onDismissed: OnPopupDismissed);
        _open = true;
        AccessibleExpanded = true;
        MarkPaintDirty();
    }

    /// <summary>The open list, while it is open.</summary>
    internal ContextMenuElement? OpenList => _open ? _popup : null;

    /// <summary>Asked by the host every frame the list is open: under the control, where it opened
    /// (<see cref="PopupPlace.Under"/>).</summary>
    private Point PlacePopup(Size size, Size window)
    {
        if (!IsHosted)
        {
            // The control went with a rebuild. Closing here would change the window's overlays
            // while it is drawing them, so it waits for the frame to finish, as a combo box's does.
            if (!_closingDetached && _popupHost is { } host)
            {
                _closingDetached = true;
                host.RequestPostFrameCallback(ClosePopup);
            }
            return _popupAt;
        }
        // The window box, not the layout box: an overlay is placed in window coordinates, and
        // inside a scrolled page — or inside a popover — the two differ.
        var box = WindowBorderBox;
        if (_popup is { } popup && !float.IsPositiveInfinity(popup.LimitUsed))
        {
            // Cut to the room beside the control: the room is another now that the control moved
            // (the page scrolled), so the list is laid out again, in this frame, for it.
            if (popup.LimitUsed != PopupPlace.Room(box, window.Height, _popupGap)) popup.MarkLayoutDirty();
            return _popupAt = PopupPlace.Beside(box, size, window, _popupGap, IsRightToLeft);
        }
        return _popupAt = PopupPlace.Under(box, size, window, _popupGap, IsRightToLeft);
    }

    /// <summary>The room for a list taller than the window (<see cref="ContextMenuElement.RoomFor"/>):
    /// above or below the control, whichever is more.</summary>
    private float RoomBeside(float windowHeight) =>
        IsHosted ? PopupPlace.Room(WindowBorderBox, windowHeight, _popupGap) : windowHeight;

    private void ClosePopup()
    {
        _closingDetached = false;
        if (!_open) return;
        var handle = _popupHandle;
        _popupHandle = default;
        _popup = null;
        _open = false;
        AccessibleExpanded = false;
        (_popupHost ?? OverlayHost)?.CloseOverlay(handle);
        _popupHost = null;
        MarkPaintDirty();
    }

    private void OnPopupDismissed()
    {
        // The host already removed the overlay; only the bookkeeping is left.
        _popupHandle = default;
        _popup = null;
        _popupHost = null;
        _open = false;
        AccessibleExpanded = false;
        _suppressOpenFromDismiss = true;
        // Only the press that dismissed it is swallowed, and that press arrives before the next
        // frame; a dismissal with no press (the window was deactivated) must not eat a later click.
        OverlayHost?.RequestPostFrameCallback(() => _suppressOpenFromDismiss = false);
        MarkPaintDirty();
    }

    private void Commit(int index)
    {
        if (index != _selectedIndex)
        {
            SelectedIndex = index;
            OnSelectionChanged?.Invoke(index);
        }
        // The popup closes itself (via closeMenu) before running this action.
        _open = false;
    }

    // ──── Keyboard ────

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (!_focused) return;

        // On a D-pad (ArrowKeysMoveFocus) Down passes a closed dropdown, as every arrow does, and Enter
        // opens it; an open list keeps all four, so a stray Left or Right does not leave it mid-choice.
        // docs/design/DPAD-FOCUS.md §4.
        bool dpad = FocusManager is { ArrowKeysMoveFocus: true };
        if (!_open)
        {
            bool opens = evt.Key is KeyCode.Enter or KeyCode.Space || (evt.Key is KeyCode.Down && !dpad);
            if (opens)
            {
                OpenPopup();
                evt.StopPropagation = true;
            }
            return;
        }

        if (dpad && evt.Key is KeyCode.Left or KeyCode.Right)
        {
            evt.StopPropagation = true;
            return;
        }

        switch (evt.Key)
        {
            case KeyCode.Up:
                _popup!.MoveSelection(-1);
                break;
            case KeyCode.Down:
                _popup!.MoveSelection(1);
                break;
            case KeyCode.Home:
                _popup!.SetHoveredIndex(-1);
                _popup.MoveSelection(1);
                break;
            case KeyCode.End:
                _popup!.SetHoveredIndex(_items.Count);
                _popup.MoveSelection(-1);
                break;
            case KeyCode.PageUp:
                _popup!.MovePage(-1);
                break;
            case KeyCode.PageDown:
                _popup!.MovePage(1);
                break;
            case KeyCode.Space when _popup!.IsTypingAhead(Environment.TickCount64):
                // Part of the text typed ahead (an item named in two words), as in a menu.
                _popup.HandleTypedKey(' ', alt: false, Environment.TickCount64);
                break;
            case KeyCode.Enter:
            case KeyCode.Space:
                // Commit the hovered row; with nothing hovered there is nothing to
                // commit, so the list just closes.
                if (!_popup!.ActivateSelected())
                    ClosePopup();
                break;
            case KeyCode.Escape:
                ClosePopup();
                break;
            case KeyCode.Backspace:
                _popup!.BackspaceTypeAhead();
                break;
            default:
                // A character jumps to the first item starting with what was typed, as in a menu: a
                // list of a few hundred is not walked a row at a time. A chord's key goes on.
                if (TypedAhead(evt)) break;
                return;   // unhandled keys keep bubbling
        }
        evt.StopPropagation = true;
    }

    /// <summary>Type-ahead in the open list: true when the key typed a character it took.</summary>
    private bool TypedAhead(KeyDownEvent evt)
    {
        bool chorded = (evt.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0
            && evt.Text is not { Length: > 0 };   // AltGr's character comes as Ctrl+Alt, with its text
        if (chorded) return false;
        char typed = ContextMenuElement.TypedChar(evt);
        if (typed == '\0' || char.IsControl(typed)) return false;
        _popup!.HandleTypedKey(typed, alt: false, Environment.TickCount64);
        return true;
    }

    // ──── Measure / render ────

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        var style = ResolvedInherited with { FontSize = _fontSize };

        // Widest of every option and the placeholder, so the control keeps its size
        // as the selection changes instead of reflowing its row.
        float maxText = ctx.MeasureText(Placeholder, style, float.MaxValue, 1).Width;
        // The row height still comes off the glyph even when the chevron is drawn: the control's
        // height should not change with the shape of its drop mark.
        float lineHeight = ctx.MeasureText(ChevronPainter.Glyph, style, float.MaxValue, 1).Height;
        foreach (var item in _items)
        {
            var size = ctx.MeasureText(item, style, float.MaxValue, 1);
            maxText = Math.Max(maxText, size.Width);
            lineHeight = Math.Max(lineHeight, size.Height);
        }
        float chevronWidth = ChevronPainter.Width(_chevronShape, _fontSize, ctx, style);

        float width = Math.Max(_minWidth,
            _padding.Left + maxText + _chevronGap + chevronWidth + _padding.Right);
        return new Size(width, _padding.Top + lineHeight + _padding.Bottom);
    }

    // The selection (or the placeholder), in the control's font, below its own top padding
    // from the top of the border box — where Render draws it.
    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx) =>
        _padding.Top + ctx.MeasureFirstBaseline(SelectedItem ?? Placeholder,
            ResolvedInherited with { FontSize = _fontSize }, float.PositiveInfinity, 1, TextOverflow.Ellipsis);

    /// <summary>Unbounded: laid out shorter than it measures, it draws its text past the box.</summary>
    public override Rect? PaintBounds(IRenderContext ctx) => null;

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        var radius = new CornerRadius(_cornerRadius);

        ctx.DrawRoundedRect(box, radius, _background,
            _focused ? _focusRingColor : _borderColor,
            new Thickness(_focused ? _focusBorderWidth : _borderWidth));

        var style = ResolvedInherited with
        {
            FontSize = _fontSize,
            TextColor = SelectedItem is null ? _placeholderColor : _textColor,
        };
        var chevronStyle = style with { TextColor = _chevronColor };

        float chevronWidth = ChevronPainter.Width(_chevronShape, _fontSize, ctx, chevronStyle);
        float textRight = box.Right - _padding.Right - chevronWidth - _chevronGap;

        var textRect = FromStart(box, new Rect(
            box.X + _padding.Left,
            box.Y + _padding.Top,
            Math.Max(0, textRight - (box.X + _padding.Left)),
            box.Height - _padding.Top - _padding.Bottom));
        ctx.DrawText(SelectedItem ?? Placeholder, textRect, style, TextOverflow.Ellipsis, 1);

        var chevronArea = FromStart(box, new Rect(
            box.Right - _padding.Right - chevronWidth, box.Y, chevronWidth, box.Height));
        ChevronPainter.Draw(ctx, _chevronShape, chevronArea, _chevronColor, _chevronStroke,
            chevronStyle, _fontSize);
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is DropdownElement dd)
        {
            _placeholder = dd._placeholder;
            Style = dd.Style;
            OnSelectionChanged = dd.OnSelectionChanged;
            Items = dd._items;          // closes an open, now-stale popup itself
            SelectedIndex = dd._selectedIndex;
        }
    }
}
