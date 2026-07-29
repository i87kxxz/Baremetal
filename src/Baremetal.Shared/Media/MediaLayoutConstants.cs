namespace Baremetal.Shared.Media;

/// <summary>Fixed USB / media volume labels and path tokens for v0.3.</summary>
public static class MediaLayoutConstants
{
    /// <summary>
    /// FAT32 boot volume label (must be ≤11 characters). Longer names like BAREMETAL_BOOT are
    /// silently dropped by Format-Volume. Boot partition is a true EFI System Partition (ESP).
    /// </summary>
    public const string BootVolumeLabel = "BM_BOOT";
    public const string DataVolumeLabel = "BAREMETAL_DATA";

    /// <summary>
    /// GPT type GUID for the BM_BOOT EFI System Partition (UEFI ESP).
    /// Writer assigns a temporary drive letter for elevated copy/verify, then removes it;
    /// Explorer may hide the ESP afterward — that is expected, not a Studio failure.
    /// </summary>
    public const string BootEspGptTypeGuid = "c12a7328-f81f-11d2-ba4b-00a0c93ec93b";

    /// <summary>PowerShell/Storage form of <see cref="BootEspGptTypeGuid"/> (braced, lowercase).</summary>
    public const string BootEspGptTypeBraced = "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}";

    /// <summary>Marker file on the data volume confirming Baremetal media layout.</summary>
    public const string MediaMarkerRelativePath = @"Baremetal\MEDIA_OK";

    public const string ProfilesRelativeDir = @"Baremetal\profiles";
    public const string ImagesRelativeDir = @"Baremetal\images";

    /// <summary>Profile image.path prefix: volume:BAREMETAL_DATA\relative\path</summary>
    public const string VolumePathPrefix = "volume:";

    public static string BuildDataVolumePath(string relativeUnderDataRoot)
    {
        var rel = relativeUnderDataRoot.Replace('/', '\\').TrimStart('\\');
        return $"{VolumePathPrefix}{DataVolumeLabel}\\{rel}";
    }

    public static bool TryParseVolumePath(string path, out string volumeLabel, out string relativePath)
    {
        volumeLabel = string.Empty;
        relativePath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim();
        if (!trimmed.StartsWith(VolumePathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = trimmed[VolumePathPrefix.Length..];
        var slash = rest.IndexOfAny(['\\', '/']);
        if (slash <= 0)
        {
            return false;
        }

        volumeLabel = rest[..slash];
        relativePath = rest[(slash + 1)..].Replace('/', '\\');
        return volumeLabel.Length > 0 && relativePath.Length > 0;
    }
}
