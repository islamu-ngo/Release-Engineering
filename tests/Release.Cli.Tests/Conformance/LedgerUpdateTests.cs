using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;

namespace Release.Cli.Tests.Conformance;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class LedgerUpdateTests
{
    private const string Marker = "private-ledger-location";

    [Test]
    public async Task LedgerReceiptRejectsControlCharactersBeforeReplacingEitherFile()
    {
        using ActionWorkspace work = new();
        FixtureRepository notes = new(work, "Notes");
        string root = Path.Combine(work.Path, Marker + "\nrepo");
        string config = Directory.CreateDirectory(Path.Combine(root, "eng/release")).FullName;
        File.Copy(Path.Combine(notes.Data, "release.config.yaml"), Path.Combine(config, "release.config.yaml"));
        string ledger = Directory.CreateDirectory(Path.Combine(root, FixtureRepository.Public)).FullName;
        string manifest = Path.Combine(ledger, "publication-manifest.v1.json");
        string page = Path.Combine(ledger, "README.md");
        const string previous = "{\"releases\":[]}";
        await File.WriteAllTextAsync(manifest, previous);
        var result = await work.RunAsync(notes.Cli, ["sync-public-changelog", "--json"], root, expectedExit: 2);
        await Assert.That(result.StandardOut).IsEmpty();
        await Assert.That(result.StandardError).DoesNotContain(Marker);
        await Assert.That(result.StandardError).Contains("[public_changelog_layout_invalid]");
        await Assert.That(await File.ReadAllTextAsync(manifest)).IsEqualTo(previous);
        await Assert.That(File.Exists(page)).IsFalse();
    }

    [Test]
    [Arguments("update")]
    [Arguments("check")]
    [Arguments("missing")]
    public async Task LedgerJsonIdentifiesOnlySuccessfulOperations(string mode)
    {
        using ActionWorkspace work = new();
        using var signer = await EphemeralSshTrustFixture.CreateAsync();
        FixtureRepository notes = new(work, "Notes");
        string policy = await signer.WriteAllowedSignersAsync("current", notes.Namespace);
        string root = Path.Combine(work.Path, Marker + " = repo");
        string config = Directory.CreateDirectory(Path.Combine(root, "eng/release")).FullName;
        File.Copy(Path.Combine(notes.Data, "release.config.yaml"), Path.Combine(config, "release.config.yaml"));
        string manifest = Path.Combine(root, FixtureRepository.Public, "publication-manifest.v1.json");
        string page = Path.Combine(root, FixtureRepository.Public, "README.md");
        string[] command = ["sync-public-changelog", "--allowed-signers", policy];
        if (mode != "update")
        {
            await work.RunAsync(notes.Cli, command, root);
        }

        if (mode == "missing")
        {
            File.Delete(manifest);
        }

        byte[]? before = mode == "check" ? await File.ReadAllBytesAsync(manifest) : null;
        string[] options = mode == "update" ? [] : ["--check"];
        var run = await new ProcessRunner().RunAsync(new(notes.Cli, [.. command, "--json", .. options], root, work.Env));
        await Assert.That(run.IsSuccess).IsTrue();
        var result = run.Value!;
        bool leaked = result.StandardError.Contains(Marker, StringComparison.Ordinal);
        await Assert.That(leaked).IsFalse();
        if (mode == "missing")
        {
            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(result.StandardOut.Length).IsEqualTo(0);
            bool stale = result.StandardError.Contains("[public_changelog_out_of_sync]", StringComparison.Ordinal);
            await Assert.That(stale).IsTrue();
            await Assert.That(File.Exists(manifest)).IsFalse();
            return;
        }

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardError.Length).IsEqualTo(0);
        byte[] bytes = await File.ReadAllBytesAsync(manifest);
        bool unchanged = before is null || before.AsSpan().SequenceEqual(bytes);
        await Assert.That(unchanged).IsTrue();
        bool published = (await File.ReadAllTextAsync(page)).Contains(Marker, StringComparison.Ordinal)
            || Encoding.UTF8.GetString(bytes).Contains(Marker, StringComparison.Ordinal);
        await Assert.That(published).IsFalse();

        using var document = JsonDocument.Parse(result.StandardOut);
        JsonElement receipt = document.RootElement;
        string payload = receipt.GetRawText();
        bool framed = result.StandardOut == payload + "\n" && !payload.AsSpan().ContainsAny('\r', '\n');
        await Assert.That(framed).IsTrue();
        await Assert.That(receipt.EnumerateObject().Count()).IsEqualTo(6);
        await Assert.That(receipt.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
        bool correctCommand = receipt.GetProperty("command").GetString() == "sync-public-changelog";
        await Assert.That(correctCommand).IsTrue();
        await Assert.That(receipt.GetProperty("checked").GetBoolean()).IsEqualTo(mode == "check");
        await Assert.That(receipt.GetProperty("releaseCount").GetInt32()).IsEqualTo(0);
        bool exactPath = receipt.GetProperty("manifestPath").GetString() == manifest;
        bool exactDigest = receipt.GetProperty("manifestSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(bytes));
        await Assert.That(exactPath).IsTrue();
        await Assert.That(exactDigest).IsTrue();
    }

    [Test]
    [Arguments("valid")]
    [Arguments("missing")]
    [Arguments("human")]
    [Arguments("update")]
    [Arguments("count")]
    [Arguments("linked")]
    [Arguments("outside")]
    [Arguments("escaped-duplicate")]
    [Arguments("extra-document")]
    [Arguments("wrong-command")]
    [Arguments("extra-member")]
    [Arguments("baseline-swap")]
    [Arguments("candidate-swap")]
    public async Task LedgerReceiptMustBindEachCheckedInventoryBeforeSignatureVerification(string scenario)
    {
        using ActionWorkspace work = new();
        const string commit = "1111111111111111111111111111111111111111";
        string baseline = Directory.CreateDirectory(Path.Combine(work.Path, Marker + " = baseline")).FullName;
        string candidate = Directory.CreateDirectory(Path.Combine(work.Path, Marker + " = candidate")).FullName;
        Directory.CreateDirectory(Path.Combine(candidate, "archive"));
        string peer = Path.Combine(work.Root, "tests/TestChild/bin/Release/net10.0/TestChild.dll");
        work.Env["RELEASE_TEST_TOOL"] = "ledger";
        string policy = Path.Combine(work.Path, "policy");
        await File.WriteAllTextAsync(policy, "");

        async Task PrepareAsync(string root, bool first)
        {
            string record = first ? "" :
                $$"""{"version":"0.1.0","tagName":"v0.1.0","commitOid":"{{commit}}","notesRelativePath":"archive/release-notes.md"}""";
            string inventory = $$"""{"repositorySlug":"sample","checksumNamespace":"sample.release","releases":[{{record}}]}""";
            byte[] original = Encoding.UTF8.GetBytes(inventory + "\n");
            string path = Path.Combine(root, "manifest.json");
            await File.WriteAllBytesAsync(path, original);
            if (scenario == (first ? "baseline-swap" : "candidate-swap"))
            {
                // Identical JSON values and byte length, different final whitespace byte.
                await File.WriteAllTextAsync(Path.Combine(root, "replacement"), inventory + " ");
            }

            if (!first && scenario == "linked")
            {
                path = File.CreateSymbolicLink(Path.Combine(root, "alias"), path).FullName;
            }
            else if (!first && scenario == "outside")
            {
                path = Path.Combine(work.Path, "outside.json");
                await File.WriteAllBytesAsync(path, original);
            }

            int count = first ? 0 : 1;
            string human = $"sync_public_changelog_ok: releases={count} manifest={path}\n";
            string digest = Convert.ToHexStringLower(SHA256.HashData(original));
            string mode = !first && scenario == "update" ? "false" : "true";
            int reported = !first && scenario == "count" ? 2 : count;
            string json = $$"""{"schemaVersion":1,"command":"sync-public-changelog","checked":{{mode}},"releaseCount":{{reported}},"manifestPath":"{{JsonEncodedText.Encode(path)}}","manifestSha256":"{{digest}}"}""" + "\n";
            await File.WriteAllTextAsync(Path.Combine(root, "human"), human);
            await File.WriteAllTextAsync(Path.Combine(root, "json"), first ? json : scenario switch
            {
                "missing" => "",
                "human" => human,
                "escaped-duplicate" => "{\"ch\\u0065cked\":true," + json[1..],
                "extra-document" => json + json,
                "wrong-command" => json.Replace("sync-public-changelog", "ensure-tools", StringComparison.Ordinal),
                "extra-member" => "{\"unexpected\":true," + json[1..],
                _ => json,
            });
        }

        await PrepareAsync(baseline, true);
        await PrepareAsync(candidate, false);
        var run = await new ProcessRunner().RunAsync(new("dotnet",
            [work.BuildHost, "ledger-update", "--baseline", baseline, "--candidate", candidate, "--version", FixtureRepository.First,
                "--commit", commit, "--cli", peer, "--history-signers", policy, "--current-signers", policy, "--bootstrap"],
            work.Root, work.Env, Timeout: TimeSpan.FromMinutes(1)));
        await Assert.That(run.IsSuccess).IsTrue();
        var result = run.Value!;
        bool leaked = (result.StandardOut + result.StandardError).Contains(Marker, StringComparison.Ordinal);
        await Assert.That(leaked).IsFalse();
        bool accepted = scenario == "valid";
        await Assert.That(File.Exists(Path.Combine(candidate, "signature-requested"))).IsEqualTo(accepted);
        await Assert.That(result.ExitCode).IsEqualTo(accepted ? 0 : 1);
        string target = scenario == "baseline-swap" ? baseline : candidate;
        bool delivered = File.Exists(Path.Combine(target, "delivered"))
            && await File.ReadAllTextAsync(Path.Combine(target, "delivered")) == "json";
        await Assert.That(delivered).IsTrue();
        if (scenario is "baseline-swap" or "candidate-swap")
        {
            byte[] actual = await File.ReadAllBytesAsync(Path.Combine(target, "manifest.json"));
            await Assert.That(actual[^1]).IsEqualTo((byte)' ');
        }
    }

    [Test]
    public async Task InvalidLedgerSyntaxStopsBeforeVerifierLaunchOrWrites()
    {
        using ActionWorkspace work = new();
        string baseline = Directory.CreateDirectory(Path.Combine(work.Path, "baseline")).FullName;
        string candidate = Directory.CreateDirectory(Path.Combine(work.Path, "candidate")).FullName;
        string history = Path.Combine(work.Path, "history");
        string current = Path.Combine(work.Path, "current");
        await File.WriteAllTextAsync(history, "history");
        await File.WriteAllTextAsync(current, "current");

        // Git records its launch even though it cannot serve a ledger check.
        const string probe = "/usr/bin/git";
        string trace = Path.Combine(work.Path, "launches");
        work.Env["GIT_TRACE2_EVENT"] = trace;
        const string commit = "1111111111111111111111111111111111111111";
        string[] pairs = ["--baseline", baseline, "--candidate", candidate, "--version", FixtureRepository.First,
            "--commit", commit, "--cli", probe, "--history-signers", history, "--current-signers", current];
        string before = FixtureRepository.Inventory(work.Path);
        async Task RejectAsync(string[] arguments)
        {
            await work.RunAsync("dotnet", [work.BuildHost, .. arguments], expectedExit: 64);
            await Assert.That(FixtureRepository.Inventory(work.Path)).IsEqualTo(before);
        }

        for (int i = 0; i < pairs.Length; i += 2)
        {
            await RejectAsync(["ledger-update", .. pairs[..i], .. pairs[(i + 2)..]]);
            await RejectAsync(["ledger-update", .. pairs, pairs[i], pairs[i + 1]]);
        }

        await RejectAsync(["ledger-update", .. pairs[..^1]]);
        await RejectAsync(["ledger-update", .. pairs[..^1], " "]);
        await RejectAsync(["ledger-update", .. pairs[..^1], "--bootstrap"]);
        await RejectAsync(["ledger-update", .. pairs, "--bootstrap", "--bootstrap"]);
        await RejectAsync(["ledger-update", .. pairs, "--bootstrap", "true"]);
        await RejectAsync(["ledger-update", .. pairs, "--unknown", "value"]);
        await RejectAsync(["ledger-unknown", .. pairs]);

        var launched = await work.RunAsync("dotnet", [work.BuildHost, "ledger-update", .. pairs], expectedExit: 1);
        await Assert.That(launched.StandardError).Contains("ledger-check");
        await Assert.That(await File.ReadAllTextAsync(trace)).Contains("sync-public-changelog");
    }

    [Test]
    public async Task PositionalLedgerInputsAreUsageErrorsEvenWithBootstrap()
    {
        using ActionWorkspace work = new();
        string baseline = Directory.CreateDirectory(Path.Combine(work.Path, "baseline")).FullName;
        string candidate = Directory.CreateDirectory(Path.Combine(work.Path, "candidate")).FullName;
        string policy = Path.Combine(work.Path, "policy");
        await File.WriteAllTextAsync(policy, "policy");
        work.Env["GIT_TRACE2_EVENT"] = Path.Combine(work.Path, "launches");
        string before = FixtureRepository.Inventory(work.Path);
        await work.RunAsync("dotnet", [work.BuildHost, "ledger-update", baseline, candidate, FixtureRepository.First,
            "1111111111111111111111111111111111111111", "/usr/bin/git", policy, policy, "--bootstrap"], expectedExit: 64);
        await Assert.That(FixtureRepository.Inventory(work.Path)).IsEqualTo(before);
    }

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

        string[] firstCheck = [work.BuildHost, "ledger-update", "--candidate", prior, "--baseline", empty,
            "--version", FixtureRepository.First, "--commit", firstCommit, "--cli", notes.Cli,
            "--current-signers", previousPolicy, "--history-signers", history];
        string[] NextCheck(string commit) => [work.BuildHost, "ledger-update", "--current-signers", current, "--cli", notes.Cli,
            "--commit", commit, "--history-signers", history, "--baseline", prior,
            "--version", FixtureRepository.Next, "--candidate", candidate];
        string[] nextCheck = NextCheck(nextCommit);
        string firstSums = await AddAsync(prior, FixtureRepository.First, firstCommit, retired);
        await File.WriteAllTextAsync(firstSums + ".sigstore.json", "A");
        await work.RunAsync("dotnet", [.. firstCheck[..2], "--bootstrap", .. firstCheck[2..]]);
        var implicitBootstrap = await work.RunAsync("dotnet", firstCheck, expectedExit: 1);
        await Assert.That(implicitBootstrap.StandardError).Contains("--bootstrap");
        File.Delete(Path.Combine(empty, FixtureRepository.Public, "publication-manifest.v1.json"));
        var unavailable = await work.RunAsync("dotnet", [.. firstCheck, "--bootstrap"], expectedExit: 1);
        await Assert.That(unavailable.StandardError).Contains("changelog_out_of_sync");
        FixtureRepository.CopyTree(prior, candidate);
        string nextSums = await AddAsync(candidate, FixtureRepository.Next, nextCommit, active);
        await work.RunAsync("dotnet", nextCheck);
        var repeatedBootstrap = await work.RunAsync("dotnet", [.. nextCheck, "--bootstrap"], expectedExit: 1);
        await Assert.That(repeatedBootstrap.StandardError).Contains("--bootstrap");
        var wrongCommit = await work.RunAsync("dotnet", NextCheck(firstCommit), expectedExit: 1);
        await Assert.That(wrongCommit.StandardError).Contains("intended new release version and commit");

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
