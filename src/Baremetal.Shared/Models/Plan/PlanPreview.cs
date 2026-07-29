using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Plan;

/// <summary>Non-destructive plan preview for Studio (-WhatIf / -PlanOut consumers).</summary>
public sealed class PlanPreview
{
    [JsonPropertyName("profileName")]
    public string? ProfileName { get; set; }

    [JsonPropertyName("hostname")]
    public string? Hostname { get; set; }

    [JsonPropertyName("targetDisk")]
    public TargetDiskDisplay TargetDisk { get; set; } = new();

    [JsonPropertyName("operations")]
    public List<PlanOperation> Operations { get; set; } = new();
}

public sealed class PlanOperation
{
    [JsonPropertyName("stage")]
    public string Stage { get; set; } = string.Empty;

    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("destructive")]
    public bool Destructive { get; set; }
}

/// <summary>Human-facing target disk summary for plan preview UI.</summary>
public sealed class TargetDiskDisplay
{
    [JsonPropertyName("busType")]
    public string? BusType { get; set; }

    [JsonPropertyName("serial")]
    public string? Serial { get; set; }

    [JsonPropertyName("minimumSizeGib")]
    public double? MinimumSizeGib { get; set; }

    [JsonPropertyName("layout")]
    public string? Layout { get; set; }

    /// <summary>Single-line display text for Studio lists.</summary>
    [JsonIgnore]
    public string DisplayText
    {
        get
        {
            var bus = string.IsNullOrWhiteSpace(BusType) ? "?" : BusType;
            var serial = string.IsNullOrWhiteSpace(Serial) ? "(no serial)" : Serial;
            var size = MinimumSizeGib is null ? "" : $", ≥{MinimumSizeGib:0.##} GiB";
            var layout = string.IsNullOrWhiteSpace(Layout) ? "" : $", {Layout}";
            return $"{bus} {serial}{size}{layout}";
        }
    }
}
