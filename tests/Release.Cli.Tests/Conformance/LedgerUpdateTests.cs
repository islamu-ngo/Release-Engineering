using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;

namespace Release.Cli.Tests.Conformance;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class LedgerUpdateTests
{
    [Test]
    public async Task RotationPreservesOldEvidenceButOnlyCurrentKeysCanAuthorizeTheAddition()
    {
        using ActionWorkspace work = new();
        using var retired = await EphemeralSshTrustFixture.CreateAsync();
        using var active = await EphemeralSshTrustFixture.CreateAsync();
        FixtureRepository notes = new(work, "Notes");
        string previousPolicy = await retired.WriteAllowedSignersAsync("previous", notes.Namespace);
        string current = await active.WriteAllowedSignersAsync("current", notes.Namespace);
        string history = Path.Combine(work.Path, "enrolled");
        await File.WriteAllTextAsync(history, await File.ReadAllTextAsync(previousPolicy) + await File.ReadAllTextAsync(current));

        string empty = Path.Combine(work.Path, "empty");
        string prior = Path.Combine(work.Path, "reviewed");
        string candidate = Path.Combine(work.Path, "candidate");
        string config = Directory.CreateDirectory(Path.Combine(empty, "eng/release")).FullName;
        File.Copy(Path.Combine(notes.Data, "release.config.yaml"), Path.Combine(config, "release.config.yaml"));
        Task ProjectAsync(string root) => work.RunAsync(notes.Cli, ["sync-public-changelog", "--allowed-signers", history], root);
        await ProjectAsync(empty);
        FixtureRepository.CopyTree(empty, prior);

        string stage = Directory.CreateDirectory(Path.Combine(work.Path, "stage")).FullName;
        foreach (string file in new[] { "release-notes.md", "release-context.v1.json", "release-rendering-context.v1.json", "contract-diff.v1.json" })
        {
            await File.WriteAllTextAsync(Path.Combine(stage, file), "{}\n");
        }

        const string firstCommit = "1111111111111111111111111111111111111111";
        const string nextCommit = "2222222222222222222222222222222222222222";
        async Task<string> AddAsync(string root, string version, string commit, EphemeralSshTrustFixture signer)
        {
            string archive = Path.Combine(root, FixtureRepository.Archive, version);
            await work.RunAsync(notes.Cli, ["seal-artifacts", "--directory", stage, "--output-dir", archive,
                "--version", version, "--tag", $"v{version}", "--commit", commit], root);
            string sums = Path.Combine(archive, "SHA256SUMS");
            await signer.SignBlobAsync(sums, notes.Namespace);
            await ProjectAsync(root);
            return sums;
        }

        string[] firstCheck = [work.BuildHost, "ledger-update", empty, prior, FixtureRepository.First,
            firstCommit, notes.Cli, history, previousPolicy];
        string[] nextCheck = [work.BuildHost, "ledger-update", prior, candidate, FixtureRepository.Next,
            nextCommit, notes.Cli, history, current];
        string firstSums = await AddAsync(prior, FixtureRepository.First, firstCommit, retired);
        await File.WriteAllTextAsync(firstSums + ".sigstore.json", "A");
        await work.RunAsync("dotnet", [.. firstCheck, "--bootstrap"]);
        var implicitBootstrap = await work.RunAsync("dotnet", firstCheck, expectedExit: 1);
        await Assert.That(implicitBootstrap.StandardError).Contains("--bootstrap");
        File.Delete(Path.Combine(empty, FixtureRepository.Public, "publication-manifest.v1.json"));
        var unavailable = await work.RunAsync("dotnet", [.. firstCheck, "--bootstrap"], expectedExit: 1);
        await Assert.That(unavailable.StandardError).Contains("changelog_out_of_sync");
        FixtureRepository.CopyTree(prior, candidate);
        string nextSums = await AddAsync(candidate, FixtureRepository.Next, nextCommit, active);
        await work.RunAsync("dotnet", nextCheck);

        File.Delete(nextSums + ".sig");
        await retired.SignBlobAsync(nextSums, notes.Namespace);
        await work.RunAsync(notes.Cli, ["sync-public-changelog", "--check", "--allowed-signers", history], candidate);
        var obsolete = await work.RunAsync("dotnet", nextCheck, expectedExit: 1);
        await Assert.That(obsolete.StandardError).Contains("checksum_signature_invalid");
        File.Delete(nextSums + ".sig");
        await active.SignBlobAsync(nextSums, notes.Namespace);

        string oldArchive = Path.Combine(candidate, FixtureRepository.Archive, FixtureRepository.First);
        await File.WriteAllTextAsync(Path.Combine(oldArchive, "SHA256SUMS.sigstore.json"), "B");
        var replacement = await work.RunAsync("dotnet", nextCheck, expectedExit: 1);
        await Assert.That(replacement.StandardError).Contains("detached evidence changed");
        Directory.Delete(oldArchive, recursive: true);
        await ProjectAsync(candidate);
        string before = FixtureRepository.Inventory(candidate);
        var removal = await work.RunAsync("dotnet", nextCheck, expectedExit: 1);
        await Assert.That(removal.StandardError).Contains("previously reviewed release is missing");
        await Assert.That(FixtureRepository.Inventory(candidate)).IsEqualTo(before);
    }
}
