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
            await release.RejectAsync("cli.zip", SubjectRefusal);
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
            await release.RejectAsync(Reference, SubjectRefusal);
        }

        await File.AppendAllTextAsync(sbom, " ");
        await Assert.That((await File.ReadAllBytesAsync(output["sbom"])).SequenceEqual(original)).IsTrue();
        release.Seal();
        await release.RejectAsync(name, SubjectRefusal);
    }

    [Test]
    [Arguments("files", "GITHUB_WORKFLOW_REF", "other/repo/.github/workflows/release.yml@refs/tags/v0.1.0", CallerRefusal)]
    [Arguments("cli.zip", "GITHUB_WORKFLOW_REF", Repository + "/.github/workflows/audit.yml@refs/tags/v0.1.0", CallerRefusal)]
    [Arguments(Reference, "GITHUB_WORKFLOW_REF", Repository + "/.github/workflows/release.yml@refs/tags/v0.2.0", CallerRefusal)]
    [Arguments("files", "GITHUB_REF_TYPE", "branch", CallerRefusal)]
    [Arguments("files", "GITHUB_SHA", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", SubjectRefusal)]
    [Arguments(Image + ":latest@" + Digest, null, null, SubjectRefusal)]
    [Arguments("ghcr.io/other/sample@" + Digest, null, null, SubjectRefusal)]
    [Arguments("cli.zip\nmode=image", null, null, SubjectRefusal)]
    [Arguments("release-notes.md", null, null, SubjectRefusal)]
    [Arguments("library.nupkg", null, null, SubjectRefusal)]
    [Arguments("missing.zip", null, null, SubjectRefusal)]
    [Arguments(Image + "@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde0", null, null, SubjectRefusal)]
    public async Task InvalidCallerOrSubject_EmitsNothingAsync(string subject, string? variable, string? value, string category)
    {
        using var work = new ActionWorkspace();
        SigningRelease release = new(work);
        release.AddPackages();
        release.AddImages();
        release.Seal();
        if (variable is not null) work.Env[variable] = value;
        await release.RejectAsync(subject, category);
    }

    [Test]
    [Arguments("missing", ChecksumsRefusal)]
    [Arguments("extra", ChecksumsRefusal)]
    [Arguments("hidden symlink", FilesRefusal)]
    [Arguments("same length", ChecksumsRefusal)]
    [Arguments("stale manifest", SubjectRefusal)]
    public async Task ChangedInventory_EmitsNothingAsync(string change, string category)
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

        await release.RejectAsync("files", category);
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
        await release.RejectAsync(subject, SubjectRefusal);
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
        await release.RejectAsync(subject, SubjectRefusal);
    }
}
