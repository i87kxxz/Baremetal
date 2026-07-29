using System.Net;
using System.Net.Http.Headers;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;

namespace Baremetal.Shared.Tests;

public class MicrosoftEvaluationMediaProviderTests
{
    private static readonly MediaSelection EnglishSelection = new(
        "windows-11-enterprise-evaluation",
        "25h2",
        MediaArchitecture.X64,
        "en-us");

    [Fact]
    public async Task Catalog_AdvertisesEvaluationLimitAndPublishedLanguages()
    {
        var provider = new MicrosoftEvaluationMediaProvider(new FakeHttp());

        var catalog = await provider.GetCatalogAsync();

        var product = Assert.Single(catalog.Products);
        Assert.Contains("Evaluation", product.DisplayName, StringComparison.Ordinal);
        var release = Assert.Single(product.Releases);
        Assert.Contains("90-day", release.DisplayName, StringComparison.Ordinal);
        Assert.Equal(11, Assert.Single(release.Architectures).Languages.Count);
        Assert.True(provider.SupportsAutomatedAcquisition);
        Assert.Contains("time-limited", provider.AcquisitionLimitation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Resolve_FollowsOnlyAllowedHttpsHosts_AndReturnsSha256()
    {
        var http = new FakeHttp(
            Redirect("https://software-static.download.prss.microsoft.com/path/windows.iso"),
            Ok());
        var provider = new MicrosoftEvaluationMediaProvider(http);

        var descriptor = await provider.ResolveAsync(EnglishSelection);

        Assert.Equal(Uri.UriSchemeHttps, descriptor.DownloadUri.Scheme);
        Assert.Equal("software-static.download.prss.microsoft.com", descriptor.SourceHost);
        Assert.Equal(MediaHashAlgorithm.Sha256, descriptor.ExpectedHashAlgorithm);
        Assert.Equal(64, descriptor.ExpectedHash!.Length);
        Assert.Equal(2, http.CallCount);
    }

    [Fact]
    public async Task Resolve_RejectsRedirectOutsideExplicitAllowlist()
    {
        var provider = new MicrosoftEvaluationMediaProvider(
            new FakeHttp(Redirect("https://evil.example/windows.iso")));

        var ex = await Assert.ThrowsAsync<MediaProviderException>(() => provider.ResolveAsync(EnglishSelection));

        Assert.Contains("rejected", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Composite_RoutesSecureEvaluationSelection()
    {
        var evaluation = new MicrosoftEvaluationMediaProvider(new FakeHttp(
            Redirect("https://software-static.download.prss.microsoft.com/path/windows.iso"),
            Ok()));
        var composite = new CompositeMediaProvider([evaluation, new EmptyProvider()]);

        var descriptor = await composite.ResolveAsync(EnglishSelection);

        Assert.Equal(MediaHashAlgorithm.Sha256, descriptor.ExpectedHashAlgorithm);
    }

    [Fact]
    public async Task Live_ResolveEvaluationMedia_ReturnsValidatedHttpsDescriptor_WhenEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("BAREMETAL_LIVE_MEDIA_SMOKE"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var descriptor = await new MicrosoftEvaluationMediaProvider().ResolveAsync(EnglishSelection);

        Assert.Equal(Uri.UriSchemeHttps, descriptor.DownloadUri.Scheme);
        Assert.Equal("software-static.download.prss.microsoft.com", descriptor.SourceHost);
        Assert.EndsWith(".iso", descriptor.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(MediaHashAlgorithm.Sha256, descriptor.ExpectedHashAlgorithm);
        Assert.Equal(
            "A61ADEAB895EF5A4DB436E0A7011C92A2FF17BB0357F58B13BBC4062E535E7B9",
            descriptor.ExpectedHash);
    }

    [Fact]
    public async Task Live_CdnRangeRead_UsesStrictHttps_WhenEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("BAREMETAL_LIVE_MEDIA_SMOKE"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var descriptor = await new MicrosoftEvaluationMediaProvider().ResolveAsync(EnglishSelection);
        using var request = new HttpRequestMessage(HttpMethod.Get, descriptor.DownloadUri);
        request.Headers.Range = new RangeHeaderValue(0, 1024 * 1024 - 1);
        using var response = await new HttpMediaDownloadClient().SendAsync(request, CancellationToken.None);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(1024 * 1024, bytes.Length);
    }

    [Fact]
    public async Task Live_EndToEndSecureAcquisition_DiscoversEditions_WhenEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("BAREMETAL_LIVE_MEDIA_E2E"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "baremetal-secure-media-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var provider = new MicrosoftEvaluationMediaProvider();
            var inspector = new ImageInspector();
            var transfer = new MediaTransferService(
                provider,
                inspector,
                log: message => Console.WriteLine(message));

            var result = await transfer.DownloadAsync(new MediaDownloadRequest
            {
                Selection = EnglishSelection,
                DestinationDirectory = root,
            });

            Assert.True(result.Succeeded, result.Error);
            Assert.NotNull(result.OutputPath);
            Assert.Equal("software-static.download.prss.microsoft.com", result.FinalHost);

            var inspection = inspector.Inspect(result.OutputPath!);
            Assert.True(inspection.Succeeded, inspection.Error);
            Assert.NotNull(inspection.Source);
            Assert.NotEmpty(inspection.Source!.Editions);
            Console.WriteLine(
                $"Secure media smoke discovered {inspection.Source.Editions.Count} edition(s).");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
        response.Headers.Location = new Uri(location);
        return response;
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK);

    private sealed class FakeHttp(params HttpResponseMessage[] responses) : IHttpMediaClient
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public int CallCount { get; private set; }

        public Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(_responses.Dequeue());
        }
    }

    private sealed class EmptyProvider : IMediaProvider
    {
        public string Name => "empty";
        public Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(MediaCatalog.Empty);
        public Task<MediaDescriptor> ResolveAsync(
            MediaSelection selection,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
