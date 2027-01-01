namespace Release.Application.Inputs;

public sealed class ContractDiffRequest
{
    internal ContractDiffRequest(PairedTargets targets, string? toolchainCacheDirectory = null, ToolPins? pins = null)
    {
        Targets = targets;
        BaseCommitOid = targets.Baseline ?? throw new ArgumentException("Comparison requires a baseline.", nameof(targets));
        ToolchainCacheDirectory = toolchainCacheDirectory;
        Pins = pins;
    }

    public PairedTargets Targets { get; }
    public string RepositoryRoot => Targets.RepositoryRoot;
    public GitOid BaseCommitOid { get; }
    public GitOid HeadCommitOid => Targets.Head;
    public string? ToolchainCacheDirectory { get; }
    public ToolPins? Pins { get; }
}
