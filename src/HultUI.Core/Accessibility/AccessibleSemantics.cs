using HultUI.Core.Elements;
using HultUI.Core.Reactivity;

namespace HultUI.Core.Accessibility;

/// <summary>
/// What an element says of itself to assistive technology beyond its role, its name and its states:
/// the few things most elements never set. One object, made with the first of them that is set, so an
/// element that sets none carries one empty reference, the one its description took.
/// </summary>
/// <remarks>
/// <para>It never changes once made: a setter puts another in its place. So the node of a tree built from
/// the element holds the same object, read on the bridges' threads, and a build copies nothing. A label's
/// node and its field's have a copy each, which says who the other is (<see cref="Related"/>).</para>
/// <para>For something new to say, add it here and to
/// <see cref="Same"/>, then give <see cref="AccessibilityNode"/> what the bridges read of it and
/// <see cref="AccessibilityTreeDiffer"/> its comparison. The builder and both in-place refreshes carry
/// the object whole.</para>
/// </remarks>
internal sealed record AccessibleSemantics
{
    /// <summary><see cref="Element.AccessibleDescription"/>. A node has its own
    /// (<see cref="AccessibilityNode.Description"/>), which may come from a tooltip.</summary>
    public string? Description { get; init; }

    /// <summary><see cref="Element.HeadingLevel"/>: 1 to 9, or 0 for none.</summary>
    public byte HeadingLevel { get; init; }

    /// <summary><see cref="Element.AccessibleRequired"/>.</summary>
    public bool Required { get; init; }

    /// <summary>A field's <c>ReadOnly</c> (<see cref="Element.IsReadOnlyField"/>).</summary>
    public bool ReadOnly { get; init; }

    /// <summary><see cref="Element.AccessibleError"/>: never empty.</summary>
    public string? Error { get; init; }

    /// <summary><see cref="Element.Language"/>: never empty. An element has its own, a node the one in force
    /// where its element is.</summary>
    public string? Language { get; init; }

    /// <summary>The ref to the field a text labels (<see cref="TextElement.LabelFor{T}"/>). An element's only:
    /// a node, which outlives its element, has <see cref="Related"/> in its place.</summary>
    public IRef? LabelFor { get; init; }

    /// <summary>A node's only: the id of its label, or, when <see cref="IsLabel"/>, of the field it
    /// labels; the default for neither.</summary>
    public ElementId Related { get; init; }

    /// <summary>Whether <see cref="Related"/> is the field this node labels.</summary>
    public bool IsLabel { get; init; }

    /// <summary>A table's columns, on the list of its rows; null for anything else.</summary>
    public AccessibleColumns? Columns { get; init; }

    /// <summary>For a cell in a table's row: its column's place among those shown, from 1; 0 for anything
    /// else.</summary>
    public int Column { get; init; }

    /// <summary>Whether a node made with <paramref name="a"/> tells what one made with
    /// <paramref name="b"/> does. Not of the description, the label and the language, which a node resolves
    /// for itself.</summary>
    public static bool Same(AccessibleSemantics? a, AccessibleSemantics? b) =>
        ReferenceEquals(a, b)
        || (a?.HeadingLevel ?? 0) == (b?.HeadingLevel ?? 0)
        && (a?.Required ?? false) == (b?.Required ?? false)
        && (a?.ReadOnly ?? false) == (b?.ReadOnly ?? false)
        && a?.Error == b?.Error
        && ReferenceEquals(a?.Columns, b?.Columns)
        && (a?.Column ?? 0) == (b?.Column ?? 0);
}
