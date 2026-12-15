namespace Release.Core.Models;

public sealed record ScopeRegistry(
    int SchemaVersion,
    IReadOnlyList<string> PublicScopes,
    IReadOnlyList<string> EngineeringScopes);
