using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Release.Core.Values;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static VerifyTUnit.Verifier;

namespace Release.Cli.Tests.Contracts;

public sealed class ReleaseArtifactSealerTests
{
    private const string SampleCommit = "9d1588801234567890abcdef1234567890abcdef";
    private const int LargeBinaryBytes = (17 * 1024 * 1024) + 123;

    [Test]
    public async Task Promotion_CompetingCompleteSetsHaveOneWinner()
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        string target = Path.Combine(fixture.RootDirectory, "completed");
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> left = ProduceAsync("left", first);
        Task<bool> right = ProduceAsync("right", second);
        await Task.WhenAll(first.Task, second.Task).WaitAsync(TimeSpan.FromSeconds(10));
        release.SetResult();
        bool[] outcomes = await Task.WhenAll(left, right);
        await Assert.That(outcomes.Count(success => success)).IsEqualTo(1);
        string winner = outcomes[0] ? "left" : "right";
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, "start"))).IsEqualTo(winner);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, "end"))).IsEqualTo(winner);
        await Assert.That(Directory.GetDirectories(fixture.RootDirectory).Length).IsEqualTo(1);

        async Task<bool> ProduceAsync(string origin, TaskCompletionSource ready)
        {
            var result = StagedDirectory.TryCreate(target, out var created);
            using StagedDirectory workspace = created!;
            await Assert.That(result.IsSuccess).IsTrue();
            await File.WriteAllTextAsync(Path.Combine(workspace.Scratch, "start"), origin);
            await File.WriteAllTextAsync(Path.Combine(workspace.Scratch, "end"), origin);
            ready.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return workspace.Promote(CancellationToken.None).IsSuccess;
        }
    }

    [Test]
    public async Task Promotion_InterruptedLastWriteAndCancellationNeverRollBackTheWinner()
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        string target = Path.Combine(fixture.RootDirectory, "completed");
        using CancellationTokenSource cancellation = new();
        var first = StagedDirectory.TryCreate(target, out var created);
        using (StagedDirectory workspace = created!)
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await File.WriteAllTextAsync(Path.Combine(workspace.Scratch, "first"), "previous");
            string last = Directory.CreateDirectory(Path.Combine(workspace.Scratch, "last")).FullName;
            var failed = await PathSafety.WriteFileAtomicallyAsync(last, "last"u8.ToArray(), overwrite: false);
            await Assert.That(failed.IsSuccess).IsFalse();
            await cancellation.CancelAsync();
            await Assert.That(() => workspace.Promote(cancellation.Token)).Throws<OperationCanceledException>();
        }

        await Assert.That(Directory.GetDirectories(fixture.RootDirectory).Length).IsEqualTo(0);
        using CancellationTokenSource after = new();
        var retry = StagedDirectory.TryCreate(target, out var next);
        using (StagedDirectory workspace = next!)
        {
            await Assert.That(retry.IsSuccess).IsTrue();
            await File.WriteAllTextAsync(Path.Combine(workspace.Scratch, "done"), "complete");
            await Assert.That(workspace.Promote(after.Token).IsSuccess).IsTrue();
            await after.CancelAsync();
        }

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, "done"))).IsEqualTo("complete");
    }

    [Test]
    [Arguments("existing")]
    [Arguments("nested")]
    [Arguments("linked-parent")]
    [Arguments("alias")]
    public async Task Seal_RejectsUnsafeDestinationsWithoutChangingTheSource(string kind)
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        string root = fixture.RootDirectory;
        string source = await CreateMetadataAsync(root, "source");
        string link = Path.Combine(root, "link");
        Directory.CreateSymbolicLink(link, root);
        string destination = kind switch
        {
            "existing" => Directory.CreateDirectory(Path.Combine(root, "existing")).FullName,
            "nested" => Path.Combine(source, "out"),
            "linked-parent" => Path.Combine(link, "out"),
            _ => Path.Combine(source, "..", "source"),
        };
        var result = await MetadataSealer().SealAsync(source, SemVerVersion.Parse("0.1.0").Value,
            new GitOid(SampleCommit), outputDirectory: destination);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(source).Length).IsEqualTo(4);
        await Assert.That(File.Exists(Path.Combine(destination, "SHA256SUMS"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(root, "out"))).IsFalse();
    }

    [Test]
    public async Task Seal_FailedLastMemberLeavesNoDestinationAndCanRetry()
    {
        using var fixture = await EphemeralSshTrustFixture.CreateAsync();
        string source = await CreateMetadataAsync(fixture.RootDirectory, "source");
        string destination = Path.Combine(fixture.RootDirectory, "sealed");
        string last = Path.Combine(source, "release-rendering-context.v1.json");
        File.Delete(last);
        var version = SemVerVersion.Parse("0.1.0").Value;
        var failed = await MetadataSealer().SealAsync(source, version, new GitOid(SampleCommit), destination);
        await Assert.That(failed.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactMissing);
        await Assert.That(Directory.Exists(destination)).IsFalse();
        await Assert.That(Directory.GetDirectories(fixture.RootDirectory).Length).IsEqualTo(1);
        await File.WriteAllTextAsync(last, "source");
        var retry = await MetadataSealer().SealAsync(source, version, new GitOid(SampleCommit), destination);
        await Assert.That(retry.IsSuccess).IsTrue();
        await Assert.That(Directory.GetFiles(destination).Length).IsEqualTo(6);
        await Assert.That(Directory.GetFiles(source).Length).IsEqualTo(4);
    }

    [Test]
    public async Task Seal_BudgetAppliesPerMetadataFileNotToTheirCombinedBytes()
    {
        using var work = new Actions.ActionWorkspace();
        string source = await CreateMetadataAsync(work.Path, "source");
        string notes = Path.Combine(source, "release-notes.md");
        const int limit = 4096;
        string exact = new('é', limit / 2);
        await File.WriteAllTextAsync(notes, exact);
        await File.WriteAllTextAsync(Path.Combine(source, "release-rendering-context.v1.json"),
            "[" + new string(' ', limit - 2) + "]");
        var version = SemVerVersion.Parse("0.1.0").Value;
        var commit = new GitOid(SampleCommit);
        var sealer = MetadataSealer(limit);
        string accepted = Path.Combine(work.Path, "accepted");
        var result = await sealer.SealAsync(source, version, commit, accepted);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That((await new ReleaseWorkspace().ReadAsync(
            MetadataConfig(), accepted, version, commit, CancellationToken.None)).IsSuccess).IsTrue();

        await File.AppendAllTextAsync(notes, "\n");
        string refused = Path.Combine(work.Path, "refused");
        var over = await sealer.SealAsync(source, version, commit, refused);
        await Assert.That(over.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactSizeCeilingExceeded);
        await Assert.That(Directory.Exists(refused)).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(work.Path).Length).IsEqualTo(2);
        await Assert.That(await File.ReadAllTextAsync(notes)).IsEqualTo(exact + "\n");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(accepted, "release-notes.md"))).IsEqualTo(exact);
    }

    [Test]
    [Arguments("release-artifact-manifest.v1.json")]
    [Arguments("SHA256SUMS")]
    public async Task Seal_BudgetRejectsOversizedGeneratedDocumentsBeforePromotion(string member)
    {
        using var work = new Actions.ActionWorkspace();
        string source = await CreateMetadataAsync(work.Path, "source");
        var version = SemVerVersion.Parse("0.1.0").Value;
        var commit = new GitOid(SampleCommit);
        string original = Path.Combine(work.Path, "original");
        var control = await MetadataSealer().SealAsync(source, version, commit, original);
        await Assert.That(control.IsSuccess).IsTrue();
        long length = new FileInfo(Path.Combine(original, member)).Length;
        long largest = Directory.GetFiles(original).Max(path => new FileInfo(path).Length);

        string exact = Path.Combine(work.Path, "exact");
        var exactSealer = MetadataSealer(largest);
        await Assert.That((await exactSealer.SealAsync(source, version, commit, exact)).IsSuccess).IsTrue();
        await Assert.That((await new ReleaseWorkspace().ReadAsync(
            MetadataConfig(), exact, version, commit, CancellationToken.None)).IsSuccess).IsTrue();

        string refused = Path.Combine(work.Path, "refused");
        var over = await MetadataSealer(length - 1).SealAsync(source, version, commit, refused);
        await Assert.That(over.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactSizeCeilingExceeded);
        await Assert.That(Directory.Exists(refused)).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(work.Path).Length).IsEqualTo(3);
        await Assert.That((await new ReleaseWorkspace().ReadAsync(
            MetadataConfig(), original, version, commit, CancellationToken.None)).IsSuccess).IsTrue();
    }

    private static ReleaseArtifactSealer MetadataSealer(long maximumMetadataFileBytes = 16L * 1024 * 1024) =>
        new(MetadataConfig(), maximumMetadataFileBytes);

    private static ReleaseConfig MetadataConfig() => PolicyTestFixtures.CreateSampleReleaseConfig(
        slug: "islamu-ngo/sample", displayName: "Sample", checksumNamespace: "islamu.sample.release-checksums");

    private static async Task<string> CreateMetadataAsync(string root, string name)
    {
        string directory = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        foreach (string file in new[] { "contract-diff.v1.json", "release-context.v1.json", "release-notes.md", "release-rendering-context.v1.json" })
        {
            await File.WriteAllTextAsync(Path.Combine(directory, file), name);
        }

        return directory;
    }

    [Test]
    public async Task SealAsync_WorstBreak2_StreamsLargeBinaryOver16MiBAndVerifiesRoundTripAsync()
    {
        string tempRoot = CreateTempDirectory();
        string stageDir = Path.Combine(tempRoot, "stage");
        string outputDir = Path.Combine(tempRoot, "sealed");
        Directory.CreateDirectory(stageDir);

        try
        {
            ReleaseConfig config = CreateHybridConfig();
            string largePkgPath = Path.Combine(stageDir, "sample-desktop-0.1.0-linux-x64.tar.gz");
            await WriteDeterministicLargeFileAsync(largePkgPath, LargeBinaryBytes);
            await WritePredicateAsync(largePkgPath);

            ReleasePackageManifestBuilder pkgBuilder = new(config.Deliverables);
            OperationResult<ReleasePackageManifestDocument> pkgManifest = await pkgBuilder.BuildAsync(
                stageDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit));
            await Assert.That(pkgManifest.IsSuccess).IsTrue();

            await WriteRequiredMetadataFilesAsync(stageDir, pkgManifest.Value!, includeImages: true);

            ReleaseArtifactSealer sealer = new(config);
            OperationResult<SealedReleaseOutcome> sealedOutcome = await sealer.SealAsync(
                stageDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit),
                outputDir);

            await Assert.That(sealedOutcome.IsSuccess).IsTrue().Because(sealedOutcome.DiagnosticCode ?? "valid hybrid release");
            await Assert.That(sealedOutcome.Value!.Sha256SumsContent.Contains("\r\n", StringComparison.Ordinal)).IsFalse();
            await Assert.That(sealedOutcome.Value.Manifest.Artifacts.Any(a =>
                a.FileName == "sample-desktop-0.1.0-linux-x64.tar.gz"
                && a.Tier == "binary"
                && a.SizeBytes == LargeBinaryBytes)).IsTrue();

            OperationResult<VerifiedBundle> verified = await new ReleaseWorkspace().ReadAsync(
                config,
                outputDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit),
                CancellationToken.None);
            await Assert.That(verified.IsSuccess).IsTrue();

            // Verify existing output clobber fails closed.
            OperationResult<SealedReleaseOutcome> clobberAttempt = await sealer.SealAsync(
                stageDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit),
                outputDir);
            await Assert.That(clobberAttempt.IsSuccess).IsFalse();
            await Assert.That(clobberAttempt.DiagnosticCode).IsEqualTo(DiagnosticCodes.OutputExistsNoClobber);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task SealAsync_WorstBreak2_RejectsOneByteTamperExtraFileSymlinkAndMetadataCeilingAsync()
    {
        string tempRoot = CreateTempDirectory();
        string stageDir = Path.Combine(tempRoot, "stage");
        string outsideFile = Path.Combine(tempRoot, "outside.txt");
        Directory.CreateDirectory(stageDir);
        await File.WriteAllTextAsync(outsideFile, "outside");

        try
        {
            ReleaseConfig config = CreatePackageOnlyConfig();
            string pkgPath = Path.Combine(stageDir, "sample-cli-0.1.0-linux-x64.tar.gz");
            await File.WriteAllBytesAsync(pkgPath, Encoding.UTF8.GetBytes("original-binary-payload"));
            await WritePredicateAsync(pkgPath);

            ReleasePackageManifestBuilder pkgBuilder = new(config.Deliverables);
            OperationResult<ReleasePackageManifestDocument> pkgManifest = await pkgBuilder.BuildAsync(
                stageDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit));
            await Assert.That(pkgManifest.IsSuccess).IsTrue();

            await WriteRequiredMetadataFilesAsync(stageDir, pkgManifest.Value!, includeImages: false);
            ReleaseArtifactSealer sealer = new(config);
            SemVerVersion version = SemVerVersion.Parse("0.1.0").Value;
            GitOid commit = new(SampleCommit);

            // 1. One-byte tamper against release-packages.v1.json
            await File.WriteAllBytesAsync(pkgPath, Encoding.UTF8.GetBytes("original-binary-payloa!"));
            OperationResult<SealedReleaseOutcome> tamperResult = await sealer.SealAsync(stageDir, version, commit, Path.Combine(tempRoot, "out1"));
            await Assert.That(tamperResult.IsSuccess).IsFalse();
            await Assert.That(tamperResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactDigestMismatch);

            // Restore original bytes, inject undeclared extra file
            await File.WriteAllBytesAsync(pkgPath, Encoding.UTF8.GetBytes("original-binary-payload"));
            string extraPath = Path.Combine(stageDir, "rogue-extra.bin");
            await File.WriteAllTextAsync(extraPath, "rogue");
            OperationResult<SealedReleaseOutcome> extraResult = await sealer.SealAsync(stageDir, version, commit, Path.Combine(tempRoot, "out2"));
            await Assert.That(extraResult.IsSuccess).IsFalse();
            await Assert.That(extraResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactExtraFileRejected);
            File.Delete(extraPath);

            // Inject symlink escaping staging
            string linkPath = Path.Combine(stageDir, "release-notes.md");
            File.Delete(linkPath);
            File.CreateSymbolicLink(linkPath, outsideFile);
            OperationResult<SealedReleaseOutcome> symlinkResult = await sealer.SealAsync(stageDir, version, commit, Path.Combine(tempRoot, "out3"));
            await Assert.That(symlinkResult.IsSuccess).IsFalse();
            await Assert.That(symlinkResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactSymlinkRejected);

            // Exceed metadata ceiling with small custom limit
            File.Delete(linkPath);
            await File.WriteAllTextAsync(linkPath, new string('x', 2048));
            ReleaseArtifactSealer tightSealer = new(config, maximumMetadataFileBytes: 1024);
            OperationResult<SealedReleaseOutcome> ceilingResult = await tightSealer.SealAsync(stageDir, version, commit, Path.Combine(tempRoot, "out4"));
            await Assert.That(ceilingResult.IsSuccess).IsFalse();
            await Assert.That(ceilingResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ArtifactSizeCeilingExceeded);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task SealAsync_WhenCleanStagingSealed_MatchesCanonicalManifestSnapshotAsync()
    {
        string tempRoot = CreateTempDirectory();
        string stageDir = Path.Combine(tempRoot, "stage");
        string outDir = Path.Combine(tempRoot, "sealed");
        Directory.CreateDirectory(stageDir);

        try
        {
            ReleaseConfig config = CreatePackageOnlyConfig();
            await File.WriteAllBytesAsync(Path.Combine(stageDir, "sample-cli-0.1.0-linux-x64.tar.gz"), Encoding.UTF8.GetBytes("hello"));
            await WritePredicateAsync(Path.Combine(stageDir, "sample-cli-0.1.0-linux-x64.tar.gz"));

            ReleasePackageManifestBuilder pkgBuilder = new(config.Deliverables);
            OperationResult<ReleasePackageManifestDocument> pkgManifest = await pkgBuilder.BuildAsync(
                stageDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit));
            await Assert.That(pkgManifest.IsSuccess).IsTrue();

            await WriteRequiredMetadataFilesAsync(stageDir, pkgManifest.Value!, includeImages: false);

            ReleaseArtifactSealer sealer = new(config);
            OperationResult<SealedReleaseOutcome> sealedOutcome = await sealer.SealAsync(
                stageDir,
                SemVerVersion.Parse("0.1.0").Value,
                new GitOid(SampleCommit),
                outDir);

            await Assert.That(sealedOutcome.IsSuccess).IsTrue();
            string manifestJson = JsonSerializer.Serialize(sealedOutcome.Value!.Manifest, ReleaseJsonContext.Default.ReleaseArtifactManifestDocument);
            string stagedJson = await File.ReadAllTextAsync(Path.Combine(outDir, "release-artifact-manifest.v1.json"));
            await Assert.That(stagedJson).IsEqualTo(manifestJson + "\n");
            await Verify(stagedJson, extension: "json");

            const string expected = """
                80f3d90666804a9335821cdb40782458835ffedaef33088bd1dc5eb3ef85ce61  contract-diff.v1.json
                cbb27abd44b862635db8c89d28ad64c2701b5c363fe2d9b0bb9904ba33ee2889  release-artifact-manifest.v1.json
                80f3d90666804a9335821cdb40782458835ffedaef33088bd1dc5eb3ef85ce61  release-context.v1.json
                536806a440f39a5b858706083400c274d8b79e7b4854ec30c955daf9166457c5  release-notes.md
                f603fd3893fa8d6680254bf3d081c87958016bc067a2e3ad335007b654d6749d  release-packages.v1.json
                37517e5f3dc66819f61f5a7bb8ace1921282415f10551d2defa5c3eb0985b570  release-rendering-context.v1.json
                2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824  sample-cli-0.1.0-linux-x64.tar.gz
                c34b0521995721379680436a0a0c7d26476090dd6a469c3ae2bc32efe77feb71  sample-cli-0.1.0-linux-x64.tar.gz.cdx.json
                """;
            byte[] sums = await File.ReadAllBytesAsync(Path.Combine(outDir, "SHA256SUMS"));
            await Assert.That(sums.SequenceEqual(Encoding.UTF8.GetBytes(expected + "\n"))).IsTrue();
            await Assert.That(Directory.GetFiles(outDir).Length).IsEqualTo(9);
            foreach (string line in expected.Split('\n'))
            {
                string[] fields = line.Split("  ", StringSplitOptions.None);
                byte[] member = await File.ReadAllBytesAsync(Path.Combine(outDir, fields[1]));
                await Assert.That(Convert.ToHexStringLower(SHA256.HashData(member))).IsEqualTo(fields[0]);
            }
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    [Arguments("name")]
    [Arguments("digest")]
    [Arguments("missing")]
    [Arguments("duplicate")]
    public async Task Seal_RefusesMisdirectedPredicatesEvenWithMatchingCatalogHashes(string change)
    {
        using var work = new Actions.ActionWorkspace();
        string stage = Directory.CreateDirectory(Path.Combine(work.Path, "stage")).FullName;
        string package = Path.Combine(stage, "sample-cli-0.1.0-linux-x64.tar.gz");
        await File.WriteAllTextAsync(package, "hello");
        await WritePredicateAsync(package);
        string report = await File.ReadAllTextAsync(package + ".cdx.json");
        string altered = change switch
        {
            "name" => report.Replace("linux-x64", "linux-arm64", StringComparison.Ordinal),
            "digest" => report.Replace("sha256:2c", "sha256:3c", StringComparison.Ordinal),
            "missing" => """{"bomFormat":"CycloneDX","specVersion":"1.6"}""",
            "duplicate" => report.Replace("\"type\":", "\"type\":\"other\",\"type\":", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };
        await File.WriteAllTextAsync(package + ".cdx.json", altered);
        var config = CreatePackageOnlyConfig();
        var version = SemVerVersion.Parse("0.1.0").Value;
        var commit = new GitOid(SampleCommit);
        var catalog = await new ReleasePackageManifestBuilder(config.Deliverables).BuildAsync(stage, version, commit);
        await Assert.That(catalog.IsSuccess).IsTrue();
        await WriteRequiredMetadataFilesAsync(stage, catalog.Value!, includeImages: false);
        string output = Path.Combine(work.Path, "seal");
        var result = await new ReleaseArtifactSealer(config).SealAsync(stage, version, commit, output);
        await Assert.That(result.DiagnosticCode).IsEqualTo(DiagnosticCodes.PackageManifestInvalid);
        await Assert.That(Directory.Exists(output)).IsFalse();
    }

    [Test]
    [Arguments("intact")]
    [Arguments("exchanged")]
    [Arguments("changed")]
    public async Task Seal_BindsEqualContentPackagesToTheirOwnPredicates(string scenario)
    {
        using var work = new Actions.ActionWorkspace();
        string stage = await CreateMetadataAsync(work.Path, "stage");
        string output = Path.Combine(work.Path, "sealed");
        var config = CreatePackageOnlyConfig() with
        {
            Deliverables = new DeliverablesConfig([],
                [new("first", "cli", "any", "zip", SbomMode.CycloneDxJson, "z.zip"),
                 new("second", "cli", "any", "zip", SbomMode.CycloneDxJson, "a.zip")]),
        };
        string a = Path.Combine(stage, "a.zip");
        string z = Path.Combine(stage, "z.zip");
        await File.WriteAllTextAsync(a, "hello");
        await File.WriteAllTextAsync(z, "hello");
        await WritePredicateAsync(a);
        await WritePredicateAsync(z);
        string reportA = await File.ReadAllTextAsync(a + ".cdx.json");
        string reportZ = await File.ReadAllTextAsync(z + ".cdx.json");
        if (scenario == "exchanged")
        {
            // Catalog the exchange itself so all sizes and digests still match.
            await File.WriteAllTextAsync(a + ".cdx.json", reportZ);
            await File.WriteAllTextAsync(z + ".cdx.json", reportA);
        }

        var version = SemVerVersion.Parse("0.1.0").Value;
        var commit = new GitOid(SampleCommit);
        var catalog = await new ReleasePackageManifestBuilder(config.Deliverables).BuildAsync(stage, version, commit);
        await Assert.That(catalog.IsSuccess).IsTrue();
        await WriteRequiredMetadataFilesAsync(stage, catalog.Value!, includeImages: false);
        if (scenario == "changed")
        {
            // Still a valid subject, but not the exact cataloged bytes.
            await File.WriteAllTextAsync(z + ".cdx.json", reportZ.Replace("1.6", "1.5", StringComparison.Ordinal));
        }

        var result = await new ReleaseArtifactSealer(config).SealAsync(stage, version, commit, output);

        if (scenario == "intact")
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(output, "a.zip.cdx.json"))).IsEqualTo(reportA);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(output, "z.zip.cdx.json"))).IsEqualTo(reportZ);
            return;
        }

        await Assert.That(result.DiagnosticCode).IsEqualTo(scenario == "exchanged"
            ? DiagnosticCodes.PackageManifestInvalid
            : DiagnosticCodes.ArtifactDigestMismatch);
        await Assert.That(Directory.Exists(output)).IsFalse();
    }

    private static async Task WritePredicateAsync(string package)
    {
        await using var input = File.OpenRead(package);
        string digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(input));
        await File.WriteAllTextAsync(package + ".cdx.json", $$$$"""
            {"bomFormat":"CycloneDX","specVersion":"1.6","metadata":{"component":{"type":"file","name":"{{{{Path.GetFileName(package)}}}}","version":"sha256:{{{{digest}}}}"}}}

            """);
    }

    private static ReleaseConfig CreateHybridConfig()
    {
        ReleaseConfig baseCfg = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-hybrid",
            "Sample Hybrid",
            "islamu.sample-hybrid.release-checksums");

        return baseCfg with
        {
            Deliverables = new DeliverablesConfig(
                ["browser"],
                [new("desktop-linux-x64", "desktop", "linux-x64", "tar.gz", SbomMode.CycloneDxJson)]),
        };
    }

    private static ReleaseConfig CreatePackageOnlyConfig()
    {
        ReleaseConfig baseCfg = PolicyTestFixtures.CreateSampleReleaseConfig(
            "islamu-ngo/sample-cli",
            "Sample CLI",
            "islamu.sample-cli.release-checksums");

        return baseCfg with
        {
            Deliverables = new DeliverablesConfig(
                [],
                [new("cli-linux-x64", "cli", "linux-x64", "tar.gz", SbomMode.CycloneDxJson)]),
        };
    }

    private static async Task WriteRequiredMetadataFilesAsync(
        string stageDir,
        ReleasePackageManifestDocument pkgManifest,
        bool includeImages)
    {
        await File.WriteAllTextAsync(Path.Combine(stageDir, "release-notes.md"), "# Release 0.1.0\n");
        await File.WriteAllTextAsync(Path.Combine(stageDir, "release-context.v1.json"), "{\"schemaVersion\":1}\n");
        await File.WriteAllTextAsync(Path.Combine(stageDir, "release-rendering-context.v1.json"), "[]\n");
        await File.WriteAllTextAsync(Path.Combine(stageDir, "contract-diff.v1.json"), "{\"schemaVersion\":1}\n");
        await File.WriteAllTextAsync(
            Path.Combine(stageDir, "release-packages.v1.json"),
            JsonSerializer.Serialize(pkgManifest, ReleaseJsonContext.Default.ReleasePackageManifestDocument) + "\n");

        if (includeImages)
        {
            const string digest = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            ReleaseImageManifestDocument imgDoc = new(
                1,
                "0.1.0",
                SampleCommit,
                [new("browser", digest, [$"ghcr.io/islamu-ngo/sample-hybrid-browser@{digest}"])]);
            await File.WriteAllTextAsync(
                Path.Combine(stageDir, "release-images.v1.json"),
                JsonSerializer.Serialize(imgDoc, ReleaseJsonContext.Default.ReleaseImageManifestDocument) + "\n");
        }
    }

    private static async Task WriteDeterministicLargeFileAsync(string path, int totalBytes)
    {
        byte[] chunk = new byte[64 * 1024];
        for (int i = 0; i < chunk.Length; i++)
        {
            chunk[i] = (byte)(i % 251);
        }

        await using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        int remaining = totalBytes;
        while (remaining > 0)
        {
            int toWrite = Math.Min(remaining, chunk.Length);
            await stream.WriteAsync(chunk.AsMemory(0, toWrite));
            remaining -= toWrite;
        }
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"islamu-sealer-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
