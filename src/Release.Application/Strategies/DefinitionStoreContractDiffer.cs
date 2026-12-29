namespace Release.Application.Strategies;

public sealed class DefinitionStoreContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public DifferKind Kind => DifferKind.DefinitionStore;

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Targets is not FileSelection { Root: { } root })
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ConfigDifferInvalid, "Expected a definition store root.");
        }

        if (request.BaseCommitOid is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        string storeRoot = root.Value;
        OperationResult<IReadOnlyList<GitTreeFile>> baseFiles = await _gitObjectReader.ListTreeFilesAsync(request.RepositoryRoot, request.BaseCommitOid.Value, storeRoot, cancellationToken);
        OperationResult<IReadOnlyList<GitTreeFile>> headFiles = await _gitObjectReader.ListTreeFilesAsync(request.RepositoryRoot, request.HeadCommitOid, storeRoot, cancellationToken);
        if (!baseFiles.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseFiles);
        }

        if (!headFiles.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headFiles);
        }

        List<ContractDiffEntry> findings = [];
        CompareCatalogEntries(storeRoot, baseFiles.Value!.Select(file => file.Path).ToArray(),
            headFiles.Value!.Select(file => file.Path).ToArray(), findings);

        OperationResult curationCheck = await CompareSharedCurationFilesAsync(
            request.RepositoryRoot,
            request.BaseCommitOid.Value,
            request.HeadCommitOid,
            storeRoot,
            baseFiles.Value!,
            headFiles.Value!,
            findings,
            cancellationToken);

        if (!curationCheck.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(curationCheck);
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }

    private static void CompareCatalogEntries(
        string storeRoot,
        IReadOnlyList<SafeRelativePath> baseFiles,
        IReadOnlyList<SafeRelativePath> headFiles,
        List<ContractDiffEntry> findings)
    {
        HashSet<string> baseEntries = ExtractStoreKeys(storeRoot, baseFiles);
        HashSet<string> headEntries = ExtractStoreKeys(storeRoot, headFiles);

        foreach (string removed in baseEntries.Where(e => !headEntries.Contains(e)).OrderBy(e => e, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffEntry.Create(
                ContractDiffFamily.DefinitionStore,
                ContractDiffSeverity.Breaking,
                "store-entry-removed",
                removed,
                $"Removed definition store entry '{removed}'.",
                path: $"{storeRoot}/{removed}"));
        }

        foreach (string added in headEntries.Where(e => !baseEntries.Contains(e)).OrderBy(e => e, StringComparer.Ordinal))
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
        string repoRoot,
        GitOid baseOid,
        GitOid headOid,
        string storeRoot,
        IReadOnlyList<GitTreeFile> baseFiles,
        IReadOnlyList<GitTreeFile> headFiles,
        List<ContractDiffEntry> findings,
        CancellationToken cancellationToken)
    {
        string curationPrefix = $"{storeRoot}/curation/";
        var baseIndex = baseFiles.Where(file => file.Path.Value.StartsWith(curationPrefix, StringComparison.Ordinal))
            .ToDictionary(file => file.Path.Value, StringComparer.Ordinal);
        var headIndex = headFiles.Where(file => file.Path.Value.StartsWith(curationPrefix, StringComparison.Ordinal))
            .ToDictionary(file => file.Path.Value, StringComparer.Ordinal);
        foreach (string shared in baseIndex.Keys.Where(headIndex.ContainsKey).Order(StringComparer.Ordinal))
        {
            if (baseIndex[shared].HasSameContent(headIndex[shared]))
            {
                continue;
            }

            SafeRelativePath rel = baseIndex[shared].Path;
            OperationResult<string> baseText = await _gitObjectReader.ReadBlobTextAsync(repoRoot, baseOid, rel, cancellationToken);
            OperationResult<string> headText = await _gitObjectReader.ReadBlobTextAsync(repoRoot, headOid, rel, cancellationToken);
            if (!baseText.IsSuccess)
            {
                return baseText;
            }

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

    internal static HashSet<string> ExtractStoreKeys(string storeRoot, IReadOnlyList<SafeRelativePath> files)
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
