using System.Text;

namespace Release.Infrastructure.FileSystem;

internal static class ChecksumList
{
    private const string Separator = "  ";

    internal static string Format(IReadOnlyList<SealedArtifactEntry> artifacts, Sha256Digest manifestDigest)
    {
        var lines = artifacts.Select(a => (a.FileName, Digest: a.Sha256))
            .Append((FileName: ArtifactInventory.ArtifactManifestFileName, Digest: manifestDigest.Value))
            .OrderBy(pair => pair.FileName, StringComparer.Ordinal);

        StringBuilder text = new();
        foreach (var (fileName, digest) in lines)
        {
            text.Append(digest).Append(Separator).Append(fileName).Append('\n');
        }

        return text.ToString();
    }

    internal static OperationResult<Dictionary<string, Sha256Digest>> Parse(string content)
    {
        if (!content.EndsWith('\n') || content.Contains('\r', StringComparison.Ordinal))
        {
            return Invalid();
        }

        Dictionary<string, Sha256Digest> entries = new(StringComparer.Ordinal);
        string? previous = null;
        // Consume each LF explicitly. Empty lines and a missing final LF are not interchangeable.
        for (int start = 0; start < content.Length;)
        {
            int end = content.IndexOf('\n', start);
            string line = content[start..end];
            if (line.IndexOf(Separator, StringComparison.Ordinal) != 64)
            {
                return Invalid();
            }

            var digest = Sha256Digest.Parse(line[..64]);
            string name = line[(64 + Separator.Length)..];
            if (!digest.IsSuccess || !ArtifactName.IsPortable(name) || string.CompareOrdinal(previous, name) >= 0)
            {
                return Invalid();
            }

            entries.Add(name, digest.Value);
            previous = name;
            start = end + 1;
        }

        return OperationResult.Ok(entries);
    }

    private static OperationResult<Dictionary<string, Sha256Digest>> Invalid() =>
        OperationResult.Fail<Dictionary<string, Sha256Digest>>(DiagnosticCodes.ArtifactDigestMismatch, "Noncanonical SHA256SUMS.");
}
