using Release.Cli.Presentation;

namespace Release.Cli.Presentation;

internal static class ExitCodes
{
    public const int Success = (int)ExitCodeCategory.Success;
    public const int NotConfigured = (int)ExitCodeCategory.NotConfigured;
    public const int Rejected = (int)ExitCodeCategory.Rejected;
    public const int Usage = (int)ExitCodeCategory.Usage;

    public static int FromResult(OperationResult result) => result.IsSuccess
        ? Success
        : result.Failure.Kind switch
        {
            FailureKind.Rejected => Rejected,
            FailureKind.NotConfigured => NotConfigured,
            FailureKind.Usage => Usage,
            _ => throw new InvalidOperationException("Unknown failure kind."),
        };
}
