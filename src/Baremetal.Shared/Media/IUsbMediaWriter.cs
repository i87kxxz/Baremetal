using Baremetal.Shared.Disks;

namespace Baremetal.Shared.Media;

/// <summary>
/// Writes staged Baremetal media to a USB target.
/// Production path uses an elevated PowerShell helper; CI uses <see cref="MockUsbMediaWriter"/>.
/// </summary>
public interface IUsbMediaWriter
{
    UsbMediaWriteResult Write(UsbMediaWriteRequest request);
}

public sealed class UsbMediaWriteRequest
{
    public required DiskInventoryItem TargetDisk { get; init; }

    /// <summary>Staging root produced by <see cref="IProvisioningMediaBuilder"/>.</summary>
    public required string StagingRoot { get; init; }

    /// <summary>Must equal ERASE-&lt;serial&gt;.</summary>
    public required string ConfirmPhrase { get; init; }

    /// <summary>When true, describe partitions/labels/files without wiping.</summary>
    public bool WhatIf { get; init; }

    /// <summary>Original source path (ISO/WIM/ESD) for same-disk preflight.</summary>
    public string? SourcePath { get; init; }

    /// <summary>Optional map of path-root → disk number for same-disk rejection.</summary>
    public IReadOnlyDictionary<string, int>? SourcePathToDiskNumber { get; init; }

    /// <summary>Bytes required on target (payload + WinPE). 0 skips capacity numeric check.</summary>
    public long RequiredBytes { get; init; }
}

public sealed class UsbMediaWriteResult
{
    public bool Succeeded { get; init; }
    public string? Error { get; init; }
    public bool WhatIf { get; init; }
    public IReadOnlyList<string> Operations { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> VerifiedFiles { get; init; } = Array.Empty<string>();

    public static UsbMediaWriteResult Fail(string error, bool whatIf = false, IEnumerable<string>? warnings = null) =>
        new()
        {
            Succeeded = false,
            Error = error,
            WhatIf = whatIf,
            Warnings = warnings?.ToArray() ?? Array.Empty<string>(),
        };

    public static UsbMediaWriteResult Ok(
        bool whatIf,
        IEnumerable<string> operations,
        IEnumerable<string>? warnings = null,
        IEnumerable<string>? verified = null) =>
        new()
        {
            Succeeded = true,
            WhatIf = whatIf,
            Operations = operations.ToArray(),
            Warnings = warnings?.ToArray() ?? Array.Empty<string>(),
            VerifiedFiles = verified?.ToArray() ?? Array.Empty<string>(),
        };
}

/// <summary>
/// Mock writer for CI: validates confirm phrase + preflight, never touches physical disks.
/// WhatIf and Apply both operate on an optional virtual verify root under staging.
/// </summary>
public sealed class MockUsbMediaWriter : IUsbMediaWriter
{
    public UsbMediaWriteResult Write(UsbMediaWriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.TargetDisk);

        if (!UsbTargetSelector.IsCandidate(request.TargetDisk))
        {
            return UsbMediaWriteResult.Fail(
                "Target disk is not an allowed USB/removable candidate (or is System/Boot/WinPE).");
        }

        if (!UsbTargetSelector.MatchesConfirmPhrase(request.TargetDisk, request.ConfirmPhrase))
        {
            return UsbMediaWriteResult.Fail(
                $"Confirm phrase mismatch. Type {UsbTargetSelector.BuildConfirmPhrase(request.TargetDisk)} exactly.");
        }

        var preflight = UsbMediaPreflight.Evaluate(
            request.TargetDisk,
            request.SourcePath ?? string.Empty,
            request.RequiredBytes,
            request.SourcePathToDiskNumber);

        if (!preflight.Succeeded)
        {
            return UsbMediaWriteResult.Fail(preflight.Error ?? "Preflight failed.", request.WhatIf, preflight.Warnings);
        }

        var confirmSerial = UsbTargetSelector.ResolveConfirmSerial(request.TargetDisk);
        var ops = new List<string>
        {
            $"select disk {request.TargetDisk.Number} serial={confirmSerial}",
            "GPT initialize",
            $"create boot FAT32 ESP (GPT {MediaLayoutConstants.BootEspGptTypeBraced}) label={MediaLayoutConstants.BootVolumeLabel} first partition; temp letter for copy/verify then remove",
            $"create data NTFS Basic Data label={MediaLayoutConstants.DataVolumeLabel} (letter kept for host access)",
            $"copy staging boot -> {MediaLayoutConstants.BootVolumeLabel}",
            $"copy staging data -> {MediaLayoutConstants.DataVolumeLabel}",
            "verify ESP+FAT32, bootx64.efi, boot.wim, profile, install.wim|esd, MEDIA_OK (fail if missing/empty)",
            $"remove {MediaLayoutConstants.BootVolumeLabel} drive letter (ESP may be hidden in Explorer; expected)",
        };

        if (request.WhatIf)
        {
            return UsbMediaWriteResult.Ok(whatIf: true, ops, preflight.Warnings);
        }

        // Mock apply: verify staging layout exists (no physical wipe).
        var staging = Path.GetFullPath(request.StagingRoot);
        var bootEfi = Path.Combine(staging, "boot", "EFI", "Boot", "bootx64.efi");
        var bootWim = Path.Combine(staging, "boot", "sources", "boot.wim");
        var marker = Path.Combine(staging, "data", MediaLayoutConstants.MediaMarkerRelativePath);
        var profilesDir = Path.Combine(staging, "data", MediaLayoutConstants.ProfilesRelativeDir);
        var imagesDir = Path.Combine(staging, "data", MediaLayoutConstants.ImagesRelativeDir);

        var missing = new List<string>();
        if (!File.Exists(bootEfi)) missing.Add("bootx64.efi");
        if (!File.Exists(bootWim)) missing.Add("boot.wim");
        if (!File.Exists(marker)) missing.Add(MediaLayoutConstants.MediaMarkerRelativePath);
        if (!Directory.Exists(profilesDir) || !Directory.EnumerateFiles(profilesDir, "*.yaml").Any())
        {
            missing.Add("profile yaml");
        }

        if (!Directory.Exists(imagesDir) ||
            (!Directory.EnumerateFiles(imagesDir, "install.wim").Any() &&
             !Directory.EnumerateFiles(imagesDir, "install.esd").Any()))
        {
            missing.Add("install.wim|esd");
        }

        if (missing.Count > 0)
        {
            return UsbMediaWriteResult.Fail(
                "Staging verification failed (mock apply): missing " + string.Join(", ", missing),
                warnings: preflight.Warnings);
        }

        var verified = new List<string>
        {
            bootEfi,
            bootWim,
            marker,
        };
        verified.AddRange(Directory.EnumerateFiles(profilesDir, "*.yaml"));
        verified.AddRange(Directory.EnumerateFiles(imagesDir));

        return UsbMediaWriteResult.Ok(whatIf: false, ops, preflight.Warnings, verified);
    }
}
