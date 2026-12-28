namespace Release.Cli.Tests.Architecture;

internal sealed record AssemblyInspectionResult(
    string AssemblyName,
    string ModuleName,
    bool HasEntryPoint,
    IReadOnlyList<string> ReferencedAssemblies,
    IReadOnlyList<string> DeclaredTypes,
    IReadOnlyList<IlReference> TypeReferences,
    IReadOnlyList<string> UserStrings,
    IReadOnlyDictionary<string, IReadOnlySet<string>> SourceFileToTopLevelTypes)
{
    internal sealed record Resource(string Name, byte[]? Data);
    internal sealed record Literal(string Category, int Token, string Value)
    {
        public override string ToString() => $"{Category} 0x{Token:X8}";
    }

    public IReadOnlyList<Resource> Resources { get; init; } = [];
    public IReadOnlyList<string> Friends { get; init; } = [];
    public IReadOnlyList<Literal> Literals { get; init; } = [];
}
