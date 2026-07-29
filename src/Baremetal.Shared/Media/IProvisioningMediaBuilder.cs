using Baremetal.Shared.Imaging;
using Baremetal.Shared.Models.Profile;

namespace Baremetal.Shared.Media;

/// <summary>
/// Builds bootable provisioning media under a staging root (WinPE boot tree + Baremetal data).
/// Copies the install payload while an ISO resolve session is still mounted when applicable.
/// </summary>
public interface IProvisioningMediaBuilder
{
    ProvisioningMediaBuildResult Build(ProvisioningMediaBuildRequest request);
}

/// <summary>Inputs for staging Bootable USB Creator media.</summary>
public sealed class ProvisioningMediaBuildRequest
{
    /// <summary>Resolved image session; must remain undisposed until Build returns (ISO mount held).</summary>
    public required WindowsImageResolveSession ImageSession { get; init; }

    /// <summary>Profile to rewrite and place under Baremetal\profiles\.</summary>
    public required ProvisionProfile Profile { get; init; }

    /// <summary>Staging root (typically repo out/usb-staging).</summary>
    public required string StagingRoot { get; init; }

    /// <summary>WinPE media root (out/winpe-working/media) containing bootx64.efi and sources\boot.wim.</summary>
    public required string WinPeMediaRoot { get; init; }

    /// <summary>Optional profile file name under Baremetal\profiles\ (default studio-profile.yaml).</summary>
    public string ProfileFileName { get; init; } = "studio-profile.yaml";

    /// <summary>
    /// When true, allow JSON/fixture payloads that are not real WIM/ESD binaries
    /// (copy as install.wim stub for CI layout tests only).
    /// </summary>
    public bool AllowFixturePayload { get; init; }
}

/// <summary>Result of a successful or failed media staging build.</summary>
public sealed class ProvisioningMediaBuildResult
{
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    /// <summary>Staging root used.</summary>
    public string? StagingRoot { get; init; }

    /// <summary>Boot tree root under staging (copy of WinPE media).</summary>
    public string? BootStagingRoot { get; init; }

    /// <summary>Data tree root under staging (Baremetal\...).</summary>
    public string? DataStagingRoot { get; init; }

    /// <summary>Label-relative image.path written into the media profile.</summary>
    public string? MediaImagePath { get; init; }

    /// <summary>Absolute path to staged install.wim|esd.</summary>
    public string? StagedImagePath { get; init; }

    /// <summary>Absolute path to staged profile YAML.</summary>
    public string? StagedProfilePath { get; init; }

    /// <summary>Absolute path to MEDIA_OK marker.</summary>
    public string? StagedMarkerPath { get; init; }

    public static ProvisioningMediaBuildResult Failure(string error) =>
        new() { Succeeded = false, Error = error };

    public static ProvisioningMediaBuildResult Success(
        string stagingRoot,
        string bootRoot,
        string dataRoot,
        string mediaImagePath,
        string stagedImagePath,
        string stagedProfilePath,
        string stagedMarkerPath) =>
        new()
        {
            Succeeded = true,
            StagingRoot = stagingRoot,
            BootStagingRoot = bootRoot,
            DataStagingRoot = dataRoot,
            MediaImagePath = mediaImagePath,
            StagedImagePath = stagedImagePath,
            StagedProfilePath = stagedProfilePath,
            StagedMarkerPath = stagedMarkerPath,
        };
}
