using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Baremetal.Shared.Disks;

/// <summary>
/// Invokes PowerShell Storage <c>Get-Disk</c> only — never Clear-Disk, Initialize-Disk, Format-Volume, or clean.
/// Studio v0.2 display-only path.
/// </summary>
public sealed class ProcessStorageDiskEnumerator : IReadOnlyDiskEnumerator
{
    /// <summary>
    /// Explicit allowlisted script. Grep targets: must not contain Clear-Disk, Initialize-Disk,
    /// Format-Volume, AllowDestructive, or diskpart clean.
    /// </summary>
    public const string ReadOnlyInventoryScript =
        "Import-Module Storage -ErrorAction Stop | Out-Null; " +
        "Get-Disk -ErrorAction Stop | Where-Object { $_.Number -ge 0 } | ForEach-Object { " +
        "$bus = [string]$_.BusType; " +
        "$rawSerial = [string]$_.SerialNumber; " +
        "$sb = New-Object System.Text.StringBuilder; " +
        "foreach ($ch in $rawSerial.ToCharArray()) { " +
        "$code = [int][char]$ch; " +
        "if ($code -ge 32 -and $code -le 126 -and $ch -ne [char]34 -and $ch -ne [char]96 -and $ch -ne [char]92) { " +
        "[void]$sb.Append($ch) } }; " +
        "$serial = $sb.ToString().Trim(); " +
        "if ([string]::IsNullOrWhiteSpace($serial) -or $serial.Length -lt 2) { " +
        "$serial = 'DISK' + $_.Number + '-' + $bus + '-' + [uint64]$_.Size }; " +
        "$removable = ($bus -eq 'USB' -or $bus -eq 'SD'); " +
        "[pscustomobject]@{ " +
        "number = [int]$_.Number; " +
        "serial = $serial; " +
        "busType = $bus; " +
        "sizeBytes = [uint64]$_.Size; " +
        "sizeGib = [math]::Round(([double]$_.Size) / 1GB, 2); " +
        "friendlyName = [string]$_.FriendlyName; " +
        "model = [string]$_.Model; " +
        "partitionStyle = [string]$_.PartitionStyle; " +
        "isRemovable = [bool]$removable; " +
        "isSystem = [bool]$_.IsSystem; " +
        "isBoot = [bool]$_.IsBoot; " +
        "isWinPeSource = $false " +
        "} } | ConvertTo-Json -Compress -Depth 4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Func<string?> _resolvePowerShellPath;

    public ProcessStorageDiskEnumerator(Func<string?>? resolvePowerShellPath = null)
    {
        _resolvePowerShellPath = resolvePowerShellPath ?? ResolveDefaultPowerShellPath;
    }

    public ReadOnlyDiskEnumResult Enumerate()
    {
        // Safety: refuse to run if the allowlisted script was tampered with to include destructive APIs.
        if (ContainsForbiddenApi(ReadOnlyInventoryScript))
        {
            return new ReadOnlyDiskEnumResult
            {
                Succeeded = false,
                Error = "Read-only disk enumerator script contains forbidden destructive APIs.",
            };
        }

        var shell = _resolvePowerShellPath();
        if (string.IsNullOrWhiteSpace(shell) || !File.Exists(shell))
        {
            return new ReadOnlyDiskEnumResult
            {
                Succeeded = false,
                EnumeratorUnavailable = true,
                Error = "PowerShell is unavailable; cannot query live disk inventory.",
            };
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = shell,
                ArgumentList =
                {
                    "-NoProfile",
                    "-NonInteractive",
                    "-ExecutionPolicy",
                    "Bypass",
                    "-Command",
                    ReadOnlyInventoryScript,
                },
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
                return new ReadOnlyDiskEnumResult
                {
                    Succeeded = false,
                    EnumeratorUnavailable = true,
                    Error = "Failed to start PowerShell for disk inventory.",
                };
            }

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                return new ReadOnlyDiskEnumResult
                {
                    Succeeded = false,
                    Error = $"Get-Disk inventory failed (exit {process.ExitCode}): {TrimOneLine(detail)}",
                };
            }

            var disks = ParseInventoryJson(stdout);
            return new ReadOnlyDiskEnumResult
            {
                Succeeded = true,
                Disks = disks,
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new ReadOnlyDiskEnumResult
            {
                Succeeded = false,
                EnumeratorUnavailable = true,
                Error = $"Disk inventory enumerator unavailable: {ex.Message}",
            };
        }
    }

    /// <summary>True when <paramref name="script"/> references Studio-forbidden destructive disk APIs.</summary>
    public static bool ContainsForbiddenApi(string script)
    {
        if (string.IsNullOrEmpty(script))
        {
            return false;
        }

        // Studio path must never call these.
        string[] forbidden =
        [
            "Clear-Disk",
            "Initialize-Disk",
            "Format-Volume",
            "AllowDestructive",
            "diskpart",
        ];

        foreach (var token in forbidden)
        {
            if (script.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static IReadOnlyList<DiskInventoryItem> ParseInventoryJson(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return Array.Empty<DiskInventoryItem>();
        }

        var trimmed = stdout.Trim();
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize<List<DiskInventoryItem>>(trimmed, JsonOptions)
                       ?? new List<DiskInventoryItem>();
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var one = JsonSerializer.Deserialize<DiskInventoryItem>(trimmed, JsonOptions);
                return one is null ? Array.Empty<DiskInventoryItem>() : new[] { one };
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Invalid Get-Disk JSON inventory: {ex.Message}", ex);
        }

        return Array.Empty<DiskInventoryItem>();
    }

    internal static string? ResolveDefaultPowerShellPath()
    {
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.System);
        foreach (var name in new[] { "pwsh.exe", "powershell.exe" })
        {
            var candidate = Path.Combine(systemRoot, "WindowsPowerShell", "v1.0", name);
            if (name == "pwsh.exe")
            {
                // Prefer pwsh on PATH via where; fall back below.
                continue;
            }

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var powershell = Path.Combine(systemRoot, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (File.Exists(powershell))
        {
            return powershell;
        }

        // Optional PowerShell 7 locations.
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pwsh = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
        return File.Exists(pwsh) ? pwsh : null;
    }

    private static string TrimOneLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(no output)";
        }

        var line = text.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        return line.Length <= 240 ? line : string.Concat(line.AsSpan(0, 240), "…");
    }
}
