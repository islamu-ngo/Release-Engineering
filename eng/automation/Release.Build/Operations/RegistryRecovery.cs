using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Release.Build.Operations;

// Runs only in read-only jobs. A candidate identifies bytes; only the push job
// can acknowledge the signed receipt, and a later attempt can only verify it.
internal static class RegistryRecovery
{
    private const string ExpectedPackageId = "ISLAMU.Release";
    private const string Manifest = "release-artifact-manifest.v1.json";
    private const string Packages = "release-packages.v1.json";
    private static readonly JsonSerializerOptions Wire = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record Producer(string Repository, string WorkflowSha, string RunId, string Attempt,
        string TagObject, string Commit, string Version);

    private sealed record Candidate(Producer Producer, string PackageId, long Length, string PackageSha256,
        string ChecksumsSha256, string SealId, string SealDigest);

    private sealed record Receipt(Candidate Candidate, string SealId, string BundleId, string BundleDigest);

    public static async Task RunAsync(string command)
    {
        using JsonDocument document = JsonDocument.Parse(Required("RELEASE_NEEDS"));
        JsonElement needs = document.RootElement;
        JsonElement tag = SuccessfulOutputs(needs, "preflight");
        string version = Text(tag, "version");
        string attempt = PositiveId(Required("GITHUB_RUN_ATTEMPT"));
        if (command != "registry-confirm" && attempt != "1")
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
        if (!ConsumerSmoke.PackageVersion().IsMatch(version) || Required("GITHUB_REF_NAME") != $"v{version}"
            || producer.Commit != producer.WorkflowSha)
        {
            throw new InvalidDataException("Release revision or version differs from the verified tag.");
        }

        string output = command switch
        {
            "registry-candidate" => "candidate=" + JsonSerializer.Serialize(CaptureCandidate(producer), Wire),
            "registry-ready" => "receipt=" + BindSigningEvidence(needs, producer),
            "registry-confirm" => "receipt=" + ConfirmAcceptance(needs, producer),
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
        using JsonDocument seal = JsonDocument.Parse(manifest);
        using JsonDocument catalog = JsonDocument.Parse(packages);
        foreach (JsonElement identity in new[] { seal.RootElement, catalog.RootElement })
        {
            if (Field(identity, "schemaVersion").GetInt32() != 1 || Text(identity, "version") != producer.Version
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
        CheckMember(Field(catalog.RootElement, "packages"), package, length, digest);
        JsonElement artifacts = Field(seal.RootElement, "artifacts");
        CheckMember(artifacts, package, length, digest);
        CheckMember(artifacts, Packages, packages.Length, catalogDigest);
        string[] lines = Encoding.UTF8.GetString(sums).Split('\n');
        CheckSum(package, digest);
        CheckSum(Packages, catalogDigest);
        CheckSum(Manifest, Hash(manifest));
        return new Candidate(producer, ExpectedPackageId, length, digest, Hash(sums),
            SealId: PositiveId(Required("SEAL_ID")), SealDigest: Hex(Required("SEAL_DIGEST")));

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
        if (length <= 0 || Field(entry, "sizeBytes").GetInt64() != length || Text(entry, "sha256") != digest)
        {
            throw new InvalidDataException("Sealed member does not match the candidate bytes.");
        }
    }

    private static string BindSigningEvidence(JsonElement needs, Producer producer)
    {
        JsonElement preparation = SuccessfulOutputs(needs, "prepare-and-seal");
        JsonElement signing = SuccessfulOutputs(needs, "sign-and-attest");
        string[] subjects = JsonSerializer.Deserialize<string[]>(Text(preparation, "subjects")) ?? [];
        if (subjects.Length != 5 || subjects[0] != "files" || subjects.Any(string.IsNullOrWhiteSpace)
            || subjects.Distinct(StringComparer.Ordinal).Count() != subjects.Length)
        {
            throw new InvalidDataException("Expected the checksum leg and all four package attestations.");
        }

        Candidate candidate = JsonSerializer.Deserialize<Candidate>(Text(preparation, "candidate"), Wire)
            ?? throw new InvalidDataException("Missing package identity.");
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
        return JsonSerializer.Serialize(new Receipt(candidate, seal, bundle, Hex(Text(signing, "bundle-digest"))), Wire);
    }

    private static string ConfirmAcceptance(JsonElement needs, Producer producer)
    {
        string receipt = BindSigningEvidence(needs, producer);
        if (Text(SuccessfulOutputs(needs, "registry-ready"), "receipt") != receipt
            || Text(SuccessfulOutputs(needs, "publish-nuget"), "accepted") != receipt)
        {
            throw new InvalidDataException("No matching original push acknowledgement. Hold for operator review.");
        }

        return receipt;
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

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidDataException($"Missing {name}.");

    private static string PositiveId(string value) =>
        value[0] != '0' && value.Length <= 20 && value.All(char.IsAsciiDigit)
            ? value : throw new InvalidDataException("Invalid run or artifact identifier.");

    private static string Hex(string? value, int length = 64) =>
        value?.Length == length && value.All(char.IsAsciiHexDigitLower)
            ? value : throw new InvalidDataException("Invalid release digest or Git identity.");

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
