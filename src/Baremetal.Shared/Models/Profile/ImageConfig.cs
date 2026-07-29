using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

public sealed class ImageConfig
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = "wim";

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public int Index { get; set; } = 1;
}
