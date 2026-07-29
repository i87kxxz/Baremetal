namespace Baremetal.Shared.Profiles;

/// <summary>
/// Wizard-like input used to build a durable <see cref="Models.Profile.ProvisionProfile"/>.
/// Password delivery is mode-only — never carry a plaintext password value.
/// Preferred disk serial is a display/selection preference mapped to <c>disk.selector.serial</c>.
/// </summary>
public sealed class ProfileWizardInput
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Image source path (WIM/ESD/fixture path written to <c>image.path</c>).</summary>
    public string ImagePath { get; set; } = string.Empty;

    public int ImageIndex { get; set; } = 1;

    /// <summary><c>synthetic</c> or <c>windows</c>.</summary>
    public string ImageKind { get; set; } = "synthetic";

    /// <summary>Defaults to <c>wim</c>.</summary>
    public string ImageType { get; set; } = "wim";

    public string BusType { get; set; } = "any";

    public double MinimumSizeGib { get; set; } = 32;

    public bool ExcludeRemovable { get; set; } = true;

    public bool ExcludeWinPeMedia { get; set; } = true;

    /// <summary>
    /// Optional preferred disk serial for UI/display selection; written as <c>disk.selector.serial</c>.
    /// </summary>
    public string? PreferredSerial { get; set; }

    public string DiskLayout { get; set; } = "efi-single";

    public string? Hostname { get; set; }

    public string? Language { get; set; }

    public string? Region { get; set; }

    public string? Keyboard { get; set; }

    public string? Timezone { get; set; }

    public string? UserName { get; set; }

    public IList<string>? UserGroups { get; set; }

    /// <summary><c>prompt</c> or <c>generated</c>. Never a plaintext password.</summary>
    public string? PasswordMode { get; set; }

    /// <summary>Required by schema when <see cref="PasswordMode"/> is <c>generated</c>.</summary>
    public string? PasswordOutput { get; set; }

    public string? PasswordDestination { get; set; }

    public bool? CreateLocalAccounts { get; set; }

    public bool? HideSupportedPages { get; set; }

    public bool? CleanupUnattendSecrets { get; set; }
}
