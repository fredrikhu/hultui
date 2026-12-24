using HultUI.Core.Animation;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// What a <see cref="DatePickerElement"/> opens: its calendar, in a frame that scrolls it when the
/// window is lower than a month. The days are narrower first when the window is narrow. The day the
/// keyboard is on stays in view.
/// </summary>
internal sealed class CalendarPopupElement : PopupScrollElement, IFitsWindow
{
    private readonly CalendarElement _calendar;
    private CalendarTheme _theme = new();
    private Size _view;

    public CalendarPopupElement(CalendarElement calendar)
    {
        _calendar = calendar;
        Exit = Motion.Popup;
        calendar.InPopup = true;
        calendar.FocusedDateMoved = RevealDay;
        // A month has one height: nothing in it to shrink.
        ScrollsWhole = true;
        AddChild(calendar);
    }

    /// <summary>A month that fits the window, if only just, is shown whole.</summary>
    void IFitsWindow.FitTo(PopupFit fit)
    {
        var whole = _calendar.WholeSize;
        fit.Hold(this, whole.Width <= fit.Window.Width ? fit.Window.Width : fit.Room.Width,
            whole.Height <= fit.Window.Height ? fit.Window.Height : fit.Room.Height);
    }

    bool IFitsWindow.Refit(PopupFit fit, int pass) => false;

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        _theme = theme.Get<CalendarTheme>();
    }

    /// <summary>The frame, which stays while the month goes by in it.</summary>
    public override void Render(IRenderContext ctx)
    {
        ctx.DrawRoundedRect(Layout.AbsoluteBorderBox, new CornerRadius(_theme.CornerRadius), _theme.Background,
            _theme.BorderColor, new Thickness(_theme.BorderWidth));
        base.Render(ctx);
    }

    internal override Rect? ContentClip => base.ContentClip is { } box
        ? new Rect(box.X + _theme.BorderWidth, box.Y + _theme.BorderWidth,
            Math.Max(0f, box.Width - 2 * _theme.BorderWidth), Math.Max(0f, box.Height - 2 * _theme.BorderWidth))
        : null;

    internal override void UpdateScrollExtent()
    {
        base.UpdateScrollExtent();
        // Opened, or the window changed size: the day is in view from the first frame.
        var view = new Size(Layout.AbsoluteContentBox.Width, Layout.AbsoluteContentBox.Height);
        if (view == _view) return;
        _view = view;
        RevealDay();
    }

    /// <summary>Scrolls to the day the keyboard is on: with the month's name and its arrows above the
    /// first week, and the edge of the month below the last, where the window has room for them.</summary>
    private void RevealDay()
    {
        if (!Scrolls) return;
        var cell = _calendar.CellBox(_calendar.FocusedDate);
        float top = cell.Y, bottom = cell.Bottom;
        if (_calendar.IsInFirstWeek(_calendar.FocusedDate)) top = 0f;
        else if (_calendar.IsInLastWeek(_calendar.FocusedDate)) bottom = _calendar.Layout.Height;
        if (bottom - top > Layout.AbsoluteContentBox.Height) (top, bottom) = (cell.Y, cell.Bottom);
        ScrollRangeIntoView(top, bottom - top);
        ScrollRangeIntoViewHorizontal(cell.X, cell.Width);
    }
}
