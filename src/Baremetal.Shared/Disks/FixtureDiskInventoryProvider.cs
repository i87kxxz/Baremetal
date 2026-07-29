using System.Text.Json;
using System.Text.Json.Serialization;

namespace Baremetal.Shared.Disks;

/// <summary>
/// Mock <see cref="IDiskInventoryProvider"/> that loads <c>*.json</c> fixtures under a directory (CI-safe).
/// Never touches live storage APIs.
/// </summary>
public sealed class FixtureDiskInventoryProvider : IDiskInventoryProvider
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _fixturesDirectory;

    public FixtureDiskInventoryProvider(string fixturesDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fixturesDirectory);
        _fixturesDirectory = Path.GetFullPath(fixturesDirectory);
    }

    public string FixturesDirectory => _fixturesDirectory;

    public DiskInventoryResult GetInventory()
    {
        if (!Directory.Exists(_fixturesDirectory))
        {
            return DiskInventoryResult.Failure($"Disk fixture directory not found: {_fixturesDirectory}");
        }

        try
        {
            var files = Directory.GetFiles(_fixturesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var disks = new List<DiskInventoryItem>();
            foreach (var file in files)
            {
                disks.AddRange(LoadFile(file));
            }

            NormalizeSizes(disks);

            return DiskInventoryResult.Success(
                disks
                    .OrderBy(static d => d.Number)
                    .ThenBy(static d => d.Serial, StringComparer.OrdinalIgnoreCase)
                    .ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            return DiskInventoryResult.Failure(ex.Message);
        }
    }

    private static IReadOnlyList<DiskInventoryItem> LoadFile(string path)
    {
        var json = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<DiskInventoryItem>();
        }

        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            return DeserializeList(doc.RootElement.GetRawText());
        }

        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            if (doc.RootElement.TryGetProperty("disks", out var disksProp)
                && disksProp.ValueKind == JsonValueKind.Array)
            {
                return DeserializeList(disksProp.GetRawText());
            }

            var single = DeserializeOne(json);
            return single is null ? Array.Empty<DiskInventoryItem>() : new[] { single };
        }

        throw new InvalidOperationException(
            $"Disk fixture must be a JSON object or array: {path}");
    }

    private static IReadOnlyList<DiskInventoryItem> DeserializeList(string json)
    {
        var dtos = JsonSerializer.Deserialize<List<DiskFixtureDto>>(json, Options)
                   ?? new List<DiskFixtureDto>();
        return dtos.Select(static d => d.ToItem()).ToArray();
    }

    private static DiskInventoryItem? DeserializeOne(string json)
    {
        var dto = JsonSerializer.Deserialize<DiskFixtureDto>(json, Options);
        return dto?.ToItem();
    }

    private static void NormalizeSizes(List<DiskInventoryItem> disks)
    {
        for (var i = 0; i < disks.Count; i++)
        {
            var d = disks[i];
            if (d.SizeGib <= 0 && d.SizeBytes is > 0)
            {
                disks[i] = CloneWithSizeGib(d, Math.Round(d.SizeBytes.Value / (1024d * 1024d * 1024d), 2));
            }
            else if (d.SizeBytes is null or 0 && d.SizeGib > 0)
            {
                disks[i] = CloneWithSizeBytes(d, (ulong)Math.Round(d.SizeGib * 1024d * 1024d * 1024d));
            }
        }
    }

    private static DiskInventoryItem CloneWithSizeGib(DiskInventoryItem d, double sizeGib) =>
        new()
        {
            Number = d.Number,
            Model = d.Model,
            Serial = d.Serial,
            SizeGib = sizeGib,
            SizeBytes = d.SizeBytes,
            BusType = d.BusType,
            IsRemovable = d.IsRemovable,
            PartitionStyle = d.PartitionStyle,
            FriendlyName = d.FriendlyName,
        };

    private static DiskInventoryItem CloneWithSizeBytes(DiskInventoryItem d, ulong sizeBytes) =>
        new()
        {
            Number = d.Number,
            Model = d.Model,
            Serial = d.Serial,
            SizeGib = d.SizeGib,
            SizeBytes = sizeBytes,
            BusType = d.BusType,
            IsRemovable = d.IsRemovable,
            PartitionStyle = d.PartitionStyle,
            FriendlyName = d.FriendlyName,
        };

    /// <summary>Fixture DTO accepting either <c>serial</c> or <c>serialNumber</c>.</summary>
    private sealed class DiskFixtureDto
    {
        public int Number { get; set; }
        public string? Model { get; set; }
        public string? Serial { get; set; }
        public string? SerialNumber { get; set; }
        public double SizeGib { get; set; }
        public ulong? SizeBytes { get; set; }
        public string? BusType { get; set; }
        public bool IsRemovable { get; set; }
        public string? PartitionStyle { get; set; }
        public string? FriendlyName { get; set; }

        public DiskInventoryItem ToItem() =>
            new()
            {
                Number = Number,
                Model = Model,
                Serial = string.IsNullOrWhiteSpace(Serial) ? SerialNumber : Serial,
                SizeGib = SizeGib,
                SizeBytes = SizeBytes,
                BusType = BusType,
                IsRemovable = IsRemovable,
                PartitionStyle = PartitionStyle,
                FriendlyName = FriendlyName,
            };
    }
}
