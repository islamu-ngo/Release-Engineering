using System.Security.Cryptography;
using System.Text.Json;

namespace Release.Build.Operations;

internal static class CliResult
{
    private static bool HasSingleLine(string output) =>
        output.StartsWith('{') && output.EndsWith("}\n", StringComparison.Ordinal)
        && !output.AsSpan(0, output.Length - 1).ContainsAny('\r', '\n');

    public static IReadOnlyList<Tool> ReadTools(string output, IReadOnlyList<string> expectedNames)
    {
        if (!HasSingleLine(output) || expectedNames.Count == 0
            || expectedNames.Distinct(StringComparer.Ordinal).Count() != expectedNames.Count)
        {
            throw InvalidReceipt();
        }

        try
        {
            using var document = JsonDocument.Parse(output, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.EnumerateObject().Count() != 3
                || !root.GetProperty("schemaVersion").TryGetInt32(out int schema) || schema != 1
                || !root.GetProperty("command").ValueEquals("ensure-tools"))
            {
                throw InvalidReceipt();
            }

            var tools = root.GetProperty("tools");
            if (tools.GetArrayLength() != expectedNames.Count)
            {
                throw InvalidReceipt();
            }

            return tools.EnumerateArray().Select((entry, index) => ReadTool(entry, expectedNames[index])).ToArray();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw InvalidReceipt();
        }
    }

    private static Tool ReadTool(JsonElement entry, string expected)
    {
        if (entry.EnumerateObject().Count() != 3 || !entry.GetProperty("name").ValueEquals(expected)
            || entry.GetProperty("path").GetString() is not { Length: > 0 } path
            || !Path.IsPathFullyQualified(path) || path.Any(char.IsControl)
            || entry.GetProperty("executableSha256").GetString() is not { Length: 64 } digest || !digest.All(char.IsAsciiHexDigitLower))
        {
            throw InvalidReceipt();
        }

        return new Tool(path, digest);
    }

    private static InvalidDataException InvalidReceipt() => new("Invalid ensure-tools receipt.");

    internal sealed class Tool(string path, string executableSha256)
    {
        public async Task<string> RunAsync(BuildProcess process, string operation, string[] arguments)
        {
            try
            {
                for (string? item = path; item is not null; item = Path.GetDirectoryName(item))
                {
                    if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new InvalidDataException("Linked tool path.");
                    }
                }

                using var executable = File.OpenRead(path);
                if (!Convert.ToHexStringLower(await SHA256.HashDataAsync(executable)).Equals(executableSha256, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Tool executable digest mismatch.");
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException("Cannot verify tool executable.");
            }

            return await process.RunAsync(operation, path, arguments);
        }
    }

    internal sealed record Ledger(string ManifestPath, string ManifestSha256, int ReleaseCount);

    public static Ledger ReadLedger(string output)
    {
        if (!HasSingleLine(output))
        {
            throw InvalidLedger();
        }

        try
        {
            using var document = JsonDocument.Parse(output, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.EnumerateObject().Count() != 6
                || !root.GetProperty("schemaVersion").TryGetInt32(out int schema) || schema != 1
                || !root.GetProperty("command").ValueEquals("sync-public-changelog")
                || root.GetProperty("checked").ValueKind != JsonValueKind.True
                || !root.GetProperty("releaseCount").TryGetInt32(out int count) || count < 0
                || root.GetProperty("manifestPath").GetString() is not { Length: > 0 } path
                || !Path.IsPathFullyQualified(path) || path.Any(char.IsControl)
                || root.GetProperty("manifestSha256").GetString() is not { Length: 64 } digest
                || !digest.All(char.IsAsciiHexDigitLower))
            {
                throw InvalidLedger();
            }

            return new Ledger(path, digest, count);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw InvalidLedger();
        }
    }

    private static InvalidDataException InvalidLedger() => new("Invalid sync-public-changelog receipt.");
}
