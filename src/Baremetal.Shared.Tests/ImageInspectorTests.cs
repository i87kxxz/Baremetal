using System.Reflection;
using System.Text;
using Baremetal.Shared.Imaging;

namespace Baremetal.Shared.Tests;

public class ImageInspectorTests
{
    private static string FixturePath(string fileName)
    {
        var relative = Path.Combine("tests", "fixtures", "images", fileName);
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            DirectoryInfo? dir = new(start);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }
        }

        throw new FileNotFoundException($"Could not locate fixture {relative}");
    }

    [Fact]
    public void Inspect_JsonFixture_ParsesEditions()
    {
        var inspector = new ImageInspector(new FakeDismRunner());
        var result = inspector.Inspect(FixturePath("sample-wim-info.json"));

        Assert.True(result.Succeeded, result.Error);
        Assert.NotNull(result.Source);
        Assert.Equal("wim", result.Source!.Format);
        Assert.Equal(3, result.Source.Editions.Count);
        Assert.Equal(1, result.Source.Editions[0].Index);
        Assert.Equal("Windows 11 Home", result.Source.Editions[0].Name);
        Assert.Equal("x64", result.Source.Editions[0].Architecture);
        Assert.Equal("10.0.26100.1", result.Source.Editions[0].Version);
        Assert.Equal("Windows 11 Enterprise", result.Source.Editions[2].Name);
        Assert.Equal("arm64", result.Source.Editions[2].Architecture);
    }

    [Fact]
    public void Inspect_IsoJsonFixture_ParsesEditions()
    {
        var inspector = new ImageInspector(new FakeDismRunner());
        var result = inspector.Inspect(FixturePath("sample-iso-info.json"));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("iso", result.Source!.Format);
        Assert.Equal(2, result.Source.Editions.Count);
        Assert.Contains(result.Source.Editions, e => e.Name.Contains("Datacenter", StringComparison.Ordinal));
    }

    [Fact]
    public void JsonImageMetadataParser_Parse_StubWimInfo()
    {
        var json = File.ReadAllText(FixturePath("sample-wim-info.json"));
        var source = JsonImageMetadataParser.Parse(json);

        Assert.Equal("wim", source.Format);
        Assert.Equal(3, source.Editions.Count);
        Assert.All(source.Editions, e => Assert.False(string.IsNullOrWhiteSpace(e.Name)));
    }

    [Fact]
    public void DismWimInfoParser_Parse_StubWimInfoText()
    {
        const string stub = """
            Deployment Image Servicing and Management tool
            Version: 10.0.26100.1

            Details for image : C:\fake\install.wim

            Index : 1
            Name : Windows 11 Home
            Description : Windows 11 Home
            Size : 15,000,000,000 bytes
            Architecture : x64
            Version : 10.0.26100.1

            Index : 2
            Name : Windows 11 Pro
            Description : Windows 11 Pro
            Size : 16,000,000,000 bytes
            Architecture : x64
            Version : 10.0.26100.1

            The operation completed successfully.
            """;

        var editions = DismWimInfoParser.Parse(stub);
        Assert.Equal(2, editions.Count);
        Assert.Equal(1, editions[0].Index);
        Assert.Equal("Windows 11 Home", editions[0].Name);
        Assert.Equal("x64", editions[0].Architecture);
        Assert.Equal("10.0.26100.1", editions[0].Version);
        Assert.Equal(2, editions[1].Index);
        Assert.Equal("Windows 11 Pro", editions[1].Name);
    }

    [Fact]
    public void Inspect_MissingFile_ReturnsClearError()
    {
        var missing = Path.Combine(Path.GetTempPath(), "baremetal-missing-" + Guid.NewGuid().ToString("N") + ".wim");
        Assert.False(File.Exists(missing));

        var inspector = new ImageInspector(new FakeDismRunner());
        var result = inspector.Inspect(missing);

        Assert.False(result.Succeeded);
        Assert.Null(result.Source);
        Assert.Contains("not found", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFileName(missing), result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inspect_EmptyPath_ReturnsError()
    {
        var inspector = new ImageInspector(new FakeDismRunner());
        var result = inspector.Inspect("   ");
        Assert.False(result.Succeeded);
        Assert.Contains("required", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inspect_Wim_UsesDismWhenAvailable()
    {
        var temp = Path.Combine(Path.GetTempPath(), "baremetal-stub-" + Guid.NewGuid().ToString("N") + ".wim");
        File.WriteAllText(temp, "not-a-real-wim");
        try
        {
            var fake = new FakeDismRunner
            {
                Result = new DismImageInfoResult
                {
                    Succeeded = true,
                    ExitCode = 0,
                    StdOut = """
                        Index : 1
                        Name : Stub Edition
                        Architecture : x64
                        Version : 10.0.0.1
                        """,
                },
            };

            var inspector = new ImageInspector(fake);
            var result = inspector.Inspect(temp);

            Assert.True(result.Succeeded, result.Error);
            Assert.Equal("wim", result.Source!.Format);
            Assert.Single(result.Source.Editions);
            Assert.Equal("Stub Edition", result.Source.Editions[0].Name);
            Assert.Equal(temp, fake.LastImagePath, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [Fact]
    public void Inspect_Wim_WhenDismUnavailable_ReturnsGracefulError()
    {
        var temp = Path.Combine(Path.GetTempPath(), "baremetal-stub-" + Guid.NewGuid().ToString("N") + ".esd");
        File.WriteAllText(temp, "not-a-real-esd");
        try
        {
            var fake = new FakeDismRunner
            {
                Result = new DismImageInfoResult
                {
                    Succeeded = false,
                    DismUnavailable = true,
                    Error = "DISM is unavailable on this host; cannot inspect the image file.",
                },
            };

            var result = new ImageInspector(fake).Inspect(temp);
            Assert.False(result.Succeeded);
            Assert.Contains("DISM is unavailable", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [Fact]
    public void ProcessDismImageInfoRunner_OnlyUsesGetImageInfoSwitch()
    {
        // Safety: public constant must remain the read-only Get-ImageInfo switch.
        Assert.Equal("/Get-ImageInfo", ProcessDismImageInfoRunner.GetImageInfoSwitch);

        var source = typeof(ProcessDismImageInfoRunner).GetMethod(
            nameof(ProcessDismImageInfoRunner.GetImageInfo),
            BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(source);

        // Reflect over Imaging types to ensure no erase/apply APIs are exposed.
        var imagingTypes = typeof(IImageInspector).Assembly
            .GetTypes()
            .Where(t => t.Namespace == "Baremetal.Shared.Imaging");

        foreach (var type in imagingTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var name = method.Name;
                Assert.DoesNotContain("Apply", name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Delete", name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Erase", name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Cleanup", name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("ClearDisk", name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("FormatVolume", name, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void WimXmlMetadataReader_ParseWimXml_ReadsIndexes()
    {
        const string xml = """
            <?xml version="1.0"?>
            <WIM>
              <IMAGE INDEX="1"><NAME>Windows 10 Home</NAME><WINDOWS><ARCH>9</ARCH><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>19041</BUILD></VERSION></WINDOWS></IMAGE>
              <IMAGE INDEX="2"><NAME>Windows 10 Pro</NAME><WINDOWS><ARCH>9</ARCH><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>19041</BUILD></VERSION></WINDOWS></IMAGE>
            </WIM>
            """;
        var editions = WimXmlMetadataReader.ParseWimXml(xml);
        Assert.Equal(2, editions.Count);
        Assert.Equal("Windows 10 Home", editions[0].Name);
        Assert.Equal("x64", editions[0].Architecture);
        Assert.Equal("10.0.19041", editions[0].Version);
        Assert.Equal("Windows 10 Pro", editions[1].Name);
    }

    [Fact]
    public void WimXmlMetadataReader_TryRead_ParsesReshdrXmlResource()
    {
        // Minimal MSWIM container with RESHDR_DISK_SHORT XML metadata (uncompressed UTF-16 LE).
        const string xml = """
            <?xml version="1.0"?>
            <WIM>
              <IMAGE INDEX="1"><NAME>Windows 10 Pro</NAME><WINDOWS><ARCH>9</ARCH><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>19041</BUILD></VERSION></WINDOWS></IMAGE>
            </WIM>
            """;
        var xmlBytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(xml)).ToArray();
        var path = Path.Combine(Path.GetTempPath(), "baremetal-wimxml-" + Guid.NewGuid().ToString("N") + ".esd");
        try
        {
            using (var fs = File.Create(path))
            {
                var header = new byte[208];
                Encoding.ASCII.GetBytes("MSWIM\0\0\0").CopyTo(header, 0);
                BitConverter.GetBytes(208).CopyTo(header, 8); // hdr size
                BitConverter.GetBytes(0x010Du).CopyTo(header, 12); // version
                BitConverter.GetBytes(1u).CopyTo(header, 44); // image count

                const long xmlOffset = 208;
                // RESHDR at 72: 7-byte size, flag 0x02 (metadata), offset, original size
                var sizeLe = BitConverter.GetBytes((long)xmlBytes.Length);
                Array.Copy(sizeLe, 0, header, 72, 7);
                header[79] = 0x02;
                BitConverter.GetBytes(xmlOffset).CopyTo(header, 80);
                BitConverter.GetBytes((long)xmlBytes.Length).CopyTo(header, 88);

                fs.Write(header);
                fs.Write(xmlBytes);
            }

            var editions = WimXmlMetadataReader.TryRead(path);
            Assert.Single(editions);
            Assert.Equal("Windows 10 Pro", editions[0].Name);
            Assert.Equal("x64", editions[0].Architecture);
            Assert.Equal("10.0.19041", editions[0].Version);
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Inspect_Iso_MountsAndInspectsContainedWim()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "baremetal-iso-" + Guid.NewGuid().ToString("N"));
        var sources = Path.Combine(tempRoot, "sources");
        Directory.CreateDirectory(sources);
        var wim = Path.Combine(sources, "install.wim");
        File.WriteAllText(wim, "stub");
        var iso = Path.Combine(Path.GetTempPath(), "baremetal-fake-" + Guid.NewGuid().ToString("N") + ".iso");
        File.WriteAllText(iso, "fake-iso");

        try
        {
            var fakeMount = new FakeIsoMountService(tempRoot + Path.DirectorySeparatorChar);
            var fakeDism = new FakeDismRunner
            {
                Result = new DismImageInfoResult
                {
                    Succeeded = true,
                    ExitCode = 0,
                    StdOut = """
                        Index : 1
                        Name : Windows 10 Pro
                        Architecture : x64
                        Version : 10.0.19041.1

                        Index : 2
                        Name : Windows 10 Home
                        Architecture : x64
                        Version : 10.0.19041.1
                        """,
                },
            };

            var result = new ImageInspector(fakeDism, fakeMount).Inspect(iso);
            Assert.True(result.Succeeded, result.Error);
            Assert.Equal("iso", result.Source!.Format);
            Assert.Equal(2, result.Source.Editions.Count);
            Assert.Equal("Windows 10 Pro", result.Source.Editions[0].Name);
            Assert.Equal(Path.Combine("sources", "install.wim"), result.Source.ContainedImageRelativePath);
            Assert.True(fakeMount.Dismounted, "ISO must be dismounted after inspection.");
            Assert.Equal(wim, fakeDism.LastImagePath, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            try { File.Delete(iso); } catch { /* ignore */ }
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void FindWindowsImagePayload_PrefersInstallWim()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "baremetal-payload-" + Guid.NewGuid().ToString("N"));
        var sources = Path.Combine(tempRoot, "sources");
        Directory.CreateDirectory(sources);
        File.WriteAllText(Path.Combine(sources, "boot.wim"), "boot");
        File.WriteAllText(Path.Combine(sources, "install.wim"), "install");
        try
        {
            var payload = ImageInspector.FindWindowsImagePayload(tempRoot + Path.DirectorySeparatorChar);
            Assert.NotNull(payload);
            Assert.EndsWith("install.wim", payload!.FullPath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class FakeIsoMountService : IIsoMountService
    {
        private readonly string _root;

        public FakeIsoMountService(string root) => _root = root;

        public bool Dismounted { get; private set; }

        public IsoMountSession Mount(string isoPath) =>
            new(_root, () => Dismounted = true);
    }

    private sealed class FakeDismRunner : IDismImageInfoRunner
    {
        public DismImageInfoResult Result { get; set; } = new()
        {
            Succeeded = false,
            DismUnavailable = true,
            Error = "DISM not used in this test.",
        };

        public string? LastImagePath { get; private set; }

        public DismImageInfoResult GetImageInfo(string imageFilePath)
        {
            LastImagePath = imageFilePath;
            return Result;
        }
    }
}
