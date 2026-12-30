namespace Release.Build.Operations;

internal sealed class LedgerRequest
{
    private LedgerRequest() { }

    public string Baseline { get; private init; } = string.Empty;
    public string Candidate { get; private init; } = string.Empty;
    public string Version { get; private init; } = string.Empty;
    public string Commit { get; private init; } = string.Empty;
    public string Cli { get; private init; } = string.Empty;
    public string HistorySigners { get; private init; } = string.Empty;
    public string CurrentSigners { get; private init; } = string.Empty;
    public bool Bootstrap { get; private init; }

    public static LedgerRequest? Parse(ReadOnlySpan<string> options)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        bool bootstrap = false;
        while (!options.IsEmpty)
        {
            if (options[0] == "--bootstrap" && !bootstrap)
            {
                bootstrap = true;
                options = options[1..];
                continue;
            }

            if (options.Length < 2 || string.IsNullOrWhiteSpace(options[1])
                || options[1].StartsWith("--", StringComparison.Ordinal)
                || !values.TryAdd(options[0], options[1]))
            {
                return null;
            }

            options = options[2..];
        }

        if (!values.Remove("--baseline", out string? baseline)
            || !values.Remove("--candidate", out string? candidate)
            || !values.Remove("--version", out string? version)
            || !values.Remove("--commit", out string? commit)
            || !values.Remove("--cli", out string? cli)
            || !values.Remove("--history-signers", out string? history)
            || !values.Remove("--current-signers", out string? current)
            || values.Count != 0)
        {
            return null;
        }

        return new LedgerRequest
        {
            Baseline = baseline,
            Candidate = candidate,
            Version = version,
            Commit = commit,
            Cli = cli,
            HistorySigners = history,
            CurrentSigners = current,
            Bootstrap = bootstrap,
        };
    }
}
