namespace Baremetal.Shared.Disks;

/// <summary>
/// Live <see cref="IDiskInventoryProvider"/> using a thin read-only Storage/WMI enumerator.
/// Studio v0.2 is display-only — this path never erases or initializes disks.
/// </summary>
public sealed class LiveDiskInventoryProvider : IDiskInventoryProvider
{
    private readonly IReadOnlyDiskEnumerator _enumerator;

    public LiveDiskInventoryProvider(IReadOnlyDiskEnumerator? enumerator = null)
    {
        _enumerator = enumerator ?? new ProcessStorageDiskEnumerator();
    }

    public DiskInventoryResult GetInventory()
    {
        ReadOnlyDiskEnumResult raw;
        try
        {
            raw = _enumerator.Enumerate();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return DiskInventoryResult.Failure(ex.Message);
        }

        if (!raw.Succeeded)
        {
            return DiskInventoryResult.Failure(
                raw.Error ?? (raw.EnumeratorUnavailable
                    ? "Live disk enumerator is unavailable."
                    : "Live disk inventory failed."));
        }

        var disks = raw.Disks
            .OrderBy(static d => d.Number)
            .ThenBy(static d => d.Serial, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return DiskInventoryResult.Success(disks);
    }
}
