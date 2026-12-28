namespace Release.Application.Strategies;

public sealed class ConfigurationContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private static readonly SafeRelativePath DefaultEnvExamplePath = SafeRelativePath.Parse(".env.example").Value;
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public string Kind => "configuration";

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.BaseCommitOid is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        if (request.Targets is not FileSelection files)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected configuration files.");
        }

        IReadOnlyList<SafeRelativePath> targets = files.Paths.Count > 0
            ? files.Paths
            : [DefaultEnvExamplePath];

        List<ContractDiffEntry> entries = [];
        foreach (SafeRelativePath configPath in targets)
        {
            OperationResult<IReadOnlyList<ContractDiffEntry>> diff = await DiffSingleFileAsync(
                request.RepositoryRoot,
                request.BaseCommitOid.Value,
                request.HeadCommitOid,
                configPath,
                cancellationToken);

            if (!diff.IsSuccess)
            {
                return diff;
            }

            entries.AddRange(diff.Value!);
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(entries);
    }

    private async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffSingleFileAsync(
        string repoRoot,
        GitOid baseOid,
        GitOid headOid,
        SafeRelativePath path,
        CancellationToken cancellationToken)
    {
        OperationResult<Dictionary<string, string>> baseKeys = await ReadKeysIfExistsAsync(repoRoot, baseOid, path, cancellationToken);
        OperationResult<Dictionary<string, string>> headKeys = await ReadKeysIfExistsAsync(repoRoot, headOid, path, cancellationToken);
        if (!baseKeys.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseKeys);
        }

        if (!headKeys.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headKeys);
        }

        List<ContractDiffEntry> findings = [];
        CompareKeyDictionaries(baseKeys.Value!, headKeys.Value!, path.Value, findings);
        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }

    private async Task<OperationResult<Dictionary<string, string>>> ReadKeysIfExistsAsync(
        string repoRoot,
        GitOid oid,
        SafeRelativePath path,
        CancellationToken cancellationToken)
    {
        OperationResult<bool> exists = await _gitObjectReader.FileExistsAtCommitAsync(repoRoot, oid, path, cancellationToken);
        if (!exists.IsSuccess)
        {
            return OperationResult.FailFrom<Dictionary<string, string>>(exists);
        }

        if (!exists.Value)
        {
            return OperationResult.Ok<Dictionary<string, string>>(new Dictionary<string, string>(StringComparer.Ordinal));
        }

        OperationResult<string> content = await _gitObjectReader.ReadBlobTextAsync(repoRoot, oid, path, cancellationToken);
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
