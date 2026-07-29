namespace Baremetal.Shared.Disks;

/// <summary>Result of a read-only live disk enumeration attempt.</summary>
public sealed class ReadOnlyDiskEnumResult
{
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    /// <summary>True when the host query mechanism could not be started (e.g. PowerShell missing).</summary>
    public bool EnumeratorUnavailable { get; init; }

    public IReadOnlyList<DiskInventoryItem> Disks { get; init; } = Array.Empty<DiskInventoryItem>();
}

/// <summary>
/// Thin read-only disk enumerator for the live Studio path.
/// Implementations must only query inventory (Get-Disk / WMI) — never Clear/Initialize/Format.
/// </summary>
public interface IReadOnlyDiskEnumerator
{
    ReadOnlyDiskEnumResult Enumerate();
}
