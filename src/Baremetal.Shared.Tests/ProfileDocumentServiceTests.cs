using Baremetal.Shared.Models.Profile;
using Baremetal.Shared.Profiles;

namespace Baremetal.Shared.Tests;

public class ProfileDocumentServiceTests
{
    private readonly IProfileDocumentService _svc = new ProfileDocumentService();

    private static ProfileWizardInput DemoLikeInput() => new()
    {
        Name = "demo-local",
        ImagePath = @"X:\Baremetal\images\demo.wim",
        ImageIndex = 1,
        ImageKind = "synthetic",
        BusType = "virtio",
        MinimumSizeGib = 8,
        ExcludeRemovable = true,
        ExcludeWinPeMedia = true,
        PreferredSerial = "BMTEST001",
        Hostname = "BM-{{ serial }}",
        Language = "en-US",
        Region = "US",
        Keyboard = "en-US",
        Timezone = "UTC",
        UserName = "BMAdmin",
        UserGroups = new[] { "Administrators" },
        PasswordMode = "generated",
        PasswordOutput = "file",
        PasswordDestination = "provisioning-media",
        CreateLocalAccounts = true,
        HideSupportedPages = true,
        CleanupUnattendSecrets = true,
    };

    [Fact]
    public void Build_DemoLikeProfile_Validates()
    {
        var profile = _svc.Build(DemoLikeInput());
        var result = _svc.Validate(profile);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));

        var yaml = _svc.ToYaml(profile);
        var yamlResult = _svc.ValidateYaml(yaml);
        Assert.True(yamlResult.IsValid, string.Join("; ", yamlResult.Errors));
    }

    [Fact]
    public void ValidateYaml_RejectsBadProfile()
    {
        const string bad = """
            name: bad-profile
            disk:
              selector:
                minimum_size_gib: 8
              layout: efi-single
            image:
              type: wim
              index: 1
              kind: synthetic
            """;

        var result = _svc.ValidateYaml(bad);
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void RoundTrip_PreservesNameDiskImageLocale()
    {
        var original = _svc.Build(DemoLikeInput());
        var yaml = _svc.ToYaml(original);
        var roundTripped = _svc.FromYaml(yaml);

        Assert.Equal(original.Name, roundTripped.Name);
        Assert.Equal(original.Disk.Selector.BusType, roundTripped.Disk.Selector.BusType);
        Assert.Equal(original.Image.Kind, roundTripped.Image.Kind);
        Assert.NotNull(roundTripped.Locale);
        Assert.Equal(original.Locale!.Language, roundTripped.Locale.Language);
        Assert.Equal(original.Locale.Region, roundTripped.Locale.Region);
        Assert.Equal(original.Locale.Keyboard, roundTripped.Locale.Keyboard);
        Assert.Equal(original.Locale.Timezone, roundTripped.Locale.Timezone);

        var again = _svc.RoundTripYaml(yaml);
        var second = _svc.FromYaml(again);
        Assert.Equal(original.Name, second.Name);
        Assert.Equal(original.Disk.Selector.BusType, second.Disk.Selector.BusType);
        Assert.Equal(original.Image.Kind, second.Image.Kind);
        Assert.Equal(original.Locale.Language, second.Locale!.Language);
    }

    [Fact]
    public void ToYaml_PasswordSpec_NeverSerializesPlaintextValue()
    {
        var profile = _svc.Build(DemoLikeInput());
        var yaml = _svc.ToYaml(profile);

        Assert.Contains("mode: generated", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("value:", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("plaintext:", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("clearText:", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cleartext:", yaml, StringComparison.OrdinalIgnoreCase);

        // Ensure password block has no forbidden durable secret keys
        Assert.DoesNotContain("password: \"", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.Null(typeof(PasswordSpec).GetProperty("Value"));
        Assert.Null(typeof(PasswordSpec).GetProperty("Plaintext"));
        Assert.Null(typeof(PasswordSpec).GetProperty("ClearText"));
    }

    [Fact]
    public void Build_MapsLocaleAndPreferredSerial()
    {
        var profile = _svc.Build(DemoLikeInput());

        Assert.Equal("BMTEST001", profile.Disk.Selector.Serial);
        Assert.NotNull(profile.Locale);
        Assert.Equal("en-US", profile.Locale!.Language);
        Assert.Equal("US", profile.Locale.Region);
        Assert.Equal("en-US", profile.Locale.Keyboard);
        Assert.Equal("UTC", profile.Locale.Timezone);
    }

    [Fact]
    public void ExportImportFile_RoundTrip()
    {
        var profile = _svc.Build(DemoLikeInput());
        var path = Path.Combine(Path.GetTempPath(), "baremetal-profile-" + Guid.NewGuid().ToString("N") + ".yaml");
        try
        {
            _svc.ExportFile(profile, path);
            Assert.True(File.Exists(path));

            var imported = _svc.ImportFile(path);
            Assert.Equal(profile.Name, imported.Name);
            Assert.Equal(profile.Disk.Selector.BusType, imported.Disk.Selector.BusType);
            Assert.Equal(profile.Image.Kind, imported.Image.Kind);
            Assert.Equal(profile.Locale!.Language, imported.Locale!.Language);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void Build_WritesSampleYamlUnderOut()
    {
        var profile = _svc.Build(DemoLikeInput());
        var repoOut = FindRepoOutDirectory();
        Directory.CreateDirectory(repoOut);
        var path = Path.Combine(repoOut, "wave4-generated-demo.yaml");
        _svc.ExportFile(profile, path);

        Assert.True(File.Exists(path));
        var yamlResult = _svc.ValidateYaml(File.ReadAllText(path));
        Assert.True(yamlResult.IsValid, string.Join("; ", yamlResult.Errors));
    }

    private static string FindRepoOutDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            // Prefer the real repo root (not the test output content copy of schemas/).
            var schema = Path.Combine(dir.FullName, "schemas", "profile.schema.json");
            var engine = Path.Combine(dir.FullName, "engine", "Baremetal.psd1");
            if (File.Exists(schema) && File.Exists(engine))
            {
                return Path.Combine(dir.FullName, "out");
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "out"));
    }
}
