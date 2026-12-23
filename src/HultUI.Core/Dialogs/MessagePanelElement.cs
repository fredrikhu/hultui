using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Dialogs;

/// <summary>
/// The panel of a dialog that says something and asks for an answer (<see cref="Dialog.Confirm"/>,
/// <see cref="Dialog.Alert"/>, a web page's own dialogs): its text over a row of buttons.
/// </summary>
/// <remarks>In a window with no room for all of it the text scrolls, by the keys too while the focus is
/// on a button, and the buttons stay in view. They go on more rows than one where the window is
/// narrower than they are. With no room for two lines of text over them the whole panel scrolls
/// (<see cref="DialogScrimElement"/>).</remarks>
internal sealed class MessagePanelElement : BoxElement
{
    /// <summary>Beside the text, in the panel's padding, where its scrollbar runs.</summary>
    private const float BarRoom = 12f;

    private readonly BoxElement _body;
    private readonly PopupScrollElement _text = new();

    public MessagePanelElement(Theme theme, float width, Element[] lines, Element[] buttons)
    {
        Box.Width = Dimension.Px(width);
        CornerRadius = new CornerRadius(12f);
        this.Background(theme.Surface).BorderColor(theme.Border).BorderWidth(1f)
            .BoxShadow(0, 18, 48, new Color(0, 0, 0, 90));

        _text.Box.Margin = new Thickness(0, -BarRoom, 0, 0);
        _text.Box.Padding = new Thickness(0, BarRoom, 0, 0);
        _text.ReplaceChildren(lines);

        var actions = Builders.Flex.Row(gap: 8).JustifyContent(JustifyContent.FlexEnd).AlignItems(AlignItems.Center).FlexShrink(0);
        actions.Flex.Wrap = FlexWrap.Wrap;
        actions.ReplaceChildren(buttons);

        // Two lines at least, on a box round the text: the least height of the scroll view itself is
        // not one that what is round it knows of when it shrinks.
        _body = Builders.Flex.Column().Children(BoxElement.New().MinHeight(Dimension.Px(40)).Children(_text), actions);
        AddChild(_body);
        SetTight(false);
    }

    /// <summary>Half the space round and between its parts, for a window with no room to spare.</summary>
    public void SetTight(bool tight)
    {
        var padding = tight ? new Thickness(10, 12, 10, 12) : new Thickness(20, 24, 20, 24);
        if (Box.Padding == padding) return;
        Box.Padding = padding;
        _body.Flex.Gap = _text.Flex.Gap = tight ? 8f : 16f;
        MarkLayoutDirty();
        _body.MarkLayoutDirty();
        _text.MarkLayoutDirty();
    }
}
