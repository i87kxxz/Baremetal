namespace Baremetal.Shared.Imaging;

/// <summary>
/// Default <see cref="IImageInspector"/>: JSON CI fixtures, optional DISM for real WIM/ESD,
/// ISO mount + sources\install.wim|esd inspection. Never mutates images.
/// </summary>
public sealed class ImageInspector : IImageInspector
{
    private readonly IDismImageInfoRunner _dism;
    private readonly IIsoMountService _isoMount;

    public ImageInspector(
        IDismImageInfoRunner? dismRunner = null,
        IIsoMountService? isoMountService = null)
    {
        _dism = dismRunner ?? new ProcessDismImageInfoRunner();
        _isoMount = isoMountService ?? new PowerShellIsoMountService();
    }

    public ImageInspectResult Inspect(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return ImageInspectResult.Failure("Image path is required.");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            return ImageInspectResult.Failure($"Invalid image path: {ex.Message}");
        }

        if (!File.Exists(full))
        {
            return ImageInspectResult.Failure($"Image source not found: {full}");
        }

        var extension = Path.GetExtension(full).ToLowerInvariant();
        // The media transfer service verifies an incomplete sibling such as install.esd.part before
        // promoting it to install.esd. Preserve the real image format for this read-only inspection.
        if (extension == ".part")
        {
            extension = Path.GetExtension(Path.GetFileNameWithoutExtension(full)).ToLowerInvariant();
        }
        return extension switch
        {
            ".json" => InspectJsonFixture(full),
            ".wim" or ".esd" => InspectWithDism(full, extension.TrimStart('.')),
            ".iso" => InspectIso(full),
            _ => ImageInspectResult.Failure(
                $"Unsupported image format '{extension}'. Expected .wim, .esd, .iso, or .json fixture."),
        };
    }

    private static ImageInspectResult InspectJsonFixture(string fullPath)
    {
        try
        {
            var source = JsonImageMetadataParser.ParseFile(fullPath);
            return ImageInspectResult.Success(new ImageSourceInfo
            {
                Path = fullPath,
                Format = source.Format,
                Editions = source.Editions,
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return ImageInspectResult.Failure(ex.Message);
        }
    }

    private ImageInspectResult InspectWithDism(string fullPath, string format)
    {
        var dismResult = _dism.GetImageInfo(fullPath);
        if (dismResult.Succeeded)
        {
            var editions = DismWimInfoParser.Parse(dismResult.StdOut);
            if (editions.Count > 0)
            {
                return ImageInspectResult.Success(new ImageSourceInfo
                {
                    Path = fullPath,
                    Format = format,
                    Editions = editions,
                });
            }
        }

        var xmlEditions = WimXmlMetadataReader.TryRead(fullPath);
        if (xmlEditions.Count > 0)
        {
            return ImageInspectResult.Success(new ImageSourceInfo
            {
                Path = fullPath,
                Format = format,
                Editions = xmlEditions,
            });
        }

        if (dismResult.DismUnavailable)
        {
            return ImageInspectResult.Failure(
                dismResult.Error ?? "DISM is unavailable; cannot inspect the image file.");
        }

        return ImageInspectResult.Failure(
            dismResult.Error ?? "DISM Get-ImageInfo failed and WIM XML metadata could not be read.");
    }

    private ImageInspectResult InspectIso(string fullPath)
    {
        // Prefer sidecar JSON stub for CI / offline hosts.
        var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(fullPath);
        foreach (var sidecar in new[]
                 {
                     Path.Combine(directory, baseName + "-info.json"),
                     Path.Combine(directory, baseName + ".json"),
                 })
        {
            if (File.Exists(sidecar))
            {
                return InspectJsonFixture(sidecar);
            }
        }

        try
        {
            using var session = _isoMount.Mount(fullPath);
            var payload = FindWindowsImagePayload(session.DriveRoot);
            if (payload is null)
            {
                return ImageInspectResult.Failure(
                    "ISO mounted, but no sources\\install.wim or sources\\install.esd was found.");
            }

            var format = Path.GetExtension(payload.FullPath).TrimStart('.').ToLowerInvariant();

            // Prefer DISM when available (richer metadata). Fall back to embedded WIM XML
            // so ISO inspection works without elevation on hosts where DISM requires admin.
            var editions = Array.Empty<ImageEditionInfo>();
            string? dismError = null;

            var dismResult = _dism.GetImageInfo(payload.FullPath);
            if (dismResult.Succeeded)
            {
                editions = DismWimInfoParser.Parse(dismResult.StdOut).ToArray();
            }
            else if (!dismResult.DismUnavailable)
            {
                dismError = dismResult.Error;
            }

            if (editions.Length == 0)
            {
                editions = WimXmlMetadataReader.TryRead(payload.FullPath).ToArray();
            }

            if (editions.Length == 0)
            {
                var hint = dismError ?? (dismResult.DismUnavailable
                    ? "DISM is unavailable."
                    : "DISM Get-ImageInfo failed.");
                return ImageInspectResult.Failure(
                    $"Could not read editions from {payload.RelativePath} inside the ISO. {hint} " +
                    "If this persists, run Baremetal Studio as Administrator or point at install.wim/esd directly.");
            }

            return ImageInspectResult.Success(new ImageSourceInfo
            {
                Path = fullPath,
                Format = "iso",
                ContainedImageRelativePath = payload.RelativePath,
                Editions = editions,
            });
        }
        catch (Exception ex) when (
            ex is InvalidOperationException
                or IOException
                or UnauthorizedAccessException
                or FileNotFoundException
                or TimeoutException)
        {
            return ImageInspectResult.Failure(
                "Failed to mount/inspect ISO: " + ex.Message);
        }
    }

    /// <summary>Locate sources\install.wim or sources\install.esd under a mounted ISO root.</summary>
    internal static IsoPayload? FindWindowsImagePayload(string driveRoot)
    {
        if (string.IsNullOrWhiteSpace(driveRoot))
        {
            return null;
        }

        var root = driveRoot.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        foreach (var relative in new[]
                 {
                     Path.Combine("sources", "install.wim"),
                     Path.Combine("sources", "install.esd"),
                 })
        {
            var full = Path.Combine(root, relative);
            if (File.Exists(full))
            {
                return new IsoPayload(full, relative);
            }
        }

        // Some layouts use a differently named WIM under sources\.
        var sources = Path.Combine(root, "sources");
        if (Directory.Exists(sources))
        {
            foreach (var candidate in Directory.EnumerateFiles(sources, "*.wim")
                         .Concat(Directory.EnumerateFiles(sources, "*.esd")))
            {
                var name = Path.GetFileName(candidate);
                return new IsoPayload(candidate, Path.Combine("sources", name));
            }
        }

        return null;
    }

    internal sealed record IsoPayload(string FullPath, string RelativePath);
}
