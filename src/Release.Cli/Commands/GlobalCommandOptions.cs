using System.CommandLine;

namespace Release.Cli.Commands;

internal sealed class GlobalCommandOptions
{
    public GlobalCommandOptions()
    {
        ConfigPath = new Option<string?>("--config")
        {
            Description = "Path to release.config.yaml (defaults to eng/release/release.config.yaml).",
            Recursive = true,
        };

        RepoPath = new Option<string?>("--repo")
        {
            Description = "Path to the target Git repository root (defaults to current working directory).",
            Recursive = true,
        };
    }

    public Option<string?> ConfigPath { get; }

    public Option<string?> RepoPath { get; }
}
