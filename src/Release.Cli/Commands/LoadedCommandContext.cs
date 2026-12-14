using Release.Cli.Configuration.Models;

namespace Release.Cli.Commands;

internal sealed record LoadedCommandContext(string RepositoryRoot, ReleaseConfig Config);
