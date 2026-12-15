using System.CommandLine;
using Release.Cli.Abstractions;

namespace Release.Cli.Commands;

internal sealed record ToolSelection(IReadOnlyList<string> Names, string? OverrideLockPath)
{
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

    public static OperationResult<ToolSelection> Create(string? requested, string? overrideLockPath)
    {
        string[] names = requested is null
            ? ["git-cliff", "oasdiff", "nfpm", "syft"]
            : requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal).ToArray();

        return names.Length == 0
            ? OperationResult.Fail<ToolSelection>(
                "tool_selection_empty", "Provide at least one tool name or omit --tools.", FailureKind.Usage)
            : OperationResult.Ok<ToolSelection>(new ToolSelection(names, overrideLockPath));
    }
}
