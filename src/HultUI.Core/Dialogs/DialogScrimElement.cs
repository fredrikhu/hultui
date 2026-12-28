using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Dialogs;

/// <summary>
/// What is round a dialog's panel, over the whole window, and what fits the panel into a window too
/// small for it (docs/ELEMENTS.md, "Popups in a small window"):
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The panel is at most the window less a margin. A list or a scroll view in it shrinks to that,
/// with the buttons under it in view.</item>
/// <item>One with nothing in it to shrink keeps its height, and this scrolls it.</item>
/// <item>A panel put some way down (<see cref="DialogOptions.TopOffset"/>, a command palette) moves up
/// before it shrinks. It stays there while the window keeps its size, so a palette whose list gets
/// shorter with each letter typed does not move under the typing.</item>
/// </list>
/// </remarks>
internal sealed class DialogScrimElement : PopupScrollElement, IFitsWindow
{
    private readonly float? _topOffset;
    private Size _window = new(-1f, -1f);
    private float _top;
    /// <summary>The distance down before a pass with the panel at the top, which asks how tall it is
    /// with all the room there is; negative between such passes.</summary>
    private float _topBefore = -1f;
    private Size _room;

    public DialogScrimElement(float? topOffset)
    {
        _topOffset = topOffset;
        Exit = Motion.Popup;
        Box.Width = Dimension.Percent(100);
        Box.Height = Dimension.Percent(100);
        Flex.JustifyContent = topOffset is null ? JustifyContent.Center : JustifyContent.FlexStart;
        Flex.AlignItems = AlignItems.Center;
        if (topOffset is { } top) Box.Padding = new Thickness(top, 0, 0, 0);
    }

    /// <summary>It leaves in parts, as it comes (<see cref="Dialog"/>'s fade in): the scrim in a fainter colour
    /// and the panel as a group of its own size. One group would be the size of the window.</summary>
    internal override void ShowAt(float level)
    {
        _level = level;
        if (Children.Count > 0) Children[0].ShowAt(level);
        MarkPaintDirty();
    }
    private float _level = 1f;

    public override void Render(IRenderContext ctx)
    {
        if (_level >= 1f) base.Render(ctx);
        else if (BackgroundColor.A > 0)
            ctx.DrawRect(Layout.AbsoluteBorderBox, BackgroundColor with { A = (byte)MathF.Round(BackgroundColor.A * _level) });
    }

    void IFitsWindow.FitTo(PopupFit fit)
    {
        if (Children.Count == 0) return;
        if (_window != fit.Window)
        {
            _window = fit.Window;
            _top = _topOffset ?? 0f;
        }
        _topBefore = -1f;
        HoldPanel(fit);
    }

    bool IFitsWindow.Refit(PopupFit fit, int pass)
    {
        if (Children.Count == 0) return false;
        var panel = Children[0];
        if ((Scrolls || panel.Layout.Width >= _room.Width - 0.5f) && fit.NarrowWideParts(panel)) return true;

        if (_topBefore >= 0f)
        {
            // As far down as it goes with the height it has at the top.
            float top = Math.Clamp(fit.Window.Height - fit.Clear.Bottom - panel.Layout.Height, _top, _topBefore);
            _topBefore = -1f;
            if (top > _top)
            {
                _top = top;
                HoldPanel(fit);
                return true;
            }
        }
        else if (!ScrollsWhole && _top > fit.Clear.Top && panel.Layout.Height >= _room.Height - 0.5f)
        {
            _topBefore = _top;
            _top = fit.Clear.Top;
            HoldPanel(fit);
            return true;
        }

        if (ScrollsWhole || !IsSqueezed(panel, _room.Height)) return false;
        ScrollsWhole = true;
        SetPadding(new Thickness(_topOffset is null ? fit.Clear.Top : _top, 0, fit.Clear.Bottom, 0));
        fit.HoldThrough(panel, new Size(_room.Width, float.PositiveInfinity), keepShares: true);
        return true;
    }

    /// <summary>Holds the panel to its room. Centred, it keeps the wider of the two margins at both
    /// ends, so it is clear of a phone's bars where it is as large as it gets.</summary>
    private void HoldPanel(PopupFit fit)
    {
        ScrollsWhole = false;
        SetPadding(new Thickness(_topOffset is null ? 0f : _top, 0, 0, 0));
        float ends = _topOffset is null
            ? 2f * Math.Max(fit.Clear.Top, fit.Clear.Bottom)
            : _top + fit.Clear.Bottom;
        _room = new Size(
            Math.Max(0f, fit.Window.Width - 2f * Math.Max(fit.Clear.Left, fit.Clear.Right)),
            Math.Max(0f, fit.Window.Height - ends));
        if (PopupFit.Inner(Children[0]) is MessagePanelElement message) message.SetTight(_room.Width < 240f || _room.Height < 180f);
        // A panel that is a share of the window (a sheet over all of it on a phone) stays one.
        fit.HoldThrough(Children[0], _room, keepShares: true);
    }

    private void SetPadding(Thickness padding)
    {
        if (Box.Padding == padding) return;
        Box.Padding = padding;
        MarkLayoutDirty();
    }
}
