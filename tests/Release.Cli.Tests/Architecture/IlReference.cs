namespace Release.Cli.Tests.Architecture;

internal sealed record IlReference(
    string SourceNamespace,
    string SourceFullTypeName,
    string SourceMethodName,
    string TargetTypeFullName,
    string TargetMemberName);
