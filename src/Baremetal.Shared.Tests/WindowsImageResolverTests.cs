using Baremetal.Shared.Imaging;

namespace Baremetal.Shared.Tests;

public class WindowsImageResolverTests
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
    public void Resolve_JsonFixture_PassthroughNoMount()
    {
        var resolver = new WindowsImageResolver(new FakeDismRunner());
        var result = resolver.Resolve(FixturePath("sample-wim-info.json"));

        Assert.True(result.Succeeded, result.Error);
        Assert.NotNull(result.Session);
        using var session = result.Session!;
        Assert.False(session.IsMountHeld);
        Assert.Equal(3, session.Editions.Count);
        Assert.Equal("install.wim", session.PayloadFileName);
    }

    [Fact]
    public void Resolve_DirectWim_Passthrough()
    {
        var temp = Path.Combine(Path.GetTempPath(), "baremetal-resolve-" + Guid.NewGuid().ToString("N") + ".wim");
        File.WriteAllText(temp, "stub");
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

            var result = new WindowsImageResolver(fake).Resolve(temp);
            Assert.True(result.Succeeded, result.Error);
            using var session = result.Session!;
            Assert.False(session.IsMountHeld);
            Assert.Equal(temp, session.PayloadFullPath, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("install.wim", session.PayloadFileName);
            Assert.Equal("wim", session.Format);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [Fact]
    public void Resolve_DirectEsd_PreservesInstallEsdName()
    {
        var temp = Path.Combine(Path.GetTempPath(), "baremetal-resolve-" + Guid.NewGuid().ToString("N") + ".esd");
        File.WriteAllText(temp, "stub");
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
                        Name : ESD Edition
                        Architecture : x64
                        Version : 10.0.0.1
                        """,
                },
            };

            var result = new WindowsImageResolver(fake).Resolve(temp);
            Assert.True(result.Succeeded, result.Error);
            using var session = result.Session!;
            Assert.Equal("install.esd", session.PayloadFileName);
            Assert.Equal("esd", session.Format);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [Fact]
    public void Resolve_Iso_KeepsMountUntilDispose_AfterCopy()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "baremetal-resolve-iso-" + Guid.NewGuid().ToString("N"));
        var sources = Path.Combine(tempRoot, "sources");
        Directory.CreateDirectory(sources);
        var wim = Path.Combine(sources, "install.wim");
        File.WriteAllText(wim, "install-payload");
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
                        """,
                },
            };

            var result = new WindowsImageResolver(fakeDism, fakeMount).Resolve(iso);
            Assert.True(result.Succeeded, result.Error);
            Assert.NotNull(result.Session);

            // Mount must still be held so payload copy can succeed.
            Assert.False(fakeMount.Dismounted);
            Assert.True(result.Session!.IsMountHeld);

            var staging = Path.Combine(Path.GetTempPath(), "baremetal-stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                var dest = Path.Combine(staging, result.Session.PayloadFileName);
                File.Copy(result.Session.PayloadFullPath, dest, overwrite: true);
                Assert.True(File.Exists(dest));
                Assert.Equal("install-payload", File.ReadAllText(dest));
                Assert.False(fakeMount.Dismounted, "ISO must stay mounted until after copy completes.");
            }
            finally
            {
                try { Directory.Delete(staging, recursive: true); } catch { /* ignore */ }
            }

            result.Session.Dispose();
            Assert.True(fakeMount.Dismounted, "ISO must dismount on session dispose after copy.");
            Assert.False(result.Session.IsMountHeld);
        }
        finally
        {
            try { File.Delete(iso); } catch { /* ignore */ }
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Resolve_Iso_PrefersInstallEsdWhenWimMissing()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "baremetal-resolve-esd-" + Guid.NewGuid().ToString("N"));
        var sources = Path.Combine(tempRoot, "sources");
        Directory.CreateDirectory(sources);
        File.WriteAllText(Path.Combine(sources, "install.esd"), "esd-payload");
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
                        Name : Windows 11 Home
                        Architecture : x64
                        Version : 10.0.26100.1
                        """,
                },
            };

            var result = new WindowsImageResolver(fakeDism, fakeMount).Resolve(iso);
            Assert.True(result.Succeeded, result.Error);
            Assert.NotNull(result.Session);
            Assert.False(fakeMount.Dismounted, "Mount must stay alive until session dispose.");
            Assert.Equal("install.esd", result.Session!.PayloadFileName);
            Assert.Equal(Path.Combine("sources", "install.esd"), result.Session.ContainedImageRelativePath);
            result.Session.Dispose();
            Assert.True(fakeMount.Dismounted);
        }
        finally
        {
            try { File.Delete(iso); } catch { /* ignore */ }
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Resolve_MissingFile_ReturnsError()
    {
        var missing = Path.Combine(Path.GetTempPath(), "baremetal-missing-" + Guid.NewGuid().ToString("N") + ".wim");
        var result = new WindowsImageResolver(new FakeDismRunner()).Resolve(missing);
        Assert.False(result.Succeeded);
        Assert.Contains("not found", result.Error, StringComparison.OrdinalIgnoreCase);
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
