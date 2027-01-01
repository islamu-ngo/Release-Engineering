namespace Release.Application.Inputs;

internal sealed record ArchiveVerificationRequest(
    string Directory, SemVerVersion Version, string? AllowedSignersOverridePath);
