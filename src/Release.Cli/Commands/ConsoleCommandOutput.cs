using Release.Cli.Abstractions;

namespace Release.Cli.Commands;

internal sealed class ConsoleCommandOutput(TextWriter? standardOut = null, TextWriter? standardError = null) : ICommandOutput
{
    public TextWriter StandardOut { get; } = standardOut ?? Console.Out;

    public TextWriter StandardError { get; } = standardError ?? Console.Error;

    public void WriteLine(string message) => StandardOut.WriteLine(message);

    public void WriteErrorLine(string message) => StandardError.WriteLine(message);
}
