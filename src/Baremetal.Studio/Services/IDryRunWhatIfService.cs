using Baremetal.PowerShellBridge;
using Baremetal.Shared.Models.Events;

namespace Baremetal.Studio.Services;

/// <summary>
/// Studio-only WhatIf dry-run against <c>scripts/invoke-engine.ps1</c>.
/// Never authorizes destructive provision or other destructive provision flags.
/// </summary>
public interface IDryRunWhatIfService
{
    /// <summary>
    /// Build argv for <c>invoke-engine.ps1</c>: Profile, WhatIf, PlanOut, EmitJsonEvents,
    /// and optional ExpectedDiskSerial. Must not include destructive-authorize switches.
    /// </summary>
    IReadOnlyList<string> BuildInvokeArguments(
        string profilePath,
        string planOutPath,
        string? expectedDiskSerial);

    /// <summary>
    /// Export profile YAML under <c>out/studio-runs/</c>, run WhatIf via the bridge,
    /// and return a redacted PlanOut preview when present.
    /// </summary>
    Task<DryRunWhatIfResult> RunAsync(
        DryRunWhatIfRequest request,
        Action<ProvisionEvent>? onEvent = null,
        Action<string>? onWarning = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Inputs for a Studio WhatIf dry-run.</summary>
public sealed class DryRunWhatIfRequest
{
    public required string RepositoryRoot { get; init; }

    /// <summary>Current wizard profile YAML (no plaintext passwords).</summary>
    public required string ProfileYaml { get; init; }

    /// <summary>Optional preferred disk serial forwarded as <c>-ExpectedDiskSerial</c>.</summary>
    public string? ExpectedDiskSerial { get; init; }

    /// <summary>Optional override for the runs directory (defaults to <c>out/studio-runs</c> under the repo).</summary>
    public string? RunsDirectory { get; init; }
}

/// <summary>Outcome of a Studio WhatIf dry-run.</summary>
public sealed class DryRunWhatIfResult
{
    public required EngineRunResult EngineResult { get; init; }

    public required string ProfilePath { get; init; }

    public required string PlanOutPath { get; init; }

    /// <summary>PlanOut JSON text after <see cref="Shared.Secrets.SecretRedaction"/>, or empty.</summary>
    public required string RedactedPlanPreview { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();
}
