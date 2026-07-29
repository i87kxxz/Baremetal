namespace Baremetal.Shared.Imaging;

/// <summary>Result of a read-only DISM image-info query.</summary>
public sealed class DismImageInfoResult
{
    public bool Succeeded { get; init; }

    public int ExitCode { get; init; }

    public string StdOut { get; init; } = string.Empty;

    public string StdErr { get; init; } = string.Empty;

    public string? Error { get; init; }

    /// <summary>True when DISM could not be located or started.</summary>
    public bool DismUnavailable { get; init; }
}

/// <summary>
/// Thin process wrapper for read-only DISM image inspection.
/// Implementations must only invoke Get-ImageInfo / Get-WimInfo — never Apply/Delete/Cleanup.
/// </summary>
public interface IDismImageInfoRunner
{
    /// <summary>Run <c>dism /Get-ImageInfo /ImageFile:...</c> (or equivalent Get-WimInfo).</summary>
    DismImageInfoResult GetImageInfo(string imageFilePath);
}
