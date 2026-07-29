using System.Diagnostics;

namespace Baremetal.PowerShellBridge;

/// <summary>Creates <see cref="IEngineProcess"/> instances from <see cref="ProcessStartInfo"/>.</summary>
public interface IEngineProcessFactory
{
    IEngineProcess Start(ProcessStartInfo startInfo);
}
