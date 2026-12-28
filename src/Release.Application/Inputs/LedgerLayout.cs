namespace Release.Application.Inputs;

// The resolving adapter retains the destination snapshots. Application only needs
// the selected source of evidence and the repository-relative root used in links.
public abstract class LedgerLayout
{
    protected LedgerLayout(string? verificationRoot, SafeRelativePath publicArchiveRoot)
    {
        VerificationRoot = verificationRoot;
        PublicArchiveRoot = publicArchiveRoot;
    }

    public string? VerificationRoot { get; }
    public SafeRelativePath PublicArchiveRoot { get; }
}
