using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Shared.Models.Profile;
using Baremetal.Shared.Profiles;

namespace Baremetal.Shared.Tests;

public class ProvisioningMediaBuilderTests
{
    [Fact]
    public void Build_CopiesPayloadWhileIsoMountHeld_ThenSessionDisposeDismounts()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "bm-media-" + Guid.NewGuid().ToString("N"));
        var isoRoot = Path.Combine(tempRoot, "iso");
        var sources = Path.Combine(isoRoot, "sources");
        Directory.CreateDirectory(sources);
        var payload = Path.Combine(sources, "install.esd");
        File.WriteAllText(payload, "esd-bytes");

        var winpe = Path.Combine(tempRoot, "winpe");
        Directory.CreateDirectory(Path.Combine(winpe, "EFI", "Boot"));
        Directory.CreateDirectory(Path.Combine(winpe, "sources"));
        File.WriteAllText(Path.Combine(winpe, "EFI", "Boot", "bootx64.efi"), "efi");
        File.WriteAllText(Path.Combine(winpe, "sources", "boot.wim"), "boot");

        var staging = Path.Combine(tempRoot, "staging");
        var dismounted = false;

        try
        {
            using var mount = new IsoMountSession(isoRoot + Path.DirectorySeparatorChar, () => dismounted = true);
            using var session = new WindowsImageResolveSession(
                sourcePath: Path.Combine(tempRoot, "fake.iso"),
                payloadFullPath: payload,
                payloadFileName: "install.esd",
                format: "iso",
                containedImageRelativePath: Path.Combine("sources", "install.esd"),
                editions: new[] { new ImageEditionInfo { Index = 1, Name = "Pro" } },
                mountLifetime: mount);

            Assert.False(dismounted);

            var profile = MinimalProfile();
            var builder = new ProvisioningMediaBuilder(new ProfileDocumentService());
            var result = builder.Build(new ProvisioningMediaBuildRequest
            {
                ImageSession = session,
                Profile = profile,
                StagingRoot = staging,
                WinPeMediaRoot = winpe,
            });

            Assert.True(result.Succeeded, result.Error);
            Assert.False(dismounted, "ISO must stay mounted through staging copy.");
            Assert.Equal(@"volume:BAREMETAL_DATA\Baremetal\images\install.esd", result.MediaImagePath);
            Assert.DoesNotContain(@"X:\Baremetal", result.MediaImagePath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(result.StagedImagePath));
            Assert.Equal("esd-bytes", File.ReadAllText(result.StagedImagePath!));
            Assert.True(File.Exists(result.StagedMarkerPath));
            Assert.True(File.Exists(result.StagedProfilePath));
            Assert.Contains("volume:BAREMETAL_DATA", File.ReadAllText(result.StagedProfilePath!), StringComparison.Ordinal);
            Assert.DoesNotContain("type: iso", File.ReadAllText(result.StagedProfilePath!), StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(Path.Combine(result.BootStagingRoot!, "EFI", "Boot", "bootx64.efi")));
            Assert.True(File.Exists(Path.Combine(result.BootStagingRoot!, "sources", "boot.wim")));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Build_FailsClearly_WhenWinPeMediaMissing()
    {
        var temp = Path.Combine(Path.GetTempPath(), "bm-media-miss-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var payload = Path.Combine(temp, "install.wim");
        File.WriteAllText(payload, "wim");
        try
        {
            using var session = new WindowsImageResolveSession(
                sourcePath: payload,
                payloadFullPath: payload,
                payloadFileName: "install.wim",
                format: "wim",
                containedImageRelativePath: string.Empty,
                editions: new[] { new ImageEditionInfo { Index = 1, Name = "Pro" } });

            var result = new ProvisioningMediaBuilder().Build(new ProvisioningMediaBuildRequest
            {
                ImageSession = session,
                Profile = MinimalProfile(),
                StagingRoot = Path.Combine(temp, "staging"),
                WinPeMediaRoot = Path.Combine(temp, "missing-winpe"),
            });

            Assert.False(result.Succeeded);
            Assert.Contains("WinPE media root not found", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { /* ignore */ }
        }
    }

    private static ProvisionProfile MinimalProfile() =>
        new()
        {
            Name = "studio-profile",
            Disk = new DiskConfig
            {
                Layout = "efi-single",
                Selector = new DiskSelector { BusType = "any", MinimumSizeGib = 32 },
            },
            Image = new ImageConfig
            {
                Kind = "windows",
                Type = "wim",
                Path = @"C:\temp\install.wim",
                Index = 1,
            },
        };
}
