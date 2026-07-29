using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using Baremetal.PostProvision;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Baremetal.Studio.ViewModels.Pages;

public partial class PostProvisionPageViewModel : ObservableObject
{
    private readonly IApplicationCatalog _catalog;
    private readonly string _selectionPath;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _statusMessage = "Select applications to install after the configured administrator first signs in.";
    public ObservableCollection<ApplicationChoice> Applications { get; } = [];
    public IReadOnlyList<string> Categories => Applications.Select(a => a.Application.Category).Distinct().OrderBy(x => x).ToList();
    public IReadOnlyList<string> SelectedApplicationIds => Applications.Where(a => a.IsSelected).Select(a => a.Application.Id).ToList();
    public bool CanProceed => true;
    public PostProvisionPageViewModel(IApplicationCatalog catalog)
    {
        _catalog = catalog;
        _selectionPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baremetal", "post-provision-selections.json");
        Load(); Refresh();
    }
    partial void OnSearchTextChanged(string value) => Refresh();
    public void Refresh()
    {
        var selected = Applications.Count == 0 ? _saved.ToHashSet(StringComparer.OrdinalIgnoreCase) : Applications.Where(a => a.IsSelected).Select(a => a.Application.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Applications.Clear();
        foreach (var app in _catalog.Search(SearchText)) Applications.Add(new ApplicationChoice(app, selected.Contains(app.Id), Save));
        OnPropertyChanged(nameof(Categories)); OnPropertyChanged(nameof(SelectedApplicationIds));
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_selectionPath)!);
        File.WriteAllText(_selectionPath, JsonSerializer.Serialize(SelectedApplicationIds));
        StatusMessage = $"{SelectedApplicationIds.Count} application(s) selected."; OnPropertyChanged(nameof(SelectedApplicationIds));
    }
    private void Load()
    {
        if (!File.Exists(_selectionPath)) return;
        try { _saved = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_selectionPath)) ?? []; } catch { _saved = []; }
    }
    private List<string> _saved = [];
    public sealed partial class ApplicationChoice(ApplicationDefinition application, bool selected, Action changed) : ObservableObject
    {
        public ApplicationDefinition Application { get; } = application;
        [ObservableProperty] private bool _isSelected = selected;
        partial void OnIsSelectedChanged(bool value) => changed();
    }
}
