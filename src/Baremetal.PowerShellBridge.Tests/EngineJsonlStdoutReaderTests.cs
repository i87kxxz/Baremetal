using Baremetal.Shared.Models.Events;

namespace Baremetal.PowerShellBridge.Tests;

public class EngineJsonlStdoutReaderTests
{
    private static string EventLine(
        string eventName = "stage.progress",
        string? stage = "IMAGE",
        double? percent = 10,
        string? message = "ok",
        string timestamp = "2026-07-28T00:00:00Z")
    {
        var evt = new ProvisionEvent
        {
            SchemaVersion = ProvisionEvent.CurrentSchemaVersion,
            Event = eventName,
            Stage = stage,
            Percent = percent,
            Message = message,
            TimestampUtc = DateTimeOffset.Parse(timestamp),
        };
        return evt.ToJsonLine();
    }

    [Fact]
    public void ReadLines_ParsesSampleJsonl_IgnoresLogLines()
    {
        var lines = new[]
        {
            "Starting engine host...",
            EventLine(message: "Applying image"),
            "VERBOSE: still going",
            EventLine(eventName: "stage.completed", percent: 100, message: "done"),
        };

        var result = EngineJsonlStdoutReader.ReadLines(lines);

        Assert.Equal(2, result.Events.Count);
        Assert.Empty(result.Warnings);
        Assert.Equal("stage.progress", result.Events[0].Event);
        Assert.Equal("Applying image", result.Events[0].Message);
        Assert.Equal("stage.completed", result.Events[1].Event);
    }

    [Fact]
    public void ReadLines_MalformedJson_RecordsWarning_DoesNotThrow()
    {
        var lines = new[]
        {
            EventLine(message: "before"),
            "{not-valid-json",
            EventLine(message: "after"),
        };

        var warnings = new List<string>();
        var result = EngineJsonlStdoutReader.ReadLines(lines, onWarning: warnings.Add);

        Assert.Equal(2, result.Events.Count);
        Assert.Single(result.Warnings);
        Assert.Single(warnings);
        Assert.Contains("Malformed JSONL", result.Warnings[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal("before", result.Events[0].Message);
        Assert.Equal("after", result.Events[1].Message);
    }

    [Fact]
    public void ReadLines_RedactsSecretInMessage()
    {
        var lines = new[]
        {
            EventLine(message: "password=hunter2 applied"),
        };

        var forwarded = new List<ProvisionEvent>();
        var result = EngineJsonlStdoutReader.ReadLines(lines, onEvent: forwarded.Add);

        Assert.Single(result.Events);
        Assert.DoesNotContain("hunter2", result.Events[0].Message);
        Assert.Contains("***", result.Events[0].Message);
        Assert.DoesNotContain("hunter2", forwarded[0].Message);
    }

    [Fact]
    public async Task ReadAsync_RespectsCancellationBetweenLines()
    {
        var cts = new CancellationTokenSource();
        var reader = new GateTextReader(
            new[] { EventLine(message: "one"), EventLine(message: "two") },
            gateAfter: 1,
            cts);

        var readTask = EngineJsonlStdoutReader.ReadAsync(
            reader,
            cancellationToken: cts.Token);

        await Task.Delay(50);
        cts.Cancel();

        var result = await readTask;

        Assert.Single(result.Events);
        Assert.Equal("one", result.Events[0].Message);
    }

    /// <summary>
    /// TextReader that returns queued lines; after <paramref name="gateAfter"/> lines,
    /// blocks until the token is cancelled.
    /// </summary>
    private sealed class GateTextReader : TextReader
    {
        private readonly Queue<string> _lines;
        private readonly int _gateAfter;
        private readonly CancellationTokenSource _cts;
        private int _read;

        public GateTextReader(IEnumerable<string> lines, int gateAfter, CancellationTokenSource cts)
        {
            _lines = new Queue<string>(lines);
            _gateAfter = gateAfter;
            _cts = cts;
        }

        public override string? ReadLine() =>
            throw new NotSupportedException("Use ReadLineAsync.");

        public override async Task<string?> ReadLineAsync()
        {
            return await ReadLineCoreAsync(CancellationToken.None).ConfigureAwait(false);
        }

        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) =>
            new(ReadLineCoreAsync(cancellationToken));

        private async Task<string?> ReadLineCoreAsync(CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);

            if (_read >= _gateAfter)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }

            if (_lines.Count == 0)
            {
                return null;
            }

            _read++;
            return _lines.Dequeue();
        }
    }
}
