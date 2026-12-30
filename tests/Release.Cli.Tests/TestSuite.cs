using Release.Cli.Tests.Conformance;

namespace Release.Cli.Tests;

internal static class TestSuite
{
    internal static string? Level => Environment.GetEnvironmentVariable("RELEASE_CONFORMANCE");

    public static async Task<int> Main(string[] args)
    {
        using var census = HistoryCensus.Current;
        string? level = Level;
        File.Delete(Path.Combine(AppContext.BaseDirectory, "architecture-census.txt"));
        census.Begin(level);
        int exitCode = await MicrosoftTestingPlatformEntryPoint.Main(args);
        if (OperatingSystem.IsLinux())
        {
            await census.FinishAsync(level, args, exitCode);
        }

        return exitCode;
    }
}
