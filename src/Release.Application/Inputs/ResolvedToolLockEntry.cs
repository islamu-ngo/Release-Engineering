namespace Release.Application.Inputs;

public sealed class ResolvedToolLockEntry
{
    private ResolvedToolLockEntry(
        string toolName, string version, string platform, string executableName, Sha256Digest executableSha256,
        string archiveName, Sha256Digest archiveSha256, Uri sourceUri)
    {
        ToolName = toolName;
        Version = version;
        Platform = platform;
        ExecutableName = executableName;
        ExecutableSha256 = executableSha256;
        ArchiveName = archiveName;
        ArchiveSha256 = archiveSha256;
        SourceUri = sourceUri;
    }

    public string ToolName { get; }
    public string Version { get; }
    public string Platform { get; }
    public string ExecutableName { get; }
    public Sha256Digest ExecutableSha256 { get; }
    public string ArchiveName { get; }
    public Sha256Digest ArchiveSha256 { get; }
    public Uri SourceUri { get; }

    public static OperationResult<ResolvedToolLockEntry> Create(
        string tool, string version, string platform,
        (string Name, string Sha256) executable, (string Name, string Sha256) archive, string source)
    {
        var binaryDigest = Sha256Digest.Parse(executable.Sha256);
        var archiveDigest = Sha256Digest.Parse(archive.Sha256);
        if (!IsComponent(tool) || !IsComponent(version) || !SemVerVersion.Parse(version).IsSuccess
            || !IsComponent(platform) || !IsComponent(executable.Name) || !IsComponent(archive.Name)
            || string.Equals(executable.Name, archive.Name, StringComparison.OrdinalIgnoreCase)
            || !binaryDigest.IsSuccess || !archiveDigest.IsSuccess
            || !Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return OperationResult.Fail<ResolvedToolLockEntry>("toolchain_lock_invalid", "Invalid toolchain pin.");
        }

        return OperationResult.Ok(new ResolvedToolLockEntry(tool, version, platform, executable.Name,
            binaryDigest.Value, archive.Name, archiveDigest.Value, uri));
    }

    private static bool IsComponent(string value) => value is { Length: > 0 and <= 255 }
        && char.IsAsciiLetterOrDigit(value[0]) && !value.EndsWith('.')
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '+' or '-' or '_');
}
