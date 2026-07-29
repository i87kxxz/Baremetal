using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Profile;

public sealed class DiskConfig
{
    [JsonPropertyName("selector")]
    public DiskSelector Selector { get; set; } = new();

    [JsonPropertyName("layout")]
    public string Layout { get; set; } = "efi-single";
}

public sealed class DiskSelector
{
    [JsonPropertyName("bus_type")]
    public string BusType { get; set; } = "any";

    [JsonPropertyName("minimum_size_gib")]
    public double MinimumSizeGib { get; set; }

    [JsonPropertyName("exclude_removable")]
    public bool ExcludeRemovable { get; set; } = true;

    [JsonPropertyName("exclude_winpe_media")]
    public bool ExcludeWinPeMedia { get; set; } = true;

    [JsonPropertyName("serial")]
    public string? Serial { get; set; }
}
