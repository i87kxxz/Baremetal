using System.Text.Json.Serialization;

namespace Baremetal.Shared.Imaging;

/// <summary>Metadata for an image source (WIM, ESD, ISO, or CI JSON stub).</summary>
public sealed class ImageSourceInfo
{
    [JsonPropertyName("path")]
    public string Path { get; init; } = string.Empty;

    /// <summary>Normalized format: wim, esd, iso, or json.</summary>
    [JsonPropertyName("format")]
    public string Format { get; init; } = string.Empty;

    /// <summary>
    /// When <see cref="Format"/> is iso, the relative path of the inspected payload inside the ISO
    /// (e.g. sources\install.wim). Empty for direct WIM/ESD/JSON.
    /// </summary>
    [JsonPropertyName("containedImageRelativePath")]
    public string ContainedImageRelativePath { get; init; } = string.Empty;

    [JsonPropertyName("editions")]
    public IReadOnlyList<ImageEditionInfo> Editions { get; init; } = Array.Empty<ImageEditionInfo>();
}
