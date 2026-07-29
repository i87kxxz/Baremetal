namespace Baremetal.PowerShellBridge;

/// <summary>Which PowerShell host to launch for the engine bridge.</summary>
public enum EngineShellKind
{
    /// <summary>Prefer <c>pwsh</c> when available; otherwise <c>powershell.exe</c>.</summary>
    Auto = 0,

    /// <summary>Windows PowerShell (<c>powershell.exe</c>).</summary>
    PowerShell = 1,

    /// <summary>PowerShell 7+ (<c>pwsh</c>).</summary>
    Pwsh = 2,
}
