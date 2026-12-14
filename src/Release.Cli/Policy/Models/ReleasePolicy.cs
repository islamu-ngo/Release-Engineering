namespace Release.Cli.Policy.Models;

internal sealed record ReleasePolicy(
    int SchemaVersion,
    int MaximumCommitMessageBytes,
    IReadOnlyList<string> ReleaseVisibleTypes,
    IReadOnlyList<string> InternalTypes,
    BreakingSignalsPolicy RequiredBreakingSignals,
    string SkipTrailer,
    string SkipValue,
    string SkipReasonTrailer,
    IReadOnlyList<string> EmbargoKeywords,
    IReadOnlyList<string> RequiredBreakingImpacts);
