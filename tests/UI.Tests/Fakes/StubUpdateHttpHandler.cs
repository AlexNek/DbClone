using System.Net.Http;

namespace UI.Tests.Fakes;

internal sealed class StubUpdateHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    internal List<string> RequestedUrls { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestedUrls.Add(request.RequestUri!.AbsoluteUri);
        return Task.FromResult(respond(request));
    }
}
