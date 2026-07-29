using System.Net;
using System.Text.Json;

namespace Baremetal.Shared.Media;

/// <summary>
/// Microsoft Media Creation Tool products.cab provider. The catalog is undocumented and may change; this
/// implementation is intentionally replaceable through <see cref="IMediaProvider"/>.
/// </summary>
public sealed class MctMediaProvider : IMediaProvider, IMediaProviderCapabilities
{
    private readonly IHttpMediaClient _http;
    private readonly ICatalogPayloadExtractor _extractor;
    private readonly MicrosoftHostPolicy _hostPolicy;
    private readonly MctCatalogOptions _options;

    public MctMediaProvider(
        IHttpMediaClient? http = null,
        ICatalogPayloadExtractor? extractor = null,
        MicrosoftHostPolicy? hostPolicy = null,
        MctCatalogOptions? options = null)
    {
        _http = http ?? new HttpMediaClient();
        _extractor = extractor ?? new MctCatalogPayloadExtractor();
        _hostPolicy = hostPolicy ?? new MicrosoftHostPolicy();
        _options = options ?? new MctCatalogOptions();
        _hostPolicy.RequireAllowed(_options.CatalogUri, "MCT catalog URL");
    }

    public string Name => "MCT catalog (undocumented, discovery-only)";
    public bool SupportsAutomatedAcquisition => false;
    public string? AcquisitionLimitation =>
        "The current catalog advertises HTTP-only ESD URLs; HTTPS-only policy rejects them.";

    public async Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var cached = TryReadCache();
        if (cached is not null && DateTimeOffset.UtcNow - cached.RetrievedUtc <= _options.CacheTtl)
        {
            return BuildCatalog(MctCatalogParser.Parse(cached.Xml));
        }

        try
        {
            var entries = MctCatalogParser.Parse(await FetchXmlAsync(cancellationToken));
            return BuildCatalog(entries);
        }
        catch when (cached is not null)
        {
            // Last-known-good supports browsing offline. ResolveAsync always fetches fresh metadata and never
            // uses cached CDN URLs.
            return BuildCatalog(MctCatalogParser.Parse(cached.Xml));
        }
    }

    public async Task<MediaDescriptor> ResolveAsync(MediaSelection selection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        await Task.CompletedTask;
        throw new MediaProviderException(
            "The MCT catalog is discovery-only because its current media URLs are HTTP-only. " +
            "Select Microsoft Evaluation Center media for secure automated acquisition, or use the browser fallback.");
    }

    private async Task<string> FetchXmlAsync(CancellationToken cancellationToken)
    {
        var final = await FollowRedirectsAsync(_options.CatalogUri, cancellationToken);
        using var response = await _http.GetAsync(final, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new MediaProviderException($"MCT catalog request failed with HTTP {(int)response.StatusCode}.");
        }

        var xml = _extractor.ExtractXml(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        WriteCache(xml);
        return xml;
    }

    private async Task<Uri> FollowRedirectsAsync(Uri initial, CancellationToken cancellationToken)
    {
        var current = initial;
        for (var hop = 0; hop < 6; hop++)
        {
            _hostPolicy.RequireAllowed(current, "MCT redirect");
            using var response = await _http.GetAsync(current, cancellationToken);
            if (!IsRedirect(response.StatusCode))
            {
                return current;
            }

            var location = response.Headers.Location;
            if (location is null)
            {
                throw new MediaProviderException("MCT redirect did not specify a Location header.");
            }

            current = location.IsAbsoluteUri ? location : new Uri(current, location);
        }

        throw new MediaProviderException("MCT redirect limit exceeded.");
    }

    private MediaCache? TryReadCache()
    {
        try
        {
            return File.Exists(_options.CachePath)
                ? JsonSerializer.Deserialize<MediaCache>(File.ReadAllText(_options.CachePath))
                : null;
        }
        catch (Exception) { return null; }
    }

    private void WriteCache(string xml)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_options.CachePath) ?? ".");
            File.WriteAllText(_options.CachePath, JsonSerializer.Serialize(new MediaCache(DateTimeOffset.UtcNow, xml)));
        }
        catch (Exception) { /* cache is an optimization only */ }
    }

    private static MediaCatalog BuildCatalog(IReadOnlyList<MctCatalogEntry> entries) => new(entries
        .GroupBy(e => new { e.ProductId, e.ProductName })
        .Select(product => new MediaProduct(product.Key.ProductId, product.Key.ProductName, product
            .GroupBy(e => new { e.ReleaseId, e.ReleaseName })
            .Select(release => new MediaRelease(release.Key.ReleaseId, release.Key.ReleaseName,
            [new MediaArchitectureOption(MediaArchitecture.X64, release
                .GroupBy(e => new { e.LanguageTag, e.LanguageName })
                .Select(language => new MediaLanguage(language.Key.LanguageTag, language.Key.LanguageName)).ToList())]))
            .ToList()))
        .ToList());

    private static bool IsRedirect(HttpStatusCode status) => status is HttpStatusCode.Moved or HttpStatusCode.Redirect or
        HttpStatusCode.RedirectMethod or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private sealed record MediaCache(DateTimeOffset RetrievedUtc, string Xml);
}
