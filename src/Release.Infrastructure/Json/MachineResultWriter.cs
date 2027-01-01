using System.Text.Json;

namespace Release.Infrastructure.Json;

public static class MachineResultWriter
{
    internal sealed record Tool(string Name, string Path, string ExecutableSha256);
    internal sealed record ToolsReceipt(int SchemaVersion, string Command, Tool[] Tools);

    public static OperationResult<string> EnsureTools(IReadOnlyList<ToolchainBinaryInfo> verified)
    {
        Tool[] tools = new Tool[verified.Count];
        for (int i = 0; i < tools.Length; i++)
        {
            var info = verified[i];
            if (!Path.IsPathFullyQualified(info.ExecutablePath) || info.ExecutablePath.Any(char.IsControl))
            {
                return OperationResult.Fail<string>("toolchain_path_invalid", "Invalid executable path for tool receipt.");
            }

            tools[i] = new(info.ToolName, info.ExecutablePath, info.ExecutableSha256.Value);
        }

        return OperationResult.Ok(JsonSerializer.Serialize(new ToolsReceipt(1, "ensure-tools", tools),
            MachineJsonContext.Default.ToolsReceipt) + "\n");
    }

    internal sealed record LedgerReceipt(int SchemaVersion, string Command, bool Checked, int ReleaseCount,
        string ManifestPath, string ManifestSha256);

    public static OperationResult<string> SyncPublicChangelog(PublicChangelogSyncResult result)
    {
        if (!Path.IsPathFullyQualified(result.ManifestPath) || result.ManifestPath.Any(char.IsControl))
        {
            return OperationResult.Fail<string>(DiagnosticCodes.ChangelogLayoutInvalid, "Invalid ledger receipt path.");
        }

        var receipt = new LedgerReceipt(1, "sync-public-changelog", result.Checked, result.ReleaseCount,
            result.ManifestPath, result.ManifestSha256.Value);
        return OperationResult.Ok(JsonSerializer.Serialize(receipt, MachineJsonContext.Default.LedgerReceipt) + "\n");
    }
}
