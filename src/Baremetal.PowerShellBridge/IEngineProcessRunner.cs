namespace Baremetal.PowerShellBridge;

/// <summary>
/// Starts PowerShell against the engine invoke script, consumes JSONL stdout as
/// <see cref="Shared.Models.Events.ProvisionEvent"/> values, and captures the exit code.
/// </summary>
public interface IEngineProcessRunner
{
    /// <summary>
    /// Launch the engine host process and stream events until exit or cancellation.
    /// </summary>
    Task<EngineRunResult> RunAsync(
        EngineRunOptions options,
        CancellationToken cancellationToken = default);
}
