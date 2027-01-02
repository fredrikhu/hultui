using System.Runtime.CompilerServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>One choice of a <see cref="SegmentedElement"/>, when it is more than a label.</summary>
public sealed class SegmentItem
{
    /// <summary>What it says, and what a screen reader calls it. With <see cref="IconOnly"/> it is not
    /// drawn, but still read, and shown as the tooltip.</summary>
    public required string Label { get; init; }

    /// <summary>A picture before the label, made for the colour the label is drawn in: the chosen segment's
    /// and the others' differ. As <see cref="ContextMenuItem.Icon"/>.</summary>
    public Func<Color, IImageSource?>? Icon { get; init; }

    /// <summary>Shows the <see cref="Icon"/> without the label.</summary>
    public bool IconOnly { get; init; }

    /// <summary>It cannot be chosen: dimmed, and passed by the arrow keys.</summary>
    public bool IsDisabled { get; init; }

    public string? Tooltip { get; init; }

    /// <summary>What a screen reader calls it instead of <see cref="Label"/>.</summary>
    public string? AccessibleName { get; init; }
}

/// <summary>
/// A segmented switch: two to about five choices side by side in one strip, one of them chosen. The choice
/// shows at once and takes one press, where a <see cref="DropdownElement"/> hides the others until it is
/// opened. For choices that show different pages, use <see cref="TabsElement"/>; for ones that can hold at the
/// same time, a row of <see cref="ToggleButtonElement"/>s.
/// </summary>
/// <remarks>
/// <para><b>Keyboard.</b> It is one Tab stop, at the chosen segment. The arrow keys choose the next or the
/// previous one and go round at the ends, Home and End the first and the last. On a D-pad Left and Right
/// choose and stop at the ends, where the focus goes on out of it.</para>
/// <para><b>Sizing.</b> Each segment is as wide as what it says. In a strip that is given more width they
/// share the rest, and in one that is given less the labels end in an ellipsis.</para>
/// <para><b>Screen readers</b> meet a group of radio buttons. Give the group a name, by
/// <see cref="Element.AccessibleName"/> or a <see cref="FieldElement"/>: "Diff view".</para>
/// </remarks>
public sealed class SegmentedElement : BoxElement
{
    private const KeyModifiers Chord = KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super;

    private IReadOnlyList<SegmentItem> _items = [];
    private int _selectedIndex = -1;
    private SegmentedStyle? _style;

    // The look in use, and the theme's it was made from. Null until the first style pass, which makes the
    // segments too: a build's copy, which is only patched from, has none.
    private SegmentedTheme? _look, _lookOf;

    public SegmentedElement()
    {
        Role = AccessibilityRole.Group;
        Flex.Direction = FlexDirection.Row;
        Flex.FlexShrink = 0;   // in a row of controls it keeps its size, as a button does
    }

    [OverloadResolutionPriority(1)]   // as the builder's
    public static SegmentedElement New(IReadOnlyList<SegmentItem> items, int selectedIndex = -1,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var element = new SegmentedElement { Items = items };
        element.SelectedIndex = selectedIndex;
        return element.WithOrigin(file, line);
    }

    public static SegmentedElement New(IReadOnlyList<string> labels, int selectedIndex = -1,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var items = new SegmentItem[labels.Count];
        for (int i = 0; i < items.Length; i++) items[i] = new SegmentItem { Label = labels[i] };
        return New(items, selectedIndex, file, line);
    }

    /// <summary>The choices, in order. A new list with fewer keeps the choice within it.</summary>
    public IReadOnlyList<SegmentItem> Items
    {
        get => _items;
        set
        {
            if (ReferenceEquals(_items, value)) return;
            _items = value ?? [];
            if (_selectedIndex >= _items.Count) _selectedIndex = _items.Count - 1;
            ShowSegments();
        }
    }

    /// <summary>Which of <see cref="Items"/> is chosen, or -1 for none yet. Setting it from code does not
    /// raise <see cref="OnSelectionChanged"/>.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = Math.Max(-1, Math.Min(value, _items.Count - 1));
            if (_selectedIndex == clamped) return;
            _selectedIndex = clamped;
            ShowSegments();
        }
    }

    /// <summary>Runs when the user chooses another segment, with its index.</summary>
    public Action<int>? OnSelectionChanged { get; set; }

    /// <summary>Fluent registration of <see cref="OnSelectionChanged"/>.</summary>
    public SegmentedElement Changed(Action<int> handler)
    {
        OnSelectionChanged = handler;
        return this;
    }

    /// <summary>This one's own look, laid over the theme's (<see cref="SegmentedTheme"/>). Compared by
    /// reference, so hand the same instance each build.</summary>
    public SegmentedStyle? Style
    {
        get => _style;
        set
        {
            if (ReferenceEquals(_style, value)) return;
            _style = value;
            _lookOf = null;
            MarkStyleDirty();
        }
    }

    // ──── Choosing ────

    private void Choose(int index, bool byKey)
    {
        bool changed = index != _selectedIndex;
        SelectedIndex = index;
        // The segment the focus is on is the chosen one. A press has put it there already.
        if (byKey) Children[index].Focus();
        if (changed) OnSelectionChanged?.Invoke(index);
    }

    /// <summary>The next segment that can be chosen after <paramref name="from"/>, in steps of
    /// <paramref name="by"/>; -1 for none before the end.</summary>
    private int Next(int from, int by, bool round)
    {
        int count = _items.Count;
        for (int i = from + by, looked = 0; looked < count; i += by, looked++)
        {
            if (i < 0 || i >= count)
            {
                if (!round) return -1;
                i = (i + count) % count;
            }
            if (!_items[i].IsDisabled) return i;
        }
        return -1;
    }

    private void OnSegmentKey(Segment on, KeyDownEvent e)
    {
        if ((e.Modifiers & Chord) != 0) return;
        bool dpad = FocusManager is { ArrowKeysMoveFocus: true };
        if (dpad && e.Key is KeyCode.Up or KeyCode.Down) return;   // out of it, as from a slider
        int to = e.Key switch
        {
            KeyCode.Left or KeyCode.Up => Next(on.Index, -1, round: !dpad),
            KeyCode.Right or KeyCode.Down => Next(on.Index, 1, round: !dpad),
            KeyCode.Home => Next(-1, 1, round: false),
            KeyCode.End => Next(_items.Count, -1, round: false),
            KeyCode.Space => on.Index,
            // Enter chooses where nothing is chosen, and else is the dialog's.
            KeyCode.Enter or KeyCode.NumpadEnter when on.Index != _selectedIndex => on.Index,
            _ => -1,
        };
        if (to < 0) return;
        e.Handled = true;
        Choose(to, byKey: true);
    }

    /// <summary>Where Tab stops: the chosen segment, or the first that can be chosen.</summary>
    private int Stop() => _selectedIndex >= 0 && !_items[_selectedIndex].IsDisabled ? _selectedIndex : Next(-1, 1, round: false);

    internal override Element? LabelTakesFocus => _look is not null && Stop() is var at and >= 0 ? Children[at] : null;

    // ──── The look and the segments ────

    protected internal override void ApplyTheme(Theme theme)
    {
        if (_look is null || !ReferenceEquals(_lookOf, theme.Segmented))
        {
            _look = theme.Segmented.Resolve(_style);
            _lookOf = theme.Segmented;
        }
        if (StyleStrip(_look)) MarkLayoutDirty();
        ShowSegments();
    }

    /// <returns>Whether a size changed.</returns>
    private bool StyleStrip(SegmentedTheme look)
    {
        BackgroundColor = look.Background;
        BorderColor = look.BorderColor;
        CornerRadius = new CornerRadius(look.CornerRadius);
        var border = new Thickness(look.BorderWidth);
        if (BoxRead.Padding == look.Padding && BoxRead.BorderWidth == border && FlexRead.ColumnGap == look.Gap) return false;
        Box.Padding = look.Padding;
        Box.BorderWidth = border;
        Flex.ColumnGap = look.Gap;
        return true;
    }

    /// <summary>A segment for each item, as it is now.</summary>
    private void ShowSegments()
    {
        if (_look is not { } look) return;
        bool keyboardLeft = false;
        while (Children.Count > _items.Count)
        {
            keyboardLeft |= Children[^1].IsFocused;
            RemoveChild(Children[^1]);
        }
        while (Children.Count < _items.Count) AddChild(new Segment(this));
        int stop = Stop();
        for (int i = 0; i < _items.Count; i++) ((Segment)Children[i]).Show(i, _items[i], i == _selectedIndex, i == stop, look);
        // The segment that had the keyboard went: it stays in the switch.
        if (keyboardLeft && stop >= 0) Children[stop].Focus();
    }

    internal override bool ManagesOwnChildren => true;

    // Its sizes are put on the build's copy before they are compared (PatchFrom), and the segments mark
    // their own.
    private protected override bool PatchMarksOwnLayout => true;

    internal override void PatchFrom(Element source)
    {
        if (source is not SegmentedElement s || ReferenceEquals(s, this))
        {
            base.PatchFrom(source);
            return;
        }
        if (_look is { } look && ReferenceEquals(_style, s._style)) s.StyleStrip(look);
        base.PatchFrom(source);
        Style = s._style;
        OnSelectionChanged = s.OnSelectionChanged;
        _items = s._items;
        _selectedIndex = s._selectedIndex;
        ShowSegments();
    }

    /// <summary>One segment: a radio button to a screen reader.</summary>
    private sealed class Segment : BoxElement
    {
        private readonly SegmentedElement _owner;
        private TextElement? _label;
        private ImageElement? _icon;
        private bool _chosen;

        public int Index { get; private set; }

        public Segment(SegmentedElement owner)
        {
            _owner = owner;
            Role = AccessibilityRole.RadioButton;
            IsFocusable = true;
            ShowsFocusVisual = true;
            ExtendsHitArea = true;
            Inherited.Cursor = CursorType.Pointer;
            Flex.Direction = FlexDirection.Row;
            Flex.AlignItems = AlignItems.Center;
            Flex.JustifyContent = JustifyContent.Center;
            Flex.ColumnGap = 5f;
            Flex.FlexGrow = 1;
            Box.MinWidth = 0f;
            AddHoverStyle(static e => ((Segment)e).Lit());
            AddTransition(TransitionProperty.Background, 0.12f, Easing.EaseOutCubic);
            OnOwn<ClickEvent>(static e => ((Segment)e.CurrentTarget).Clicked());
            OnOwn<KeyDownEvent>(static e => ((Segment)e.CurrentTarget).Pressed(e));
        }

        private void Clicked() => _owner.Choose(Index, byKey: false);

        private void Pressed(KeyDownEvent e) => _owner.OnSegmentKey(this, e);

        private void Lit()
        {
            if (!_chosen && _owner._look is { } look) BackgroundColor = look.HoverBackground;
        }

        public void Show(int index, SegmentItem item, bool chosen, bool stop, SegmentedTheme look)
        {
            Index = index;
            _chosen = chosen;
            TabIndex = stop ? 0 : -1;
            IsEnabled = !item.IsDisabled;
            AccessibleSelected = chosen;
            AccessibleName = item.AccessibleName ?? item.Label;
            TooltipText = item.Tooltip ?? (item.IconOnly ? item.Label : null);

            var color = chosen ? look.SelectedTextColor : look.TextColor;
            ShowIcon(item.Icon?.Invoke(color), look.IconSize);
            ShowLabel(item.IconOnly ? null : item.Label, color, look);

            var border = new Thickness(look.SelectedBorderWidth);
            if (BoxRead.Padding != look.SegmentPadding || BoxRead.BorderWidth != border)
            {
                Box.Padding = look.SegmentPadding;
                Box.BorderWidth = border;
                MarkLayoutDirty();
            }
            CornerRadius = new CornerRadius(look.SegmentCornerRadius);
            BackgroundColor = chosen ? look.SelectedBackground : Color.Transparent;
            BorderColor = chosen ? look.SelectedBorderColor : Color.Transparent;
            // That is the look at rest now, with the pointer's over it where the pointer is.
            RefreshInteractionAfterPatch();
        }

        // Both are left out of the tree readers see: the segment has the label as its name, as a radio
        // button that draws its own does.
        private void ShowIcon(IImageSource? source, float size)
        {
            if (source is null)
            {
                if (_icon is not null) RemoveChild(_icon);
                _icon = null;
                return;
            }
            if (_icon is null)
            {
                _icon = new ImageElement { AccessibilityHidden = true };
                _icon.Flex.FlexShrink = 0;
                InsertChild(0, _icon);
            }
            _icon.Source = source;
            var side = Dimension.Px(size);
            if (_icon.BoxRead.Width == side) return;
            _icon.Box.Width = _icon.Box.Height = side;
            _icon.MarkLayoutDirty();
        }

        private void ShowLabel(string? text, Color color, SegmentedTheme look)
        {
            if (text is null)
            {
                if (_label is not null) RemoveChild(_label);
                _label = null;
                return;
            }
            if (_label is null)
            {
                _label = new TextElement { AccessibilityHidden = true, MaxLines = 1, Overflow = TextOverflow.Ellipsis };
                _label.Box.MinWidth = 0f;
                AddChild(_label);
            }
            _label.Content = text;
            var now = _label.InheritedRead;
            if (now.TextColor == color && now.FontSize == look.FontSize && now.FontWeight == look.FontWeight) return;
            _label.Inherited.TextColor = color;
            _label.Inherited.FontSize = look.FontSize;
            _label.Inherited.FontWeight = look.FontWeight;
            _label.MarkStyleDirty();
        }
    }
}
