using Baremetal.Shared.Models.Profile;
using Baremetal.Shared.Profiles;

namespace Baremetal.Shared.Media;

/// <summary>
/// Stages WinPE boot + Baremetal data under <c>out/usb-staging</c>-style roots.
/// Copies install payload while the ISO resolve session is still mounted.
/// Rewrites profile <c>image.path</c> to label-relative <c>volume:BAREMETAL_DATA\...</c> form.
/// </summary>
public sealed class ProvisioningMediaBuilder : IProvisioningMediaBuilder
{
    private readonly IProfileDocumentService _profiles;

    public ProvisioningMediaBuilder(IProfileDocumentService? profileDocumentService = null)
    {
        _profiles = profileDocumentService ?? new ProfileDocumentService();
    }

    public ProvisioningMediaBuildResult Build(ProvisioningMediaBuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.ImageSession);
        ArgumentNullException.ThrowIfNull(request.Profile);

        if (string.IsNullOrWhiteSpace(request.StagingRoot))
        {
            return ProvisioningMediaBuildResult.Failure("Staging root is required.");
        }

        if (string.IsNullOrWhiteSpace(request.WinPeMediaRoot))
        {
            return ProvisioningMediaBuildResult.Failure(
                "WinPE media root is required. Build WinPE first (out\\winpe-working\\media).");
        }

        string stagingRoot;
        string winPeRoot;
        try
        {
            stagingRoot = Path.GetFullPath(request.StagingRoot);
            winPeRoot = Path.GetFullPath(request.WinPeMediaRoot);
        }
        catch (Exception ex)
        {
            return ProvisioningMediaBuildResult.Failure($"Invalid path: {ex.Message}");
        }

        if (!Directory.Exists(winPeRoot))
        {
            return ProvisioningMediaBuildResult.Failure(
                $"WinPE media root not found: {winPeRoot}. Run winpe\\build-winpe.ps1 first.");
        }

        var bootEfi = FindBootx64(winPeRoot);
        var bootWim = Path.Combine(winPeRoot, "sources", "boot.wim");
        if (bootEfi is null)
        {
            return ProvisioningMediaBuildResult.Failure(
                $"WinPE media is incomplete: EFI\\Boot\\bootx64.efi not found under {winPeRoot}.");
        }

        if (!File.Exists(bootWim))
        {
            return ProvisioningMediaBuildResult.Failure(
                $"WinPE media is incomplete: sources\\boot.wim not found under {winPeRoot}.");
        }

        var payloadPath = request.ImageSession.PayloadFullPath;
        if (!File.Exists(payloadPath))
        {
            return ProvisioningMediaBuildResult.Failure($"Resolved image payload not found: {payloadPath}");
        }

        var payloadExt = Path.GetExtension(payloadPath).ToLowerInvariant();
        var isRealPayload = payloadExt is ".wim" or ".esd";
        if (!isRealPayload && !request.AllowFixturePayload)
        {
            return ProvisioningMediaBuildResult.Failure(
                $"Resolved payload is not a WIM/ESD file ({payloadExt}). " +
                "ISO sources must resolve to sources\\install.wim or install.esd.");
        }

        var fileName = string.IsNullOrWhiteSpace(request.ImageSession.PayloadFileName)
            ? (payloadExt == ".esd" ? "install.esd" : "install.wim")
            : request.ImageSession.PayloadFileName;

        // Force engine type to wim (ESD is applied as-is under type:wim).
        var mediaProfile = CloneProfileForMedia(request.Profile, fileName);
        if (!string.Equals(mediaProfile.Image.Type, "wim", StringComparison.OrdinalIgnoreCase))
        {
            return ProvisioningMediaBuildResult.Failure(
                $"Media profile image.type must be 'wim' (got '{mediaProfile.Image.Type}'). ISO is not an engine type.");
        }

        try
        {
            // Layout: staging/boot (WinPE tree) + staging/data (Baremetal tree)
            var bootRoot = Path.Combine(stagingRoot, "boot");
            var dataRoot = Path.Combine(stagingRoot, "data");
            ResetDirectory(bootRoot);
            ResetDirectory(dataRoot);

            CopyDirectory(winPeRoot, bootRoot);

            var imagesDir = Path.Combine(dataRoot, MediaLayoutConstants.ImagesRelativeDir);
            var profilesDir = Path.Combine(dataRoot, MediaLayoutConstants.ProfilesRelativeDir);
            Directory.CreateDirectory(imagesDir);
            Directory.CreateDirectory(profilesDir);

            // Copy payload WHILE ISO session is still mounted (caller must not dispose yet).
            var stagedImage = Path.Combine(imagesDir, fileName);
            try
            {
                if (File.Exists(stagedImage))
                {
                    File.SetAttributes(stagedImage, FileAttributes.Normal);
                    File.Delete(stagedImage);
                }

                File.Copy(payloadPath, stagedImage, overwrite: true);
            }
            catch (UnauthorizedAccessException ex)
            {
                return ProvisioningMediaBuildResult.Failure(
                    $"Cannot copy image payload to staging (access denied): {stagedImage}. " +
                    $"Source={payloadPath}. {ex.Message}");
            }
            catch (IOException ex)
            {
                return ProvisioningMediaBuildResult.Failure(
                    $"Cannot copy image payload to staging: {stagedImage}. Source={payloadPath}. {ex.Message}");
            }

            var relativeImage = Path.Combine(MediaLayoutConstants.ImagesRelativeDir, fileName);
            var mediaImagePath = MediaLayoutConstants.BuildDataVolumePath(relativeImage);
            mediaProfile.Image.Path = mediaImagePath;
            mediaProfile.Image.Type = "wim";

            var profileFileName = string.IsNullOrWhiteSpace(request.ProfileFileName)
                ? "studio-profile.yaml"
                : request.ProfileFileName.Trim();
            var stagedProfile = Path.Combine(profilesDir, profileFileName);
            _profiles.ExportFile(mediaProfile, stagedProfile);

            var stagedMarker = Path.Combine(dataRoot, MediaLayoutConstants.MediaMarkerRelativePath);
            var markerDir = Path.GetDirectoryName(stagedMarker);
            if (!string.IsNullOrEmpty(markerDir))
            {
                Directory.CreateDirectory(markerDir);
            }

            File.WriteAllText(
                stagedMarker,
                $"baremetal-media-ok{Environment.NewLine}utc={DateTime.UtcNow:o}{Environment.NewLine}");

            return ProvisioningMediaBuildResult.Success(
                stagingRoot,
                bootRoot,
                dataRoot,
                mediaImagePath,
                stagedImage,
                stagedProfile,
                stagedMarker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return ProvisioningMediaBuildResult.Failure($"Media staging failed: {ex.Message}");
        }
    }

    private static ProvisionProfile CloneProfileForMedia(ProvisionProfile source, string payloadFileName)
    {
        // Deep-enough clone via YAML round-trip through the document service would work,
        // but keep a focused clone of required fields.
        var clone = new ProvisionProfile
        {
            Name = source.Name,
            Hostname = source.Hostname,
            Disk = new DiskConfig
            {
                Layout = source.Disk.Layout,
                Selector = new DiskSelector
                {
                    BusType = source.Disk.Selector.BusType,
                    MinimumSizeGib = source.Disk.Selector.MinimumSizeGib,
                    ExcludeRemovable = source.Disk.Selector.ExcludeRemovable,
                    ExcludeWinPeMedia = source.Disk.Selector.ExcludeWinPeMedia,
                    Serial = source.Disk.Selector.Serial,
                },
            },
            Image = new ImageConfig
            {
                Kind = source.Image.Kind,
                Type = "wim",
                Path = source.Image.Path,
                Index = source.Image.Index < 1 ? 1 : source.Image.Index,
            },
            Oobe = source.Oobe is null
                ? null
                : new OobeConfig
                {
                    CreateLocalAccounts = source.Oobe.CreateLocalAccounts,
                    HideSupportedPages = source.Oobe.HideSupportedPages,
                },
            Security = source.Security is null
                ? null
                : new SecurityConfig
                {
                    CleanupUnattendSecrets = source.Security.CleanupUnattendSecrets,
                },
            Locale = source.Locale is null
                ? null
                : new LocaleConfig
                {
                    Language = source.Locale.Language,
                    Region = source.Locale.Region,
                    Keyboard = source.Locale.Keyboard,
                    Timezone = source.Locale.Timezone,
                },
        };

        foreach (var user in source.Users)
        {
            clone.Users.Add(new UserAccount
            {
                Name = user.Name,
                Groups = new List<string>(user.Groups ?? new List<string>()),
                Password = new PasswordSpec
                {
                    Mode = user.Password?.Mode ?? string.Empty,
                    Output = user.Password?.Output,
                    Destination = user.Password?.Destination,
                },
            });
        }

        _ = payloadFileName; // path rewritten by caller after clone
        return clone;
    }

    private static string? FindBootx64(string winPeRoot)
    {
        var candidates = new[]
        {
            Path.Combine(winPeRoot, "EFI", "Boot", "bootx64.efi"),
            Path.Combine(winPeRoot, "efi", "boot", "bootx64.efi"),
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c))
            {
                return c;
            }
        }

        return null;
    }

    private static void ResetDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        Directory.CreateDirectory(path);
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(destDir, relative);
            var destParent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destParent))
            {
                Directory.CreateDirectory(destParent);
            }

            File.Copy(file, dest, overwrite: true);
        }
    }
}
