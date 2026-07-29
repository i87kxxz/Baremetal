using System.IO;
using Baremetal.PowerShellBridge;
using Baremetal.Shared.Disks;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Shared.Profiles;
using Baremetal.Studio.Services;
using Baremetal.Studio.ViewModels;
using Baremetal.Studio.ViewModels.Pages;

namespace Baremetal.Studio.Tests;

public class WizardViewModelTests
{
    [Fact]
    public void Starts_On_Source_Cannot_Go_Back()
    {
        var vm = CreateWizard();
        Assert.Equal(WizardStep.Source, vm.CurrentStep);
        Assert.False(vm.CanGoBack);
        Assert.False(vm.CanGoNext);
        Assert.IsType<SourcePageViewModel>(vm.CurrentPage);
    }

    [Fact]
    public void Source_CanGoNext_Requires_Successful_Inspect_With_Editions()
    {
        var vm = CreateWizard(editions: Array.Empty<ImageEditionInfo>());
        vm.SourcePage.SetPathAndInspect(@"C:\images\empty.json");
        Assert.False(vm.CanGoNext);

        vm = CreateWizard();
        vm.SourcePage.SetPathAndInspect(@"C:\images\demo.json");
        Assert.True(vm.SourcePage.CanProceed);
        Assert.True(vm.CanGoNext);
    }

    [Fact]
    public void Navigation_Next_And_Back_Across_Steps()
    {
        var vm = CreateWizard(disks:
        [
            new DiskInventoryItem
            {
                Number = 0,
                Model = "VirtIO",
                Serial = "BMTEST001",
                SizeGib = 32,
                BusType = "virtio",
            },
        ]);

        vm.SourcePage.SetPathAndInspect(@"C:\images\demo.json");
        Assert.True(vm.NextCommand.CanExecute(null));
        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.Edition, vm.CurrentStep);
        Assert.True(vm.CanGoBack);
        Assert.True(vm.CanGoNext);
        Assert.NotNull(vm.EditionPage.SelectedEdition);

        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.Disk, vm.CurrentStep);
        Assert.True(vm.CanGoNext);
        Assert.Single(vm.DiskPage.Disks);

        vm.DiskPage.SelectedDisk = vm.DiskPage.Disks[0];
        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.LocaleAccount, vm.CurrentStep);
        Assert.True(vm.CanGoNext);

        vm.LocaleAccountPage.UserName = "BMAdmin";
        vm.LocaleAccountPage.PasswordMode = "generated";
        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.PostProvision, vm.CurrentStep);
        Assert.True(vm.CanGoNext);

        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.Review, vm.CurrentStep);
        Assert.False(string.IsNullOrWhiteSpace(vm.ReviewPage.YamlPreview));
        Assert.Contains("mode: generated", vm.ReviewPage.YamlPreview, StringComparison.Ordinal);
        Assert.DoesNotContain("plaintext", vm.ReviewPage.YamlPreview, StringComparison.OrdinalIgnoreCase);

        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.UsbMedia, vm.CurrentStep);
        Assert.True(vm.CanGoNext);

        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.DryRun, vm.CurrentStep);
        Assert.False(vm.CanGoNext);
        Assert.True(vm.DryRunPage.IsRunEnabled);
        Assert.False(string.IsNullOrWhiteSpace(vm.DryRunPage.ProfileYaml));
        Assert.Contains("-WhatIf", vm.DryRunPage.CommandPreview, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowDestructive", vm.DryRunPage.CommandPreview, StringComparison.OrdinalIgnoreCase);

        vm.BackCommand.Execute(null);
        Assert.Equal(WizardStep.UsbMedia, vm.CurrentStep);
        vm.BackCommand.Execute(null);
        Assert.Equal(WizardStep.Review, vm.CurrentStep);
    }

    [Fact]
    public void Edition_CanGoNext_Requires_Selection()
    {
        var vm = CreateWizard();
        vm.SourcePage.SetPathAndInspect(@"C:\images\demo.json");
        vm.NextCommand.Execute(null);
        Assert.Equal(WizardStep.Edition, vm.CurrentStep);

        vm.EditionPage.SelectedEdition = null;
        Assert.False(vm.CanGoNext);

        vm.EditionPage.SelectedEdition = vm.EditionPage.Editions[0];
        Assert.True(vm.CanGoNext);
    }

    [Fact]
    public void BuildWizardInput_Never_Includes_SecurePassword_In_Yaml()
    {
        var vm = CreateWizard();
        vm.SourcePage.SetPathAndInspect(@"C:\images\demo.json");
        vm.EditionPage.SyncFrom(vm.SourcePage.Editions);
        vm.LocaleAccountPage.UserName = "BMAdmin";
        vm.LocaleAccountPage.PasswordMode = "generated";
        vm.LocaleAccountPage.PasswordOutput = "file";
        vm.LocaleAccountPage.SetSecurePassword(CreateSecureString("SuperSecret-Value-123!"));

        var input = vm.BuildWizardInput();
        Assert.Equal("generated", input.PasswordMode);
        Assert.Equal("file", input.PasswordOutput);

        var yaml = new ProfileDocumentService().ToYaml(new ProfileDocumentService().Build(input));
        Assert.DoesNotContain("SuperSecret-Value-123!", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("value:", yaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildWizardInput_IsoSource_UsesResolvedWimPayload_NotIsoPath()
    {
        var vm = CreateWizard(disks:
        [
            new DiskInventoryItem
            {
                Number = 0,
                Model = "DemoDisk",
                Serial = "DISK001",
                SizeGib = 256,
                BusType = "NVMe",
            },
        ]);
        vm.SourcePage.SetPathAndInspect(@"C:\images\windows.iso");
        vm.EditionPage.SyncFrom(vm.SourcePage.Editions);
        vm.EditionPage.SelectedEdition = vm.EditionPage.Editions[0];
        vm.DiskPage.LoadInventory();
        vm.DiskPage.SelectedDisk = vm.DiskPage.Disks[0];

        var input = vm.BuildWizardInput();
        Assert.Equal("windows", input.ImageKind);
        Assert.Equal("wim", input.ImageType);
        Assert.Equal(@"Z:\mount\sources\install.esd", input.ImagePath);
        Assert.DoesNotContain(".iso", input.ImagePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(256, input.MinimumSizeGib);
        Assert.Equal("DISK001", input.PreferredSerial);
        Assert.NotNull(vm.ActiveImageSession);
        Assert.True(vm.ActiveImageSession!.IsMountHeld);

        var svc = new ProfileDocumentService();
        var profile = svc.Build(input);
        var validation = svc.Validate(profile);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));

        var yaml = svc.ToYaml(profile);
        Assert.Contains("type: wim", yaml, StringComparison.Ordinal);
        Assert.Contains("install.esd", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("type: iso", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain(".iso", yaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RefreshDryRun_IsoSource_ProfileYaml_UsesResolvedPayload()
    {
        var vm = CreateWizard();
        vm.SourcePage.SetPathAndInspect(@"C:\images\windows.iso");
        vm.EditionPage.SyncFrom(vm.SourcePage.Editions);
        vm.EditionPage.SelectedEdition = vm.EditionPage.Editions[0];

        vm.RefreshDryRun();

        Assert.Contains("install.esd", vm.DryRunPage.ProfileYaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".iso", vm.DryRunPage.ProfileYaml, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(vm.ActiveImageSession);
    }

    [Fact]
    public void Review_RequiredSummaryFields_Are_Present()
    {
        foreach (var name in ReviewPageViewModel.RequiredSummaryFields)
        {
            Assert.NotNull(typeof(ReviewPageViewModel).GetProperty(name));
        }
    }

    [Fact]
    public void Disk_Step_Allows_Next_Without_Serial_Selection()
    {
        var vm = CreateWizard(disks:
        [
            new DiskInventoryItem { Number = 1, Serial = "ABC", SizeGib = 10 },
        ]);
        AdvanceTo(vm, WizardStep.Disk);
        Assert.Null(vm.DiskPage.PreferredSerial);
        Assert.True(vm.CanGoNext);
    }

    private static void AdvanceTo(WizardViewModel vm, WizardStep target)
    {
        vm.SourcePage.SetPathAndInspect(@"C:\images\demo.json");
        while (vm.CurrentStep < target)
        {
            Assert.True(vm.CanGoNext, $"Cannot advance from {vm.CurrentStep}");
            vm.NextCommand.Execute(null);
        }
    }

    private static WizardViewModel CreateWizard(
        IReadOnlyList<ImageEditionInfo>? editions = null,
        IReadOnlyList<DiskInventoryItem>? disks = null)
    {
        editions ??=
        [
            new ImageEditionInfo { Index = 1, Name = "Windows Demo", Description = "Fixture" },
            new ImageEditionInfo { Index = 2, Name = "Windows Demo Pro" },
        ];

        disks ??= Array.Empty<DiskInventoryItem>();

        var engine = new FakeEngineRunner();
        return new WizardViewModel(
            new FakeImageInspector(editions),
            new FakeDiskInventory(disks),
            new ProfileDocumentService(),
            engine,
            new DryRunWhatIfService(engine),
            new FakeFilePicker(),
            new ThemeService(),
            new FakeWindowsImageResolver(editions),
            new ProvisioningMediaBuilder(new ProfileDocumentService()),
            new MockUsbMediaWriter(),
            new FakeMediaProvider(),
            new FakeMediaTransferService(),
            new FakeMicrosoftDownloadPageLauncher(),
            repositoryRoot: Path.GetTempPath());
    }

    private static System.Security.SecureString CreateSecureString(string value)
    {
        var ss = new System.Security.SecureString();
        foreach (var c in value)
        {
            ss.AppendChar(c);
        }

        ss.MakeReadOnly();
        return ss;
    }

    private sealed class FakeWindowsImageResolver : IWindowsImageResolver
    {
        private readonly IReadOnlyList<ImageEditionInfo> _editions;

        public FakeWindowsImageResolver(IReadOnlyList<ImageEditionInfo> editions) => _editions = editions;

        public WindowsImageResolveResult Resolve(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return WindowsImageResolveResult.Failure("path required");
            }

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".iso")
            {
                var relative = Path.Combine("sources", "install.esd");
                var payload = Path.Combine(@"Z:\mount", relative);
                var mount = new FakeMountLifetime();
                var session = new WindowsImageResolveSession(
                    sourcePath: path,
                    payloadFullPath: payload,
                    payloadFileName: "install.esd",
                    format: "iso",
                    containedImageRelativePath: relative,
                    editions: _editions,
                    mountLifetime: mount);
                return WindowsImageResolveResult.Success(session);
            }

            var format = ext switch
            {
                ".wim" => "wim",
                ".esd" => "esd",
                _ => "json",
            };
            var fileName = format == "esd" ? "install.esd" : "install.wim";
            var direct = new WindowsImageResolveSession(
                sourcePath: path,
                payloadFullPath: path,
                payloadFileName: fileName,
                format: format,
                containedImageRelativePath: string.Empty,
                editions: _editions);
            return WindowsImageResolveResult.Success(direct);
        }
    }

    private sealed class FakeMountLifetime : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private sealed class FakeImageInspector : IImageInspector
    {
        private readonly IReadOnlyList<ImageEditionInfo> _editions;

        public FakeImageInspector(IReadOnlyList<ImageEditionInfo> editions) => _editions = editions;

        public ImageInspectResult Inspect(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return ImageInspectResult.Failure("path required");
            }

            var format = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".iso" => "iso",
                ".wim" => "wim",
                ".esd" => "esd",
                _ => "json",
            };

            if (_editions.Count == 0)
            {
                return ImageInspectResult.Success(new ImageSourceInfo
                {
                    Path = path,
                    Format = format,
                    ContainedImageRelativePath = format == "iso" ? Path.Combine("sources", "install.esd") : string.Empty,
                    Editions = Array.Empty<ImageEditionInfo>(),
                });
            }

            return ImageInspectResult.Success(new ImageSourceInfo
            {
                Path = path,
                Format = format,
                ContainedImageRelativePath = format == "iso" ? Path.Combine("sources", "install.esd") : string.Empty,
                Editions = _editions,
            });
        }
    }

    private sealed class FakeDiskInventory : IDiskInventoryProvider
    {
        private readonly IReadOnlyList<DiskInventoryItem> _disks;

        public FakeDiskInventory(IReadOnlyList<DiskInventoryItem> disks) => _disks = disks;

        public DiskInventoryResult GetInventory() => DiskInventoryResult.Success(_disks);
    }

    private sealed class FakeEngineRunner : IEngineProcessRunner
    {
        public Task<EngineRunResult> RunAsync(
            EngineRunOptions options,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new EngineRunResult
            {
                ExitCode = 0,
                ShellPath = "fixture",
                ScriptPath = EngineProcessDefaults.InvokeScriptRelativePath,
                Events = Array.Empty<Baremetal.Shared.Models.Events.ProvisionEvent>(),
                Warnings = Array.Empty<string>(),
            });
    }

    private sealed class FakeFilePicker : IFilePickerService
    {
        public string? PickImagePath(string? initialDirectory = null) => null;
    }

    private sealed class FakeMediaProvider : IMediaProvider
    {
        public string Name => "test";
        public Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(MediaCatalog.Empty);

        public Task<MediaDescriptor> ResolveAsync(MediaSelection selection, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeMediaTransferService : IMediaTransferService
    {
        public Task<MediaTransferResult> DownloadAsync(MediaDownloadRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MediaTransferResult { Status = MediaTransferStatus.Failed, Error = "not used" });
    }

    private sealed class FakeMicrosoftDownloadPageLauncher : IMicrosoftDownloadPageLauncher
    {
        public void OpenWindowsDownloadPage() { }
    }
}
