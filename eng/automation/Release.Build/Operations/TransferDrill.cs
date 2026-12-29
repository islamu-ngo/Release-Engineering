using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Release.Build.Operations;

internal static class TransferDrill
{
    private static readonly JsonSerializerOptions Wire = new() { AllowDuplicateProperties = false };

    private sealed record Producer(string Repository, string Revision, string Run, string Attempt, string Version, string Order);
    private sealed record Evidence(Producer Producer, string Checksums, TransferredArchive[] Archives, string[] Legs);
    private sealed record Binding(string ProofDigest, string SealId, string SealDigest);

    public static async Task RunAsync(string command, string root, string scratch)
    {
        string revision = Required("APPROVED_REVISION");
        string attempt = Id("GITHUB_RUN_ATTEMPT");
        string version = Required("DRILL_VERSION");
        string order = Required("DRILL_ORDER");
        BuildProcess process = new(root, new Dictionary<string, string?>());
        if (revision != Required("GITHUB_SHA") || revision != Required("GITHUB_WORKFLOW_SHA")
            || revision != await process.RunAsync("checkout", "git", ["rev-parse", "HEAD"])
            || order is not ("files-first" or "files-last") || !ConsumerSmoke.PackageVersion().IsMatch(version))
        {
            throw new InvalidDataException("Drill inputs do not identify the approved producer.");
        }

        if (command != "drill-resume" && attempt != "1")
        {
            throw new InvalidDataException("A retry cannot replace the original drill evidence.");
        }

        Producer producer = new(Required("GITHUB_REPOSITORY"), revision, Id("GITHUB_RUN_ID"), "1", version, order);
        if (command == "drill-pack")
        {
            await PackAsync(root, scratch, producer);
            return;
        }

        string proof = Required("PRODUCER_PROOF");
        var evidence = JsonSerializer.Deserialize<Evidence>(proof, Wire);
        if (evidence?.Producer != producer || evidence.Legs is null || !evidence.Legs.SequenceEqual(OrderedLegs(order))
            || evidence.Archives is not { Length: 4 }
            || !evidence.Archives.Select(item => item?.Rid).SequenceEqual(RuntimeClosure.Rids)
            || !IsDigest(evidence.Checksums)
            || evidence.Archives.Any(item => !IsDigest(item.ArchiveDigest) || !IsDigest(item.MemberDigest)))
        {
            throw new InvalidDataException("Missing, stale or incomplete original producer proof.");
        }

        var binding = new Binding(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(proof))),
            Id("SEAL_ID"), Digest("SEAL_DIGEST"));
        string witness = JsonSerializer.Serialize(binding);
        if (command == "drill-leg")
        {
            await CheckLegAsync(root, scratch, evidence, witness);
            return;
        }

        string bundle = Id("BUNDLE_ID");
        string bundleDigest = Digest("BUNDLE_DIGEST");
        if (bundle == binding.SealId || Required("BOUND_SEAL") != binding.SealId
            || await File.ReadAllTextAsync(Path.Combine(Required("BUNDLE_DIRECTORY"), "witness.json")) != witness)
        {
            throw new InvalidDataException("Hold: transferred witness does not bind the original seal.");
        }

        string record = JsonSerializer.Serialize(new { binding, bundle, bundleDigest });
        if (command == "drill-record")
        {
            await OutputAsync("record", record);
            Console.WriteLine($"drill_recorded {record}");
            return;
        }

        if (Required("ORIGINAL_RECORD") != record)
        {
            throw new InvalidDataException("Hold: original transfer outputs changed or disappeared.");
        }

        await VerifySealAsync(Required("SEAL_DIRECTORY"), evidence);
        if (attempt == "1")
        {
            throw new InvalidOperationException("Intentional interruption after verified transfers. Re-run failed jobs only.");
        }

        Console.WriteLine($"drill_resumed run={producer.Run} attempt={attempt} order={order} {record}");
    }

    private static async Task PackAsync(string root, string scratch, Producer producer)
    {
        var (seal, packages) = await Rehearsal.RunAsync(root, scratch, producer.Version, sourceBootstrap: true);
        List<TransferredArchive> archives = [];
        foreach (string rid in RuntimeClosure.Rids)
        {
            string path = Path.Combine(seal, CliPackages.ArchiveName(producer.Version, rid));
            archives.Add(new(rid, await HashAsync(path), packages.MemberDigests[rid]));
        }

        Evidence evidence = new(producer, await HashAsync(Path.Combine(seal, "SHA256SUMS")), [.. archives], OrderedLegs(producer.Order));
        Directory.Move(seal, Required("SEAL_DIRECTORY"));
        string proof = JsonSerializer.Serialize(evidence);
        await OutputAsync("proof", proof);
        Console.WriteLine($"drill_producer {proof}");
    }

    private static string[] OrderedLegs(string order) => order == "files-first"
        ? ["files", .. RuntimeClosure.Rids] : [.. RuntimeClosure.Rids, "files"];

    private static async Task CheckLegAsync(string root, string scratch, Evidence evidence, string witness)
    {
        string seal = Required("SEAL_DIRECTORY");
        string leg = Required("DRILL_LEG");
        if (leg == "files")
        {
            await VerifySealAsync(seal, evidence);
            string directory = Directory.CreateDirectory(Required("BUNDLE_DIRECTORY")).FullName;
            await using var file = new FileStream(Path.Combine(directory, "witness.json"), FileMode.CreateNew, FileAccess.Write);
            await file.WriteAsync(Encoding.UTF8.GetBytes(witness));
        }
        else
        {
            var archive = evidence.Archives.SingleOrDefault(item => item.Rid == leg)
                ?? throw new InvalidDataException("Unknown transfer leg.");
            string version = evidence.Producer.Version;
            string file = Path.Combine(seal, CliPackages.ArchiveName(version, leg));
            await archive.ExerciseAsync(root, scratch, file, $"{version}+{evidence.Producer.Revision}");
        }

        Console.WriteLine($"drill_leg_ok leg={leg} seal={Id("SEAL_ID")} bytes={new DirectoryInfo(seal).GetFiles().Sum(f => f.Length)}");
    }

    private static async Task VerifySealAsync(string seal, Evidence evidence)
    {
        if (await HashAsync(Path.Combine(seal, "SHA256SUMS")) != evidence.Checksums)
        {
            throw new InvalidDataException("Transferred checksum list differs from the original.");
        }

        BuildProcess process = new(seal, new Dictionary<string, string?>());
        await process.RunAsync("transfer-checksums", "sha256sum", ["--strict", "--check", "SHA256SUMS"]);
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file));
    }

    private static Task OutputAsync(string name, string value) =>
        File.AppendAllTextAsync(Required("GITHUB_OUTPUT"), $"{name}={value}\n");

    private static bool IsDigest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);

    private static string Digest(string key)
    {
        string value = Required(key);
        return IsDigest(value) ? value : throw new InvalidDataException($"Invalid {key}.");
    }

    private static string Id(string key)
    {
        string value = Required(key);
        return value[0] != '0' && value.Length <= 20 && value.All(char.IsAsciiDigit)
            ? value : throw new InvalidDataException($"Invalid {key}.");
    }

    private static string Required(string key) =>
        Environment.GetEnvironmentVariable(key) is { Length: > 0 } value ? value : throw new InvalidDataException($"Missing {key}.");
}
