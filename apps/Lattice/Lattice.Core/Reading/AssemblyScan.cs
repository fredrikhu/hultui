using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Lattice.Core.Reading;

/// <summary>A file that is not a .NET assembly at all: a native library, or not even a PE file.</summary>
internal sealed class NotAnAssemblyException(string message) : BadImageFormatException(message);

/// <summary>A type an assembly defines, before it is given an id.</summary>
internal readonly record struct LocalType(string Namespace, string MetadataName, string Name, TypeKind Kind, bool IsPublic);

/// <summary>A type a reference points at, by name: resolved against the other assemblies when the
/// graph is put together.</summary>
internal readonly record struct TargetName(string Assembly, string Namespace, string MetadataName);

/// <summary>References of one kind from one of the assembly's types to one target.</summary>
internal readonly record struct LocalReference(int From, int Target, RefKind Kind, int Count);

/// <summary>What one assembly holds: its types and their references, the targets by name. Kept in
/// the cache, so it does not depend on what else was read with it.</summary>
internal sealed class AssemblyContents
{
    public required AssemblyInfo Info { get; init; }
    public required LocalType[] Types { get; init; }
    public required TargetName[] Targets { get; init; }
    public required LocalReference[] References { get; init; }
    public int MethodBodies { get; init; }
    public int SkippedCompilerGenerated { get; init; }
    public int BadTokens { get; init; }
    public bool IsReferenceAssembly { get; init; }
}

/// <summary>
/// Reads one assembly's types and the references between them and to other types (plan 23 §4.1):
/// base types and interfaces, field, signature and constraint types, attributes, and the tokens
/// in method bodies. Nested and compiler-generated types fold into their top-level type.
/// </summary>
internal sealed class AssemblyScan
{
    private readonly PEReader _pe;
    private readonly MetadataReader _md;
    private readonly string _assembly;
    private readonly Dictionary<TypeDefinitionHandle, int> _ownerOfDef = new();
    private readonly Dictionary<string, int> _localByName = new(StringComparer.Ordinal);
    private readonly List<LocalType> _types = new();
    private readonly Dictionary<TargetName, int> _targetIndex = new();
    private readonly List<TargetName> _targets = new();
    private readonly Dictionary<(int From, int Target, RefKind Kind), int> _refs = new();
    private readonly TypeCollector _collector;
    private int _skipped, _badTokens, _bodies;

    // The reference being collected: from which type, of which kind.
    private int _from;
    private RefKind _kind;

    private AssemblyScan(PEReader pe, MetadataReader md)
    {
        _pe = pe;
        _md = md;
        _assembly = md.GetString(md.GetAssemblyDefinition().Name);
        _collector = new TypeCollector(this);
    }

    /// <summary>Reads <paramref name="bytes"/>, the file at <paramref name="path"/>. Throws
    /// <see cref="BadImageFormatException"/> for a file that is not a .NET assembly.</summary>
    public static AssemblyContents Read(string path, ImmutableArray<byte> bytes, CancellationToken cancel = default)
    {
        using var pe = new PEReader(bytes);
        var md = MetadataOf(pe);
        return new AssemblyScan(pe, md).Run(path, cancel);
    }

    /// <summary>The module version id of an assembly's bytes, without reading the rest.</summary>
    public static Guid MvidOf(ImmutableArray<byte> bytes)
    {
        using var pe = new PEReader(bytes);
        var md = MetadataOf(pe);
        return md.GetGuid(md.GetModuleDefinition().Mvid);
    }

    private static MetadataReader MetadataOf(PEReader pe)
    {
        bool managed;
        try { managed = pe.HasMetadata; }
        catch (BadImageFormatException) { throw new NotAnAssemblyException("not a .NET assembly, nor any program file"); }
        if (!managed) throw new NotAnAssemblyException("not a .NET assembly: a native library");
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly) throw new BadImageFormatException("a module, not an assembly");
        return md;
    }

    private AssemblyContents Run(string path, CancellationToken cancel)
    {
        // Nodes first, so every owner exists before references are read.
        foreach (var h in _md.TypeDefinitions)
        {
            var td = _md.GetTypeDefinition(h);
            if (!td.GetDeclaringType().IsNil) continue;
            OwnerOf(h);
        }

        bool referenceAssembly = false;
        foreach (var ah in _md.GetAssemblyDefinition().GetCustomAttributes())
            if (AttributeTypeName(ah) == "System.Runtime.CompilerServices.ReferenceAssemblyAttribute") referenceAssembly = true;

        int seen = 0;
        foreach (var h in _md.TypeDefinitions)
        {
            if ((++seen & 63) == 0) cancel.ThrowIfCancellationRequested();
            int from = OwnerOf(h);
            if (from < 0) continue;
            var td = _md.GetTypeDefinition(h);

            if (!td.BaseType.IsNil) Collect(from, td.BaseType, RefKind.Inherits);
            foreach (var ih in td.GetInterfaceImplementations())
                Collect(from, _md.GetInterfaceImplementation(ih).Interface, RefKind.Implements);
            foreach (var ah in td.GetCustomAttributes()) CollectAttribute(from, ah);
            CollectConstraints(from, td.GetGenericParameters());

            foreach (var fh in td.GetFields())
            {
                var fd = _md.GetFieldDefinition(fh);
                Decode(from, RefKind.Field, () => fd.DecodeSignature(_collector, null));
                foreach (var ah in fd.GetCustomAttributes()) CollectAttribute(from, ah);
            }
            foreach (var ph in td.GetProperties())
            {
                var pd = _md.GetPropertyDefinition(ph);
                Decode(from, RefKind.Signature, () => pd.DecodeSignature(_collector, null));
                foreach (var ah in pd.GetCustomAttributes()) CollectAttribute(from, ah);
            }
            foreach (var mh in td.GetMethods())
            {
                var m = _md.GetMethodDefinition(mh);
                Decode(from, RefKind.Signature, () => m.DecodeSignature(_collector, null));
                foreach (var ah in m.GetCustomAttributes()) CollectAttribute(from, ah);
                foreach (var ph in m.GetParameters())
                    foreach (var ah in _md.GetParameter(ph).GetCustomAttributes()) CollectAttribute(from, ah);
                CollectConstraints(from, m.GetGenericParameters());
                if (m.RelativeVirtualAddress != 0)
                {
                    MethodBodyBlock body;
                    try { body = _pe.GetMethodBody(m.RelativeVirtualAddress); }
                    catch (BadImageFormatException) { _badTokens++; continue; }
                    ScanBody(from, body);
                }
            }
        }

        var refs = new LocalReference[_refs.Count];
        int i = 0;
        foreach (var ((f, t, k), n) in _refs) refs[i++] = new LocalReference(f, t, k, n);
        Array.Sort(refs, static (a, b) => a.From != b.From ? a.From.CompareTo(b.From)
            : a.Target != b.Target ? a.Target.CompareTo(b.Target) : a.Kind.CompareTo(b.Kind));

        var def = _md.GetAssemblyDefinition();
        return new AssemblyContents
        {
            Info = new AssemblyInfo(_assembly, path, _md.GetGuid(_md.GetModuleDefinition().Mvid), def.Version, _types.Count)
            {
                References = [.. _md.AssemblyReferences.Select(h => _md.GetString(_md.GetAssemblyReference(h).Name))],
            },
            Types = [.. _types],
            Targets = [.. _targets],
            References = refs,
            MethodBodies = _bodies,
            SkippedCompilerGenerated = _skipped,
            BadTokens = _badTokens,
            IsReferenceAssembly = referenceAssembly,
        };
    }

    // ── Owners ──

    /// <summary>The index of the top-level type <paramref name="h"/> folds into, or -1 to leave it out.</summary>
    private int OwnerOf(TypeDefinitionHandle h)
    {
        if (_ownerOfDef.TryGetValue(h, out var cached)) return cached;
        var td = _md.GetTypeDefinition(h);
        int owner;
        var declaring = td.GetDeclaringType();
        if (!declaring.IsNil) owner = OwnerOf(declaring);
        else if (IsCompilerGenerated(td))
        {
            _skipped++;
            owner = -1;
        }
        else
        {
            string ns = _md.GetString(td.Namespace), name = _md.GetString(td.Name);
            string key = ns.Length == 0 ? name : ns + "." + name;
            if (!_localByName.TryGetValue(key, out owner))
            {
                owner = _types.Count;
                _localByName[key] = owner;
                _types.Add(new LocalType(ns, name, DisplayName(name, td), KindOf(td), (td.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public));
            }
        }
        _ownerOfDef[h] = owner;
        return owner;
    }

    /// <summary><c>&lt;Module&gt;</c>, <c>&lt;PrivateImplementationDetails&gt;</c>, anonymous types,
    /// the attributes the compiler embeds (<c>NullableAttribute</c> and the like). Not a top-level
    /// program's <c>Program</c>, which the compiler marks as generated too.</summary>
    private bool IsCompilerGenerated(TypeDefinition td)
    {
        if (_md.GetString(td.Name).StartsWith('<')) return true;
        bool generated = false;
        foreach (var ah in td.GetCustomAttributes())
            if (AttributeTypeName(ah) is "System.Runtime.CompilerServices.CompilerGeneratedAttribute" or "Microsoft.CodeAnalysis.EmbeddedAttribute")
                generated = true;
        if (!generated) return false;
        foreach (var mh in td.GetMethods())
            if (_md.GetString(_md.GetMethodDefinition(mh).Name) == "<Main>$") return false;
        return true;
    }

    private string? AttributeTypeName(CustomAttributeHandle ah)
    {
        var ctor = _md.GetCustomAttribute(ah).Constructor;
        EntityHandle parent = ctor.Kind switch
        {
            HandleKind.MemberReference => _md.GetMemberReference((MemberReferenceHandle)ctor).Parent,
            HandleKind.MethodDefinition => _md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(),
            _ => default,
        };
        return parent.Kind switch
        {
            HandleKind.TypeReference => FullName(_md.GetTypeReference((TypeReferenceHandle)parent)),
            HandleKind.TypeDefinition => FullName(_md.GetTypeDefinition((TypeDefinitionHandle)parent)),
            _ => null,
        };
    }

    private string FullName(TypeReference tr) => Join(_md.GetString(tr.Namespace), _md.GetString(tr.Name));

    private string FullName(TypeDefinition td) => Join(_md.GetString(td.Namespace), _md.GetString(td.Name));

    private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

    // ── Targets ──

    internal int TargetOf(TypeDefinitionHandle h)
    {
        int owner = OwnerOf(h);
        if (owner < 0) return -1;
        var t = _types[owner];
        return Target(new TargetName(_assembly, t.Namespace, t.MetadataName));
    }

    internal int TargetOf(TypeReferenceHandle h)
    {
        var tr = _md.GetTypeReference(h);
        var scope = tr.ResolutionScope;
        switch (scope.Kind)
        {
            case HandleKind.TypeReference:
                return TargetOf((TypeReferenceHandle)scope); // nested: its top-level type
            case HandleKind.AssemblyReference:
                var asm = _md.GetString(_md.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);
                return Target(new TargetName(Facade(asm), _md.GetString(tr.Namespace), _md.GetString(tr.Name)));
            case HandleKind.ModuleDefinition:
            case HandleKind.ModuleReference:
                string ns = _md.GetString(tr.Namespace), name = _md.GetString(tr.Name);
                return _localByName.TryGetValue(Join(ns, name), out _) ? Target(new TargetName(_assembly, ns, name)) : -1;
            default:
                return -1; // an exported type: rare, and not worth a lookup
        }
    }

    /// <summary>The core library goes by several reference names; what matters is that it is the BCL's.</summary>
    private static string Facade(string asm) =>
        asm is "System.Runtime" or "netstandard" or "mscorlib" or "System.Private.CoreLib" ? "System.Runtime" : asm;

    private int Target(TargetName name)
    {
        if (_targetIndex.TryGetValue(name, out var i)) return i;
        i = _targets.Count;
        _targets.Add(name);
        _targetIndex[name] = i;
        return i;
    }

    // ── Collecting ──

    internal void Sink(int target)
    {
        if (target < 0 || _from < 0) return;
        var key = (_from, target, _kind);
        _refs[key] = _refs.GetValueOrDefault(key) + 1;
    }

    private void Collect(int from, EntityHandle h, RefKind kind)
    {
        _from = from;
        _kind = kind;
        switch (h.Kind)
        {
            case HandleKind.TypeDefinition: Sink(TargetOf((TypeDefinitionHandle)h)); break;
            case HandleKind.TypeReference: Sink(TargetOf((TypeReferenceHandle)h)); break;
            case HandleKind.TypeSpecification:
                try { _md.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(_collector, null); }
                catch (BadImageFormatException) { _badTokens++; }
                break;
        }
    }

    private void Decode(int from, RefKind kind, Action decode)
    {
        _from = from;
        _kind = kind;
        try { decode(); }
        catch (BadImageFormatException) { _badTokens++; }
    }

    private void CollectAttribute(int from, CustomAttributeHandle ah)
    {
        var ctor = _md.GetCustomAttribute(ah).Constructor;
        switch (ctor.Kind)
        {
            case HandleKind.MemberReference: Collect(from, _md.GetMemberReference((MemberReferenceHandle)ctor).Parent, RefKind.Attribute); break;
            case HandleKind.MethodDefinition: Collect(from, _md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(), RefKind.Attribute); break;
        }
    }

    private void CollectConstraints(int from, GenericParameterHandleCollection parameters)
    {
        foreach (var ph in parameters)
            foreach (var ch in _md.GetGenericParameter(ph).GetConstraints())
                Collect(from, _md.GetGenericParameterConstraint(ch).Type, RefKind.Signature);
    }

    private void CollectMember(int from, EntityHandle member, RefKind kind)
    {
        switch (member.Kind)
        {
            case HandleKind.MethodDefinition:
                Collect(from, _md.GetMethodDefinition((MethodDefinitionHandle)member).GetDeclaringType(), kind);
                break;
            case HandleKind.FieldDefinition:
                Collect(from, _md.GetFieldDefinition((FieldDefinitionHandle)member).GetDeclaringType(), kind);
                break;
            case HandleKind.MemberReference:
                var parent = _md.GetMemberReference((MemberReferenceHandle)member).Parent;
                if (parent.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification)
                    Collect(from, parent, kind);
                else if (parent.Kind is HandleKind.MethodDefinition)
                    CollectMember(from, parent, kind);
                break;
            case HandleKind.MethodSpecification:
                var spec = _md.GetMethodSpecification((MethodSpecificationHandle)member);
                CollectMember(from, spec.Method, kind);
                Decode(from, kind, () => spec.DecodeSignature(_collector, null));
                break;
            case HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification:
                Collect(from, member, kind);
                break;
        }
    }

    private void ScanBody(int from, MethodBodyBlock body)
    {
        _bodies++;
        if (!body.LocalSignature.IsNil)
        {
            var locals = _md.GetStandaloneSignature(body.LocalSignature);
            Decode(from, RefKind.Uses, () => locals.DecodeLocalSignature(_collector, null));
        }
        var il = body.GetILReader();
        while (il.RemainingBytes > 0)
        {
            int op = il.ReadByte();
            if (op == 0xFE) op = 0xFE00 | il.ReadByte();
            switch (Il.Of(op))
            {
                case Il.Operand.None: break;
                case Il.Operand.Byte: il.Offset += 1; break;
                case Il.Operand.Short: il.Offset += 2; break;
                case Il.Operand.Int: il.Offset += 4; break;
                case Il.Operand.Long: il.Offset += 8; break;
                case Il.Operand.Switch:
                    // Not `il.Offset += 4 * il.ReadInt32()`: C# reads Offset before ReadInt32 moves
                    // it, which lands 4 bytes short of the next opcode.
                    int targets = il.ReadInt32();
                    il.Offset += 4 * targets;
                    break;
                case Il.Operand.Token:
                    int token = il.ReadInt32();
                    var kind = Il.KindOf(op);
                    if (kind == RefKind.None) break;
                    try { CollectMember(from, MetadataTokens.EntityHandle(token), kind); }
                    catch (BadImageFormatException) { _badTokens++; }
                    catch (ArgumentException) { _badTokens++; }
                    break;
            }
        }
    }

    // ── Names ──

    /// <summary><c>TableView`1</c> → <c>TableView&lt;T&gt;</c>, with the parameters' own names.</summary>
    private string DisplayName(string name, TypeDefinition td)
    {
        int tick = name.IndexOf('`');
        if (tick < 0) return name;
        var names = td.GetGenericParameters().Select(p => _md.GetString(_md.GetGenericParameter(p).Name));
        return name[..tick] + "<" + string.Join(", ", names) + ">";
    }

    /// <summary><c>List`1</c> → <c>List&lt;&gt;</c>: an external type's parameter names are not known.</summary>
    internal static string DisplayName(string name)
    {
        int tick = name.IndexOf('`');
        if (tick < 0) return name;
        return int.TryParse(name.AsSpan(tick + 1), out int n) && n > 0
            ? name[..tick] + "<" + new string(',', n - 1) + ">"
            : name[..tick];
    }

    private TypeKind KindOf(TypeDefinition td)
    {
        if ((td.Attributes & TypeAttributes.Interface) != 0) return TypeKind.Interface;
        // System.Object, and <Module>, have no base type at all.
        string baseName = td.BaseType.IsNil ? "" : td.BaseType.Kind switch
        {
            HandleKind.TypeReference => FullName(_md.GetTypeReference((TypeReferenceHandle)td.BaseType)),
            HandleKind.TypeDefinition => FullName(_md.GetTypeDefinition((TypeDefinitionHandle)td.BaseType)),
            _ => "",
        };
        switch (baseName)
        {
            case "System.Enum": return TypeKind.Enum;
            case "System.ValueType": return TypeKind.Struct;
            case "System.MulticastDelegate": return TypeKind.Delegate;
        }
        if ((td.Attributes & (TypeAttributes.Abstract | TypeAttributes.Sealed)) == (TypeAttributes.Abstract | TypeAttributes.Sealed))
            return TypeKind.StaticClass;
        foreach (var mh in td.GetMethods())
            if (_md.GetString(_md.GetMethodDefinition(mh).Name) == "<Clone>$") return TypeKind.Record;
        return TypeKind.Class;
    }

    /// <summary>Sinks every type a signature names; the decoded shape itself is thrown away.</summary>
    private sealed class TypeCollector(AssemblyScan scan) : ISignatureTypeProvider<object?, object?>
    {
        public object? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            scan.Sink(scan.TargetOf(handle));
            return null;
        }

        public object? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            scan.Sink(scan.TargetOf(handle));
            return null;
        }

        public object? GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public object? GetPrimitiveType(PrimitiveTypeCode typeCode) => null;
        public object? GetSZArrayType(object? elementType) => null;
        public object? GetArrayType(object? elementType, ArrayShape shape) => null;
        public object? GetByReferenceType(object? elementType) => null;
        public object? GetPointerType(object? elementType) => null;
        public object? GetPinnedType(object? elementType) => null;
        public object? GetGenericInstantiation(object? genericType, ImmutableArray<object?> typeArguments) => null;
        public object? GetGenericMethodParameter(object? genericContext, int index) => null;
        public object? GetGenericTypeParameter(object? genericContext, int index) => null;
        public object? GetModifiedType(object? modifier, object? unmodifiedType, bool isRequired) => null;
        public object? GetFunctionPointerType(MethodSignature<object?> signature) => null;
    }
}
