using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

public sealed class UserAccount
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("groups")]
    public List<string> Groups { get; set; } = new();

    [JsonPropertyName("password")]
    public PasswordSpec Password { get; set; } = new();
}

/// <summary>
/// Password delivery spec. Durable models must not carry plaintext password values.
/// </summary>
public sealed class PasswordSpec
{
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = string.Empty;

    [JsonPropertyName("output")]
    public string? Output { get; set; }

    [JsonPropertyName("destination")]
    public string? Destination { get; set; }
}
