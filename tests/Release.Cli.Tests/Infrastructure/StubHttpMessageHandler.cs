using System.Net;

namespace Release.Cli.Tests.Infrastructure;

internal sealed class StubHttpMessageHandler(byte[] payload) : HttpMessageHandler
{
    private readonly byte[] _payload = payload;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(_payload),
        };
        return Task.FromResult(response);
    }
}
