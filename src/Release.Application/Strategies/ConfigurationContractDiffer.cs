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

        return ParseEnvAssignments(content.Value!);
    }

    private static OperationResult<Dictionary<string, string>> ParseEnvAssignments(string content)
    {
        Dictionary<string, string> keys = new(StringComparer.Ordinal);
        ReadOnlySpan<char> text = content;
        int lineNumber = 0;
        foreach (Range range in text.Split('\n'))
        {
            lineNumber++;
            ReadOnlySpan<char> line = text[range];
            if (range.End.GetOffset(text.Length) < text.Length && line is [.., '\r'])
            {
                line = line[..^1];
            }

            line = line.Trim(" \t");
            bool hasBareReturn = line.Contains('\r');
            if (line.IsEmpty || (line[0] == '#' && !hasBareReturn))
            {
                continue;
            }

            int separator = line.IndexOf('=');
            ReadOnlySpan<char> key = separator < 0 ? default : line[..separator].TrimEnd(" \t");
            if (key.StartsWith("export ", StringComparison.Ordinal) || key.StartsWith("export\t", StringComparison.Ordinal))
            {
                key = key["export".Length..].TrimStart(" \t");
            }

            if (hasBareReturn || !IsIdentifier(key))
            {
                return OperationResult.Fail<Dictionary<string, string>>(
                    DiagnosticCodes.ContractDiffFailed, $"Invalid configuration assignment at line {lineNumber}.");
            }

            if (!keys.TryAdd(key.ToString(), line[(separator + 1)..].TrimStart(" \t").ToString()))
            {
                return OperationResult.Fail<Dictionary<string, string>>(
                    DiagnosticCodes.ContractDiffFailed, $"Duplicate configuration assignment at line {lineNumber}.");
            }
        }

        return OperationResult.Ok(keys);
    }

    private static bool IsIdentifier(ReadOnlySpan<char> key)
    {
        if (key.IsEmpty || char.IsAsciiDigit(key[0]))
        {
            return false;
        }

        foreach (char character in key)
        {
            if (character != '_' && !char.IsAsciiLetterOrDigit(character))
            {
                return false;
            }
        }

        return true;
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
