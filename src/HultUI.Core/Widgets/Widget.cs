namespace HultUI.Core.Widgets;

/// <summary>
/// The parts a widget's tree is made of (docs/design/WIDGETS.md §3.1), and the modifiers that set them.
/// Each part becomes one of Android's own views, so the vocabulary is small: what every launcher shows
/// the same way.
/// </summary>
/// <remarks>
/// <b>Nesting stops at nine</b> rows, columns and stacks, the top one counted: Android refuses a deeper
/// tree. The tree is checked when it is mapped, with the deep part's path in the message.
/// </remarks>
public static class Widget
{
    /// <summary>Parts one under another.</summary>
    public static WidgetContainer Column(params IEnumerable<WidgetNode> children) => new(WidgetLayout.Column, Children(children));

    /// <summary>Parts side by side.</summary>
    public static WidgetContainer Row(params IEnumerable<WidgetNode> children) => new(WidgetLayout.Row, Children(children));

    /// <summary>Parts on top of each other, the last on top.</summary>
    public static WidgetContainer Stack(params IEnumerable<WidgetNode> children) => new(WidgetLayout.Stack, Children(children));

    /// <summary>A line of text (<see cref="MaxLines"/> for two).</summary>
    public static WidgetText Text(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new WidgetText(text);
    }

    /// <summary>A button with a label.</summary>
    /// <exception cref="ArgumentException">The label is blank.</exception>
    public static WidgetButton Button(string label, WidgetAction action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(action);
        return new WidgetButton(label, action);
    }

    /// <summary>A check box with a label. A press hands its new state to the action as
    /// <see cref="WidgetPress.Checked"/>; on Android 12 and later the launcher ticks it at once, before
    /// the app's update.</summary>
    /// <exception cref="ArgumentException">The label is blank.</exception>
    public static WidgetCheck Check(string label, bool isChecked, WidgetAction action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(action);
        return new WidgetCheck(label, isChecked, action);
    }

    /// <summary>An image, cropped to fill its size.</summary>
    public static WidgetPicture Image(WidgetImage image, WidgetImageSize size)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!Enum.IsDefined(size)) throw new ArgumentOutOfRangeException(nameof(size));
        return new WidgetPicture(image, size);
    }

    /// <summary>A bar filled to <paramref name="value"/>, 0 to 1; values outside are clamped.</summary>
    /// <exception cref="ArgumentException">The value is not a number.</exception>
    public static WidgetProgress Progress(double value)
    {
        if (double.IsNaN(value)) throw new ArgumentException("A widget's progress is a number from 0 to 1.", nameof(value));
        return new WidgetProgress(Math.Clamp(value, 0, 1));
    }

    /// <summary>Takes the room left in its row or column.</summary>
    public static WidgetSpacer Spacer() => new();

    // ──── Modifiers ────

    /// <summary>Padding on every side, in dp.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Negative or not finite.</exception>
    public static T Padding<T>(this T node, float dp) where T : WidgetNode
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!float.IsFinite(dp) || dp < 0) throw new ArgumentOutOfRangeException(nameof(dp), dp, "A widget part's padding is 0 dp or more.");
        return (T)((WidgetNode)node with { PaddingDp = dp });
    }

    /// <summary>A background: <see cref="WidgetColor.Surface"/> or <see cref="WidgetColor.Accent"/>.</summary>
    /// <exception cref="ArgumentException">Another role, which is for text.</exception>
    public static T Background<T>(this T node, WidgetColor color) where T : WidgetNode
    {
        ArgumentNullException.ThrowIfNull(node);
        if (color is not (WidgetColor.Surface or WidgetColor.Accent))
            throw new ArgumentException($"A widget part's background is Surface or Accent, not {color}.", nameof(color));
        return (T)((WidgetNode)node with { BackgroundColor = color });
    }

    /// <summary>What a tap on this part does. A button's and a check box's own action wins over it.</summary>
    public static T OnTap<T>(this T node, WidgetAction action) where T : WidgetNode
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(action);
        return (T)((WidgetNode)node with { TapAction = action });
    }

    /// <summary>What TalkBack reads for this part, in place of its text. An image needs one.</summary>
    public static T Description<T>(this T node, string text) where T : WidgetNode
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return (T)((WidgetNode)node with { ContentDescription = text });
    }

    /// <summary>Where the children sit across the container's direction.</summary>
    public static WidgetContainer Align(this WidgetContainer container, WidgetAlign align)
    {
        ArgumentNullException.ThrowIfNull(container);
        if (!Enum.IsDefined(align)) throw new ArgumentOutOfRangeException(nameof(align));
        return container with { Alignment = align };
    }

    /// <summary>The text's size and weight.</summary>
    public static WidgetText Style(this WidgetText text, WidgetTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        return text with { TextStyle = style };
    }

    /// <summary>The text's colour: <see cref="WidgetColor.OnSurface"/>, <see cref="WidgetColor.Muted"/>,
    /// <see cref="WidgetColor.Accent"/> or <see cref="WidgetColor.OnAccent"/>.</summary>
    /// <exception cref="ArgumentException"><see cref="WidgetColor.Surface"/>, which is a background.</exception>
    public static WidgetText Color(this WidgetText text, WidgetColor color)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (color is not (WidgetColor.OnSurface or WidgetColor.Muted or WidgetColor.Accent or WidgetColor.OnAccent))
            throw new ArgumentException($"A widget's text is OnSurface, Muted, Accent or OnAccent, not {color}.", nameof(color));
        return text with { TextColor = color };
    }

    /// <summary>How many lines the text may take, 1 or 2; longer text ends in an ellipsis.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not 1 or 2.</exception>
    public static WidgetText MaxLines(this WidgetText text, int lines)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (lines is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(lines), lines, "A widget's text takes 1 or 2 lines.");
        return text with { Lines = lines };
    }

    private static WidgetNode[] Children(IEnumerable<WidgetNode> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        var list = children.ToArray();
        for (int i = 0; i < list.Length; i++)
            if (list[i] is null) throw new ArgumentException($"Child {i} is null.", nameof(children));
        return list;
    }
}
