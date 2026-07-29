using System.Collections.ObjectModel;
using System.IO;
using Baremetal.Shared.Disks;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Shared.Profiles;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Baremetal.Studio.ViewModels.Pages;

/// <summary>
/// Bootable USB Creator step: resolve ISO→WIM/ESD, stage media, write USB with safety gates.
/// </summary>
public partial class UsbMediaPageViewModel : ObservableObject
{
    private readonly IDiskInventoryProvider _inventory;
    private readonly IWindowsImageResolver _resolver;
    private readonly IProvisioningMediaBuilder _mediaBuilder;
    private readonly IUsbMediaWriter _usbWriter;
    private readonly IProfileDocumentService _profiles;
    private readonly string _repositoryRoot;

    private WindowsImageResolveSession? _openSession;

    public UsbMediaPageViewModel(
        IDiskInventoryProvider inventory,
        IWindowsImageResolver resolver,
        IProvisioningMediaBuilder mediaBuilder,
        IUsbMediaWriter usbWriter,
        IProfileDocumentService profiles,
        string repositoryRoot)
    {
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _mediaBuilder = mediaBuilder ?? throw new ArgumentNullException(nameof(mediaBuilder));
        _usbWriter = usbWriter ?? throw new ArgumentNullException(nameof(usbWriter));
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _repositoryRoot = string.IsNullOrWhiteSpace(repositoryRoot)
            ? throw new ArgumentException("Repository root is required.", nameof(repositoryRoot))
            : Path.GetFullPath(repositoryRoot);
    }

    public ObservableCollection<DiskInventoryItem> UsbDisks { get; } = new();

    [ObservableProperty]
    private string _sourceImagePath = string.Empty;

    [ObservableProperty]
    private string? _containedImageRelativePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FixedWarning))]
    [NotifyPropertyChangedFor(nameof(ConfirmPhraseHint))]
    [NotifyCanExecuteChangedFor(nameof(CreateMediaCommand))]
    private DiskInventoryItem? _selectedUsbDisk;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateMediaCommand))]
    private string _confirmPhrase = string.Empty;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string? _lastMediaImagePath;

    [ObservableProperty]
    private bool _mediaCreated;

    [ObservableProperty]
    private bool _isBusy;

    private ProfileWizardInput? _wizardInput;

    public string? FixedWarning =>
        SelectedUsbDisk?.WarnsAsFixedUsb == true
            ? "Warning: this USB target appears as Fixed (USB-as-fixed). Confirm model/serial carefully before erase."
            : null;

    public string ConfirmPhraseHint =>
        SelectedUsbDisk is null
            ? "Select a USB disk to see the required ERASE-<serial> phrase."
            : $"Type {UsbTargetSelector.BuildConfirmPhrase(SelectedUsbDisk)} to confirm erase.";

    /// <summary>USB step allows Next so DryRun WhatIf remains reachable without writing media.</summary>
    public bool CanProceed => true;

    public void Prepare(string sourceImagePath, string? containedImageRelativePath, ProfileWizardInput? wizardInput)
    {
        SourceImagePath = sourceImagePath?.Trim() ?? string.Empty;
        ContainedImageRelativePath = string.IsNullOrWhiteSpace(containedImageRelativePath)
            ? null
            : containedImageRelativePath.Trim();
        _wizardInput = wizardInput;
        StatusMessage = null;
        LastMediaImagePath = null;
        MediaCreated = false;
        ConfirmPhrase = string.Empty;
        LoadUsbDisks();
    }

    [RelayCommand]
    private void Refresh() => LoadUsbDisks();

    public void LoadUsbDisks()
    {
        UsbDisks.Clear();
        SelectedUsbDisk = null;

        var result = _inventory.GetInventory();
        if (!result.Succeeded)
        {
            StatusMessage = result.Error ?? "USB inventory unavailable.";
            return;
        }

        foreach (var disk in UsbTargetSelector.FilterCandidates(result.Disks))
        {
            UsbDisks.Add(disk);
        }

        StatusMessage = UsbDisks.Count == 0
            ? "No USB/removable candidate disks found (System/Boot/WinPE excluded)."
            : $"{UsbDisks.Count} USB candidate(s). Create writes GPT ESP media ({MediaLayoutConstants.BootVolumeLabel}) + {MediaLayoutConstants.DataVolumeLabel}. BM_BOOT may be hidden in Explorer after write — that is expected.";
    }

    [RelayCommand(CanExecute = nameof(CanCreateMedia))]
    private void CreateMedia()
    {
        if (SelectedUsbDisk is null || string.IsNullOrWhiteSpace(SourceImagePath))
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Resolving image and staging media…";
        CancelOpenSession();

        try
        {
            var resolve = _resolver.Resolve(SourceImagePath);
            if (!resolve.Succeeded || resolve.Session is null)
            {
                StatusMessage = resolve.Error ?? "Image resolve failed.";
                return;
            }

            _openSession = resolve.Session;

            var input = _wizardInput ?? BuildFallbackWizardInput();
            var profile = _profiles.Build(input);
            // Stage from the resolved payload (mounted install.wim|esd); builder rewrites to volume:...
            profile.Image.Path = _openSession.PayloadFullPath;
            profile.Image.Type = "wim";

            if (ImagePathContract.IsIsoPath(profile.Image.Path))
            {
                StatusMessage =
                    "Resolved payload is still an ISO. Mount must expose sources\\install.wim or install.esd.";
                return;
            }

            var stagingRoot = Path.Combine(_repositoryRoot, "out", "usb-staging");
            var winPeRoot = Path.Combine(_repositoryRoot, "out", "winpe-working", "media");

            var build = _mediaBuilder.Build(new ProvisioningMediaBuildRequest
            {
                ImageSession = _openSession,
                Profile = profile,
                StagingRoot = stagingRoot,
                WinPeMediaRoot = winPeRoot,
                AllowFixturePayload = IsFixturePayload(_openSession),
            });

            if (!build.Succeeded)
            {
                StatusMessage = build.Error ?? "Media staging failed.";
                return;
            }

            LastMediaImagePath = build.MediaImagePath;
            StatusMessage = "Writing USB media…";

            long requiredBytes = 0;
            try
            {
                if (File.Exists(build.StagedImagePath))
                {
                    requiredBytes += new FileInfo(build.StagedImagePath!).Length;
                }

                var bootDir = build.BootStagingRoot;
                if (!string.IsNullOrWhiteSpace(bootDir) && Directory.Exists(bootDir))
                {
                    requiredBytes += DirSize(bootDir);
                }
            }
            catch
            {
                requiredBytes = 0;
            }

            var write = _usbWriter.Write(new UsbMediaWriteRequest
            {
                TargetDisk = SelectedUsbDisk,
                StagingRoot = build.StagingRoot!,
                ConfirmPhrase = ConfirmPhrase.Trim(),
                WhatIf = false,
                SourcePath = SourceImagePath,
                RequiredBytes = requiredBytes,
            });

            if (!write.Succeeded)
            {
                StatusMessage = write.Error ?? "USB write failed.";
                MediaCreated = false;
                return;
            }

            MediaCreated = true;
            StatusMessage =
                $"USB media created (BM_BOOT=ESP; Explorer may hide boot volume). Profile image.path = {build.MediaImagePath}";
        }
        finally
        {
            CancelOpenSession();
            IsBusy = false;
            CreateMediaCommand.NotifyCanExecuteChanged();
            CancelCreateCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void CancelCreate()
    {
        CancelOpenSession();
        StatusMessage = "Cancelled — ISO mount released (if any).";
        IsBusy = false;
    }

    public void CancelOpenSession()
    {
        try
        {
            _openSession?.Dispose();
        }
        catch
        {
            // best-effort dismount
        }

        _openSession = null;
    }

    private bool CanCreateMedia() =>
        !IsBusy &&
        SelectedUsbDisk is not null &&
        !string.IsNullOrWhiteSpace(SourceImagePath) &&
        UsbTargetSelector.MatchesConfirmPhrase(SelectedUsbDisk, ConfirmPhrase);

    partial void OnConfirmPhraseChanged(string value) => CreateMediaCommand.NotifyCanExecuteChanged();

    private ProfileWizardInput BuildFallbackWizardInput()
    {
        // Profile for media: path rewritten by builder to volume:BAREMETAL_DATA\...
        // Engine type stays wim — never iso. Prefer resolved payload when session is open.
        var path = _openSession?.PayloadFullPath ?? SourceImagePath;
        return new ProfileWizardInput
        {
            Name = "studio-profile",
            ImagePath = path,
            ImageIndex = 1,
            ImageKind = "windows",
            ImageType = "wim",
            MinimumSizeGib = 32,
            PreferredSerial = null,
        };
    }

    private static bool IsFixturePayload(WindowsImageResolveSession session)
    {
        var ext = Path.GetExtension(session.PayloadFullPath).ToLowerInvariant();
        return ext is ".json" || session.Format is "json";
    }

    private static long DirSize(string root)
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                total += new FileInfo(file).Length;
            }
            catch
            {
                // ignore locked files during size estimate
            }
        }

        return total;
    }
}
