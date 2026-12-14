using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests;

public sealed class ArchitectureBoundaryTests
{
    private static readonly string[] CoreNamespaces =
    [
        "Release.Cli.Abstractions",
        "Release.Cli.Primitives",
        "Release.Cli.Serialization",
        "Release.Cli.Configuration",
        "Release.Cli.Toolchain",
        "Release.Cli.Policy",
        "Release.Cli.Differs",
        "Release.Cli.Sealing",
        "Release.Cli.Trust",
    ];

    private static readonly string[] ForbiddenConsumerLiterals =
    [
        string.Concat("islamu", ".event"),
        string.Concat("islamu", ".configurator"),
        string.Concat("islamu-ngo/", "Event"),
        string.Concat("islamu-ngo/", "Configurator"),
        string.Concat("Explore.", "Persistence"),
        string.Concat("ISLAMU.", "ReleaseEngineering"),
    ];

    [Test]
    public async Task IlInspector_WhenScanningEntryPoint_DetectsSystemConsoleReferenceAsync()
    {
        AssemblyInspectionResult inspection = InspectReleaseCliAssembly();

        bool foundConsoleInEntryOrCommands = inspection.TypeReferences.Any(entry =>
            (string.Equals(entry.SourceFullTypeName, "Release.Cli.Program", StringComparison.Ordinal)
                || entry.SourceNamespace.StartsWith("Release.Cli.Commands", StringComparison.Ordinal))
            && string.Equals(entry.TargetTypeFullName, "System.Console", StringComparison.Ordinal));

        await Assert.That(foundConsoleInEntryOrCommands).IsTrue();
    }

    [Test]
    public async Task CoreNamespaces_WhenInspectingCompiledIl_NeverReferenceCliOrConsoleOrExitAsync()
    {
        AssemblyInspectionResult inspection = InspectReleaseCliAssembly();
        List<string> violations = [];

        foreach (IlReference entry in inspection.TypeReferences)
        {
            if (!IsCoreNamespace(entry.SourceNamespace))
            {
                continue;
            }

            bool isForbidden =
                entry.TargetTypeFullName.StartsWith("System.CommandLine", StringComparison.Ordinal)
                || entry.TargetTypeFullName.StartsWith("Release.Cli.Commands", StringComparison.Ordinal)
                || string.Equals(entry.TargetTypeFullName, "System.Console", StringComparison.Ordinal)
                || (string.Equals(entry.TargetTypeFullName, "System.Environment", StringComparison.Ordinal)
                    && (string.Equals(entry.TargetMemberName, "Exit", StringComparison.Ordinal)
                        || string.Equals(entry.TargetMemberName, "FailFast", StringComparison.Ordinal)));

            if (isForbidden)
            {
                violations.Add($"{entry.SourceFullTypeName}.{entry.SourceMethodName} -> {entry.TargetTypeFullName}::{entry.TargetMemberName}");
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenInspectingHttpClientUsage_RestrictsToToolchainDownloaderAsync()
    {
        AssemblyInspectionResult inspection = InspectReleaseCliAssembly();
        List<string> violations = [];

        foreach (IlReference entry in inspection.TypeReferences)
        {
            if (!string.Equals(entry.TargetTypeFullName, "System.Net.Http.HttpClient", StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(entry.SourceFullTypeName, "Release.Cli.Toolchain.ToolchainDownloader", StringComparison.Ordinal))
            {
                violations.Add($"{entry.SourceFullTypeName}.{entry.SourceMethodName} -> {entry.TargetTypeFullName}::{entry.TargetMemberName}");
            }
        }

        await Assert.That(violations).IsEmpty();
    }

    [Test]
    public async Task CompiledAssembly_WhenScanningUserStrings_ContainsZeroHardcodedConsumerIdentifiersAsync()
    {
        AssemblyInspectionResult inspection = InspectReleaseCliAssembly();
        List<string> violations = inspection.UserStrings
            .SelectMany(literal => ForbiddenConsumerLiterals
                .Where(forbidden => literal.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                .Select(forbidden => $"UserString '{literal}' contains forbidden consumer literal '{forbidden}'."))
            .ToList();

        await Assert.That(violations).IsEmpty();
    }

    private static bool IsCoreNamespace(string ns) =>
        CoreNamespaces.Any(coreNs =>
            string.Equals(ns, coreNs, StringComparison.Ordinal)
            || ns.StartsWith(coreNs + ".", StringComparison.Ordinal));

    private static AssemblyInspectionResult InspectReleaseCliAssembly()
    {
        string assemblyPath = typeof(Program).Assembly.Location;
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();

        List<IlReference> references = [];
        foreach (TypeDefinitionHandle typeHandle in reader.TypeDefinitions)
        {
            TypeDefinition typeDef = reader.GetTypeDefinition(typeHandle);
            (string rootNamespace, string rootFullTypeName) = ResolveEnclosingType(reader, typeHandle);

            if (string.IsNullOrEmpty(rootFullTypeName) || string.Equals(rootFullTypeName, "<Module>", StringComparison.Ordinal))
            {
                continue;
            }

            RecordHandleReference(reader, references, rootNamespace, rootFullTypeName, "<type-base>", typeDef.BaseType);

            foreach (InterfaceImplementationHandle ifaceHandle in typeDef.GetInterfaceImplementations())
            {
                InterfaceImplementation iface = reader.GetInterfaceImplementation(ifaceHandle);
                RecordHandleReference(reader, references, rootNamespace, rootFullTypeName, "<type-interface>", iface.Interface);
            }

            foreach (FieldDefinitionHandle fieldHandle in typeDef.GetFields())
            {
                FieldDefinition fieldDef = reader.GetFieldDefinition(fieldHandle);
                string fieldName = reader.GetString(fieldDef.Name);
                string decodedFieldType = fieldDef.DecodeSignature(TypeNameSignatureProvider.Instance, genericContext: null);
                RecordSignatureTypes(references, rootNamespace, rootFullTypeName, $"<field:{fieldName}>", decodedFieldType);
            }

            foreach (MethodDefinitionHandle methodHandle in typeDef.GetMethods())
            {
                MethodDefinition methodDef = reader.GetMethodDefinition(methodHandle);
                string methodName = reader.GetString(methodDef.Name);
                MethodSignature<string> signature = methodDef.DecodeSignature(TypeNameSignatureProvider.Instance, genericContext: null);

                RecordSignatureTypes(references, rootNamespace, rootFullTypeName, methodName, signature.ReturnType);
                foreach (string paramType in signature.ParameterTypes)
                {
                    RecordSignatureTypes(references, rootNamespace, rootFullTypeName, methodName, paramType);
                }

                if (methodDef.RelativeVirtualAddress == 0)
                {
                    continue;
                }

                MethodBodyBlock methodBody = peReader.GetMethodBody(methodDef.RelativeVirtualAddress);
                if (!methodBody.LocalSignature.IsNil)
                {
                    StandaloneSignature localSig = reader.GetStandaloneSignature(methodBody.LocalSignature);
                    ImmutableArray<string> localTypes = localSig.DecodeLocalSignature(TypeNameSignatureProvider.Instance, genericContext: null);
                    foreach (string localType in localTypes)
                    {
                        RecordSignatureTypes(references, rootNamespace, rootFullTypeName, methodName, localType);
                    }
                }

                byte[] ilBytes = methodBody.GetILBytes() ?? [];
                foreach (int metadataToken in IlTokenReader.ReadMetadataTokens(ilBytes))
                {
                    EntityHandle tokenHandle = MetadataTokens.EntityHandle(metadataToken);
                    RecordHandleReference(reader, references, rootNamespace, rootFullTypeName, methodName, tokenHandle);
                }
            }
        }

        List<string> userStrings = [];
        UserStringHandle nextHandle = MetadataTokens.UserStringHandle(1);
        int userStringHeapSize = reader.GetHeapSize(HeapIndex.UserString);
        while (!nextHandle.IsNil && MetadataTokens.GetHeapOffset(nextHandle) < userStringHeapSize)
        {
            string value = reader.GetUserString(nextHandle);
            if (!string.IsNullOrEmpty(value))
            {
                userStrings.Add(value);
            }

            nextHandle = reader.GetNextHandle(nextHandle);
        }

        return new AssemblyInspectionResult(references, userStrings);
    }

    private static (string RootNamespace, string RootFullTypeName) ResolveEnclosingType(
        MetadataReader reader,
        TypeDefinitionHandle typeHandle)
    {
        TypeDefinitionHandle currentHandle = typeHandle;
        TypeDefinition currentDef = reader.GetTypeDefinition(currentHandle);
        while (currentDef.IsNested)
        {
            TypeDefinitionHandle declaring = currentDef.GetDeclaringType();
            if (declaring.IsNil)
            {
                break;
            }

            currentHandle = declaring;
            currentDef = reader.GetTypeDefinition(currentHandle);
        }

        string ns = reader.GetString(currentDef.Namespace);
        string name = reader.GetString(currentDef.Name);
        string fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        return (ns, fullName);
    }

    private static void RecordSignatureTypes(
        List<IlReference> references,
        string sourceNamespace,
        string sourceFullTypeName,
        string sourceMethodName,
        string encodedTypeTree)
    {
        if (string.IsNullOrEmpty(encodedTypeTree))
        {
            return;
        }

        foreach (string token in encodedTypeTree.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            references.Add(new IlReference(sourceNamespace, sourceFullTypeName, sourceMethodName, token, "<signature>"));
        }
    }

    private static void RecordHandleReference(
        MetadataReader reader,
        List<IlReference> references,
        string sourceNamespace,
        string sourceFullTypeName,
        string sourceMethodName,
        EntityHandle handle)
    {
        if (handle.IsNil)
        {
            return;
        }

        switch (handle.Kind)
        {
            case HandleKind.TypeReference:
            {
                string typeFullName = ResolveTypeReferenceFullName(reader, (TypeReferenceHandle)handle);
                references.Add(new IlReference(sourceNamespace, sourceFullTypeName, sourceMethodName, typeFullName, "<type>"));
                break;
            }
            case HandleKind.TypeDefinition:
            {
                (_, string fullName) = ResolveEnclosingType(reader, (TypeDefinitionHandle)handle);
                references.Add(new IlReference(sourceNamespace, sourceFullTypeName, sourceMethodName, fullName, "<type>"));
                break;
            }
            case HandleKind.TypeSpecification:
            {
                TypeSpecification typeSpec = reader.GetTypeSpecification((TypeSpecificationHandle)handle);
                string decoded = typeSpec.DecodeSignature(TypeNameSignatureProvider.Instance, genericContext: null);
                RecordSignatureTypes(references, sourceNamespace, sourceFullTypeName, sourceMethodName, decoded);
                break;
            }
            case HandleKind.MemberReference:
            {
                MemberReference memberRef = reader.GetMemberReference((MemberReferenceHandle)handle);
                string memberName = reader.GetString(memberRef.Name);
                string parentType = ResolveParentTypeFullName(reader, memberRef.Parent);
                foreach (string typeToken in parentType.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    references.Add(new IlReference(sourceNamespace, sourceFullTypeName, sourceMethodName, typeToken, memberName));
                }

                break;
            }
            case HandleKind.MethodDefinition:
            {
                MethodDefinition targetMethod = reader.GetMethodDefinition((MethodDefinitionHandle)handle);
                string memberName = reader.GetString(targetMethod.Name);
                (_, string declaringFullName) = ResolveEnclosingType(reader, targetMethod.GetDeclaringType());
                references.Add(new IlReference(sourceNamespace, sourceFullTypeName, sourceMethodName, declaringFullName, memberName));
                break;
            }
            case HandleKind.FieldDefinition:
            {
                FieldDefinition targetField = reader.GetFieldDefinition((FieldDefinitionHandle)handle);
                string memberName = reader.GetString(targetField.Name);
                (_, string declaringFullName) = ResolveEnclosingType(reader, targetField.GetDeclaringType());
                references.Add(new IlReference(sourceNamespace, sourceFullTypeName, sourceMethodName, declaringFullName, memberName));
                break;
            }
            case HandleKind.MethodSpecification:
            {
                MethodSpecification methodSpec = reader.GetMethodSpecification((MethodSpecificationHandle)handle);
                RecordHandleReference(reader, references, sourceNamespace, sourceFullTypeName, sourceMethodName, methodSpec.Method);
                ImmutableArray<string> typeArgs = methodSpec.DecodeSignature(TypeNameSignatureProvider.Instance, genericContext: null);
                foreach (string typeArg in typeArgs)
                {
                    RecordSignatureTypes(references, sourceNamespace, sourceFullTypeName, sourceMethodName, typeArg);
                }

                break;
            }
        }
    }

    private static string ResolveParentTypeFullName(MetadataReader reader, EntityHandle parent)
    {
        return parent.Kind switch
        {
            HandleKind.TypeReference => ResolveTypeReferenceFullName(reader, (TypeReferenceHandle)parent),
            HandleKind.TypeDefinition => ResolveEnclosingType(reader, (TypeDefinitionHandle)parent).RootFullTypeName,
            HandleKind.TypeSpecification => reader.GetTypeSpecification((TypeSpecificationHandle)parent)
                .DecodeSignature(TypeNameSignatureProvider.Instance, genericContext: null),
            _ => string.Empty,
        };
    }

    private static string ResolveTypeReferenceFullName(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference typeRef = reader.GetTypeReference(handle);
        string name = reader.GetString(typeRef.Name);
        string ns = reader.GetString(typeRef.Namespace);
        if (typeRef.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            string parent = ResolveTypeReferenceFullName(reader, (TypeReferenceHandle)typeRef.ResolutionScope);
            return $"{parent}+{name}";
        }

        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }

    private sealed record AssemblyInspectionResult(
        IReadOnlyList<IlReference> TypeReferences,
        IReadOnlyList<string> UserStrings);

    private sealed record IlReference(
        string SourceNamespace,
        string SourceFullTypeName,
        string SourceMethodName,
        string TargetTypeFullName,
        string TargetMemberName);

    private sealed class TypeNameSignatureProvider : ISignatureTypeProvider<string, object?>
    {
        public static readonly TypeNameSignatureProvider Instance = new();

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => $"System.{typeCode}";

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
            => ResolveEnclosingType(reader, handle).RootFullTypeName;

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
            => ResolveTypeReferenceFullName(reader, handle);

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetSZArrayType(string elementType) => elementType;

        public string GetArrayType(string elementType, ArrayShape shape) => elementType;

        public string GetByReferenceType(string elementType) => elementType;

        public string GetPointerType(string elementType) => elementType;

        public string GetPinnedType(string elementType) => elementType;

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired)
            => $"{modifier}|{unmodifiedType}";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
            => $"{genericType}|{string.Join('|', typeArguments)}";

        public string GetGenericTypeParameter(object? genericContext, int index) => string.Empty;

        public string GetGenericMethodParameter(object? genericContext, int index) => string.Empty;

        public string GetFunctionPointerType(MethodSignature<string> signature)
            => $"{signature.ReturnType}|{string.Join('|', signature.ParameterTypes)}";
    }

    private static class IlTokenReader
    {
        private static readonly OpCode[] SingleByteOpCodes = BuildOpCodeTable(isMultiByte: false);
        private static readonly OpCode[] MultiByteOpCodes = BuildOpCodeTable(isMultiByte: true);

        public static IEnumerable<int> ReadMetadataTokens(byte[] il)
        {
            int offset = 0;
            while (offset < il.Length)
            {
                byte code = il[offset++];
                OpCode opCode;
                if (code == 0xFE)
                {
                    if (offset >= il.Length)
                    {
                        yield break;
                    }

                    opCode = MultiByteOpCodes[il[offset++]];
                }
                else
                {
                    opCode = SingleByteOpCodes[code];
                }

                switch (opCode.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        offset += 1;
                        break;
                    case OperandType.InlineVar:
                        offset += 2;
                        break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                        offset += 4;
                        break;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                        if (offset + 4 <= il.Length)
                        {
                            yield return BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
                        }

                        offset += 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        offset += 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (offset + 4 > il.Length)
                        {
                            yield break;
                        }

                        int count = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(offset, 4));
                        offset += 4 + (count * 4);
                        break;
                }
            }
        }

        private static OpCode[] BuildOpCodeTable(bool isMultiByte)
        {
            OpCode[] table = new OpCode[256];
            foreach (System.Reflection.FieldInfo field in typeof(OpCodes).GetFields(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (field.GetValue(null) is not OpCode opCode)
                {
                    continue;
                }

                ushort value = unchecked((ushort)opCode.Value);
                if (isMultiByte && (value & 0xFF00) == 0xFE00)
                {
                    table[value & 0x00FF] = opCode;
                }
                else if (!isMultiByte && value < 0x0100)
                {
                    table[value] = opCode;
                }
            }

            return table;
        }
    }
}
