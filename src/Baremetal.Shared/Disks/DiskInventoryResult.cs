namespace Baremetal.Shared.Disks;

/// <summary>Outcome of <see cref="IDiskInventoryProvider.GetInventory"/> — never performs destructive disk operations.</summary>
public sealed class DiskInventoryResult
{
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    public IReadOnlyList<DiskInventoryItem> Disks { get; init; } = Array.Empty<DiskInventoryItem>();

    public static DiskInventoryResult Success(IReadOnlyList<DiskInventoryItem> disks)
    {
        ArgumentNullException.ThrowIfNull(disks);
        return new DiskInventoryResult
        {
            Succeeded = true,
            Disks = disks,
        };
    }

    public static DiskInventoryResult Failure(string error) =>
        new()
        {
            Succeeded = false,
            Error = string.IsNullOrWhiteSpace(error)
                ? "Disk inventory failed."
                : error.Trim(),
            Disks = Array.Empty<DiskInventoryItem>(),
        };
}
