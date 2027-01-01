using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Architecture;

public sealed partial class ArchitectureBoundaryTests
{
    [Test]
    [Arguments("Release.Core", "Release.Application", "Release.Core.Models.ContractDiffSeverity")]
    [Arguments("Release.Application", "Release.Infrastructure", "Release.Application.Operations.PrepareRelease")]
    [Arguments("Release.Infrastructure", "Release.Cli", "Release.Infrastructure.Json.ReleaseJsonContext")]
    [Arguments("Release.Cli", "Release.Core", "Release.Cli.Program")]
    public async Task Census_RejectsKnownDeclarationInWrongProduct(string owner, string other, string declaration)
    {
        using ActionWorkspace work = new();
        var inputs = ProductImagePolicy.Inputs.Read(work.Root);
        foreach (string name in new[] { owner, other })
        {
            var product = Distribution.Value.Single(image => image.AssemblyName == name);
            ProductImagePolicy.Verify(name, product, inputs);
            DependencyGraph.VerifyProductReferences(name, product.ReferencedAssemblies);
            DependencyGraph.RequireClassified(name, product.SourceFileToTopLevelTypes.Values.SelectMany(types => types));
        }

        var source = Distribution.Value.Single(image => image.AssemblyName == owner);
        await Assert.That(source.SourceFileToTopLevelTypes.Values.SelectMany(types => types)).Contains(declaration);
        foreach (string name in new[] { owner, other })
        {
            var image = AssemblyIlInspector.Inspect(DeclarationImage(name, declaration));
            await Assert.That(image.AssemblyName).IsEqualTo(name);
            await Assert.That(image.ModuleName).IsEqualTo(name + ".dll");
            await Assert.That(image.DeclaredTypes.Single()).IsEqualTo(declaration);
            var authored = image.SourceFileToTopLevelTypes.Single();
            await Assert.That(authored.Key).IsEqualTo("WrongProduct.cs");
            await Assert.That(authored.Value.Single()).IsEqualTo(declaration);
            if (name == owner)
            {
                DependencyGraph.RequireClassified(image.AssemblyName, authored.Value);
            }
            else
            {
                try
                {
                    DependencyGraph.RequireClassified(image.AssemblyName, authored.Value);
                    throw new InvalidOperationException("Expected a declaration owner mismatch.");
                }
                catch (InvalidDataException error)
                {
                    await Assert.That(error.Message).IsEqualTo("declaration owner mismatch: " + other);
                }
            }
        }
    }

    private static byte[] DeclarationImage(string assemblyName, string declaration)
    {
        MetadataBuilder metadata = new();
        metadata.AddModule(0, metadata.GetOrAddString(assemblyName + ".dll"),
            metadata.GetOrAddGuid(new Guid("226aaecc-3554-4121-bb88-e79753069103")), default, default);
        metadata.AddAssembly(metadata.GetOrAddString(assemblyName), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.Sha256);
        var runtime = metadata.AddAssemblyReference(metadata.GetOrAddString("System.Runtime"), new Version(10, 0, 0, 0),
            default, default, 0, default);
        var firstField = MetadataTokens.FieldDefinitionHandle(1);
        var firstMethod = MetadataTokens.MethodDefinitionHandle(1);
        metadata.AddTypeDefinition(0, default, metadata.GetOrAddString("<Module>"), default, firstField, firstMethod);
        int separator = declaration.LastIndexOf('.');
        var type = metadata.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Abstract,
            metadata.GetOrAddString(declaration[..separator]), metadata.GetOrAddString(declaration[(separator + 1)..]),
            metadata.AddTypeReference(runtime, metadata.GetOrAddString("System"), metadata.GetOrAddString("Object")),
            firstField, firstMethod);

        // A methodless declaration reaches the census through its embedded PDB document record.
        MetadataBuilder pdb = new();
        var document = pdb.AddDocument(pdb.GetOrAddDocumentName("WrongProduct.cs"), default, default, default);
        BlobBuilder documents = new();
        documents.WriteCompressedInteger(MetadataTokens.GetRowNumber(document));
        pdb.AddCustomDebugInformation(type, pdb.GetOrAddGuid(new Guid("932e74bc-dba9-4478-8d46-0f32a7bab3d3")),
            pdb.GetOrAddBlob(documents));
        BlobBuilder symbols = new();
        new PortablePdbBuilder(pdb, metadata.GetRowCounts(), default).Serialize(symbols);
        DebugDirectoryBuilder debug = new();
        debug.AddEmbeddedPortablePdbEntry(symbols, 0x0100);
        ManagedPEBuilder pe = new(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder(),
            debugDirectoryBuilder: debug, deterministicIdProvider: static _ => new BlobContentId(Guid.Empty, 1));
        BlobBuilder bytes = new();
        pe.Serialize(bytes);
        return bytes.ToArray();
    }
}
