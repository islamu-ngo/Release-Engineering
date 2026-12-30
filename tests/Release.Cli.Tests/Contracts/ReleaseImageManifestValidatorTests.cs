using System.Text.Json;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Contracts;

public sealed class ReleaseImageManifestValidatorTests
{
    private const string SampleCommit = "9d1588801234567890abcdef1234567890abcdef";
    private const string DigestA = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string DigestB = "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Test]
    public async Task RepositorySeparators_AreRecognizedAcrossTheMetadataBudget()
    {
        string name = "ghcr.io/islamu-ngo/" + string.Concat(Enumerable.Repeat("sample--a__b.c_d/", 800_000));
        var valid = ImmutableImageReference.Parse($"{name}browser@{DigestA}", DigestA);
        await Assert.That(valid.IsSuccess).IsTrue();
        await Assert.That(valid.Value.Registry).IsEqualTo("ghcr.io");
        var invalid = ImmutableImageReference.Parse($"{name}browser___app@{DigestA}", DigestA);
        await Assert.That(invalid.DiagnosticCode).IsEqualTo(DiagnosticCodes.ImageManifestInvalid);
    }

    [Test]
    [Arguments("null")]
    [Arguments("{}")]
    [Arguments("""{"schemaVersion":1,"version":"0.1.0","commitOid":"HEAD","images":null}""")]
    [Arguments("""{"schemaVersion":1,"version":"0.1.0","commitOid":"HEAD","images":{}}""")]
    [Arguments("""{"schemaVersion":1,"version":"0.1.0","commitOid":"HEAD","images":[null]}""")]
    [Arguments("""{"schemaVersion":1,"version":"0.1.0","commitOid":"HEAD","images":[],"images":[]}""")]
    [Arguments("""{"schemaVersion":1,"version":"0.1.0","commitOid":"HEAD","images":[],"im\u0061ges":[]}""")]
    [Arguments("""{"schemaVersion":1,"version":"0.1.0","commitOid":"HEAD","images":[],"private-marker":0}""")]
    public async Task InvalidEnvelope_RejectsEvenWhenNoImagesAreConfigured(string json)
    {
        ReleaseImageManifestValidator validator = new(new([], []));
        var result = validator.ParseAndValidate(json.Replace("HEAD", SampleCommit, StringComparison.Ordinal),
            SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));
        await Assert.That(result.DiagnosticCode).IsEqualTo("image_manifest_invalid");
        await Assert.That(result.Message!).DoesNotContain("private-marker");
    }

    [Test]
    [Arguments("one", "one", false)]
    [Arguments("one", "two", true)]
    public async Task SameDigest_RequiresDistinctReferencesAcrossConfiguredImages(string first, string second, bool accepted)
    {
        ReleaseImageManifestValidator validator = new(new(["first", "second"], []));
        string json = $$"""
            {"schemaVersion":1,"version":"0.1.0","commitOid":"{{SampleCommit}}","images":[
              {"imageName":"second","digest":"{{DigestA}}","canonicalReferences":["ghcr.io/{{second}}@{{DigestA}}"]},
              {"imageName":"first","digest":"{{DigestA}}","canonicalReferences":["ghcr.io/{{first}}@{{DigestA}}"]}
            ]}
            """;

        var result = validator.ParseAndValidate(json, SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));
        await Assert.That(result.IsSuccess).IsEqualTo(accepted);
        if (accepted)
        {
            await Assert.That(result.Value!.Images[0].ImageName).IsEqualTo("first");
            await Assert.That(result.Value.Images[1].ImageName).IsEqualTo("second");
        }
        else
        {
            await Assert.That(result.DiagnosticCode).IsEqualTo("image_manifest_invalid");
        }
    }

    [Test]
    [Arguments("mismatch")]
    [Arguments("newline")]
    [Arguments("same-host")]
    public async Task NonCanonicalReferenceSet_IsRejected(string scenario)
    {
        ReleaseImageManifestValidator validator = new(new(["app"], []));
        string other = scenario switch
        {
            "newline" => $"registry/app@{DigestA}\\n",
            "same-host" => $"ghcr.io/other@{DigestA}",
            _ => $"registry/app@{DigestB}",
        };
        string json = $$"""
            {"schemaVersion":1,"version":"0.1.0","commitOid":"{{SampleCommit}}","images":[
              {"imageName":"app","digest":"{{DigestA}}","canonicalReferences":["ghcr.io/app@{{DigestA}}","{{other}}"]}
            ]}
            """;
        var result = validator.ParseAndValidate(json, SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));
        await Assert.That(result.DiagnosticCode).IsEqualTo("image_manifest_invalid");
    }

    [Test]
    public async Task EmptyCatalog_WithNoConfiguredImages_IsValid()
    {
        ReleaseImageManifestValidator validator = new(new([], []));
        var result = validator.ParseAndValidate(
            $$"""{"schemaVersion":1,"version":"0.1.0","commitOid":"{{SampleCommit}}","images":[]}""",
            SemVerVersion.Parse("0.1.0").Value, new GitOid(SampleCommit));
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Images).IsEmpty();
    }

    [Test]
    public async Task ParseAndValidate_WhenAllConfiguredImagesHaveUniformMultiRegistryDigestRefs_SucceedsAsync()
    {
        DeliverablesConfig deliverables = new(["api", "web"], []);
        ReleaseImageManifestDocument doc = new(
            SchemaVersion: 1,
            Version: "0.1.0",
            CommitOid: SampleCommit,
            Images:
            [
                new("api", DigestA, [$"ghcr.io/islamu-ngo/app-api@{DigestA}", $"registry.example.org/app-api@{DigestA}"]),
                new("web", DigestB, [$"ghcr.io/islamu-ngo/app-web@{DigestB}", $"registry.example.org/app-web@{DigestB}"]),
            ]);

        string json = JsonSerializer.Serialize(doc, ReleaseJsonContext.Default.ReleaseImageManifestDocument);
        ReleaseImageManifestValidator validator = new(deliverables);
        OperationResult<ReleaseImageManifestDocument> result = validator.ParseAndValidate(
            json,
            SemVerVersion.Parse("0.1.0").Value,
            new GitOid(SampleCommit));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Images.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ParseAndValidate_WhenImageUsesMutableTagOrUndeclaredImageOrMismatchedRegistries_FailsClosedAsync()
    {
        DeliverablesConfig deliverables = new(["api", "web"], []);
        ReleaseImageManifestValidator validator = new(deliverables);
        SemVerVersion version = SemVerVersion.Parse("0.1.0").Value;
        GitOid commit = new(SampleCommit);

        ReleaseImageManifestDocument mutableTagDoc = new(
            1, "0.1.0", SampleCommit,
            [
                new("api", DigestA, ["ghcr.io/islamu-ngo/app-api:v0.1.0"]),
                new("web", DigestB, [$"ghcr.io/islamu-ngo/app-web@{DigestB}"]),
            ]);

        ReleaseImageManifestDocument extraImageDoc = new(
            1, "0.1.0", SampleCommit,
            [
                new("api", DigestA, [$"ghcr.io/islamu-ngo/app-api@{DigestA}"]),
                new("web", DigestB, [$"ghcr.io/islamu-ngo/app-web@{DigestB}"]),
                new("rogue", DigestA, [$"ghcr.io/islamu-ngo/app-rogue@{DigestA}"]),
            ]);

        ReleaseImageManifestDocument asymmetricRegistriesDoc = new(
            1, "0.1.0", SampleCommit,
            [
                new("api", DigestA, [$"ghcr.io/islamu-ngo/app-api@{DigestA}", $"mirror.example.org/app-api@{DigestA}"]),
                new("web", DigestB, [$"ghcr.io/islamu-ngo/app-web@{DigestB}"]),
            ]);

        OperationResult<ReleaseImageManifestDocument> tagResult = validator.ParseAndValidate(
            JsonSerializer.Serialize(mutableTagDoc, ReleaseJsonContext.Default.ReleaseImageManifestDocument), version, commit);
        OperationResult<ReleaseImageManifestDocument> extraResult = validator.ParseAndValidate(
            JsonSerializer.Serialize(extraImageDoc, ReleaseJsonContext.Default.ReleaseImageManifestDocument), version, commit);
        OperationResult<ReleaseImageManifestDocument> asymResult = validator.ParseAndValidate(
            JsonSerializer.Serialize(asymmetricRegistriesDoc, ReleaseJsonContext.Default.ReleaseImageManifestDocument), version, commit);

        await Assert.That(tagResult.IsSuccess).IsFalse();
        await Assert.That(tagResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ImageManifestInvalid);
        await Assert.That(extraResult.IsSuccess).IsFalse();
        await Assert.That(extraResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ImageManifestInvalid);
        await Assert.That(asymResult.IsSuccess).IsFalse();
        await Assert.That(asymResult.DiagnosticCode).IsEqualTo(DiagnosticCodes.ImageManifestInvalid);
    }
}
