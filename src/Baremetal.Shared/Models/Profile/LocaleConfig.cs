using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

/// <summary>Optional v0.2 additive locale fields for Studio / unattend hints.</summary>
public sealed class LocaleConfig
{
    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("keyboard")]
    public string? Keyboard { get; set; }

    [JsonPropertyName("timezone")]
    public string? Timezone { get; set; }
}
