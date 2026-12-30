using System.Security.Cryptography;
using System.Text.Json;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

public sealed class ArchiveRoundTripTests
{
    private const string Package = "Sample.0.1.0.nupkg";
    private const string Archive = "docs/internal/releases/0.1.0";
    private static readonly SemVerVersion Version = SemVerVersion.Parse("0.1.0").Value;
    private static readonly GitOid Commit = new("9d1588801234567890abcdef1234567890abcdef");
    private static readonly ReleaseConfig Config = PolicyTestFixtures.CreateSampleReleaseConfig(
        slug: "islamu-ngo/sample",
        displayName: "Sample",
        checksumNamespace: "islamu.sample.release-checksums") with
    {
        Deliverables = new DeliverablesConfig([], [new("nuget-tool", "nuget", "any", "nupkg", SbomMode.None)]),
    };

    [Test]
    public async Task CheckoutIndex_AfterOrdinaryStaging_PreservesEveryCountersignedMemberAsync()
    {
        using EphemeralSshTrustFixture steward = await EphemeralSshTrustFixture.CreateAsync();
        string source = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "source")).FullName;
        string checkout = Directory.CreateDirectory(Path.Combine(steward.RootDirectory, "checkout")).FullName;
        string root = await steward.RunGitAsync(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        foreach (string rule in new[] { ".gitignore", ".gitattributes" })
        {
            File.Copy(Path.Combine(root, rule), Path.Combine(source, rule));
        }

        await steward.RunGitAsync(source, "init", "--quiet");
        await steward.RunGitAsync(source, "config", "core.autocrlf", "true");
        await steward.RunGitAsync(source, "config", "core.safecrlf", "false");
        string archive = Path.Combine(source, Archive);
        ReleaseArtifactSealer sealer = new(Config);
        string stage = await PrepareCandidateAsync(steward.RootDirectory, packageBytes: 64);
        OperationResult<SealedReleaseOutcome> seal = await sealer.SealAsync(stage, Version, Commit, outputDirectory: archive);
        await Assert.That(seal.IsSuccess).IsTrue();
        await steward.SignBlobAsync(seal.Value!.Sha256SumsPath, Config.Trust.ChecksumNamespace.Value);
        string signers = await steward.WriteAllowedSignersAsync("allowed-signers", Config.Trust.ChecksumNamespace.Value);
        string[] names =
        [
            Package, "release-packages.v1.json", "release-notes.md", "release-context.v1.json",
            "release-rendering-context.v1.json", "contract-diff.v1.json", "release-artifact-manifest.v1.json",
            "SHA256SUMS", "SHA256SUMS.sig",
        ];
        string expected = Inventory(archive, names);
        await File.WriteAllTextAsync(Path.Combine(source, "unrelated.nupkg"), "local output");
        await File.WriteAllTextAsync(Path.Combine(archive, "excluded.key"), "ignore probe");

        await steward.RunGitAsync(source, "add", "--", ".");
        await steward.RunGitAsync(source, "checkout-index", "--all", $"--prefix={Path.TrimEndingDirectorySeparator(checkout)}/");

        string restored = Path.Combine(checkout, Archive);
        await Assert.That(File.Exists(Path.Combine(checkout, "unrelated.nupkg"))).IsFalse();
        await Assert.That(Inventory(restored, Directory.GetFiles(restored).Select(path => Path.GetFileName(path))))
            .IsEqualTo(expected);

        ReleaseWorkspace workspace = new();
        RepositoryFiles files = new();
        SyncLedger sync = new(workspace, new VerifyRelease(workspace, new SshBlobSignatureVerifier(new ProcessRunner()), files), new PublicChangelogSynchronizer());
        ReleaseConfig currentConfig = Config with { Deliverables = new DeliverablesConfig([], []) };
        var verified = await sync.SynchronizeAsync(currentConfig, checkout, allowedSignersOverridePath: signers);
        await Assert.That(verified.IsSuccess).IsTrue();
        await Assert.That(verified.Value!.ReleaseCount).IsEqualTo(1);

        ReleaseConfig current = Config with { Deliverables = new DeliverablesConfig(["browser"], []) };
        var replay = await sync.SynchronizeAsync(current, checkout, allowedSignersOverridePath: signers, checkOnly: true);
        await Assert.That(replay.IsSuccess).IsTrue();
        await Assert.That(replay.Value!.ReleaseCount).IsEqualTo(1);
        await Assert.That(Inventory(restored, names)).IsEqualTo(expected);

        string package = Path.Combine(restored, Package);
        await File.WriteAllBytesAsync(package, new byte[64]);
        var changed = await sync.SynchronizeAsync(current, checkout, allowedSignersOverridePath: signers, checkOnly: true);
        await Assert.That(changed.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactDigestMismatch);
        File.Delete(package);
        var missing = await sync.SynchronizeAsync(current, checkout, allowedSignersOverridePath: signers, checkOnly: true);
        await Assert.That(missing.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactMissing);
    }

    [Test]
    [Arguments(104_857_600, true)]
    [Arguments(104_857_601, false)]
    public async Task SealAsync_EnforcesGitBudgetPerPackageAsync(int packageBytes, bool fits)
    {
        using EphemeralSshTrustFixture fixture = await EphemeralSshTrustFixture.CreateAsync();
        string stage = await PrepareCandidateAsync(fixture.RootDirectory, packageBytes);
        ReleaseArtifactSealer sealer = new(Config);

        string destination = Path.Combine(fixture.RootDirectory, "sealed");
        OperationResult<SealedReleaseOutcome> result = await sealer.SealAsync(stage, Version, Commit, outputDirectory: destination);

        await Assert.That(result.IsSuccess).IsEqualTo(fits);
        if (!fits)
        {
            await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactSizeCeilingExceeded);
            await Assert.That(File.Exists(Path.Combine(stage, "SHA256SUMS"))).IsFalse();
            await Assert.That(Directory.Exists(destination)).IsFalse();
        }
    }

    private static string Inventory(string directory, IEnumerable<string> names) =>
        string.Join('\n', names.Order(StringComparer.Ordinal).Select(name =>
        {
            using FileStream stream = File.OpenRead(Path.Combine(directory, name));
            return $"{name} {stream.Length} {Convert.ToHexString(SHA256.HashData(stream))}";
        }));

    private static async Task<string> PrepareCandidateAsync(string root, int packageBytes)
    {
        string stage = Directory.CreateDirectory(Path.Combine(root, "stage")).FullName;
        using (FileStream package = File.Create(Path.Combine(stage, Package)))
        {
            package.Write("PK"u8);
            package.SetLength(packageBytes);
        }

        ReleasePackageManifestBuilder builder = new(Config.Deliverables);
        var manifest = await builder.BuildAsync(stage, Version, Commit);
        await Assert.That(manifest.IsSuccess).IsTrue();
        await File.WriteAllTextAsync(Path.Combine(stage, "release-packages.v1.json"),
            JsonSerializer.Serialize(manifest.Value!, ReleaseJsonContext.Default.ReleasePackageManifestDocument));
        await File.WriteAllTextAsync(Path.Combine(stage, "release-notes.md"), "# Release\r\n\r\nSample.\r\n");
        await File.WriteAllTextAsync(Path.Combine(stage, "release-context.v1.json"), "{}\r\n");
        await File.WriteAllTextAsync(Path.Combine(stage, "release-rendering-context.v1.json"), "[]\n");
        await File.WriteAllTextAsync(Path.Combine(stage, "contract-diff.v1.json"), "{}\n");
        return stage;
    }
}
