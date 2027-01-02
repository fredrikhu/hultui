using HultUI.Core.Layout;

namespace HultUI.Core.Primitives;

public readonly record struct Thickness(float Top, float Right, float Bottom, float Left)
{
    public Thickness(float uniform) : this(uniform, uniform, uniform, uniform) { }

    public Thickness(float vertical, float horizontal) : this(vertical, horizontal, vertical, horizontal) { }

    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;

    public static Thickness Zero => default;

    /// <summary>These sides as they are on the screen in a layout of <paramref name="direction"/>:
    /// left and right change places in a right-to-left one, where "left" is the side a line starts on
    /// (<see cref="LayoutDirection"/>). For a control that reads its own padding or border to draw by.</summary>
    public Thickness In(LayoutDirection direction) =>
        direction == LayoutDirection.Rtl ? new(Top, Left, Bottom, Right) : this;

    public static Thickness operator +(Thickness a, Thickness b) =>
        new(a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom, a.Left + b.Left);
}
