using System.Diagnostics;
using System.Text;

namespace Baremetal.PowerShellBridge;

/// <summary>
/// Default <see cref="IEngineProcessRunner"/>: launches powershell/pwsh with
/// <c>scripts/invoke-engine.ps1</c>, streams JSONL events, supports cancellation.
/// </summary>
public sealed class EngineProcessRunner : IEngineProcessRunner
{
    private readonly IEngineProcessFactory _processFactory;

    public EngineProcessRunner()
        : this(new SystemEngineProcessFactory())
    {
    }

    public EngineProcessRunner(IEngineProcessFactory processFactory)
    {
        _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
    }

    public async Task<EngineRunResult> RunAsync(
        EngineRunOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.RepositoryRoot))
        {
            throw new ArgumentException("RepositoryRoot is required.", nameof(options));
        }

        var repoRoot = Path.GetFullPath(options.RepositoryRoot);
        var scriptPath = Path.GetFullPath(
            Path.Combine(repoRoot, options.InvokeScriptRelativePath));

        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException(
                $"Engine invoke script not found: {scriptPath}",
                scriptPath);
        }

        var shellPath = ResolveShellPath(options.Shell);
        var startInfo = BuildStartInfo(shellPath, scriptPath, repoRoot, options);

        using var process = _processFactory.Start(startInfo);
        var wasCancelled = false;

        await using var registration = cancellationToken.Register(() =>
        {
            wasCancelled = true;
            TryKill(process);
        });

        if (cancellationToken.IsCancellationRequested)
        {
            wasCancelled = true;
            TryKill(process);
        }

        EngineJsonlStdoutReader.ReadResult readResult;
        try
        {
            readResult = await EngineJsonlStdoutReader.ReadAsync(
                    process.StandardOutput,
                    options.OnEvent,
                    options.OnWarning,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            TryKill(process);
            readResult = new EngineJsonlStdoutReader.ReadResult
            {
                Events = Array.Empty<Shared.Models.Events.ProvisionEvent>(),
                Warnings = Array.Empty<string>(),
            };
        }

        // Prefer events collected via callbacks so a mid-stream cancel still keeps progress.
        // Re-read is unnecessary; ReadAsync already invoked OnEvent. When OCE loses the
        // return value, fall back to empty — tests that need partial events use soft-cancel
        // via IsCancellationRequested between lines (see EngineJsonlStdoutReader).

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Some fakes may complete without a real wait.
        }

        var exitCode = -1;
        try
        {
            if (process.HasExited)
            {
                exitCode = process.ExitCode;
            }
        }
        catch
        {
            exitCode = -1;
        }

        return new EngineRunResult
        {
            ExitCode = exitCode,
            WasCancelled = wasCancelled || cancellationToken.IsCancellationRequested,
            ShellPath = shellPath,
            ScriptPath = scriptPath,
            Events = readResult.Events,
            Warnings = readResult.Warnings,
        };
    }

    /// <summary>
    /// Process an in-memory stdout fixture without launching a process.
    /// Applies JSONL parsing and secret redaction the same way as a live run.
    /// </summary>
    public static EngineRunResult RunFromStdoutFixture(
        IEnumerable<string> stdoutLines,
        int exitCode = 0,
        Action<Shared.Models.Events.ProvisionEvent>? onEvent = null,
        Action<string>? onWarning = null,
        string scriptPath = EngineProcessDefaults.InvokeScriptRelativePath)
    {
        ArgumentNullException.ThrowIfNull(stdoutLines);

        var read = EngineJsonlStdoutReader.ReadLines(stdoutLines, onEvent, onWarning);

        return new EngineRunResult
        {
            ExitCode = exitCode,
            WasCancelled = false,
            ShellPath = "fixture",
            ScriptPath = scriptPath,
            Events = read.Events,
            Warnings = read.Warnings,
        };
    }

    internal static ProcessStartInfo BuildStartInfo(
        string shellPath,
        string scriptPath,
        string repoRoot,
        EngineRunOptions options)
    {
        var fileName = Path.GetFileName(shellPath);
        var isWindowsPowerShell = fileName.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("powershell", StringComparison.OrdinalIgnoreCase);

        var args = new StringBuilder();
        args.Append("-NoProfile ");
        if (isWindowsPowerShell)
        {
            args.Append("-NonInteractive -ExecutionPolicy Bypass ");
        }
        else
        {
            args.Append("-NonInteractive ");
        }

        args.Append("-File ");
        args.Append(QuoteArgument(scriptPath));

        foreach (var arg in options.Arguments)
        {
            args.Append(' ');
            args.Append(QuoteArgument(arg));
        }

        return new ProcessStartInfo
        {
            FileName = shellPath,
            Arguments = args.ToString(),
            WorkingDirectory = options.WorkingDirectory ?? repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
    }

    internal static string ResolveShellPath(EngineShellKind shell)
    {
        return shell switch
        {
            EngineShellKind.Pwsh => FindExecutable("pwsh")
                ?? throw new FileNotFoundException("pwsh was not found on PATH."),
            EngineShellKind.PowerShell => FindExecutable("powershell")
                ?? FindExecutable("powershell.exe")
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "WindowsPowerShell",
                    "v1.0",
                    "powershell.exe"),
            _ => FindExecutable("pwsh")
                ?? FindExecutable("powershell")
                ?? FindExecutable("powershell.exe")
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "WindowsPowerShell",
                    "v1.0",
                    "powershell.exe"),
        };
    }

    private static void TryKill(IEngineProcess process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best-effort kill on cancel.
        }
    }

    private static string? FindExecutable(string name)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
        {
            return null;
        }

        var extensions = OperatingSystem.IsWindows()
            ? new[] { ".exe", ".cmd", ".bat", string.Empty }
            : new[] { string.Empty };

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in extensions)
            {
                var candidateName = name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || ext.Length == 0
                    ? name
                    : name + ext;
                var candidate = Path.Combine(dir.Trim('"'), candidateName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string QuoteArgument(string value)
    {
        if (value.Length > 0
            && value.IndexOfAny(new[] { ' ', '\t', '"', '\'' }) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
