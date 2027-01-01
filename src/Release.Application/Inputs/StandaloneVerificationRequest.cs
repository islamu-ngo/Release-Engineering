namespace Release.Application.Inputs;

public sealed record StandaloneVerificationRequest(
    string Directory, ReleaseIdentity Identity, string? AllowedSignersOverridePath, bool RequireSignature);
