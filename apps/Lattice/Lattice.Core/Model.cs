namespace Lattice.Core;

/// <summary>What one reference from a type to another is (plan 23 §1.1). An edge of a view carries
/// every kind summed into it; the type graph keeps one count per kind.</summary>
[Flags]
public enum RefKind
{
    None = 0,
    /// <summary>The base class.</summary>
    Inherits = 1,
    /// <summary>An interface it implements.</summary>
    Implements = 2,
    /// <summary>A field's type.</summary>
    Field = 4,
    /// <summary>A parameter, return, property or generic constraint type.</summary>
    Signature = 8,
    /// <summary>An attribute's type.</summary>
    Attribute = 16,
    /// <summary>A method called in a body: <c>call</c>, <c>callvirt</c>, <c>ldftn</c>, …</summary>
    Calls = 32,
    /// <summary>An object or array made in a body: <c>newobj</c>, <c>newarr</c>.</summary>
    Creates = 64,
    /// <summary>Any other use in a body: fields read or written, casts, <c>typeof</c>, boxing, locals.</summary>
    Uses = 128,

    All = Inherits | Implements | Field | Signature | Attribute | Calls | Creates | Uses,
}

/// <summary>What sort of type a node is.</summary>
public enum TypeKind
{
    Class,
    StaticClass,
    Record,
    Struct,
    Interface,
    Enum,
    Delegate,
    /// <summary>In an assembly that was not read: only its name is known.</summary>
    External,
}

/// <summary>An assembly that was read.</summary>
/// <param name="Name">Its simple name, which references across assemblies match on.</param>
/// <param name="Path">The file it was read from.</param>
/// <param name="Mvid">The module's version id: a rebuild that changed anything changes it.</param>
public sealed record AssemblyInfo(string Name, string Path, Guid Mvid, Version Version, int TypeCount)
{
    /// <summary>The simple names of the assemblies it references.</summary>
    public IReadOnlyList<string> References { get; init; } = [];
}

/// <summary>What an assembly is for, as <see cref="Views.AssemblyRoles"/> tells it.</summary>
public enum AssemblyRole
{
    /// <summary>Anything that is not one of the others.</summary>
    Code,
    Test,
    Benchmark,
    Sample,
}

/// <summary>
/// A top-level type. Nested and compiler-generated types fold into the type that declares them,
/// generic instantiations into their definition (plan 23 §4.1).
/// </summary>
/// <param name="Id">Its index in <see cref="TypeGraph.Types"/>.</param>
/// <param name="Namespace">"" for the global namespace.</param>
/// <param name="Name">The name as written in C#: <c>TableView&lt;T&gt;</c>, <c>List&lt;&gt;</c> for an
/// external one, whose parameter names are not known.</param>
/// <param name="MetadataName">The name in metadata: <c>TableView`1</c>.</param>
public sealed record TypeNode(int Id, string Assembly, string Namespace, string Name, string MetadataName, TypeKind Kind, bool IsPublic)
{
    /// <summary>In an assembly that was not read (the BCL, a NuGet package).</summary>
    public bool IsExternal => Kind == TypeKind.External;

    /// <summary>The namespace and name: <c>HultUI.Core.Builders.TableView&lt;T&gt;</c>.</summary>
    public string FullName => Namespace.Length == 0 ? Name : Namespace + "." + Name;

    /// <summary>What identifies it across a load: <c>HultUI.Core|HultUI.Core.Builders.TableView`1</c>.</summary>
    public string Key => TypeGraph.KeyOf(Assembly, Namespace, MetadataName);
}

/// <summary>References of one kind from one type to another, counted.</summary>
public readonly record struct TypeEdge(int From, int To, RefKind Kind, int Count);

/// <summary>Something that went wrong in a load, which the rest of it did not depend on.</summary>
/// <param name="Subject">The file or project it is about.</param>
public sealed record Problem(string Subject, string Message);

/// <summary>
/// The types of a set of assemblies and every reference between them. References to types in
/// assemblies that were not read point at external nodes (<see cref="TypeKind.External"/>).
/// </summary>
public sealed class TypeGraph
{
    private readonly Dictionary<string, int> _byKey;

    internal TypeGraph(IReadOnlyList<AssemblyInfo> assemblies, IReadOnlyList<TypeNode> types, IReadOnlyList<TypeEdge> edges)
    {
        Assemblies = assemblies;
        Types = types;
        Edges = edges;
        _byKey = new Dictionary<string, int>(types.Count, StringComparer.Ordinal);
        foreach (var t in types) _byKey[t.Key] = t.Id;
    }

    public static TypeGraph Empty { get; } = new([], [], []);

    /// <summary>The assemblies read, in the order they were given.</summary>
    public IReadOnlyList<AssemblyInfo> Assemblies { get; }

    /// <summary>The read types first, by assembly; then the external ones.</summary>
    public IReadOnlyList<TypeNode> Types { get; }

    /// <summary>Ordered by source, target, kind; one per kind between two types.</summary>
    public IReadOnlyList<TypeEdge> Edges { get; }

    /// <summary>The type with this key (<see cref="TypeNode.Key"/>), or null.</summary>
    public TypeNode? Find(string key) => _byKey.TryGetValue(key, out var id) ? Types[id] : null;

    /// <summary>The type <paramref name="fullName"/> (metadata name: <c>List`1</c>) in
    /// <paramref name="assembly"/>, or null.</summary>
    public TypeNode? Find(string assembly, string fullName)
    {
        int dot = fullName.LastIndexOf('.');
        return Find(dot < 0 ? KeyOf(assembly, "", fullName) : KeyOf(assembly, fullName[..dot], fullName[(dot + 1)..]));
    }

    /// <summary>The references from <paramref name="from"/> to <paramref name="to"/>: every kind
    /// seen, and how many in all.</summary>
    public (RefKind Kinds, int Count) Between(TypeNode from, TypeNode to)
    {
        RefKind kinds = 0;
        int count = 0;
        foreach (var e in Edges)
            if (e.From == from.Id && e.To == to.Id)
            {
                kinds |= e.Kind;
                count += e.Count;
            }
        return (kinds, count);
    }

    internal static string KeyOf(string assembly, string ns, string metadataName) =>
        ns.Length == 0 ? assembly + "|" + metadataName : assembly + "|" + ns + "." + metadataName;
}
