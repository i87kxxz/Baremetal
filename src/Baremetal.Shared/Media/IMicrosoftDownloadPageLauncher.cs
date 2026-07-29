namespace Baremetal.Shared.Media;

/// <summary>
/// Opens Microsoft's software-download pages as a user-directed fallback. This is intentionally not an
/// <see cref="IMediaProvider"/> because it supplies no machine-readable descriptor.
/// </summary>
public interface IMicrosoftDownloadPageLauncher
{
    void OpenWindowsDownloadPage();
}
