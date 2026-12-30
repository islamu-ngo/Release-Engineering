namespace Release.Core.Models;

public sealed class ValidatedPackage
{
    internal ValidatedPackage(PackageDeliverableConfig declaration, ArtifactFile file, ArtifactFile? predicate)
    {
        Id = declaration.Id;
        Surface = declaration.Surface;
        Rid = declaration.Rid;
        Format = declaration.Format;
        File = file;
        Predicate = predicate;
    }

    public string Id { get; }
    public string Surface { get; }
    public string Rid { get; }
    public string Format { get; }
    public ArtifactFile File { get; }
    public ArtifactFile? Predicate { get; }
}
