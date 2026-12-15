using System.Text;
using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Configuration.Models;
using Release.Cli.Primitives;
using Release.Cli.Sealing;
using Release.Cli.Sealing.Models;
using Release.Cli.Serialization;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static VerifyTUnit.Verifier;

namespace Release.Cli.Tests.Sealing;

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
            [new("tool", "cli", "linux-x64", "zip", "cyclonedx-json", "sample-*.zip")]));
        var result = Import(builder, Package.Replace(original, replacement, StringComparison.Ordinal));
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Message!).Contains(reason);
    }

    [Test]
    public async Task Import_RejectsTwoOwnersAndUndeclaredSboms()
    {
        ReleasePackageManifestBuilder conflicting = new(new DeliverablesConfig([],
            [new("tool", "cli", "linux-x64", "zip", "cyclonedx-json", "sample-*.zip"),
             new("other", "cli", "linux-x64", "zip", "cyclonedx-json", "*.zip")]));
        string second = Package.Replace("\"tool\"", "\"other\"", StringComparison.Ordinal);
        await Assert.That(Import(conflicting, Package + "," + second).Message!).Contains("owner");
        string alias = second.Replace("sample-", "SAMPLE-", StringComparison.Ordinal);
        await Assert.That(Import(conflicting, Package + "," + alias).Message!).Contains("owner");
        string overlap = second.Replace("sample-", "another-", StringComparison.Ordinal);
        await Assert.That(Import(conflicting, Package + "," + overlap).Message!).Contains("also matches");
        ReleasePackageManifestBuilder noSbom = new(new DeliverablesConfig([],
            [new("tool", "cli", "linux-x64", "zip", "none", "sample-*.zip")]));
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
                [new("tool", "cli", "linux-x64", "zip", "cyclonedx-json", "sample-*.zip")]));
            var imported = Import(builder, Package);
            await Assert.That(imported.IsSuccess).IsTrue();
            var actual = await builder.BuildAsync(stage.FullName, SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));
            await Assert.That(actual.IsSuccess).IsTrue();
            await Assert.That(actual.Value!.Packages.Single()).IsEqualTo(imported.Value!.Packages.Single());
            await Assert.That(actual.Value.Packages.Single().Sha256).IsEqualTo(Digest);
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
                    new("cli-linux-x64", "cli", "linux-x64", "tar.gz", "cyclonedx-json"),
                    new("nuget-tool", "nuget", "any", "nupkg", "none"),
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
                [new("cli-linux-x64", "cli", "linux-x64", "tar.gz", "cyclonedx-json")]);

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
                [new("cli-linux-x64", "cli", "linux-x64", "tar.gz", "none")]);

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
