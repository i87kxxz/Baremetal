using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

/// <summary>
/// Durable provision profile matching the engine YAML/JSON shape.
/// Password delivery is described by <see cref="PasswordSpec"/> only — no plaintext secret fields.
/// </summary>
public sealed class ProvisionProfile
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("disk")]
    public DiskConfig Disk { get; set; } = new();

    [JsonPropertyName("image")]
    public ImageConfig Image { get; set; } = new();

    [JsonPropertyName("users")]
    public List<UserAccount> Users { get; set; } = new();

    [JsonPropertyName("hostname")]
    public string? Hostname { get; set; }

    [JsonPropertyName("oobe")]
    public OobeConfig? Oobe { get; set; }

    [JsonPropertyName("security")]
    public SecurityConfig? Security { get; set; }

    /// <summary>Optional v0.2 locale hints; missing means engine defaults apply.</summary>
    [JsonPropertyName("locale")]
    public LocaleConfig? Locale { get; set; }
}
