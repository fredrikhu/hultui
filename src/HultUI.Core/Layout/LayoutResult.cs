using HultUI.Core.Primitives;

namespace HultUI.Core.Layout;

/// <summary>Where the layout put an element, and its sides as they are on the screen: in a
/// right-to-left layout <see cref="Padding"/>, <see cref="Border"/> and <see cref="Margin"/> are the
/// style's with left and right changed over.</summary>
/// <param name="X">How far the element's margin box is from where its parent's content starts: the
/// left edge, or the right one in a right-to-left layout. <see cref="AbsoluteX"/> is where it is in the
/// window.</param>
/// <param name="Y">How far its margin box is from the top of its parent's content.</param>
/// <param name="Width">The border box's width.</param>
/// <param name="Height">The border box's height.</param>
/// <param name="Padding">The padding, side by side as on the screen.</param>
/// <param name="Border">The border, side by side as on the screen.</param>
/// <param name="Margin">The margin, side by side as on the screen.</param>
public readonly record struct LayoutResult(
    float X,
    float Y,
    float Width,
    float Height,
    Thickness Padding,
    Thickness Border,
    Thickness Margin)
{
    public Rect BorderBox => new(X, Y, Width, Height);
    public Rect PaddingBox => BorderBox.Deflate(Border);
    public Rect ContentBox => BorderBox.Deflate(Border, Padding);

    public float AbsoluteX { get; init; }
    public float AbsoluteY { get; init; }
    public Rect AbsoluteBorderBox => new(AbsoluteX, AbsoluteY, Width, Height);
    public Rect AbsoluteContentBox => AbsoluteBorderBox.Deflate(Border, Padding);
}
