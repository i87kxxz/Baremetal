namespace Baremetal.Shared.Imaging;

/// <summary>
/// Default <see cref="IWindowsImageResolver"/>: ISO mount kept alive until session dispose;
/// direct WIM/ESD/JSON passthrough (no mount).
/// </summary>
public sealed class WindowsImageResolver : IWindowsImageResolver
{
    private readonly IDismImageInfoRunner _dism;
    private readonly IIsoMountService _isoMount;

    public WindowsImageResolver(
        IDismImageInfoRunner? dismRunner = null,
        IIsoMountService? isoMountService = null)
    {
        _dism = dismRunner ?? new ProcessDismImageInfoRunner();
        _isoMount = isoMountService ?? new PowerShellIsoMountService();
    }

    public WindowsImageResolveResult Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return WindowsImageResolveResult.Failure("Image path is required.");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            return WindowsImageResolveResult.Failure($"Invalid image path: {ex.Message}");
        }

        if (!File.Exists(full))
        {
            return WindowsImageResolveResult.Failure($"Image source not found: {full}");
        }

        var extension = Path.GetExtension(full).ToLowerInvariant();
        return extension switch
        {
            ".json" => ResolveJsonFixture(full),
            ".wim" or ".esd" => ResolveDirectPayload(full, extension.TrimStart('.')),
            ".iso" => ResolveIso(full),
            _ => WindowsImageResolveResult.Failure(
                $"Unsupported image format '{extension}'. Expected .wim, .esd, .iso, or .json fixture."),
        };
    }

    private static WindowsImageResolveResult ResolveJsonFixture(string fullPath)
    {
        try
        {
            var source = JsonImageMetadataParser.ParseFile(fullPath);
            var fileName = GuessPayloadFileName(source.Format, fullPath);
            var session = new WindowsImageResolveSession(
                sourcePath: fullPath,
                payloadFullPath: fullPath,
                payloadFileName: fileName,
                format: string.IsNullOrWhiteSpace(source.Format) ? "json" : source.Format,
                containedImageRelativePath: source.ContainedImageRelativePath ?? string.Empty,
                editions: source.Editions);
            return WindowsImageResolveResult.Success(session);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return WindowsImageResolveResult.Failure(ex.Message);
        }
    }

    private WindowsImageResolveResult ResolveDirectPayload(string fullPath, string format)
    {
        var editions = ReadEditions(fullPath);
        if (editions.Count == 0)
        {
            return WindowsImageResolveResult.Failure(
                "Could not read editions from the image file (DISM unavailable and WIM XML metadata missing).");
        }

        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = format.Equals("esd", StringComparison.OrdinalIgnoreCase) ? "install.esd" : "install.wim";
        }

        var session = new WindowsImageResolveSession(
            sourcePath: fullPath,
            payloadFullPath: fullPath,
            payloadFileName: NormalizeInstallFileName(fileName),
            format: format,
            containedImageRelativePath: string.Empty,
            editions: editions);
        return WindowsImageResolveResult.Success(session);
    }

    private WindowsImageResolveResult ResolveIso(string fullPath)
    {
        // Prefer sidecar JSON stub for CI / offline hosts (no mount).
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
                try
                {
                    var source = JsonImageMetadataParser.ParseFile(sidecar);
                    var relative = string.IsNullOrWhiteSpace(source.ContainedImageRelativePath)
                        ? Path.Combine("sources", "install.wim")
                        : source.ContainedImageRelativePath;
                    var fileName = Path.GetFileName(relative);
                    if (string.IsNullOrWhiteSpace(fileName))
                    {
                        fileName = "install.wim";
                    }

                    // Sidecar path: no live mount; payload path points at the ISO itself for identity only.
                    // Staging of real ISO payloads requires a mountable ISO (not a CI stub).
                    var session = new WindowsImageResolveSession(
                        sourcePath: fullPath,
                        payloadFullPath: fullPath,
                        payloadFileName: NormalizeInstallFileName(fileName),
                        format: "iso",
                        containedImageRelativePath: relative,
                        editions: source.Editions);
                    return WindowsImageResolveResult.Success(session);
                }
                catch (Exception ex) when (
                    ex is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    return WindowsImageResolveResult.Failure(ex.Message);
                }
            }
        }

        IsoMountSession? mount = null;
        try
        {
            mount = _isoMount.Mount(fullPath);
            var payload = ImageInspector.FindWindowsImagePayload(mount.DriveRoot);
            if (payload is null)
            {
                mount.Dispose();
                return WindowsImageResolveResult.Failure(
                    "ISO mounted, but no sources\\install.wim or sources\\install.esd was found.");
            }

            var editions = ReadEditions(payload.FullPath);
            if (editions.Count == 0)
            {
                mount.Dispose();
                return WindowsImageResolveResult.Failure(
                    $"Could not read editions from {payload.RelativePath} inside the ISO.");
            }

            var fileName = Path.GetFileName(payload.FullPath);
            var session = new WindowsImageResolveSession(
                sourcePath: fullPath,
                payloadFullPath: payload.FullPath,
                payloadFileName: NormalizeInstallFileName(fileName),
                format: "iso",
                containedImageRelativePath: payload.RelativePath,
                editions: editions,
                mountLifetime: mount);
            // Ownership transferred to session — do not dispose mount here.
            mount = null;
            return WindowsImageResolveResult.Success(session);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException
                or IOException
                or UnauthorizedAccessException
                or FileNotFoundException
                or TimeoutException)
        {
            mount?.Dispose();
            return WindowsImageResolveResult.Failure("Failed to mount/resolve ISO: " + ex.Message);
        }
    }

    private IReadOnlyList<ImageEditionInfo> ReadEditions(string fullPath)
    {
        var dismResult = _dism.GetImageInfo(fullPath);
        if (dismResult.Succeeded)
        {
            var editions = DismWimInfoParser.Parse(dismResult.StdOut);
            if (editions.Count > 0)
            {
                return editions;
            }
        }

        return WimXmlMetadataReader.TryRead(fullPath);
    }

    private static string GuessPayloadFileName(string format, string fullPath)
    {
        if (format.Equals("esd", StringComparison.OrdinalIgnoreCase))
        {
            return "install.esd";
        }

        var name = Path.GetFileName(fullPath);
        if (!string.IsNullOrWhiteSpace(name) &&
            (name.EndsWith(".wim", StringComparison.OrdinalIgnoreCase) ||
             name.EndsWith(".esd", StringComparison.OrdinalIgnoreCase)))
        {
            return NormalizeInstallFileName(name);
        }

        return "install.wim";
    }

    /// <summary>Normalize to install.wim / install.esd on media (preserve .esd vs .wim).</summary>
    internal static string NormalizeInstallFileName(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext == ".esd" ? "install.esd" : "install.wim";
    }
}
