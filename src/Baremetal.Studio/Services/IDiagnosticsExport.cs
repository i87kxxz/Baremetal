namespace Baremetal.Studio.Services;

/// <summary>
/// Builds Studio diagnostics bundles (logs / YAML / plan preview) with secret redaction applied.
/// </summary>
public interface IDiagnosticsExport
{
    /// <summary>Concatenate sections and redact password-like tokens before returning text.</summary>
    string BuildExportText(DiagnosticsExportRequest request);

    /// <summary>Write a redacted diagnostics bundle to <paramref name="path"/>.</summary>
    void WriteExportFile(DiagnosticsExportRequest request, string path);
}

/// <summary>Inputs for a Studio diagnostics export. All sections are optional.</summary>
public sealed class DiagnosticsExportRequest
{
    public string? LogText { get; init; }

    public string? YamlPreview { get; init; }

    public string? PlanPreview { get; init; }

    public DateTimeOffset? ExportedAtUtc { get; init; }
}
