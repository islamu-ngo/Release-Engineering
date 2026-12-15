namespace Release.Application.Outputs;

public sealed record RenderedPublication(ReadOnlyMemory<byte> Context, string Notes);
