namespace Baremetal.Shared.Media;

/// <summary>Request to download a provider-resolved image into a single, caller-owned directory.</summary>
public sealed class MediaDownloadRequest
{
    public required MediaSelection Selection { get; init; }

    /// <summary>Completed media and its resumable .part files are confined to this directory.</summary>
    public required string DestinationDirectory { get; init; }

    /// <summary>Number of fresh descriptor resolutions after an expired CDN response. Defaults to one retry.</summary>
    public int MaxExpiredUrlRetries { get; init; } = 1;
}
