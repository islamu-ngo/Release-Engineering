namespace Release.Application.Ports;

public interface IProcessOutput
{
    bool Append(ReadOnlySpan<byte> bytes);
}
