using System.Text.Json;
using Baremetal.Shared.Models.Events;

namespace Baremetal.Shared.Tests;

public class ProvisionEventTests
{
    [Fact]
    public void RoundTrip_SystemTextJson()
    {
        var original = new ProvisionEvent
        {
            SchemaVersion = ProvisionEvent.CurrentSchemaVersion,
            Event = "stage.progress",
            Stage = "IMAGE",
            Percent = 42.5,
            Message = "Applying synthetic image",
            TimestampUtc = DateTimeOffset.Parse("2026-07-28T00:00:00Z"),
        };

        var json = original.ToJsonLine();
        var restored = ProvisionEvent.FromJsonLine(json);

        Assert.NotNull(restored);
        Assert.Equal(original.SchemaVersion, restored!.SchemaVersion);
        Assert.Equal(original.Event, restored.Event);
        Assert.Equal(original.Stage, restored.Stage);
        Assert.Equal(original.Percent, restored.Percent);
        Assert.Equal(original.Message, restored.Message);
        Assert.Equal(original.TimestampUtc, restored.TimestampUtc);

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("schemaVersion", out _));
        Assert.True(doc.RootElement.TryGetProperty("timestampUtc", out _));
    }
}
