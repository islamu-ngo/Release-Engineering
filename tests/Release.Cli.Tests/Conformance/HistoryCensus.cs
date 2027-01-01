namespace Release.Cli.Tests.Conformance;

internal sealed class HistoryCensus(string census) : IDisposable
{
    internal static HistoryCensus Current { get; } = new(Path.Combine(AppContext.BaseDirectory, "conformance-census.txt"));
    internal string Pending { get; } = $"{census}.{Guid.NewGuid():N}.pending";

    internal void Begin(string? level)
    {
        File.Delete(census);
        File.Delete(census + ".pending");
        if (level is not (null or "compact" or "full"))
        {
            throw new InvalidDataException("Expected RELEASE_CONFORMANCE=compact or full.");
        }
    }

    internal async Task FinishAsync(string? level, string[] arguments, int exitCode)
    {
        if (exitCode != 0 || level != "full" || !IsUnfiltered(arguments))
        {
            return;
        }

        if (!File.Exists(Pending))
        {
            throw new InvalidDataException("Incomplete release history.");
        }

        // Check the bytes destined for the reader independently of the run's identity index.
        string[] required = ["ContainerPlatform/0.1.0", "ContainerPlatform/0.1.1", "HybridApplication/0.1.0",
            "HybridApplication/0.1.1", "ToolDistribution/0.1.0", "ToolDistribution/0.1.1"];
        var rows = await File.ReadAllLinesAsync(Pending);
        var identities = rows.Select(row =>
        {
            var fields = row.Split(' ');
            var history = fields.Single(field => field.StartsWith("verified=", StringComparison.Ordinal));
            var mode = fields.Single(field => field.StartsWith("full=", StringComparison.Ordinal));
            return $"{history} {mode}";
        });
        if (!identities.Order(StringComparer.Ordinal).SequenceEqual(
            required.Select(id => $"verified={id} full=True"), StringComparer.Ordinal))
        {
            throw new InvalidDataException("Staged census does not match the full release history.");
        }

        File.Move(Pending, census);
    }

    // Accept only the pinned SDK transport and its optional presentation switches.
    // Reject all other options, including filters that select all three history tests.
    private static bool IsUnfiltered(string[] arguments) => arguments is
        [] or
        ["--no-banner", "--server", "dotnettestcli", "--dotnet-test-pipe", { Length: > 0 }] or
        ["--server", "dotnettestcli", "--dotnet-test-pipe", { Length: > 0 }] or
        ["--results-directory", { Length: > 0 }, "--server", "dotnettestcli", "--dotnet-test-pipe", { Length: > 0 }];

    public void Dispose() => File.Delete(Pending);
}
