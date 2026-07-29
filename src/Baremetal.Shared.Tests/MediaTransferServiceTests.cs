using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;

namespace Baremetal.Shared.Tests;

public sealed class MediaTransferServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "baremetal-media-transfer-" + Guid.NewGuid().ToString("N"));

    public MediaTransferServiceTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task Download_IgnoredRange_RestartsFromFullResponse()
    {
        var descriptor = Descriptor(expectedSha1: Sha1("abc"), length: 3);
        await WriteResumeAsync(descriptor, "a", "old-tag");
        var http = new FakeDownloadClient(Response(HttpStatusCode.OK, "abc", "new-tag"));

        var result = await Service(descriptor, http).DownloadAsync(Request());

        Assert.True(result.Succeeded, result.Error);
        Assert.Single(http.RequestRanges);
        Assert.Equal("bytes=1-2", http.RequestRanges[0]);
        Assert.Equal("abc", await File.ReadAllTextAsync(result.OutputPath!));
        Assert.False(File.Exists(PartPath(descriptor)));
        Assert.False(File.Exists(MetaPath(descriptor)));
    }

    [Fact]
    public async Task Download_ChangedEtag_NeverPromotesCompletedOutput()
    {
        var descriptor = Descriptor(expectedSha1: Sha1("abc"), length: 3);
        await WriteResumeAsync(descriptor, "a", "old-tag");
        var partial = Response(HttpStatusCode.PartialContent, "bc", "changed-tag");
        partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(1, 2, 3);
        var http = new FakeDownloadClient(partial);

        var result = await Service(descriptor, http).DownloadAsync(Request());

        Assert.Equal(MediaTransferStatus.Failed, result.Status);
        Assert.Equal(new[] { "bytes=1-2" }, http.RequestRanges);
        Assert.False(File.Exists(FinalPath(descriptor)));
        Assert.False(File.Exists(PartPath(descriptor)));
        Assert.False(File.Exists(MetaPath(descriptor)));
    }

    [Fact]
    public async Task Download_HashMismatch_NeverPromotesCompletedOutput()
    {
        var descriptor = Descriptor(expectedSha1: Sha1("expected"), length: 5);
        var result = await Service(descriptor, new FakeDownloadClient(Response(HttpStatusCode.OK, "wrong", "tag"))).DownloadAsync(Request());

        Assert.Equal(MediaTransferStatus.Failed, result.Status);
        Assert.Contains("SHA-1", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(FinalPath(descriptor)));
        Assert.False(File.Exists(PartPath(descriptor)));
        Assert.False(File.Exists(MetaPath(descriptor)));
    }

    [Fact]
    public async Task Download_Sha256Match_VerifiesAndPromotes()
    {
        var descriptor = Descriptor(length: 3) with
        {
            ExpectedHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("abc"))),
            ExpectedHashAlgorithm = MediaHashAlgorithm.Sha256,
        };

        var result = await Service(
            descriptor,
            new FakeDownloadClient(Response(HttpStatusCode.OK, "abc", "tag"))).DownloadAsync(Request());

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("abc", await File.ReadAllTextAsync(result.OutputPath!));
    }

    [Fact]
    public async Task Download_ExpiredUrl_ReResolvesAndRetries()
    {
        var first = Descriptor(uri: "https://cdn.example/expired.esd", expectedSha1: Sha1("abc"), length: 3);
        var second = Descriptor(uri: "https://cdn.example/fresh.esd", expectedSha1: Sha1("abc"), length: 3);
        var provider = new FakeProvider(first, second);
        var result = await new MediaTransferService(
            provider,
            new FakeInspector(),
            new FakeDownloadClient(new HttpResponseMessage(HttpStatusCode.Forbidden), Response(HttpStatusCode.OK, "abc", "tag")))
            .DownloadAsync(Request());

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(2, provider.ResolveCalls);
        Assert.Equal("abc", await File.ReadAllTextAsync(result.OutputPath!));
    }

    [Fact]
    public async Task Download_PathTraversalDescriptor_IsRejectedBeforeTransfer()
    {
        var descriptor = Descriptor(fileName: "..\\outside.esd");
        var http = new FakeDownloadClient();

        var result = await Service(descriptor, http).DownloadAsync(Request());

        Assert.Equal(MediaTransferStatus.Failed, result.Status);
        Assert.Contains("unsafe", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, http.CallCount);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "outside.esd")));
    }

    [Fact]
    public async Task Download_Cancelled_PreservesPartAndSidecarWithoutFinalOutput()
    {
        var descriptor = Descriptor(expectedSha1: Sha1("abcd"), length: 4);
        using var cancelled = new CancellationTokenSource();
        var content = new StreamContent(new CancelOnSecondReadStream(cancelled));
        content.Headers.ContentLength = 4;
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        response.Headers.ETag = new EntityTagHeaderValue("\"tag\"");

        var result = await Service(descriptor, new FakeDownloadClient(response)).DownloadAsync(Request(), cancelled.Token);

        Assert.Equal(MediaTransferStatus.Cancelled, result.Status);
        Assert.True(File.Exists(PartPath(descriptor)));
        Assert.True(File.Exists(MetaPath(descriptor)));
        Assert.False(File.Exists(FinalPath(descriptor)));
    }

    [Fact]
    public async Task Download_ZeroEditionImage_NeverPromotesCompletedOutput()
    {
        var descriptor = Descriptor(expectedSha1: Sha1("abc"), length: 3);
        var result = await new MediaTransferService(
            new FakeProvider(descriptor),
            new FakeInspector(editionCount: 0),
            new FakeDownloadClient(Response(HttpStatusCode.OK, "abc", "tag")))
            .DownloadAsync(Request());

        Assert.Equal(MediaTransferStatus.Failed, result.Status);
        Assert.Contains("no Windows editions", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(FinalPath(descriptor)));
        Assert.False(File.Exists(PartPath(descriptor)));
        Assert.False(File.Exists(MetaPath(descriptor)));
    }

    private MediaTransferService Service(MediaDescriptor descriptor, FakeDownloadClient http) =>
        new(new FakeProvider(descriptor), new FakeInspector(), http);

    private MediaDownloadRequest Request() => new()
    {
        Selection = new MediaSelection("product", "release", MediaArchitecture.X64, "en-us"),
        DestinationDirectory = _root,
    };

    private static MediaDescriptor Descriptor(string? uri = null, string fileName = "install.esd", string? expectedSha1 = null, long? length = null) => new(
        new MediaSelection("product", "release", MediaArchitecture.X64, "en-us"),
        new Uri(uri ?? "https://cdn.example/install.esd"),
        fileName,
        length,
        expectedSha1,
        "cdn.example");

    private async Task WriteResumeAsync(MediaDescriptor descriptor, string content, string etag)
    {
        await File.WriteAllTextAsync(PartPath(descriptor), content);
        var sidecar = new MediaTransferSidecar(
            descriptor.DownloadUri.AbsoluteUri,
            descriptor.ContentLength,
            etag,
            null,
            descriptor.ExpectedSha1,
            descriptor.Selection.Identity);
        await File.WriteAllTextAsync(MetaPath(descriptor), JsonSerializer.Serialize(sidecar));
    }

    private string FinalPath(MediaDescriptor descriptor) => Path.Combine(_root, descriptor.FileName);
    private string PartPath(MediaDescriptor descriptor) => FinalPath(descriptor) + ".part";
    private string MetaPath(MediaDescriptor descriptor) => FinalPath(descriptor) + ".part.meta.json";

    private static HttpResponseMessage Response(HttpStatusCode status, string body, string etag)
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(body)) };
        response.Headers.ETag = new EntityTagHeaderValue($"\"{etag}\"");
        return response;
    }

    private static string Sha1(string value) => Convert.ToHexString(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private sealed class FakeProvider(params MediaDescriptor[] descriptors) : IMediaProvider
    {
        private readonly Queue<MediaDescriptor> _descriptors = new(descriptors);
        private MediaDescriptor? _last;
        public int ResolveCalls { get; private set; }
        public string Name => "test";
        public Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default) => Task.FromResult(MediaCatalog.Empty);
        public Task<MediaDescriptor> ResolveAsync(MediaSelection selection, CancellationToken cancellationToken = default)
        {
            ResolveCalls++;
            _last = _descriptors.Count > 0 ? _descriptors.Dequeue() : _last;
            return Task.FromResult(_last ?? throw new InvalidOperationException("No descriptor configured."));
        }
    }

    private sealed class FakeDownloadClient(params HttpResponseMessage[] responses) : IMediaDownloadClient
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public int CallCount { get; private set; }
        public List<string?> RequestRanges { get; } = [];

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            RequestRanges.Add(request.Headers.Range?.ToString());
            return Task.FromResult(_responses.Dequeue());
        }
    }

    private sealed class FakeInspector(int editionCount = 1) : IImageInspector
    {
        public ImageInspectResult Inspect(string path) => ImageInspectResult.Success(new ImageSourceInfo
        {
            Path = path,
            Format = "esd",
            Editions = Enumerable.Range(1, editionCount).Select(index => new ImageEditionInfo { Index = index, Name = "Windows Test" }).ToArray(),
        });
    }

    private sealed class CancelOnSecondReadStream(CancellationTokenSource source) : Stream
    {
        private int _reads;
        private readonly byte[] _data = System.Text.Encoding.UTF8.GetBytes("abcd");
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_reads++ > 0)
            {
                source.Cancel();
                return ValueTask.FromCanceled<int>(source.Token);
            }

            var count = Math.Min(2, buffer.Length);
            _data.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return ValueTask.FromResult(count);
        }
    }
}
