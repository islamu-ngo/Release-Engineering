using System.CommandLine;

namespace Release.Cli.Binding;

internal sealed class ToolSelection
{
    private ToolSelection(List<ResolvedToolLockEntry> entries) => Entries = entries.AsReadOnly();

    public IReadOnlyList<ResolvedToolLockEntry> Entries { get; }

    public static Option<string?> CacheDirectoryOption() =>
        OverrideOption("--cache-dir", "Override toolchain cache directory.");

    public static Option<string?> PlatformOption() =>
        OverrideOption("--platform", "Override the toolchain lock platform.");

    private static Option<string?> OverrideOption(string name, string description)
    {
        Option<string?> option = new(name) { Description = description };
        option.Validators.Add(result =>
        {
            if (string.IsNullOrWhiteSpace(result.GetValueOrDefault<string>()))
            {
                result.AddError($"[tool_override_empty] Provide a nonempty {name} value or omit it.");
            }
        });
        return option;
    }

    public static OperationResult<ToolSelection> Create(string? requested, OperationResult<ToolPins> pins)
    {
        if (!pins.IsSuccess)
        {
            return OperationResult.FailFrom<ToolSelection>(pins);
        }

        string[] names = requested is null
            ? ["git-cliff", "oasdiff", "nfpm", "syft"]
            : requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal).ToArray();

        if (names.Length == 0)
        {
            return OperationResult.Fail<ToolSelection>(
                "tool_selection_empty", "Provide at least one tool name or omit --tools.", FailureKind.Usage);
        }

        List<ResolvedToolLockEntry> entries = new(names.Length);
        foreach (string name in names)
        {
            var entry = pins.Value!.Resolve(name);
            if (!entry.IsSuccess)
            {
                return OperationResult.FailFrom<ToolSelection>(entry);
            }

            entries.Add(entry.Value!);
        }

        return OperationResult.Ok(new ToolSelection(entries));
    }
}
