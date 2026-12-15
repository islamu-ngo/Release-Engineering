namespace Release.Cli.Tests.Architecture;

internal static class AsyncReferenceFixture
{
    public static async Task<int> CountAsync()
    {
        await Task.Yield();
        return Array.Empty<CliApplication>().Length;
    }
}
