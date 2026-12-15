using Release.Core.Values;

namespace Release.Core.Models;

public sealed record TrustConfig(
    SafeRelativePath AllowedSignersPath,
    OpenSshNamespace ChecksumNamespace);
