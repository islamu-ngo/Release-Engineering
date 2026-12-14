using System.Text.Json;
using Release.Cli.Abstractions;
using Release.Cli.Configuration;
using Release.Cli.Primitives;
using Release.Cli.Serialization;

namespace Release.Cli.Toolchain;

internal sealed record ToolchainPlatformEntry(
    string Platform,
    string Executable,
    string ExecutableSha256,
    string Archive,
    string ArchiveSha256,
    string Source);

internal sealed record ToolchainToolEntry(
    string Tool,
    string Version,
    IReadOnlyList<ToolchainPlatformEntry> Platforms);

internal sealed record ToolchainLockDocument(
    int SchemaVersion,
    IReadOnlyList<ToolchainToolEntry> Tools);

internal sealed record ResolvedToolLockEntry(
    string ToolName,
    string Version,
    string Platform,
    string ExecutableName,
    Sha256Digest ExecutableSha256,
    string ArchiveName,
    Sha256Digest ArchiveSha256,
    Uri SourceUri);

internal static class ToolchainLockLoader
{
    public const string EmbeddedResourceName = "Release.Cli.Resources.toolchain.lock.json";

    public static OperationResult<ToolchainLockDocument> LoadEmbedded()
    {
        using Stream? stream = typeof(ToolchainLockLoader).Assembly.GetManifestResourceStream(EmbeddedResourceName);
        if (stream is null)
        {
            return OperationResult<ToolchainLockDocument>.Fail(
                "toolchain_lock_missing",
                $"Embedded toolchain lock resource '{EmbeddedResourceName}' was not found.",
                ExitCodeCategory.NotConfigured);
        }

        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd(), EmbeddedResourceName);
    }

    public static OperationResult<ToolchainLockDocument> LoadFromFile(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return OperationResult<ToolchainLockDocument>.Fail(
                "toolchain_lock_missing",
                $"Toolchain lockfile not found at '{fullPath}'.",
                ExitCodeCategory.NotConfigured);
        }

        if (PathSafety.IsSymlinkOrReparsePoint(fullPath))
        {
            return OperationResult<ToolchainLockDocument>.Fail(
                "path_symlink_rejected",
                $"Toolchain lockfile '{fullPath}' must not be a symlink.");
        }

        return Parse(File.ReadAllText(fullPath), fullPath);
    }

    public static OperationResult<ToolchainLockDocument> Parse(string json, string sourceName)
    {
        ToolchainLockDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize(json, ReleaseJsonContext.Default.ToolchainLockDocument);
        }
        catch (JsonException ex)
        {
            return OperationResult<ToolchainLockDocument>.Fail(
                "toolchain_lock_invalid",
                $"Failed to parse toolchain lockfile '{sourceName}': {ex.Message}");
        }

        if (doc is null || doc.SchemaVersion != 2 || doc.Tools is null || doc.Tools.Count == 0)
        {
            return OperationResult<ToolchainLockDocument>.Fail(
                "toolchain_lock_invalid",
                $"Toolchain lockfile '{sourceName}' must declare schemaVersion 2 with at least one tool entry.");
        }

        HashSet<string> seenTools = new(StringComparer.Ordinal);
        foreach (ToolchainToolEntry tool in doc.Tools)
        {
            if (string.IsNullOrWhiteSpace(tool.Tool) || string.IsNullOrWhiteSpace(tool.Version) || tool.Platforms is null)
            {
                return OperationResult<ToolchainLockDocument>.Fail(
                    "toolchain_lock_invalid",
                    $"Invalid tool entry in '{sourceName}'.");
            }

            if (!seenTools.Add(tool.Tool))
            {
                return OperationResult<ToolchainLockDocument>.Fail(
                    "toolchain_lock_invalid",
                    $"Duplicate tool '{tool.Tool}' in '{sourceName}'.");
            }

            OperationResult platformValidation = ValidateToolPlatforms(tool, sourceName);
            if (!platformValidation.IsSuccess)
            {
                return OperationResult<ToolchainLockDocument>.Fail(platformValidation.DiagnosticCode!, platformValidation.Message!);
            }
        }

        return OperationResult<ToolchainLockDocument>.Ok(doc);
    }

    public static OperationResult<ResolvedToolLockEntry> ResolveEntry(
        ToolchainLockDocument document,
        string toolName,
        string platform)
    {
        ToolchainToolEntry? tool = document.Tools.FirstOrDefault(t => string.Equals(t.Tool, toolName, StringComparison.Ordinal));
        if (tool is null)
        {
            return OperationResult<ResolvedToolLockEntry>.Fail(
                "toolchain_tool_unknown",
                $"Tool '{toolName}' is not declared in toolchain.lock.json.");
        }

        ToolchainPlatformEntry? plat = tool.Platforms.FirstOrDefault(p => string.Equals(p.Platform, platform, StringComparison.Ordinal));
        if (plat is null)
        {
            return OperationResult<ResolvedToolLockEntry>.Fail(
                "toolchain_platform_unsupported",
                $"Tool '{toolName}' has no lockfile entry for platform '{platform}'.");
        }

        OperationResult<Sha256Digest> exeDigest = Sha256Digest.Parse(plat.ExecutableSha256);
        OperationResult<Sha256Digest> archiveDigest = Sha256Digest.Parse(plat.ArchiveSha256);
        if (!exeDigest.IsSuccess || !archiveDigest.IsSuccess || !Uri.TryCreate(plat.Source, UriKind.Absolute, out Uri? uri))
        {
            return OperationResult<ResolvedToolLockEntry>.Fail(
                "toolchain_lock_invalid",
                $"Invalid cryptographic lock entry for '{toolName}' on '{platform}'.");
        }

        return OperationResult<ResolvedToolLockEntry>.Ok(new ResolvedToolLockEntry(
            tool.Tool,
            tool.Version,
            plat.Platform,
            plat.Executable,
            exeDigest.Value,
            plat.Archive,
            archiveDigest.Value,
            uri));
    }

    private static OperationResult ValidateToolPlatforms(ToolchainToolEntry tool, string sourceName)
    {
        HashSet<string> seenPlatforms = new(StringComparer.Ordinal);
        foreach (ToolchainPlatformEntry entry in tool.Platforms)
        {
            if (string.IsNullOrWhiteSpace(entry.Platform) || !seenPlatforms.Add(entry.Platform))
            {
                return OperationResult.Fail(
                    "toolchain_lock_invalid",
                    $"Missing or duplicate platform entry for tool '{tool.Tool}' in '{sourceName}'.");
            }

            if (!SafeRelativePath.Parse(entry.Executable).IsSuccess || entry.Executable.Contains('/', StringComparison.Ordinal))
            {
                return OperationResult.Fail(
                    "toolchain_lock_invalid",
                    $"Invalid executable filename '{entry.Executable}' for '{tool.Tool}/{entry.Platform}'.");
            }

            if (!SafeRelativePath.Parse(entry.Archive).IsSuccess || entry.Archive.Contains('/', StringComparison.Ordinal))
            {
                return OperationResult.Fail(
                    "toolchain_lock_invalid",
                    $"Invalid archive filename '{entry.Archive}' for '{tool.Tool}/{entry.Platform}'.");
            }

            if (!Sha256Digest.Parse(entry.ExecutableSha256).IsSuccess || !Sha256Digest.Parse(entry.ArchiveSha256).IsSuccess)
            {
                return OperationResult.Fail(
                    "toolchain_lock_invalid",
                    $"Invalid SHA-256 digest for '{tool.Tool}/{entry.Platform}' in '{sourceName}'.");
            }

            if (!Uri.TryCreate(entry.Source, UriKind.Absolute, out Uri? uri)
                || !string.Equals(uri.Scheme, "https", StringComparison.Ordinal))
            {
                return OperationResult.Fail(
                    "toolchain_lock_invalid",
                    $"Download URL for '{tool.Tool}/{entry.Platform}' must use HTTPS.");
            }
        }

        return OperationResult.Ok();
    }
}
