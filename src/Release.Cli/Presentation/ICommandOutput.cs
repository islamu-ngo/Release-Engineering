namespace Release.Cli.Presentation;

internal interface ICommandOutput
{
    TextWriter StandardOut { get; }

    TextWriter StandardError { get; }

    void WriteLine(string message);

    void WriteErrorLine(string message);
}
