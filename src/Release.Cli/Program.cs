using Release.Cli.Commands;

namespace Release.Cli;

internal static class Program
{
    public static Task<int> Main(string[] args)
    {
        CliApplication app = CliApplication.CreateDefault();
        return app.RunAsync(args);
    }
}
