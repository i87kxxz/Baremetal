namespace Baremetal.Studio.Services;

/// <summary>Abstraction for picking image files (keeps ViewModels free of OpenFileDialog).</summary>
public interface IFilePickerService
{
    /// <summary>Show an open-file dialog for WIM/ESD/ISO/JSON fixtures. Returns null when cancelled.</summary>
    string? PickImagePath(string? initialDirectory = null);
}
