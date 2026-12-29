namespace Release.Application.Strategies;

public sealed class ConfigurationContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public DifferKind Kind => DifferKind.Configuration;

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Targets.Kind != Kind)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected configuration files.");
        }

        List<ContractDiffEntry> entries = [];
        foreach (var entry in request.Targets.Entries)
        {
            var before = await ReadKeysAsync(request.RepositoryRoot, request.BaseCommitOid, entry.Before, cancellationToken);
            if (!before.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(before);
            }

            var after = await ReadKeysAsync(request.RepositoryRoot, request.HeadCommitOid, entry.After, cancellationToken);
            if (!after.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(after);
            }

            CompareKeyDictionaries(before.Value!, after.Value!, entry.Path, entries);
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(entries);
    }

    private async Task<OperationResult<Dictionary<string, string>>> ReadKeysAsync(
        string repoRoot,
        GitOid oid,
        GitTreeFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return OperationResult.Ok<Dictionary<string, string>>(new Dictionary<string, string>(StringComparer.Ordinal));
        }

        OperationResult<string> content = await _gitObjectReader.ReadBlobTextAsync(repoRoot, oid, file.Path, cancellationToken);
        if (!content.IsSuccess)
        {
            return OperationResult.FailFrom<Dictionary<string, string>>(content);
        }

        return OperationResult.Ok<Dictionary<string, string>>(ParseEnvAssignments(content.Value!));
    }

    private static Dictionary<string, string> ParseEnvAssignments(string content)
    {
        Dictionary<string, string> keys = new(StringComparer.Ordinal);
        string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith("export ", StringComparison.Ordinal))
            {
                trimmed = trimmed["export ".Length..].TrimStart();
            }

            int equalsIndex = trimmed.IndexOf('=', StringComparison.Ordinal);
            if (equalsIndex <= 0)
            {
                continue;
            }

            string key = trimmed[..equalsIndex].Trim();
            string value = trimmed[(equalsIndex + 1)..].Trim();
            keys[key] = value;
        }

        return keys;
    }

    private static void CompareKeyDictionaries(
        Dictionary<string, string> baseKeys,
        Dictionary<string, string> headKeys,
        string pathValue,
        List<ContractDiffEntry> findings)
    {
        foreach (string removed in baseKeys.Keys.Where(k => !headKeys.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.Configuration,
                ContractDiffSeverity.Breaking,
                "config-key-removed",
                removed,
                $"Removed configuration key '{removed}' from '{pathValue}'.",
                path: pathValue));
        }

        foreach (string added in headKeys.Keys.Where(k => !baseKeys.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.Configuration,
                ContractDiffSeverity.Info,
                "config-key-added",
                added,
                $"Added configuration key '{added}' in '{pathValue}'.",
                path: pathValue));
        }

        foreach (string shared in baseKeys.Keys
            .Where(k => headKeys.TryGetValue(k, out string? headVal) && !string.Equals(baseKeys[k], headVal, StringComparison.Ordinal))
            .OrderBy(k => k, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.Configuration,
                ContractDiffSeverity.Warning,
                "config-default-changed",
                shared,
                $"Changed default value for configuration key '{shared}' in '{pathValue}'.",
                path: pathValue));
        }
    }
}
