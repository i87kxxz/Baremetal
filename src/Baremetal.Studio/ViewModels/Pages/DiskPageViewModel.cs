using System.Collections.ObjectModel;
using Baremetal.Shared.Disks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Baremetal.Studio.ViewModels.Pages;

/// <summary>
/// Read-only disk inventory for profile preference (serial only). No erase/format/wipe UI.
/// </summary>
public partial class DiskPageViewModel : ObservableObject
{
    private readonly IDiskInventoryProvider _inventory;

    public DiskPageViewModel(IDiskInventoryProvider inventory)
    {
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
    }

    public ObservableCollection<DiskInventoryItem> Disks { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreferredSerial))]
    [NotifyPropertyChangedFor(nameof(SelectedDiskDisplay))]
    private DiskInventoryItem? _selectedDisk;

    [ObservableProperty]
    private string? _statusMessage;

    /// <summary>Serial written to <c>disk.selector.serial</c> — selection preference only.</summary>
    public string? PreferredSerial =>
        string.IsNullOrWhiteSpace(SelectedDisk?.Serial) ? null : SelectedDisk!.Serial!.Trim();

    public string SelectedDiskDisplay => SelectedDisk?.DisplayText ?? "(none selected — optional)";

    /// <summary>Disk step always allows Next; serial is an optional preference.</summary>
    public bool CanProceed => true;

    [RelayCommand]
    private void Refresh() => LoadInventory();

    public void LoadInventory()
    {
        Disks.Clear();
        SelectedDisk = null;
        StatusMessage = null;

        var result = _inventory.GetInventory();
        if (!result.Succeeded)
        {
            StatusMessage = result.Error ?? "Disk inventory unavailable.";
            return;
        }

        foreach (var disk in result.Disks.OrderBy(static d => d.Number))
        {
            Disks.Add(disk);
        }

        StatusMessage = Disks.Count == 0
            ? "No disks present."
            : $"{Disks.Count} disk(s) — select a serial preference (optional). Display only; no disk changes.";
    }
}
