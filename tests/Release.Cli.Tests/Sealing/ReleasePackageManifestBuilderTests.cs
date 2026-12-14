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
