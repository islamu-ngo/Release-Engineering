namespace Release.Application.Inputs;

public sealed class PreparationDestination
{
    private PreparationDestination(string? directory) => RetainedDirectory = directory;

    public string? RetainedDirectory { get; }

    public static OperationResult<PreparationDestination> Create(bool dryRun, string? outputDirectory)
    {
        if (dryRun ? outputDirectory is not null : string.IsNullOrWhiteSpace(outputDirectory))
        {
            return OperationResult.Fail<PreparationDestination>(DiagnosticCodes.ConfigPathInvalid,
                "Choose exactly one: --dry-run or --output-dir with a nonempty directory.", FailureKind.Usage);
        }

        return OperationResult.Ok(new PreparationDestination(outputDirectory));
    }
}
