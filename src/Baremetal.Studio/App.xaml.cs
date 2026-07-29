using System.Windows;
using Baremetal.PowerShellBridge;
using Baremetal.Shared.Disks;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Shared.Profiles;
using Baremetal.Studio.Services;
using Baremetal.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Baremetal.Studio;

public partial class App : Application
{
    private ServiceProvider? _services;

    public IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("Application services are not initialized.");

    protected override void OnStartup(StartupEventArgs e)
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        _services = services.BuildServiceProvider();

        var logger = _services.GetRequiredService<ILogger<App>>();
        logger.LogInformation("Baremetal Studio starting");

        var theme = _services.GetRequiredService<ThemeService>();
        theme.Apply(dark: false);

        var main = _services.GetRequiredService<MainWindow>();
        main.Show();

        base.OnStartup(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddLogging(builder =>
        {
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Information);
        });

        services.AddSingleton<IProfileDocumentService, ProfileDocumentService>();
        services.AddSingleton<IImageInspector, ImageInspector>();
        services.AddSingleton<IDismImageInfoRunner, ProcessDismImageInfoRunner>();
        services.AddSingleton<IWindowsImageResolver, WindowsImageResolver>();
        services.AddSingleton<MctMediaProvider>();
        services.AddSingleton<MicrosoftEvaluationMediaProvider>();
        services.AddSingleton<IMediaProvider>(provider => new CompositeMediaProvider(
        [
            provider.GetRequiredService<MicrosoftEvaluationMediaProvider>(),
            provider.GetRequiredService<MctMediaProvider>(),
        ]));
        services.AddSingleton<IMediaTransferService, MediaTransferService>();
        services.AddSingleton<IMicrosoftDownloadPageLauncher, MicrosoftDownloadPageLauncher>();
        services.AddSingleton<IProvisioningMediaBuilder, ProvisioningMediaBuilder>();

        // Display-only disk inventory (v0.2) — never erase/clean/initialize from Studio inventory path.
        services.AddSingleton<IReadOnlyDiskEnumerator, ProcessStorageDiskEnumerator>();
        services.AddSingleton<IDiskInventoryProvider, LiveDiskInventoryProvider>();

        var repoRoot = RepositoryRootLocator.Find();
        services.AddSingleton<IUsbMediaWriter>(_ => new ProcessUsbMediaWriter(repoRoot));

        services.AddSingleton<IEngineProcessRunner, EngineProcessRunner>();
        services.AddSingleton<IDryRunWhatIfService, DryRunWhatIfService>();
        services.AddSingleton<IFilePickerService, WpfFilePickerService>();
        services.AddSingleton<IDiagnosticsExport, DiagnosticsExport>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<WizardViewModel>();
        services.AddSingleton<MainWindow>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
