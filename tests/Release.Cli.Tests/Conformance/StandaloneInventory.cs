using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Release.Cli.Tests.Actions;
using static Release.Cli.Tests.Conformance.StandaloneBundle;

namespace Release.Cli.Tests.Conformance;

internal static class StandaloneInventory
{
    private const string Subject = "Wrong archive subject.";
    private const string Coverage = "Unexpected standalone components.";
    private const string Prefix = "islamu:publish:";
    private static readonly string[] Rids = ["linux-x64", "linux-arm64", "osx-arm64", "win-x64"];

    public static async Task VerifyAsync(string packages, string sboms, string version, string revision)
    {
        using ActionWorkspace work = new();
        string[] expected = await File.ReadAllLinesAsync(Path.Combine(work.Root, "tests/fixtures/ToolDistribution/expected/standalone-components.txt"));
        string? attempt = null;
        JsonNode? previous = null;
        foreach (string rid in Rids)
        {
            string name = Archive(version, rid);
            byte[] archive = await File.ReadAllBytesAsync(Path.Combine(packages, name));
            byte[] member = await MemberAsync(archive, rid);
            var report = await ReadAsync(sboms, name);
            var properties = Properties(report);
            attempt ??= properties["attempt"];
            if (!Guid.TryParseExact(attempt, "N", out _) || properties["attempt"] != attempt
                || properties["source"] != "sdk-publish-deps" || properties["revision"] != revision
                || properties["rid"] != rid || properties["version"] != version
                || properties["member-sha256"] != Hash(member))
            {
                throw new InvalidDataException($"Invalid standalone producer evidence for {name}.");
            }

            string digest = Hash(archive);
            CheckSubject(report, name, digest);
            CheckManifest(report, member, version, rid, checkControls: true);
            string[] libraries = expected.Select(line => line.Replace("{version}", version, StringComparison.Ordinal)
                .Replace("{rid}", rid, StringComparison.Ordinal)).ToArray();
            CheckComponents(report, libraries);

            var omitted = report.DeepClone();
            var components = omitted["components"]!.AsArray();
            components.Remove(components.Single(item => (string?)item?["name"] == "YamlDotNet"));
            Refuse(() => CheckComponents(omitted, libraries), Coverage);
            if (previous is not null)
            {
                Refuse(() => CheckSubject(previous, name, digest), Subject);
            }

            previous = report;
        }
    }

    public static async Task VerifyTransitionAsync(string packages, string sboms, string previousSboms, string revision)
    {
        foreach (string target in Rids)
        {
            await CheckDecoyAsync(previousSboms, sboms, target);
        }

        const string rid = "osx-arm64";
        string name = Archive(FixtureRepository.Next, rid);
        var current = await ReadAsync(sboms, name);
        var earlier = await ReadAsync(previousSboms, Archive(FixtureRepository.First, rid));
        if (Properties(earlier)["revision"] != revision || Properties(current)["revision"] != revision
            || Properties(earlier)["attempt"] == Properties(current)["attempt"])
        {
            throw new InvalidDataException("Expected distinct publish attempts at the same producer revision.");
        }

        byte[] archive = await File.ReadAllBytesAsync(Path.Combine(packages, name));
        byte[] member = await MemberAsync(archive, rid);
        CheckSubject(current, name, Hash(archive));
        CheckManifest(current, member, FixtureRepository.Next, rid);
        // Supply the real earlier scan and its matching manifest hashes, keeping the new subject and member.
        var stale = current.DeepClone();
        var prior = Properties(earlier);
        foreach (var property in stale["metadata"]!["properties"]!.AsArray())
        {
            string key = property!["name"]!.GetValue<string>();
            if (key is "islamu:publish:deps-base64" or "islamu:publish:deps-sha256")
            {
                property["value"] = prior[key[Prefix.Length..]];
            }
        }

        stale["components"] = earlier["components"]!.DeepClone();
        stale["dependencies"] = earlier["dependencies"]!.DeepClone();
        Refuse(() => CheckManifest(stale, member, FixtureRepository.Next, rid), Stale);
    }

    private static async Task CheckDecoyAsync(string previousStage, string currentStage, string rid)
    {
        string name = Archive(FixtureRepository.First, rid);
        var earlier = await ReadAsync(previousStage, name);
        var current = await ReadAsync(currentStage, Archive(FixtureRepository.Next, rid));
        byte[] archive = await File.ReadAllBytesAsync(Path.Combine(previousStage, name));
        CheckSubject(earlier, name, Hash(archive));
        byte[] original = await MemberAsync(archive, rid);
        var prior = Properties(earlier);
        var next = Properties(current);
        byte[] designated = Convert.FromBase64String(prior["deps-base64"]);
        byte[] incidental = Convert.FromBase64String(next["deps-base64"]);
        if (Hash(original) != prior["member-sha256"] || Hash(designated) != prior["deps-sha256"]
            || Hash(incidental) != next["deps-sha256"] || prior["deps-sha256"] == next["deps-sha256"]
            || prior["rid"] != rid || next["rid"] != rid)
        {
            throw new InvalidDataException("Invalid decoy inputs.");
        }

        StandaloneBundle.CheckDecoy(original, designated, incidental);
    }

    private static void CheckManifest(JsonNode report, byte[] member, string version, string rid, bool checkControls = false)
    {
        var properties = Properties(report);
        byte[] manifest = Convert.FromBase64String(properties["deps-base64"]);
        var file = report["components"]!.AsArray().Single(item => (string?)item?["type"] == "file")!;
        var sha = file["hashes"]!.AsArray().Single(item => (string?)item?["alg"] == "SHA-256");
        if ((string?)file["name"] != "/Release.Cli.deps.json" || properties["deps-sha256"] != Hash(manifest)
            || (string?)sha?["content"] != properties["deps-sha256"])
        {
            throw new InvalidDataException("Publish manifest digest mismatch.");
        }

        StandaloneBundle.Verify(member, manifest, version, rid, checkControls);
    }

    private static void CheckSubject(JsonNode report, string name, string digest)
    {
        var subject = report["metadata"]?["component"];
        if ((string?)report["bomFormat"] != "CycloneDX" || (string?)subject?["type"] != "file"
            || (string?)subject?["name"] != name || (string?)subject?["version"] != $"sha256:{digest}")
        {
            throw new InvalidDataException(Subject);
        }
    }

    private static void CheckComponents(JsonNode report, string[] expected)
    {
        var actual = report["components"]!.AsArray().Where(item => (string?)item?["type"] != "file")
            .Select(item => (string?)item?["type"] == "library"
                && (string?)item["purl"] == $"pkg:nuget/{item["name"]}@{item["version"]}"
                    ? item["purl"]!.GetValue<string>() : throw new InvalidDataException(Coverage));
        if (!actual.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidDataException(Coverage);
        }
    }

    private static string Archive(string version, string rid) =>
        $"islamu-release-cli-{version}-{rid}." + (rid == "win-x64" ? "zip" : "tar.gz");

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static async Task<JsonNode> ReadAsync(string directory, string name) =>
        JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(directory, name + ".cdx.json")))
            ?? throw new InvalidDataException($"Missing predicate for {name}.");

    private static Dictionary<string, string> Properties(JsonNode report) =>
        report["metadata"]!["properties"]!.AsArray()
            .Where(item => item!["name"]!.GetValue<string>().StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(item => item!["name"]!.GetValue<string>()[Prefix.Length..],
            item => item!["value"]!.GetValue<string>(), StringComparer.Ordinal);

    private static async Task<byte[]> MemberAsync(byte[] archive, string rid)
    {
        using MemoryStream input = new(archive, writable: false);
        using MemoryStream payload = new();
        if (rid == "win-x64")
        {
            using ZipArchive zip = new(input, ZipArchiveMode.Read);
            var entry = zip.Entries.Single();
            if (entry.FullName != "islamu-release.exe")
            {
                throw new InvalidDataException("Unexpected Windows member.");
            }

            await using var stream = await entry.OpenAsync();
            await stream.CopyToAsync(payload);
        }
        else
        {
            await using GZipStream gzip = new(input, CompressionMode.Decompress);
            await using TarReader tar = new(gzip);
            if (await tar.GetNextEntryAsync() is not { Name: "islamu-release", EntryType: TarEntryType.RegularFile, DataStream: { } data } entry
                || !entry.Mode.HasFlag(UnixFileMode.UserExecute))
            {
                throw new InvalidDataException($"Unexpected executable for {rid}.");
            }

            await data.CopyToAsync(payload);
            if (await tar.GetNextEntryAsync() is not null)
            {
                throw new InvalidDataException($"Extra member for {rid}.");
            }
        }

        return payload.ToArray();
    }
}
