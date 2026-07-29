using Baremetal.Shared.Imaging;

namespace Baremetal.Shared.Tests;

public class ImagePathContractTests
{
    [Theory]
    [InlineData(@"C:\images\install.wim", false)]
    [InlineData(@"C:\images\install.esd", false)]
    [InlineData(@"volume:BAREMETAL_DATA\Baremetal\images\install.wim", false)]
    [InlineData(@"volume:BAREMETAL_DATA\Baremetal\images\install.esd", false)]
    [InlineData(@"tests/fixtures/synthetic-root", false)]
    [InlineData(@"C:\Downloads\windows-10.iso", true)]
    [InlineData(@"C:\Downloads\WINDOWS.ISO", true)]
    [InlineData(@"D:\media\setup.ISO\", true)]
    public void IsIsoPath_DetectsIsoExtension(string path, bool expected) =>
        Assert.Equal(expected, ImagePathContract.IsIsoPath(path));

    [Fact]
    public void ValidateNotIso_ReturnsMessage_ForIso()
    {
        var error = ImagePathContract.ValidateNotIso(@"C:\a\b.iso");
        Assert.NotNull(error);
        Assert.Contains(".iso", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateNotIso_ReturnsNull_ForWim() =>
        Assert.Null(ImagePathContract.ValidateNotIso(@"Z:\mount\sources\install.wim"));
}
