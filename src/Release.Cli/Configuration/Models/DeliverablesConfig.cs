namespace Release.Cli.Configuration.Models;

internal sealed record DeliverablesConfig(
    IReadOnlyList<string> Images,
    IReadOnlyList<PackageDeliverableConfig> Packages);
