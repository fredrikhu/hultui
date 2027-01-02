namespace HultUI.Core.Layout;

/// <summary>
/// Which side a line starts on, in an element and everything in it, until something in it says
/// otherwise. In <see cref="Rtl"/> the layout is the mirror image of the one in <see cref="Ltr"/>: a
/// row's first child is on the right, a grid's first column too, and <b>"left" means the side a line
/// starts on</b>, so <c>Thickness.Left</c>, <c>CornerRadius.TopLeft</c> and <c>PositionStyle.Left</c>
/// are on the right. Code written for a left-to-right layout is mirrored without a change.
/// <para>What is not mirrored: the order of text, which follows its letters
/// (<see cref="Styling.TextDirection"/>); pictures, unless they say they point along the line
/// (<see cref="Elements.ImageElement.MirroredWhenRightToLeft"/>); <c>TextAlign.Left</c> and
/// <c>Right</c>, <c>Transform</c> and a shadow's offset, which are sides of the screen.</para>
/// <para>An app sets it once, <c>Application.LayoutDirection</c>; an element sets it for a part that
/// reads the other way in every language, such as code: <c>.LayoutDirection(LayoutDirection.Ltr)</c>.
/// Such a part's padding, border, corners and children go by its own direction. Its margin, its
/// <c>Position</c> and where it is aligned go by its parent's.</para>
/// </summary>
public enum LayoutDirection : byte
{
    /// <summary>A line starts on the left.</summary>
    Ltr,
    /// <summary>A line starts on the right.</summary>
    Rtl
}

public enum FlexDirection : byte
{
    Row,
    RowReverse,
    Column,
    ColumnReverse
}

public enum FlexWrap : byte
{
    NoWrap,
    Wrap,
    WrapReverse
}

public enum JustifyContent : byte
{
    FlexStart,
    FlexEnd,
    Center,
    SpaceBetween,
    SpaceAround,
    SpaceEvenly
}

public enum AlignItems : byte
{
    FlexStart,
    FlexEnd,
    Center,
    Stretch,
    Baseline
}

public enum AlignSelf : byte
{
    Auto,
    FlexStart,
    FlexEnd,
    Center,
    Stretch,
    Baseline
}

public enum AlignContent : byte
{
    FlexStart,
    FlexEnd,
    Center,
    Stretch,
    SpaceBetween,
    SpaceAround
}

public enum PositionType : byte
{
    Relative,
    Absolute,
    /// <summary>
    /// In the flow like <see cref="Relative"/>, but held against an edge of the nearest scroll
    /// view while it is scrolled past — a section header that stays in sight while its section
    /// scrolls under it. <see cref="PositionStyle.Top"/> (or Bottom, Left, Right) says how far
    /// from that edge; the element never leaves its parent's box, so the next section's header
    /// pushes it off. It moves when drawn, hit and read, never in layout.
    /// </summary>
    Sticky,
}

public enum Overflow : byte
{
    Visible,
    Hidden,
    Scroll
}

public enum TextOverflow : byte
{
    Clip,
    Ellipsis
}

public enum BorderStyle : byte
{
    Solid,
    Dashed,
    Dotted
}

public enum ImageFit : byte
{
    Contain,
    Cover,
    Fill,
    ScaleDown,
    None
}
