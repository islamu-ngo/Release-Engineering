using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Release.Cli.Tests.Infrastructure;

internal static class AssemblyIlInspector
{
    private static readonly Guid TypeDefinitionDocument = new("932e74bc-dba9-4478-8d46-0f32a7bab3d3");

    public static AssemblyInspectionResult Inspect(string assemblyPath)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();

        List<IlReference> references = [];
        foreach (TypeDefinitionHandle typeHandle in reader.TypeDefinitions)
        {
            InspectTypeDefinition(peReader, reader, typeHandle, references);
        }

        List<string> userStrings = ReadUserStrings(reader);
        Dictionary<string, IReadOnlySet<string>> fileToTypes = ReadEmbeddedPdbSourceTypeMap(peReader, reader);

        string[] declared = reader.TypeDefinitions
            .Where(handle => !reader.GetTypeDefinition(handle).IsNested)
            .Select(handle => ResolveEnclosingType(reader, handle).RootFullTypeName)
            .Where(name => !name.StartsWith('<'))
            .Order(StringComparer.Ordinal).ToArray();
        string[] dependencies = reader.AssemblyReferences
            .Select(handle => reader.GetString(reader.GetAssemblyReference(handle).Name))
            .Order(StringComparer.Ordinal).ToArray();
        return new AssemblyInspectionResult(reader.GetString(reader.GetAssemblyDefinition().Name),
            dependencies, declared, references, userStrings, fileToTypes);
    }

    internal static (string RootNamespace, string RootFullTypeName) ResolveEnclosingType(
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

    internal static string ResolveTypeReferenceFullName(MetadataReader reader, TypeReferenceHandle handle)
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

    private static void InspectTypeDefinition(
        PEReader peReader,
        MetadataReader reader,
        TypeDefinitionHandle typeHandle,
        List<IlReference> references)
    {
        TypeDefinition typeDef = reader.GetTypeDefinition(typeHandle);
        (string rootNamespace, string rootFullTypeName) = ResolveEnclosingType(reader, typeHandle);

        if (string.IsNullOrEmpty(rootFullTypeName) || string.Equals(rootFullTypeName, "<Module>", StringComparison.Ordinal))
        {
            return;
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
            InspectMethodDefinition(peReader, reader, methodHandle, rootNamespace, rootFullTypeName, references);
        }
    }

    private static void InspectMethodDefinition(
        PEReader peReader,
        MetadataReader reader,
        MethodDefinitionHandle methodHandle,
        string rootNamespace,
        string rootFullTypeName,
        List<IlReference> references)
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
            return;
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

    private static List<string> ReadUserStrings(MetadataReader reader)
    {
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

        return userStrings;
    }

    private static Dictionary<string, IReadOnlySet<string>> ReadEmbeddedPdbSourceTypeMap(
        PEReader peReader,
        MetadataReader metadataReader)
    {
        Dictionary<string, HashSet<string>> mutableMap = new(StringComparer.Ordinal);
        DebugDirectoryEntry pdbEntry = peReader.ReadDebugDirectory()
            .FirstOrDefault(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);

        if (pdbEntry.DataSize == 0)
        {
            return new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        }

        using MetadataReaderProvider pdbProvider = peReader.ReadEmbeddedPortablePdbDebugDirectoryData(pdbEntry);
        MetadataReader pdbReader = pdbProvider.GetMetadataReader();

        foreach (TypeDefinitionHandle typeHandle in metadataReader.TypeDefinitions)
        {
            TypeDefinition typeDef = metadataReader.GetTypeDefinition(typeHandle);
            (_, string fullTypeName) = ResolveEnclosingType(metadataReader, typeHandle);
            if (string.IsNullOrEmpty(fullTypeName) || fullTypeName.StartsWith('<'))
            {
                continue;
            }

            foreach (DocumentHandle handle in DeclarationDocuments(pdbReader, typeHandle, typeDef))
            {
                Document doc = pdbReader.GetDocument(handle);
                string docPath = pdbReader.GetString(doc.Name);
                if (string.IsNullOrWhiteSpace(docPath) || docPath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!mutableMap.TryGetValue(docPath, out HashSet<string>? types))
                {
                    types = new HashSet<string>(StringComparer.Ordinal);
                    mutableMap[docPath] = types;
                }

                types.Add(fullTypeName);
            }
        }

        return mutableMap.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlySet<string>)kvp.Value,
            StringComparer.Ordinal);
    }

    private static IEnumerable<DocumentHandle> DeclarationDocuments(
        MetadataReader pdb, TypeDefinitionHandle handle, TypeDefinition type)
    {
        foreach (var method in type.GetMethods())
        {
            var document = pdb.GetMethodDebugInformation(method).Document;
            if (!document.IsNil)
            {
                yield return document;
            }
        }

        foreach (var debugHandle in pdb.GetCustomDebugInformation(handle))
        {
            var info = pdb.GetCustomDebugInformation(debugHandle);
            if (pdb.GetGuid(info.Kind) != TypeDefinitionDocument)
            {
                continue;
            }

            BlobReader blob = pdb.GetBlobReader(info.Value);
            while (blob.RemainingBytes > 0)
            {
                yield return MetadataTokens.DocumentHandle(blob.ReadCompressedInteger());
            }
        }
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
}
