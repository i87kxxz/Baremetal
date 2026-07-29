using System.Collections.ObjectModel;
using System.IO;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Studio.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Baremetal.Studio.ViewModels.Pages;

public partial class SourcePageViewModel : ObservableObject
{
    private readonly IImageInspector _inspector;
    private readonly IFilePickerService _filePicker;
    private readonly IMediaProvider _mediaProvider;
    private readonly IMediaTransferService _mediaTransfer;
    private readonly IMicrosoftDownloadPageLauncher _downloadPageLauncher;
    private CancellationTokenSource? _downloadCancellation;

    public SourcePageViewModel(
        IImageInspector inspector,
        IFilePickerService filePicker,
        IMediaProvider mediaProvider,
        IMediaTransferService mediaTransfer,
        IMicrosoftDownloadPageLauncher downloadPageLauncher)
    {
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
        _mediaProvider = mediaProvider ?? throw new ArgumentNullException(nameof(mediaProvider));
        _mediaTransfer = mediaTransfer ?? throw new ArgumentNullException(nameof(mediaTransfer));
        _downloadPageLauncher = downloadPageLauncher ?? throw new ArgumentNullException(nameof(downloadPageLauncher));
        DownloadDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads",
            "Baremetal");
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    [NotifyCanExecuteChangedFor(nameof(InspectCommand))]
    private string _imagePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    private bool _inspectSucceeded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private MediaProduct? _selectedProduct;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private MediaRelease? _selectedRelease;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private MediaArchitectureOption? _selectedArchitecture;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private MediaLanguage? _selectedLanguage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private string _downloadDirectory;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelDownloadCommand))]
    private bool _isDownloading;

    [ObservableProperty]
    private bool _isCatalogLoading;

    [ObservableProperty]
    private string? _downloadStatusMessage;

    public ObservableCollection<ImageEditionInfo> Editions { get; } = new();
    public ObservableCollection<MediaProduct> Products { get; } = new();
    public ObservableCollection<MediaRelease> Releases { get; } = new();
    public ObservableCollection<MediaArchitectureOption> Architectures { get; } = new();
    public ObservableCollection<MediaLanguage> Languages { get; } = new();

    public string? InspectedFormat { get; private set; }

    /// <summary>When the source is an ISO, relative path of install.wim/esd inside it (e.g. sources\install.wim).</summary>
    public string? ContainedImageRelativePath { get; private set; }

    public bool CanProceed =>
        InspectSucceeded &&
        Editions.Count > 0 &&
        !string.IsNullOrWhiteSpace(ImagePath);

    public bool CanDownload =>
        !IsDownloading &&
        SelectedProduct is not null &&
        SelectedRelease is not null &&
        SelectedArchitecture is not null &&
        SelectedLanguage is not null &&
        !string.IsNullOrWhiteSpace(DownloadDirectory);

    partial void OnSelectedProductChanged(MediaProduct? value)
    {
        Releases.Clear();
        Architectures.Clear();
        Languages.Clear();
        SelectedRelease = null;
        SelectedArchitecture = null;
        SelectedLanguage = null;

        if (value is null)
        {
            return;
        }

        foreach (var release in value.Releases)
        {
            Releases.Add(release);
        }

        SelectedRelease = Releases.FirstOrDefault();
    }

    partial void OnSelectedReleaseChanged(MediaRelease? value)
    {
        Architectures.Clear();
        Languages.Clear();
        SelectedArchitecture = null;
        SelectedLanguage = null;

        if (value is null)
        {
            return;
        }

        foreach (var architecture in value.Architectures)
        {
            Architectures.Add(architecture);
        }

        SelectedArchitecture = Architectures.FirstOrDefault();
    }

    partial void OnSelectedArchitectureChanged(MediaArchitectureOption? value)
    {
        Languages.Clear();
        SelectedLanguage = null;

        if (value is null)
        {
            return;
        }

        foreach (var language in value.Languages)
        {
            Languages.Add(language);
        }

        SelectedLanguage = Languages.FirstOrDefault();
    }

    [RelayCommand]
    private void Browse()
    {
        var picked = _filePicker.PickImagePath(
            string.IsNullOrWhiteSpace(ImagePath) ? null : Path.GetDirectoryName(ImagePath));
        if (picked is null)
        {
            return;
        }

        ImagePath = picked;
        Inspect();
    }

    [RelayCommand(CanExecute = nameof(CanInspect))]
    private void Inspect()
    {
        Editions.Clear();
        InspectSucceeded = false;
        InspectedFormat = null;
        ContainedImageRelativePath = null;
        StatusMessage = null;

        var result = _inspector.Inspect(ImagePath);
        if (!result.Succeeded || result.Source is null)
        {
            StatusMessage = result.Error ?? "Image inspection failed.";
            OnPropertyChanged(nameof(CanProceed));
            return;
        }

        InspectedFormat = result.Source.Format;
        ContainedImageRelativePath = string.IsNullOrWhiteSpace(result.Source.ContainedImageRelativePath)
            ? null
            : result.Source.ContainedImageRelativePath;

        foreach (var edition in result.Source.Editions)
        {
            Editions.Add(edition);
        }

        InspectSucceeded = Editions.Count > 0;
        if (InspectSucceeded)
        {
            StatusMessage = ContainedImageRelativePath is null
                ? $"Found {Editions.Count} edition(s) ({result.Source.Format})."
                : $"Found {Editions.Count} edition(s) from {ContainedImageRelativePath} inside the ISO.";
        }
        else
        {
            StatusMessage = "Image inspected but no editions were reported.";
        }

        OnPropertyChanged(nameof(CanProceed));
    }

    private bool CanInspect() => !string.IsNullOrWhiteSpace(ImagePath);

    [RelayCommand]
    private async Task LoadCatalogAsync()
    {
        if (IsCatalogLoading || Products.Count > 0)
        {
            return;
        }

        IsCatalogLoading = true;
        DownloadStatusMessage = "Loading available Microsoft-hosted media…";
        try
        {
            var catalog = await _mediaProvider.GetCatalogAsync();
            Products.Clear();
            foreach (var product in catalog.Products)
            {
                Products.Add(product);
            }

            SelectedProduct = Products.FirstOrDefault();
            DownloadStatusMessage = Products.Count == 0
                ? "No downloadable media is currently available from the catalog."
                : "Choose a product, release, architecture, and language. Edition is selected after inspection.";
        }
        catch (OperationCanceledException)
        {
            DownloadStatusMessage = "Loading the media catalog was cancelled.";
        }
        catch (Exception ex)
        {
            DownloadStatusMessage = "Media catalog unavailable: " + ex.Message;
        }
        finally
        {
            IsCatalogLoading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task DownloadAsync()
    {
        if (!CanDownload || SelectedProduct is null || SelectedRelease is null ||
            SelectedArchitecture is null || SelectedLanguage is null)
        {
            return;
        }

        var selection = new MediaSelection(
            SelectedProduct.Id,
            SelectedRelease.Id,
            SelectedArchitecture.Architecture,
            SelectedLanguage.Tag);
        var cancellation = new CancellationTokenSource();
        _downloadCancellation = cancellation;
        IsDownloading = true;
        DownloadStatusMessage = "Downloading Microsoft-hosted media…";

        try
        {
            var result = await _mediaTransfer.DownloadAsync(
                new MediaDownloadRequest
                {
                    Selection = selection,
                    DestinationDirectory = DownloadDirectory,
                },
                cancellation.Token);

            if (result.Status == MediaTransferStatus.Cancelled)
            {
                DownloadStatusMessage = "Download cancelled. The valid partial download was kept for resume.";
                return;
            }

            if (!result.Succeeded || string.IsNullOrWhiteSpace(result.OutputPath))
            {
                DownloadStatusMessage = "Download failed: " + (result.Error ?? "The media was not completed.");
                return;
            }

            ImagePath = result.OutputPath;
            Inspect();
            DownloadStatusMessage = InspectSucceeded
                ? $"Download complete from {result.FinalHost ?? "Microsoft"}. {StatusMessage}"
                : $"Download completed but inspection failed: {StatusMessage ?? "no Windows editions were found."}";
        }
        catch (OperationCanceledException)
        {
            DownloadStatusMessage = "Download cancelled. The valid partial download was kept for resume.";
        }
        catch (Exception ex)
        {
            DownloadStatusMessage = "Download failed: " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_downloadCancellation, cancellation))
            {
                _downloadCancellation = null;
            }

            cancellation.Dispose();
            IsDownloading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelDownload))]
    private void CancelDownload()
    {
        _downloadCancellation?.Cancel();
        DownloadStatusMessage = "Cancelling download…";
    }

    private bool CanCancelDownload() => IsDownloading && _downloadCancellation is not null;

    [RelayCommand]
    private void OpenMicrosoftDownloadPage()
    {
        try
        {
            _downloadPageLauncher.OpenWindowsDownloadPage();
            DownloadStatusMessage = "Opened Microsoft’s download page. Download media there, then use Browse and Inspect.";
        }
        catch (Exception ex)
        {
            DownloadStatusMessage = "Could not open Microsoft’s download page: " + ex.Message;
        }
    }

    /// <summary>Test/helper entry that sets a path and runs inspect without a file dialog.</summary>
    public void SetPathAndInspect(string path)
    {
        ImagePath = path;
        Inspect();
    }
}
