namespace Release.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--version", StringComparison.Ordinal))
        {
            string version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0";
            Console.Out.WriteLine(version);
            return 0;
        }

        Console.Error.WriteLine("islamu-release CLI bootstrap: subcommands are wired in Phase 5.");
        return 64;
    }
}
