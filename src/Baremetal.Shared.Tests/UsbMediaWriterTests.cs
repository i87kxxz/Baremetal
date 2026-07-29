using Baremetal.Shared.Disks;
using Baremetal.Shared.Media;

namespace Baremetal.Shared.Tests;

public class UsbMediaWriterTests
{
    [Fact]
    public void FilterCandidates_AllowsUsbAndRemovable_ExcludesSystemBootWinPe()
    {
        var disks = new[]
        {
            new DiskInventoryItem { Number = 0, BusType = "NVMe", Serial = "SYS1", IsSystem = true, IsBoot = true, SizeGib = 500 },
            new DiskInventoryItem { Number = 1, BusType = "USB", Serial = "USB1", IsRemovable = true, SizeGib = 32, SizeBytes = 32UL * 1024 * 1024 * 1024 },
            new DiskInventoryItem { Number = 2, BusType = "USB", Serial = "USBFIXED", IsRemovable = false, SizeGib = 64, SizeBytes = 64UL * 1024 * 1024 * 1024 },
            new DiskInventoryItem { Number = 3, BusType = "USB", Serial = "WINPE", IsRemovable = true, IsWinPeSource = true, SizeGib = 16 },
            new DiskInventoryItem { Number = 4, BusType = "SATA", Serial = "SATA1", IsRemovable = false, SizeGib = 1000 },
        };

        var candidates = UsbTargetSelector.FilterCandidates(disks);
        Assert.Equal(2, candidates.Count);
        Assert.Contains(candidates, d => d.Serial == "USB1");
        Assert.Contains(candidates, d => d.Serial == "USBFIXED");
        Assert.True(candidates.Single(d => d.Serial == "USBFIXED").WarnsAsFixedUsb);
    }

    [Fact]
    public void BootVolumeLabel_FitsFat32ElevenCharLimit()
    {
        Assert.True(MediaLayoutConstants.BootVolumeLabel.Length <= 11);
        Assert.True(MediaLayoutConstants.DataVolumeLabel.Length <= 32);
        Assert.Equal("{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}", MediaLayoutConstants.BootEspGptTypeBraced);
        Assert.Equal("c12a7328-f81f-11d2-ba4b-00a0c93ec93b", MediaLayoutConstants.BootEspGptTypeGuid);
    }

    [Fact]
    public void ConfirmPhrase_IsEraseSerial()
    {
        Assert.Equal("ERASE-USB4C530012345678", UsbTargetSelector.BuildConfirmPhrase("USB4C530012345678"));
        Assert.True(UsbTargetSelector.MatchesConfirmPhrase("ABC", "ERASE-ABC"));
        Assert.False(UsbTargetSelector.MatchesConfirmPhrase("ABC", "erase-ABC"));
    }

    [Fact]
    public void ConfirmPhrase_SanitizesControlChars_AndFallsBackToDiskIdentity()
    {
        // KIOXIA-style serial: ETX (0x03) + '0' — not CLI-safe / not unique enough after strip.
        var dirty = "\u00030";
        Assert.Equal("ERASE-UNKNOWN", UsbTargetSelector.BuildConfirmPhrase(dirty));

        var disk = new DiskInventoryItem
        {
            Number = 1,
            BusType = "USB",
            Serial = dirty,
            IsRemovable = true,
            SizeGib = 14.44,
            SizeBytes = 15500574720UL,
        };

        Assert.Equal("DISK1-USB-15500574720", UsbTargetSelector.ResolveConfirmSerial(disk));
        Assert.Equal("ERASE-DISK1-USB-15500574720", UsbTargetSelector.BuildConfirmPhrase(disk));
        Assert.True(UsbTargetSelector.MatchesConfirmPhrase(disk, "ERASE-DISK1-USB-15500574720"));
        Assert.False(UsbTargetSelector.MatchesConfirmPhrase(disk, "ERASE-\u00030"));
    }

    [Fact]
    public void Preflight_RejectsSameDiskSource()
    {
        var target = new DiskInventoryItem
        {
            Number = 2,
            BusType = "USB",
            Serial = "USB1",
            IsRemovable = true,
            SizeGib = 32,
            SizeBytes = 32UL * 1024 * 1024 * 1024,
        };

        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [@"E:"] = 2,
        };

        var result = UsbMediaPreflight.Evaluate(target, @"E:\media\install.esd", requiredBytes: 1_000_000, map);
        Assert.False(result.Succeeded);
        Assert.Contains("same USB", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Preflight_RejectsInsufficientCapacity()
    {
        var target = new DiskInventoryItem
        {
            Number = 2,
            BusType = "USB",
            Serial = "USB1",
            IsRemovable = true,
            SizeGib = 8,
            SizeBytes = 8UL * 1024 * 1024 * 1024,
        };

        var result = UsbMediaPreflight.Evaluate(target, @"C:\iso\win.iso", requiredBytes: 16L * 1024 * 1024 * 1024);
        Assert.False(result.Succeeded);
        Assert.Contains("capacity", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MockWriter_WhatIf_DoesNotRequireStagingFiles()
    {
        var target = new DiskInventoryItem
        {
            Number = 2,
            BusType = "USB",
            Serial = "USB1",
            IsRemovable = true,
            SizeGib = 32,
            SizeBytes = 32UL * 1024 * 1024 * 1024,
        };

        var writer = new MockUsbMediaWriter();
        var result = writer.Write(new UsbMediaWriteRequest
        {
            TargetDisk = target,
            StagingRoot = Path.GetTempPath(),
            ConfirmPhrase = "ERASE-USB1",
            WhatIf = true,
            SourcePath = @"C:\iso\win.iso",
            RequiredBytes = 1_000_000,
        });

        Assert.True(result.Succeeded, result.Error);
        Assert.True(result.WhatIf);
        Assert.Contains(result.Operations, o => o.Contains(MediaLayoutConstants.BootVolumeLabel, StringComparison.Ordinal));
        Assert.Contains(result.Operations, o => o.Contains(MediaLayoutConstants.DataVolumeLabel, StringComparison.Ordinal));
        Assert.Contains(result.Operations, o => o.Contains("ESP", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Operations, o => o.Contains(MediaLayoutConstants.BootEspGptTypeBraced, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MockWriter_Apply_VerifiesStagingLayout_NoPhysicalWipe()
    {
        var temp = Path.Combine(Path.GetTempPath(), "bm-usb-mock-" + Guid.NewGuid().ToString("N"));
        var boot = Path.Combine(temp, "boot");
        var data = Path.Combine(temp, "data");
        Directory.CreateDirectory(Path.Combine(boot, "EFI", "Boot"));
        Directory.CreateDirectory(Path.Combine(boot, "sources"));
        Directory.CreateDirectory(Path.Combine(data, "Baremetal", "profiles"));
        Directory.CreateDirectory(Path.Combine(data, "Baremetal", "images"));
        File.WriteAllText(Path.Combine(boot, "EFI", "Boot", "bootx64.efi"), "efi");
        File.WriteAllText(Path.Combine(boot, "sources", "boot.wim"), "boot");
        File.WriteAllText(Path.Combine(data, "Baremetal", "MEDIA_OK"), "ok");
        File.WriteAllText(Path.Combine(data, "Baremetal", "profiles", "studio-profile.yaml"), "name: demo\n");
        File.WriteAllText(Path.Combine(data, "Baremetal", "images", "install.esd"), "esd");

        try
        {
            var target = new DiskInventoryItem
            {
                Number = 2,
                BusType = "USB",
                Serial = "USB1",
                IsRemovable = true,
                SizeGib = 32,
                SizeBytes = 32UL * 1024 * 1024 * 1024,
            };

            var result = new MockUsbMediaWriter().Write(new UsbMediaWriteRequest
            {
                TargetDisk = target,
                StagingRoot = temp,
                ConfirmPhrase = "ERASE-USB1",
                WhatIf = false,
                SourcePath = @"C:\iso\win.iso",
            });

            Assert.True(result.Succeeded, result.Error);
            Assert.False(result.WhatIf);
            Assert.NotEmpty(result.VerifiedFiles);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { /* ignore */ }
        }
    }
}
