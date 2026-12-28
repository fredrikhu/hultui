using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Lattice.Core;
using Lattice.Core.Reading;
using Lattice.Tests.Fixture;
using Xunit;

namespace Lattice.Tests;

/// <summary>The assembly reader on this assembly's fixture types, on Lattice.Core beside it, and
/// on the core library, plus its cache.</summary>
public sealed class ReaderTests
{
    private static readonly string Tests = typeof(ReaderTests).Assembly.Location;
    private static readonly string Core = typeof(TypeGraph).Assembly.Location;

    private static TypeGraph ReadBoth() => new AssemblyReader().Read([Tests, Core]).Graph;

    private static TypeNode Type(TypeGraph g, string fullName, string assembly = "Lattice.Tests") =>
        g.Find(assembly, fullName) ?? throw new Xunit.Sdk.XunitException($"{fullName} is not in the graph");

    private static (RefKind Kinds, int Count) Edge(TypeGraph g, string from, string to, string toAssembly = "Lattice.Tests") =>
        g.Between(Type(g, from), Type(g, to, toAssembly));

    private const string F = "Lattice.Tests.Fixture.";

    [Fact]
    public void EachKindOfReference_IsFound()
    {
        var g = ReadBoth();
        Assert.True(Edge(g, F + "Circle", F + "Shape").Kinds.HasFlag(RefKind.Inherits));
        Assert.True(Edge(g, F + "Shape", F + "IShape").Kinds.HasFlag(RefKind.Implements));
        Assert.True(Edge(g, F + "Canvas", F + "Shape").Kinds.HasFlag(RefKind.Field)); // List<Shape>
        Assert.True(Edge(g, F + "Canvas", F + "Shape").Kinds.HasFlag(RefKind.Signature)); // Add(Shape)
        Assert.True(Edge(g, F + "Canvas", F + "Circle").Kinds.HasFlag(RefKind.Creates));
        Assert.True(Edge(g, F + "Point", F + "MarkerAttribute").Kinds.HasFlag(RefKind.Attribute));
        Assert.True(Edge(g, F + "Holder`1", F + "IShape").Kinds.HasFlag(RefKind.Signature)); // where T : IShape
        Assert.True(Edge(g, F + "Painted", F + "Canvas").Kinds.HasFlag(RefKind.Signature));
        var held = Edge(g, F + "UsesHolder", F + "Holder`1");
        Assert.True(held.Kinds.HasFlag(RefKind.Field) && held.Kinds.HasFlag(RefKind.Creates));
        Assert.True(Edge(g, F + "UsesHolder", F + "Circle").Kinds.HasFlag(RefKind.Field)); // a type argument
        Assert.True(Edge(g, F + "Hidden", F + "Size").Kinds.HasFlag(RefKind.Uses)); // a local
        Assert.True(Edge(g, F + "Inner.Deep", F + "Canvas").Kinds.HasFlag(RefKind.Field));
    }

    [Fact]
    public void CompilerGeneratedTypes_FoldIntoTheirOwner()
    {
        var g = ReadBoth();
        // The lambda's closure, the async and the iterator state machines are Canvas's.
        Assert.True(Edge(g, F + "Canvas", F + "Shape").Kinds.HasFlag(RefKind.Calls)); // s => s.Area, in <>c
        Assert.True(Edge(g, F + "Canvas", F + "Counter").Kinds.HasFlag(RefKind.Calls)); // in <CountLaterAsync>d__
        Assert.True(Edge(g, F + "Canvas", F + "Circle").Kinds.HasFlag(RefKind.Uses)); // isinst, in <Circles>d__
        // No type the compiler made is a node of its own.
        Assert.DoesNotContain(g.Types, t => !t.IsExternal && (t.MetadataName.Contains('<') || t.Name.Contains("<>")));
        Assert.Null(g.Find("Lattice.Tests", "System.Runtime.CompilerServices.NullableAttribute"));
        Assert.Null(g.Find("Lattice.Tests", "Microsoft.CodeAnalysis.EmbeddedAttribute"));
    }

    [Fact]
    public void Types_HaveTheirKindNameAndVisibility()
    {
        var g = ReadBoth();
        Assert.Equal(TypeKind.Interface, Type(g, F + "IShape").Kind);
        Assert.Equal(TypeKind.Class, Type(g, F + "Shape").Kind);
        Assert.Equal(TypeKind.StaticClass, Type(g, F + "Counter").Kind);
        Assert.Equal(TypeKind.Record, Type(g, F + "Point").Kind);
        Assert.Equal(TypeKind.Struct, Type(g, F + "Size").Kind);
        Assert.Equal(TypeKind.Enum, Type(g, F + "Color").Kind);
        Assert.Equal(TypeKind.Delegate, Type(g, F + "Painted").Kind);
        var holder = Type(g, F + "Holder`1");
        Assert.Equal("Holder<T>", holder.Name);
        Assert.Equal("Lattice.Tests.Fixture.Holder<T>", holder.FullName);
        Assert.True(Type(g, F + "Canvas").IsPublic);
        Assert.False(Type(g, F + "Hidden").IsPublic);
    }

    [Fact]
    public void AReferenceIntoAnAssemblyRead_IsInside_AndOtherwiseExternal()
    {
        var both = ReadBoth();
        var inside = Type(both, "Lattice.Core.TypeGraph", "Lattice.Core");
        Assert.False(inside.IsExternal);
        Assert.True(both.Between(Type(both, F + "Graphed"), inside).Kinds.HasFlag(RefKind.Field));

        var alone = new AssemblyReader().Read([Tests]).Graph;
        var outside = Type(alone, "Lattice.Core.TypeGraph", "Lattice.Core");
        Assert.True(outside.IsExternal);
        Assert.Equal(TypeKind.External, outside.Kind);
        Assert.Single(alone.Assemblies);

        // The BCL is external, generic definitions named as C# writes them.
        var list = Assert.Single(alone.Types, t => t.IsExternal && t.MetadataName == "List`1");
        Assert.Equal("List<>", list.Name);
        Assert.True(alone.Between(Type(alone, F + "Canvas"), list).Kinds.HasFlag(RefKind.Field));
        var func = Assert.Single(alone.Types, t => t.IsExternal && t.MetadataName == "Func`2");
        Assert.Equal("Func<,>", func.Name); // the lambda's delegate
    }

    [Fact]
    public void TheIlWalk_ReadsEveryTokenOfTheCoreLibrary()
    {
        // Over 40,000 method bodies, in every shape the compiler and the runtime's own code make.
        var path = typeof(object).Assembly.Location;
        var bytes = File.ReadAllBytes(path);
        var contents = AssemblyScan.Read(path, ImmutableCollectionsMarshal.AsImmutableArray(bytes));
        Assert.Equal(0, contents.BadTokens);
        Assert.True(contents.MethodBodies > 30_000, $"{contents.MethodBodies} bodies");
        Assert.True(contents.Types.Length > 1_000);
        foreach (var dll in new[] { Tests, Core })
        {
            var c = AssemblyScan.Read(dll, ImmutableCollectionsMarshal.AsImmutableArray(File.ReadAllBytes(dll)));
            Assert.Equal(0, c.BadTokens);
        }
    }

    [Fact]
    public void TheOperandTable_MatchesTheRuntimes()
    {
        var wrong = new List<string>();
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var oc = (OpCode)f.GetValue(null)!;
            var expected = oc.OperandType switch
            {
                OperandType.InlineNone => Il.Operand.None,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => Il.Operand.Byte,
                OperandType.InlineVar => Il.Operand.Short,
                OperandType.InlineBrTarget or OperandType.InlineI or OperandType.ShortInlineR => Il.Operand.Int,
                OperandType.InlineI8 or OperandType.InlineR => Il.Operand.Long,
                OperandType.InlineSwitch => Il.Operand.Switch,
                _ => Il.Operand.Token,
            };
            if (Il.Of((ushort)oc.Value) != expected) wrong.Add($"{oc.Name}: {Il.Of((ushort)oc.Value)}, not {expected}");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public void TheGraph_IsTheSameEveryTime()
    {
        var a = ReadBoth();
        var b = ReadBoth();
        Assert.Equal(a.Types, b.Types);
        Assert.Equal(a.Edges, b.Edges);
    }

    [Fact]
    public void TheCache_KeepsAFileByPathSizeAndModuleId_NotItsTime()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "Some.dll");
        File.Copy(Core, path);
        var reader = new AssemblyReader();

        Assert.Equal("Lattice.Core", Assert.Single(reader.Read([path]).Graph.Assemblies).Name);
        reader.Read([path]);
        Assert.Equal((1, 1), (reader.Cache.Misses, reader.Cache.Hits));

        // Another assembly at the same path, given the old file's time, as a copy keeps it.
        var time = File.GetLastWriteTimeUtc(path);
        File.Copy(Tests, path, overwrite: true);
        File.SetLastWriteTimeUtc(path, time);
        Assert.Equal("Lattice.Tests", Assert.Single(reader.Read([path]).Graph.Assemblies).Name);
        Assert.Equal(2, reader.Cache.Misses);
    }

    [Fact]
    public void WhatCannotBeRead_IsAProblem_AndTheRestIsRead()
    {
        using var dir = new TempDir();
        var text = Path.Combine(dir.Path, "Native.dll");
        File.WriteAllText(text, "not a portable executable");
        var twin = Path.Combine(dir.Path, "Twin.dll");
        File.Copy(Core, twin);

        var result = new AssemblyReader().Read([Core, text, twin, Path.Combine(dir.Path, "Missing.dll")]);
        Assert.Equal(["Lattice.Core"], result.Graph.Assemblies.Select(a => a.Name));
        Assert.Contains(result.NotAssemblies, p => p.Subject == text);
        Assert.DoesNotContain(result.Problems, p => p.Subject == text);
        Assert.Contains(result.Problems, p => p.Subject == twin && p.Message.Contains("another assembly named Lattice.Core"));
        Assert.Contains(result.Problems, p => p.Subject.EndsWith("Missing.dll", StringComparison.Ordinal));
    }

    [Fact]
    public void ACancelledRead_Stops()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => new AssemblyReader().Read([Tests, Core], cancel.Token));
    }
}

/// <summary>A folder deleted when the test ends.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lattice-tests-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, string content)
    {
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relative));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
