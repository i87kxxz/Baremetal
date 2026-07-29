using System.Text.Json.Serialization;

namespace Baremetal.Shared.Media;

/// <summary>Persistent resume identity. CDN URLs are intentionally retained only beside an incomplete part.</summary>
public sealed record MediaTransferSidecar(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("length")] long? Length,
    [property: JsonPropertyName("etag")] string? ETag,
    [property: JsonPropertyName("lastModified")] string? LastModified,
    [property: JsonPropertyName("expectedSha1")] string? ExpectedSha1,
    [property: JsonPropertyName("selectionIdentity")] string SelectionIdentity)
{
    [JsonPropertyName("expectedHash")]
    public string? ExpectedHash { get; init; }

    [JsonPropertyName("expectedHashAlgorithm")]
    public MediaHashAlgorithm? ExpectedHashAlgorithm { get; init; }
}
