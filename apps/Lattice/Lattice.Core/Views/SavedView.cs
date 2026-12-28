namespace Lattice.Core.Views;

/// <summary>
/// A view as it is written to disk (plan 23 §1.1): the settings, the drill path, and which
/// assemblies the solution had then, so that one added since starts as a first view would have it.
/// Plain arrays and numbers, for a source-generated serializer.
/// </summary>
public sealed class SavedView
{
    public string[] Excluded { get; set; } = [];

    public string[] Containers { get; set; } = [];

    public string[] Collapsed { get; set; } = [];

    /// <summary>The <see cref="RefKind"/> flags drawn.</summary>
    public int Kinds { get; set; } = (int)RefKind.All;

    public bool ShowExternal { get; set; }

    /// <summary>The containers drilled into, outermost first.</summary>
    public string[] Drill { get; set; } = [];

    /// <summary>The assemblies read when it was saved.</summary>
    public string[] Assemblies { get; set; } = [];

    public static SavedView From(ViewSettings view, IReadOnlyList<string> drill, TypeGraph graph) => new()
    {
        Excluded = Sorted(view.Excluded),
        Containers = Sorted(view.Containers),
        Collapsed = Sorted(view.Collapsed),
        Kinds = (int)view.Kinds,
        ShowExternal = view.ShowExternal,
        Drill = [.. drill],
        Assemblies = [.. graph.Assemblies.Select(a => a.Name)],
    };

    /// <summary>
    /// The settings saved, for <paramref name="graph"/>: what it says of assemblies it knew, and
    /// <paramref name="fresh"/>'s containers, collapsed containers and what it leaves out for the
    /// ones it did not.
    /// Ids of things gone since name nothing, and do nothing.
    /// </summary>
    public ViewSettings ToSettings(ViewSettings fresh)
    {
        var known = Assemblies.ToHashSet(StringComparer.Ordinal);
        bool New(string id) => !known.Contains(ViewIds.AssemblyOf(id));
        return new ViewSettings
        {
            Excluded = Set(Excluded.Concat(fresh.Excluded.Where(New))),
            Containers = Set(Containers.Concat(fresh.Containers.Where(New))),
            Collapsed = Set(Collapsed.Concat(fresh.Collapsed.Where(New))),
            Kinds = (RefKind)Kinds & RefKind.All,
            ShowExternal = ShowExternal,
        };
    }

    private static string[] Sorted(IReadOnlySet<string> set) => [.. set.Order(StringComparer.Ordinal)];

    private static HashSet<string> Set(IEnumerable<string> ids) => new(ids.Where(id => id is not null), StringComparer.Ordinal);
}

/// <summary>A view saved under a name.</summary>
public sealed class NamedView
{
    public string Name { get; set; } = "";

    public SavedView View { get; set; } = new();
}

/// <summary>What is saved for one solution: the view it was left in, and the views saved by name.</summary>
public sealed class SolutionViews
{
    /// <summary>The solution, project or folder, as it was opened.</summary>
    public string Source { get; set; } = "";

    public SavedView? Last { get; set; }

    public List<NamedView> Named { get; set; } = [];
}
