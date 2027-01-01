using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static Release.Build.Operations.EvidenceInputs;

namespace Release.Build.Operations;

// Runs only in read-only jobs. A candidate identifies bytes; only the push job
// can acknowledge the signed receipt, and a later attempt can only verify it.
internal static class RegistryRecovery
{
    private const string ExpectedPackageId = "ISLAMU.Release";
    private const string Manifest = "release-artifact-manifest.v1.json";
    private const string Packages = "release-packages.v1.json";
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false };
    private static readonly JsonSerializerOptions Wire = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false };

    internal enum Step { Candidate, Ready, Confirm }

    private sealed record Producer(string Repository, string WorkflowSha, string RunId, string Attempt,
        string TagObject, string Commit, string Version);

    private sealed record Candidate(Producer Producer, string PackageId, long Length, string PackageSha256,
        string ChecksumsSha256, string SealId, string SealDigest, string[] Subjects);

    private sealed record SignedReceipt(Candidate Candidate, string SealId, string BundleId, string BundleDigest)
    {
        public string Encode() => JsonSerializer.Serialize(this, Wire);
    }

    private sealed record Acknowledgement(string OriginalReceipt);

    public static async Task RunAsync(Step step)
    {
        using JsonDocument document = JsonDocument.Parse(Required("RELEASE_NEEDS"), DocumentOptions);
        JsonElement needs = document.RootElement;
        JsonElement tag = SuccessfulOutputs(needs, "preflight");
        string version = Text(tag, "version");
        string attempt = PositiveId(Required("GITHUB_RUN_ATTEMPT"));
        if (step != Step.Confirm && attempt != "1")
        {
            throw new InvalidDataException("A retry cannot produce a new candidate or request another push.");
        }

        Producer producer = new(
            Repository: Required("GITHUB_REPOSITORY"),
            WorkflowSha: Hex(Required("GITHUB_WORKFLOW_SHA"), length: 40),
            RunId: PositiveId(Required("GITHUB_RUN_ID")),
            Attempt: "1",
            TagObject: Hex(Text(tag, "tag-object"), length: 40),
            Commit: Hex(Text(tag, "commit"), length: 40),
            Version: version);
        if (!PackageIdentity.IsValidVersion(version) || Required("GITHUB_REF_NAME") != $"v{version}"
            || producer.Commit != producer.WorkflowSha)
        {
            throw new InvalidDataException("Release revision or version differs from the verified tag.");
        }

        string output = step switch
        {
            Step.Candidate => "candidate=" + JsonSerializer.Serialize(CaptureCandidate(producer), Wire),
            Step.Ready => "receipt=" + BindSigningEvidence(needs, producer).Encode(),
            Step.Confirm => "receipt=" + ConfirmAcceptance(needs, producer).OriginalReceipt,
            _ => throw new InvalidOperationException("Unknown registry operation."),
        };
        await File.AppendAllTextAsync(Required("GITHUB_OUTPUT"), output + "\n");
    }

    private static Candidate CaptureCandidate(Producer producer)
    {
        string directory = Required("SEALED_DIRECTORY");
        string package = $"{ExpectedPackageId}.{producer.Version}.nupkg";
        byte[] manifest = File.ReadAllBytes(Path.Combine(directory, Manifest));
        byte[] packages = File.ReadAllBytes(Path.Combine(directory, Packages));
        byte[] sums = File.ReadAllBytes(Path.Combine(directory, "SHA256SUMS"));
        using JsonDocument seal = JsonDocument.Parse(manifest, DocumentOptions);
        using JsonDocument catalog = JsonDocument.Parse(packages, DocumentOptions);
        foreach (JsonElement identity in new[] { seal.RootElement, catalog.RootElement })
        {
            JsonElement schema = Field(identity, "schemaVersion");
            if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int schemaVersion)
                || schemaVersion != 1 || Text(identity, "version") != producer.Version
                || Text(identity, "commitOid") != producer.Commit)
            {
                throw new InvalidDataException("Sealed manifest identity differs from preflight.");
            }
        }

        if (Text(seal.RootElement, "repositorySlug") != producer.Repository
            || Text(seal.RootElement, "tagName") != $"v{producer.Version}")
        {
            throw new InvalidDataException("Unexpected repository or tag in seal.");
        }

        using FileStream stream = File.OpenRead(Path.Combine(directory, package));
        long length = stream.Length;
        string digest = Convert.ToHexStringLower(SHA256.HashData(stream));
        string catalogDigest = Hash(packages);
        JsonElement catalogEntries = Field(catalog.RootElement, "packages");
        CheckMember(catalogEntries, package, length, digest);
        JsonElement artifacts = Field(seal.RootElement, "artifacts");
        CheckMember(artifacts, package, length, digest);
        CheckMember(artifacts, Packages, packages.Length, catalogDigest);
        string[] lines = Encoding.UTF8.GetString(sums).Split('\n');
        CheckSum(package, digest);
        CheckSum(Packages, catalogDigest);
        CheckSum(Manifest, Hash(manifest));
        string[] subjects = SigningSubjects.FromCatalog(catalogEntries, producer.Version).Subjects;
        SigningSubjects.RequireMatch(subjects, Required("SIGNING_SUBJECTS"));
        return new Candidate(producer, ExpectedPackageId, length, digest, Hash(sums),
            SealId: PositiveId(Required("SEAL_ID")), SealDigest: Hex(Required("SEAL_DIGEST")),
            Subjects: subjects);

        void CheckSum(string file, string sha256)
        {
            string line = lines.Single(value => value.EndsWith($"  {file}", StringComparison.Ordinal));
            if (line != $"{sha256}  {file}")
            {
                throw new InvalidDataException("Sealed checksum mismatch.");
            }
        }
    }

    private static void CheckMember(JsonElement entries, string file, long length, string digest)
    {
        JsonElement entry = entries.EnumerateArray().Single(item => Text(item, "fileName") == file);
        JsonElement size = Field(entry, "sizeBytes");
        if (length <= 0 || size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out long sizeBytes)
            || sizeBytes != length || Text(entry, "sha256") != digest)
        {
            throw new InvalidDataException("Sealed member does not match the candidate bytes.");
        }
    }

    private static SignedReceipt BindSigningEvidence(JsonElement needs, Producer producer)
    {
        JsonElement preparation = SuccessfulOutputs(needs, "prepare-and-seal");
        JsonElement signing = SuccessfulOutputs(needs, "sign-and-attest");
        Candidate candidate = JsonSerializer.Deserialize<Candidate>(Text(preparation, "candidate"), Wire)
            ?? throw new InvalidDataException("Missing package identity.");
        string[] expected = SigningSubjects.Expected(producer.Version);
        if (candidate.Subjects is null || !candidate.Subjects.SequenceEqual(expected, StringComparer.Ordinal))
        {
            throw new InvalidDataException("Candidate subjects differ from the reviewed distribution.");
        }

        SigningSubjects.RequireMatch(expected, Text(preparation, "subjects"));
        string seal = PositiveId(Text(preparation, "sealed"));
        string bundle = PositiveId(Text(signing, "bundle"));
        if (candidate.Producer != producer || candidate.PackageId != ExpectedPackageId || candidate.Length <= 0
            || candidate.SealId != seal || candidate.SealDigest != Hex(Text(preparation, "seal-digest"))
            || Text(signing, "signed-seal") != seal || seal == bundle)
        {
            throw new InvalidDataException("Signing evidence is not bound to the original producer.");
        }

        _ = Hex(candidate.PackageSha256);
        _ = Hex(candidate.ChecksumsSha256);
        return new SignedReceipt(candidate, seal, bundle, Hex(Text(signing, "bundle-digest")));
    }

    private static Acknowledgement ConfirmAcceptance(JsonElement needs, Producer producer)
    {
        string signed = BindSigningEvidence(needs, producer).Encode();
        string original = Text(SuccessfulOutputs(needs, "registry-ready"), "receipt");
        string accepted = Text(SuccessfulOutputs(needs, "publish-nuget"), "accepted");
        if (original != signed || accepted != original)
        {
            throw new InvalidDataException("No matching original push acknowledgement. Hold for operator review.");
        }

        return new Acknowledgement(accepted);
    }

    private static JsonElement SuccessfulOutputs(JsonElement needs, string job)
    {
        JsonElement dependency = Field(needs, job);
        return Text(dependency, "result") == "success"
            ? Field(dependency, "outputs")
            : throw new InvalidDataException($"Required job {job} did not succeed.");
    }

    private static JsonElement Field(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) ? value : throw new InvalidDataException($"Missing evidence: {name}.");

    private static string Text(JsonElement element, string name) =>
        Field(element, name).GetString() is { Length: > 0 } value ? value : throw new InvalidDataException($"Empty evidence: {name}.");

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
