namespace Baremetal.Shared.Media;

/// <summary>
/// Provider-neutral HTTP transport used by <see cref="MediaTransferService"/>.
/// Source host and redirect validation remain the responsibility of the media provider.
/// </summary>
public interface IMediaDownloadClient
{
    Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}

internal sealed class HttpMediaDownloadClient : IMediaDownloadClient
{
    private readonly HttpClient _client;

    public HttpMediaDownloadClient(HttpClient? client = null)
    {
        _client = client ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
    }

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Microsoft's PRSS CDN currently stalls body reads over negotiated HTTP/2 on some Windows hosts.
        // HTTP/1.1 remains fully TLS-protected and supports the Range/validator semantics used here.
        request.Version = System.Net.HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
        return _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }
}
