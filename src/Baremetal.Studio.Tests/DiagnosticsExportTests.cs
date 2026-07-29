using System.IO;
using Baremetal.Studio.Services;

namespace Baremetal.Studio.Tests;

public class DiagnosticsExportTests
{
    private readonly IDiagnosticsExport _export = new DiagnosticsExport();

    [Fact]
    public void BuildExportText_RedactsPasswordLikeStringsInAllSections()
    {
        const string secret = "SuperSecretHunter2!";
        var text = _export.BuildExportText(new DiagnosticsExportRequest
        {
            LogText = $"engine: password={secret} ok",
            YamlPreview = $"name: demo\n# note password: {secret}\nusers:\n  - name: a",
            PlanPreview = $$"""{"stage":"disk","message":"credential={{secret}}"}""",
            ExportedAtUtc = DateTimeOffset.Parse("2026-07-28T00:00:00Z"),
        });

        Assert.DoesNotContain(secret, text);
        Assert.Contains("***", text);
        Assert.Contains("--- logs ---", text);
        Assert.Contains("--- yaml_preview ---", text);
        Assert.Contains("--- plan_preview ---", text);
        Assert.Contains("password=***", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildExportText_LeavesNonSecretText()
    {
        const string log = "Applying image kind=synthetic index=1";
        var text = _export.BuildExportText(new DiagnosticsExportRequest
        {
            LogText = log,
            YamlPreview = "name: safe-profile",
            PlanPreview = """{"profileName":"safe-profile"}""",
        });

        Assert.Contains(log, text);
        Assert.Contains("name: safe-profile", text);
        Assert.Contains("safe-profile", text);
    }

    [Fact]
    public void WriteExportFile_WritesRedactedBundle()
    {
        var path = Path.Combine(Path.GetTempPath(), "baremetal-diag-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            const string secret = "tokensecret99";
            _export.WriteExportFile(
                new DiagnosticsExportRequest
                {
                    LogText = $"api_key={secret}",
                    YamlPreview = null,
                    PlanPreview = null,
                },
                path);

            Assert.True(File.Exists(path));
            var written = File.ReadAllText(path);
            Assert.DoesNotContain(secret, written);
            Assert.Contains("***", written);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
