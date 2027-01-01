using System.Diagnostics.CodeAnalysis;

namespace Release.Build.Operations;

internal static class EvidenceInputs
{
    public static string Required(string key) =>
        Environment.GetEnvironmentVariable(key) is { Length: > 0 } value ? value : throw new InvalidDataException($"Missing {key}.");

    public static string PositiveId(string value) =>
        value.Length is > 0 and <= 20 && value[0] != '0' && value.All(char.IsAsciiDigit)
            ? value : throw new InvalidDataException("Invalid run or artifact identifier.");

    public static bool IsHex([NotNullWhen(true)] string? value, int length) =>
        value?.Length == length && value.All(char.IsAsciiHexDigitLower);

    public static string Hex(string? value, int length = 64) =>
        IsHex(value, length) ? value : throw new InvalidDataException("Invalid release digest or Git identity.");
}
