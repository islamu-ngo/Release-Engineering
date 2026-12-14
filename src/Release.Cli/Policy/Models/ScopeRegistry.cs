namespace Release.Cli.Policy.Models;

internal sealed record ScopeRegistry(
    int SchemaVersion,
    IReadOnlyList<string> PublicScopes,
    IReadOnlyList<string> EngineeringScopes);
