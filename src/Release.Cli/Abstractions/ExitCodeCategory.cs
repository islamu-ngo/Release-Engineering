namespace Release.Cli.Abstractions;

internal enum ExitCodeCategory
{
    Success = 0,
    NotConfigured = 1,
    Rejected = 2,
    Usage = 64,
}
