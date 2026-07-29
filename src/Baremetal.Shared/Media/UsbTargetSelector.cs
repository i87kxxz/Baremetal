using System.Text;
using Baremetal.Shared.Disks;

namespace Baremetal.Shared.Media;

/// <summary>Filters disk inventory to safe USB media write targets.</summary>
public static class UsbTargetSelector
{
    /// <summary>
    /// Allow BusType=USB and/or removable. Exclude System / Boot / WinPE source disks.
    /// </summary>
    public static IReadOnlyList<DiskInventoryItem> FilterCandidates(IEnumerable<DiskInventoryItem> disks)
    {
        ArgumentNullException.ThrowIfNull(disks);
        return disks
            .Where(IsCandidate)
            .OrderBy(static d => d.Number)
            .ToArray();
    }

    public static bool IsCandidate(DiskInventoryItem disk)
    {
        ArgumentNullException.ThrowIfNull(disk);
        if (disk.IsSystem || disk.IsBoot || disk.IsWinPeSource)
        {
            return false;
        }

        var bus = disk.BusType?.Trim() ?? string.Empty;
        var isUsb = bus.Equals("USB", StringComparison.OrdinalIgnoreCase);
        return isUsb || disk.IsRemovable;
    }

    /// <summary>
    /// Strip control chars and CLI-hostile quotes so ERASE-&lt;serial&gt; is safe to type and pass to PowerShell.
    /// When the cleaned serial is too short/ambiguous, fall back to DISK{n}-{bus}-{sizeBytes}.
    /// </summary>
    public static string NormalizeSerial(
        string? serial,
        int diskNumber = -1,
        string? busType = null,
        ulong? sizeBytes = null)
    {
        var cleaned = SanitizePrintableAscii(serial);
        if (cleaned.Length >= 2)
        {
            return cleaned;
        }

        var bus = SanitizePrintableAscii(busType);
        if (string.IsNullOrEmpty(bus))
        {
            bus = "UNK";
        }

        var n = diskNumber >= 0 ? diskNumber : 0;
        var size = sizeBytes ?? 0;
        return $"DISK{n}-{bus}-{size}";
    }

    /// <summary>Confirm-phrase serial for a live inventory row (sanitized + unique fallback).</summary>
    public static string ResolveConfirmSerial(DiskInventoryItem disk)
    {
        ArgumentNullException.ThrowIfNull(disk);
        return NormalizeSerial(disk.Serial, disk.Number, disk.BusType, disk.SizeBytes);
    }

    /// <summary>Build confirmation phrase ERASE-&lt;serial&gt; (string-only; no disk fallback metadata).</summary>
    public static string BuildConfirmPhrase(string? serial)
    {
        var cleaned = SanitizePrintableAscii(serial);
        var s = cleaned.Length >= 2 ? cleaned : "UNKNOWN";
        return "ERASE-" + s;
    }

    /// <summary>Build confirmation phrase using disk number/bus/size fallback when serial is unusable.</summary>
    public static string BuildConfirmPhrase(DiskInventoryItem disk) =>
        "ERASE-" + ResolveConfirmSerial(disk);

    public static bool MatchesConfirmPhrase(string? serial, string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return false;
        }

        return typed.Trim().Equals(BuildConfirmPhrase(serial), StringComparison.Ordinal);
    }

    public static bool MatchesConfirmPhrase(DiskInventoryItem disk, string? typed)
    {
        ArgumentNullException.ThrowIfNull(disk);
        if (string.IsNullOrWhiteSpace(typed))
        {
            return false;
        }

        return typed.Trim().Equals(BuildConfirmPhrase(disk), StringComparison.Ordinal);
    }

    /// <summary>Printable ASCII without quotes/backticks/backslashes (CLI-safe).</summary>
    internal static string SanitizePrintableAscii(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is >= (char)0x20 and <= (char)0x7E && c is not '"' and not '`' and not '\\')
            {
                sb.Append(c);
            }
        }

        return sb.ToString().Trim();
    }
}

/// <summary>Preflight checks before USB wipe/write.</summary>
public static class UsbMediaPreflight
{
    /// <summary>
    /// Reject when the source ISO/WIM/ESD resides on the same physical disk being written.
    /// </summary>
    public static UsbPreflightResult Evaluate(
        DiskInventoryItem target,
        string sourcePath,
        long requiredBytes,
        IReadOnlyDictionary<string, int>? pathToDiskNumber = null)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return UsbPreflightResult.Fail("Source image path is required for preflight.");
        }

        string fullSource;
        try
        {
            fullSource = Path.GetFullPath(sourcePath);
        }
        catch (Exception ex)
        {
            return UsbPreflightResult.Fail($"Invalid source path: {ex.Message}");
        }

        // Capacity: target size must cover required staging payload (+ small slack).
        var targetBytes = target.SizeBytes ?? (ulong)Math.Max(0, target.SizeGib * 1024d * 1024d * 1024d);
        if (requiredBytes > 0 && targetBytes > 0 && (ulong)requiredBytes > targetBytes)
        {
            return UsbPreflightResult.Fail(
                $"USB capacity too small: need ~{FormatGib(requiredBytes)} GiB, target has ~{FormatGib((long)targetBytes)} GiB.");
        }

        if (pathToDiskNumber is not null)
        {
            var root = Path.GetPathRoot(fullSource);
            if (!string.IsNullOrWhiteSpace(root))
            {
                var normalizedRoot = root.TrimEnd('\\', '/');
                foreach (var pair in pathToDiskNumber)
                {
                    var key = pair.Key.TrimEnd('\\', '/');
                    if (normalizedRoot.Equals(key, StringComparison.OrdinalIgnoreCase) &&
                        pair.Value == target.Number)
                    {
                        return UsbPreflightResult.Fail(
                            "Source image resides on the same USB disk being written. Copy the ISO/WIM/ESD elsewhere first.");
                    }

                    if (fullSource.StartsWith(pair.Key.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                        pair.Value == target.Number)
                    {
                        return UsbPreflightResult.Fail(
                            "Source image resides on the same USB disk being written. Copy the ISO/WIM/ESD elsewhere first.");
                    }
                }
            }
        }

        var warnings = new List<string>();
        if (target.WarnsAsFixedUsb)
        {
            warnings.Add(
                "Selected disk appears as Fixed (USB-as-fixed). Double-check model/serial before erase.");
        }

        return UsbPreflightResult.Ok(warnings);
    }

    private static string FormatGib(long bytes) =>
        (bytes / (1024d * 1024d * 1024d)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class UsbPreflightResult
{
    public bool Succeeded { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public static UsbPreflightResult Ok(IEnumerable<string>? warnings = null) =>
        new() { Succeeded = true, Warnings = warnings?.ToArray() ?? Array.Empty<string>() };

    public static UsbPreflightResult Fail(string error) =>
        new() { Succeeded = false, Error = error };
}
