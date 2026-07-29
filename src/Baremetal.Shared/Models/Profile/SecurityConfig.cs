using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

public sealed class SecurityConfig
{
    [JsonPropertyName("cleanup_unattend_secrets")]
    public bool? CleanupUnattendSecrets { get; set; }
}
