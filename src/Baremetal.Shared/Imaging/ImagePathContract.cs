namespace Baremetal.Shared.Imaging;

/// <summary>
/// Engine/profile image.path contract: type:wim must point at a WIM/ESD (or synthetic dir / volume: path),
/// never a raw ISO. Studio must resolve ISO → install.wim|esd before writing profiles or PlanOut.
/// </summary>
public static class ImagePathContract
{
    /// <summary>True when <paramref name="path"/> looks like a Windows ISO file path.</summary>
    public static bool IsIsoPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim().TrimEnd('\\', '/');
        // volume: paths are never ISOs; check the final segment only.
        var fileName = trimmed;
        var slash = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
        if (slash >= 0 && slash < trimmed.Length - 1)
        {
            fileName = trimmed[(slash + 1)..];
        }

        return fileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns an error message when the path is an ISO (forbidden for engine apply/plan/profile),
    /// otherwise null.
    /// </summary>
    public static string? ValidateNotIso(string? path, string propertyName = "image.path")
    {
        if (!IsIsoPath(path))
        {
            return null;
        }

        return $"{propertyName} must not end with .iso. Resolve the ISO to sources\\install.wim or " +
               "sources\\install.esd (or a volume:BAREMETAL_DATA\\... media path) before plan/apply.";
    }
}
