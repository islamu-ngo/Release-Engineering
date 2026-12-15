using System.Globalization;
using System.Text.RegularExpressions;
using Release.Core.Diagnostics;

namespace Release.Core.Values;

public readonly partial record struct SemVerVersion : IComparable<SemVerVersion>
{
    private const int RegexTimeoutMs = 100;

    private SemVerVersion(int major, int minor, int patch, string? preRelease, string? buildMetadata, string value)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease;
        BuildMetadata = buildMetadata;
        Value = value;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    public string? PreRelease { get; }

    public string? BuildMetadata { get; }

    public string Value { get; }

    public bool IsPreRelease => !string.IsNullOrEmpty(PreRelease);

    public string TagName => $"v{Value}";

    public string ReleaseLine => $"{Major}.{Minor}.x";

    public string Channel =>
        string.IsNullOrEmpty(PreRelease)
            ? "stable"
            : PreRelease.Split('.')[0];

    public static OperationResult<SemVerVersion> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return OperationResult.Fail<SemVerVersion>("semver_invalid", "Version must be a non-empty SemVer 2.0 string.");
        }

        Match match = SemVerRegex().Match(raw);
        if (!match.Success)
        {
            return OperationResult.Fail<SemVerVersion>("semver_invalid", $"Value '{raw}' is not a valid SemVer 2.0 version.");
        }

        if (!int.TryParse(match.Groups["major"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(match.Groups["minor"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(match.Groups["patch"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            return OperationResult.Fail<SemVerVersion>("semver_invalid", $"Version numeric components overflow 32-bit integer bounds: '{raw}'.");
        }

        string? preRelease = match.Groups["prerelease"].Success ? match.Groups["prerelease"].Value : null;
        string? build = match.Groups["build"].Success ? match.Groups["build"].Value : null;

        return OperationResult.Ok<SemVerVersion>(new SemVerVersion(major, minor, patch, preRelease, build, raw));
    }

    public static OperationResult<SemVerVersion> ParseTag(string? raw, string prefix = "v")
    {
        if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(prefix))
        {
            return OperationResult.Fail<SemVerVersion>("tag_invalid", "Release tag and prefix must be non-empty.");
        }

        if (!raw.StartsWith(prefix, StringComparison.Ordinal))
        {
            return OperationResult.Fail<SemVerVersion>("tag_invalid", $"Release tag '{raw}' must start with '{prefix}'.");
        }

        OperationResult<SemVerVersion> parsed = Parse(raw[prefix.Length..]);
        if (!parsed.IsSuccess)
        {
            return OperationResult.Fail<SemVerVersion>("tag_invalid", $"Release tag '{raw}' is not a valid SemVer tag: {parsed.Message}");
        }

        return parsed;
    }

    public int CompareTo(SemVerVersion other)
    {
        int cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        bool leftPre = IsPreRelease;
        bool rightPre = other.IsPreRelease;
        if (!leftPre && !rightPre)
        {
            return 0;
        }

        if (!leftPre)
        {
            return 1;
        }

        if (!rightPre)
        {
            return -1;
        }

        return ComparePreReleaseIdentifiers(PreRelease!, other.PreRelease!);
    }

    public static bool operator <(SemVerVersion left, SemVerVersion right) => left.CompareTo(right) < 0;

    public static bool operator <=(SemVerVersion left, SemVerVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >(SemVerVersion left, SemVerVersion right) => left.CompareTo(right) > 0;

    public static bool operator >=(SemVerVersion left, SemVerVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => Value ?? string.Empty;

    private static int ComparePreReleaseIdentifiers(string left, string right)
    {
        ReadOnlySpan<char> leftText = left;
        ReadOnlySpan<char> rightText = right;
        var leftParts = leftText.Split('.');
        var rightParts = rightText.Split('.');
        while (leftParts.MoveNext())
        {
            if (!rightParts.MoveNext())
            {
                return 1;
            }

            var leftPart = leftText[leftParts.Current];
            var rightPart = rightText[rightParts.Current];
            if (leftPart.SequenceEqual(rightPart))
            {
                continue;
            }

            bool leftNumeric = IsNumericIdentifier(leftPart);
            bool rightNumeric = IsNumericIdentifier(rightPart);
            if (leftNumeric != rightNumeric)
            {
                return leftNumeric ? -1 : 1;
            }

            return leftNumeric && leftPart.Length != rightPart.Length
                ? leftPart.Length.CompareTo(rightPart.Length)
                : leftPart.SequenceCompareTo(rightPart);
        }

        return rightParts.MoveNext() ? -1 : 0;
    }

    private static bool IsNumericIdentifier(ReadOnlySpan<char> identifier)
    {
        foreach (char character in identifier)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(
        @"\A(?<major>0|[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)\.(?<patch>0|[1-9][0-9]*)(?:-(?<prerelease>(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*))*))?(?:\+(?<build>[0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?\z",
        RegexOptions.CultureInvariant,
        RegexTimeoutMs)]
    private static partial Regex SemVerRegex();
}
