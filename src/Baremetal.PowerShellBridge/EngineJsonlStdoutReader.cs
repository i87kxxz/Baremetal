using System.Text.Json;
using Baremetal.Shared.Models.Events;
using Baremetal.Shared.Secrets;

namespace Baremetal.PowerShellBridge;

/// <summary>
/// Reads stdout line-by-line, parses JSONL into <see cref="ProvisionEvent"/>,
/// ignores non-JSON log lines, and records warnings for malformed JSON.
/// </summary>
public static class EngineJsonlStdoutReader
{
    public sealed class ReadResult
    {
        public required IReadOnlyList<ProvisionEvent> Events { get; init; }
        public required IReadOnlyList<string> Warnings { get; init; }
    }

    /// <summary>
    /// Consume <paramref name="reader"/> until EOF or cancellation.
    /// Secret values in event messages are redacted before events are forwarded.
    /// </summary>
    public static async Task<ReadResult> ReadAsync(
        TextReader reader,
        Action<ProvisionEvent>? onEvent = null,
        Action<string>? onWarning = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var events = new List<ProvisionEvent>();
        var warnings = new List<string>();

        while (!cancellationToken.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            ProcessLine(line, events, warnings, onEvent, onWarning);
        }

        return new ReadResult
        {
            Events = events,
            Warnings = warnings,
        };
    }

    /// <summary>Synchronous line processing for fixtures and unit tests.</summary>
    public static ReadResult ReadLines(
        IEnumerable<string> lines,
        Action<ProvisionEvent>? onEvent = null,
        Action<string>? onWarning = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var events = new List<ProvisionEvent>();
        var warnings = new List<string>();

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            ProcessLine(line, events, warnings, onEvent, onWarning);
        }

        return new ReadResult
        {
            Events = events,
            Warnings = warnings,
        };
    }

    private static void ProcessLine(
        string line,
        List<ProvisionEvent> events,
        List<string> warnings,
        Action<ProvisionEvent>? onEvent,
        Action<string>? onWarning)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] != '{')
        {
            // Non-JSON host/engine log line — ignore gracefully.
            return;
        }

        try
        {
            var evt = ProvisionEvent.FromJsonLine(line);
            if (evt is null)
            {
                RecordWarning(
                    warnings,
                    onWarning,
                    $"Malformed JSONL event (deserialized null): {SecretRedaction.Redact(line)}");
                return;
            }

            if (evt.Message is not null)
            {
                evt.Message = SecretRedaction.Redact(evt.Message);
            }

            events.Add(evt);
            onEvent?.Invoke(evt);
        }
        catch (JsonException ex)
        {
            RecordWarning(
                warnings,
                onWarning,
                $"Malformed JSONL event: {SecretRedaction.Redact(line)} ({ex.Message})");
        }
        catch (NotSupportedException ex)
        {
            RecordWarning(
                warnings,
                onWarning,
                $"Malformed JSONL event: {SecretRedaction.Redact(line)} ({ex.Message})");
        }
    }

    private static void RecordWarning(
        List<string> warnings,
        Action<string>? onWarning,
        string message)
    {
        var redacted = SecretRedaction.Redact(message);
        warnings.Add(redacted);
        onWarning?.Invoke(redacted);
    }
}
