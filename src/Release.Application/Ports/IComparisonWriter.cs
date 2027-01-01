namespace Release.Application.Ports;

/// <summary>Writes the result of a contract comparison to its requested destination.</summary>
public interface IComparisonWriter
{
    Task<OperationResult> WriteAsync(string path, ContractDiffDocument comparison, CancellationToken cancellationToken);
}
