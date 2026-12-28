using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Release.Cli.Tests.Architecture;

internal static class AssemblyIlInspector
{
    private static readonly Guid TypeDefinitionDocument = new("932e74bc-dba9-4478-8d46-0f32a7bab3d3");

    public static AssemblyInspectionResult Inspect(string assemblyPath)
    {
        try
        {
            return Inspect(File.ReadAllBytes(assemblyPath));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("Cannot capture managed image.");
        }
    }

    public static AssemblyInspectionResult Inspect(byte[] image)
    {
        CompiledReferences? traversal = null;
        string stage = "metadata";
        try
        {
            using MemoryStream stream = new(image, writable: false);
            using PEReader peReader = new(stream);
            MetadataReader reader = peReader.GetMetadataReader();
            if (!reader.IsAssembly || reader.AssemblyFiles.Any(handle => reader.GetAssemblyFile(handle).ContainsMetadata))
            {
                stage = "single-module manifest";
                throw new BadImageFormatException();
            }

            var module = AsmResolver.DotNet.ModuleDefinition.FromBytes(image,
                new AsmResolver.DotNet.Serialized.ModuleReaderParameters(AsmResolver.ThrowErrorListener.Instance),
                createRuntimeContext: false);
            traversal = new CompiledReferences(module);
            var edges = traversal.Read();
            traversal = null;
            List<string> friends = [];
            var literals = ReadConstants(reader);
            SelectedAttributes.Read(reader, edges, literals, friends);
            stage = "platform metadata";
            return InspectMetadata(peReader, reader, edges.ToArray()) with
            {
                Resources = ReadResources(reader, module),
                Literals = literals.ToArray(),
                Friends = friends.ToArray(),
            };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Parser exceptions may contain inspected data. Do not retain them as inner exceptions.
            throw new InvalidDataException($"Invalid managed image: {traversal?.Stage ?? stage}.");
        }
    }

    private static AssemblyInspectionResult InspectMetadata(PEReader peReader, MetadataReader reader, IReadOnlyList<IlReference> edges)
    {
        string[] declared = reader.TypeDefinitions
            .Where(handle => !reader.GetTypeDefinition(handle).IsNested)
            .Select(handle => RootName(reader, handle))
            .Where(name => !name.StartsWith('<'))
            .Order(StringComparer.Ordinal).ToArray();
        string[] dependencies = reader.AssemblyReferences
            .Select(handle => reader.GetString(reader.GetAssemblyReference(handle).Name))
            .Order(StringComparer.Ordinal).ToArray();
        return new AssemblyInspectionResult(
            AssemblyName: reader.GetString(reader.GetAssemblyDefinition().Name),
            ModuleName: reader.GetString(reader.GetModuleDefinition().Name),
            HasEntryPoint: HasEntryPoint(peReader, reader),
            ReferencedAssemblies: dependencies,
            DeclaredTypes: declared,
            TypeReferences: edges,
            UserStrings: ReadUserStrings(reader),
            SourceFileToTopLevelTypes: ReadEmbeddedPdbSourceTypeMap(peReader, reader));
    }

    private static bool HasEntryPoint(PEReader pe, MetadataReader reader)
    {
        var header = pe.PEHeaders.CorHeader ?? throw new BadImageFormatException();
        int token = header.EntryPointTokenOrRelativeVirtualAddress;
        if (token == 0)
        {
            return false;
        }

        var handle = MetadataTokens.EntityHandle(token);
        if (header.Flags.HasFlag(CorFlags.NativeEntryPoint) || handle.Kind != HandleKind.MethodDefinition
            || reader.GetMethodDefinition((MethodDefinitionHandle)handle).RelativeVirtualAddress == 0)
        {
            throw new BadImageFormatException();
        }

        return true;
    }

    private static IReadOnlyList<AssemblyInspectionResult.Resource> ReadResources(
        MetadataReader reader, AsmResolver.DotNet.ModuleDefinition module)
    {
        List<AssemblyInspectionResult.Resource> resources = [];
        foreach (var handle in reader.ManifestResources)
        {
            var row = reader.GetManifestResource(handle);
            string name = reader.GetString(row.Name);
            if (name is not (ProductImagePolicy.Lock or ProductImagePolicy.Template))
            {
                continue;
            }

            if (!row.Implementation.IsNil)
            {
                resources.Add(new(name, null));
                continue;
            }

            var resource = module.Resources[MetadataTokens.GetRowNumber(handle) - 1];
            if (!resource.IsEmbedded || resource.Name?.ToString() != name || resource.GetData() is not { } data)
            {
                throw new BadImageFormatException();
            }

            resources.Add(new(name, data));
        }

        return resources.ToArray();
    }

    private static List<AssemblyInspectionResult.Literal> ReadConstants(MetadataReader reader)
    {
        List<AssemblyInspectionResult.Literal> values = [];
        for (int row = 1; row <= reader.GetTableRowCount(TableIndex.Constant); row++)
        {
            var constant = reader.GetConstant(MetadataTokens.ConstantHandle(row));
            if (constant.TypeCode != ConstantTypeCode.String)
            {
                continue;
            }

            string category = constant.Parent.Kind switch
            {
                HandleKind.FieldDefinition => "field",
                HandleKind.PropertyDefinition => "property",
                HandleKind.Parameter => "parameter",
                _ => throw new BadImageFormatException(),
            };
            var blob = reader.GetBlobReader(constant.Value);
            if ((blob.Length & 1) != 0)
            {
                throw new BadImageFormatException();
            }

            values.Add(new(category, MetadataTokens.GetToken(constant.Parent), blob.ReadUTF16(blob.Length)));
        }

        return values;
    }

    private static string RootName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        while (type.IsNested)
        {
            type = reader.GetTypeDefinition(type.GetDeclaringType());
        }

        string ns = reader.GetString(type.Namespace);
        string name = reader.GetString(type.Name);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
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

    private static IReadOnlyDictionary<string, IReadOnlySet<string>> ReadEmbeddedPdbSourceTypeMap(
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
            string fullTypeName = RootName(metadataReader, typeHandle);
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
}
