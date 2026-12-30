using System.Security.Cryptography;
using System.Text.Json;

namespace Release.Build.Operations;

internal static class LedgerUpdate
{
    public static async Task CheckAsync(LedgerRequest request)
    {
        string baseline = CheckedPath(request.Baseline);
        string candidate = CheckedPath(request.Candidate);
        string version = request.Version;
        string commit = request.Commit;
        string cli = CheckedPath(request.Cli);
        string history = CheckedPath(request.HistorySigners);
        string current = CheckedPath(request.CurrentSigners);
        if (Within(baseline, candidate) || Within(candidate, baseline)
            || Within(candidate, cli) || Within(candidate, history) || Within(candidate, current))
        {
            throw new InvalidDataException("Baseline, verifier and signing policies must be independent of the candidate.");
        }

        BuildProcess process = new(Directory.GetCurrentDirectory(), new Dictionary<string, string?>());
        bool managed = cli.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        string executable = managed ? "dotnet" : cli;
        string[] prefix = managed ? [cli] : [];

        async Task<JsonElement> CheckedInventoryAsync(string root)
        {
            string output = await process.RunReceiptAsync("ledger-check", executable,
                [.. prefix, "sync-public-changelog", "--check", "--json", "--repo", root, "--allowed-signers", history]);
            return await CaptureAsync(root, CliResult.ReadLedger(output));
        }

        JsonElement prior = await CheckedInventoryAsync(baseline);
        JsonElement proposed = await CheckedInventoryAsync(candidate);
        if (!JsonElement.DeepEquals(prior.GetProperty("repositorySlug"), proposed.GetProperty("repositorySlug"))
            || !JsonElement.DeepEquals(prior.GetProperty("checksumNamespace"), proposed.GetProperty("checksumNamespace")))
        {
            throw new InvalidDataException("Repository or checksum namespace changed.");
        }

        var old = prior.GetProperty("releases");
        if ((old.GetArrayLength() == 0) != request.Bootstrap)
        {
            throw new InvalidDataException("--bootstrap requires an explicitly reviewed empty ledger and is required for the first release.");
        }

        var remaining = proposed.GetProperty("releases").EnumerateArray()
            .ToDictionary(record => record.GetProperty("version").GetString()!, StringComparer.Ordinal);
        foreach (var record in old.EnumerateArray())
        {
            if (!remaining.Remove(record.GetProperty("version").GetString()!, out var found)
                || !JsonElement.DeepEquals(record, found))
            {
                throw new InvalidDataException("A previously reviewed release is missing or changed.");
            }

            // The verified checksum identity covers sealed payloads, but not detached evidence.
            string previous = ArchiveDirectory(baseline, record);
            string next = ArchiveDirectory(candidate, found);
            var names = Directory.GetFiles(previous).Select(Path.GetFileName).Order(StringComparer.Ordinal);
            if (!names.SequenceEqual(Directory.GetFiles(next).Select(Path.GetFileName).Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                throw new InvalidDataException("Previously reviewed archive membership changed.");
            }

            foreach (string detached in Directory.GetFiles(previous, "SHA256SUMS.*"))
            {
                using FileStream before = File.OpenRead(detached);
                using FileStream after = File.OpenRead(Path.Combine(next, Path.GetFileName(detached)));
                byte[] previousDigest = await SHA256.HashDataAsync(before);
                byte[] candidateDigest = await SHA256.HashDataAsync(after);
                if (!previousDigest.AsSpan().SequenceEqual(candidateDigest))
                {
                    throw new InvalidDataException("Previously reviewed detached evidence changed.");
                }
            }
        }

        if (remaining.Count != 1 || !remaining.TryGetValue(version, out var addition)
            || addition.GetProperty("commitOid").GetString() != commit)
        {
            throw new InvalidDataException("Expected exactly the intended new release version and commit.");
        }

        await process.RunAsync("ledger-signature", executable, [.. prefix, "verify-checksums", "--repo", candidate, "--directory", ArchiveDirectory(candidate, addition),
            "--version", version, "--tag", addition.GetProperty("tagName").GetString()!, "--commit", commit,
            "--require-signature", "--allowed-signers", current]);
    }

    private static async Task<JsonElement> CaptureAsync(string root, CliResult.Ledger receipt)
    {
        const int maximumBytes = 16 * 1024 * 1024;
        string path = receipt.ManifestPath;
        if (Path.GetFullPath(path) != path || !Within(root, path) || Path.GetRelativePath(root, path) == ".")
        {
            throw new InvalidDataException("Checked manifest is outside its checkout.");
        }

        FileInfo file = new(CheckedPath(path));
        if ((file.Attributes & (FileAttributes.Directory | FileAttributes.Device)) != 0 || file.Length == 0)
        {
            throw new InvalidDataException("Invalid checked manifest file.");
        }

        using FileStream stream = file.OpenRead();
        long length = stream.Length;
        if (length is <= 0 or > maximumBytes)
        {
            throw new InvalidDataException("Invalid checked manifest size.");
        }

        byte[] bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes);
        if (stream.ReadByte() != -1 || Convert.ToHexStringLower(SHA256.HashData(bytes)) != receipt.ManifestSha256)
        {
            throw new InvalidDataException("Checked manifest bytes changed.");
        }

        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var inventory = document.RootElement;
            var releases = inventory.GetProperty("releases");
            if (releases.GetArrayLength() != receipt.ReleaseCount
                || inventory.GetProperty("repositorySlug").GetString() is not { Length: > 0 }
                || inventory.GetProperty("checksumNamespace").GetString() is not { Length: > 0 })
            {
                throw new InvalidDataException("Checked inventory does not match the ledger receipt.");
            }

            HashSet<string> versions = new(StringComparer.Ordinal);
            foreach (var record in releases.EnumerateArray())
            {
                if (record.GetProperty("version").GetString() is not { Length: > 0 } version || !versions.Add(version)
                    || record.GetProperty("commitOid").GetString() is not { Length: > 0 }
                    || record.GetProperty("tagName").GetString() is not { Length: > 0 })
                {
                    throw new InvalidDataException("Invalid or repeated checked release.");
                }

                ArchiveDirectory(root, record);
            }

            return inventory.Clone();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid checked publication manifest.");
        }
    }

    private static string ArchiveDirectory(string root, JsonElement record)
    {
        string? notes = record.GetProperty("notesRelativePath").GetString();
        if (string.IsNullOrEmpty(notes) || Path.IsPathRooted(notes) || notes.Any(char.IsControl)
            || notes.Contains('\\') || notes.Split('/').Any(part => part is "" or "." or "..")
            || Path.GetFileName(notes) != "release-notes.md"
            || Path.GetDirectoryName(Path.Combine(root, notes)) is not { } directory
            || !Within(root, directory) || Path.GetRelativePath(root, directory) == ".")
        {
            throw new InvalidDataException("Invalid checked archive path.");
        }

        return CheckedPath(directory);
    }

    private static bool Within(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static string CheckedPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException("Explicit ledger inputs are required.");
        }

        string full = Path.GetFullPath(value);
        for (string? path = full; path is not null; path = Path.GetDirectoryName(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Linked paths cannot identify protected ledger inputs.");
            }
        }

        return full;
    }
}
