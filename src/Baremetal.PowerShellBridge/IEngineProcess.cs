namespace Baremetal.PowerShellBridge;

/// <summary>Abstraction over a launched engine host process (real or fake).</summary>
public interface IEngineProcess : IDisposable
{
    StreamReader StandardOutput { get; }

    bool HasExited { get; }

    int ExitCode { get; }

    Task WaitForExitAsync(CancellationToken cancellationToken = default);

    void Kill(bool entireProcessTree = true);
}
