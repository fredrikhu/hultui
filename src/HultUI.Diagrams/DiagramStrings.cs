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

    /// <summary>Spoken name of the buttons in the diagram's corner, as a group.</summary>
    public virtual string ViewButtons => "Zoom and pan";

    /// <summary>A button in the diagram's corner: its tooltip, before its key, and its spoken name.</summary>
    public virtual string ZoomIn => "Zoom in";
    /// <inheritdoc cref="ZoomIn"/>
    public virtual string ZoomOut => "Zoom out";
    /// <summary>The same for the one that shows the whole diagram.</summary>
    public virtual string Fit => "Fit to view";
    /// <summary>The same for the one that shows more of what is to the left.</summary>
    public virtual string PanLeft => "Pan left";
    /// <summary>The same to the right.</summary>
    public virtual string PanRight => "Pan right";
    /// <summary>The same above.</summary>
    public virtual string PanUp => "Pan up";
    /// <summary>The same below.</summary>
    public virtual string PanDown => "Pan down";

    /// <summary>
    /// Part of a node's description: the nodes its edges go to, heaviest first. Each has its label, and
    /// after it the number of edges when there are several. <paramref name="more"/> is how many are left
    /// out, 0 for none.
    /// </summary>
    public virtual string EdgesTo(IReadOnlyList<string> nodes, int more) => $"To: {List(nodes, more)}.";

    /// <summary>The same for the nodes whose edges come to it.</summary>
    public virtual string EdgesFrom(IReadOnlyList<string> nodes, int more) => $"From: {List(nodes, more)}.";

    /// <summary>Spoken name of an edge the keys are on that goes from its node to <paramref name="node"/>:
    /// the other node's label, and after it the number of edges when there are several.</summary>
    public virtual string EdgeTo(string node) => $"To {node}";

    /// <summary>The same for one that comes to its node from <paramref name="node"/>.</summary>
    public virtual string EdgeFrom(string node) => $"From {node}";

    /// <summary>Said after an edge's name: which of its node's edges it is, from 1.</summary>
    public virtual string EdgePlace(int place, int count) =>
        string.Create(CultureInfo.InvariantCulture, $"Edge {place} of {count}.");

    /// <summary>Said when the keys ask for the next edge of a node that has none.</summary>
    public virtual string NoEdges => "No edges";

    private static string List(IReadOnlyList<string> nodes, int more)
    {
        string list = string.Join("; ", nodes);
        return more > 0 ? string.Create(CultureInfo.InvariantCulture, $"{list}; and {more} more") : list;
    }
}
