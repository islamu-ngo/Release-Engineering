using Release.Core.Values;

namespace Release.Cli.Configuration.Models;

internal sealed record ContractDifferConfig(
    string Kind,
    IReadOnlyList<SafeRelativePath> Paths,
    SafeRelativePath? Root = null);
