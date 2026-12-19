using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ArchGraph;

/// <summary>What a reference is. One edge can carry several.</summary>
[Flags]
enum RefKind
{
    None = 0,
    Inherits = 1,
    Implements = 2,
    Field = 4,       // a field's type
    Signature = 8,   // a parameter, return or property type
    Attribute = 16,  // an attribute's type
    Calls = 32,      // call, callvirt, ldftn, ldvirtftn in a method body
    Creates = 64,    // newobj, newarr
    Uses = 128,      // other body references: fields, casts, typeof, box, initobj, ...
}

/// <summary>A top-level type. Nested and compiler-generated types fold into it.</summary>
sealed record TypeNode(string Key, string Assembly, string Namespace, string Name, string Kind, bool IsPublic);

/// <summary>Type-to-type references of a set of assemblies, keyed "Assembly|Namespace.Name`N".</summary>
sealed class TypeGraph
{
    public readonly Dictionary<string, TypeNode> Types = new();
    /// <summary>(from, to) → kinds and how many references.</summary>
    public readonly Dictionary<(string From, string To), (RefKind Kinds, int Count)> Edges = new();
    public readonly HashSet<string> Assemblies = new();
    public readonly Dictionary<string, double> ReadMs = new();
    public int MethodBodies, IlBytes, SkippedCompilerGenerated, BadTokens;

    public static TypeGraph Read(IEnumerable<string> paths)
    {
        var graph = new TypeGraph();
        foreach (var path in paths)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) continue;
            var md = pe.GetMetadataReader();
            if (!md.IsAssembly) continue;
            new AssemblyScan(graph, pe, md).Run();
            graph.ReadMs[md.GetString(md.GetAssemblyDefinition().Name)] = sw.Elapsed.TotalMilliseconds;
        }
        // References into assemblies that were not read are "external".
        return graph;
    }

    public bool IsExternal(string key) => !Types.ContainsKey(key);

    public static string AssemblyOf(string key) => key[..key.IndexOf('|')];

    internal void AddEdge(string from, string to, RefKind kind)
    {
        if (from == to) return;
        Edges.TryGetValue((from, to), out var e);
        Edges[(from, to)] = (e.Kinds | kind, e.Count + 1);
    }

    sealed class AssemblyScan
    {
        readonly TypeGraph _graph;
        readonly PEReader _pe;
        readonly MetadataReader _md;
        readonly string _assembly;
        readonly Dictionary<TypeDefinitionHandle, string?> _ownerOfDef = new();
        readonly TypeCollector _collector;

        public AssemblyScan(TypeGraph graph, PEReader pe, MetadataReader md)
        {
            _graph = graph;
            _pe = pe;
            _md = md;
            _assembly = md.GetString(md.GetAssemblyDefinition().Name);
            _collector = new TypeCollector(this);
            graph.Assemblies.Add(_assembly);
        }

        public void Run()
        {
            // Nodes first, so every owner key exists before references are read.
            foreach (var h in _md.TypeDefinitions)
            {
                var owner = OwnerOf(h);
                if (owner is null) continue;
                var td = _md.GetTypeDefinition(h);
                if (!td.GetDeclaringType().IsNil) continue;
                if (_graph.Types.ContainsKey(owner)) continue;
                _graph.Types[owner] = new TypeNode(owner, _assembly, _md.GetString(td.Namespace),
                    DisplayName(_md.GetString(td.Name)), KindOf(td), (td.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public);
            }

            foreach (var h in _md.TypeDefinitions)
            {
                var from = OwnerOf(h);
                if (from is null) continue;
                var td = _md.GetTypeDefinition(h);

                if (!td.BaseType.IsNil) Collect(from, td.BaseType, RefKind.Inherits);
                foreach (var ih in td.GetInterfaceImplementations())
                    Collect(from, _md.GetInterfaceImplementation(ih).Interface, RefKind.Implements);
                foreach (var ah in td.GetCustomAttributes()) CollectAttribute(from, ah);

                foreach (var fh in td.GetFields())
                {
                    var fd = _md.GetFieldDefinition(fh);
                    CollectSignature(from, () => fd.DecodeSignature(_collector, null), RefKind.Field);
                    foreach (var ah in fd.GetCustomAttributes()) CollectAttribute(from, ah);
                }

                foreach (var ph in td.GetProperties())
                {
                    var pd = _md.GetPropertyDefinition(ph);
                    CollectSignature(from, () => { pd.DecodeSignature(_collector, null); }, RefKind.Signature);
                }

                foreach (var mh in td.GetMethods())
                {
                    var mdef = _md.GetMethodDefinition(mh);
                    CollectSignature(from, () => { mdef.DecodeSignature(_collector, null); }, RefKind.Signature);
                    foreach (var ah in mdef.GetCustomAttributes()) CollectAttribute(from, ah);
                    if (mdef.RelativeVirtualAddress != 0) ScanBody(from, _pe.GetMethodBody(mdef.RelativeVirtualAddress));
                }
            }
        }

        // ---- owners ----

        /// <summary>The top-level type a definition folds into, or null to skip it.</summary>
        string? OwnerOf(TypeDefinitionHandle h)
        {
            if (_ownerOfDef.TryGetValue(h, out var cached)) return cached;
            var td = _md.GetTypeDefinition(h);
            string? owner;
            var declaring = td.GetDeclaringType();
            if (!declaring.IsNil) owner = OwnerOf(declaring);
            else
            {
                var name = _md.GetString(td.Name);
                // <Module>, <PrivateImplementationDetails>, anonymous types, top-level closures.
                if (name.StartsWith('<') || IsCompilerGenerated(td.GetCustomAttributes()))
                {
                    _graph.SkippedCompilerGenerated++;
                    owner = null;
                }
                else owner = Key(_assembly, _md.GetString(td.Namespace), name);
            }
            _ownerOfDef[h] = owner;
            return owner;
        }

        bool IsCompilerGenerated(CustomAttributeHandleCollection attrs)
        {
            foreach (var ah in attrs)
                if (AttributeTypeName(ah) is "System.Runtime.CompilerServices.CompilerGeneratedAttribute") return true;
            return false;
        }

        string? AttributeTypeName(CustomAttributeHandle ah)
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
                HandleKind.TypeDefinition => _md.GetString(_md.GetTypeDefinition((TypeDefinitionHandle)parent).Namespace) + "." +
                                             _md.GetString(_md.GetTypeDefinition((TypeDefinitionHandle)parent).Name),
                _ => null,
            };
        }

        string FullName(TypeReference tr) => _md.GetString(tr.Namespace) + "." + _md.GetString(tr.Name);

        internal string? KeyOf(TypeDefinitionHandle h) => OwnerOf(h);

        internal string? KeyOf(TypeReferenceHandle h)
        {
            var tr = _md.GetTypeReference(h);
            var scope = tr.ResolutionScope;
            switch (scope.Kind)
            {
                case HandleKind.TypeReference: return KeyOf((TypeReferenceHandle)scope); // nested: fold into its top level
                case HandleKind.AssemblyReference:
                    var asm = _md.GetString(_md.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);
                    return Key(Facade(asm), _md.GetString(tr.Namespace), _md.GetString(tr.Name));
                case HandleKind.ModuleDefinition:
                    return Key(_assembly, _md.GetString(tr.Namespace), _md.GetString(tr.Name));
                default: return null;
            }
        }

        // System.Runtime & co. are reference facades: what matters is "the BCL".
        static string Facade(string asm) =>
            asm is "System.Runtime" or "netstandard" or "mscorlib" or "System.Private.CoreLib" ? "System.Runtime" : asm;

        // ---- collecting ----

        string? _from;
        RefKind _kind;

        internal void Sink(string? to)
        {
            if (to is not null && _from is not null) _graph.AddEdge(_from, to, _kind);
        }

        void Collect(string from, EntityHandle h, RefKind kind)
        {
            _from = from;
            _kind = kind;
            switch (h.Kind)
            {
                case HandleKind.TypeDefinition: Sink(KeyOf((TypeDefinitionHandle)h)); break;
                case HandleKind.TypeReference: Sink(KeyOf((TypeReferenceHandle)h)); break;
                case HandleKind.TypeSpecification:
                    _md.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(_collector, null);
                    break;
            }
        }

        void CollectSignature(string from, Action decode, RefKind kind)
        {
            _from = from;
            _kind = kind;
            try { decode(); }
            catch (BadImageFormatException) { }
        }

        void CollectAttribute(string from, CustomAttributeHandle ah)
        {
            var ctor = _md.GetCustomAttribute(ah).Constructor;
            switch (ctor.Kind)
            {
                case HandleKind.MemberReference: Collect(from, _md.GetMemberReference((MemberReferenceHandle)ctor).Parent, RefKind.Attribute); break;
                case HandleKind.MethodDefinition: Collect(from, _md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(), RefKind.Attribute); break;
            }
        }

        void CollectMember(string from, EntityHandle member, RefKind kind)
        {
            switch (member.Kind)
            {
                case HandleKind.MethodDefinition:
                    Collect(from, _md.GetMethodDefinition((MethodDefinitionHandle)member).GetDeclaringType(), kind); break;
                case HandleKind.FieldDefinition:
                    Collect(from, _md.GetFieldDefinition((FieldDefinitionHandle)member).GetDeclaringType(), kind); break;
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
                    _from = from;
                    _kind = kind;
                    try { spec.DecodeSignature(_collector, null); } catch (BadImageFormatException) { }
                    break;
                case HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification:
                    Collect(from, member, kind); break;
            }
        }

        void ScanBody(string from, MethodBodyBlock body)
        {
            _graph.MethodBodies++;
            _graph.IlBytes += body.Size;
            var il = body.GetILReader();
            while (il.RemainingBytes > 0)
            {
                int op = il.ReadByte();
                if (op == 0xFE) op = 0xFE00 | il.ReadByte();
                switch (Il.Operand(op))
                {
                    case Il.Kind.None: break;
                    case Il.Kind.Byte: il.Offset += 1; break;
                    case Il.Kind.Short: il.Offset += 2; break;
                    case Il.Kind.Int: il.Offset += 4; break;
                    case Il.Kind.Long: il.Offset += 8; break;
                    case Il.Kind.Switch:
                        // Not `il.Offset += 4 * il.ReadInt32()`: that reads Offset before ReadInt32
                        // moves it, and lands 4 bytes short of the next opcode.
                        int targets = il.ReadInt32();
                        il.Offset += 4 * targets;
                        break;
                    case Il.Kind.Token:
                        int token = il.ReadInt32();
                        var kind = Il.KindOf(op);
                        if (kind == RefKind.None) break; // ldstr, calli
                        try { CollectMember(from, MetadataTokens.EntityHandle(token), kind); }
                        catch (BadImageFormatException)
                        {
                            if (_graph.BadTokens++ < 5)
                                Console.Error.WriteLine($"bad token {token:X8} after op {op:X} at IL offset {il.Offset - 4} of a method in {from} ({body.Size} bytes)");
                        }
                        break;
                }
            }
        }

        // ---- names ----

        static string Key(string asm, string ns, string name) => asm + "|" + (ns.Length == 0 ? name : ns + "." + name);

        static string DisplayName(string name)
        {
            int tick = name.IndexOf('`');
            return tick < 0 ? name : name[..tick] + "<" + new string(',', int.Parse(name[(tick + 1)..]) - 1) + ">";
        }

        string KindOf(TypeDefinition td)
        {
            if ((td.Attributes & TypeAttributes.Interface) != 0) return "interface";
            var baseName = td.BaseType.Kind == HandleKind.TypeReference ? FullName(_md.GetTypeReference((TypeReferenceHandle)td.BaseType)) : "";
            return baseName switch
            {
                "System.Enum" => "enum",
                "System.ValueType" => "struct",
                "System.MulticastDelegate" => "delegate",
                _ => (td.Attributes & (TypeAttributes.Abstract | TypeAttributes.Sealed)) == (TypeAttributes.Abstract | TypeAttributes.Sealed) ? "static class" : "class",
            };
        }
    }

    /// <summary>Records every type a signature names; the decoded shape itself is thrown away.</summary>
    sealed class TypeCollector(AssemblyScan scan) : ISignatureTypeProvider<object?, object?>
    {
        public object? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) { scan.Sink(scan.KeyOf(handle)); return null; }
        public object? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) { scan.Sink(scan.KeyOf(handle)); return null; }
        public object? GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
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

/// <summary>Operand sizes of the IL opcodes (ECMA-335 III), and what a token operand means.</summary>
static class Il
{
    public enum Kind { None, Byte, Short, Int, Long, Token, Switch }

    public static Kind Operand(int op) => op switch
    {
        >= 0x0E and <= 0x13 => Kind.Byte,             // ldarg.s .. stloc.s
        0x1F => Kind.Byte,                             // ldc.i4.s
        0x20 or 0x22 => Kind.Int,                      // ldc.i4, ldc.r4
        0x21 or 0x23 => Kind.Long,                     // ldc.i8, ldc.r8
        0x27 or 0x28 or 0x29 => Kind.Token,            // jmp, call, calli
        >= 0x2B and <= 0x37 => Kind.Byte,              // short branches
        >= 0x38 and <= 0x44 => Kind.Int,               // long branches
        0x45 => Kind.Switch,
        0x6F or >= 0x70 and <= 0x75 => Kind.Token,     // callvirt, cpobj, ldobj, ldstr, newobj, castclass, isinst
        0x79 or >= 0x7B and <= 0x81 => Kind.Token,     // unbox, ldfld .. stobj
        0x8C or 0x8D or 0x8F => Kind.Token,            // box, newarr, ldelema
        0xA3 or 0xA4 or 0xA5 => Kind.Token,            // ldelem, stelem, unbox.any
        0xC2 or 0xC6 or 0xD0 => Kind.Token,            // refanyval, mkrefany, ldtoken
        0xDD => Kind.Int,                              // leave
        0xDE => Kind.Byte,                             // leave.s
        0xFE06 or 0xFE07 => Kind.Token,                // ldftn, ldvirtftn
        >= 0xFE09 and <= 0xFE0E => Kind.Short,         // ldarg .. stloc
        0xFE12 or 0xFE19 => Kind.Byte,                 // unaligned., no.
        0xFE15 or 0xFE16 or 0xFE1C => Kind.Token,      // initobj, constrained., sizeof
        _ => Kind.None,
    };

    public static RefKind KindOf(int op) => op switch
    {
        0x72 or 0x29 => RefKind.None,                  // ldstr (user string), calli (signature)
        0x28 or 0x6F or 0x27 or 0xFE06 or 0xFE07 => RefKind.Calls,
        0x73 or 0x8D => RefKind.Creates,
        _ => RefKind.Uses,
    };
}
