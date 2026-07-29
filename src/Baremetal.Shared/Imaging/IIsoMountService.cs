namespace Baremetal.Shared.Imaging;

/// <summary>
/// Read-only ISO mount helper used only to locate install.wim/install.esd for inspection.
/// Must never format, erase, or modify disks other than mounting/dismounting the given ISO.
/// </summary>
public interface IIsoMountService
{
    /// <summary>
    /// Mount an ISO and return a disposable session with the drive root (e.g. E:\).
    /// </summary>
    IsoMountSession Mount(string isoPath);
}

/// <summary>Mounted ISO session — dispose to dismount.</summary>
public sealed class IsoMountSession : IDisposable
{
    private readonly Action? _dismount;
    private bool _disposed;

    public IsoMountSession(string driveRoot, Action? dismount)
    {
        DriveRoot = driveRoot ?? throw new ArgumentNullException(nameof(driveRoot));
        _dismount = dismount;
    }

    /// <summary>Root of the mounted volume, including trailing separator when available.</summary>
    public string DriveRoot { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _dismount?.Invoke();
        }
        catch
        {
            // Best-effort dismount; inspection already finished or failed.
        }
    }
}
