using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Release.Cli.Abstractions;

namespace Release.Cli.Primitives;

internal readonly partial record struct Sha256Digest
{
    private const int RegexTimeoutMs = 100;

    public Sha256Digest(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static OperationResult<Sha256Digest> Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || !Sha256Regex().IsMatch(raw))
        {
            return OperationResult<Sha256Digest>.Fail(
                "sha256_invalid",
                $"SHA-256 digest '{raw ?? "<null>"}' must be exactly 64 lowercase hexadecimal characters.");
        }

        return OperationResult<Sha256Digest>.Ok(new Sha256Digest(raw));
    }

    public static Sha256Digest Compute(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, hash);
        return FromHashBytes(hash);
    }

    public static Sha256Digest FromHashBytes(ReadOnlySpan<byte> hashBytes) =>
        new(Convert.ToHexStringLower(hashBytes));

    public bool FixedTimeEquals(Sha256Digest other)
    {
        if (string.IsNullOrEmpty(Value) || string.IsNullOrEmpty(other.Value))
        {
            return false;
        }

        byte[] left = Encoding.ASCII.GetBytes(Value);
        byte[] right = Encoding.ASCII.GetBytes(other.Value);
        return CryptographicOperations.FixedTimeEquals(left, right);
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex Sha256Regex();
}
