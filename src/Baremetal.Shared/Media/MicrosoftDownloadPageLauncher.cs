using System.Diagnostics;

namespace Baremetal.Shared.Media;

public sealed class MicrosoftDownloadPageLauncher : IMicrosoftDownloadPageLauncher
{
    public static readonly Uri DownloadPage = new("https://www.microsoft.com/software-download/windows11");

    public void OpenWindowsDownloadPage()
    {
        Process.Start(new ProcessStartInfo(DownloadPage.AbsoluteUri) { UseShellExecute = true });
    }
}
