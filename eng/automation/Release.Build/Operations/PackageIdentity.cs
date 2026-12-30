using System.Globalization;
using System.Text.RegularExpressions;

namespace Release.Build.Operations;

internal static partial class PackageIdentity
{
    private const int MaximumVersionLength = 128;
    private const string Number = @"(?:0|[1-9][0-9]*)";
    private const string Identifier = @"(?:" + Number + @"|[0-9]*[A-Za-z-][0-9A-Za-z-]*)";

    internal static bool IsValidVersion(string version)
    {
        if (version.Length > MaximumVersionLength)
        {
            return false;
        }

        try
        {
            Match match = VersionPattern().Match(version);
            return match.Success && Fits(match.Groups["major"]) && Fits(match.Groups["minor"]) && Fits(match.Groups["patch"]);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        static bool Fits(Group number) =>
            int.TryParse(number.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    [GeneratedRegex(
        @"\A(?<major>" + Number + @")\.(?<minor>" + Number + @")\.(?<patch>" + Number + @")" +
        @"(?:-" + Identifier + @"(?:\." + Identifier + @")*)?\z",
        RegexOptions.CultureInvariant, 100)]
    private static partial Regex VersionPattern();
}
