using Baremetal.Shared.Models.Profile;
using Baremetal.Shared.Validation;

namespace Baremetal.Shared.Tests;

public class ProfileSchemaValidatorTests
{
    private static string MinimalValidJson(string name = "demo", string busType = "nvme") =>
        $$"""
        {
          "name": "{{name}}",
          "disk": {
            "selector": {
              "bus_type": "{{busType}}",
              "minimum_size_gib": 8
            },
            "layout": "efi-single"
          },
          "image": {
            "kind": "synthetic",
            "path": "tests/fixtures/synthetic-root"
          }
        }
        """;

    [Fact]
    public void ValidateJson_AcceptsMinimalValidProfile()
    {
        var result = ProfileSchemaValidator.ValidateJson(MinimalValidJson());
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void Validate_RejectsEmptyName()
    {
        var result = ProfileSchemaValidator.ValidateJson(MinimalValidJson(name: ""));
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Validate_RejectsInvalidBusType()
    {
        var result = ProfileSchemaValidator.ValidateJson(MinimalValidJson(busType: "usb"));
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void ValidateYamlText_RejectsEmptyName()
    {
        const string yaml = """
            name: ""
            disk:
              selector:
                bus_type: nvme
                minimum_size_gib: 8
              layout: efi-single
            image:
              kind: synthetic
              path: tests/fixtures/synthetic-root
            """;

        var result = ProfileSchemaValidator.ValidateYamlText(yaml);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_ProvisionProfile_Object()
    {
        var profile = new ProvisionProfile
        {
            Name = "object-demo",
            Disk = new DiskConfig
            {
                Selector = new DiskSelector
                {
                    BusType = "virtio",
                    MinimumSizeGib = 8,
                },
                Layout = "efi-single",
            },
            Image = new ImageConfig
            {
                Kind = "synthetic",
                Path = "tests/fixtures/synthetic-root",
            },
        };

        var result = ProfileSchemaValidator.Validate(profile);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void ResolveSchemaPath_FindsRepoOrContentCopy()
    {
        var path = ProfileSchemaValidator.ResolveSchemaPath();
        Assert.True(File.Exists(path));
        Assert.EndsWith("profile.schema.json", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_RejectsImageTypeIso()
    {
        const string json = """
            {
              "name": "iso-rejected",
              "disk": {
                "selector": { "bus_type": "nvme", "minimum_size_gib": 8 },
                "layout": "efi-single"
              },
              "image": {
                "kind": "windows",
                "type": "iso",
                "path": "volume:BAREMETAL_DATA\\Baremetal\\images\\install.wim"
              }
            }
            """;

        var result = ProfileSchemaValidator.ValidateJson(json);
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Validate_RejectsWimTypeWithIsoPath()
    {
        const string json = """
            {
              "name": "wim-iso-path",
              "disk": {
                "selector": { "bus_type": "nvme", "minimum_size_gib": 8 },
                "layout": "efi-single"
              },
              "image": {
                "kind": "windows",
                "type": "wim",
                "path": "C:\\\\Users\\\\Arsha\\\\Downloads\\\\windows-10-22h2-build-19041.iso",
                "index": 1
              }
            }
            """;

        var result = ProfileSchemaValidator.ValidateJson(json);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains(".iso", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_AcceptsWimTypeWithWimPath()
    {
        const string json = """
            {
              "name": "wim-ok",
              "disk": {
                "selector": { "bus_type": "nvme", "minimum_size_gib": 8 },
                "layout": "efi-single"
              },
              "image": {
                "kind": "windows",
                "type": "wim",
                "path": "C:\\\\mount\\\\sources\\\\install.wim",
                "index": 1
              }
            }
            """;

        var result = ProfileSchemaValidator.ValidateJson(json);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void Validate_AcceptsWimTypeWithEsdPath()
    {
        const string yaml = """
            name: esd-ok
            disk:
              selector:
                bus_type: any
                minimum_size_gib: 32
              layout: efi-single
            image:
              kind: windows
              type: wim
              path: D:\ISO_MOUNT\sources\install.esd
              index: 6
            """;

        var result = ProfileSchemaValidator.ValidateYamlText(yaml);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void Validate_AcceptsLabelRelativeWimPath()
    {
        const string yaml = """
            name: media-profile
            disk:
              selector:
                bus_type: any
                minimum_size_gib: 32
              layout: efi-single
            image:
              kind: windows
              type: wim
              path: volume:BAREMETAL_DATA\Baremetal\images\install.esd
              index: 1
            """;

        var result = ProfileSchemaValidator.ValidateYamlText(yaml);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }
}
