using Release.Cli.Tests.Actions;

namespace Release.Cli.Tests.Conformance;

public sealed class HistoryRun : IDisposable
{
    private readonly Lazy<ActionWorkspace> _publisher = new();
    private readonly Dictionary<string, string> _rows = new(StringComparer.Ordinal);
    private PreflightBinary? _binary;

    internal async Task<PreflightBinary> ProducerAsync() =>
        _binary ??= await PreflightBinary.PublishAsync(_publisher.Value);

    internal async Task RecordAsync(string id, string measurement, string? pending)
    {
        if (!_rows.TryAdd(id, measurement))
        {
            throw new InvalidDataException("Duplicate release history observation.");
        }

        string[] required = ["ContainerPlatform/0.1.0", "ContainerPlatform/0.1.1", "HybridApplication/0.1.0",
            "HybridApplication/0.1.1", "ToolDistribution/0.1.0", "ToolDistribution/0.1.1"];
        if (pending is null || _rows.Count < required.Length)
        {
            return;
        }

        if (!_rows.Keys.Order(StringComparer.Ordinal).SequenceEqual(required))
        {
            throw new InvalidDataException("Incomplete release history.");
        }

        await using var stream = new FileStream(pending, FileMode.CreateNew);
        await using StreamWriter writer = new(stream, leaveOpen: true);
        foreach (string key in required)
        {
            await writer.WriteLineAsync(_rows[key]);
        }
    }

    public void Dispose()
    {
        if (_publisher.IsValueCreated)
        {
            _publisher.Value.Dispose();
        }
    }
}
