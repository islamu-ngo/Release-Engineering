namespace Release.Cli.Trust.Models;

internal sealed record PublicationReleaseRecord(
    string Version,
    string TagName,
    string CommitOid,
    string Sha256SumsDigest,
    string SignerPrincipal,
    string NotesRelativePath);
