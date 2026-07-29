using System.IO;
using Baremetal.PowerShellBridge;
using Baremetal.Shared.Models.Events;
using Baremetal.Shared.Secrets;

namespace Baremetal.Studio.Services;

/// <summary>
/// Exports wizard YAML under <c>out/studio-runs/</c> and invokes the PowerShell bridge with
/// <c>-WhatIf</c> only (never authorizes destructive provision).
/// </summary>
public sealed class DryRunWhatIfService : IDryRunWhatIfService
{
    private readonly IEngineProcessRunner _runner;

    public DryRunWhatIfService(IEngineProcessRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public IReadOnlyList<string> BuildInvokeArguments(
        string profilePath,
        string planOutPath,
        string? expectedDiskSerial)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(planOutPath);

        var args = new List<string>
        {
            "-Profile",
            Path.GetFullPath(profilePath),
            "-WhatIf",
            "-PlanOut",
            Path.GetFullPath(planOutPath),
            "-EmitJsonEvents",
        };

        if (!string.IsNullOrWhiteSpace(expectedDiskSerial))
        {
            args.Add("-ExpectedDiskSerial");
            args.Add(expectedDiskSerial.Trim());
        }

        // v0.2 Studio must never authorize destructive provision.
        // Do not add destructive-authorize switches (or any erase-related switch).
        return args;
    }

    public async Task<DryRunWhatIfResult> RunAsync(
        DryRunWhatIfRequest request,
        Action<ProvisionEvent>? onEvent = null,
        Action<string>? onWarning = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RepositoryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProfileYaml);

        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var runsRoot = string.IsNullOrWhiteSpace(request.RunsDirectory)
            ? Path.Combine(repoRoot, "out", "studio-runs")
            : Path.GetFullPath(request.RunsDirectory);

        var runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8];
        var runDir = Path.Combine(runsRoot, runId);
        Directory.CreateDirectory(runDir);

        var profilePath = Path.Combine(runDir, "profile.yaml");
        var planOutPath = Path.Combine(runDir, "plan.json");
        await File.WriteAllTextAsync(profilePath, request.ProfileYaml, cancellationToken)
            .ConfigureAwait(false);

        var arguments = BuildInvokeArguments(profilePath, planOutPath, request.ExpectedDiskSerial);

        var engineResult = await _runner.RunAsync(
                new EngineRunOptions
                {
                    RepositoryRoot = repoRoot,
                    Arguments = arguments,
                    OnEvent = onEvent,
                    OnWarning = onWarning,
                },
                cancellationToken)
            .ConfigureAwait(false);

        var planPreview = string.Empty;
        if (File.Exists(planOutPath))
        {
            var raw = await File.ReadAllTextAsync(planOutPath, CancellationToken.None)
                .ConfigureAwait(false);
            planPreview = SecretRedaction.Redact(raw);
        }

        return new DryRunWhatIfResult
        {
            EngineResult = engineResult,
            ProfilePath = profilePath,
            PlanOutPath = planOutPath,
            RedactedPlanPreview = planPreview,
            Arguments = arguments,
        };
    }
}
