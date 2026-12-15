using System.Net;

namespace Release.Cli.Tests.Infrastructure;

internal sealed class StubHttpMessageHandler(Func<HttpContent> createContent) : HttpMessageHandler
{
    public StubHttpMessageHandler(byte[] payload)
        : this(() => new ByteArrayContent(payload))
    {
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = createContent(),
        };
        return Task.FromResult(response);
    }
}
