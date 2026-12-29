namespace Release.Application.Strategies;

public sealed class EfMigrationContractDiffer(IGitObjectReader gitObjectReader) : IContractDiffer
{
    public DifferKind Kind => DifferKind.EfMigrations;

    public async Task<OperationResult<IReadOnlyList<ContractDiffEntry>>> DiffAsync(
        ContractDiffRequest request, CancellationToken cancellationToken = default)
    {
        if (request.BaseCommitOid is not { } baseline || request.Targets is not MigrationSelection migrations)
        {
            return OperationResult.Fail<IReadOnlyList<ContractDiffEntry>>(DiagnosticCodes.ContractDiffFailed,
                "Migration comparison requires a baseline and selected migration sources.");
        }

        List<ContractDiffEntry> findings = [];
        foreach (var entry in migrations.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = entry.Path;
            string target = Path.GetFileNameWithoutExtension(path);
            if (entry.Before is null)
            {
                findings.Add(ContractDiffEntry.Create(ContractDiffFamily.Migrations, ContractDiffSeverity.Info,
                    "migration-added", target, $"Added EF Core migration '{path}'.", path: path));
            }
            else if (entry.After is null)
            {
                findings.Add(ContractDiffEntry.Create(ContractDiffFamily.Migrations, ContractDiffSeverity.Breaking,
                    "migration-removed", target, $"Removed EF Core migration '{path}'.", path: path));
            }
            else if (!entry.Before.HasSameContent(entry.After))
            {
                var previous = await gitObjectReader.ReadBlobTextAsync(
                    request.RepositoryRoot, baseline, entry.Before.Path, cancellationToken);
                if (!previous.IsSuccess)
                {
                    return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(previous);
                }

                var current = await gitObjectReader.ReadBlobTextAsync(
                    request.RepositoryRoot, request.HeadCommitOid, entry.After.Path, cancellationToken);
                if (!current.IsSuccess)
                {
                    return OperationResult.FailFrom<IReadOnlyList<ContractDiffEntry>>(current);
                }

                if (!string.Equals(previous.Value, current.Value, StringComparison.Ordinal))
                {
                    findings.Add(ContractDiffEntry.Create(ContractDiffFamily.Migrations, ContractDiffSeverity.Warning,
                        "migration-modified", target, $"Modified existing EF Core migration '{path}'.", path: path));
                }
            }
        }

        return OperationResult.Ok<IReadOnlyList<ContractDiffEntry>>(findings);
    }
}
