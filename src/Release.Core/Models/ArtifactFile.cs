using Release.Core.Values;

namespace Release.Core.Models;

public sealed record ArtifactFile(string FileName, bool IsSbom, Sha256Digest Digest, long SizeBytes);
