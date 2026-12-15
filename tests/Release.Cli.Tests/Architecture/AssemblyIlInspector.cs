using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Release.Cli.Tests.Architecture;

internal static class AssemblyIlInspector
{
    private static readonly Guid TypeDefinitionDocument = new("932e74bc-dba9-4478-8d46-0f32a7bab3d3");

    public static AssemblyInspectionResult Inspect(string assemblyPath)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader peReader = new(stream);
        MetadataReader reader = peReader.GetMetadataReader();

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
            ReferencedAssemblies: dependencies,
            DeclaredTypes: declared,
            TypeReferences: CompiledReferences.Read(assemblyPath),
            UserStrings: ReadUserStrings(reader),
            SourceFileToTopLevelTypes: ReadEmbeddedPdbSourceTypeMap(peReader, reader));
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
