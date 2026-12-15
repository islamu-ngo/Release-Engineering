using Release.Application.Inputs;
using Release.Application.Ports;
using Release.Cli.Abstractions;
using Release.Cli.Primitives;

namespace Release.Cli.Differs;

internal sealed class DefinitionStoreContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public string Kind => "definition-store";

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.BaseCommitOid is null || request.DifferConfig.Root is null)
        {
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.Ok([]);
        }

        string storeRoot = request.DifferConfig.Root.Value.Value;
        OperationResult<IReadOnlyList<SafeRelativePath>> baseFiles = await _gitObjectReader.ListTreeFilesAsync(request.RepositoryRoot, request.BaseCommitOid.Value, storeRoot, cancellationToken);
        OperationResult<IReadOnlyList<SafeRelativePath>> headFiles = await _gitObjectReader.ListTreeFilesAsync(request.RepositoryRoot, request.HeadCommitOid, storeRoot, cancellationToken);
        if (!baseFiles.IsSuccess)
        {
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(baseFiles);
        }

        if (!headFiles.IsSuccess)
        {
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(headFiles);
        }

        List<ContractDiffEntry> findings = [];
        CompareCatalogEntries(storeRoot, baseFiles.Value!, headFiles.Value!, findings);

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
            return OperationResult<IReadOnlyList<ContractDiffEntry>>.FailFrom(curationCheck);
        }

        return OperationResult<IReadOnlyList<ContractDiffEntry>>.Ok(findings);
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
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.DefinitionStore,
                ContractDiffSeverity.Breaking,
                "store-entry-removed",
                removed,
                $"Removed definition store entry '{removed}'.",
                path: $"{storeRoot}/{removed}"));
        }

        foreach (string added in headEntries.Where(e => !baseEntries.Contains(e)).OrderBy(e => e, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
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
        IReadOnlyList<SafeRelativePath> baseFiles,
        IReadOnlyList<SafeRelativePath> headFiles,
        List<ContractDiffEntry> findings,
        CancellationToken cancellationToken)
    {
        string curationPrefix = $"{storeRoot}/curation/";
        HashSet<string> baseCuration = baseFiles
            .Select(p => p.Value)
            .Where(p => p.StartsWith(curationPrefix, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        HashSet<string> headCuration = headFiles
            .Select(p => p.Value)
            .Where(p => p.StartsWith(curationPrefix, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        foreach (string shared in baseCuration.Where(headCuration.Contains).OrderBy(p => p, StringComparer.Ordinal))
        {
            SafeRelativePath rel = new(shared);
            OperationResult<string> baseText = await _gitObjectReader.ReadBlobTextAsync(repoRoot, baseOid, rel, cancellationToken);
            OperationResult<string> headText = await _gitObjectReader.ReadBlobTextAsync(repoRoot, headOid, rel, cancellationToken);
            if (!baseText.IsSuccess)
            {
                return baseText.ToNonGeneric();
            }

            if (!headText.IsSuccess)
            {
                return headText.ToNonGeneric();
            }

            if (!string.Equals(baseText.Value, headText.Value, StringComparison.Ordinal))
            {
                findings.Add(ContractDiffWireFormat.CreateEntry(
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
