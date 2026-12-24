using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A <see cref="ComboBoxElement"/>'s open list: a card in the context menu's colours holding a
/// virtual list of the rows, the highlighted one its selection, so a reader sees the selected
/// item. Nothing in it takes the focus: a press in it leaves the field focused.
/// </summary>
/// <remarks>With no room for it on either side of the field it is cut to the larger of the two and
/// scrolls, so the field being typed in stays in sight; to three rows at least, over the field then.</remarks>
internal sealed class ComboListElement : BoxElement, IFitsWindow
{
    /// <summary>A row: its place in the list, its label (shown through the field's atomic runs)
    /// and a muted detail at its end. A value, so a row whose label changes is made again.</summary>
    internal readonly record struct Row(int Index, string Label, string? Detail);

    private readonly ComboBoxElement _owner;
    private readonly ContextMenuTheme _theme;
    private readonly VirtualListElement<Row> _list;
    private readonly float _itemHeight;
    private Row[] _rows = [];
    private float _wholeHeight, _wholeWidth;
    /// <summary>The room beside the field when it was last laid out, and whether the list was cut to
    /// it.</summary>
    private float _room;
    private bool _cut, _revealAgain;

    public ComboListElement(ComboBoxElement owner, ContextMenuTheme theme, Theme? palette = null)
    {
        _owner = owner;
        _theme = theme;
        Exit = Motion.Popup;
        BackgroundColor = theme.Background;
        BorderColor = theme.BorderColor;
        CornerRadius = new CornerRadius(theme.CornerRadius);
        Box.BorderWidth = new Thickness(theme.BorderWidth);
        Box.Padding = theme.Padding;

        var style = owner.ResolvedInherited with { FontSize = theme.FontSize };
        _itemHeight = TextMeasure.Measure("Ag", style).Height + theme.ItemPadding.Top + theme.ItemPadding.Bottom;

        _list = new VirtualListElement<Row>
        {
            // A combo box's list, as a reader expects one: a List of ListItems.
            Role = AccessibilityRole.List,
            IsFocusable = false,
            ItemHeight = _itemHeight,
            ItemTemplate = BuildRow,
            AccessibleLabel = row => _owner.ShownFor(row.Label).Shown,
            SelectionHighlight = new RowHighlight(theme.HoverBackground, new CornerRadius(theme.CornerRadius),
                theme.Ring(palette), theme.FocusRingWidth),
        };
        AddChild(_list);
    }

    /// <summary>Shows <paramref name="rows"/>, <paramref name="width"/> wide (the field's width: a
    /// longer label ends in an ellipsis) and at most <paramref name="maxRows"/> rows tall.</summary>
    public void SetRows(IReadOnlyList<(string Label, string? Detail)> rows, float width, int maxRows)
    {
        var made = new Row[rows.Count];
        for (int i = 0; i < made.Length; i++) made[i] = new Row(i, rows[i].Label, rows[i].Detail);
        _rows = made;
        _list.Items = made;
        _wholeHeight = Math.Min(made.Length, Math.Max(1, maxRows)) * _itemHeight;
        _wholeWidth = Math.Max(width, 1f);
        _list.Box.Height = Dimension.Px(_wholeHeight);
        Box.Width = Dimension.Px(_wholeWidth);
        _cut = false;
    }

    void IFitsWindow.FitTo(PopupFit fit)
    {
        fit.Hold(this, _wholeWidth > fit.Window.Width ? fit.Room.Width : float.PositiveInfinity, float.PositiveInfinity);
        float frame = Box.Padding.Vertical + Box.BorderWidth.Vertical;
        _room = _owner.RoomForList(fit.Window.Height);
        float most = Math.Max(_room, Math.Min(3 * _itemHeight + frame, fit.Room.Height)) - frame;
        _cut = _wholeHeight > most;
        var height = Dimension.Px(Math.Max(_itemHeight, Math.Min(_wholeHeight, most)));
        if (_list.Box.Height == height) return;
        _list.Box.Height = height;
        _list.MarkLayoutDirty();
        _revealAgain = true;
    }

    bool IFitsWindow.Refit(PopupFit fit, int pass)
    {
        if (_revealAgain && _list.SelectedIndex >= 0) _list.ScrollRangeIntoView(_list.SelectedIndex * _itemHeight, _itemHeight);
        _revealAgain = false;
        return false;
    }

    /// <summary>Told every frame it is open how much room there is beside the field now: another
    /// amount than it was cut to has it laid out again.</summary>
    internal void RoomIsNow(float room)
    {
        if (room != _room && (_cut || _wholeHeight + Box.Padding.Vertical + Box.BorderWidth.Vertical > room)) MarkLayoutDirty();
    }

    /// <summary>Highlights row <paramref name="index"/> and scrolls it into view.</summary>
    public void SetHighlight(int index)
    {
        _list.SelectedIndex = index;
        _list.ScrollRangeIntoView(index * _itemHeight, _itemHeight);
    }

    /// <summary>Row <paramref name="index"/>'s label as the field shows it.</summary>
    public string LabelAt(int index) => _owner.ShownFor(_rows[index].Label).Shown;

    /// <summary>The list, for the tests.</summary>
    internal VirtualListElement<Row> List => _list;

    /// <summary>A row's height, for the tests.</summary>
    internal float ItemHeight => _itemHeight;

    private Element BuildRow(Row row)
    {
        var (shown, spans) = _owner.ShownFor(row.Label);
        var label = Text.New(shown).FontSize(_theme.FontSize).TextColor(_theme.TextColor)
            .Spans(spans).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexGrow(1).FlexShrink(1);
        var element = Builders.Flex.Row(gap: _theme.ShortcutGap).AlignItems(AlignItems.Center)
            .Padding(_theme.ItemPadding).Height(_itemHeight);
        element.AddChild(label);
        if (row.Detail is { } detail)
            element.AddChild(Text.New(detail).FontSize(_theme.ShortcutFontSize).TextColor(_theme.ShortcutTextColor)
                .MaxLines(1).FlexShrink(0));
        int index = row.Index;
        element.OnPointerEnter(_ => _owner.HighlightFromPointer(index));
        // The press is the row's own; its click takes it, so letting go elsewhere takes nothing.
        element.OnPointerDown(e => e.StopPropagation |= e.Button == 0);
        element.OnClick(_ => _owner.AcceptFromPointer(index));
        return element;
    }
}
