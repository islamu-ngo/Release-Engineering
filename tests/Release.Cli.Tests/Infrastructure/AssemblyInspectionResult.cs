namespace Release.Cli.Tests.Infrastructure;

internal sealed record AssemblyInspectionResult(
    IReadOnlyList<IlReference> TypeReferences,
    IReadOnlyList<string> UserStrings,
    IReadOnlyDictionary<string, IReadOnlySet<string>> SourceFileToTopLevelTypes);
