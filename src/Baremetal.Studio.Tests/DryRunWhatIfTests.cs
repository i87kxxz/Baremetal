using System.IO;
using Baremetal.PowerShellBridge;
using Baremetal.Shared.Models.Events;
using Baremetal.Studio.Services;
using Baremetal.Studio.ViewModels.Pages;

namespace Baremetal.Studio.Tests;

public class DryRunWhatIfTests
{
    private static string EventLine(
        string eventName,
        string? stage = null,
        double? percent = null,
        string? message = null) =>
        new ProvisionEvent
        {
            SchemaVersion = ProvisionEvent.CurrentSchemaVersion,
            Event = eventName,
            Stage = stage,
            Percent = percent,
            Message = message,
            TimestampUtc = DateTimeOffset.Parse("2026-07-28T00:00:00Z"),
        }.ToJsonLine();

    private static IReadOnlyList<string> SampleWhatIfJsonl() =>
    [
        "INFO: host log line (ignored)",
        EventLine("run-started", percent: 0, message: "Provision run starting"),
        EventLine("plan-written", percent: 5, message: "Wrote plan"),
        EventLine("stage-started", "disk", 10, "Disk stage starting"),
        EventLine("stage-completed", "disk", 30, "Disk stage WhatIf complete"),
        EventLine("stage-started", "image", 35, "Image stage starting"),
        EventLine("stage-completed", "image", 55, "Image stage WhatIf complete"),
        EventLine("whatif-completed", percent: 100, message: "WhatIf complete. No changes applied."),
        EventLine("run-completed", percent: 100, message: "Provision run completed (WhatIf)."),
    ];

    [Fact]
    public void BuildInvokeArguments_IncludesWhatIf_NotAllowDestructive()
    {
        var service = new DryRunWhatIfService(new CapturingEngineRunner());
        var args = service.BuildInvokeArguments(
            @"C:\repo\out\studio-runs\run1\profile.yaml",
            @"C:\repo\out\studio-runs\run1\plan.json",
            "BMTEST001");

        Assert.Contains("-WhatIf", args);
        Assert.Contains("-EmitJsonEvents", args);
        Assert.Contains("-Profile", args);
        Assert.Contains("-PlanOut", args);
        Assert.Contains("-ExpectedDiskSerial", args);
        Assert.Contains("BMTEST001", args);

        Assert.DoesNotContain(args, a => a.Contains("AllowDestructive", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("-AllowDestructive", args);
        Assert.Equal("-WhatIf", args[2]);
    }

    [Fact]
    public void BuildInvokeArguments_OmitsSerial_WhenNull()
    {
        var service = new DryRunWhatIfService(new CapturingEngineRunner());
        var args = service.BuildInvokeArguments(
            @"C:\repo\out\studio-runs\run1\profile.yaml",
            @"C:\repo\out\studio-runs\run1\plan.json",
            expectedDiskSerial: null);

        Assert.DoesNotContain("-ExpectedDiskSerial", args);
        Assert.DoesNotContain("-AllowDestructive", args);
    }

    [Fact]
    public void RunFromStdoutFixture_Populates_DryRunProgressItems()
    {
        var repo = CreateTempRepo();
        var vm = new DryRunPageViewModel(
            new DryRunWhatIfService(new CapturingEngineRunner()),
            repo);

        try
        {
            vm.Prepare("name: fixture\n", expectedDiskSerial: "BMTEST001");
            Assert.True(vm.IsRunEnabled);

            var result = EngineProcessRunner.RunFromStdoutFixture(
                SampleWhatIfJsonl(),
                exitCode: 0,
                onEvent: vm.AppendProgress);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(8, result.Events.Count);
            Assert.Equal(8, vm.ProgressItems.Count);
            Assert.Equal("run-started", vm.ProgressItems[0].Event);
            Assert.Equal("disk", vm.ProgressItems[2].Stage);
            Assert.Contains(vm.ProgressItems, p => p.Event == "whatif-completed");
            Assert.Contains("WhatIf complete", vm.ProgressItems[^2].DisplayText, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(repo);
        }
    }

    [Fact]
    public async Task RunWhatIf_ExportsYaml_InvokesBridge_WithoutAllowDestructive()
    {
        var repo = CreateTempRepo();
        var capturing = new CapturingEngineRunner
        {
            OnRun = options =>
            {
                // Simulate PlanOut written by the engine.
                var planIdx = options.Arguments.ToList().IndexOf("-PlanOut");
                Assert.True(planIdx >= 0 && planIdx + 1 < options.Arguments.Count);
                var planPath = options.Arguments[planIdx + 1];
                File.WriteAllText(planPath, """{"profileName":"studio","secret":"should-stay"}""");

                options.OnEvent?.Invoke(new ProvisionEvent
                {
                    SchemaVersion = ProvisionEvent.CurrentSchemaVersion,
                    Event = "run-started",
                    Percent = 0,
                    Message = "start",
                    TimestampUtc = DateTimeOffset.UtcNow,
                });
                options.OnEvent?.Invoke(new ProvisionEvent
                {
                    SchemaVersion = ProvisionEvent.CurrentSchemaVersion,
                    Event = "whatif-completed",
                    Percent = 100,
                    Message = "done password=hunter2",
                    TimestampUtc = DateTimeOffset.UtcNow,
                });

                return new EngineRunResult
                {
                    ExitCode = 0,
                    ShellPath = "fixture",
                    ScriptPath = EngineProcessDefaults.InvokeScriptRelativePath,
                    Events = Array.Empty<ProvisionEvent>(),
                    Warnings = Array.Empty<string>(),
                };
            },
        };

        var service = new DryRunWhatIfService(capturing);
        var vm = new DryRunPageViewModel(service, repo);
        vm.Prepare("name: studio-profile\nimage:\n  path: C:\\images\\demo.wim\n", "BMTEST001");

        Assert.True(vm.RunWhatIfCommand.CanExecute(null));
        await vm.RunWhatIfCommand.ExecuteAsync(null);

        Assert.NotNull(capturing.LastOptions);
        var args = capturing.LastOptions!.Arguments;
        Assert.Contains("-WhatIf", args);
        Assert.Contains("-EmitJsonEvents", args);
        Assert.DoesNotContain("-AllowDestructive", args);
        Assert.DoesNotContain(args, a => a.Contains("AllowDestructive", StringComparison.OrdinalIgnoreCase));

        var profileIdx = args.ToList().IndexOf("-Profile");
        Assert.True(profileIdx >= 0);
        var profilePath = args[profileIdx + 1];
        Assert.True(File.Exists(profilePath));
        Assert.Contains("studio-runs", profilePath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name: studio-profile", File.ReadAllText(profilePath), StringComparison.Ordinal);

        Assert.Equal(2, vm.ProgressItems.Count);
        Assert.False(string.IsNullOrWhiteSpace(vm.PlanPreview));
        Assert.Contains("studio", vm.PlanPreview, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", vm.ProgressItems[^1].Message ?? "", StringComparison.Ordinal);
        Assert.False(vm.IsRunning);
        Assert.True(vm.IsRunEnabled);

        TryDelete(repo);
    }

    [Fact]
    public async Task Cancel_SetsCancellationToken()
    {
        var repo = CreateTempRepo();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capturing = new CapturingEngineRunner
        {
            OnRunAsync = async (options, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    return new EngineRunResult
                    {
                        ExitCode = -1,
                        WasCancelled = true,
                        ShellPath = "fixture",
                        ScriptPath = EngineProcessDefaults.InvokeScriptRelativePath,
                        Events = Array.Empty<ProvisionEvent>(),
                        Warnings = Array.Empty<string>(),
                    };
                }

                return new EngineRunResult
                {
                    ExitCode = 0,
                    ShellPath = "fixture",
                    ScriptPath = EngineProcessDefaults.InvokeScriptRelativePath,
                    Events = Array.Empty<ProvisionEvent>(),
                    Warnings = Array.Empty<string>(),
                };
            },
        };

        var vm = new DryRunPageViewModel(new DryRunWhatIfService(capturing), repo);
        vm.Prepare("name: cancel-test\n", null);

        var runTask = vm.RunWhatIfCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsRunning);
        Assert.True(vm.CancelCommand.CanExecute(null));
        vm.CancelCommand.Execute(null);
        await runTask;

        Assert.False(vm.IsRunning);
        Assert.Contains("cancel", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        TryDelete(repo);
    }

    private static string CreateTempRepo()
    {
        var root = Path.Combine(Path.GetTempPath(), "baremetal-dryrun-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "scripts"));
        File.WriteAllText(Path.Combine(root, "scripts", "invoke-engine.ps1"), "# stub\n");
        return root;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }

    private sealed class CapturingEngineRunner : IEngineProcessRunner
    {
        public EngineRunOptions? LastOptions { get; private set; }

        public Func<EngineRunOptions, EngineRunResult>? OnRun { get; init; }

        public Func<EngineRunOptions, CancellationToken, Task<EngineRunResult>>? OnRunAsync { get; init; }

        public Task<EngineRunResult> RunAsync(
            EngineRunOptions options,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            if (OnRunAsync is not null)
            {
                return OnRunAsync(options, cancellationToken);
            }

            if (OnRun is not null)
            {
                return Task.FromResult(OnRun(options));
            }

            return Task.FromResult(new EngineRunResult
            {
                ExitCode = 0,
                ShellPath = "fixture",
                ScriptPath = EngineProcessDefaults.InvokeScriptRelativePath,
                Events = Array.Empty<ProvisionEvent>(),
                Warnings = Array.Empty<string>(),
            });
        }
    }
}
