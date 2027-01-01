namespace Release.Application.Inputs;

public sealed class ToolPins
{
    private readonly Dictionary<string, ResolvedToolLockEntry?> _selected;

    private ToolPins(Dictionary<string, ResolvedToolLockEntry?> selected) => _selected = selected;

    public int Count => _selected.Count;

    public static OperationResult<ToolPins> Create(string platform, IEnumerable<ResolvedToolLockEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Dictionary<string, ResolvedToolLockEntry?> selected = new(StringComparer.Ordinal);
        foreach (var group in entries.GroupBy(entry => entry.ToolName, StringComparer.OrdinalIgnoreCase))
        {
            string version = group.First().Version;
            HashSet<string> platforms = new(StringComparer.OrdinalIgnoreCase);
            ResolvedToolLockEntry? match = null;
            foreach (var entry in group)
            {
                if (entry.ToolName != group.Key || entry.Version != version || !platforms.Add(entry.Platform))
                {
                    return OperationResult.Fail<ToolPins>("toolchain_lock_invalid", "Ambiguous toolchain pin.");
                }

                if (entry.Platform == platform)
                {
                    match = entry;
                }
            }

            selected.Add(group.Key, match);
        }

        return selected.Count == 0 || string.IsNullOrWhiteSpace(platform)
            ? OperationResult.Fail<ToolPins>("toolchain_lock_invalid", "Missing toolchain pins or platform.")
            : OperationResult.Ok(new ToolPins(selected));
    }

    public OperationResult<ResolvedToolLockEntry> Resolve(string toolName)
    {
        if (!_selected.TryGetValue(toolName, out var entry))
        {
            return OperationResult.Fail<ResolvedToolLockEntry>("toolchain_tool_unknown",
                "Requested tool is not declared in the toolchain lock.");
        }

        return entry is null
            ? OperationResult.Fail<ResolvedToolLockEntry>("toolchain_platform_unsupported",
                "Requested tool has no pin for the selected platform.")
            : OperationResult.Ok(entry);
    }
}
