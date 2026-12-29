using System.Text.Json;
using System.Text.Json.Serialization;

namespace Release.Infrastructure.Tools;

internal static class ToolchainLockLoader
{
    public const string EmbeddedResourceName = "Release.Cli.Resources.toolchain.lock.json";

    private static readonly ReleaseJsonContext Context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    });

    public static OperationResult<ToolchainLockDocument> LoadEmbedded()
    {
        using Stream? stream = typeof(ToolchainLockLoader).Assembly.GetManifestResourceStream(EmbeddedResourceName);
        if (stream is null)
        {
            return OperationResult.Fail<ToolchainLockDocument>(
                "toolchain_lock_missing",
                $"Embedded toolchain lock resource '{EmbeddedResourceName}' was not found.",
                FailureKind.NotConfigured);
        }

        return ReadLock(BoundedText.Read(stream));
    }

    public static OperationResult<ToolchainLockDocument> LoadFromFile(string path) =>
        ReadLock(BoundedText.ReadFile(path));

    private static OperationResult<ToolchainLockDocument> ReadLock(OperationResult<BoundedText> input)
    {
        if (input.IsSuccess)
        {
            return Parse(input.Value!.Text);
        }

        return input.Failure.Code switch
        {
            DiagnosticCodes.ConfigNotFound => OperationResult.Fail<ToolchainLockDocument>(
                "toolchain_lock_missing", "Toolchain lock not found.", FailureKind.NotConfigured),
            "config_unreadable" => OperationResult.Fail<ToolchainLockDocument>(
                "toolchain_lock_unreadable", "Cannot read toolchain lock.", FailureKind.NotConfigured),
            DiagnosticCodes.PathSymlinkRejected => OperationResult.FailFrom<ToolchainLockDocument>(input),
            _ => Invalid(),
        };
    }

    public static OperationResult<ToolchainLockDocument> Parse(string json)
    {
        if (!BoundedText.Check(json, BoundedText.MaximumBytes).IsSuccess)
        {
            return Invalid();
        }

        ToolchainLockDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize(json, Context.ToolchainLockDocument);
        }
        catch (JsonException)
        {
            return Invalid();
        }

        if (doc is not { SchemaVersion: 2, Tools.Count: > 0 })
        {
            return Invalid();
        }

        HashSet<string> tools = new(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in doc.Tools)
        {
            if (tool is not { Platforms.Count: > 0 } || !IsComponent(tool.Tool) || !tools.Add(tool.Tool)
                || !IsComponent(tool.Version) || !SemVerVersion.Parse(tool.Version).IsSuccess || !ValidPlatforms(tool.Platforms))
            {
                return Invalid();
            }
        }

        return OperationResult.Ok(doc);
    }

    private static OperationResult<ToolchainLockDocument> Invalid() =>
        OperationResult.Fail<ToolchainLockDocument>("toolchain_lock_invalid", "Expected a valid version 2 toolchain lock.");

    public static OperationResult<ResolvedToolLockEntry> ResolveEntry(
        ToolchainLockDocument document,
        string toolName,
        string platform)
    {
        ToolchainToolEntry? tool = document.Tools.FirstOrDefault(t => string.Equals(t.Tool, toolName, StringComparison.Ordinal));
        if (tool is null)
        {
            return OperationResult.Fail<ResolvedToolLockEntry>(
                "toolchain_tool_unknown",
                $"Tool '{toolName}' is not declared in toolchain.lock.json.");
        }

        ToolchainPlatformEntry? plat = tool.Platforms.FirstOrDefault(p => string.Equals(p.Platform, platform, StringComparison.Ordinal));
        if (plat is null)
        {
            return OperationResult.Fail<ResolvedToolLockEntry>(
                "toolchain_platform_unsupported",
                $"Tool '{toolName}' has no lockfile entry for platform '{platform}'.");
        }

        OperationResult<Sha256Digest> exeDigest = Sha256Digest.Parse(plat.ExecutableSha256);
        OperationResult<Sha256Digest> archiveDigest = Sha256Digest.Parse(plat.ArchiveSha256);
        if (!exeDigest.IsSuccess || !archiveDigest.IsSuccess || !Uri.TryCreate(plat.Source, UriKind.Absolute, out Uri? uri))
        {
            return OperationResult.Fail<ResolvedToolLockEntry>(
                "toolchain_lock_invalid",
                $"Invalid cryptographic lock entry for '{toolName}' on '{platform}'.");
        }

        return OperationResult.Ok<ResolvedToolLockEntry>(new ResolvedToolLockEntry(
            tool.Tool,
            tool.Version,
            plat.Platform,
            plat.Executable,
            exeDigest.Value,
            plat.Archive,
            archiveDigest.Value,
            uri));
    }

    private static bool ValidPlatforms(IReadOnlyList<ToolchainPlatformEntry> entries)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        return entries.All(entry => entry is not null && IsComponent(entry.Platform) && seen.Add(entry.Platform)
            && IsComponent(entry.Executable) && IsComponent(entry.Archive)
            && !string.Equals(entry.Executable, entry.Archive, StringComparison.OrdinalIgnoreCase)
            && Sha256Digest.Parse(entry.ExecutableSha256).IsSuccess && Sha256Digest.Parse(entry.ArchiveSha256).IsSuccess
            && Uri.TryCreate(entry.Source, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps);
    }

    private static bool IsComponent(string value) => value is { Length: > 0 and <= 255 }
        && char.IsAsciiLetterOrDigit(value[0]) && !value.EndsWith('.')
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '+' or '-' or '_');
}
