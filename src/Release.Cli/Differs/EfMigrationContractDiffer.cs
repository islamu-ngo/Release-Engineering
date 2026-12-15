using System.Text.RegularExpressions;
using Release.Application.Inputs;
using Release.Application.Ports;
using Release.Cli.Abstractions;
using Release.Core.Values;

namespace Release.Cli.Differs;

internal sealed partial class EfMigrationContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    private const int RegexTimeoutMs = 100;
    private readonly IGitObjectReader _gitObjectReader = gitObjectReader;

    public string Kind => "ef-migrations";

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.BaseCommitOid is null)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        IReadOnlyList<string> roots = ResolveSearchRoots(request);
        if (roots.Count == 0)
        {
            return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>([]);
        }

        List<ContractDiffEntry> findings = [];
        foreach (string root in roots)
        {
            OperationResult<IReadOnlyList<SafeRelativePath>> baseMigrations = await FindMigrationsAsync(request.RepositoryRoot, request.BaseCommitOid.Value, root, cancellationToken);
            OperationResult<IReadOnlyList<SafeRelativePath>> headMigrations = await FindMigrationsAsync(request.RepositoryRoot, request.HeadCommitOid, root, cancellationToken);
            if (!baseMigrations.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(baseMigrations);
            }

            if (!headMigrations.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(headMigrations);
            }

            OperationResult compare = await CompareMigrationsAsync(
                request.RepositoryRoot,
                request.BaseCommitOid.Value,
                request.HeadCommitOid,
                baseMigrations.Value!,
                headMigrations.Value!,
                findings,
                cancellationToken);

            if (!compare.IsSuccess)
            {
                return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(compare);
            }
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }

    private async Task<OperationResult<IReadOnlyList<SafeRelativePath>>> FindMigrationsAsync(
        string repoRoot,
        GitOid commitOid,
        string rootPrefix,
        CancellationToken cancellationToken)
    {
        OperationResult<IReadOnlyList<SafeRelativePath>> listed = await _gitObjectReader.ListTreeFilesAsync(repoRoot, commitOid, rootPrefix, cancellationToken);
        if (!listed.IsSuccess)
        {
            return listed;
        }

        List<SafeRelativePath> migrations = listed.Value!
            .Where(IsMigrationSourceFile)
            .ToList();

        return OperationResult.Ok<IReadOnlyList<SafeRelativePath>>(migrations);
    }

    private async Task<OperationResult> CompareMigrationsAsync(
        string repoRoot,
        GitOid baseOid,
        GitOid headOid,
        IReadOnlyList<SafeRelativePath> baseMigrations,
        IReadOnlyList<SafeRelativePath> headMigrations,
        List<ContractDiffEntry> findings,
        CancellationToken cancellationToken)
    {
        HashSet<string> baseSet = baseMigrations.Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        HashSet<string> headSet = headMigrations.Select(p => p.Value).ToHashSet(StringComparer.Ordinal);

        foreach (string removed in baseSet.Where(p => !headSet.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.Migrations,
                ContractDiffSeverity.Breaking,
                "migration-removed",
                Path.GetFileNameWithoutExtension(removed),
                $"Removed EF Core migration '{removed}'.",
                path: removed));
        }

        foreach (string added in headSet.Where(p => !baseSet.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
        {
            findings.Add(ContractDiffWireFormat.CreateEntry(
                ContractDiffFamily.Migrations,
                ContractDiffSeverity.Info,
                "migration-added",
                Path.GetFileNameWithoutExtension(added),
                $"Added EF Core migration '{added}'.",
                path: added));
        }

        foreach (string shared in baseSet.Where(headSet.Contains).OrderBy(p => p, StringComparer.Ordinal))
        {
            SafeRelativePath rel = SafeRelativePath.Parse(shared).Value;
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
                findings.Add(ContractDiffWireFormat.CreateEntry(
                    ContractDiffFamily.Migrations,
                    ContractDiffSeverity.Warning,
                    "migration-modified",
                    Path.GetFileNameWithoutExtension(shared),
                    $"Modified existing EF Core migration '{shared}'.",
                    path: shared));
            }
        }

        return OperationResult.Ok();
    }

    private static IReadOnlyList<string> ResolveSearchRoots(ContractDiffRequest request)
    {
        List<string> roots = [];
        if (request.DifferConfig.Root is { } root)
        {
            roots.Add(root.Value);
        }

        roots.AddRange(request.DifferConfig.Paths.Select(p => p.Value));
        return roots.Distinct(StringComparer.Ordinal).ToList();
    }

    internal static bool IsMigrationSourceFile(SafeRelativePath path)
    {
        string fileName = Path.GetFileName(path.Value);
        if (fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("ModelSnapshot.cs", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return MigrationFileNameRegex().IsMatch(fileName);
    }

    [GeneratedRegex(@"\A[0-9]{14}_[A-Za-z0-9_]+\.cs\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex MigrationFileNameRegex();
}
