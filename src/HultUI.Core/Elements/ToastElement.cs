using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>What a toast is reporting; draws a coloured bar at the pill's leading edge and a mark
/// beside the message.</summary>
public enum ToastSeverity : byte
{
    /// <summary>A plain notice, no bar and no mark.</summary>
    None,
    Success,
    Warning,
    Error,
}

/// <summary>
/// The pill a transient notice is shown in: a message, an optional severity bar and mark, and
/// an optional action verb at the end. Built by <see cref="Builders.ToastHost"/>; the
/// host owns the timing and the fade, the element owns the look.
/// </summary>
/// <remarks>
/// <para>A box with real text children rather than a self-drawn pill, so the message is
/// a <see cref="TextElement"/> like any other — findable by text, selectable, and
/// inspectable. The element manages those children itself; a rebuild patches the
/// message and verb onto them rather than reconciling them.</para>
///
/// <para>It is an alert named by its message, which is announced
/// (<see cref="Element.Announce"/>) as the toast appears. With an action it holds two
/// buttons, the verb and a close button, both in the Tab order. The whole pill used to be the
/// button, which no key reached. Without an action a click anywhere on it closes it.</para>
///
/// <para>In a window too narrow for the message beside the buttons (its longest word, or all of it in
/// a few lines) the buttons go under it, and in one too low as well it has fewer lines. Its name says
/// all of it.</para>
/// </remarks>
public class ToastElement : BoxElement
{
    private readonly BoxElement _accent = new();
    private readonly ToastMarkElement _mark = new() { Role = AccessibilityRole.Image };
    private readonly TextElement _text = TextElement.New("");
    private readonly ButtonElement _action = ButtonElement.New("", ButtonVariant.Ghost);
    private readonly ButtonElement _close = ButtonElement.New("×", ButtonVariant.Ghost);
    /// <summary>What had the focus before one of the toast's buttons took it.</summary>
    private Element? _focusBefore;
    private Action? _onClose;
    private string _message = "";
    private string? _actionLabel;
    private ToastSeverity _severity;

    private Color _actionColor = new(79, 70, 229);
    private Color _success = new(34, 197, 94);
    private Color _warning = new(245, 158, 11);
    private Color _error = new(220, 38, 38);
    private Color _pill = Color.White;
    private float _markSize = 14f;
    private float _accentWidth = 3f;
    private float _accentGap = 10f;
    private float _actionGap = 12f;
    private float _fontSize = 12.5f;

    /// <summary>The most lines the message wraps to; a longer one ends in an ellipsis.</summary>
    private const int MessageLines = 4;
    /// <summary>The width its parts need side by side, once they had less: the buttons are under the
    /// message then. 0: they are beside it.</summary>
    private float _rowNeeds;
    /// <summary>The width the app gave it, while it has all there is.</summary>
    private Dimension _ownWidth;
    /// <summary>The least a button of the toast is high, and the close button's width.</summary>
    private const float ButtonSize = 24f;
    /// <summary>The verb's padding at its sides, taken off <see cref="ToastTheme.ActionGap"/>, which
    /// is from text to text.</summary>
    private const float ActionPadding = 6f;

    public string Message
    {
        get => _message;
        set { if (_message == value) return; _message = value; _text.Content = value; Describe(); PutInRow(); }
    }

    /// <summary>The label of the button that acts, if the toast offers one.</summary>
    public string? ActionLabel
    {
        get => _actionLabel;
        set { if (_actionLabel == value) return; _actionLabel = value; _action.Label = value ?? ""; Arrange(); }
    }

    /// <summary>Runs when the action button is chosen.</summary>
    public Action? OnAction { get; set; }

    /// <summary>Runs when the user closes the toast: with its close button or Escape in it when it
    /// has an action, with a click on it when it has none. Null: it has no close button.</summary>
    public Action? OnClose
    {
        get => _onClose;
        set
        {
            bool had = _onClose is not null;
            _onClose = value;
            if (had != value is not null) Arrange();
        }
    }

    /// <summary>Whether the pointer is on the toast or the focus is in it: it does not time out then.</summary>
    internal bool IsHeld => IsHosted && (IsHovered || HasFocusInside);

    /// <summary>Runs when <see cref="IsHeld"/> may have changed.</summary>
    internal Action? HeldChanged { get; set; }

    private bool HasFocusInside => _action.IsFocused || _close.IsFocused;

    /// <summary>Runs after a frame in which the focus or the toast has moved: it may lie over the control that
    /// has the focus.</summary>
    internal Action? MayCoverFocus { get; set; }
    private FocusManager? _focusHeard;
    private readonly Action _lookAfterFrame, _look;
    private bool _willLook;


    /// <summary>Once the next frame is laid out: a focus that Tab moved scrolls into view in it.</summary>
    private void LookAfterFrame()
    {
        if (_willLook || MayCoverFocus is null || OverlayHost is not { } host) return;
        _willLook = true;
        host.RequestPostFrameCallback(_look);
    }

    public ToastSeverity Severity
    {
        get => _severity;
        set { if (_severity == value) return; _severity = value; SetWords(); Arrange(); }
    }

    internal override bool ManagesOwnChildren => true;

    public ToastElement()
    {
        _lookAfterFrame = LookAfterFrame;
        _look = () => { _willLook = false; if (IsHosted) MayCoverFocus?.Invoke(); };
        Flex.Direction = FlexDirection.Row;
        Flex.AlignItems = AlignItems.Center;
        _accent.Flex.AlignSelf = AlignSelf.Stretch;
        _accent.Flex.FlexShrink = 0;
        _mark.Flex.FlexShrink = 0;
        // The message wraps where the window is too narrow for it (a phone), up to a few lines,
        // rather than one line cut off at the window's edge; the verb stays whole beside it.
        _text.MaxLines = MessageLines;
        _text.Overflow = TextOverflow.Ellipsis;
        ((TextElement)_action.Children[0]).MaxLines = 1;
        _action.Flex.FlexShrink = 0;
        _close.Flex.FlexShrink = 0;
        Role = AccessibilityRole.Alert;
        // Its own, whatever cursor the app's root hands down.
        Inherited.Cursor = CursorType.Default;
        Describe();
        SetWords();
        Arrange();
        _action.OnOwn<ClickEvent>(evt =>
        {
            evt.StopPropagation = true;
            OnAction?.Invoke();
        });
        _close.OnOwn<ClickEvent>(evt =>
        {
            evt.StopPropagation = true;
            _onClose?.Invoke();
        });
        OnOwn<ClickEvent>(evt =>
        {
            // With an action only its buttons act: a click beside them is no answer.
            if (_onClose is null || _actionLabel is not null) return;
            evt.StopPropagation = true;
            _onClose();
        });
        OnOwn<KeyDownEvent>(evt =>
        {
            if (evt.Key != KeyCode.Escape || evt.Modifiers != KeyModifiers.None || _onClose is null) return;
            evt.Handled = true;
            evt.StopPropagation = true;
            _onClose();
        });
        OnOwn<LayoutChangedEvent>(_ =>
        {
            FitWindow();
            // Not as it is mounted: the tree it comes into may not know its focus manager yet.
            if (_focusHeard is null && FocusManager is { } focus)
            {
                _focusHeard = focus;
                focus.FocusMoved += _lookAfterFrame;
            }
            LookAfterFrame();
        });
        OnOwn<PointerEnterEvent>(_ => HeldChanged?.Invoke());
        OnOwn<PointerLeaveEvent>(_ => HeldChanged?.Invoke());
        foreach (var button in (ReadOnlySpan<ButtonElement>)[_action, _close])
        {
            button.OnOwn<FocusEvent>(evt =>
            {
                if (evt.Previous != _action && evt.Previous != _close) _focusBefore = evt.Previous;
                HeldChanged?.Invoke();
            });
            button.OnOwn<BlurEvent>(_ =>
            {
                // Gone elsewhere, not to the other button: nothing to give back, and nothing to keep.
                if (FocusManager?.FocusedElement is var now && now != _action && now != _close) _focusBefore = null;
                HeldChanged?.Invoke();
            });
        }
    }

    /// <summary>The toast is going: a focus in it returns to what had it before, so the keyboard goes
    /// on from there rather than from the window's start.</summary>
    internal void GiveBackFocus()
    {
        if (!HasFocusInside || _focusBefore is not { } before) return;
        _focusBefore = null;
        if (OverlayHost?.IsInTree(before) == true) before.Focus();
    }

    public static ToastElement New(string message, ToastSeverity severity = ToastSeverity.None,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new ToastElement { Message = message, Severity = severity }.WithOrigin(file, line);

    private void Describe()
    {
        AccessibleName = _message;
    }

    /// <summary>The words that are the framework's: the mark's name and the closing button's.</summary>
    private void SetWords()
    {
        var s = HultUIStrings.Current;
        _close.AccessibleName = s.Close;
        _mark.AccessibleName = _severity switch
        {
            ToastSeverity.Success => s.ToastSuccess,
            ToastSeverity.Warning => s.ToastWarning,
            ToastSeverity.Error => s.ToastError,
            _ => null,
        };
    }

    internal override void OnStringsChanged() => SetWords();

    private Color? AccentColor => _severity switch
    {
        ToastSeverity.Success => _success,
        ToastSeverity.Warning => _warning,
        ToastSeverity.Error => _error,
        _ => null,
    };

    // Which children are in the row, in order: [bar] [mark] message [verb] [close]. Spacing is on the
    // children themselves, since the gap differs on the two sides of the message.
    private void Arrange()
    {
        StyleParts();
        var children = new List<Element>(5);
        if (AccentColor is not null)
        {
            children.Add(_accent);
            if (_markSize > 0) children.Add(_mark);
        }
        children.Add(_text);
        if (_actionLabel is not null)
        {
            children.Add(_action);
            if (_onClose is not null) children.Add(_close);
        }
        // The same parts with other words (one question after another) stay where they are, and the
        // focus with them.
        if (!children.SequenceEqual(Children)) ReplaceChildren([.. children]);
        PutInRow();
    }

    /// <summary>Its box or the window's changed: the buttons under the message where they do not fit
    /// beside it, and fewer lines where the toast would start over the window's top.</summary>
    private void FitWindow()
    {
        if (Parent is not { } parent) return;
        // Not its own box's: that is as wide as its parts, whatever the room is.
        float room = parent.Layout.ContentBox.Width - Box.Margin.Horizontal - Box.Padding.Horizontal - Box.BorderWidth.Horizontal;
        float line = TextMeasure.Measure("Ag", _text.ResolvedInherited).Height;
        if (_rowNeeds > 0f && room >= _rowNeeds)
        {
            PutInRow();
            return;
        }
        if (_actionLabel is not null && _rowNeeds == 0f)
        {
            float needs = Layout.ContentBox.Width;
            // Or the message goes on past the lines it has.
            bool cut = _text.Layout.Height > (MessageLines - 0.5f) * line
                && TextMeasure.MeasureWrapped(_message, _text.ResolvedInherited, _text.Layout.Width).Height > (MessageLines + 0.5f) * line;
            if (needs > room + 0.5f || cut)
            {
                _rowNeeds = Math.Max(needs, room + 1f);
                Flex.Wrap = FlexWrap.Wrap;
                Flex.JustifyContent = JustifyContent.FlexEnd;
                // All the width there is, so that it hears of more.
                _ownWidth = Box.Width;
                Box.Width = Dimension.Percent(100);
                MarkLayoutDirty();
                return;
            }
        }
        if (_rowNeeds > 0f)
        {
            // What is left of the first row beside the bar and the mark.
            float before = 0f;
            foreach (var part in Children)
            {
                if (part == _text) break;
                before += part.Layout.Width + part.BoxRead.Margin.Horizontal;
            }
            var width = Dimension.Px(Math.Max(1f, room - before));
            if (_text.Box.Width != width)
            {
                _text.Box.Width = width;
                _text.MarkLayoutDirty();
                return;
            }
        }
        int lines = _text.MaxLines ?? MessageLines;
        float over = Layout.AbsoluteBorderBox.Y;
        if (line <= 0f) return;
        int now = over < 0f ? Math.Max(1, (int)MathF.Round(_text.Layout.Height / line) - (int)MathF.Ceiling(-over / line))
            : lines < MessageLines && over >= line ? Math.Min(MessageLines, lines + (int)(over / line))
            : lines;
        if (now == lines) return;
        _text.MaxLines = now;
        _text.MarkLayoutDirty();
    }

    /// <summary>All its parts in one row again, as it is until it is laid out in less room than that
    /// takes.</summary>
    private void PutInRow()
    {
        if (_rowNeeds == 0f && _text.MaxLines == MessageLines) return;
        // A rebuild has written the app's own over it already.
        if (_rowNeeds > 0f && Box.Width == Dimension.Percent(100)) Box.Width = _ownWidth;
        _rowNeeds = 0f;
        Flex.Wrap = FlexWrap.NoWrap;
        Flex.JustifyContent = JustifyContent.FlexStart;
        _text.Box.Width = Dimension.Auto;
        _text.MaxLines = MessageLines;
        _text.MarkLayoutDirty();
        MarkLayoutDirty();
    }

    // The bar's, the mark's and the verb's look; which of them are in the row is Arrange's.
    private void StyleParts()
    {
        if (AccentColor is { } accent)
        {
            _accent.Box.Width = Dimension.Px(_accentWidth);
            _accent.CornerRadius(_accentWidth / 2);
            _accent.Background(accent);
            _accent.Box.Margin = new Thickness(0, _accentGap, 0, 0);
            _mark.Set(_severity, _markSize, accent, _pill);
            _mark.Box.Margin = new Thickness(0, _accentGap, 0, 0);
        }
        if (_actionLabel is not null)
        {
            _action.Box.Margin = new Thickness(0, 0, 0, Math.Max(0f, _actionGap - ActionPadding));
            _close.Box.Margin = new Thickness(0, 0, 0, ActionPadding / 2);
            var look = (_actionColor, _textColor, _fontSize);
            if (_action.Style is null || look != _buttonLook)
            {
                _buttonLook = look;
                _action.Style = new ButtonStyle
                {
                    Text = _actionColor, FontSize = _fontSize, FontWeight = FontWeight.SemiBold,
                    Padding = new Thickness(2, ActionPadding), BorderWidth = new Thickness(0), MinHeight = ButtonSize,
                };
                _close.Style = new ButtonStyle
                {
                    Text = _textColor, FontSize = _fontSize + 2f, FontWeight = FontWeight.Regular,
                    Padding = new Thickness(0), BorderWidth = new Thickness(0), Size = ButtonSize,
                };
            }
        }
    }
    private Color _textColor;
    private (Color, Color, float) _buttonLook;

    protected internal override void ApplyTheme(Theme theme)
    {
        var t = theme.Toast;
        var border = new Thickness(t.BorderWidth);
        // What the row is laid out with: its border and padding, the bar's width and gap, the
        // verb's gap (the text sizes go through the style pass). A theme that keeps them (a
        // light/dark switch) lays nothing out; and which parts are in the row is not the theme's
        // to change, so the row is not put together again either, which also told the
        // accessibility tree that its children had changed.
        bool resized = BoxRead.BorderWidth != border || BoxRead.Padding != t.Padding
            || t.AccentWidth != _accentWidth || t.AccentGap != _accentGap || t.ActionGap != _actionGap;
        bool marked = _markSize > 0;
        var fill = t.Background ?? theme.Surface;
        this.Background(fill);
        // What the colours that say something have to stand out from: a pill of the app's own colour
        // is none of the grounds the theme made them readable on.
        _pill = ColorContrast.Over(fill, theme.Background);
        this.BorderColor(t.Border ?? theme.Border);
        Box.BorderWidth = border;
        this.CornerRadius(t.CornerRadius);
        Box.Padding = t.Padding;
        _text.Inherited.FontSize = t.FontSize;
        _text.Inherited.TextColor = _textColor = t.TextColor ?? theme.TextColor;
        _fontSize = t.FontSize;
        _actionColor = t.ActionColor ?? ColorContrast.Readable(theme.LinkColor, ColorContrast.Text, _pill);
        _success = t.Success ?? ColorContrast.Readable(new Color(34, 197, 94), ColorContrast.Graphic, _pill);    // green-500
        _warning = t.Warning ?? ColorContrast.Readable(new Color(245, 158, 11), ColorContrast.Graphic, _pill);   // amber-500
        _error = t.Error ?? ColorContrast.Readable(theme.ErrorColor, ColorContrast.Graphic, _pill);
        _accentWidth = t.AccentWidth;
        _accentGap = t.AccentGap;
        _actionGap = t.ActionGap;
        _markSize = t.MarkSize;
        if (marked != _markSize > 0) Arrange();
        else StyleParts();
        // The children resolve after this element in the same style pass, but only if
        // they are flagged; their inherited style was just written.
        _accent.MarkStyleDirty();
        _text.MarkStyleDirty();
        _action.MarkStyleDirty();
        _close.MarkStyleDirty();
        // The bar's width and the gaps are read from the parts' styles as the row lays them out.
        if (resized) MarkLayoutDirty();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not ToastElement t) return;
        PutInRow();
        bool replaced = _message != t._message;
        OnAction = t.OnAction;
        OnClose = t._onClose;
        HeldChanged = t.HeldChanged;
        MayCoverFocus = t.MayCoverFocus;
        Message = t._message;
        ActionLabel = t._actionLabel;
        Severity = t._severity;
        if (replaced && IsHosted) AnnounceMessage();
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        AnnounceMessage();
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        if (_focusHeard is not null) _focusHeard.FocusMoved -= _lookAfterFrame;
        _focusHeard = null;
        _focusBefore = null;
        // Gone from under the pointer, which never left it.
        if (IsHovered) HeldChanged?.Invoke();
    }

    /// <summary>A toast appears where the user is not looking, and a reader would not find it in
    /// the second or two it is up: it is spoken, an error at once, anything else when the reader
    /// is done with what it is saying.</summary>
    private void AnnounceMessage()
    {
        // The verb too: it is what tells a reader's user that there is something to answer.
        if (_message.Length > 0)
            Announce(_actionLabel is null ? _message : $"{_message}, {_actionLabel}", _severity == ToastSeverity.Error ? AnnouncementPoliteness.Assertive : AnnouncementPoliteness.Polite);
    }
}
