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
        if (reference is not null && declaredDigest is not null && Canonical().IsMatch(reference)
            && reference.AsSpan(reference.IndexOf('@') + 1).SequenceEqual(declaredDigest))
        {
            return OperationResult.Ok(new ImmutableImageReference(reference, reference[..reference.IndexOf('/')]));
        }

        return OperationResult.Fail<ImmutableImageReference>(DiagnosticCodes.ImageManifestInvalid,
            "Use a lowercase registry/repository reference pinned to the declared SHA-256 digest.");
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9.-]*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)+@sha256:[0-9a-f]{64}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, 100)]
    private static partial Regex Canonical();
}
