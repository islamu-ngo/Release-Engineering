namespace Release.Cli.Tests.Architecture;

internal sealed record AssemblyInspectionResult(
    string AssemblyName,
    IReadOnlyList<string> ReferencedAssemblies,
    IReadOnlyList<string> DeclaredTypes,
    IReadOnlyList<IlReference> TypeReferences,
    IReadOnlyList<string> UserStrings,
    IReadOnlyDictionary<string, IReadOnlySet<string>> SourceFileToTopLevelTypes);
