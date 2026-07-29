using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Baremetal.Shared.Models.Events;
using Baremetal.Studio.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Baremetal.Studio.ViewModels.Pages;

/// <summary>
/// Wave 6 DryRun step: exports wizard YAML and runs <c>invoke-engine.ps1 -WhatIf</c>
/// via the PowerShell bridge. Never starts destructive provision.
/// </summary>
public partial class DryRunPageViewModel : ObservableObject
{
    private readonly IDryRunWhatIfService _dryRun;
    private readonly string _repositoryRoot;
    private CancellationTokenSource? _cts;

    public DryRunPageViewModel(IDryRunWhatIfService dryRunWhatIfService, string repositoryRoot)
    {
        _dryRun = dryRunWhatIfService ?? throw new ArgumentNullException(nameof(dryRunWhatIfService));
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        _repositoryRoot = Path.GetFullPath(repositoryRoot);
    }

    public ObservableCollection<DryRunProgressItem> ProgressItems { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunWhatIfCommand))]
    private string _profileYaml = string.Empty;

    [ObservableProperty]
    private string? _expectedDiskSerial;

    [ObservableProperty]
    private string _statusMessage =
        "Export the wizard profile and run WhatIf (ordered operations only — no disk erase).";

    [ObservableProperty]
    private string _planPreview = string.Empty;

    [ObservableProperty]
    private string _commandPreview = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunWhatIfCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(IsRunEnabled))]
    private bool _isRunning;

    /// <summary>WhatIf Run is enabled when profile YAML is ready and no run is in progress.</summary>
    public bool IsRunEnabled => CanRunWhatIf();

    public bool CanProceed => false;

    /// <summary>Seed the step from the current wizard profile (called when entering DryRun).</summary>
    public void Prepare(string profileYaml, string? expectedDiskSerial)
    {
        ProfileYaml = profileYaml ?? string.Empty;
        ExpectedDiskSerial = string.IsNullOrWhiteSpace(expectedDiskSerial)
            ? null
            : expectedDiskSerial.Trim();

        var args = _dryRun.BuildInvokeArguments(
            Path.Combine(_repositoryRoot, "out", "studio-runs", "profile.yaml"),
            Path.Combine(_repositoryRoot, "out", "studio-runs", "plan.json"),
            ExpectedDiskSerial);

        CommandPreview = "scripts/invoke-engine.ps1 " + string.Join(' ', args.Select(QuoteForPreview));
        StatusMessage = string.IsNullOrWhiteSpace(ProfileYaml)
            ? "No profile YAML available. Go back to Review."
            : "Ready to run WhatIf. PlanOut will appear below after completion.";
        OnPropertyChanged(nameof(IsRunEnabled));
        RunWhatIfCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Apply parsed events to the progress list (used by live runs and stdout-fixture tests).
    /// </summary>
    public void AppendProgress(ProvisionEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var item = DryRunProgressItem.FromEvent(evt);
        InvokeOnUi(() => ProgressItems.Add(item));
    }

    private bool CanRunWhatIf() =>
        !IsRunning && !string.IsNullOrWhiteSpace(ProfileYaml);

    [RelayCommand(CanExecute = nameof(CanRunWhatIf))]
    private async Task RunWhatIfAsync()
    {
        if (!CanRunWhatIf())
        {
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        ProgressItems.Clear();
        PlanPreview = string.Empty;
        IsRunning = true;
        StatusMessage = "Running WhatIf…";

        try
        {
            var result = await _dryRun.RunAsync(
                    new DryRunWhatIfRequest
                    {
                        RepositoryRoot = _repositoryRoot,
                        ProfileYaml = ProfileYaml,
                        ExpectedDiskSerial = ExpectedDiskSerial,
                    },
                    onEvent: AppendProgress,
                    onWarning: warning =>
                        InvokeOnUi(() =>
                            StatusMessage = "Warning: " + warning),
                    cancellationToken: token)
                .ConfigureAwait(true);

            CommandPreview = "scripts/invoke-engine.ps1 " + string.Join(' ', result.Arguments.Select(QuoteForPreview));
            PlanPreview = result.RedactedPlanPreview;

            if (result.EngineResult.WasCancelled || token.IsCancellationRequested)
            {
                StatusMessage = "WhatIf cancelled.";
            }
            else if (result.EngineResult.ExitCode == 0)
            {
                StatusMessage =
                    $"WhatIf complete (exit {result.EngineResult.ExitCode}). " +
                    $"{ProgressItems.Count} event(s). PlanOut: {result.PlanOutPath}";
            }
            else
            {
                StatusMessage =
                    $"WhatIf finished with exit {result.EngineResult.ExitCode}. " +
                    $"{ProgressItems.Count} event(s).";
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "WhatIf cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = "WhatIf failed: " + ex.Message;
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        _cts?.Cancel();
        StatusMessage = "Cancelling WhatIf…";
    }

    private bool CanCancel() => IsRunning;

    private static void InvokeOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.Invoke(action, DispatcherPriority.DataBind);
    }

    private static string QuoteForPreview(string value)
    {
        if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
