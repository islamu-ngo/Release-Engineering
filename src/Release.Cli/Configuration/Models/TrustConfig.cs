using Release.Cli.Primitives;

namespace Release.Cli.Configuration.Models;

internal sealed record TrustConfig(
    SafeRelativePath AllowedSignersPath,
    OpenSshNamespace ChecksumNamespace);
