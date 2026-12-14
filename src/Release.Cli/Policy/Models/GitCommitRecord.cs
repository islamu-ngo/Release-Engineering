using Release.Cli.Primitives;

namespace Release.Cli.Policy.Models;

internal sealed record GitCommitRecord(
    GitOid Oid,
    string RawMessage,
    string? AuthorName = null);
