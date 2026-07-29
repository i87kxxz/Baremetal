using Baremetal.Shared.Media;

namespace Baremetal.Shared.Tests;

public class MediaLayoutConstantsTests
{
    [Fact]
    public void BuildDataVolumePath_UsesLabelRelativeForm()
    {
        var path = MediaLayoutConstants.BuildDataVolumePath(@"Baremetal\images\install.esd");
        Assert.Equal(@"volume:BAREMETAL_DATA\Baremetal\images\install.esd", path);
        Assert.DoesNotContain(@"X:\", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryParseVolumePath_RoundTrips()
    {
        var built = MediaLayoutConstants.BuildDataVolumePath(@"Baremetal\images\install.wim");
        Assert.True(MediaLayoutConstants.TryParseVolumePath(built, out var label, out var relative));
        Assert.Equal(MediaLayoutConstants.DataVolumeLabel, label);
        Assert.Equal(@"Baremetal\images\install.wim", relative);
    }

    [Fact]
    public void TryParseVolumePath_RejectsHardcodedX()
    {
        Assert.False(MediaLayoutConstants.TryParseVolumePath(@"X:\Baremetal\images\install.wim", out _, out _));
    }
}
