using Release.Cli.Abstractions;

namespace Release.Cli.Tests.Infrastructure;

internal sealed class BufferedCommandOutput : ICommandOutput, IDisposable
{
    private readonly StringWriter _outWriter = new();
    private readonly StringWriter _errWriter = new();

    public TextWriter StandardOut => _outWriter;

    public TextWriter StandardError => _errWriter;

    public string OutText => _outWriter.ToString();

    public string ErrorText => _errWriter.ToString();

    public void WriteLine(string message) => _outWriter.WriteLine(message);

    public void WriteErrorLine(string message) => _errWriter.WriteLine(message);

    public void Dispose()
    {
        _outWriter.Dispose();
        _errWriter.Dispose();
    }
}
