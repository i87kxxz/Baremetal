namespace Baremetal.Shared.Disks;

/// <summary>
/// Read-only disk inventory for Studio presentation (v0.2 display-only).
/// Implementations must never erase, clean, initialize, or format disks.
/// </summary>
public interface IDiskInventoryProvider
{
    /// <summary>Enumerate present disks for display. Never mutates storage.</summary>
    DiskInventoryResult GetInventory();
}
