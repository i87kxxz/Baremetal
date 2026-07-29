using System.Net;
using System.Text;
using Baremetal.Shared.Media;

namespace Baremetal.Shared.Tests;

public class MctMediaProviderTests
{
    [Fact]
    public void Parse_CurrentMctLayout_PopulatesProductReleaseAndLanguages()
    {
        var xml = File.ReadAllText(FixturePath("mct-products-current.xml"));

        Assert.True(MctCatalogParser.IsRecognizedCatalog(xml));
        var entries = MctCatalogParser.Parse(xml);

        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.Equal("windows-11", entry.ProductId);
            Assert.Equal("Windows 11", entry.ProductName);
            Assert.Equal("24h2", entry.ReleaseId);
            Assert.Contains("26100.4349", entry.ReleaseName, StringComparison.Ordinal);
            Assert.Contains("CLIENTCONSUMER_RET", entry.FileName, StringComparison.Ordinal);
        });
        Assert.Equal(["ar-sa", "en-us"], entries.Select(entry => entry.LanguageTag).Order().ToArray());
        Assert.DoesNotContain(entries, entry => entry.FileName.Contains("BUSINESS", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(entries, entry => entry.FileName.Contains("A64", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Live_CurrentMctCatalog_PopulatesSelections_WhenEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("BAREMETAL_LIVE_MEDIA_SMOKE"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var cachePath = Path.Combine(Path.GetTempPath(), "baremetal-live-mct-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var provider = new MctMediaProvider(options: new MctCatalogOptions
            {
                CachePath = cachePath,
                CacheTtl = TimeSpan.Zero,
            });

            var catalog = await provider.GetCatalogAsync();
            var product = Assert.Single(catalog.Products);
            Assert.False(string.IsNullOrWhiteSpace(product.DisplayName));
            var release = Assert.Single(product.Releases);
            Assert.False(string.IsNullOrWhiteSpace(release.DisplayName));
            var architecture = Assert.Single(release.Architectures);
            Assert.Equal(MediaArchitecture.X64, architecture.Architecture);
            Assert.NotEmpty(architecture.Languages);
            Assert.All(architecture.Languages, language =>
            {
                Assert.False(string.IsNullOrWhiteSpace(language.Tag));
                Assert.False(string.IsNullOrWhiteSpace(language.DisplayName));
            });
        }
        finally
        {
            try { File.Delete(cachePath); } catch { }
        }
    }

    [Fact]
    public void Parse_MalformedCatalog_FailsClearly()
    {
        var ex = Assert.Throws<MediaProviderException>(() => MctCatalogParser.Parse("<Catalog>"));
        Assert.Contains("malformed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_PathTraversalFilename_IsRejected()
    {
        const string xml = """<Catalog><Product id="p"><Release id="r"><Download url="https://software-download.microsoft.com/file.iso" fileName="../file.iso" language="en-us" architecture="x64" /></Release></Product></Catalog>""";
        var ex = Assert.Throws<MediaProviderException>(() => MctCatalogParser.Parse(xml));
        Assert.Contains("unsafe", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MctResolve_IsExplicitlyDiscoveryOnly()
    {
        var http = new FakeHttp();
        var provider = CreateProvider(http, "");

        var ex = await Assert.ThrowsAsync<MediaProviderException>(() => provider.ResolveAsync(new MediaSelection("p", "r", MediaArchitecture.X64, "en-us")));
        Assert.Contains("discovery-only", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, http.CallCount);
    }

    [Fact]
    public async Task Catalog_CachesChoices()
    {
        var xml = "<Catalog><Product id=\"p\"><Release id=\"r\"><Download url=\"https://software-download.microsoft.com/file.iso\" fileName=\"file.iso\" language=\"en-us\" architecture=\"x64\" /></Release></Product></Catalog>";
        var temp = Path.Combine(Path.GetTempPath(), "mct-cache-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var http = new FakeHttp(Ok(xml), Ok(xml));
            var provider = CreateProvider(http, xml, temp);
            var catalog = await provider.GetCatalogAsync();
            Assert.Single(catalog.Products);
            _ = await provider.GetCatalogAsync();
            Assert.Equal(2, http.CallCount); // catalog redirect probe + catalog bytes; fresh cache avoids a request

        }
        finally { try { File.Delete(temp); } catch { } }
    }

    private static MctMediaProvider CreateProvider(FakeHttp http, string xml, string? cachePath = null) => new(
        http,
        new FakeExtractor(xml),
        options: new MctCatalogOptions { CatalogUri = new Uri("https://go.microsoft.com/fwlink/?LinkId=1"), CachePath = cachePath ?? Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json") });

    private static HttpResponseMessage Ok(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8) };
    private sealed class FakeExtractor(string xml) : ICatalogPayloadExtractor
    {
        public string ExtractXml(byte[] payload) => xml;
    }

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

    private static string FixturePath(string fileName)
    {
        var relative = Path.Combine("tests", "fixtures", "media", fileName);
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            DirectoryInfo? directory = new(start);
            while (directory is not null)
            {
                var candidate = Path.Combine(directory.FullName, relative);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }
        }

        throw new FileNotFoundException($"Could not locate fixture {relative}");
    }
}
