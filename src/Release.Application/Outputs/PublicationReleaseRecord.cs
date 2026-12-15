namespace Release.Application.Outputs;

public sealed record PublicationReleaseRecord(
    string Version,
    string TagName,
    string CommitOid,
    string Sha256SumsDigest,
    string NotesRelativePath);
