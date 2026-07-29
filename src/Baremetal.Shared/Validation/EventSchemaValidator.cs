using System.Text.Json;
using Json.Schema;

namespace Baremetal.Shared.Validation;

/// <summary>Loads and validates JSONL event envelopes against <c>schemas/events/event.schema.json</c>.</summary>
public static class EventSchemaValidator
{
    private static readonly object Gate = new();
    private static JsonSchema? _schema;
    private static string? _schemaPath;

    public static string ResolveSchemaPath(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var full = Path.GetFullPath(overridePath);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException("Event schema not found at override path.", full);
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
            "Could not locate schemas/events/event.schema.json relative to the repo root or assembly content copy.");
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
            var schema = GetSchema(schemaPath);
            var result = schema.Evaluate(doc.RootElement, new EvaluationOptions
            {
                OutputFormat = OutputFormat.List,
                RequireFormatValidation = true,
            });

            return result.IsValid
                ? ProfileValidationResult.Success()
                : ProfileValidationResult.Failure(new[] { "Event failed schema validation." });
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
        var relative = Path.Combine("schemas", "events", "event.schema.json");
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
