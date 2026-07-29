using Baremetal.Shared.Models.Plan;
using Baremetal.Shared.Models.Profile;

namespace Baremetal.Shared.Tests;

public class ProfileModelDefaultsTests
{
    [Fact]
    public void NewProfile_UsesSchemaAlignedDefaults()
    {
        var profile = new ProvisionProfile();

        Assert.Equal(string.Empty, profile.Name);
        Assert.NotNull(profile.Disk);
        Assert.Equal("any", profile.Disk.Selector.BusType);
        Assert.True(profile.Disk.Selector.ExcludeRemovable);
        Assert.True(profile.Disk.Selector.ExcludeWinPeMedia);
        Assert.Equal("efi-single", profile.Disk.Layout);
        Assert.Equal("wim", profile.Image.Type);
        Assert.Equal(1, profile.Image.Index);
        Assert.Empty(profile.Users);
        Assert.Null(profile.Locale);
        Assert.Null(profile.Hostname);
        Assert.Null(profile.Oobe);
        Assert.Null(profile.Security);
    }

    [Fact]
    public void PasswordSpec_HasNoPlaintextFields()
    {
        var passwordType = typeof(PasswordSpec);
        var forbidden = new[] { "Value", "Plaintext", "Password", "ClearText", "Cleartext", "Secret" };
        foreach (var name in forbidden)
        {
            Assert.Null(passwordType.GetProperty(name));
        }

        Assert.NotNull(passwordType.GetProperty(nameof(PasswordSpec.Mode)));
        Assert.NotNull(passwordType.GetProperty(nameof(PasswordSpec.Output)));
        Assert.NotNull(passwordType.GetProperty(nameof(PasswordSpec.Destination)));
    }

    [Fact]
    public void TargetDiskDisplay_BuildsDisplayText()
    {
        var disk = new TargetDiskDisplay
        {
            BusType = "nvme",
            Serial = "DISK1",
            MinimumSizeGib = 64,
            Layout = "efi-single",
        };

        Assert.Contains("nvme", disk.DisplayText);
        Assert.Contains("DISK1", disk.DisplayText);
        Assert.Contains("64", disk.DisplayText);
        Assert.Contains("efi-single", disk.DisplayText);
    }

    [Fact]
    public void LocaleConfig_SupportsAdditiveFields()
    {
        var locale = new LocaleConfig
        {
            Language = "en-US",
            Region = "US",
            Keyboard = "en-US",
            Timezone = "UTC",
        };

        Assert.Equal("en-US", locale.Language);
        Assert.Equal("US", locale.Region);
        Assert.Equal("en-US", locale.Keyboard);
        Assert.Equal("UTC", locale.Timezone);
    }
}
