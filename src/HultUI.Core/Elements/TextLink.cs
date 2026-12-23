namespace HultUI.Core.Elements;

/// <summary>
/// A stretch of a label's text that is a link, and what following it means. The target is opaque
/// to the framework — a URL, an id, whatever the handler understands.
/// </summary>
/// <remarks>
/// A range rather than a nested element, because the text around it has to keep flowing,
/// wrapping and — where the label is selectable — taking part in one continuous selection.
/// Splitting a line into a row of little labels would break all three. A click, a tap and Enter
/// follow it, Tab stops at it, and a screen reader finds it as a link (docs/FOCUS.md, "Links in
/// text"). It is underlined unless a <see cref="Rendering.TextSpan"/> over it sets a colour or a
/// decoration: then it looks like whatever the surface's design says a link looks like. Give it more
/// than another colour, which not everyone sees.
/// </remarks>
public readonly record struct TextLink(int Start, int Length, string Target)
{
    public int End => Start + Length;

    /// <summary>Whether <paramref name="offset"/> falls inside this link.</summary>
    public bool Contains(int offset) => offset >= Start && offset < End;
}
