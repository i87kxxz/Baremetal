namespace Baremetal.Shared.Media;

public enum MediaTransferStatus
{
    Completed,
    Cancelled,
    Failed,
}

public sealed class MediaTransferResult
{
    public required MediaTransferStatus Status { get; init; }
    public string? OutputPath { get; init; }
    public string? PartPath { get; init; }
    public string? Error { get; init; }
    public string? FinalHost { get; init; }
    public long BytesTransferred { get; init; }

    public bool Succeeded => Status == MediaTransferStatus.Completed;
}
