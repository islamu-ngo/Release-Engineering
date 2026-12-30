using System.Text.RegularExpressions;
using Release.Core.Diagnostics;

namespace Release.Core.Values;

public readonly partial record struct ImmutableImageReference
{
    private ImmutableImageReference(string value, string registry)
    {
        Value = value;
        Registry = registry;
    }

    public string Value { get; }
    public string Registry { get; }

    public static OperationResult<ImmutableImageReference> Parse(string? reference, string? declaredDigest)
    {
        const string prefix = "sha256:";
        if (reference is not null && declaredDigest is not null && declaredDigest.Length == prefix.Length + 64
            && declaredDigest.StartsWith(prefix, StringComparison.Ordinal)
            && Sha256Digest.Parse(declaredDigest[prefix.Length..]).IsSuccess)
        {
            int separator = reference.IndexOf('@');
            if (separator > 0 && reference.AsSpan(separator + 1).SequenceEqual(declaredDigest)
                && IsRepository(reference.AsSpan(0, separator)))
            {
                return OperationResult.Ok(new ImmutableImageReference(reference, reference[..reference.IndexOf('/')]));
            }
        }

        return OperationResult.Fail<ImmutableImageReference>(DiagnosticCodes.ImageManifestInvalid,
            "Use a lowercase registry/repository reference pinned to the declared SHA-256 digest.");
    }

    private static bool IsRepository(ReadOnlySpan<char> value)
    {
        try
        {
            return Repository().IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9.-]*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)+\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, 100)]
    private static partial Regex Repository();
}
