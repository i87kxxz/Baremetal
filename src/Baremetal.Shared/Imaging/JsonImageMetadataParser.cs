using System.Text.Json;
using System.Text.Json.Serialization;

namespace Baremetal.Shared.Imaging;

/// <summary>Parses CI JSON image metadata stubs (never real Windows WIM binaries).</summary>
public static class JsonImageMetadataParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static ImageSourceInfo Parse(string json, string? sourcePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        ImageSourceInfo? stub;
        try
        {
            stub = JsonSerializer.Deserialize<ImageSourceInfo>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Invalid image metadata JSON: {ex.Message}", ex);
        }

        if (stub is null)
        {
            throw new InvalidOperationException("Image metadata JSON was empty.");
        }

        var editions = stub.Editions ?? Array.Empty<ImageEditionInfo>();
        if (editions.Count == 0)
        {
            throw new InvalidOperationException("Image metadata JSON must include at least one edition.");
        }

        var format = string.IsNullOrWhiteSpace(stub.Format)
            ? InferFormatFromPath(sourcePath ?? stub.Path)
            : stub.Format.Trim().ToLowerInvariant();

        var path = string.IsNullOrWhiteSpace(stub.Path)
            ? (sourcePath ?? string.Empty)
            : stub.Path;

        return new ImageSourceInfo
        {
            Path = path,
            Format = format,
            Editions = editions
                .OrderBy(static e => e.Index)
                .Select(static e => new ImageEditionInfo
                {
                    Index = e.Index,
                    Name = e.Name ?? string.Empty,
                    Description = e.Description,
                    Architecture = e.Architecture,
                    Version = e.Version,
                })
                .ToArray(),
        };
    }

    public static ImageSourceInfo ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"Image metadata fixture not found: {full}", full);
        }

        return Parse(File.ReadAllText(full), full);
    }

    private static string InferFormatFromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "json";
        }

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".wim" => "wim",
            ".esd" => "esd",
            ".iso" => "iso",
            _ => "json",
        };
    }
}
