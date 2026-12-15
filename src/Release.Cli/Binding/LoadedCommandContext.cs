namespace Release.Cli.Binding;

internal sealed record LoadedCommandContext(string RepositoryRoot, ReleaseConfig Config);
