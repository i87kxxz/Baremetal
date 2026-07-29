using System.Text;
using Baremetal.Shared.Models.Events;

namespace Baremetal.PowerShellBridge.Tests;

public class EngineProcessRunnerTests
{
    private static string EventLine(string message) =>
        new ProvisionEvent
        {
            SchemaVersion = ProvisionEvent.CurrentSchemaVersion,
            Event = "stage.progress",
            Stage = "IMAGE",
            Percent = 42,
            Message = message,
            TimestampUtc = DateTimeOffset.Parse("2026-07-28T00:00:00Z"),
        }.ToJsonLine();

    private static string CreateTempRepoWithInvokeScript()
    {
        var root = Path.Combine(Path.GetTempPath(), "baremetal-bridge-" + Guid.NewGuid().ToString("N"));
        var scripts = Path.Combine(root, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(
            Path.Combine(scripts, "invoke-engine.ps1"),
            "# stub invoke-engine for bridge unit tests`n",
            Encoding.UTF8);
        return root;
    }

    [Fact]
    public void RunFromStdoutFixture_ParsesJsonl_CapturesExitCode()
    {
        var result = EngineProcessRunner.RunFromStdoutFixture(
            new[]
            {
                "log: starting",
                EventLine("hello"),
                "{bad",
                EventLine("world"),
            },
            exitCode: 7);

        Assert.Equal(7, result.ExitCode);
        Assert.False(result.WasCancelled);
        Assert.Equal(2, result.Events.Count);
        Assert.Single(result.Warnings);
        Assert.Equal(EngineProcessDefaults.InvokeScriptRelativePath, result.ScriptPath);
    }

    [Fact]
    public void RunFromStdoutFixture_AppliesRedaction()
    {
        var forwarded = new List<string?>();
        var result = EngineProcessRunner.RunFromStdoutFixture(
            new[] { EventLine("secret=abc123 leaked") },
            onEvent: e => forwarded.Add(e.Message));

        Assert.DoesNotContain("abc123", result.Events[0].Message);
        Assert.DoesNotContain("abc123", forwarded[0]);
        Assert.Contains("***", result.Events[0].Message);
    }

    [Fact]
    public async Task RunAsync_WithFakeProcess_ParsesStdout_AndExitCode()
    {
        var repo = CreateTempRepoWithInvokeScript();
        try
        {
            FakeEngineProcess? fake = null;
            var factory = new FakeEngineProcessFactory(_ =>
            {
                fake = FakeEngineProcess.FromLines(
                    "host log line",
                    EventLine("password=hunter2"),
                    EventLine("done"));
                fake.Complete(exitCode: 0);
                return fake;
            });

            var runner = new EngineProcessRunner(factory);
            var forwarded = new List<ProvisionEvent>();
            var result = await runner.RunAsync(new EngineRunOptions
            {
                RepositoryRoot = repo,
                Shell = EngineShellKind.PowerShell,
                OnEvent = forwarded.Add,
            });

            Assert.NotNull(fake);
            Assert.Equal(0, result.ExitCode);
            Assert.False(result.WasCancelled);
            Assert.Equal(2, result.Events.Count);
            Assert.DoesNotContain("hunter2", result.Events[0].Message);
            Assert.Contains("***", forwarded[0].Message!);
            Assert.EndsWith("invoke-engine.ps1", result.ScriptPath, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("-File", factory.LastStartInfo!.Arguments, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("invoke-engine.ps1", factory.LastStartInfo.Arguments, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try
            {
                Directory.Delete(repo, recursive: true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }

    [Fact]
    public async Task RunAsync_MalformedLine_DoesNotThrow()
    {
        var repo = CreateTempRepoWithInvokeScript();
        try
        {
            var factory = new FakeEngineProcessFactory(_ =>
            {
                var fake = FakeEngineProcess.FromLines(
                    EventLine("ok"),
                    "{not-json",
                    EventLine("still-ok"));
                fake.Complete(0);
                return fake;
            });

            var warnings = new List<string>();
            var runner = new EngineProcessRunner(factory);
            var result = await runner.RunAsync(new EngineRunOptions
            {
                RepositoryRoot = repo,
                Shell = EngineShellKind.PowerShell,
                OnWarning = warnings.Add,
            });

            Assert.Equal(2, result.Events.Count);
            Assert.Single(result.Warnings);
            Assert.Single(warnings);
        }
        finally
        {
            try
            {
                Directory.Delete(repo, recursive: true);
            }
            catch
            {
                // ignore
            }
        }
    }

    [Fact]
    public async Task RunAsync_Cancellation_KillsProcess()
    {
        var repo = CreateTempRepoWithInvokeScript();
        try
        {
            using var blocking = new BlockingStdoutStream();
            FakeEngineProcess? fake = null;
            var factory = new FakeEngineProcessFactory(_ =>
            {
                fake = new FakeEngineProcess(blocking);
                return fake;
            });

            var runner = new EngineProcessRunner(factory);
            using var cts = new CancellationTokenSource();

            var runTask = runner.RunAsync(
                new EngineRunOptions
                {
                    RepositoryRoot = repo,
                    Shell = EngineShellKind.PowerShell,
                },
                cts.Token);

            // Wait until the reader is blocked on stdout, then cancel.
            Assert.True(blocking.WaitUntilBlocked(TimeSpan.FromSeconds(5)));
            cts.Cancel();

            var result = await runTask;

            Assert.NotNull(fake);
            Assert.True(result.WasCancelled);
            Assert.True(fake!.KillCount >= 1);
            Assert.Equal(-1, result.ExitCode);
        }
        finally
        {
            try
            {
                Directory.Delete(repo, recursive: true);
            }
            catch
            {
                // ignore
            }
        }
    }

    [Fact]
    public async Task RunAsync_PreCancelledToken_KillsImmediately()
    {
        var repo = CreateTempRepoWithInvokeScript();
        try
        {
            FakeEngineProcess? fake = null;
            var factory = new FakeEngineProcessFactory(_ =>
            {
                fake = FakeEngineProcess.FromLines(EventLine("should-not-matter"));
                return fake;
            });

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var runner = new EngineProcessRunner(factory);
            var result = await runner.RunAsync(
                new EngineRunOptions
                {
                    RepositoryRoot = repo,
                    Shell = EngineShellKind.PowerShell,
                },
                cts.Token);

            Assert.True(result.WasCancelled);
            Assert.NotNull(fake);
            Assert.True(fake!.KillCount >= 1);
        }
        finally
        {
            try
            {
                Directory.Delete(repo, recursive: true);
            }
            catch
            {
                // ignore
            }
        }
    }

    [Fact]
    public void BuildStartInfo_TargetsInvokeEngineScript()
    {
        var options = new EngineRunOptions
        {
            RepositoryRoot = @"C:\repo",
            Arguments = new[] { "-WhatIf", "-Profile", @"C:\repo\profiles\demo.yaml" },
        };

        var psi = EngineProcessRunner.BuildStartInfo(
            @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            @"C:\repo\scripts\invoke-engine.ps1",
            @"C:\repo",
            options);

        Assert.Contains("invoke-engine.ps1", psi.Arguments, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-File", psi.Arguments, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-WhatIf", psi.Arguments, StringComparison.Ordinal);
        Assert.Equal(@"C:\repo", psi.WorkingDirectory);
    }

    [Fact]
    public async Task RunAsync_MissingScript_Throws()
    {
        var repo = Path.Combine(Path.GetTempPath(), "baremetal-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        try
        {
            var runner = new EngineProcessRunner(new FakeEngineProcessFactory(
                _ => FakeEngineProcess.FromLines()));
            await Assert.ThrowsAsync<FileNotFoundException>(() =>
                runner.RunAsync(new EngineRunOptions
                {
                    RepositoryRoot = repo,
                    Shell = EngineShellKind.PowerShell,
                }));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }
}
