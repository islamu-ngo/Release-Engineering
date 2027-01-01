using System.Text;
using System.Text.Json;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static VerifyTUnit.Verifier;

namespace Release.Cli.Tests.Contracts;

public sealed class ReleasePackageManifestBuilderTests
{
    private const string SampleCommit = "9d1588801234567890abcdef1234567890abcdef";
    private const string Digest = "559aead08264d5795d3909718cdd05abd49572e84fe55590eef31a88a08fdffd";
    private const string Package = """
        {"id":"tool","surface":"cli","rid":"linux-x64","format":"zip","fileName":"sample-linux-x64.zip",
        "sha256":"559aead08264d5795d3909718cdd05abd49572e84fe55590eef31a88a08fdffd","sizeBytes":1,"mediaType":"application/zip",
        "sbomFileName":"sample-linux-x64.zip.cdx.json","sbomSha256":"df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c","sbomSizeBytes":1}
        """;

    [Test]
    public async Task Inventory_PublishesOnlyTheOwnerWhosePairWasValidated()
    {
        DeliverablesConfig config = new([],
            [new("tool", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "sample-*.zip")]);
        ArtifactClaim original = new("tool", "cli", "linux-x64", "zip", "sample-linux-x64.zip",
            Digest, 1, "application/zip", "sample-linux-x64.zip.cdx.json",
            "df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c", 2);
        var changed = original with { Id = "undeclared", FileName = "other.zip", SbomFileName = null };

        var result = ArtifactInventory.Create(config, new ChangingClaims(original, changed), 1, 2);

        await Assert.That(result.IsSuccess).IsTrue();
        var owner = result.Value!.Packages.Single();
        await Assert.That(owner.Id).IsEqualTo("tool");
        var binary = owner.File;
        var predicate = owner.Predicate ?? throw new InvalidOperationException("Missing validated predicate.");
        await Assert.That(binary.FileName).IsEqualTo("sample-linux-x64.zip");
        await Assert.That(predicate.FileName).IsEqualTo("sample-linux-x64.zip.cdx.json");
        await Assert.That((binary.Digest.Value, binary.SizeBytes)).IsEqualTo((Digest, 1L));
        await Assert.That((predicate.Digest.Value, predicate.SizeBytes))
            .IsEqualTo(("df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c", 2L));
    }

    // Model a caller replacing its sole entry after the first read, without a timing race.
    private sealed class ChangingClaims(ArtifactClaim original, ArtifactClaim replacement) : IReadOnlyList<ArtifactClaim>
    {
        private ArtifactClaim _current = original;
        public int Count => 1;
        public ArtifactClaim this[int index] => index == 0
            ? Interlocked.Exchange(ref _current, replacement)
            : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<ArtifactClaim> GetEnumerator()
        {
            yield return this[0];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Test]
    [Arguments("\"sbomFileName\":\"sample-linux-x64.zip.cdx.json\",")]
    [Arguments("\"sbomSha256\":\"df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c\",")]
    [Arguments(",\"sbomSizeBytes\":1")]
    public async Task Import_RejectsIncompletePredicate(string field)
    {
        ReleasePackageManifestBuilder builder = new(new DeliverablesConfig([],
            [new("tool", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "sample-*.zip")]));
        var result = Import(builder, Package.Replace(field, "", StringComparison.Ordinal));
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.PackageManifestInvalid);
        await Assert.That(result.Failure.Kind).IsEqualTo(FailureKind.Rejected);
    }

    [Test]
    public async Task Rendering_KeepsThePredicateOnItsOwnerWhenSortingMixedFormats()
    {
        using var work = new Actions.ActionWorkspace();
        string path = Path.Combine(work.Path, "release-packages.v1.json");
        const string extra = """
            {"id":"data","surface":"assets","rid":"any","format":"pack","fileName":"z.pack",
            "sha256":"df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c","sizeBytes":7,
            "mediaType":"application/octet-stream"}
            """;
        await File.WriteAllTextAsync(path,
            $$"""{"schemaVersion":1,"version":"0.1.0","commitOid":"{{SampleCommit}}","packages":[{{Package}},{{extra}}]}""");
        DeliverablesConfig config = new([],
            [new("tool", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "sample-*.zip"),
             new("data", "assets", "any", "pack", SbomMode.None)]);
        RenderingManifestLoader loader = new(config, SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));

        var result = await loader.LoadPackagesAsync(path, CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue();
        var packages = result.Value!;
        await Assert.That(packages.Count).IsEqualTo(2);
        await Assert.That(packages[0]).IsEqualTo(new PublicationPackage("data", "assets", "any", "pack", "z.pack",
            "df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c", 7));
        await Assert.That(packages[1]).IsEqualTo(new PublicationPackage("tool", "cli", "linux-x64", "zip",
            "sample-linux-x64.zip", Digest, 1, "sample-linux-x64.zip.cdx.json"));
    }

    [Test]
    [Arguments("\"cli\"", "\"other\"", "surface")]
    [Arguments("\"linux-x64\"", "\"any\"", "RID")]
    [Arguments("\"zip\"", "\"rpm\"", "format")]
    [Arguments("application/zip", "text/plain", "media type")]
    [Arguments("sample-linux-x64.zip", "other-linux-x64.zip", "pattern")]
    [Arguments("sample-linux-x64.zip", "sample-linux-x64.tgz", "extension")]
    [Arguments("sample-linux-x64.zip", "release-notes.md", "reserved")]
    [Arguments("sample-linux-x64.zip", "CON.zip", "portable")]
    [Arguments("sample-linux-x64.zip", "bad name.zip", "portable")]
    [Arguments("sample-linux-x64.zip", "nested/name.zip", "portable")]
    [Arguments("\"sizeBytes\":1", "\"sizeBytes\":0", "size")]
    [Arguments("sample-linux-x64.zip.cdx.json", "other.cdx.json", "pair")]
    [Arguments("\"sbomSizeBytes\":1", "\"sbomSizeBytes\":0", "SBOM size")]
    public async Task Import_RejectsEachConflictingClaim(string original, string replacement, string reason)
    {
        ReleasePackageManifestBuilder builder = new(new DeliverablesConfig([],
            [new("tool", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "sample-*.zip")]));
        var result = Import(builder, Package.Replace(original, replacement, StringComparison.Ordinal));
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Message!).Contains(reason);
    }

    [Test]
    public async Task Import_RejectsTwoOwnersAndUndeclaredSboms()
    {
        ReleasePackageManifestBuilder conflicting = new(new DeliverablesConfig([],
            [new("tool", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "sample-*.zip"),
             new("other", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "*.zip")]));
        string second = Package.Replace("\"tool\"", "\"other\"", StringComparison.Ordinal);
        await Assert.That(Import(conflicting, Package + "," + second).Message!).Contains("owner");
        string alias = second.Replace("sample-", "SAMPLE-", StringComparison.Ordinal);
        await Assert.That(Import(conflicting, Package + "," + alias).Message!).Contains("owner");
        string overlap = second.Replace("sample-", "another-", StringComparison.Ordinal);
        await Assert.That(Import(conflicting, Package + "," + overlap).Message!).Contains("also matches");
        ReleasePackageManifestBuilder noSbom = new(new DeliverablesConfig([],
            [new("tool", "cli", "linux-x64", "zip", SbomMode.None, "sample-*.zip")]));
        await Assert.That(Import(noSbom, Package).Message!).Contains("unexpected SBOM");
    }

    [Test]
    public async Task Import_HandwrittenPairMatchesActualPackageAndSbom()
    {
        DirectoryInfo stage = Directory.CreateTempSubdirectory("inventory-");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(stage.FullName, "sample-linux-x64.zip"), [65]);
            await File.WriteAllBytesAsync(Path.Combine(stage.FullName, "sample-linux-x64.zip.cdx.json"), [66]);
            ReleasePackageManifestBuilder builder = new(new DeliverablesConfig([],
                [new("tool", "cli", "linux-x64", "zip", SbomMode.CycloneDxJson, "sample-*.zip")]));
            var imported = Import(builder, Package);
            await Assert.That(imported.IsSuccess).IsTrue();
            var actual = await builder.BuildAsync(stage.FullName, SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));
            await Assert.That(actual.IsSuccess).IsTrue();
            var expected = new ReleasePackageEntry("tool", "cli", "linux-x64", "zip", "sample-linux-x64.zip",
                Digest, 1, "application/zip", "sample-linux-x64.zip.cdx.json",
                "df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c", 1);
            await Assert.That(actual.Value!.Packages.Single()).IsEqualTo(expected);
            var package = imported.Value!.Packages.Single();
            var predicate = package.Predicate ?? throw new InvalidOperationException("Missing imported predicate.");
            await Assert.That((package.Id, package.Surface, package.Rid, package.Format))
                .IsEqualTo((expected.Id, expected.Surface, expected.Rid, expected.Format));
            await Assert.That((package.File.FileName, package.File.Digest.Value, package.File.SizeBytes))
                .IsEqualTo((expected.FileName, expected.Sha256, expected.SizeBytes));
            await Assert.That((predicate.FileName, predicate.Digest.Value, predicate.SizeBytes))
                .IsEqualTo(("sample-linux-x64.zip.cdx.json", "df7e70e5021544f4834bbee64a9e3789febc4be81470df629cad6ddb03320a5c", 1L));
        }
        finally
        {
            stage.Delete(recursive: true);
        }
    }

    private static OperationResult<ArtifactInventory> Import(ReleasePackageManifestBuilder builder, string entries) =>
        builder.ParseAndValidateSchema(
            $$"""{"schemaVersion":1,"version":"0.1.0","commitOid":"{{SampleCommit}}","packages":[{{entries}}]}""",
            SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));

    [Test]
    public async Task BuildAsync_WhenDeclaredPackagesAndPairedSbomsPresent_EmitsCanonicalSnapshotAsync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"islamu-pkg-manifest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "sample-cli-0.1.0-linux-x64.tar.gz"), Encoding.UTF8.GetBytes("hello"));
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "sample-cli-0.1.0-linux-x64.tar.gz.cdx.json"), Encoding.UTF8.GetBytes("{\"bomFormat\":\"CycloneDX\"}"));
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "ISLAMU.Sample.0.1.0.nupkg"), Encoding.UTF8.GetBytes("nupkg-bytes"));

            DeliverablesConfig deliverables = new(
                [],
                [
                    new("cli-linux-x64", "cli", "linux-x64", "tar.gz", SbomMode.CycloneDxJson),
                    new("nuget-tool", "nuget", "any", "nupkg", SbomMode.None),
                ]);

            ReleasePackageManifestBuilder builder = new(deliverables);
            OperationResult<ReleasePackageManifestDocument> result = await builder.BuildAsync(
                tempDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit));

            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.Value!.Packages.Count).IsEqualTo(2);
            await Assert.That(result.Value.Packages[0].Sha256)
                .IsEqualTo("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824");

            string canonicalJson = JsonSerializer.Serialize(result.Value, ReleaseJsonContext.Default.ReleasePackageManifestDocument);
            await Verify(canonicalJson, extension: "json");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task BuildAsync_WhenRequiredSbomMissingOrPackageIsSymlink_FailsClosedAsync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"islamu-pkg-bad-{Guid.NewGuid():N}");
        string outsideFile = Path.Combine(Path.GetTempPath(), $"islamu-outside-pkg-{Guid.NewGuid():N}.tar.gz");
        Directory.CreateDirectory(tempDir);
        await File.WriteAllBytesAsync(outsideFile, Encoding.UTF8.GetBytes("outside"));

        try
        {
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "sample-cli-0.1.0-linux-x64.tar.gz"), Encoding.UTF8.GetBytes("archive"));

            DeliverablesConfig missingSbomDeliverables = new(
                [],
                [new("cli-linux-x64", "cli", "linux-x64", "tar.gz", SbomMode.CycloneDxJson)]);

            ReleasePackageManifestBuilder missingSbomBuilder = new(missingSbomDeliverables);
            OperationResult<ReleasePackageManifestDocument> missingSbom = await missingSbomBuilder.BuildAsync(
                tempDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit));

            await Assert.That(missingSbom.IsSuccess).IsFalse();
            await Assert.That(missingSbom.DiagnosticCode).IsEqualTo(DiagnosticCodes.PackageManifestInvalid);

            File.Delete(Path.Combine(tempDir, "sample-cli-0.1.0-linux-x64.tar.gz"));
            File.CreateSymbolicLink(Path.Combine(tempDir, "sample-cli-0.1.0-linux-x64.tar.gz"), outsideFile);

            DeliverablesConfig symlinkDeliverables = new(
                [],
                [new("cli-linux-x64", "cli", "linux-x64", "tar.gz", SbomMode.None)]);

            ReleasePackageManifestBuilder symlinkBuilder = new(symlinkDeliverables);
            OperationResult<ReleasePackageManifestDocument> symlinkResult = await symlinkBuilder.BuildAsync(
                tempDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit));

            await Assert.That(symlinkResult.IsSuccess).IsFalse();
            await Assert.That(symlinkResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactSymlinkRejected);
        }
        finally
        {
            if (File.Exists(outsideFile))
            {
                File.Delete(outsideFile);
            }

            Directory.Delete(tempDir, recursive: true);
        }
    }
}
