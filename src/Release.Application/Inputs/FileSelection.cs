namespace Release.Application.Inputs;

public sealed class FileSelection : ComparisonTargets
{
    internal FileSelection(IReadOnlyList<SafeRelativePath> paths, SafeRelativePath? root, int count) : base(count)
    {
        Paths = paths;
        Root = root;
    }

    public IReadOnlyList<SafeRelativePath> Paths { get; }
    public SafeRelativePath? Root { get; }
}
