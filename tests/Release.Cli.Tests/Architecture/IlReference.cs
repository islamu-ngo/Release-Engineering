namespace Release.Cli.Tests.Architecture;

internal sealed record IlReference(
    string SourceNamespace,
    string SourceFullTypeName,
    string SourceMethodName,
    string TargetTypeFullName,
    string TargetMemberName,
    ReferenceKind Kind,
    int Token,
    int? Offset)
{
    public override string ToString() => $"{Kind} at 0x{Token:X8} IL={Offset}";
}
