namespace Baremetal.Shared.Media;

/// <summary>One fresh, validated media location. CDN URLs are short lived and must not be persisted as catalog cache.</summary>
public sealed record MediaDescriptor(
    MediaSelection Selection,
    Uri DownloadUri,
    string FileName,
    long? ContentLength,
    string? ExpectedSha1,
    string SourceHost)
{
    /// <summary>Optional provider-published integrity value using <see cref="ExpectedHashAlgorithm"/>.</summary>
    public string? ExpectedHash { get; init; }

    public MediaHashAlgorithm? ExpectedHashAlgorithm { get; init; }
}
