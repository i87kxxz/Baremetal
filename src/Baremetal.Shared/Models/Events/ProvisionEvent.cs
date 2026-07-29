using System.Text.Json;
using System.Text.Json.Serialization;

namespace Baremetal.Shared.Models.Events;

/// <summary>JSONL host↔engine progress/diagnostic event.</summary>
public sealed class ProvisionEvent
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonPropertyName("event")]
    public string Event { get; set; } = string.Empty;

    [JsonPropertyName("stage")]
    public string? Stage { get; set; }

    [JsonPropertyName("percent")]
    public double? Percent { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("timestampUtc")]
    public DateTimeOffset TimestampUtc { get; set; }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public string ToJsonLine() => JsonSerializer.Serialize(this, JsonOptions);

    public static ProvisionEvent? FromJsonLine(string line) =>
        JsonSerializer.Deserialize<ProvisionEvent>(line, JsonOptions);
}
