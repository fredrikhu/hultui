namespace HultUI.Core.Widgets;

/// <summary>
/// One part of a widget's tree, made by <see cref="Widget"/>'s calls and set with its modifiers
/// (<see cref="Widget.Padding"/>, <see cref="Widget.Background"/>, <see cref="Widget.OnTap"/>,
/// <see cref="Widget.Description"/>). Plain records: a test builds a tree and looks at it without Android.
/// </summary>
public abstract record WidgetNode
{
    private protected WidgetNode() { }

    /// <summary>The padding on every side, in dp; null for the part's own.</summary>
    public float? PaddingDp { get; init; }

    /// <summary>The background's colour role; null for none.</summary>
    public WidgetColor? BackgroundColor { get; init; }

    /// <summary>What a tap on this part does; null for nothing of its own.</summary>
    public WidgetAction? TapAction { get; init; }

    /// <summary>What TalkBack reads for this part; null for its text.</summary>
    public string? ContentDescription { get; init; }
}

/// <summary>Parts side by side (<see cref="WidgetLayout.Row"/>), one under another
/// (<see cref="WidgetLayout.Column"/>), or on top of each other (<see cref="WidgetLayout.Stack"/>).</summary>
public sealed record WidgetContainer : WidgetNode
{
    internal WidgetContainer(WidgetLayout layout, IReadOnlyList<WidgetNode> children)
    {
        Layout = layout;
        Children = children;
    }

    /// <summary>How the children are laid out.</summary>
    public WidgetLayout Layout { get; }

    /// <summary>The children, in order.</summary>
    public IReadOnlyList<WidgetNode> Children { get; }

    /// <summary>Where the children sit across the layout's direction: horizontally in a column,
    /// vertically in a row, both ways in a stack.</summary>
    public WidgetAlign Alignment { get; init; }
}

/// <summary>A line or two of text.</summary>
public sealed record WidgetText : WidgetNode
{
    internal WidgetText(string text) => Text = text;

    /// <summary>The text.</summary>
    public string Text { get; }

    /// <summary>Its size and weight.</summary>
    public WidgetTextStyle TextStyle { get; init; } = WidgetTextStyle.Body;

    /// <summary>Its colour role: <see cref="WidgetColor.OnSurface"/>, <see cref="WidgetColor.Muted"/>,
    /// <see cref="WidgetColor.Accent"/> or <see cref="WidgetColor.OnAccent"/>.</summary>
    public WidgetColor TextColor { get; init; } = WidgetColor.OnSurface;

    /// <summary>1 or 2; longer text ends in an ellipsis.</summary>
    public int Lines { get; init; } = 1;
}

/// <summary>A button with a label.</summary>
public sealed record WidgetButton : WidgetNode
{
    internal WidgetButton(string label, WidgetAction action)
    {
        Label = label;
        Action = action;
    }

    /// <summary>The label.</summary>
    public string Label { get; }

    /// <summary>What a press does.</summary>
    public WidgetAction Action { get; }
}

/// <summary>A check box with a label. A press hands the new state to the action as
/// <see cref="WidgetPress.Checked"/>.</summary>
public sealed record WidgetCheck : WidgetNode
{
    internal WidgetCheck(string label, bool isChecked, WidgetAction action)
    {
        Label = label;
        IsChecked = isChecked;
        Action = action;
    }

    /// <summary>The label.</summary>
    public string Label { get; }

    /// <summary>Whether it is ticked.</summary>
    public bool IsChecked { get; }

    /// <summary>What a press does.</summary>
    public WidgetAction Action { get; }
}

/// <summary>An image at one of three sizes.</summary>
public sealed record WidgetPicture : WidgetNode
{
    internal WidgetPicture(WidgetImage image, WidgetImageSize size)
    {
        Image = image;
        Size = size;
    }

    /// <summary>The image.</summary>
    public WidgetImage Image { get; }

    /// <summary>Its size on the widget; the image is cropped to fill it.</summary>
    public WidgetImageSize Size { get; }
}

/// <summary>A bar that fills from 0 to 1.</summary>
public sealed record WidgetProgress : WidgetNode
{
    internal WidgetProgress(double value) => Value = value;

    /// <summary>How full, 0 to 1.</summary>
    public double Value { get; }
}

/// <summary>Takes the room left in its row or column.</summary>
public sealed record WidgetSpacer : WidgetNode
{
    internal WidgetSpacer() { }
}

/// <summary>How a <see cref="WidgetContainer"/> lays out its children.</summary>
public enum WidgetLayout
{
    /// <summary>One under another.</summary>
    Column,
    /// <summary>Side by side.</summary>
    Row,
    /// <summary>On top of each other, the last on top.</summary>
    Stack,
}

/// <summary>Where a container's children sit across its direction.</summary>
public enum WidgetAlign
{
    /// <summary>At the start: the left in a column (the right in a right-to-left language), the top in a row.</summary>
    Start,
    /// <summary>In the middle.</summary>
    Center,
    /// <summary>At the end.</summary>
    End,
}

/// <summary>
/// A colour by its role. On Android 12 and later the roles are the system's colours, which follow the
/// wallpaper and dark mode with no update; before 12, fixed light and dark ones. An app's own accent
/// comes from overriding HultUI's colour resources in its own <c>Resources</c> (docs/WIDGETS.md).
/// </summary>
public enum WidgetColor
{
    /// <summary>The widget's background. A background colour.</summary>
    Surface,
    /// <summary>Text on the surface.</summary>
    OnSurface,
    /// <summary>Quieter text on the surface.</summary>
    Muted,
    /// <summary>The accent: a background, or text on the surface.</summary>
    Accent,
    /// <summary>Text on the accent.</summary>
    OnAccent,
}

/// <summary>A text's size and weight.</summary>
public enum WidgetTextStyle
{
    /// <summary>16 sp, bold.</summary>
    Title,
    /// <summary>14 sp.</summary>
    Body,
    /// <summary>12 sp.</summary>
    Caption,
}

/// <summary>An image's size on a widget.</summary>
public enum WidgetImageSize
{
    /// <summary>24 × 24 dp.</summary>
    Icon,
    /// <summary>48 × 48 dp.</summary>
    Thumbnail,
    /// <summary>64 × 96 dp, a poster's shape.</summary>
    Poster,
}

/// <summary>
/// An image for a widget, as PNG or JPEG bytes. Android decodes it and scales it down to its view's size
/// in pixels. A picture drawn with HultUI's renderer gets here through <c>SKImage.Encode</c>. Decoded once
/// per update, however many of the widget's trees show it, so reuse one <see cref="WidgetImage"/>
/// across sizes.
/// </summary>
public sealed class WidgetImage
{
    private readonly byte[] _encoded;

    private WidgetImage(byte[] encoded) => _encoded = encoded;

    /// <summary>The encoded bytes.</summary>
    public ReadOnlyMemory<byte> Encoded => _encoded;

    /// <summary>An image from PNG or JPEG bytes, copied.</summary>
    /// <exception cref="ArgumentException">The bytes are neither PNG nor JPEG.</exception>
    public static WidgetImage FromEncoded(ReadOnlySpan<byte> encoded)
    {
        bool png = encoded.Length >= 8 && encoded[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        bool jpeg = encoded.Length >= 3 && encoded[0] == 0xFF && encoded[1] == 0xD8 && encoded[2] == 0xFF;
        if (!png && !jpeg)
            throw new ArgumentException("A widget's image is PNG or JPEG bytes.", nameof(encoded));
        return new WidgetImage(encoded.ToArray());
    }
}
