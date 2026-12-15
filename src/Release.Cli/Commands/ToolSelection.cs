using Release.Cli.Abstractions;

namespace Release.Cli.Commands;

internal sealed record ToolSelection(IReadOnlyList<string> Names, string? OverrideLockPath)
{
    public static OperationResult<ToolSelection> Create(string? requested, string? overrideLockPath)
    {
        string[] names = requested is null
            ? ["git-cliff", "oasdiff", "nfpm", "syft"]
            : requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal).ToArray();

        return names.Length == 0
            ? OperationResult<ToolSelection>.Fail(
                "tool_selection_empty", "Provide at least one tool name or omit --tools.", ExitCodeCategory.Usage)
            : OperationResult<ToolSelection>.Ok(new ToolSelection(names, overrideLockPath));
    }
}
