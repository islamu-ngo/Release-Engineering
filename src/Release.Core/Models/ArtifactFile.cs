using Release.Core.Values;

namespace Release.Core.Models;

public sealed class ArtifactFile
{
    internal ArtifactFile(string fileName, Sha256Digest digest, long sizeBytes)
    {
        FileName = fileName;
        Digest = digest;
        SizeBytes = sizeBytes;
    }

    public string FileName { get; }
    public Sha256Digest Digest { get; }
    public long SizeBytes { get; }
}
