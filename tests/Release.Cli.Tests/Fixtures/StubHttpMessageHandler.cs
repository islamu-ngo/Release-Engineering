using System.Net;

namespace Release.Cli.Tests.Fixtures;

internal sealed class StubHttpMessageHandler(Func<HttpContent> createContent) : HttpMessageHandler
{
    public StubHttpMessageHandler(byte[] payload)
        : this(() => new ByteArrayContent(payload))
    {
    }

    private int _requests;
    public int Requests => Volatile.Read(ref _requests);
    public Func<CancellationToken, Task>? BeforeResponse { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requests);
        if (BeforeResponse is not null)
        {
            await BeforeResponse(cancellationToken);
        }

        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = createContent(),
        };
        return response;
    }
}
