namespace Baremetal.Shared.Imaging;

/// <summary>
/// Read-only inspection of WIM/ESD/ISO image metadata (editions, indexes, architecture, version).
/// Implementations must not apply, delete, or otherwise mutate images.
/// </summary>
public interface IImageInspector
{
    /// <summary>
    /// Inspect an image file or CI JSON metadata stub.
    /// Missing paths fail cleanly via <see cref="ImageInspectResult.Error"/> (does not throw for missing files).
    /// </summary>
    /// <param name="path">Absolute or relative path to .wim, .esd, .iso, or .json fixture.</param>
    ImageInspectResult Inspect(string path);
}
