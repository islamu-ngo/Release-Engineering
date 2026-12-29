using System.Security.Cryptography;
using System.Text.Json;

namespace Release.Build.Operations;

internal static class LedgerUpdate
{
    public static async Task CheckAsync(string[] args)
    {
        string baseline = CheckedPath(args[1]);
        string candidate = CheckedPath(args[2]);
        string version = args[3];
        string commit = args[4];
        string cli = CheckedPath(args[5]);
        string history = CheckedPath(args[6]);
        string current = CheckedPath(args[7]);
        if (Within(baseline, candidate) || Within(candidate, baseline)
            || Within(candidate, cli) || Within(candidate, history) || Within(candidate, current))
        {
            throw new InvalidDataException("Baseline, verifier and signing policies must be independent of the candidate.");
        }

        BuildProcess process = new(Directory.GetCurrentDirectory(), new Dictionary<string, string?>());
        Task<string> RunAsync(string operation, string[] command) => cli.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? process.RunAsync(operation, "dotnet", [cli, .. command], trimOutput: false)
            : process.RunAsync(operation, cli, command, trimOutput: false);

        async Task<JsonElement> CheckedInventoryAsync(string root)
        {
            string receipt = await RunAsync("ledger-check", ["sync-public-changelog", "--check", "--repo", root, "--allowed-signers", history]);
            const string marker = " manifest=";
            int offset = receipt.IndexOf(marker, StringComparison.Ordinal);
            if (!receipt.StartsWith("sync_public_changelog_ok: releases=", StringComparison.Ordinal) || offset < 0)
            {
                throw new InvalidDataException("Verifier did not identify the checked publication manifest.");
            }

            string manifest = CheckedPath(receipt[(offset + marker.Length)..].TrimEnd('\r', '\n'));
            if (!Within(root, manifest))
            {
                throw new InvalidDataException("Checked manifest is outside its checkout.");
            }

            using FileStream stream = File.OpenRead(manifest);
            using JsonDocument document = await JsonDocument.ParseAsync(stream);
            return document.RootElement.Clone();
        }

        JsonElement prior = await CheckedInventoryAsync(baseline);
        JsonElement proposed = await CheckedInventoryAsync(candidate);
        if (!JsonElement.DeepEquals(prior.GetProperty("repositorySlug"), proposed.GetProperty("repositorySlug"))
            || !JsonElement.DeepEquals(prior.GetProperty("checksumNamespace"), proposed.GetProperty("checksumNamespace")))
        {
            throw new InvalidDataException("Repository or checksum namespace changed.");
        }

        var old = prior.GetProperty("releases");
        if ((old.GetArrayLength() == 0) != (args.Length == 9))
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

        await RunAsync("ledger-signature", ["verify-checksums", "--repo", candidate, "--directory", ArchiveDirectory(candidate, addition),
            "--version", version, "--tag", addition.GetProperty("tagName").GetString()!, "--commit", commit,
            "--require-signature", "--allowed-signers", current]);
    }

    private static string ArchiveDirectory(string root, JsonElement record) =>
        Path.GetDirectoryName(Path.Combine(root, record.GetProperty("notesRelativePath").GetString()!))!;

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
