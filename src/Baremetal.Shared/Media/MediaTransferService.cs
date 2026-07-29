using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Baremetal.Shared.Imaging;

namespace Baremetal.Shared.Media;

/// <summary>
/// Downloads a freshly resolved descriptor with safe resume semantics. Providers own host validation;
/// this class only transfers a descriptor and never follows redirects itself.
/// </summary>
public sealed class MediaTransferService : IMediaTransferService
{
    private const long DownloadChunkSize = 64L * 1024 * 1024;
    private readonly IMediaProvider _provider;
    private readonly IImageInspector _imageInspector;
    private readonly IMediaDownloadClient _http;
    private readonly Action<string> _log;

    public MediaTransferService(
        IMediaProvider provider,
        IImageInspector imageInspector,
        IMediaDownloadClient? http = null,
        Action<string>? log = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _imageInspector = imageInspector ?? throw new ArgumentNullException(nameof(imageInspector));
        _http = http ?? new HttpMediaDownloadClient();
        _log = log ?? (message => Trace.TraceInformation(message));
    }

    public async Task<MediaTransferResult> DownloadAsync(MediaDownloadRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Selection);

        if (string.IsNullOrWhiteSpace(request.DestinationDirectory))
        {
            return Failed("A destination directory is required.");
        }

        if (request.MaxExpiredUrlRetries < 0)
        {
            return Failed("MaxExpiredUrlRetries cannot be negative.");
        }

        TransferPaths? paths = null;
        try
        {
            var descriptor = await ResolveDescriptorAsync(request.Selection, cancellationToken);
            paths = CreatePaths(request.DestinationDirectory, descriptor.FileName);
            var resumeState = PrepareResume(paths, descriptor, request.Selection);
            if (resumeState == ResumeState.Incompatible)
            {
                return Failed("The resumable media metadata is incompatible with the current selection; download was not promoted.", paths);
            }

            var resume = resumeState == ResumeState.Compatible;

            for (var resolveAttempt = 0; ; resolveAttempt++)
            {
                var attempt = await TransferAttemptAsync(descriptor, paths, resume, cancellationToken);
                if (attempt.Kind == AttemptKind.Expired && resolveAttempt < request.MaxExpiredUrlRetries)
                {
                    descriptor = await ResolveDescriptorAsync(request.Selection, cancellationToken);
                    var refreshedPaths = CreatePaths(request.DestinationDirectory, descriptor.FileName);
                    if (!PathsEqual(paths, refreshedPaths))
                    {
                        paths = refreshedPaths;
                    }

                    resumeState = PrepareResume(paths, descriptor, request.Selection);
                    if (resumeState == ResumeState.Incompatible)
                    {
                        return Failed("The resumable media metadata is incompatible with the refreshed selection; download was not promoted.", paths);
                    }

                    resume = resumeState == ResumeState.Compatible;
                    continue;
                }

                if (attempt.Kind == AttemptKind.Expired)
                {
                    return Failed("The media URL expired and could not be refreshed.", paths, attempt.FinalHost);
                }

                if (attempt.Kind == AttemptKind.Failed)
                {
                    return Failed(attempt.Error ?? "Media transfer failed.", paths, attempt.FinalHost);
                }

                if (descriptor.ContentLength is { } expectedLength &&
                    File.Exists(paths.PartPath) &&
                    new FileInfo(paths.PartPath).Length < expectedLength)
                {
                    resume = true;
                    continue;
                }

                var verification = VerifyCompletedPart(paths.PartPath, descriptor);
                if (verification is not null)
                {
                    DeletePartial(paths);
                    return Failed(verification, paths, attempt.FinalHost);
                }

                if (File.Exists(paths.FinalPath))
                {
                    return Failed($"The completed media file already exists: {paths.FinalPath}", paths, attempt.FinalHost);
                }

                File.Move(paths.PartPath, paths.FinalPath);
                TryDelete(paths.MetaPath);
                return new MediaTransferResult
                {
                    Status = MediaTransferStatus.Completed,
                    OutputPath = paths.FinalPath,
                    PartPath = paths.PartPath,
                    FinalHost = attempt.FinalHost,
                    BytesTransferred = new FileInfo(paths.FinalPath).Length,
                };
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The .part and sidecar intentionally remain in place; neither has been promoted to final output.
            return new MediaTransferResult
            {
                Status = MediaTransferStatus.Cancelled,
                PartPath = paths?.PartPath,
                Error = "Media download was cancelled. The partial download can be resumed.",
                BytesTransferred = paths is not null && File.Exists(paths.PartPath) ? new FileInfo(paths.PartPath).Length : 0,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or MediaProviderException or JsonException or ArgumentException)
        {
            return Failed(ex.Message, paths);
        }
    }

    private async Task<MediaDescriptor> ResolveDescriptorAsync(MediaSelection selection, CancellationToken cancellationToken)
    {
        var descriptor = await _provider.ResolveAsync(selection, cancellationToken);
        if (descriptor.Selection.Identity != selection.Identity)
        {
            throw new MediaProviderException("Media provider resolved a descriptor for a different selection.");
        }

        if (!IsSafeMediaFileName(descriptor.FileName))
        {
            throw new MediaProviderException("Media provider resolved an unsafe media filename.");
        }

        return descriptor;
    }

    private async Task<TransferAttempt> TransferAttemptAsync(
        MediaDescriptor descriptor,
        TransferPaths paths,
        bool resume,
        CancellationToken cancellationToken)
    {
        var previous = resume ? ReadSidecar(paths.MetaPath) : null;
        var partLength = resume && File.Exists(paths.PartPath) ? new FileInfo(paths.PartPath).Length : 0;
        using var message = new HttpRequestMessage(HttpMethod.Get, descriptor.DownloadUri);
        if (resume && previous is not null && partLength > 0)
        {
            message.Headers.Range = CreateRange(partLength, descriptor.ContentLength);
            if (!string.IsNullOrWhiteSpace(previous.ETag))
            {
                message.Headers.TryAddWithoutValidation("If-Range", previous.ETag);
            }
            else if (DateTimeOffset.TryParse(previous.LastModified, out var lastModified))
            {
                message.Headers.IfRange = new RangeConditionHeaderValue(lastModified);
            }
        }
        else
        {
            // Finite ranges avoid a PRSS CDN stall observed on full multi-gigabyte GETs. A server may
            // safely ignore this and return 200; the existing restart logic handles both.
            message.Headers.Range = CreateRange(0, descriptor.ContentLength);
        }

        using var response = await _http.SendAsync(message, cancellationToken);
        var finalHost = response.RequestMessage?.RequestUri?.Host ?? descriptor.SourceHost;
        _log($"Media download final host: {finalHost}");

        if (IsExpired(response.StatusCode) || IsRedirect(response.StatusCode))
        {
            return TransferAttempt.Expired(finalHost);
        }

        if (!response.IsSuccessStatusCode)
        {
            return TransferAttempt.Fail($"Media download failed with HTTP {(int)response.StatusCode}.", finalHost);
        }

        var append = resume && response.StatusCode == HttpStatusCode.PartialContent;
        if (append && (!HasMatchingValidators(previous, response) || response.Content.Headers.ContentRange?.From != partLength))
        {
            // A changed entity must never be appended to or promoted from the old part.
            DeletePartial(paths);
            return TransferAttempt.Fail("The resumable media validators changed; the partial download was discarded.", finalHost);
        }

        // Servers that ignore Range return 200. Treat that safely as a full restart, never an append.
        if (resume && !append)
        {
            DeletePartial(paths);
        }

        var length = descriptor.ContentLength
            ?? response.Content.Headers.ContentRange?.Length
            ?? (response.Content.Headers.ContentLength is { } contentLength
                ? (append ? partLength + contentLength : contentLength)
                : null);
        var sidecar = new MediaTransferSidecar(
            descriptor.DownloadUri.AbsoluteUri,
            length,
            response.Headers.ETag?.Tag,
            response.Content.Headers.LastModified?.ToString("R"),
            descriptor.ExpectedSha1,
            descriptor.Selection.Identity)
        {
            ExpectedHash = descriptor.ExpectedHash,
            ExpectedHashAlgorithm = descriptor.ExpectedHashAlgorithm,
        };
        WriteSidecar(paths.MetaPath, sidecar);

        await using (var destination = new FileStream(
                         paths.PartPath,
                         append ? FileMode.Append : FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         bufferSize: 1024 * 128,
                         useAsync: true))
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
        {
            await source.CopyToAsync(destination, 1024 * 128, cancellationToken);
            await destination.FlushAsync(cancellationToken);
        }

        return TransferAttempt.Success(finalHost);
    }

    private string? VerifyCompletedPart(string partPath, MediaDescriptor descriptor)
    {
        if (!File.Exists(partPath)) return "The downloaded media part is missing.";
        if (descriptor.ContentLength is { } length && new FileInfo(partPath).Length != length)
        {
            return "The downloaded media length does not match the expected length.";
        }

        if (!string.IsNullOrWhiteSpace(descriptor.ExpectedHash))
        {
            using var stream = File.OpenRead(partPath);
            var actual = descriptor.ExpectedHashAlgorithm switch
            {
                MediaHashAlgorithm.Sha256 => Convert.ToHexString(SHA256.HashData(stream)),
                MediaHashAlgorithm.Sha1 => Convert.ToHexString(SHA1.HashData(stream)),
                _ => throw new MediaProviderException("The media descriptor specified an unsupported hash algorithm."),
            };
            if (!NormalizeHash(actual).Equals(NormalizeHash(descriptor.ExpectedHash), StringComparison.OrdinalIgnoreCase))
            {
                return $"The downloaded media {descriptor.ExpectedHashAlgorithm} value does not match the provider integrity value.";
            }
        }
        else if (!string.IsNullOrWhiteSpace(descriptor.ExpectedSha1))
        {
            using var stream = File.OpenRead(partPath);
            var actual = Convert.ToHexString(SHA1.HashData(stream));
            if (!NormalizeHash(actual).Equals(NormalizeHash(descriptor.ExpectedSha1), StringComparison.OrdinalIgnoreCase))
            {
                return "The downloaded media SHA-1 does not match the catalog integrity value.";
            }
        }

        var inspection = _imageInspector.Inspect(partPath);
        if (!inspection.Succeeded || inspection.Source is null || inspection.Source.Editions.Count == 0)
        {
            return inspection.Error ?? "The downloaded media contains no Windows editions.";
        }

        return null;
    }

    private static ResumeState PrepareResume(TransferPaths paths, MediaDescriptor descriptor, MediaSelection requestedSelection)
    {
        if (!File.Exists(paths.PartPath))
        {
            TryDelete(paths.MetaPath);
            return ResumeState.None;
        }

        var sidecar = ReadSidecar(paths.MetaPath);
        if (sidecar is null || !MatchesDescriptor(sidecar, descriptor, requestedSelection) ||
            (sidecar.Length is { } length && new FileInfo(paths.PartPath).Length > length))
        {
            DeletePartial(paths);
            return ResumeState.Incompatible;
        }

        return new FileInfo(paths.PartPath).Length > 0 ? ResumeState.Compatible : ResumeState.None;
    }

    private static bool MatchesDescriptor(MediaTransferSidecar sidecar, MediaDescriptor descriptor, MediaSelection requestedSelection) =>
        sidecar.SelectionIdentity == requestedSelection.Identity &&
        sidecar.SelectionIdentity == descriptor.Selection.Identity &&
        HashesEqual(sidecar.ExpectedSha1, descriptor.ExpectedSha1) &&
        HashesEqual(sidecar.ExpectedHash, descriptor.ExpectedHash) &&
        sidecar.ExpectedHashAlgorithm == descriptor.ExpectedHashAlgorithm &&
        (!descriptor.ContentLength.HasValue || sidecar.Length == descriptor.ContentLength);

    private static bool HasMatchingValidators(MediaTransferSidecar? previous, HttpResponseMessage response)
    {
        if (previous is null) return false;
        var responseEtag = response.Headers.ETag?.Tag;
        var responseLastModified = response.Content.Headers.LastModified?.ToString("R");
        var hadValidator = false;

        if (!string.IsNullOrWhiteSpace(previous.ETag))
        {
            hadValidator = true;
            if (!string.Equals(previous.ETag, responseEtag, StringComparison.Ordinal)) return false;
        }

        if (!string.IsNullOrWhiteSpace(previous.LastModified))
        {
            hadValidator = true;
            if (!string.Equals(previous.LastModified, responseLastModified, StringComparison.Ordinal)) return false;
        }

        return hadValidator;
    }

    private static TransferPaths CreatePaths(string destinationDirectory, string fileName)
    {
        var root = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(root);
        var final = Path.GetFullPath(Path.Combine(root, fileName));
        var rooted = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!final.StartsWith(rooted, StringComparison.OrdinalIgnoreCase))
        {
            throw new MediaProviderException("Media filename escapes the requested destination directory.");
        }

        return new TransferPaths(final, final + ".part", final + ".part.meta.json");
    }

    private static bool IsSafeMediaFileName(string? fileName) => !string.IsNullOrWhiteSpace(fileName) &&
        fileName == Path.GetFileName(fileName) &&
        fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !fileName.Contains("..", StringComparison.Ordinal) &&
        (fileName.EndsWith(".esd", StringComparison.OrdinalIgnoreCase) ||
         fileName.EndsWith(".wim", StringComparison.OrdinalIgnoreCase) ||
         fileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase));

    private static bool IsExpired(HttpStatusCode status) => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or
        HttpStatusCode.NotFound or HttpStatusCode.Gone;

    private static bool IsRedirect(HttpStatusCode status) => (int)status is >= 300 and < 400;

    private static MediaTransferSidecar? ReadSidecar(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<MediaTransferSidecar>(File.ReadAllText(path)) : null;
        }
        catch (Exception) { return null; }
    }

    private static void WriteSidecar(string path, MediaTransferSidecar sidecar)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(sidecar));
        File.Move(temporary, path, overwrite: true);
    }

    private static void DeletePartial(TransferPaths paths)
    {
        TryDelete(paths.PartPath);
        TryDelete(paths.MetaPath);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* caller will fail safely if cleanup is unavailable */ }
    }

    private static bool PathsEqual(TransferPaths left, TransferPaths right) =>
        string.Equals(left.FinalPath, right.FinalPath, StringComparison.OrdinalIgnoreCase);

    private static RangeHeaderValue CreateRange(long start, long? totalLength)
    {
        if (totalLength is not { } length || length <= 0)
        {
            return new RangeHeaderValue(start, null);
        }

        var end = Math.Min(length - 1, checked(start + DownloadChunkSize - 1));
        return new RangeHeaderValue(start, end);
    }

    private static bool HashesEqual(string? left, string? right) =>
        NormalizeHash(left).Equals(NormalizeHash(right), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeHash(string? value) => (value ?? string.Empty).Replace("-", string.Empty, StringComparison.Ordinal).Trim();

    private static MediaTransferResult Failed(string error, TransferPaths? paths = null, string? finalHost = null) => new()
    {
        Status = MediaTransferStatus.Failed,
        PartPath = paths?.PartPath,
        Error = error,
        FinalHost = finalHost,
        BytesTransferred = paths is not null && File.Exists(paths.PartPath) ? new FileInfo(paths.PartPath).Length : 0,
    };

    private sealed record TransferPaths(string FinalPath, string PartPath, string MetaPath);

    private enum ResumeState { None, Compatible, Incompatible }

    private enum AttemptKind { Success, Expired, Failed }

    private sealed record TransferAttempt(AttemptKind Kind, string? Error, string? FinalHost)
    {
        public static TransferAttempt Success(string? host) => new(AttemptKind.Success, null, host);
        public static TransferAttempt Expired(string? host) => new(AttemptKind.Expired, null, host);
        public static TransferAttempt Fail(string error, string? host) => new(AttemptKind.Failed, error, host);
    }
}
