using Release.Core.Values;

namespace Release.Cli.Configuration.Models;

internal sealed record TrustConfig(
    SafeRelativePath AllowedSignersPath,
    OpenSshNamespace ChecksumNamespace);
