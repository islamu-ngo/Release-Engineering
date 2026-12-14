using Release.Cli.Primitives;

namespace Release.Cli.Configuration.Models;

internal sealed record ContractDifferConfig(
    string Kind,
    IReadOnlyList<SafeRelativePath> Paths,
    SafeRelativePath? Root = null,
    SafeRelativePath? BaselineArchiveFile = null);
