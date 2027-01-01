namespace Release.Application.Strategies;

public sealed class DefinitionStoreContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public DifferKind Kind => DifferKind.DefinitionStore;

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Targets.Kind != Kind || request.Targets.Root is not { } root)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected a definition store root.");
        }

        List<ContractDiffEntry> findings = [];
        CompareCatalogEntries(root.Value, request.Targets.StoreKeys, findings);
        OperationResult curationCheck = await CompareSharedCurationFilesAsync(request, root.Value, findings, cancellationToken);

        if (!curationCheck.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(curationCheck);
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }

    private static void CompareCatalogEntries(
        string storeRoot,
        IReadOnlyList<PairedTargets.StoreKey> keys,
        List<ContractDiffEntry> findings)
    {
        foreach (string removed in keys.Where(key => !key.After).Select(key => key.Name))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.DefinitionStore,
                ContractDiffSeverity.Breaking,
                "store-entry-removed",
                removed,
                $"Removed definition store entry '{removed}'.",
                path: $"{storeRoot}/{removed}"));
        }

        foreach (string added in keys.Where(key => !key.Before).Select(key => key.Name))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.DefinitionStore,
                ContractDiffSeverity.Info,
                "store-entry-added",
                added,
                $"Added definition store entry '{added}'.",
                path: $"{storeRoot}/{added}"));
        }
    }

    private async Task<OperationResult> CompareSharedCurationFilesAsync(
        ContractDiffRequest request,
        string storeRoot,
        List<ContractDiffEntry> findings,
        CancellationToken cancellationToken)
    {
        foreach (var entry in request.Targets.Entries)
        {
            if (entry.Before is not { } before || entry.After is not { } after || before.HasSameContent(after))
            {
                continue;
            }

            string shared = entry.Path;
            var baseText = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.BaseCommitOid, before.Path, cancellationToken);
            if (!baseText.IsSuccess)
            {
                return baseText;
            }

            var headText = await _gitObjectReader.ReadBlobTextAsync(request.RepositoryRoot, request.HeadCommitOid, after.Path, cancellationToken);
            if (!headText.IsSuccess)
            {
                return headText;
            }

            if (!string.Equals(baseText.Value, headText.Value, StringComparison.Ordinal))
            {
                findings.Add(ContractDiffEntry.Create(
                    ContractDiffFamily.DefinitionStore,
                    ContractDiffSeverity.Warning,
                    "store-curation-changed",
                    shared[storeRoot.Length..].TrimStart('/'),
                    $"Updated definition store curation file '{shared}'.",
                    path: shared));
            }
        }

        return OperationResult.Ok();
    }

    internal static HashSet<string> ExtractStoreKeys(string storeRoot, IEnumerable<SafeRelativePath> files)
    {
        HashSet<string> keys = new(StringComparer.Ordinal);
        string prefix = storeRoot.TrimEnd('/') + "/";

        foreach (string relative in files
            .Select(file => file.Value)
            .Where(value => value.StartsWith(prefix, StringComparison.Ordinal))
            .Select(value => value[prefix.Length..])
            .Where(rel => !rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
        {
            string[] parts = relative.Split('/');
            if (parts.Length >= 2)
            {
                keys.Add($"{parts[0]}/{parts[1]}");
            }
        }

        return keys;
    }
}
