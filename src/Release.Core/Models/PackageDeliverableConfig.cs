namespace Release.Core.Models;

public sealed record PackageDeliverableConfig(
    string Id,
    string Surface,
    string Rid,
    string Format,
    string Sbom,
    string? FilePattern = null);
