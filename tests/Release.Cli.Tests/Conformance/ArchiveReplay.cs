using System.Text.Json;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using static Release.Cli.Tests.Conformance.FixtureRepository;

namespace Release.Cli.Tests.Conformance;

internal sealed class ArchiveReplay(ActionWorkspace work, FixtureRepository repo)
{
    private readonly List<string> _entries = [];
    private readonly JsonArray _releases = [];

    public async Task VerifyAsync(string seal, EphemeralSshTrustFixture signer)
    {
        string version = repo.Version;
        string sums = Path.Combine(seal, "SHA256SUMS");
        string digest = PreflightBinary.Hash(sums);
        string relative = $"{Archive}/{version}";
        await signer.SignBlobAsync(sums, repo.Namespace);
        CopyTree(seal, Path.Combine(repo.Root, relative));
        await work.RunAsync(repo.Cli, ["sync-public-changelog"], repo.Root);
        await repo.GitAsync("add", "docs");
        await repo.GitAsync("checkout-index", "--all", $"--prefix={repo.Export}/");
        string copy = Path.Combine(repo.Export, relative);
        await Assert.That(Inventory(copy)).IsEqualTo(Inventory(seal));
        await CheckPublicAsync(digest);
        string before = Inventory(repo.Export);
        string[] verify = ["verify-checksums", "--directory", relative, .. repo.Identity, "--require-signature"];
        string[] check = ["sync-public-changelog", "--check"];
        await work.RunAsync(repo.Cli, verify, repo.Export);
        await work.RunAsync(repo.Cli, check, repo.Export);
        await Assert.That(Inventory(repo.Export)).IsEqualTo(before);

        string ledger = Inventory(Path.Combine(repo.Export, Public));
        string signature = Path.Combine(copy, "SHA256SUMS.sig");
        File.Delete(signature);
        await signer.SignBlobAsync(Path.Combine(copy, "SHA256SUMS"), "fixture.wrong.namespace");
        await work.RunAsync(repo.Cli, verify, repo.Export, expectedExit: 2);
        File.Copy(sums + ".sig", signature, overwrite: true);
        string notes = Path.Combine(copy, "release-notes.md");
        await File.AppendAllTextAsync(notes, "altered");
        var tamper = await work.RunAsync(repo.Cli, check, repo.Export, expectedExit: 2);
        await Assert.That(tamper.StandardError + tamper.StandardOut).Contains("artifact_digest_mismatch");
        File.Delete(notes);
        await work.RunAsync(repo.Cli, check, repo.Export, expectedExit: 2);
        await Assert.That(Inventory(Path.Combine(repo.Export, Public))).IsEqualTo(ledger);
        File.Copy(Path.Combine(seal, "release-notes.md"), notes);
        await Assert.That(Inventory(repo.Export)).IsEqualTo(before);
        await repo.CommitAsync($"chore(release): archive {version}");
        await Assert.That(await repo.GitAsync("status", "--porcelain")).IsEmpty();
    }

    private async Task CheckPublicAsync(string digest)
    {
        string slug = $"islamu-ngo/{repo.Shape}";
        string notes = $"{Archive}/{repo.Version}/release-notes.md";
        string tag = $"v{repo.Version}";
        _entries.Insert(0, $"- **[{tag}](https://github.com/{slug}/blob/main/{notes})** — commit `{repo.Head[..12]}`, `SHA256SUMS` `{digest[..12]}`");
        _releases.Insert(0, new JsonObject
        {
            ["version"] = repo.Version,
            ["tagName"] = tag,
            ["commitOid"] = repo.Head,
            ["sha256SumsDigest"] = digest,
            ["notesRelativePath"] = notes,
        });
        string expected = $"<!-- BEGIN GENERATED RELEASES -->\n{string.Join('\n', _entries)}\n<!-- END GENERATED RELEASES -->\n";
        string directory = Path.Combine(repo.Export, Public);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(directory, "README.md"))).IsEqualTo(expected);
        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["repositorySlug"] = slug,
            ["checksumNamespace"] = repo.Namespace,
            ["releases"] = _releases.DeepClone(),
        };
        var actual = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "publication-manifest.v1.json")));
        await Assert.That(JsonNode.DeepEquals(actual, manifest)).IsTrue();
    }
}
