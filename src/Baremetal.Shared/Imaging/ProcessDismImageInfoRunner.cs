using System.Diagnostics;
using System.Text;

namespace Baremetal.Shared.Imaging;

/// <summary>
/// Invokes the host <c>dism.exe</c> with read-only <c>/Get-ImageInfo</c> only.
/// Gracefully reports unavailability when DISM is missing or cannot start.
/// </summary>
public sealed class ProcessDismImageInfoRunner : IDismImageInfoRunner
{
    public const string GetImageInfoSwitch = "/Get-ImageInfo";

    private readonly Func<string?> _resolveDismPath;

    public ProcessDismImageInfoRunner(Func<string?>? resolveDismPath = null)
    {
        _resolveDismPath = resolveDismPath ?? ResolveDefaultDismPath;
    }

    public DismImageInfoResult GetImageInfo(string imageFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageFilePath);

        var dismPath = _resolveDismPath();
        if (string.IsNullOrWhiteSpace(dismPath) || !File.Exists(dismPath))
        {
            return new DismImageInfoResult
            {
                Succeeded = false,
                DismUnavailable = true,
                Error = "DISM is unavailable on this host; cannot inspect the image file.",
            };
        }

        // Read-only inspection only — never Apply-Image, Delete-Image, or Cleanup-Image.
        var args = $"{GetImageInfoSwitch} /ImageFile:\"{imageFilePath}\"";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = dismPath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return new DismImageInfoResult
                {
                    Succeeded = false,
                    DismUnavailable = true,
                    Error = "Failed to start DISM process.",
                };
            }

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                return new DismImageInfoResult
                {
                    Succeeded = false,
                    ExitCode = process.ExitCode,
                    StdOut = stdout,
                    StdErr = stderr,
                    Error = $"DISM Get-ImageInfo failed (exit {process.ExitCode}): {TrimOneLine(detail)}",
                };
            }

            return new DismImageInfoResult
            {
                Succeeded = true,
                ExitCode = 0,
                StdOut = stdout,
                StdErr = stderr,
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new DismImageInfoResult
            {
                Succeeded = false,
                DismUnavailable = true,
                Error = $"DISM is unavailable: {ex.Message}",
            };
        }
    }

    internal static string ResolveDefaultDismPath()
    {
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var candidate = Path.Combine(systemRoot, "dism.exe");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        candidate = Path.Combine(windir, "System32", "dism.exe");
        return File.Exists(candidate) ? candidate : string.Empty;
    }

    private static string TrimOneLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(no output)";
        }

        var line = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return line.Length <= 240 ? line : line[..240] + "…";
    }
}
