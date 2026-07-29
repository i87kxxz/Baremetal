using Baremetal.Shared.Models.Events;

namespace Baremetal.PowerShellBridge;

/// <summary>Options for launching <c>scripts/invoke-engine.ps1</c> and consuming its JSONL stdout.</summary>
public sealed class EngineRunOptions
{
    /// <summary>Absolute path to the baremetal repository root.</summary>
    public required string RepositoryRoot { get; init; }

    /// <summary>
    /// Path to the invoke script relative to <see cref="RepositoryRoot"/>.
    /// Defaults to <c>scripts/invoke-engine.ps1</c>.
    /// </summary>
    public string InvokeScriptRelativePath { get; init; } = EngineProcessDefaults.InvokeScriptRelativePath;

    /// <summary>Which shell executable to use.</summary>
    public EngineShellKind Shell { get; init; } = EngineShellKind.Auto;

    /// <summary>Additional arguments forwarded to the invoke script after <c>-File</c>.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();

    /// <summary>Optional working directory (defaults to <see cref="RepositoryRoot"/>).</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>Raised for each successfully parsed (and redacted) <see cref="ProvisionEvent"/>.</summary>
    public Action<ProvisionEvent>? OnEvent { get; init; }

    /// <summary>Raised for malformed JSONL lines and other non-fatal issues.</summary>
    public Action<string>? OnWarning { get; init; }
}
