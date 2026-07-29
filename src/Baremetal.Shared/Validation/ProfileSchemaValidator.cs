using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Baremetal.Shared.Models.Profile;
using Json.Schema;
using YamlDotNet.Serialization;

namespace Baremetal.Shared.Validation;

public sealed class ProfileValidationResult
{
    public bool IsValid { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

    public static ProfileValidationResult Success() => new() { IsValid = true };

    public static ProfileValidationResult Failure(IEnumerable<string> errors) =>
        new() { IsValid = false, Errors = errors.ToArray() };
}

/// <summary>
/// Validates profiles against <c>schemas/profile.schema.json</c> (repo root or content copy).
/// </summary>
public static class ProfileSchemaValidator
{
    private static readonly object Gate = new();
    private static JsonSchema? _schema;
    private static string? _schemaPath;

    private static readonly JsonSerializerOptions SerializeOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    private static readonly IDeserializer YamlDeserializer = new DeserializerBuilder()
        .IgnoreUnmatchedProperties()
        .Build();

    public static string ResolveSchemaPath(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var full = Path.GetFullPath(overridePath);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException("Profile schema not found at override path.", full);
            }

            return full;
        }

        foreach (var candidate in EnumerateSchemaCandidates())
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "Could not locate schemas/profile.schema.json relative to the repo root or assembly content copy.");
    }

    public static ProfileValidationResult ValidateJson(string json, string? schemaPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return ProfileValidationResult.Failure(new[] { $"Invalid JSON: {ex.Message}" });
        }

        using (doc)
        {
            return ValidateElement(doc.RootElement.Clone(), schemaPath);
        }
    }

    /// <summary>Validates YAML (or JSON) profile text against the profile schema.</summary>
    public static ProfileValidationResult ValidateYamlText(string yamlOrJson, string? schemaPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(yamlOrJson);
        var trimmed = yamlOrJson.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return ValidateJson(yamlOrJson, schemaPath);
        }

        object? yamlObject;
        try
        {
            yamlObject = YamlDeserializer.Deserialize<object>(yamlOrJson);
        }
        catch (Exception ex)
        {
            return ProfileValidationResult.Failure(new[] { $"Invalid YAML: {ex.Message}" });
        }

        if (yamlObject is null)
        {
            return ProfileValidationResult.Failure(new[] { "YAML document was empty." });
        }

        // Round-trip through System.Text.Json so JsonSchema.Net sees standard JSON types.
        var json = JsonSerializer.Serialize(YamlProfileGraph.Normalize(yamlObject));
        return ValidateJson(json, schemaPath);
    }

    public static ProfileValidationResult Validate(ProvisionProfile profile, string? schemaPath = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var json = JsonSerializer.Serialize(profile, SerializeOptions);
        return ValidateJson(json, schemaPath);
    }

    public static ProfileValidationResult ValidateNode(JsonNode node, string? schemaPath = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        return ValidateElement(node.Deserialize<JsonElement>(), schemaPath);
    }

    public static ProfileValidationResult ValidateElement(JsonElement element, string? schemaPath = null)
    {
        var schema = GetSchema(schemaPath);
        var result = schema.Evaluate(element, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true,
        });

        if (result.IsValid)
        {
            return ValidateImagePathContract(element);
        }

        var errors = new List<string>();
        CollectErrors(result, errors);
        if (errors.Count == 0)
        {
            errors.Add("Profile failed schema validation.");
        }

        // Still surface ISO contract errors even when other schema errors exist.
        var isoError = TryGetIsoPathError(element);
        if (isoError is not null && !errors.Any(e => e.Contains(".iso", StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(isoError);
        }

        return ProfileValidationResult.Failure(errors);
    }

    private static ProfileValidationResult ValidateImagePathContract(JsonElement element)
    {
        var isoError = TryGetIsoPathError(element);
        return isoError is null
            ? ProfileValidationResult.Success()
            : ProfileValidationResult.Failure(new[] { isoError });
    }

    private static string? TryGetIsoPathError(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("image", out var image) ||
            image.ValueKind != JsonValueKind.Object ||
            !image.TryGetProperty("path", out var pathEl) ||
            pathEl.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return Imaging.ImagePathContract.ValidateNotIso(pathEl.GetString());
    }

    private static void CollectErrors(EvaluationResults result, List<string> errors)
    {
        if (result.Errors is { Count: > 0 })
        {
            foreach (var error in result.Errors)
            {
                var loc = result.InstanceLocation.ToString();
                errors.Add(string.IsNullOrEmpty(loc) || loc == "#"
                    ? $"{error.Key}: {error.Value}"
                    : $"{loc}: {error.Key}: {error.Value}");
            }
        }

        if (result.Details is null)
        {
            return;
        }

        foreach (var detail in result.Details)
        {
            CollectErrors(detail, errors);
        }
    }

    private static JsonSchema GetSchema(string? schemaPath)
    {
        var path = ResolveSchemaPath(schemaPath);
        lock (Gate)
        {
            if (_schema is not null && string.Equals(_schemaPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return _schema;
            }

            _schema = JsonSchema.FromText(File.ReadAllText(path));
            _schemaPath = path;
            return _schema;
        }
    }

    private static IEnumerable<string> EnumerateSchemaCandidates()
    {
        var relative = Path.Combine("schemas", "profile.schema.json");
        yield return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, relative));

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            DirectoryInfo? dir = new(start);
            while (dir is not null)
            {
                yield return Path.Combine(dir.FullName, relative);
                dir = dir.Parent;
            }
        }
    }
}
