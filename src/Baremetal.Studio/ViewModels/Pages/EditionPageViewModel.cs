using System.Collections.ObjectModel;
using Baremetal.Shared.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Baremetal.Studio.ViewModels.Pages;

public partial class EditionPageViewModel : ObservableObject
{
    public ObservableCollection<ImageEditionInfo> Editions { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    private ImageEditionInfo? _selectedEdition;

    public bool CanProceed => SelectedEdition is not null && SelectedEdition.Index >= 1;

    public void SyncFrom(IEnumerable<ImageEditionInfo> editions, int? preferredIndex = null)
    {
        Editions.Clear();
        foreach (var edition in editions)
        {
            Editions.Add(edition);
        }

        if (preferredIndex is int index)
        {
            SelectedEdition = Editions.FirstOrDefault(e => e.Index == index)
                              ?? Editions.FirstOrDefault();
        }
        else
        {
            SelectedEdition = Editions.FirstOrDefault();
        }

        OnPropertyChanged(nameof(CanProceed));
    }
}
