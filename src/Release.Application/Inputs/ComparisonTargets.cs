namespace Release.Application.Inputs;

public abstract class ComparisonTargets
{
    private protected ComparisonTargets(int count) => Count = count;

    public int Count { get; }
}

public sealed class PairedTargets : ComparisonTargets
{
    public sealed record Entry(string Path, GitTreeFile? Before, GitTreeFile? After);
    internal sealed record StoreKey(string Name, bool Before, bool After);

    private PairedTargets(string repository, GitOid? baseline, GitOid head, ContractDifferConfig config,
        Entry[] entries, StoreKey[] keys) : base(config.Kind == DifferKind.DefinitionStore ? keys.Length : entries.Length)
    {
        RepositoryRoot = repository;
        Baseline = baseline;
        Head = head;
        Kind = config.Kind;
        Root = config.Root;
        Entries = Array.AsReadOnly(entries);
        StoreKeys = Array.AsReadOnly(keys);
    }

    internal string RepositoryRoot { get; }
    internal GitOid? Baseline { get; }
    internal GitOid Head { get; }
    internal SafeRelativePath? Root { get; }
    internal IReadOnlyList<StoreKey> StoreKeys { get; }
    public DifferKind Kind { get; }
    public IReadOnlyList<Entry> Entries { get; }

    internal static async Task<OperationResult<PairedTargets>> DiscoverAsync(
        IGitObjectReader reader, string repository, ContractDifferConfig config,
        GitOid? baseline, GitOid head, CancellationToken cancellationToken)
    {
        IEnumerable<SafeRelativePath> selectors = config.Root is { } root ? [root] : config.Paths;
        SafeRelativePath[] required = selectors.Distinct().OrderBy(path => path.Value, StringComparer.Ordinal).ToArray();
        bool migrations = config.Kind == DifferKind.EfMigrations;
        SafeRelativePath[] probes = migrations ? MigrationSelection.MinimalRoots(required) : required;
        var after = await ReadEndpointAsync(head);
        if (!after.IsSuccess)
        {
            return OperationResult.FailFrom<PairedTargets>(after);
        }

        Dictionary<string, GitTreeFile> before = new(StringComparer.Ordinal);
        if (baseline is { } previous)
        {
            var selected = previous == head ? after : await ReadEndpointAsync(previous);
            if (!selected.IsSuccess)
            {
                return OperationResult.FailFrom<PairedTargets>(selected);
            }

            before = selected.Value!;
        }

        var current = after.Value!;
        string[] paths = before.Keys.Union(current.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0
            || (migrations && !required.All(selector => MigrationSelection.HasSource(paths, selector.Value)))
            || (!migrations && config.Root is null && paths.Length != required.Length))
        {
            return Missing();
        }

        StoreKey[] keys = [];
        if (config.Kind == DifferKind.DefinitionStore && config.Root is { } store)
        {
            var oldKeys = DefinitionStoreContractDiffer.ExtractStoreKeys(store.Value, before.Values.Select(file => file.Path));
            var newKeys = DefinitionStoreContractDiffer.ExtractStoreKeys(store.Value, current.Values.Select(file => file.Path));
            keys = oldKeys.Union(newKeys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .Select(key => new StoreKey(key, oldKeys.Contains(key), newKeys.Contains(key))).ToArray();
            if (keys.Length == 0)
            {
                return Missing();
            }

            string prefix = store.Value + "/curation/";
            paths = paths.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)
                && before.ContainsKey(path) && current.ContainsKey(path)).ToArray();
        }

        var entries = paths.Select(path => new Entry(path, before.GetValueOrDefault(path), current.GetValueOrDefault(path))).ToArray();
        return OperationResult.Ok(new PairedTargets(repository, baseline, head, config, entries, keys));

        async Task<OperationResult<Dictionary<string, GitTreeFile>>> ReadEndpointAsync(GitOid endpoint)
        {
            Dictionary<string, GitTreeFile> index = new(StringComparer.Ordinal);
            foreach (SafeRelativePath probe in probes)
            {
                if (!migrations && config.Root is null)
                {
                    var exists = await reader.FileExistsAtCommitAsync(repository, endpoint, probe, cancellationToken);
                    if (!exists.IsSuccess)
                    {
                        return OperationResult.FailFrom<Dictionary<string, GitTreeFile>>(exists);
                    }

                    if (exists.Value)
                    {
                        index.Add(probe.Value, new GitTreeFile(probe, BlobOid: null));
                    }

                    continue;
                }

                var listing = await reader.ListTreeFilesAsync(repository, endpoint, probe.Value, cancellationToken);
                if (!listing.IsSuccess)
                {
                    return OperationResult.FailFrom<Dictionary<string, GitTreeFile>>(listing);
                }

                string prefix = probe.Value + "/";
                foreach (GitTreeFile file in listing.Value!)
                {
                    string path = file.Path.Value;
                    if (path.StartsWith(prefix, StringComparison.Ordinal) && Includes(config.Kind, path))
                    {
                        index.Add(path, file);
                    }
                }
            }

            return OperationResult.Ok(index);
        }
    }

    private static bool Includes(DifferKind kind, string path) => kind switch
    {
        DifferKind.EfMigrations => MigrationSelection.IsSource(path),
        DifferKind.JsonSchemas => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase),
        DifferKind.DefinitionStore => true,
        _ => throw new InvalidOperationException("The selected differ does not support root discovery."),
    };

    private static OperationResult<PairedTargets> Missing() =>
        OperationResult.Fail<PairedTargets>("contract_target_missing", "A required selector has no targets in the selected commits.");
}
