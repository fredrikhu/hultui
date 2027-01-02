using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

public sealed class InheritedStyle
{
    /// <summary>Shared all-defaults instance for elements that never set inherited
    /// text properties. Read-only by contract — never mutate.</summary>
    internal static readonly InheritedStyle Default = new();

    public string? FontFamily { get; set; }
    public float? FontSize { get; set; }
    public FontWeight? FontWeight { get; set; }
    public FontSlant? FontSlant { get; set; }
    public Color? TextColor { get; set; }
    /// <summary>How a paragraph is ordered. Left out, it follows the layout: left to right in a
    /// left-to-right one, <see cref="Styling.TextDirection.AnyRtl"/> in a right-to-left one.</summary>
    public TextDirection? TextDirection { get; set; }
    /// <summary>Which side a line starts on, for the element and everything in it. See
    /// <see cref="Layout.LayoutDirection"/>.</summary>
    public LayoutDirection? LayoutDirection { get; set; }
    public TextAlign? TextAlign { get; set; }
    public TextDecoration? Decoration { get; set; }
    /// <summary>Absolute line box height in pixels; 0 or null means use font metrics.</summary>
    public float? LineHeight { get; set; }
    /// <summary>Extra spacing in pixels inserted after each glyph.</summary>
    public float? LetterSpacing { get; set; }
    public CursorType? Cursor { get; set; }
    /// <summary>The picture when <see cref="Cursor"/> is <see cref="CursorType.Image"/>; ignored
    /// otherwise. Inherited together with <see cref="Cursor"/>: a child that sets its own cursor
    /// type does not keep the parent's image.</summary>
    public CursorImage? CursorImage { get; set; }

    internal void CopyFrom(InheritedStyle source)
    {
        FontFamily = source.FontFamily;
        FontSize = source.FontSize;
        FontWeight = source.FontWeight;
        FontSlant = source.FontSlant;
        TextColor = source.TextColor;
        TextDirection = source.TextDirection;
        LayoutDirection = source.LayoutDirection;
        TextAlign = source.TextAlign;
        Decoration = source.Decoration;
        LineHeight = source.LineHeight;
        LetterSpacing = source.LetterSpacing;
        Cursor = source.Cursor;
        CursorImage = source.CursorImage;
    }
}

// New members are trailing with defaults so existing 6-argument construction
// (DevTools HUD, tests) keeps compiling unchanged.
public readonly record struct ResolvedInheritedStyle(
    string FontFamily,
    float FontSize,
    FontWeight FontWeight,
    Color TextColor,
    TextDirection TextDirection,
    CursorType Cursor,
    FontSlant FontSlant = FontSlant.Normal,
    TextAlign TextAlign = TextAlign.Start,
    TextDecoration Decoration = TextDecoration.None,
    float LineHeight = 0f,
    float LetterSpacing = 0f)
{
    /// <summary>Which side a line starts on. See <see cref="InheritedStyle.LayoutDirection"/>.</summary>
    public LayoutDirection LayoutDirection { get; init; }

    /// <summary>Whether a line starts on the right: <see cref="LayoutDirection"/> is
    /// <see cref="Layout.LayoutDirection.Rtl"/>.</summary>
    public bool IsRightToLeft => LayoutDirection == LayoutDirection.Rtl;

    /// <summary>This style in a layout of <paramref name="direction"/>. Text that was ordered as its
    /// layout is follows it to the new one; text told otherwise (<see cref="TextDirection.Rtl"/>,
    /// <see cref="TextDirection.Auto"/>) stays as it was.</summary>
    internal ResolvedInheritedStyle In(LayoutDirection direction) => direction == LayoutDirection
        ? this
        : this with { LayoutDirection = direction, TextDirection = TextDirectionIn(direction) };

    /// <summary>The <see cref="TextDirection"/> of text inside this style that turns to
    /// <paramref name="direction"/> and says nothing of its own text.</summary>
    internal TextDirection TextDirectionIn(LayoutDirection direction) =>
        direction == LayoutDirection ? TextDirection
        : direction == LayoutDirection.Rtl && TextDirection == TextDirection.Ltr ? TextDirection.AnyRtl
        : direction == LayoutDirection.Ltr && TextDirection == TextDirection.AnyRtl ? TextDirection.Ltr
        : TextDirection;
}

public enum FontWeight : ushort
{
    Thin = 100,
    ExtraLight = 200,
    Light = 300,
    Regular = 400,
    Medium = 500,
    SemiBold = 600,
    Bold = 700,
    ExtraBold = 800,
    Black = 900
}

public enum FontSlant : byte
{
    Normal,
    Italic,
    Oblique
}

public enum TextDirection : byte
{
    Ltr,
    Rtl,

    /// <summary>
    /// Take the paragraph's direction from its first strong character (UAX #9
    /// rules P2/P3) — what a chat message or a commit subject wants, where the
    /// content decides and the UI cannot know in advance. Text with no strong
    /// character at all reads left to right.
    /// </summary>
    Auto,

    /// <summary>
    /// Right to left when the text has any right-to-left letter, else left to right: what text in
    /// a right-to-left layout gets unless it says otherwise (<see cref="LayoutDirection"/>). "2.4 MB",
    /// "/home/user" and a file's name keep their own order there, where <see cref="Rtl"/> would turn
    /// them into "MB 2.4" and "home/user/"; and a Hebrew sentence that begins with a product's name
    /// is right to left, where <see cref="Auto"/> goes by that name.
    /// </summary>
    AnyRtl
}

public enum TextAlign : byte
{
    /// <summary>
    /// Align to where reading starts: left in a left-to-right paragraph, right in
    /// a right-to-left one. The default, and with <see cref="End"/> the only value that follows
    /// the text. In a right-to-left layout (<see cref="LayoutDirection"/>) it is the right for every
    /// text: a size or a path lines up with the Hebrew round it, whatever its own order.
    /// </summary>
    Start,
    Left,
    Center,
    Right,

    /// <summary>Align to where reading ends — right in Ltr, left in Rtl and in a right-to-left
    /// layout.</summary>
    End
}

public static class TextAlignment
{
    /// <summary>
    /// How much of a line's leftover width goes before it: 0 flush left, 0.5
    /// centred, 1 flush right. <see cref="TextAlign.Start"/> and
    /// <see cref="TextAlign.End"/> follow the paragraph's resolved direction —
    /// which for <see cref="TextDirection.Auto"/> is only known once the text has
    /// been analysed — while Left and Right stay absolute.
    /// </summary>
    /// <param name="align">How the text is aligned.</param>
    /// <param name="rtlParagraph">Whether the paragraph came out right-to-left.</param>
    /// <param name="layout">The layout the text is in. In a right-to-left one every paragraph
    /// starts at the right.</param>
    public static float Factor(TextAlign align, bool rtlParagraph, LayoutDirection layout) =>
        Factor(align, rtlParagraph || layout == LayoutDirection.Rtl);

    /// <summary><see cref="Factor(TextAlign, bool, LayoutDirection)"/> in a left-to-right layout.</summary>
    public static float Factor(TextAlign align, bool rtlParagraph) => align switch
    {
        TextAlign.Left => 0f,
        TextAlign.Center => 0.5f,
        TextAlign.Right => 1f,
        TextAlign.End => rtlParagraph ? 0f : 1f,
        _ => rtlParagraph ? 1f : 0f,
    };
}

[Flags]
public enum TextDecoration : byte
{
    None = 0,
    Underline = 1,
    LineThrough = 2,
    DottedUnderline = 4
}

public enum CursorType : byte
{
    Default,
    Pointer,
    Text,
    Crosshair,
    Move,
    ResizeNS,
    ResizeEW,
    ResizeNESW,
    ResizeNWSE,
    NotAllowed,
    Wait,
    /// <summary>No cursor: hidden while the pointer is over the element.</summary>
    None,
    ColResize,
    RowResize,
    /// <summary>Busy in the background: the arrow with a spinner, still clickable.</summary>
    Progress,
    /// <summary>A picture of the app's own (<see cref="InheritedStyle.CursorImage"/>), set with
    /// <c>.Cursor(image)</c>. Without an image it shows as <see cref="Default"/>.</summary>
    Image
}
