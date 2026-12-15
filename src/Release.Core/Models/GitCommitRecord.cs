using Release.Core.Values;

namespace Release.Core.Models;

public sealed record GitCommitRecord(
    GitOid Oid,
    string RawMessage,
    string? AuthorName = null);
