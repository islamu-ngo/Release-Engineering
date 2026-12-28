using System.Text.Json;
using Release.Cli.Tests.Actions;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;

namespace Release.Cli.Tests.Conformance;

internal sealed class ReleaseActions(ActionWorkspace work, FixtureRepository repo)
{
    private const string Packages = "release-packages.v1.json";

    public async Task<string> PrepareAsync(PreflightBinary binary, ImageEvidence[] images)
    {
        string slug = $"islamu-ngo/{repo.Shape}";
        string action = Path.Combine(work.Root, "actions/prepare-and-seal");
        work.Env["GITHUB_ACTION_PATH"] = action;
        work.Env["GITHUB_REPOSITORY"] = slug;
        work.Env["GITHUB_REF"] = $"refs/tags/v{repo.Version}";
        work.Env["GITHUB_REF_TYPE"] = "tag";
        work.Env["GITHUB_REF_NAME"] = $"v{repo.Version}";
        work.Env["GITHUB_WORKFLOW_REF"] = $"{slug}/.github/workflows/release.yml@refs/tags/v{repo.Version}";
        work.Env["GITHUB_SHA"] = work.Env["RELEASE_COMMIT"] = repo.Head;
        work.Env["RELEASE_VERSION"] = repo.Version;
        work.Env["STAGE"] = repo.Stage;
        work.Env["CLI_MODE"] = "standalone";
        work.Env["CLI_REVISION"] = work.Env["CLI_ACTION_REF"] = binary.Revision;
        work.Env["CLI_ARCHIVE"] = binary.Archive;
        work.Env["CLI_ARCHIVE_SHA256"] = binary.ArchiveDigest;
        work.Env["CLI_SHA256"] = binary.Digest;
        var originals = Directory.GetFiles(repo.Stage).ToDictionary(path => Path.GetFileName(path), PreflightBinary.Hash);
        File.Delete(work.Output);
        await work.RunAsync("bash", [Path.Combine(action, "prepare.sh")], repo.Root);
        var outputs = await OutputsAsync();
        await Assert.That(outputs.Count).IsEqualTo(2);
        string seal = Path.Combine(repo.Output, "transfer");
        FixtureRepository.CopyTree(outputs["directory"], seal);
        foreach (var (name, hash) in originals)
        {
            await Assert.That(PreflightBinary.Hash(Path.Combine(seal, name))).IsEqualTo(hash);
        }

        await CompareCliAsync(seal, images.Length != 0);
        if (repo.Shape == "ToolDistribution")
        {
            string arm = Path.Combine(repo.Stage, $"islamu-release-cli-{repo.Version}-linux-arm64.tar.gz");
            string removed = Path.Combine(repo.Output, "removed");
            string output = Path.Combine(repo.Output, "incomplete.json");
            File.Move(arm, removed);
            var failure = await work.RunAsync(repo.Cli, ["build-package-manifest", "--directory", repo.Stage,
                "--version", repo.Version, "--commit", repo.Head, "--output", output], repo.Root, expectedExit: 2);
            await Assert.That(failure.StandardError).Contains("No staged package file matched declared package 'cli-linux-arm64'");
            await Assert.That(File.Exists(output)).IsFalse();
            File.Move(removed, arm);
        }

        ReleaseExpectations expected = new(repo, images);
        await expected.CheckAsync(seal);
        string[] subjects = JsonSerializer.Deserialize<string[]>(outputs["subjects"])!;
        await Assert.That(string.Join('\n', subjects.Order(StringComparer.Ordinal)))
            .IsEqualTo(string.Join('\n', expected.Subjects.Order(StringComparer.Ordinal)));
        await CheckSubjectsAsync(seal, subjects);
        return seal;
    }

    private async Task CompareCliAsync(string seal, bool hasImages)
    {
        string direct = Path.Combine(repo.Output, "direct");
        string prepared = Path.Combine(repo.Output, "prepared");
        string[] images = hasImages ? ["--image-manifest", Path.Combine(repo.Stage, ImageEvidence.Catalog)] : [];
        await work.RunAsync(repo.Cli, ["prepare", "--version", repo.Version, "--package-manifest",
            Path.Combine(repo.Stage, Packages), .. images, "--output-dir", prepared], repo.Root);
        await work.RunAsync(repo.Cli, ["seal-artifacts", "--directory", repo.Stage, "--prepared-dir", prepared,
            .. repo.Identity, "--output-dir", direct], repo.Root);
        await Assert.That(FixtureRepository.Inventory(seal)).IsEqualTo(FixtureRepository.Inventory(direct));
        string[] names = [.. Directory.GetFiles(repo.Stage).Select(path => Path.GetFileName(path)),
            "contract-diff.v1.json", "release-context.v1.json", "release-rendering-context.v1.json",
            "release-notes.md", "release-artifact-manifest.v1.json"];
        string sums = string.Concat(names.Order(StringComparer.Ordinal).Select(name =>
            $"{PreflightBinary.Hash(Path.Combine(seal, name))}  {name}\n"));
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(seal, "SHA256SUMS"))).IsEqualTo(sums);
        if (repo.Shape == "ContainerPlatform")
        {
            string missing = Path.Combine(repo.Output, "absent");
            string catalog = Path.Combine(repo.Stage, Packages);
            File.Move(catalog, catalog + ".saved");
            var result = await work.RunAsync(repo.Cli, ["prepare", "--version", repo.Version,
                "--package-manifest", catalog, .. images, "--output-dir", missing], repo.Root, expectedExit: 1);
            await Assert.That(result.StandardError).Contains("manifest_unreadable");
            await Assert.That(Directory.Exists(missing)).IsFalse();
            File.Move(catalog + ".saved", catalog);
        }
    }

    private async Task CheckSubjectsAsync(string seal, string[] subjects)
    {
        work.Env["DIRECTORY"] = seal;
        foreach (string subject in subjects)
        {
            File.Delete(work.Output);
            work.Env["SUBJECT"] = subject;
            await work.RunAsync("bash", [Path.Combine(work.Root, "actions/sign-and-attest/subjects.sh")], repo.Root);
            var result = await OutputsAsync();
            if (subject == "files")
            {
                string sums = Path.Combine(seal, "SHA256SUMS");
                await Assert.That(result["mode"]).IsEqualTo("files");
                await Assert.That(await File.ReadAllTextAsync(result["checksums"])).IsEqualTo(
                    await File.ReadAllTextAsync(sums) + $"{PreflightBinary.Hash(sums)}  SHA256SUMS\n");
            }
            else if (subject.Contains('@'))
            {
                await Assert.That(result["mode"]).IsEqualTo("image");
                await Assert.That($"{result["name"]}@{result["digest"]}").IsEqualTo(subject);
            }
            else
            {
                string path = Path.Combine(repo.Stage, subject);
                await Assert.That(result["mode"]).IsEqualTo("package");
                await Assert.That(result["name"]).IsEqualTo(subject);
                await Assert.That(result["digest"]).IsEqualTo("sha256:" + PreflightBinary.Hash(path));
                await Assert.That(PreflightBinary.Hash(result["sbom"])).IsEqualTo(PreflightBinary.Hash(path + ".cdx.json"));
            }
        }
    }

    private async Task<Dictionary<string, string>> OutputsAsync() =>
        (await File.ReadAllLinesAsync(work.Output)).Select(line => line.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
}
