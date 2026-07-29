namespace Baremetal.Shared.Media;

public interface IMediaTransferService
{
    Task<MediaTransferResult> DownloadAsync(MediaDownloadRequest request, CancellationToken cancellationToken = default);
}
