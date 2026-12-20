using System.Text.Json.Nodes;
using static Release.Cli.Tests.Actions.SigningRelease;

namespace Release.Cli.Tests.Actions;

[NotInParallel]
[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class SigningSubjectTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Files_ExportsCompleteInventoryIncludingChecksumsAsync(bool includeCatalogs)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        if (includeCatalogs)
        {
            release.AddPackages();
            release.AddImages();
        }

        release.Seal();
        string[] inventory = release.Inventory();
        byte[] sums = await File.ReadAllBytesAsync(release.At(Sums));
        Dictionary<string, string> output = await release.AcceptAsync("files");
        await Assert.That(output["mode"]).IsEqualTo("files");
        string folder = Path.GetFullPath(output["work"]);
        await Assert.That(folder == release.Folder || folder.StartsWith(release.Folder + "/", StringComparison.Ordinal)).IsFalse();
        await Assert.That((await File.ReadAllBytesAsync(Path.Combine(folder, Sums))).SequenceEqual(sums)).IsTrue();
        string[] actual = await File.ReadAllLinesAsync(output["checksums"]);
        await Assert.That(actual.Order(StringComparer.Ordinal).SequenceEqual(inventory.Order(StringComparer.Ordinal))).IsTrue();
        if (!includeCatalogs)
        {
            await release.RejectAsync("cli.zip");
        }
    }

    [Test]
    [Arguments(Image, true)]
    [Arguments(Mirror, true)]
    [Arguments(Image, false)]
    public async Task Image_ExportsExactRegistryAndDigestAsync(string name, bool includePackages)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        if (includePackages) release.AddPackages();
        release.AddImages();
        release.Seal();

        Dictionary<string, string> output = await release.AcceptAsync(name + "@" + Digest);
        await Assert.That(output["mode"]).IsEqualTo("image");
        await Assert.That(output["name"]).IsEqualTo(name);
        await Assert.That(output["digest"]).IsEqualTo(Digest);
    }

    [Test]
    [Arguments("cli.zip", true)]
    [Arguments("tool.zip", true)]
    [Arguments("cli.zip", false)]
    public async Task Package_ExportsBoundDigestAndIndependentPredicateAsync(string name, bool includeImages)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.AddPackages();
        if (includeImages) release.AddImages();
        release.Seal();
        string sbom = release.At(name + ".cdx.json");
        byte[] original = await File.ReadAllBytesAsync(sbom);
        string digest = "sha256:" + release.Hash(name);

        Dictionary<string, string> output = await release.AcceptAsync(name);
        await Assert.That(output["mode"]).IsEqualTo("package");
        await Assert.That(output["name"]).IsEqualTo(name);
        await Assert.That(output["digest"]).IsEqualTo(digest);
        await Assert.That((await File.ReadAllBytesAsync(output["sbom"])).SequenceEqual(original)).IsTrue();
        if (!includeImages)
        {
            await release.RejectAsync(Reference);
        }

        await File.AppendAllTextAsync(sbom, " ");
        await Assert.That((await File.ReadAllBytesAsync(output["sbom"])).SequenceEqual(original)).IsTrue();
        release.Seal();
        await release.RejectAsync(name);
    }

    [Test]
    [Arguments("files", "GITHUB_WORKFLOW_REF", "other/repo/.github/workflows/release.yml@refs/tags/v0.1.0")]
    [Arguments("cli.zip", "GITHUB_WORKFLOW_REF", Repository + "/.github/workflows/audit.yml@refs/tags/v0.1.0")]
    [Arguments(Reference, "GITHUB_WORKFLOW_REF", Repository + "/.github/workflows/release.yml@refs/tags/v0.2.0")]
    [Arguments("files", "GITHUB_REF_TYPE", "branch")]
    [Arguments("files", "GITHUB_SHA", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [Arguments(Image + ":latest@" + Digest, null, null)]
    [Arguments("ghcr.io/other/sample@" + Digest, null, null)]
    [Arguments("cli.zip\nmode=image", null, null)]
    [Arguments("release-notes.md", null, null)]
    [Arguments("library.nupkg", null, null)]
    [Arguments("missing.zip", null, null)]
    [Arguments(Image + "@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde0", null, null)]
    public async Task InvalidCallerOrSubject_EmitsNothingAsync(string subject, string? variable, string? value)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.AddPackages();
        release.AddImages();
        release.Seal();
        if (variable is not null) work.Env[variable] = value;
        await release.RejectAsync(subject);
    }

    [Test]
    [Arguments("missing")]
    [Arguments("extra")]
    [Arguments("hidden symlink")]
    [Arguments("same length")]
    [Arguments("stale manifest")]
    public async Task ChangedInventory_EmitsNothingAsync(string change)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.AddPackages();
        release.AddImages();
        release.Seal();
        switch (change)
        {
            case "missing": File.Delete(release.At("tool.zip")); break;
            case "extra": await File.WriteAllTextAsync(release.At("extra.zip"), string.Empty); break;
            case "hidden symlink": File.CreateSymbolicLink(release.At(".hidden"), "cli.zip"); break;
            case "same length":
            case "stale manifest":
                await File.WriteAllTextAsync(release.At("cli.zip"), "jello");
                if (change == "stale manifest") release.WriteChecksums();
                break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }

        await release.RejectAsync("files");
    }

    [Test]
    [Arguments("missing package", "files")]
    [Arguments("extra package", "cli.zip")]
    [Arguments("duplicate package", "cli.zip")]
    [Arguments("wrong hash", Reference)]
    [Arguments("shared predicate", "files")]
    public async Task ResealedPackageMismatch_RejectsOtherSubjectsAsync(string change, string subject)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.AddImages();
        release.AddPackages(packages =>
        {
            switch (change)
            {
                case "missing package": packages.RemoveAt(1); break;
                case "extra package": packages.Add(new JsonObject { ["fileName"] = "extra.zip" }); break;
                case "duplicate package": packages.Add(packages[1]!.DeepClone()); break;
                case "wrong hash": packages[1]!["sha256"] = release.Hash("cli.zip"); break;
                case "shared predicate": packages[1]!["sbomFileName"] = "cli.zip.cdx.json"; break;
                default: throw new InvalidOperationException($"Unknown package mutation: {change}");
            }
        });
        release.Seal();
        await release.RejectAsync(subject);
    }

    [Test]
    [Arguments("empty", "files")]
    [Arguments("duplicate", Reference)]
    [Arguments("mutable", "cli.zip")]
    [Arguments("wrong digest", "files")]
    public async Task ResealedImageMismatch_RejectsOtherSubjectsAsync(string change, string subject)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.AddPackages();
        const string mirror = Mirror + "@" + Digest;
        switch (change)
        {
            case "empty": release.AddImages([]); break;
            case "duplicate": release.AddImages([Reference, mirror, mirror]); break;
            case "mutable": release.AddImages([Reference, Mirror + ":latest@" + Digest]); break;
            case "wrong digest": release.AddImages(digest: "sha256:abcd" + Digest[11..]); break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }

        release.Seal();
        await release.RejectAsync(subject);
    }
}
