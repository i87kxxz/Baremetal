using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

public sealed class OobeConfig
{
    [JsonPropertyName("create_local_accounts")]
    public bool? CreateLocalAccounts { get; set; }

    [JsonPropertyName("hide_supported_pages")]
    public bool? HideSupportedPages { get; set; }
}
