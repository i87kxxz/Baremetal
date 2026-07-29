using System.IO;
using System.Text;
using Baremetal.Shared.Secrets;

namespace Baremetal.Studio.Services;

/// <summary>
/// Exports Studio diagnostics with <see cref="SecretRedaction"/> applied to every section.
/// </summary>
public sealed class DiagnosticsExport : IDiagnosticsExport
{
    public string BuildExportText(DiagnosticsExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var exportedAt = request.ExportedAtUtc ?? DateTimeOffset.UtcNow;
        var sb = new StringBuilder();
        sb.AppendLine("=== Baremetal Studio Diagnostics ===");
        sb.AppendLine($"exported_at_utc: {exportedAt:O}");
        sb.AppendLine();

        AppendSection(sb, "logs", request.LogText);
        AppendSection(sb, "yaml_preview", request.YamlPreview);
        AppendSection(sb, "plan_preview", request.PlanPreview);

        // Final pass: redact any secret-shaped tokens that span section boundaries.
        return SecretRedaction.Redact(sb.ToString());
    }

    public void WriteExportFile(DiagnosticsExportRequest request, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(full, BuildExportText(request));
    }

    private static void AppendSection(StringBuilder sb, string name, string? content)
    {
        sb.AppendLine($"--- {name} ---");
        if (string.IsNullOrEmpty(content))
        {
            sb.AppendLine("(empty)");
        }
        else
        {
            sb.AppendLine(SecretRedaction.Redact(content));
        }

        sb.AppendLine();
    }
}
