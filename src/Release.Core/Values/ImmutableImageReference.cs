using System.Buffers;
using Release.Core.Diagnostics;

namespace Release.Core.Values;

public readonly record struct ImmutableImageReference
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
            int slash = reference.IndexOf('/');
            if (slash > 0 && separator > slash && reference.AsSpan(separator + 1).SequenceEqual(declaredDigest)
                && IsRegistry(reference.AsSpan(0, slash)) && IsRepository(reference.AsSpan(slash + 1, separator - slash - 1)))
            {
                return OperationResult.Ok(new ImmutableImageReference(reference, reference[..slash]));
            }
        }

        return OperationResult.Fail<ImmutableImageReference>(DiagnosticCodes.ImageManifestInvalid,
            "Use a lowercase registry/repository reference pinned to the declared SHA-256 digest.");
    }

    private const string NameCharacters = "abcdefghijklmnopqrstuvwxyz0123456789";

    private static readonly SearchValues<char> NameAlphabet = SearchValues.Create(NameCharacters);

    private static bool IsRegistry(ReadOnlySpan<char> registry) =>
        NameCharacters.Contains(registry[0]) && !registry.ContainsAnyExcept(NameCharacters + ".-");

    // A component starts and ends with a lowercase alphanumeric run. Between
    // runs the signer permits a dot, one or two underscores, or a run of dashes.
    private static bool IsRepository(ReadOnlySpan<char> name)
    {
        while (!name.IsEmpty)
        {
            int end = name.IndexOfAnyExcept(NameAlphabet);
            if (end < 0)
            {
                return true;
            }

            if (end == 0)
            {
                return false;
            }

            name = name[end..];
            switch (name[0])
            {
                case '/':
                case '.':
                    name = name[1..];
                    break;
                case '_':
                    name = name.Length > 1 && name[1] == '_' ? name[2..] : name[1..];
                    break;
                case '-':
                    name = name.TrimStart('-');
                    break;
                default:
                    return false;
            }
        }

        return false;
    }
}
