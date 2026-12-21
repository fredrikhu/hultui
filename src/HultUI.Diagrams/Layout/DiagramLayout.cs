using HultUI.Core.Primitives;

namespace HultUI.Diagrams.Layout;

/// <summary>The sizes placement works from: each node's element, and each container's title, as the
/// surface measured them.</summary>
public sealed class DiagramSizes(IReadOnlyDictionary<string, Size> nodes, IReadOnlyDictionary<string, Size> titles)
{
    /// <summary>A node's size when it has not been measured.</summary>
    public static Size DefaultNode { get; } = new(120, 32);

    public Size Node(string id) => nodes.TryGetValue(id, out var s) ? s : DefaultNode;

    public Size Title(string id) => titles.TryGetValue(id, out var s) ? s : Size.Zero;
}

/// <summary>
/// Where everything in a view goes, in the diagram's own space: y grows down, the top left of
/// <see cref="Size"/> is (0, 0).
/// </summary>
public sealed class DiagramLayout
{
    public DiagramLayout(IReadOnlyDictionary<string, Rect> nodes, IReadOnlyDictionary<string, Rect> containers,
        IReadOnlyDictionary<string, Rect> titles, Size size, IReadOnlyList<bool> skeleton)
    {
        Nodes = nodes;
        Containers = containers;
        Titles = titles;
        Size = size;
        Skeleton = skeleton;
    }

    /// <summary>Each node's box.</summary>
    public IReadOnlyDictionary<string, Rect> Nodes { get; }

    /// <summary>Each container's frame, its title inside it at the top.</summary>
    public IReadOnlyDictionary<string, Rect> Containers { get; }

    /// <summary>Where each container's title goes, inside its frame.</summary>
    public IReadOnlyDictionary<string, Rect> Titles { get; }

    /// <summary>The size of the whole: every box is inside it.</summary>
    public Size Size { get; }

    /// <summary>For each of the view's edges, in order, whether placement followed it; the others are
    /// drawn faded.</summary>
    public IReadOnlyList<bool> Skeleton { get; }
}

/// <summary>
/// Places a view's nodes and containers. <see cref="LayeredPlacement"/> is the surface's own;
/// another (ELK, say) can be tried behind this without changing the surface (DIAGRAMS.md §4).
/// </summary>
public interface IDiagramPlacement
{
    /// <summary>Places <paramref name="view"/>. Called on the UI thread when the view or a size
    /// changes, so it should take tens of milliseconds, not seconds.</summary>
    DiagramLayout Place(DiagramView view, DiagramSizes sizes);

    /// <summary>
    /// Places <paramref name="after"/> by changing <paramref name="placed"/>, the layout of
    /// <paramref name="before"/>, only where the two differ, so the rest of the picture stays where
    /// the user saw it (DIAGRAMS.md §4, steps 2 and 3). Null when the change is not one it can make
    /// in place: the surface then calls <see cref="Place"/>. None by default.
    /// </summary>
    DiagramLayout? Update(DiagramView before, DiagramLayout placed, DiagramView after, DiagramSizes sizes) => null;
}
