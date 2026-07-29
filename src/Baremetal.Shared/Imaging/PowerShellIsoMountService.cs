using System.Diagnostics;
using System.Text;

namespace Baremetal.Shared.Imaging;

/// <summary>
/// Mounts ISO files via PowerShell <c>Mount-DiskImage</c> / <c>Dismount-DiskImage</c> (read-only intent).
/// </summary>
public sealed class PowerShellIsoMountService : IIsoMountService
{
    public IsoMountSession Mount(string isoPath)
    {
        if (string.IsNullOrWhiteSpace(isoPath))
        {
            throw new ArgumentException("ISO path is required.", nameof(isoPath));
        }

        var full = Path.GetFullPath(isoPath);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException("ISO not found.", full);
        }

        // Mount and print the first assigned drive letter (e.g. "E").
        var mountScript =
            "$ErrorActionPreference='Stop'; " +
            "$img = Mount-DiskImage -ImagePath " + QuotePs(full) + " -PassThru; " +
            "$img = Get-DiskImage -ImagePath " + QuotePs(full) + "; " +
            "$vol = $img | Get-Volume; " +
            "if (-not $vol -or -not $vol.DriveLetter) { throw 'ISO mounted but no drive letter was assigned.' }; " +
            "[string]$vol.DriveLetter";

        var letter = RunPowerShell(mountScript).Trim().TrimEnd(':');
        if (letter.Length != 1 || !char.IsLetter(letter[0]))
        {
            TryDismount(full);
            throw new InvalidOperationException(
                $"Failed to resolve a drive letter after mounting ISO (got '{letter}').");
        }

        var root = letter.ToUpperInvariant() + ":\\";
        return new IsoMountSession(root, () => TryDismount(full));
    }

    private static void TryDismount(string isoPath)
    {
        try
        {
            RunPowerShell(
                "$ErrorActionPreference='Stop'; " +
                "Dismount-DiskImage -ImagePath " + QuotePs(isoPath) + " | Out-Null");
        }
        catch
        {
            // Best-effort.
        }
    }

    private static string QuotePs(string path) =>
        "'" + path.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string RunPowerShell(string script)
    {
        var bytes = Encoding.Unicode.GetBytes(script);
        var encoded = Convert.ToBase64String(bytes);

        var psi = new ProcessStartInfo
        {
            FileName = ResolveShell(),
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start PowerShell for ISO mount.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new TimeoutException("PowerShell ISO mount timed out.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
        }

        return stdout;
    }

    private static string ResolveShell()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var powershell = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (File.Exists(powershell))
        {
            return powershell;
        }

        return "powershell.exe";
    }
}
