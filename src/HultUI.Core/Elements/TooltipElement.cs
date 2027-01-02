using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>A tooltip: its text in the theme's box, wrapped at the window's width less a margin, and cut
/// with an ellipsis where the window has no room for all its lines. Nothing scrolls it, since the
/// pointer goes through it; what it says is in the owner's accessible description in full.</summary>
internal sealed class TooltipElement : BoxElement, IFitsWindow
{
    private readonly TextElement _text;
    private Size _room;

    /// <summary>What the tip is about, when Escape is its own while the keyboard is in it: what is wrong in a
    /// cell being edited, where Escape ends the edit and the tip goes with it. Null for a tip that Escape
    /// closes before anything else hears the key.</summary>
    public Element? LeavesEscapeTo { get; init; }

    public TooltipElement(string text, TooltipTheme theme)
    {
        BackgroundColor = theme.Background;
        CornerRadius = new CornerRadius(theme.CornerRadius);
        Box.Padding = theme.Padding;
        BorderColor = theme.BorderColor ?? Color.Transparent;
        Box.BorderWidth = new Thickness(theme.BorderColor is null ? 0f : theme.BorderWidth);
        _text = TextElement.New(text);
        _text.Inherited.FontSize = theme.FontSize;
        _text.Inherited.TextColor = theme.TextColor;
        AddChild(_text);
    }

    void IFitsWindow.FitTo(PopupFit fit)
    {
        _room = fit.Room;
        _text.MaxLines = null;
        fit.Hold(this, _room.Width, float.PositiveInfinity);
    }

    bool IFitsWindow.Refit(PopupFit fit, int pass)
    {
        switch (pass)
        {
            case 0 when Layout.Height > fit.Window.Height:
                // One line, to learn how tall a line is.
                _text.Overflow = TextOverflow.Ellipsis;
                _text.MaxLines = 1;
                return true;
            case 1:
                float inside = _room.Height - (Layout.Height - _text.Layout.Height);
                _text.MaxLines = Math.Max(1, (int)(inside / Math.Max(1f, _text.Layout.Height)));
                return true;
            default:
                return false;
        }
    }
}
