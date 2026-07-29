using System.Text.Json.Serialization;

namespace Baremetal.Shared.Imaging;

/// <summary>One WIM/ESD/ISO edition (image index) discovered by inspection.</summary>
public sealed class ImageEditionInfo
{
    [JsonPropertyName("index")]
    public int Index { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("architecture")]
    public string? Architecture { get; init; }

    [JsonPropertyName("version")]
    public string? Version { get; init; }
}
