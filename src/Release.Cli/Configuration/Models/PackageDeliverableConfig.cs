namespace Release.Cli.Configuration.Models;

internal sealed record PackageDeliverableConfig(
    string Id,
    string Surface,
    string Rid,
    string Format,
    string Sbom,
    string? FilePattern = null);
