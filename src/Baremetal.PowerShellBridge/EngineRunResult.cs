using Baremetal.Shared.Models.Events;

namespace Baremetal.PowerShellBridge;

/// <summary>Outcome of an engine process run.</summary>
public sealed class EngineRunResult
{
    public required int ExitCode { get; init; }

    /// <summary>True when the run was aborted via <see cref="CancellationToken"/>.</summary>
    public bool WasCancelled { get; init; }

    public required string ShellPath { get; init; }

    public required string ScriptPath { get; init; }

    public required IReadOnlyList<ProvisionEvent> Events { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }
}
