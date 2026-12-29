using Release.Core.Diagnostics;
using Release.Core.Values;

namespace Release.Core.Models;

public sealed class ContractDifferConfig
{
    private ContractDifferConfig(DifferKind kind, ContractDiffFamily family, SafeRelativePath[] paths, SafeRelativePath? root)
    {
        Kind = kind;
        Family = family;
        Paths = Array.AsReadOnly(paths);
        Root = root;
    }

    public DifferKind Kind { get; }
    public ContractDiffFamily Family { get; }
    public IReadOnlyList<SafeRelativePath> Paths { get; }
    public SafeRelativePath? Root { get; }

    public static OperationResult<ContractDifferConfig> Create(
        DifferKind kind, IReadOnlyList<SafeRelativePath>? paths = null, SafeRelativePath? root = null)
    {
        SafeRelativePath[] snapshot = paths?.ToArray() ?? [];
        if (root.HasValue == (paths is not null)
            || (root is { } directory && string.IsNullOrWhiteSpace(directory.Value))
            || (paths is not null && snapshot.Length == 0)
            || snapshot.Any(path => string.IsNullOrWhiteSpace(path.Value))
            || snapshot.Distinct().Count() != snapshot.Length)
        {
            return OperationResult.Fail<ContractDifferConfig>(DiagnosticCodes.ConfigDifferInvalid,
                "Specify one nonempty root or a nonempty list of distinct paths.");
        }

        ContractDiffFamily? family = kind switch
        {
            DifferKind.Configuration when root is null => ContractDiffFamily.Configuration,
            DifferKind.OasDiff when root is null => ContractDiffFamily.OpenApi,
            DifferKind.EfMigrations => ContractDiffFamily.Migrations,
            DifferKind.JsonSchemas => ContractDiffFamily.JsonSchemas,
            DifferKind.DefinitionStore when root.HasValue => ContractDiffFamily.DefinitionStore,
            _ => null,
        };
        return family is { } selected
            ? OperationResult.Ok(new ContractDifferConfig(kind, selected, snapshot, root))
            : OperationResult.Fail<ContractDifferConfig>(DiagnosticCodes.ConfigDifferInvalid,
                "The selected target form is not supported by this differ kind.");
    }
}
