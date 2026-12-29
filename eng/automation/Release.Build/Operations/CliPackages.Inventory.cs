using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Release.Build.Operations;

internal sealed partial record CliPackages
{
    private sealed record PublishInventory(string Revision, string Attempt, string Version, string Rid, string MemberDigest)
    {
        public async Task WriteAsync(BuildProcess scanner, CliResult.Tool syft, string archive, string deps)
        {
            byte[] manifest = await File.ReadAllBytesAsync(deps);
            JsonNode publish = JsonNode.Parse(manifest) ?? throw new InvalidDataException("Missing publish metadata.");
            if ((string?)publish["runtimeTarget"]?["name"] != $".NETCoreApp,Version=v10.0/{Rid}"
                || publish["libraries"]?[$"Release.Cli/{Version}"] is null)
            {
                throw new InvalidDataException($"Publish metadata differs from {Version} {Rid}.");
            }

            var subject = await ScanAsync(archive);
            var report = await ScanAsync(deps);
            string hash = Convert.ToHexStringLower(SHA256.HashData(manifest));
            if ((string?)report["metadata"]?["component"]?["version"] != $"sha256:{hash}"
                || (string?)subject["metadata"]?["component"]?["name"] != Path.GetFileName(archive)
                || (string?)subject["metadata"]?["component"]?["version"] is not { Length: 71 } digest
                || !digest.StartsWith("sha256:", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Syft input identity mismatch for {Rid}.");
            }

            // Keep Syft's dependency graph and file evidence. The signing subject is the
            // measured archive, not the SDK manifest that supplied the component inventory.
            string[] dependencies = publish["libraries"]!.AsObject()
                .Where(item => (string?)item.Value?["type"] is "package" or "runtimepack")
                .Select(item => item.Key).ToArray();
            if (!dependencies.Any(key => key.StartsWith($"runtimepack.Microsoft.NETCore.App.Runtime.{Rid}/", StringComparison.Ordinal))
                || !dependencies.Any(key => key.StartsWith("System.CommandLine/", StringComparison.Ordinal))
                || !dependencies.Any(key => key.StartsWith("YamlDotNet/", StringComparison.Ordinal)))
            {
                throw new InvalidDataException($"Missing standalone dependencies for {Rid}.");
            }

            RequireLibraries(report, [.. dependencies, $"Release.Cli/{Version}"]);
            if (Rid != "osx-arm64" || subject["components"] is not null)
            {
                RequireLibraries(subject, dependencies);
            }

            var metadata = report["metadata"]!;
            metadata["component"] = subject["metadata"]!["component"]!.DeepClone();
            metadata["properties"] = new JsonArray(
                Property("source", "sdk-publish-deps"),
                Property("revision", Revision),
                Property("attempt", Attempt),
                Property("version", Version),
                Property("rid", Rid),
                Property("member-sha256", MemberDigest),
                Property("deps-sha256", hash),
                Property("deps-base64", Convert.ToBase64String(manifest)));
            await File.WriteAllTextAsync(archive + ".cdx.json", report.ToJsonString());

            async Task<JsonNode> ScanAsync(string file)
            {
                string json = await syft.RunAsync(scanner, "scan", ["scan", $"file:{file}", "-o", "cyclonedx-json"]);
                var result = JsonNode.Parse(json);
                return (string?)result?["bomFormat"] == "CycloneDX" && (string?)result["specVersion"] is { Length: > 0 }
                    ? result : throw new InvalidDataException($"Invalid Syft report for {Rid}.");
            }
        }

        private static JsonObject Property(string name, string value) =>
            new() { ["name"] = $"islamu:publish:{name}", ["value"] = value };

        private void RequireLibraries(JsonNode report, string[] expected)
        {
            var observed = report["components"]?.AsArray()
                .Where(item => (string?)item?["type"] != "file")
                .Select(item => $"{item?["name"]}/{item?["version"]}");
            if (observed is null || !expected.Order(StringComparer.Ordinal).SequenceEqual(observed.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Syft inventory differs from publish metadata for {Rid}.");
            }
        }
    }
}
