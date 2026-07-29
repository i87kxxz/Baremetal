using System.IO;
using System.Security;
using Baremetal.PowerShellBridge;
using Baremetal.Shared.Disks;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Shared.Profiles;
using Baremetal.Studio.Services;
using Baremetal.Studio.ViewModels;

namespace Baremetal.Studio.Tests;

public class PasswordYamlSafetyTests
{
    [Fact]
    public void BuildWizardInput_AndYaml_NeverIncludeSecurePasswordPlaintext()
    {
        const string secret = "NeverSerializeThisPassword99!";
        var wizard = CreateWizard();

        wizard.SourcePage.ImagePath = @"C:\images\demo.wim";
        // Bypass file inspect: seed edition selection directly.
        wizard.EditionPage.SyncFrom(
            new[]
            {
                new ImageEditionInfo
                {
                    Index = 1,
                    Name = "Demo",
                    Description = "demo",
                },
            },
            preferredIndex: 1);

        using var secure = new SecureString();
        foreach (var ch in secret)
        {
            secure.AppendChar(ch);
        }

        secure.MakeReadOnly();
        wizard.LocaleAccountPage.UserName = "BMAdmin";
        wizard.LocaleAccountPage.PasswordMode = "generated";
        wizard.LocaleAccountPage.PasswordOutput = "file";
        wizard.LocaleAccountPage.PasswordDestination = "provisioning-media";
        wizard.LocaleAccountPage.SetSecurePassword(secure.Copy());

        var input = wizard.BuildWizardInput();
        Assert.Equal("generated", input.PasswordMode);
        Assert.Equal("file", input.PasswordOutput);
        Assert.Equal("provisioning-media", input.PasswordDestination);

        // ProfileWizardInput has no plaintext password field.
        Assert.Null(typeof(ProfileWizardInput).GetProperty("Password"));
        Assert.Null(typeof(ProfileWizardInput).GetProperty("PasswordValue"));
        Assert.Null(typeof(ProfileWizardInput).GetProperty("SecurePassword"));

        var profiles = new ProfileDocumentService();
        var yaml = profiles.ToYaml(profiles.Build(input));
        Assert.DoesNotContain(secret, yaml, StringComparison.Ordinal);
        Assert.Contains("mode: generated", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("value:", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("plaintext:", yaml, StringComparison.OrdinalIgnoreCase);

        wizard.RefreshReview();
        Assert.DoesNotContain(secret, wizard.ReviewPage.YamlPreview, StringComparison.Ordinal);
        Assert.Equal("generated", wizard.ReviewPage.SummaryPasswordMode);
        Assert.Equal("file", wizard.ReviewPage.SummaryPasswordOutput);
        Assert.DoesNotContain(secret, wizard.ReviewPage.SummaryPasswordMode, StringComparison.Ordinal);
    }

    private static WizardViewModel CreateWizard()
    {
        var engine = new StubEngineRunner();
        var editions = new[]
        {
            new ImageEditionInfo { Index = 1, Name = "Demo", Description = "demo" },
        };
        return new WizardViewModel(
            new StubImageInspector(),
            new StubDiskInventory(),
            new ProfileDocumentService(),
            engine,
            new DryRunWhatIfService(engine),
            new StubFilePicker(),
            new ThemeService(),
            new StubWindowsImageResolver(editions),
            new ProvisioningMediaBuilder(new ProfileDocumentService()),
            new MockUsbMediaWriter(),
            new StubMediaProvider(),
            new StubMediaTransferService(),
            new StubMicrosoftDownloadPageLauncher(),
            repositoryRoot: Path.GetTempPath());
    }

    private sealed class StubWindowsImageResolver : IWindowsImageResolver
    {
        private readonly IReadOnlyList<ImageEditionInfo> _editions;

        public StubWindowsImageResolver(IReadOnlyList<ImageEditionInfo> editions) => _editions = editions;

        public WindowsImageResolveResult Resolve(string path) =>
            WindowsImageResolveResult.Success(new WindowsImageResolveSession(
                sourcePath: path,
                payloadFullPath: path,
                payloadFileName: "install.wim",
                format: "wim",
                containedImageRelativePath: string.Empty,
                editions: _editions));
    }

    private sealed class StubImageInspector : IImageInspector
    {
        public ImageInspectResult Inspect(string path) =>
            new()
            {
                Succeeded = true,
                Source = new ImageSourceInfo
                {
                    Path = path,
                    Format = "wim",
                    Editions =
                    [
                        new ImageEditionInfo { Index = 1, Name = "Demo", Description = "demo" },
                    ],
                },
            };
    }

    private sealed class StubDiskInventory : IDiskInventoryProvider
    {
        public DiskInventoryResult GetInventory() =>
            new()
            {
                Succeeded = true,
                Disks = Array.Empty<DiskInventoryItem>(),
            };
    }

    private sealed class StubEngineRunner : IEngineProcessRunner
    {
        public Task<EngineRunResult> RunAsync(
            EngineRunOptions options,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new EngineRunResult
            {
                ExitCode = 0,
                ShellPath = "pwsh",
                ScriptPath = "invoke-engine.ps1",
                Events = Array.Empty<Baremetal.Shared.Models.Events.ProvisionEvent>(),
                Warnings = Array.Empty<string>(),
            });
    }

    private sealed class StubFilePicker : IFilePickerService
    {
        public string? PickImagePath(string? initialDirectory = null) => null;
    }

    private sealed class StubMediaProvider : IMediaProvider
    {
        public string Name => "test";
        public Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(MediaCatalog.Empty);

        public Task<MediaDescriptor> ResolveAsync(MediaSelection selection, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubMediaTransferService : IMediaTransferService
    {
        public Task<MediaTransferResult> DownloadAsync(MediaDownloadRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MediaTransferResult { Status = MediaTransferStatus.Failed, Error = "not used" });
    }

    private sealed class StubMicrosoftDownloadPageLauncher : IMicrosoftDownloadPageLauncher
    {
        public void OpenWindowsDownloadPage() { }
    }
}
