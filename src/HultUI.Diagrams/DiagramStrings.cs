using System.Globalization;
using HultUI.Core.Localization;

namespace HultUI.Diagrams;

/// <summary>
/// The text a diagram tells a screen reader. English here; a translation derives from this, overrides
/// what it translates and is handed to <see cref="Strings.Use"/> beside the one for
/// <see cref="HultUIStrings"/>. See docs/LOCALIZATION.md.
/// </summary>
public class DiagramStrings : StringTable
{
    private static DiagramStrings s_current = new();

    /// <summary>The table in use. Read it each time the text is shown, not once: the app may change it
    /// while it runs.</summary>
    public static DiagramStrings Current => Volatile.Read(ref s_current);

    /// <inheritdoc/>
    protected internal sealed override void Install() => Volatile.Write(ref s_current, this);

    /// <summary>The diagram's own name when the app gives it none.</summary>
    public virtual string Diagram => "Diagram";

    /// <summary>
    /// Part of a node's description: the nodes its edges go to, heaviest first. Each has its label, and
    /// after it the number of edges when there are several. <paramref name="more"/> is how many are left
    /// out, 0 for none.
    /// </summary>
    public virtual string EdgesTo(IReadOnlyList<string> nodes, int more) => $"To: {List(nodes, more)}.";

    /// <summary>The same for the nodes whose edges come to it.</summary>
    public virtual string EdgesFrom(IReadOnlyList<string> nodes, int more) => $"From: {List(nodes, more)}.";

    private static string List(IReadOnlyList<string> nodes, int more)
    {
        string list = string.Join("; ", nodes);
        return more > 0 ? string.Create(CultureInfo.InvariantCulture, $"{list}; and {more} more") : list;
    }
}
