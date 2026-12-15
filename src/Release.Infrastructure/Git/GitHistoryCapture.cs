using System.Buffers;
using System.Text;

namespace Release.Infrastructure.Git;

internal sealed class GitHistoryCapture : IProcessOutput
{
    private const int MaximumRecordBytes = 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);
    private readonly ArrayBufferWriter<byte> _record = new();
    private readonly List<GitCommitRecord> _commits = [];
    private OperationResult? _failure;

    public bool Append(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty && _failure is null)
        {
            int end = bytes.IndexOf((byte)0);
            ReadOnlySpan<byte> chunk = end < 0 ? bytes : bytes[..end];
            if (chunk.Length > MaximumRecordBytes - _record.WrittenCount)
            {
                _failure = OperationResult.Fail(DiagnosticCodes.CommitMessageTooLarge, "Git history record exceeds 1 MiB.");
                break;
            }

            _record.Write(chunk);
            if (end < 0)
            {
                break;
            }

            ParseRecord(_record.WrittenSpan);
            _record.Clear();
            bytes = bytes[(end + 1)..];
        }

        return _failure is null;
    }

    public OperationResult<IReadOnlyList<GitCommitRecord>> Complete(OperationResult<ProcessExecutionResult> process)
    {
        if (_failure is not null)
        {
            return OperationResult.FailFrom<IReadOnlyList<GitCommitRecord>>(_failure);
        }

        if (!process.IsSuccess)
        {
            return OperationResult.FailFrom<IReadOnlyList<GitCommitRecord>>(process);
        }

        if (process.Value!.ExitCode != 0 || _record.WrittenCount != 0)
        {
            return OperationResult.Fail<IReadOnlyList<GitCommitRecord>>(
                DiagnosticCodes.CommitFormatInvalid, "Could not read the complete Git commit range.");
        }

        return OperationResult.Ok<IReadOnlyList<GitCommitRecord>>(_commits);
    }

    private void ParseRecord(ReadOnlySpan<byte> record)
    {
        int separator = record.IndexOf((byte)0x1f);
        if (separator is not (40 or 64))
        {
            _failure = OperationResult.Fail(DiagnosticCodes.CommitFormatInvalid, "Malformed Git history record.");
            return;
        }

        var oid = GitOid.Parse(Encoding.ASCII.GetString(record[..separator]));
        if (!oid.IsSuccess)
        {
            _failure = oid;
            return;
        }

        try
        {
            string message = StrictUtf8.GetString(record[(separator + 1)..]).Trim();
            _commits.Add(new GitCommitRecord(oid.Value, message));
        }
        catch (DecoderFallbackException)
        {
            _failure = OperationResult.Fail(DiagnosticCodes.CommitFormatInvalid, "Git history contains invalid UTF-8.");
        }
    }
}
