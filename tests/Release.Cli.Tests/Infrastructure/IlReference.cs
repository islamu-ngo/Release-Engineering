namespace Release.Cli.Tests.Infrastructure;

internal sealed record IlReference(
    string SourceNamespace,
    string SourceFullTypeName,
    string SourceMethodName,
    string TargetTypeFullName,
    string TargetMemberName);
