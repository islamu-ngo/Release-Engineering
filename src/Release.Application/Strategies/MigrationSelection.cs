using System.Text.RegularExpressions;

namespace Release.Application.Strategies;

internal sealed partial class MigrationSelection : ComparisonTargets
{
    internal sealed record Entry(string Path, GitTreeFile? Before, GitTreeFile? After);

    private MigrationSelection(Entry[] entries) : base(entries.Length) => Entries = entries;

    internal IReadOnlyList<Entry> Entries { get; }

    public static async Task<OperationResult<ComparisonTargets>> DiscoverAsync(
        IGitObjectReader reader, string repository, ContractDifferConfig config,
        GitOid? baseline, GitOid head, CancellationToken cancellationToken)
    {
        IEnumerable<SafeRelativePath> selectors = config.Root is { } root ? [root] : config.Paths;
        string[] required = selectors.Select(path => path.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (required.Length == 0)
        {
            return Missing();
        }

        string[] roots = MinimalRoots(required);
        var after = await ListAsync(reader, repository, roots, head, cancellationToken);
        if (!after.IsSuccess)
        {
            return OperationResult.FailFrom<ComparisonTargets>(after);
        }

        Dictionary<string, GitTreeFile> before = new(StringComparer.Ordinal);
        if (baseline is { } previous)
        {
            var selected = previous == head
                ? after
                : await ListAsync(reader, repository, roots, previous, cancellationToken);
            if (!selected.IsSuccess)
            {
                return OperationResult.FailFrom<ComparisonTargets>(selected);
            }

            before = selected.Value!;
        }

        var current = after.Value!;
        string[] paths = before.Keys.Union(current.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return required.All(selector => HasSource(paths, selector))
            ? OperationResult.Ok<ComparisonTargets>(new MigrationSelection(paths.Select(path =>
                new Entry(path, before.GetValueOrDefault(path), current.GetValueOrDefault(path))).ToArray()))
            : Missing();
    }

    private static bool HasSource(string[] sortedPaths, string selector)
    {
        string prefix = selector + "/";
        int match = Array.BinarySearch(sortedPaths, prefix, StringComparer.Ordinal);
        int candidate = match < 0 ? ~match : match;
        return candidate < sortedPaths.Length && sortedPaths[candidate].StartsWith(prefix, StringComparison.Ordinal);
    }

    private static OperationResult<ComparisonTargets> Missing() =>
        OperationResult.Fail<ComparisonTargets>("contract_target_missing", "A required migration selector has no source files in either commit.");

    private static string[] MinimalRoots(string[] sorted)
    {
        HashSet<string> required = new(sorted, StringComparer.Ordinal);
        return sorted.Where(selector => !HasAncestor(selector)).ToArray();

        bool HasAncestor(string selector)
        {
            for (int i = selector.IndexOf('/'); i >= 0; i = selector.IndexOf('/', i + 1))
            {
                if (required.Contains(selector[..i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static async Task<OperationResult<Dictionary<string, GitTreeFile>>> ListAsync(
        IGitObjectReader reader, string repository, string[] roots, GitOid endpoint, CancellationToken cancellationToken)
    {
        Dictionary<string, GitTreeFile> index = new(StringComparer.Ordinal);
        foreach (string root in roots)
        {
            var listing = await reader.ListTreeFilesAsync(repository, endpoint, root, cancellationToken);
            if (!listing.IsSuccess)
            {
                return OperationResult.FailFrom<Dictionary<string, GitTreeFile>>(listing);
            }

            string prefix = root + "/";
            foreach (GitTreeFile file in listing.Value!)
            {
                string path = file.Path.Value;
                string name = Path.GetFileName(path);
                if (path.StartsWith(prefix, StringComparison.Ordinal)
                    && !name.EndsWith("ModelSnapshot.cs", StringComparison.OrdinalIgnoreCase)
                    && MigrationFileNameRegex().IsMatch(name))
                {
                    index.Add(path, file);
                }
            }
        }

        return OperationResult.Ok(index);
    }

    [GeneratedRegex(@"\A[0-9]{14}_[A-Za-z0-9_]+\.cs\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex MigrationFileNameRegex();
}
