using System.IO;
using Microsoft.Win32;

namespace Baremetal.Studio.Services;

public sealed class WpfFilePickerService : IFilePickerService
{
    public string? PickImagePath(string? initialDirectory = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Windows image or fixture",
            Filter =
                "Images and fixtures (*.wim;*.esd;*.iso;*.json)|*.wim;*.esd;*.iso;*.json|" +
                "WIM (*.wim)|*.wim|" +
                "ESD (*.esd)|*.esd|" +
                "ISO (*.iso)|*.iso|" +
                "JSON fixture (*.json)|*.json|" +
                "All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
