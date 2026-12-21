namespace Lattice.Core.Views;

/// <summary>
/// What a view shows of a type graph (plan 23 §1.1): what is left out, which namespaces are
/// containers, which containers are collapsed, which kinds of reference are drawn. Items are named
/// by the ids <see cref="ViewIds"/> makes.
/// </summary>
public sealed record ViewSettings
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Assemblies, namespaces and types left out (unchecked in the tree). A namespace left
    /// out takes its own types with it, not the namespaces below it: the tree lists them apart.</summary>
    public IReadOnlySet<string> Excluded { get; init; } = None;

    /// <summary>Namespaces drawn as containers. One that is not folds its types into the nearest
    /// containing one, or its assembly. An assembly is always a container.</summary>
    public IReadOnlySet<string> Containers { get; init; } = None;

    /// <summary>Containers drawn as one node, everything in them folded into it.</summary>
    public IReadOnlySet<string> Collapsed { get; init; } = None;

    /// <summary>The kinds of reference drawn as edges.</summary>
    public RefKind Kinds { get; init; } = RefKind.All;

    /// <summary>Whether types outside the assemblies read are drawn, one node per assembly.</summary>
    public bool ShowExternal { get; init; }

    /// <summary>
    /// Where a new solution starts: every namespace a container, the outermost ones in each
    /// assembly collapsed, so each assembly shows its namespaces as nodes; nothing external.
    /// </summary>
    public static ViewSettings Initial(TypeGraph graph)
    {
        var containers = new HashSet<string>(StringComparer.Ordinal);
        var collapsed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asm in graph.Assemblies)
        {
            var spaces = graph.Types.Where(t => !t.IsExternal && t.Assembly == asm.Name)
                .Select(t => t.Namespace).Where(ns => Namespaces.IsContainer(asm.Name, ns)).ToHashSet(StringComparer.Ordinal);
            foreach (var ns in spaces)
            {
                containers.Add(ViewIds.Namespace(asm.Name, ns));
                if (Namespaces.Parent(asm.Name, ns, spaces.Contains) is null) collapsed.Add(ViewIds.Namespace(asm.Name, ns));
            }
        }
        return new ViewSettings { Containers = containers, Collapsed = collapsed };
    }

    /// <summary>These settings with <paramref name="id"/> left out, or put back.</summary>
    public ViewSettings Exclude(string id, bool excluded = true) => this with { Excluded = Toggle(Excluded, id, excluded) };

    /// <summary>These settings with namespace <paramref name="id"/> a container, or not.</summary>
    public ViewSettings Container(string id, bool container = true) => this with { Containers = Toggle(Containers, id, container) };

    /// <summary>These settings with container <paramref name="id"/> collapsed, or expanded.</summary>
    public ViewSettings Collapse(string id, bool collapsed = true) => this with { Collapsed = Toggle(Collapsed, id, collapsed) };

    /// <summary>Equal when they hold the same ids and the same choices, whichever sets hold them.</summary>
    public bool Equals(ViewSettings? other) =>
        other is not null && Kinds == other.Kinds && ShowExternal == other.ShowExternal
        && Excluded.SetEquals(other.Excluded) && Containers.SetEquals(other.Containers) && Collapsed.SetEquals(other.Collapsed);

    public override int GetHashCode()
    {
        // Order-free: the sum of each id's hash, so equal sets hash alike whatever their order.
        static int Sum(IReadOnlySet<string> set)
        {
            int h = set.Count;
            foreach (var id in set) h += StringComparer.Ordinal.GetHashCode(id);
            return h;
        }
        return HashCode.Combine(Sum(Excluded), Sum(Containers), Sum(Collapsed), Kinds, ShowExternal);
    }

    private static IReadOnlySet<string> Toggle(IReadOnlySet<string> set, string id, bool present)
    {
        if (set.Contains(id) == present) return set;
        var copy = new HashSet<string>(set, StringComparer.Ordinal);
        if (present) copy.Add(id);
        else copy.Remove(id);
        return copy;
    }
}

/// <summary>The ids views and settings name things by.</summary>
public static class ViewIds
{
    public static string Assembly(string assembly) => "asm:" + assembly;

    public static string Namespace(string assembly, string ns) => "ns:" + assembly + "/" + ns;

    public static string Type(TypeNode type) => type.IsExternal ? External(type.Assembly) : "type:" + type.Key;

    /// <summary>An assembly that was not read: its types are one node.</summary>
    public static string External(string assembly) => "ext:" + assembly;

    /// <summary>In a drill-down view, the rest of what lies outside in one frame (or at the top
    /// level, for null), summed into one node.</summary>
    public static string Others(string? container) => "more:" + container;

    /// <summary>The assembly an id names or belongs to; the id itself when it is not one of these.</summary>
    public static string AssemblyOf(string id)
    {
        int colon = id.IndexOf(':');
        if (colon < 0) return id;
        var rest = id[(colon + 1)..];
        int end = id[..colon] switch
        {
            "ns" => rest.IndexOf('/'),
            "type" => rest.IndexOf('|'),
            _ => -1,
        };
        return end < 0 ? rest : rest[..end];
    }
}

/// <summary>Namespaces as containers inside an assembly.</summary>
internal static class Namespaces
{
    /// <summary>Whether <paramref name="ns"/> can be a container of its own: not the global one,
    /// and not the one named as its assembly, whose types sit in the assembly's own frame.</summary>
    public static bool IsContainer(string assembly, string ns) => ns.Length > 0 && ns != assembly;

    /// <summary>The nearest of <paramref name="ns"/>'s enclosing namespaces that
    /// <paramref name="isMarked"/> accepts (HultUI.Core.Layout → HultUI.Core), or null for the
    /// assembly.</summary>
    public static string? Parent(string assembly, string ns, Func<string, bool> isMarked)
    {
        for (int dot = ns.LastIndexOf('.'); dot > 0; dot = ns.LastIndexOf('.', dot - 1))
        {
            var p = ns[..dot];
            if (IsContainer(assembly, p) && isMarked(p)) return p;
        }
        return null;
    }

    /// <summary>A container's title within its parent: HultUI.Core.Layout under HultUI.Core is
    /// "Layout"; one that does not start with its parent's name keeps its full name.</summary>
    public static string Title(string ns, string parentName) =>
        ns.Length > parentName.Length + 1 && ns.StartsWith(parentName, StringComparison.Ordinal) && ns[parentName.Length] == '.'
            ? ns[(parentName.Length + 1)..]
            : ns;
}
