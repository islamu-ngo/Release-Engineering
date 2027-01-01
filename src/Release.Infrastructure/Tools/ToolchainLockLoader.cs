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

    public static OperationResult<ToolPins> LoadEmbedded(string? platform = null)
    {
        using Stream? stream = typeof(ToolchainLockLoader).Assembly.GetManifestResourceStream(EmbeddedResourceName);
        if (stream is null)
        {
            return OperationResult.Fail<ToolPins>(
                "toolchain_lock_missing",
                $"Embedded toolchain lock resource '{EmbeddedResourceName}' was not found.",
                FailureKind.NotConfigured);
        }

        return ReadLock(BoundedText.Read(stream), platform);
    }

    public static OperationResult<ToolPins> LoadFromFile(string path, string? platform = null) =>
        ReadLock(BoundedText.ReadFile(path), platform);

    private static OperationResult<ToolPins> ReadLock(OperationResult<BoundedText> input, string? platform)
    {
        if (input.IsSuccess)
        {
            return Parse(input.Value!.Text, platform);
        }

        return input.Failure.Code switch
        {
            DiagnosticCodes.ConfigNotFound => OperationResult.Fail<ToolPins>(
                "toolchain_lock_missing", "Toolchain lock not found.", FailureKind.NotConfigured),
            "config_unreadable" => OperationResult.Fail<ToolPins>(
                "toolchain_lock_unreadable", "Cannot read toolchain lock.", FailureKind.NotConfigured),
            DiagnosticCodes.PathSymlinkRejected => OperationResult.FailFrom<ToolPins>(input),
            _ => Invalid(),
        };
    }

    public static OperationResult<ToolPins> Parse(string json, string? platform = null)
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
        List<ResolvedToolLockEntry> entries = [];
        foreach (var tool in doc.Tools)
        {
            if (tool is not { Platforms.Count: > 0 } || !tools.Add(tool.Tool))
            {
                return Invalid();
            }

            foreach (var item in tool.Platforms)
            {
                if (item is null)
                {
                    return Invalid();
                }

                var pin = ResolvedToolLockEntry.Create(tool.Tool, tool.Version, item.Platform,
                    (item.Executable, item.ExecutableSha256), (item.Archive, item.ArchiveSha256), item.Source);
                if (!pin.IsSuccess)
                {
                    return OperationResult.FailFrom<ToolPins>(pin);
                }

                entries.Add(pin.Value!);
            }
        }

        return ToolPins.Create(platform ?? ToolchainStore.CurrentPlatform(), entries);
    }

    private static OperationResult<ToolPins> Invalid() =>
        OperationResult.Fail<ToolPins>("toolchain_lock_invalid", "Expected a valid version 2 toolchain lock.");
}
