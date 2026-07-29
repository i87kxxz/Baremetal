namespace Baremetal.Shared.Media;

public interface IHttpMediaClient
{
    Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken cancellationToken);
}

internal sealed class HttpMediaClient : IHttpMediaClient
{
    private readonly HttpClient _client;

    public HttpMediaClient(HttpClient? client = null)
    {
        _client = client ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
    }

    public Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken cancellationToken) =>
        _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
}
