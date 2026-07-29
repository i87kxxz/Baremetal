using System.Globalization;
using System.Text.Json.Serialization;

namespace Baremetal.Shared.Disks;

/// <summary>One physical/virtual disk row for Studio display (read-only inventory).</summary>
public sealed class DiskInventoryItem
{
    [JsonPropertyName("number")]
    public int Number { get; init; }

    [JsonPropertyName("model")]
    public string? Model { get; init; }

    [JsonPropertyName("serial")]
    public string? Serial { get; init; }

    [JsonPropertyName("sizeGib")]
    public double SizeGib { get; init; }

    [JsonPropertyName("sizeBytes")]
    public ulong? SizeBytes { get; init; }

    [JsonPropertyName("busType")]
    public string? BusType { get; init; }

    [JsonPropertyName("isRemovable")]
    public bool IsRemovable { get; init; }

    [JsonPropertyName("partitionStyle")]
    public string? PartitionStyle { get; init; }

    [JsonPropertyName("friendlyName")]
    public string? FriendlyName { get; init; }

    /// <summary>True when Windows reports the disk as a system disk.</summary>
    [JsonPropertyName("isSystem")]
    public bool IsSystem { get; init; }

    /// <summary>True when Windows reports the disk as a boot disk.</summary>
    [JsonPropertyName("isBoot")]
    public bool IsBoot { get; init; }

    /// <summary>True when the disk hosts WinPE / Baremetal boot media (exclude as wipe target).</summary>
    [JsonPropertyName("isWinPeSource")]
    public bool IsWinPeSource { get; init; }

    /// <summary>Removable vs fixed media label for UI.</summary>
    [JsonIgnore]
    public string MediaKind => IsRemovable ? "Removable" : "Fixed";

    /// <summary>
    /// USB-as-fixed warning: BusType USB (or allowed) but not reported removable.
    /// </summary>
    [JsonIgnore]
    public bool WarnsAsFixedUsb =>
        !IsRemovable &&
        !string.IsNullOrWhiteSpace(BusType) &&
        BusType.Equals("USB", StringComparison.OrdinalIgnoreCase);

    /// <summary>Single-line presentation: model, serial, size GiB, bus, media kind, partition style.</summary>
    [JsonIgnore]
    public string DisplayText
    {
        get
        {
            var model = FirstNonEmpty(Model, FriendlyName, "(unknown model)");
            var serial = string.IsNullOrWhiteSpace(Serial) ? "(no serial)" : Serial.Trim();
            var bus = string.IsNullOrWhiteSpace(BusType) ? "?" : BusType.Trim();
            var size = SizeGib.ToString("0.##", CultureInfo.InvariantCulture);
            var style = string.IsNullOrWhiteSpace(PartitionStyle)
                ? null
                : PartitionStyle.Trim();

            var core = $"{model} | {serial} | {size} GiB | {bus} | {MediaKind}";
            return style is null ? core : $"{core} | {style}";
        }
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
            {
                return v.Trim();
            }
        }

        return string.Empty;
    }
}
