using Release.Cli.Policy.Models;

namespace Release.Cli.Policy;

internal static class BaselineStatusFormat
{
    public static string ToWireValue(BaselineStatus status) =>
        status switch
        {
            BaselineStatus.InitialRelease => "initial-release",
            BaselineStatus.TagAnchored => "tag-anchored",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported baseline status."),
        };
}
