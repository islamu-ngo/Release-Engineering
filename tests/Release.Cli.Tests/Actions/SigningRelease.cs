using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Release.Cli.Tests.Actions;

internal sealed class SigningRelease
{
    internal const string Repository = "islamu-ngo/sample";
    internal const string Image = "ghcr.io/islamu-ngo/sample";
    internal const string Mirror = "registry.example.org/sample";
    internal const string Digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    internal const string Reference = Image + "@" + Digest;
    internal const string Sums = "SHA256SUMS";
    internal const string CallerRefusal = "Expected the caller release.yml at the release tag";
    internal const string FilesRefusal = "Expected flat regular release files";
    internal const string ChecksumsRefusal = "Noncanonical checksums, changed bytes or unexpected files";
    internal const string SubjectRefusal = "Release identity, inventory or signing subject mismatch";
    private const string Commit = "9d1588801234567890abcdef1234567890abcdef";
    private const string Manifest = "release-artifact-manifest.v1.json";
    private readonly ActionWorkspace _work;

    internal SigningRelease(ActionWorkspace work)
    {
        _work = work;
        Folder = Directory.CreateDirectory(Path.Combine(work.Path, "sealed files")).FullName;
        work.Env["DIRECTORY"] = Folder;
        work.Env["GITHUB_REPOSITORY"] = Repository;
        work.Env["GITHUB_REF_TYPE"] = "tag";
        work.Env["GITHUB_REF_NAME"] = "v0.1.0";
        work.Env["GITHUB_REF"] = "refs/tags/v0.1.0";
        work.Env["GITHUB_SHA"] = Commit;
        work.Env["GITHUB_WORKFLOW_REF"] = Repository + "/.github/workflows/release.yml@refs/tags/v0.1.0";
        foreach (string name in new[] { "contract-diff.v1.json", "release-context.v1.json", "release-notes.md", "release-rendering-context.v1.json" })
        {
            File.WriteAllText(At(name), "{}");
        }
    }

    internal string Folder { get; }
    internal string At(string name) => Path.Combine(Folder, name);
    internal string Hash(string name) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(At(name))));

    internal void AddPackages(Action<JsonArray>? mutate = null)
    {
        File.WriteAllText(At("cli.zip"), "hello");
        File.WriteAllText(At("tool.zip"), "world");
        File.WriteAllText(At("library.nupkg"), "data");
        File.WriteAllText(At("cli.zip.cdx.json"), """{"bomFormat":"CycloneDX"}""");
        File.WriteAllText(At("tool.zip.cdx.json"), """{"bomFormat":"CycloneDX","specVersion":"1.6"}""");
        JsonArray packages = [Package("cli.zip"), Package("tool.zip"), Package("library.nupkg")];
        mutate?.Invoke(packages);
        JsonObject catalog = new() { ["schemaVersion"] = 1, ["version"] = "0.1.0", ["commitOid"] = Commit, ["packages"] = packages };
        File.WriteAllText(At("release-packages.v1.json"), catalog.ToJsonString());
    }

    private JsonObject Package(string name)
    {
        JsonObject entry = new() { ["fileName"] = name, ["sha256"] = Hash(name), ["sizeBytes"] = new FileInfo(At(name)).Length };
        string sbom = name + ".cdx.json";
        if (File.Exists(At(sbom)))
        {
            entry["sbomFileName"] = sbom;
            entry["sbomSha256"] = Hash(sbom);
            entry["sbomSizeBytes"] = new FileInfo(At(sbom)).Length;
        }

        return entry;
    }

    internal void AddImages(string[]? references = null, string digest = Digest)
    {
        ReleaseImageManifestDocument catalog = new(1, "0.1.0", Commit,
            [new("sample", digest, references ?? [Reference, Mirror + "@" + Digest])]);
        File.WriteAllText(At("release-images.v1.json"), JsonSerializer.Serialize(catalog, ReleaseJsonContext.Default.ReleaseImageManifestDocument));
    }

    // Seal the actual bytes independently of catalog claims, including deliberately invalid ones.
    internal void Seal()
    {
        SealedArtifactEntry[] artifacts = Names().Where(name => name is not (Sums or Manifest))
            .Select(name => new SealedArtifactEntry(name, Path.GetExtension(name) is ".zip" or ".nupkg" ? "binary" : "metadata",
                Hash(name), new FileInfo(At(name)).Length)).ToArray();
        ReleaseArtifactManifestDocument manifest = new(1, Repository, "0.1.0", "v0.1.0", Commit, artifacts);
        File.WriteAllText(At(Manifest), JsonSerializer.Serialize(manifest, ReleaseJsonContext.Default.ReleaseArtifactManifestDocument));
        WriteChecksums();
    }

    private IEnumerable<string> Names() =>
        new DirectoryInfo(Folder).GetFiles().Select(file => file.Name).Order(StringComparer.Ordinal);

    internal string[] Inventory(bool includeChecksums = true) => Names()
        .Where(name => includeChecksums || name != Sums)
        .Select(name => $"{Hash(name)}  {name}").ToArray();

    internal void WriteChecksums() => File.WriteAllLines(At(Sums), Inventory(includeChecksums: false));

    internal async Task<Dictionary<string, string>> AcceptAsync(string subject)
    {
        await RunAsync(subject, 0);
        return File.ReadLines(_work.Output).Select(line => line.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
    }

    internal async Task RejectAsync(string subject, string category)
    {
        var refusal = await RunAsync(subject, 1);
        string diagnostic = refusal.StandardError.TrimEnd().Split('\n')[^1];
        if (!string.Equals(diagnostic, "sign-and-attest: " + category, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Signing fixture did not observe the expected refusal category.");
        }

        await Assert.That(new FileInfo(_work.Output).Length).IsEqualTo(0L);
    }

    private async Task<ProcessExecutionResult> RunAsync(string subject, int expectedExit)
    {
        await File.WriteAllTextAsync(_work.Output, string.Empty);
        _work.Env["SUBJECT"] = subject;
        return await _work.RunAsync("bash", [Path.Combine(_work.Root, "actions/sign-and-attest/subjects.sh")], Folder, expectedExit);
    }
}
