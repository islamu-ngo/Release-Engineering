namespace Release.Core.Models;

public sealed record DeliverablesConfig(
    IReadOnlyList<string> Images,
    IReadOnlyList<PackageDeliverableConfig> Packages);
