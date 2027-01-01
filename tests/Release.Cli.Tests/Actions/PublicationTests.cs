using System.Text.Json.Nodes;
using Release.Cli.Tests.Fixtures;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Actions;

[RunOn(TUnit.Core.Enums.OS.Linux)]
public sealed class PublicationTests
{
    [Test]
    [NotInParallel]
    public async Task Publish_VerifiesEveryUploadAndRefusesToOverwritePublishedRelease()
    {
        using var work = new ActionWorkspace();
        var api = new PublicationFixture(work);
        api.Prepare();

        await api.PublishAsync();
        await api.CheckAssetsAsync(created: true, published: true);
        await Assert.That(api.Release["prerelease"]!.GetValue<bool>()).IsTrue();
        await Assert.That(api.Release["body"]!.GetValue<string>()).IsEqualTo("Notes\n");
        await Assert.That(JsonNode.DeepEquals(api.LastPatch, new JsonObject { ["draft"] = false })).IsTrue();
        await Assert.That(api.Output).IsEqualTo($"release-id=42\nurl=https://github.com/example/project/releases/tag/{PublicationFixture.Tag}\n");
        await Assert.That(await File.ReadAllTextAsync(work.Env["GITHUB_STEP_SUMMARY"]!)).Contains("package.zip");

        api.Reset();
        await api.PublishAsync("published", expectedExit: 5);
        await Assert.That(api.Writes).IsEmpty();
        await Assert.That(api.Output).IsEmpty();
    }

    [Test]
    [NotInParallel]
    public async Task Resume_OnlyPublishesAnUnchangedCompleteDraft()
    {
        using var work = new ActionWorkspace();
        var api = new PublicationFixture(work);
        api.Prepare();
        await api.PublishAsync("moved", expectedExit: 1);
        await api.CheckAssetsAsync(created: true, published: false);

        string[] failures =
        [
            "unavailable", "collision", "wrong-tag", "wrong-flag", "missing", "extra", "moved", "replaced",
            "tamper-package.zip", "tamper-SHA256SUMS", "tamper-SHA256SUMS.sigstore.json",
        ];
        foreach (string scenario in failures)
        {
            api.Reset();
            await api.PublishAsync(scenario, ExitExpectation.NonZero);
            await Assert.That(api.Writes).IsEmpty().Because(scenario);
            await Assert.That(api.Output).IsEmpty().Because(scenario);
            if (scenario.StartsWith("tamper-", StringComparison.Ordinal))
            {
                var downloaded = await File.ReadAllLinesAsync(api.State("downloads"));
                await Assert.That(downloaded.LastOrDefault()).IsEqualTo(scenario["tamper-".Length..]);
            }
        }

        api.Reset();
        await api.PublishAsync("resume");
        await api.CheckAssetsAsync(created: false, published: true);
    }

    [Test]
    [NotInParallel]
    public async Task Credits_SkipUnsafeResponsesAndAppendOnlyPublicLoginsOnce()
    {
        using var work = new ActionWorkspace();
        var api = new PublicationFixture(work);
        string directory = api.Prepare();
        await api.PublishAsync();
        api.Reset();

        string[] failures = ["outage", "private-body", "invalid-body", "missing-body", "ambiguous-body", "ambiguous-author"];
        foreach (string scenario in failures)
        {
            await api.CreditAsync(scenario);
            await Assert.That(api.Writes).IsEmpty().Because(scenario);
        }

        await api.CreditAsync("resume");
        JsonObject patch = api.LastPatch;
        await Assert.That(patch.Count).IsEqualTo(1);
        string body = patch["body"]!.GetValue<string>();
        await Assert.That(body).StartsWith("Notes\n");
        await Assert.That(body).EndsWith("\n@Sample-Dev\n");
        await Assert.That(body).DoesNotContain("example.invalid");
        await Assert.That(body).DoesNotContain("injected");
        await api.CreditAsync("resume");
        await Assert.That(api.Writes).IsEqualTo(PublicationFixture.Patch);
        await work.RunAsync("sha256sum", ["--check", "SHA256SUMS"], directory);
    }

    [Test]
    [NotInParallel]
    public async Task Publish_StopsAtFirstAmbiguousUpload()
    {
        using var work = new ActionWorkspace();
        var api = new PublicationFixture(work);
        string directory = api.Prepare();
        await api.PublishAsync("ambiguous-upload", expectedExit: 1);
        await Assert.That(api.Writes).IsEqualTo("POST releases\nPOST releases/42/assets?name=SHA256SUMS\n");
        await Assert.That(api.Output).IsEmpty();
        byte[] expected = await File.ReadAllBytesAsync(Path.Combine(directory, "SHA256SUMS"));
        await Assert.That((await File.ReadAllBytesAsync(api.State("SHA256SUMS"))).SequenceEqual(expected)).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task StableBuild_RejectsLinkedOrChangedBytesBeforeWritingAndIgnoresMetadataHyphen()
    {
        using var work = new ActionWorkspace();
        var api = new PublicationFixture(work, "v1.0.0+build-2");
        string package = Path.Combine(api.Prepare(), "package.zip");
        string original = Path.Combine(work.Path, "original");
        File.Move(package, original);
        File.CreateSymbolicLink(package, original);
        await api.PublishAsync(expectedExit: 1);
        await Assert.That(api.Writes).IsEmpty();
        await Assert.That(api.Output).IsEmpty();

        File.Delete(package);
        await File.WriteAllTextAsync(package, "changed");
        await api.PublishAsync(expectedExit: 1);
        await Assert.That(api.Writes).IsEmpty();
        await Assert.That(api.Output).IsEmpty();

        File.Move(original, package, overwrite: true);
        await api.PublishAsync();
        await Assert.That(api.Release["draft"]!.GetValue<bool>()).IsFalse();
        await Assert.That(api.Release["prerelease"]!.GetValue<bool>()).IsFalse();
    }
}
