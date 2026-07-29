using System.Text.RegularExpressions;
using Baremetal.Shared.Disks;

namespace Baremetal.Shared.Tests;

public class DiskInventoryProviderTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var markers = Path.Combine(dir.FullName, "tests", "fixtures", "disks");
            if (Directory.Exists(markers) && File.Exists(Path.Combine(dir.FullName, "src", "Baremetal.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "tests", "fixtures", "disks")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root (tests/fixtures/disks).");
    }

    private static string Fixtures(string relative) =>
        Path.Combine(RepoRoot(), "tests", "fixtures", "disks", relative);

    [Fact]
    public void FixtureProvider_LoadsMultiDiskInventory()
    {
        IDiskInventoryProvider provider = new FixtureDiskInventoryProvider(Fixtures("multi"));
        var result = provider.GetInventory();

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(4, result.Disks.Count);

        var nvme = Assert.Single(result.Disks, d => d.BusType == "NVMe");
        Assert.Equal("Samsung SSD 970 EVO Plus 500GB", nvme.Model);
        Assert.Equal("S4EVNX0M123456", nvme.Serial);
        Assert.Equal(465.76, nvme.SizeGib);
        Assert.False(nvme.IsRemovable);
        Assert.Equal("Fixed", nvme.MediaKind);
        Assert.Equal("GPT", nvme.PartitionStyle);

        var usbRemovable = Assert.Single(result.Disks, d => d.IsRemovable);
        Assert.Equal("USB", usbRemovable.BusType);
        Assert.Equal("Removable", usbRemovable.MediaKind);
        Assert.Equal("MBR", usbRemovable.PartitionStyle);

        var usbFixed = Assert.Single(result.Disks, d => d.Serial == "USBFIXED001");
        Assert.Equal("USB", usbFixed.BusType);
        Assert.False(usbFixed.IsRemovable);
        Assert.True(usbFixed.WarnsAsFixedUsb);

        var sata = Assert.Single(result.Disks, d => d.BusType == "SATA");
        Assert.Equal("WD-WCC6Y7ABCDEF", sata.Serial);
    }

    [Fact]
    public void FixtureProvider_EmptyDirectory_ReturnsEmptyInventory()
    {
        IDiskInventoryProvider provider = new FixtureDiskInventoryProvider(Fixtures("empty"));
        var result = provider.GetInventory();

        Assert.True(result.Succeeded, result.Error);
        Assert.Empty(result.Disks);
        Assert.Equal("No disks present.", DiskInventoryPresenter.FormatList(result));
    }

    [Fact]
    public void FixtureProvider_EmptyArrayJson_ReturnsEmptyInventory()
    {
        IDiskInventoryProvider provider = new FixtureDiskInventoryProvider(Fixtures("empty-array"));
        var result = provider.GetInventory();

        Assert.True(result.Succeeded, result.Error);
        Assert.Empty(result.Disks);
    }

    [Fact]
    public void Presenter_FormatsMultiDiskList()
    {
        IDiskInventoryProvider provider = new FixtureDiskInventoryProvider(Fixtures("multi"));
        var result = provider.GetInventory();
        var text = DiskInventoryPresenter.FormatList(result);

        Assert.StartsWith("4 disk(s):", text);
        Assert.Contains("NVMe", text);
        Assert.Contains("SATA", text);
        Assert.Contains("USB", text);
        Assert.Contains("Fixed", text);
        Assert.Contains("Removable", text);
        Assert.Contains("GPT", text);
        Assert.Contains("MBR", text);
        Assert.Contains("GiB", text);

        var lines = DiskInventoryPresenter.FormatLines(result.Disks);
        Assert.Equal(4, lines.Count);
        Assert.All(lines, line => Assert.False(string.IsNullOrWhiteSpace(line)));
    }

    [Fact]
    public void DiskInventoryItem_DisplayText_IncludesRequiredFields()
    {
        var item = new DiskInventoryItem
        {
            Number = 0,
            Model = "Test Model",
            Serial = "SN123",
            SizeGib = 100.5,
            BusType = "NVMe",
            IsRemovable = false,
            PartitionStyle = "GPT",
        };

        Assert.Contains("Test Model", item.DisplayText);
        Assert.Contains("SN123", item.DisplayText);
        Assert.Contains("100.5 GiB", item.DisplayText);
        Assert.Contains("NVMe", item.DisplayText);
        Assert.Contains("Fixed", item.DisplayText);
        Assert.Contains("GPT", item.DisplayText);
    }

    [Fact]
    public void LiveProvider_UsesInjectedEnumerator_EmptyAndMulti()
    {
        var empty = new LiveDiskInventoryProvider(new FakeDiskEnumerator(Array.Empty<DiskInventoryItem>()));
        var emptyResult = empty.GetInventory();
        Assert.True(emptyResult.Succeeded);
        Assert.Empty(emptyResult.Disks);
        Assert.Equal("No disks present.", DiskInventoryPresenter.FormatList(emptyResult));

        var multiItems = new[]
        {
            new DiskInventoryItem
            {
                Number = 0,
                Model = "A",
                Serial = "SA",
                SizeGib = 10,
                BusType = "NVMe",
                PartitionStyle = "GPT",
            },
            new DiskInventoryItem
            {
                Number = 1,
                Model = "B",
                Serial = "SB",
                SizeGib = 20,
                BusType = "USB",
                IsRemovable = true,
                PartitionStyle = "RAW",
            },
        };

        var multi = new LiveDiskInventoryProvider(new FakeDiskEnumerator(multiItems));
        var multiResult = multi.GetInventory();
        Assert.True(multiResult.Succeeded);
        Assert.Equal(2, multiResult.Disks.Count);

        var list = DiskInventoryPresenter.FormatList(multiResult);
        Assert.StartsWith("2 disk(s):", list);
        Assert.Contains("Removable", list);
        Assert.Contains("Fixed", list);
    }

    [Fact]
    public void ProcessStorageEnumerator_AllowlistedScript_HasNoDestructiveApis()
    {
        var script = ProcessStorageDiskEnumerator.ReadOnlyInventoryScript;

        Assert.False(ProcessStorageDiskEnumerator.ContainsForbiddenApi(script));
        Assert.Contains("Get-Disk", script);
        Assert.DoesNotContain("Clear-Disk", script);
        Assert.DoesNotContain("Initialize-Disk", script);
        Assert.DoesNotContain("Format-Volume", script);
        Assert.DoesNotContain("AllowDestructive", script);
        Assert.DoesNotContain("diskpart", script);
    }

    [Fact]
    public void ProcessStorageEnumerator_DetectsForbiddenApis()
    {
        Assert.True(ProcessStorageDiskEnumerator.ContainsForbiddenApi("Clear-Disk -Number 0"));
        Assert.True(ProcessStorageDiskEnumerator.ContainsForbiddenApi("Initialize-Disk -PartitionStyle GPT"));
        Assert.True(ProcessStorageDiskEnumerator.ContainsForbiddenApi("Format-Volume -DriveLetter C"));
        Assert.True(ProcessStorageDiskEnumerator.ContainsForbiddenApi("-AllowDestructive"));
        Assert.True(ProcessStorageDiskEnumerator.ContainsForbiddenApi("diskpart /s script.txt"));
    }

    [Fact]
    public void StudioDisksSource_ContainsNoEraseApiInvocations()
    {
        var disksDir = Path.Combine(RepoRoot(), "src", "Baremetal.Shared", "Disks");
        Assert.True(Directory.Exists(disksDir), disksDir);

        // Invocation-shaped patterns (cmdlet call / flag), not mere mention in safety detectors.
        var invokePatterns = new[]
        {
            @"Clear-Disk\s+-",
            @"Initialize-Disk\s+-",
            @"Format-Volume\s+-",
            @"\bAllowDestructive\b",
            @"\bdiskpart\b",
        };

        var violations = new List<string>();
        foreach (var file in Directory.GetFiles(disksDir, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var fileName = Path.GetFileName(file);

            // Detector method intentionally lists forbidden tokens as search needles — exclude that file
            // from invocation grep; the allowlisted script is proven separately.
            if (fileName == "ProcessStorageDiskEnumerator.cs")
            {
                Assert.False(
                    ProcessStorageDiskEnumerator.ContainsForbiddenApi(
                        ProcessStorageDiskEnumerator.ReadOnlyInventoryScript));
                continue;
            }

            foreach (var pattern in invokePatterns)
            {
                if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    violations.Add($"{fileName} matches /{pattern}/");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Studio Disks path must not invoke erase APIs: " + string.Join("; ", violations));
    }

    [Fact]
    public void Interface_IsImplementedByFixtureAndLive()
    {
        Assert.Contains(typeof(IDiskInventoryProvider), typeof(FixtureDiskInventoryProvider).GetInterfaces());
        Assert.Contains(typeof(IDiskInventoryProvider), typeof(LiveDiskInventoryProvider).GetInterfaces());

        var method = typeof(IDiskInventoryProvider).GetMethod(nameof(IDiskInventoryProvider.GetInventory));
        Assert.NotNull(method);
        Assert.Equal(typeof(DiskInventoryResult), method!.ReturnType);
    }

    private sealed class FakeDiskEnumerator : IReadOnlyDiskEnumerator
    {
        private readonly IReadOnlyList<DiskInventoryItem> _disks;

        public FakeDiskEnumerator(IReadOnlyList<DiskInventoryItem> disks) => _disks = disks;

        public ReadOnlyDiskEnumResult Enumerate() =>
            new()
            {
                Succeeded = true,
                Disks = _disks,
            };
    }
}
