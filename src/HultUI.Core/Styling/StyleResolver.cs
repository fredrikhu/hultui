using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

public static class StyleResolver
{
    /// <summary>
    /// The picture behind a resolved <see cref="CursorType.Image"/>: that of the nearest element,
    /// this one or an ancestor, that sets a cursor at all. The image and the type are inherited as
    /// one value, so a child that sets its own type does not show its parent's picture.
    /// </summary>
    /// <remarks>Looked up here, when the window needs it, rather than carried in
    /// <see cref="ResolvedInheritedStyle"/>: every element stores that, and copies it into every
    /// text draw and layout, for a value only an element under the pointer ever uses.</remarks>
    internal static CursorImage? CursorImageOf(Element element)
    {
        for (var el = element; el is not null; el = el.Parent)
        {
            var own = el.InheritedRead;
            if (own.Cursor is { } cursor)
                return cursor == CursorType.Image ? own.CursorImage : null;
        }
        return null;
    }

    public static readonly ResolvedInheritedStyle DefaultStyle = new(
        FontFamily: "sans-serif",
        FontSize: 16f,
        FontWeight: FontWeight.Regular,
        TextColor: new Color(0, 0, 0, 255),
        TextDirection: TextDirection.Ltr,
        Cursor: CursorType.Default);

    /// <summary>
    /// Told when layout measures an element the style pass never resolved: its
    /// <see cref="Element.ResolvedInherited"/> is still the empty default, with no font family and
    /// a font size of 0. Some mark for style did not reach the root, and the window resolves only
    /// when the root is marked. The text says which element it was and how far up the mark went:
    /// the element, then each ancestor with whether it is resolved, its dirty flags and whether it
    /// is mounted, up to a few resolved ones. Null by default, and then free; the first ten only.
    /// </summary>
    public static Action<string>? UnresolvedAtLayout { get; set; }

    private static int s_unresolvedReports;

    internal static void ReportUnresolved(Element element)
    {
        // The first ten for the process; a counter per element if those are all one element.
        if (UnresolvedAtLayout is not { } report || Interlocked.Increment(ref s_unresolvedReports) > 10) return;
        report(DescribeUnresolved(element));
    }

    internal static string DescribeUnresolved(Element element)
    {
        var b = new System.Text.StringBuilder("measured before its style was resolved: ");
        int resolvedSeen = 0;
        for (var e = element; e is not null && resolvedSeen < 3; e = e.Parent)
        {
            if (!ReferenceEquals(e, element)) b.Append(" < ");
            b.Append(e.GetType().Name);
            if (e.Key is { } key) b.Append(" key=").Append(key);
            // How long a text, not what it says: a report ends in a log, and the text may be anyone's.
            if (e is TextElement { Content: { Length: > 0 } text })
                b.Append(" of ").Append(text.Length).Append(" characters");
            bool resolved = e.ResolvedInherited.FontFamily is not null;
            if (resolved) resolvedSeen++;
            b.Append(resolved ? " (resolved, " : " (unresolved, ").Append(e.DirtyFlags);
            if (!e.IsMounted) b.Append(", unmounted");
            b.Append(')');
        }
        return b.ToString();
    }

    public static void Resolve(Element root)
    {
        ResolveRecursive(root, DefaultStyle, null);
    }

    public static void Resolve(Element root, ResolvedInheritedStyle rootDefaults)
    {
        ResolveRecursive(root, rootDefaults, null);
    }

    public static void Resolve(Element root, Theme theme)
    {
        ResolveRecursive(root, theme.ToResolvedStyle(), theme);
    }

    /// <summary><see cref="Resolve(Element, Theme)"/> with what <paramref name="root"/> is in laid out
    /// in <paramref name="direction"/>.</summary>
    public static void Resolve(Element root, Theme theme, LayoutDirection direction)
    {
        ResolveRecursive(root, theme.ToResolvedStyle().In(direction), theme);
    }

    /// <summary>Resolves <paramref name="element"/> as the style pass would as a child of a
    /// parent that resolved to <paramref name="parent"/> — for an element realized outside the
    /// pass that must come out the same as one the pass resolved.</summary>
    internal static void ResolveUnder(Element element, ResolvedInheritedStyle parent, Theme? theme)
    {
        // The window and its focus too, as the pass hands them to a child before it goes in. The next
        // pass gives them to the element, but goes no further in while its style is unchanged: what a
        // list's row held had no window for as long as the row lived, so a dropdown in one never
        // opened, nor did a tooltip.
        if (element.Parent is { } over)
        {
            element.OverlayHost = over.OverlayHost;
            element.FocusManager = over.FocusManager;
        }
        ResolveRecursive(element, parent, theme);
    }

    private static void ResolveRecursive(Element element, ResolvedInheritedStyle parent, Theme? theme)
    {
        // The theme first. An element that takes its text style from the theme — a
        // button's label colour, size and weight, a toast's, a text field's — writes it
        // into its own inherited style here, and that is what this pass has to resolve, for
        // the element and for the children inheriting from it. The other way round, those
        // writes landed a pass late: a button's label drew in its parent's colour and size
        // until something else happened to dirty the button (being enabled, say), and one
        // that nothing touched again kept them for good. No ApplyTheme reads the resolved
        // style, so nothing depends on the old order.
        if (theme is not null)
            element.ApplyTheme(theme);

        var own = element.InheritedRead;
        var direction = own.LayoutDirection ?? parent.LayoutDirection;
        var resolved = new ResolvedInheritedStyle(
            FontFamily: own.FontFamily ?? parent.FontFamily,
            FontSize: own.FontSize ?? parent.FontSize,
            FontWeight: own.FontWeight ?? parent.FontWeight,
            TextColor: own.TextColor ?? parent.TextColor,
            TextDirection: own.TextDirection ?? parent.TextDirectionIn(direction),
            Cursor: own.Cursor ?? parent.Cursor,
            FontSlant: own.FontSlant ?? parent.FontSlant,
            TextAlign: own.TextAlign ?? parent.TextAlign,
            Decoration: own.Decoration ?? parent.Decoration,
            LineHeight: own.LineHeight ?? parent.LineHeight,
            LetterSpacing: own.LetterSpacing ?? parent.LetterSpacing)
        {
            LayoutDirection = direction,
        };

        // What text is measured with changed — a theme with another font size, a FontSize set on
        // a live element — so its measured size has: lay it out again. Without this the layout
        // kept the old size until something else touched the element (the style pass is the only
        // place that sees the change), and the measure cache, which answers for unchanged
        // elements, kept it for good. A colour or decoration changes nothing measured.
        bool turned = element.ResolvedInherited.LayoutDirection != direction;
        if (turned || !SameMetrics(element.ResolvedInherited, resolved))
            element.MarkLayoutDirty();
        // The children inherit what this resolved to: when it changed, each is resolved again;
        // when it did not, only the ones marked for style are. A rebuild marks only the elements
        // it patched (Element.MarkStyleDirtySelf), so a kept list row, a persistent part or a
        // child component under an unchanged parent is left as it was.
        bool changed = !element.ResolvedInherited.Equals(resolved);
        element.ResolvedInherited = resolved;

        // By index: foreach over the Children interface boxes an enumerator per container.
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            // Propagate overlay host and focus manager down the tree
            child.OverlayHost = element.OverlayHost;
            child.FocusManager = element.FocusManager;
            // Its margin is on the side this direction says, also when it has one of its own and
            // nothing of its style changes.
            if (turned) child.MarkLayoutDirty();

            if (changed || (child.DirtyFlags & DirtyFlags.Style) != 0)
                ResolveRecursive(child, resolved, theme);
        }
    }

    /// <summary>Whether two styles measure text alike: everything shaping and line breaking
    /// read, nothing only painting reads (colour, decoration, alignment, cursor).</summary>
    internal static bool SameMetrics(in ResolvedInheritedStyle a, in ResolvedInheritedStyle b) =>
        a.FontSize == b.FontSize
        && a.FontWeight == b.FontWeight
        && a.FontSlant == b.FontSlant
        && a.LineHeight == b.LineHeight
        && a.LetterSpacing == b.LetterSpacing
        && a.TextDirection == b.TextDirection
        && string.Equals(a.FontFamily, b.FontFamily, StringComparison.Ordinal);
}
