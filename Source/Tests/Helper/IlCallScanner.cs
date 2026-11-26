using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace Tests;

public enum IlUseKind { Call, NewObject, Load, Address, Store }

/// <summary>Member: "namespace.type[/nested]::name", generic arity suffixes and arguments removed. Method: the scanned method as "type::name".</summary>
public sealed record IlUse(IlUseKind Kind, string Member, string Method);

/// <summary>Name: "namespace.type", a nested type as "outer/nested". BaseType is "" for an interface.</summary>
public sealed record TypeShape(string Name, string BaseType, IReadOnlyList<string> Interfaces,
    IReadOnlyList<string> AttributeTypes, IReadOnlyList<string> MemberAttributeTypes);

/// <summary>Reads the member uses, field types and type shapes of a built assembly from its metadata and IL, without loading it.</summary>
public static class IlCallScanner
{
    private static readonly Regex Arity = new("`\\d+", RegexOptions.Compiled);

    private static readonly Dictionary<ushort, OpCode> OpCodeTable = BuildOpCodes();

    private static Dictionary<ushort, OpCode> BuildOpCodes()
    {
        var table = new Dictionary<ushort, OpCode>();
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (field.GetValue(null) is OpCode op)
                table[(ushort)op.Value] = op;
        return table;
    }

    public static IReadOnlyList<IlUse> Scan(string assemblyPath, IReadOnlyCollection<string> typeFullNames,
        string? methodFilter = null)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var provider = new NameProvider(reader, false);

        var all = reader.TypeDefinitions.ToDictionary(h => h, h => provider.TypeDefName(h));
        var wanted = new HashSet<TypeDefinitionHandle>();
        foreach (var name in typeFullNames)
        {
            var wantedName = Arity.Replace(name, "");
            var found = all.Where(kv => kv.Value == wantedName).Select(kv => kv.Key).ToList();
            if (found.Count == 0)
                throw new InvalidOperationException($"type {name} not found in {assemblyPath}");
            foreach (var handle in found)
                AddWithNested(reader, handle, wanted);
        }

        var uses = new List<IlUse>();
        foreach (var typeHandle in wanted)
        {
            var type = reader.GetTypeDefinition(typeHandle);
            var typeName = all[typeHandle];
            foreach (var methodHandle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                var methodName = reader.GetString(method.Name);
                if (methodFilter != null && !methodName.Contains(methodFilter)) continue;
                if (method.RelativeVirtualAddress == 0) continue;

                var body = pe.GetMethodBody(method.RelativeVirtualAddress);
                ScanBody(reader, provider, body.GetILBytes()!, typeName + "::" + methodName, uses);
            }
        }

        return uses;
    }

    public static IReadOnlyList<(string Field, string Type)> FieldTypes(string assemblyPath, string typeFullName,
        bool staticOnly = false)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var names = new NameProvider(reader, false);
        var generic = new NameProvider(reader, true);

        var wantedName = Arity.Replace(typeFullName, "");
        var handle = reader.TypeDefinitions.FirstOrDefault(h => names.TypeDefName(h) == wantedName);
        if (handle.IsNil)
            throw new InvalidOperationException($"type {typeFullName} not found in {assemblyPath}");

        var result = new List<(string, string)>();
        foreach (var fieldHandle in reader.GetTypeDefinition(handle).GetFields())
        {
            var field = reader.GetFieldDefinition(fieldHandle);
            if (staticOnly && (field.Attributes & FieldAttributes.Static) == 0) continue;
            result.Add((reader.GetString(field.Name), field.DecodeSignature(generic, null)));
        }
        return result;
    }

    public static IReadOnlyList<TypeShape> TypeShapes(string assemblyPath, string namespacePrefix)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var names = new NameProvider(reader, false);
        var generic = new NameProvider(reader, true);

        var shapes = new List<TypeShape>();
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (!names.OutermostNamespace(type).StartsWith(namespacePrefix, StringComparison.Ordinal)) continue;

            var isInterface = (type.Attributes & TypeAttributes.Interface) != 0;
            var baseType = isInterface || type.BaseType.IsNil ? "" : generic.EntityName(type.BaseType);
            var interfaces = type.GetInterfaceImplementations()
                .Select(i => generic.EntityName(reader.GetInterfaceImplementation(i).Interface))
                .Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();

            var own = AttributeNames(reader, names, type.GetCustomAttributes());

            var memberAttrs = new List<string>();
            foreach (var m in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(m);
                memberAttrs.AddRange(AttributeNames(reader, names, method.GetCustomAttributes()));
                foreach (var p in method.GetParameters())
                    memberAttrs.AddRange(AttributeNames(reader, names, reader.GetParameter(p).GetCustomAttributes()));
            }
            foreach (var f in type.GetFields())
                memberAttrs.AddRange(AttributeNames(reader, names, reader.GetFieldDefinition(f).GetCustomAttributes()));
            foreach (var p in type.GetProperties())
                memberAttrs.AddRange(AttributeNames(reader, names, reader.GetPropertyDefinition(p).GetCustomAttributes()));
            foreach (var e in type.GetEvents())
                memberAttrs.AddRange(AttributeNames(reader, names, reader.GetEventDefinition(e).GetCustomAttributes()));

            shapes.Add(new TypeShape(names.TypeDefName(handle), baseType, interfaces, own,
                memberAttrs.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList()));
        }
        return shapes;
    }

    private static List<string> AttributeNames(MetadataReader reader, NameProvider names,
        CustomAttributeHandleCollection handles)
    {
        var result = new List<string>();
        foreach (var handle in handles)
        {
            var ctor = reader.GetCustomAttribute(handle).Constructor;
            switch (ctor.Kind)
            {
                case HandleKind.MemberReference:
                    result.Add(names.EntityName(reader.GetMemberReference((MemberReferenceHandle)ctor).Parent));
                    break;
                case HandleKind.MethodDefinition:
                    result.Add(names.TypeDefName(reader.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType()));
                    break;
            }
        }
        return result.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
    }

    private static void AddWithNested(MetadataReader reader, TypeDefinitionHandle handle, HashSet<TypeDefinitionHandle> set)
    {
        if (!set.Add(handle)) return;
        foreach (var nested in reader.GetTypeDefinition(handle).GetNestedTypes())
            AddWithNested(reader, nested, set);
    }

    private static void ScanBody(MetadataReader reader, NameProvider names, byte[] il, string method, List<IlUse> uses)
    {
        var pos = 0;
        while (pos < il.Length)
        {
            ushort code = il[pos++];
            if (code == 0xFE) code = (ushort)(0xFE00 | il[pos++]);
            if (!OpCodeTable.TryGetValue(code, out var op))
                throw new InvalidOperationException($"unknown opcode 0x{code:X} in {method}");

            var operandStart = pos;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: pos += 1; break;
                case OperandType.InlineVar: pos += 2; break;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.ShortInlineR:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: pos += 4; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: pos += 8; break;
                case OperandType.InlineSwitch:
                    var count = BitConverter.ToInt32(il, pos);
                    pos += 4 + 4 * count;
                    break;
                default:
                    throw new InvalidOperationException($"operand {op.OperandType} of {op.Name} in {method}");
            }

            if (op.OperandType is not (OperandType.InlineMethod or OperandType.InlineField)) continue;

            var kind = KindOf(op);
            if (kind == null) continue;

            var token = BitConverter.ToInt32(il, operandStart);
            var member = names.MemberName(MetadataTokens.EntityHandle(token));
            if (member != null)
                uses.Add(new IlUse(kind.Value, member, method));
        }
    }

    private static IlUseKind? KindOf(OpCode op)
    {
        if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Ldftn || op == OpCodes.Ldvirtftn
            || op == OpCodes.Jmp) return IlUseKind.Call;
        if (op == OpCodes.Newobj) return IlUseKind.NewObject;
        if (op == OpCodes.Ldfld || op == OpCodes.Ldsfld) return IlUseKind.Load;
        if (op == OpCodes.Ldflda || op == OpCodes.Ldsflda) return IlUseKind.Address;
        if (op == OpCodes.Stfld || op == OpCodes.Stsfld) return IlUseKind.Store;
        return null;
    }

    /// <summary>Names types and members, and decodes signatures. With generic arguments on, a constructed type reads "Outer&lt;A,B&gt;"; off, it reads as its definition.</summary>
    private sealed class NameProvider : ISignatureTypeProvider<string, object?>
    {
        private readonly MetadataReader reader;
        private readonly bool genericArguments;

        public NameProvider(MetadataReader reader, bool genericArguments)
        {
            this.reader = reader;
            this.genericArguments = genericArguments;
        }

        private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

        public string TypeDefName(TypeDefinitionHandle handle)
        {
            var type = reader.GetTypeDefinition(handle);
            var declaring = type.GetDeclaringType();
            var name = Arity.Replace(reader.GetString(type.Name), "");
            if (!declaring.IsNil) return TypeDefName(declaring) + "/" + name;
            return Join(reader.GetString(type.Namespace), name);
        }

        public string OutermostNamespace(TypeDefinition type)
        {
            while (!type.GetDeclaringType().IsNil)
                type = reader.GetTypeDefinition(type.GetDeclaringType());
            return reader.GetString(type.Namespace);
        }

        private string TypeRefName(TypeReferenceHandle handle)
        {
            var type = reader.GetTypeReference(handle);
            var name = Arity.Replace(reader.GetString(type.Name), "");
            if (type.ResolutionScope.Kind == HandleKind.TypeReference)
                return TypeRefName((TypeReferenceHandle)type.ResolutionScope) + "/" + name;
            return Join(reader.GetString(type.Namespace), name);
        }

        /// <summary>The name of a TypeDefinition, TypeReference or TypeSpecification handle.</summary>
        public string EntityName(EntityHandle handle) => handle.Kind switch
        {
            HandleKind.TypeDefinition => TypeDefName((TypeDefinitionHandle)handle),
            HandleKind.TypeReference => TypeRefName((TypeReferenceHandle)handle),
            HandleKind.TypeSpecification =>
                reader.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(this, null),
            _ => "?" + handle.Kind,
        };

        /// <summary>"type::name" for a method, field or member reference, or null for any other handle.</summary>
        public string? MemberName(EntityHandle handle)
        {
            switch (handle.Kind)
            {
                case HandleKind.MethodDefinition:
                {
                    var m = reader.GetMethodDefinition((MethodDefinitionHandle)handle);
                    return TypeDefName(m.GetDeclaringType()) + "::" + reader.GetString(m.Name);
                }
                case HandleKind.FieldDefinition:
                {
                    var f = reader.GetFieldDefinition((FieldDefinitionHandle)handle);
                    return TypeDefName(f.GetDeclaringType()) + "::" + reader.GetString(f.Name);
                }
                case HandleKind.MemberReference:
                {
                    var r = reader.GetMemberReference((MemberReferenceHandle)handle);
                    return EntityName(r.Parent) + "::" + reader.GetString(r.Name);
                }
                case HandleKind.MethodSpecification:
                    return MemberName(reader.GetMethodSpecification((MethodSpecificationHandle)handle).Method);
                default:
                    return null;
            }
        }

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode;
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle handle, byte rawTypeKind) =>
            TypeDefName(handle);
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle handle, byte rawTypeKind) =>
            TypeRefName(handle);
        public string GetTypeFromSpecification(MetadataReader r, object? genericContext,
            TypeSpecificationHandle handle, byte rawTypeKind) =>
            r.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[]";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
            genericArguments ? genericType + "<" + string.Join(",", typeArguments) + ">" : genericType;
        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetPinnedType(string elementType) => elementType;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    }

    /// <summary>The methods a type declares, with their visibility and their signature's type names, generic arguments included.</summary>
    public static IReadOnlyList<MethodShape> MethodShapes(string assemblyPath, string typeFullName)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var names = new NameProvider(reader, false);
        var generic = new NameProvider(reader, true);

        var wantedName = Arity.Replace(typeFullName, "");
        var handle = reader.TypeDefinitions.FirstOrDefault(h => names.TypeDefName(h) == wantedName);
        if (handle.IsNil)
            throw new InvalidOperationException($"type {typeFullName} not found in {assemblyPath}");

        var result = new List<MethodShape>();
        foreach (var methodHandle in reader.GetTypeDefinition(handle).GetMethods())
        {
            var method = reader.GetMethodDefinition(methodHandle);
            var signature = method.DecodeSignature(generic, null);
            result.Add(new MethodShape(reader.GetString(method.Name),
                (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public,
                (method.Attributes & MethodAttributes.Static) != 0,
                signature.ReturnType, signature.ParameterTypes.ToList()));
        }
        return result;
    }
}

/// <summary>A declared method: its name, whether it is public and static, and its return and parameter type names.</summary>
public sealed record MethodShape(string Name, bool IsPublic, bool IsStatic, string ReturnType,
    IReadOnlyList<string> ParameterTypes);
