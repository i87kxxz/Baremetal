using System.IO;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Studio.Services;
using Baremetal.Studio.ViewModels.Pages;

namespace Baremetal.Studio.Tests;

public class SourcePageViewModelTests
{
    [Fact]
    public async Task Download_Uses_Only_Media_Selection_Then_Inspects_Output()
    {
        var provider = new FakeMediaProvider(CreateCatalog());
        var transfer = new FakeMediaTransferService(new MediaTransferResult
        {
            Status = MediaTransferStatus.Completed,
            OutputPath = @"C:\downloads\windows.iso",
            FinalHost = "software-download.microsoft.com",
        });
        var inspector = new FakeImageInspector();
        var vm = CreateViewModel(inspector, provider, transfer);

        await vm.LoadCatalogCommand.ExecuteAsync(null);
        await vm.DownloadCommand.ExecuteAsync(null);

        Assert.NotNull(transfer.Request);
        Assert.Equal(new MediaSelection("windows-11", "24h2", MediaArchitecture.X64, "en-us"), transfer.Request!.Selection);
        Assert.Equal(@"C:\downloads\windows.iso", vm.ImagePath);
        Assert.Equal(@"C:\downloads\windows.iso", inspector.LastPath);
        Assert.True(vm.InspectSucceeded);
        Assert.True(vm.CanProceed);
        Assert.Null(typeof(SourcePageViewModel).GetProperty("SelectedEdition"));
    }

    [Fact]
    public async Task Catalog_Selection_Cascades_Product_Release_Architecture_And_Language()
    {
        var vm = CreateViewModel(new FakeImageInspector(), new FakeMediaProvider(CreateCatalog()), new FakeMediaTransferService());

        await vm.LoadCatalogCommand.ExecuteAsync(null);

        Assert.Single(vm.Products);
        Assert.NotNull(vm.SelectedProduct);
        Assert.NotNull(vm.SelectedRelease);
        Assert.NotNull(vm.SelectedArchitecture);
        Assert.NotNull(vm.SelectedLanguage);
        Assert.Equal(MediaArchitecture.X64, vm.SelectedArchitecture!.Architecture);
        Assert.True(vm.CanDownload);
    }

    [Fact]
    public void Browser_Fallback_Only_Uses_The_Separate_Launcher()
    {
        var launcher = new FakeDownloadPageLauncher();
        var vm = new SourcePageViewModel(
            new FakeImageInspector(),
            new FakeFilePicker(),
            new FakeMediaProvider(MediaCatalog.Empty),
            new FakeMediaTransferService(),
            launcher);

        vm.OpenMicrosoftDownloadPageCommand.Execute(null);

        Assert.True(launcher.WasOpened);
        Assert.Contains("Opened Microsoft", vm.DownloadStatusMessage, StringComparison.Ordinal);
    }

    private static SourcePageViewModel CreateViewModel(
        FakeImageInspector inspector,
        FakeMediaProvider provider,
        FakeMediaTransferService transfer) =>
        new(inspector, new FakeFilePicker(), provider, transfer, new FakeDownloadPageLauncher())
        {
            DownloadDirectory = @"C:\downloads",
        };

    private static MediaCatalog CreateCatalog() => new(
    [
        new MediaProduct("windows-11", "Windows 11",
        [
            new MediaRelease("24h2", "24H2",
            [
                new MediaArchitectureOption(MediaArchitecture.X64,
                [
                    new MediaLanguage("en-us", "English (United States)"),
                ]),
            ]),
        ]),
    ]);

    private sealed class FakeMediaProvider(MediaCatalog catalog) : IMediaProvider
    {
        public string Name => "fake";
        public Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default) => Task.FromResult(catalog);
        public Task<MediaDescriptor> ResolveAsync(MediaSelection selection, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeMediaTransferService(MediaTransferResult? result = null) : IMediaTransferService
    {
        private readonly MediaTransferResult _result = result ?? new MediaTransferResult
        {
            Status = MediaTransferStatus.Failed,
            Error = "not configured",
        };

        public MediaDownloadRequest? Request { get; private set; }

        public Task<MediaTransferResult> DownloadAsync(MediaDownloadRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(_result);
        }
    }

    private sealed class FakeImageInspector : IImageInspector
    {
        public string? LastPath { get; private set; }

        public ImageInspectResult Inspect(string path)
        {
            LastPath = path;
            return ImageInspectResult.Success(new ImageSourceInfo
            {
                Path = path,
                Format = "iso",
                ContainedImageRelativePath = Path.Combine("sources", "install.esd"),
                Editions =
                [
                    new ImageEditionInfo { Index = 1, Name = "Windows Pro" },
                ],
            });
        }
    }

    private sealed class FakeFilePicker : IFilePickerService
    {
        public string? PickImagePath(string? initialDirectory = null) => null;
    }

    private sealed class FakeDownloadPageLauncher : IMicrosoftDownloadPageLauncher
    {
        public bool WasOpened { get; private set; }
        public void OpenWindowsDownloadPage() => WasOpened = true;
    }
}
