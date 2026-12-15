namespace Release.Application.Ports;

public interface IChecksumEvidence
{
    string FilePath { get; }
    string Text { get; }
    Sha256Digest Digest { get; }
    int SizeBytes { get; }
}
