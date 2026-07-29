namespace Baremetal.Shared.Imaging;

/// <summary>
/// Holds a resolved Windows install payload. When the source was an ISO, the mount remains
/// active until <see cref="Dispose"/> so callers can copy <see cref="PayloadFullPath"/> to staging.
/// </summary>
public sealed class WindowsImageResolveSession : IDisposable
{
    private readonly IDisposable? _mountLifetime;
    private bool _disposed;

    public WindowsImageResolveSession(
        string sourcePath,
        string payloadFullPath,
        string payloadFileName,
        string format,
        string containedImageRelativePath,
        IReadOnlyList<ImageEditionInfo> editions,
        IDisposable? mountLifetime = null)
    {
        SourcePath = sourcePath ?? throw new ArgumentNullException(nameof(sourcePath));
        PayloadFullPath = payloadFullPath ?? throw new ArgumentNullException(nameof(payloadFullPath));
        PayloadFileName = payloadFileName ?? throw new ArgumentNullException(nameof(payloadFileName));
        Format = format ?? throw new ArgumentNullException(nameof(format));
        ContainedImageRelativePath = containedImageRelativePath ?? string.Empty;
        Editions = editions ?? Array.Empty<ImageEditionInfo>();
        _mountLifetime = mountLifetime;
    }

    /// <summary>Original user-picked path (ISO, WIM, ESD, or JSON).</summary>
    public string SourcePath { get; }

    /// <summary>Filesystem path to copy from (mounted ISO payload or direct WIM/ESD).</summary>
    public string PayloadFullPath { get; }

    /// <summary>File name to use on media (install.wim or install.esd).</summary>
    public string PayloadFileName { get; }

    /// <summary>Normalized source format: wim, esd, iso, or json.</summary>
    public string Format { get; }

    /// <summary>When source is ISO, relative path inside the ISO (e.g. sources\install.esd).</summary>
    public string ContainedImageRelativePath { get; }

    public IReadOnlyList<ImageEditionInfo> Editions { get; }

    /// <summary>True while an ISO mount is still held.</summary>
    public bool IsMountHeld => _mountLifetime is not null && !_disposed;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _mountLifetime?.Dispose();
        }
        catch
        {
            // Best-effort dismount after staging copy or abort.
        }
    }
}
