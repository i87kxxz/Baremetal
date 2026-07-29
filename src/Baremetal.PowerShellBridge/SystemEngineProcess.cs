using System.Diagnostics;
using System.Text;

namespace Baremetal.PowerShellBridge;

/// <summary><see cref="IEngineProcess"/> backed by <see cref="Process"/>.</summary>
public sealed class SystemEngineProcess : IEngineProcess
{
    private readonly Process _process;
    private bool _disposed;

    public SystemEngineProcess(Process process)
    {
        _process = process ?? throw new ArgumentNullException(nameof(process));
        if (_process.StandardOutput is null)
        {
            throw new InvalidOperationException("Process was started without redirected standard output.");
        }
    }

    public StreamReader StandardOutput => _process.StandardOutput;

    public bool HasExited
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    public int ExitCode => _process.ExitCode;

    public Task WaitForExitAsync(CancellationToken cancellationToken = default) =>
        _process.WaitForExitAsync(cancellationToken);

    public void Kill(bool entireProcessTree = true)
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree);
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited / never started.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _process.Dispose();
    }
}

/// <summary>Default factory that starts real OS processes.</summary>
public sealed class SystemEngineProcessFactory : IEngineProcessFactory
{
    public IEngineProcess Start(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);

        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.CreateNoWindow = true;
        startInfo.StandardOutputEncoding ??= Encoding.UTF8;
        startInfo.StandardErrorEncoding ??= Encoding.UTF8;

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException($"Failed to start process '{startInfo.FileName}'.");
        }

        // Drain stderr so the child cannot block on a full pipe.
        _ = process.StandardError.ReadToEndAsync();

        return new SystemEngineProcess(process);
    }
}
