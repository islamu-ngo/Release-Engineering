using Release.Core.Values;

namespace Release.Core.Models;

public sealed record ContractDifferConfig(
    string Kind,
    IReadOnlyList<SafeRelativePath> Paths,
    SafeRelativePath? Root = null);
