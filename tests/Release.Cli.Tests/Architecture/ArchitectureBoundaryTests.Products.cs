using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Architecture;

public sealed partial class ArchitectureBoundaryTests
{
    [Test]
    public async Task Distribution_EmbedsEachOfflineResourceOnlyInInfrastructure()
    {
        using ActionWorkspace work = new();
        var inputs = ProductImagePolicy.Inputs.Read(work.Root);
        foreach (var image in Distribution.Value)
        {
            ProductImagePolicy.Verify(image.AssemblyName, image, inputs);
        }

        await Assert.That(Distribution.Value.Count).IsEqualTo(4);
    }

    [Test]
    public async Task ProductPolicy_RejectsWrongGrantsRolesAndReferences()
    {
        using ActionWorkspace work = new();
        var inputs = ProductImagePolicy.Inputs.Read(work.Root);
        foreach (var image in Distribution.Value)
        {
            void Verify(AssemblyInspectionResult candidate) => ProductImagePolicy.Verify(image.AssemblyName, candidate, inputs);
            Verify(image);
            foreach (string[] grants in new string[][]
            {
                [], ["Release.Cli.Tests", "Release.Core"], ["Release.Cli.Tests", "Release.Cli.Tests"],
                ["Release.Cli.Tests, PublicKey=invalid"], ["Release.Cli.Tests "],
            })
            {
                await Assert.That(() => Verify(image with { Friends = grants })).Throws<InvalidDataException>().WithMessageContaining("friend grant");
            }

            await Assert.That(() => Verify(image with { HasEntryPoint = !image.HasEntryPoint }))
                .Throws<InvalidDataException>().WithMessageContaining("entry point role");
            await Assert.That(() => Verify(image with { ModuleName = "Other.dll" }))
                .Throws<InvalidDataException>().WithMessageContaining("module identity");
        }

        await Assert.That(() => DependencyGraph.VerifyProductReferences("Release.Core", ["Release.Application"]))
            .Throws<InvalidDataException>().WithMessageContaining("first-party references");
        await Assert.That(() => DependencyGraph.VerifyProductReferences("Release.Core", ["AsmResolver.PE"]))
            .Throws<InvalidDataException>().WithMessageContaining("reader/test reference");
    }

    [Test]
    public async Task ProductPolicy_DistinguishesUnauthorizedFriendFromMalformedAttributeWithoutDisclosure()
    {
        using ActionWorkspace work = new();
        var inputs = ProductImagePolicy.Inputs.Read(work.Root);
        byte[] core = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Release.Core.dll"));
        ProductImagePolicy.Verify("Release.Core", AssemblyIlInspector.Inspect(core), inputs);

        const string marker = "Private.Cli.Tests";
        int prolog = FriendProlog(core);
        byte[] replacement = Encoding.UTF8.GetBytes(marker);
        await Assert.That(replacement.Length).IsEqualTo("Release.Cli.Tests"u8.Length);
        replacement.CopyTo(core, prolog + 3);
        var changed = AssemblyIlInspector.Inspect(core);
        await Assert.That(changed.Friends is [marker]).IsTrue();
        await RejectAsync(() => ProductImagePolicy.Verify("Release.Core", changed, inputs), "friend grant");

        core[prolog] = 0;
        await RejectAsync(() => AssemblyIlInspector.Inspect(core), "Invalid managed image: metadata.");

        static async Task RejectAsync(Action inspect, string expected)
        {
            try
            {
                inspect();
            }
            catch (InvalidDataException error)
            {
                await Assert.That(error.Message == expected).IsTrue();
                await Assert.That(error.InnerException is null).IsTrue();
                await Assert.That(error.ToString().Contains(marker, StringComparison.OrdinalIgnoreCase)).IsFalse();
                return;
            }

            throw new InvalidOperationException($"Expected refusal: {expected}");
        }
    }

    private static int FriendProlog(byte[] core)
    {
        using MemoryStream stream = new(core, writable: false);
        using PEReader pe = new(stream);
        var reader = pe.GetMetadataReader();
        int start = pe.PEHeaders.MetadataStartOffset + reader.GetHeapMetadataOffset(HeapIndex.Blob);
        var heap = core.AsSpan(start, reader.GetHeapSize(HeapIndex.Blob));
        ReadOnlySpan<byte> friend = "Release.Cli.Tests"u8;
        int name = heap.IndexOf(friend);
        // The two-byte attribute prolog precedes the one-byte serialized string length.
        if (name < 3 || name != heap.LastIndexOf(friend) || heap.Slice(name - 3, 3) is not [1, 0, 17])
        {
            throw new InvalidOperationException("Expected one short friend grant in the core metadata.");
        }

        return start + name - 3;
    }

    [Test]
    public async Task ProductPolicy_RejectsMissingLinkedDuplicatedMovedAndChangedInputs()
    {
        using ActionWorkspace work = new();
        var inputs = ProductImagePolicy.Inputs.Read(work.Root);
        var owner = Distribution.Value.Single(image => image.AssemblyName == "Release.Infrastructure");
        var other = Distribution.Value.Single(image => image.AssemblyName == "Release.Application");
        foreach (string name in new[] { ProductImagePolicy.Lock, ProductImagePolicy.Template })
        {
            var resource = owner.Resources.Single(item => item.Name == name);
            var rest = owner.Resources.Where(item => item.Name != name).ToArray();
            foreach (var invalid in new[]
            {
                owner with { Resources = rest },
                owner with { Resources = [.. rest, resource with { Data = null }] },
                owner with { Resources = [.. owner.Resources, resource] },
                owner with { Resources = [.. rest, resource with { Data = [.. resource.Data!, 0] }] },
                other with { Resources = [.. other.Resources, resource] },
            })
            {
                await Assert.That(() => ProductImagePolicy.Verify(invalid.AssemblyName, invalid, inputs))
                    .Throws<InvalidDataException>().WithMessageContaining("resource mismatch: " + name);
            }

            byte[] marker = "private-islamu.event-never-print"u8.ToArray();
            var changed = owner with { Resources = [.. rest, resource with { Data = marker }] };
            var matching = name == ProductImagePolicy.Lock ? inputs with { Toolchain = marker } : inputs with { Cliff = marker };
            await Assert.That(() => ProductImagePolicy.Verify(owner.AssemblyName, changed, matching))
                .Throws<InvalidDataException>().WithMessageContaining("REL-INV-001: " + name);
        }
    }

    [Test]
    [NotInParallel]
    public async Task Distribution_RejectsUnreviewedEntriesAndManifestOnlyChanges()
    {
        using ActionWorkspace work = new();
        await work.RunAsync("dotnet", ["pack", "src/Release.Cli/Release.Cli.csproj", "--no-build",
            "--configuration", "Release", "-m:1", "-nr:false", "--output", work.Path]);
        byte[] packed = await File.ReadAllBytesAsync(Directory.GetFiles(work.Path, "*.nupkg").Single());
        using MemoryStream data = new(packed, writable: false);
        await using ZipArchive control = new(data, ZipArchiveMode.Read);
        await using Stream manifest = await control.GetEntry(PackageCensus.Manifest)!.OpenAsync();
        JsonNode deps = (await JsonNode.ParseAsync(manifest))!;
        string version = deps["libraries"]!.AsObject().Single(item => item.Key.StartsWith("Release.Cli/", StringComparison.Ordinal))
            .Key["Release.Cli/".Length..];
        var expected = PackageCensus.Expectations.Read(work.Root, ProductImagePolicy.Inputs.Read(work.Root));
        PackageCensus.Verify(control, version, expected);
        await Assert.That(control.GetEntry("tools/net10.0/any/zh-Hant/System.CommandLine.resources.dll")).IsNotNull();

        const string core = "tools/net10.0/any/Release.Core.dll";
        await RejectAsync(archive =>
        {
            archive.GetEntry(core)!.Delete();
            using Stream replacement = archive.CreateEntry(core).Open();
            using Stream wrong = control.GetEntry("tools/net10.0/any/Release.Application.dll")!.Open();
            wrong.CopyTo(replacement);
        }, "assembly identity");
        await RejectAsync(archive => Replace(archive, [1, 2, 3]), "invalid managed image");
        byte[] changed = [.. expected.Images["Release.Core"]];
        changed[2] ^= 1;
        await RejectAsync(archive => Replace(archive, changed), "publish bytes");
        var mismatch = expected with { Inputs = expected.Inputs with { Cliff = [0] } };
        await Assert.That(() => PackageCensus.Verify(control, version, mismatch))
            .Throws<InvalidDataException>().WithMessageContaining("resource mismatch: " + ProductImagePolicy.Template);

        static void Replace(ZipArchive archive, byte[] bytes)
        {
            archive.GetEntry(core)!.Delete();
            using Stream output = archive.CreateEntry(core).Open();
            output.Write(bytes);
        }

        foreach (string entry in new[]
        {
            "nested/AsmResolver.PE.dll", "Mono.Cecil.Rocks.dll", "tools/net10.0/any/foreign.DlL",
            "testhost.dll", "coverage.dll", "tools/net10.0/any/Release.Core.dll", PackageCensus.Manifest,
        })
        {
            await RejectAsync(archive => archive.CreateEntry(entry), entry);
        }

        await RejectAsync(archive => archive.GetEntry(PackageCensus.Manifest)!.Delete(), PackageCensus.Manifest);
        await RejectAsync(archive =>
        {
            deps["libraries"]!["Mono.Cecil/0.11.6"] = new JsonObject { ["type"] = "package" };
            archive.GetEntry(PackageCensus.Manifest)!.Delete();
            using Stream output = archive.CreateEntry(PackageCensus.Manifest).Open();
            using System.Text.Json.Utf8JsonWriter writer = new(output);
            deps.WriteTo(writer);
        }, "Mono.Cecil/0.11.6");

        async Task RejectAsync(Action<ZipArchive> mutate, string offending)
        {
            using MemoryStream copy = new();
            await copy.WriteAsync(packed);
            copy.Position = 0;
            await using ZipArchive archive = new(copy, ZipArchiveMode.Update);
            mutate(archive);
            await Assert.That(() => PackageCensus.Verify(archive, version, expected))
                .Throws<InvalidDataException>().WithMessageContaining(offending);
        }
    }
}
