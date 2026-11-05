using System.Net;
using System.Text;

namespace Search.Tests.Infrastructure;

/// <summary>Catalog REST istemcisinin istek şeklini doğrulamak için sabit yanıtlı handler.</summary>
public sealed class RecordingHttpHandler(string responseJson) : HttpMessageHandler
{
    public HttpRequestMessage? Request { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Request = request;
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
        };

        return Task.FromResult(response);
    }
}

public sealed class FixedHttpClientFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}
