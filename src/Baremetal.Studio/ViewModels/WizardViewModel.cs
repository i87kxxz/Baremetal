using System.IO;
using Baremetal.PowerShellBridge;
using Baremetal.Shared.Disks;
using Baremetal.Shared.Imaging;
using Baremetal.Shared.Media;
using Baremetal.Shared.Profiles;
using Baremetal.PostProvision;
using Baremetal.Studio.Services;
using Baremetal.Studio.ViewModels.Pages;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Baremetal.Studio.ViewModels;

public partial class WizardViewModel : ObservableObject
{
    private readonly IProfileDocumentService _profiles;
    private readonly ThemeService _themeService;
    private readonly IWindowsImageResolver _windowsImageResolver;

    /// <summary>
    /// Live ISO-to-WIM/ESD resolve session. Held across Review / DryRun WhatIf so PlanOut can
    /// reference the mounted install.wim|esd. Disposed on source change, back from DryRun, or release.
    /// </summary>
    private WindowsImageResolveSession? _imageSession;

    private string? _imageSessionSourcePath;

    /// <summary>
    /// Engine runner used by DryRun WhatIf only. Studio never authorizes destructive provision.
    /// </summary>
    public IEngineProcessRunner EngineRunner { get; }

    public SourcePageViewModel SourcePage { get; }
    public EditionPageViewModel EditionPage { get; }
    public DiskPageViewModel DiskPage { get; }
    public LocaleAccountPageViewModel LocaleAccountPage { get; }
    public PostProvisionPageViewModel PostProvisionPage { get; }
    public ReviewPageViewModel ReviewPage { get; }
    public UsbMediaPageViewModel UsbMediaPage { get; }
    public DryRunPageViewModel DryRunPage { get; }

    public WizardViewModel(
        IImageInspector imageInspector,
        IDiskInventoryProvider diskInventory,
        IProfileDocumentService profileDocumentService,
        IEngineProcessRunner engineProcessRunner,
        IDryRunWhatIfService dryRunWhatIfService,
        IFilePickerService filePicker,
        ThemeService themeService,
        IWindowsImageResolver windowsImageResolver,
        IProvisioningMediaBuilder provisioningMediaBuilder,
        IUsbMediaWriter usbMediaWriter,
        IMediaProvider mediaProvider,
        IMediaTransferService mediaTransfer,
        IMicrosoftDownloadPageLauncher downloadPageLauncher,
        string? repositoryRoot = null)
    {
        _profiles = profileDocumentService ?? throw new ArgumentNullException(nameof(profileDocumentService));
        EngineRunner = engineProcessRunner ?? throw new ArgumentNullException(nameof(engineProcessRunner));
        ArgumentNullException.ThrowIfNull(dryRunWhatIfService);
        ArgumentNullException.ThrowIfNull(windowsImageResolver);
        ArgumentNullException.ThrowIfNull(provisioningMediaBuilder);
        ArgumentNullException.ThrowIfNull(usbMediaWriter);
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _windowsImageResolver = windowsImageResolver;

        var repoRoot = string.IsNullOrWhiteSpace(repositoryRoot)
            ? RepositoryRootLocator.Find()
            : Path.GetFullPath(repositoryRoot);

        SourcePage = new SourcePageViewModel(
            imageInspector,
            filePicker,
            mediaProvider,
            mediaTransfer,
            downloadPageLauncher);
        EditionPage = new EditionPageViewModel();
        DiskPage = new DiskPageViewModel(diskInventory);
        LocaleAccountPage = new LocaleAccountPageViewModel();
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "Catalog", "applications.json");
        if (!File.Exists(catalogPath)) catalogPath = Path.Combine(repoRoot, "src", "Baremetal.PostProvision", "Catalog", "applications.json");
        PostProvisionPage = new PostProvisionPageViewModel(new FileApplicationCatalog(catalogPath));
        ReviewPage = new ReviewPageViewModel();
        UsbMediaPage = new UsbMediaPageViewModel(
            diskInventory,
            windowsImageResolver,
            provisioningMediaBuilder,
            usbMediaWriter,
            _profiles,
            repoRoot);
        DryRunPage = new DryRunPageViewModel(dryRunWhatIfService, repoRoot);

        SourcePage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SourcePageViewModel.CanProceed)
                or nameof(SourcePageViewModel.ImagePath)
                or nameof(SourcePageViewModel.InspectSucceeded))
            {
                if (e.PropertyName is nameof(SourcePageViewModel.ImagePath))
                {
                    ReleaseImageSession();
                }

                NotifyNavigationChanged();
            }
        };

        EditionPage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditionPageViewModel.CanProceed)
                or nameof(EditionPageViewModel.SelectedEdition))
            {
                NotifyNavigationChanged();
            }
        };

        LocaleAccountPage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LocaleAccountPageViewModel.CanProceed))
            {
                NotifyNavigationChanged();
            }
        };

        CurrentStep = WizardStep.Source;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage))]
    [NotifyPropertyChangedFor(nameof(StepTitle))]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyPropertyChangedFor(nameof(IsLastStep))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    private WizardStep _currentStep;

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private string _profileName = "studio-profile";

    public object CurrentPage => CurrentStep switch
    {
        WizardStep.Source => SourcePage,
        WizardStep.Edition => EditionPage,
        WizardStep.Disk => DiskPage,
        WizardStep.LocaleAccount => LocaleAccountPage,
        WizardStep.PostProvision => PostProvisionPage,
        WizardStep.Review => ReviewPage,
        WizardStep.UsbMedia => UsbMediaPage,
        WizardStep.DryRun => DryRunPage,
        _ => SourcePage,
    };

    public string StepTitle => CurrentStep switch
    {
        WizardStep.Source => "1 · Source",
        WizardStep.Edition => "2 · Edition",
        WizardStep.Disk => "3 · Disk",
        WizardStep.LocaleAccount => "4 · Locale / Account",
        WizardStep.PostProvision => "5 · Applications",
        WizardStep.Review => "6 · Review",
        WizardStep.UsbMedia => "7 · USB Media",
        WizardStep.DryRun => "8 · Dry Run",
        _ => "Wizard",
    };

    public bool IsLastStep => CurrentStep == WizardStep.DryRun;

    public bool CanGoBack => CurrentStep > WizardStep.Source;

    public bool CanGoNext => CurrentStep switch
    {
        WizardStep.Source => SourcePage.CanProceed,
        WizardStep.Edition => EditionPage.CanProceed,
        WizardStep.Disk => DiskPage.CanProceed,
        WizardStep.LocaleAccount => LocaleAccountPage.CanProceed,
        WizardStep.PostProvision => PostProvisionPage.CanProceed,
        WizardStep.Review => ReviewPage.CanProceed,
        WizardStep.UsbMedia => UsbMediaPage.CanProceed,
        WizardStep.DryRun => false,
        _ => false,
    };

    /// <summary>Active resolve session (tests / diagnostics). Null when not held.</summary>
    public WindowsImageResolveSession? ActiveImageSession => _imageSession;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next()
    {
        if (!CanGoNext || IsLastStep)
        {
            return;
        }

        var next = CurrentStep + 1;
        EnterStep(next);
        CurrentStep = next;
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (!CanGoBack)
        {
            return;
        }

        if (CurrentStep == WizardStep.UsbMedia)
        {
            UsbMediaPage.CancelOpenSession();
        }

        // Leaving DryRun: mount no longer needed for PlanOut inspection.
        if (CurrentStep == WizardStep.DryRun)
        {
            ReleaseImageSession();
        }

        CurrentStep -= 1;
    }

    partial void OnIsDarkThemeChanged(bool value) => _themeService.Apply(value);

    public ProfileWizardInput BuildWizardInput()
    {
        var edition = EditionPage.SelectedEdition;
        var locale = LocaleAccountPage;
        var format = SourcePage.InspectedFormat;
        // Schema / engine only allow image.type = wim (covers .wim/.esd payloads).
        // ISO is an inspection convenience; image.path must be the resolved payload, never the ISO.
        var imageType = "wim";

        // Schema requires minimum_size_gib > 0. Prefer selected disk size; else a safe default.
        var minGib = DiskPage.SelectedDisk is { SizeGib: > 0 } disk
            ? Math.Max(1.0, Math.Floor(disk.SizeGib))
            : 32.0;

        var imagePath = ResolveProfileImagePath();

        var input = new ProfileWizardInput
        {
            Name = string.IsNullOrWhiteSpace(ProfileName) ? "studio-profile" : ProfileName.Trim(),
            ImagePath = imagePath,
            ImageIndex = edition?.Index >= 1 ? edition.Index : 1,
            ImageKind = format is "json" ? "synthetic" : "windows",
            ImageType = imageType,
            PreferredSerial = DiskPage.PreferredSerial,
            MinimumSizeGib = minGib,
            Hostname = NullIfWhiteSpace(locale.Hostname),
            Language = NullIfWhiteSpace(locale.Language),
            Region = NullIfWhiteSpace(locale.Region),
            Keyboard = NullIfWhiteSpace(locale.Keyboard),
            Timezone = NullIfWhiteSpace(locale.Timezone),
            UserName = NullIfWhiteSpace(locale.UserName),
            UserGroups = string.IsNullOrWhiteSpace(locale.UserName)
                ? null
                : new List<string> { "Administrators" },
            PasswordMode = string.IsNullOrWhiteSpace(locale.UserName)
                ? null
                : (NullIfWhiteSpace(locale.PasswordMode) ?? "generated"),
            PasswordOutput = string.IsNullOrWhiteSpace(locale.UserName)
                ? null
                : (NullIfWhiteSpace(locale.PasswordOutput) ?? "file"),
            PasswordDestination = string.IsNullOrWhiteSpace(locale.UserName)
                ? null
                : (NullIfWhiteSpace(locale.PasswordDestination) ?? "provisioning-media"),
            CreateLocalAccounts = string.IsNullOrWhiteSpace(locale.UserName) ? null : true,
            HideSupportedPages = true,
            CleanupUnattendSecrets = true,
        };

        // SecurePassword intentionally omitted — never mapped into profile/YAML.
        return input;
    }

    /// <summary>Creates the separate first-sign-in runner configuration; it is never added to profile YAML.</summary>
    public PostProvisionConfiguration BuildPostProvisionConfiguration(string stateRoot)
    {
        if (PostProvisionPage.SelectedApplicationIds.Count > 0 && string.IsNullOrWhiteSpace(LocaleAccountPage.UserName))
            throw new InvalidOperationException("Post-Provision applications require a configured local administrator.");
        return new PostProvisionConfiguration
        {
            ApplicationIds = PostProvisionPage.SelectedApplicationIds.ToList(),
            StatePath = Path.Combine(stateRoot, "post-provision-state.json"),
            LogPath = Path.Combine(stateRoot, "post-provision.log"),
        };
    }

    /// <summary>Writes the optional v0.4 configuration artifact; empty selections produce no artifact.</summary>
    public string? WritePostProvisionConfiguration(string outputDirectory)
    {
        var config = BuildPostProvisionConfiguration(outputDirectory);
        return PostProvisionConfigurationWriter.Write(config, outputDirectory);
    }

    public void RefreshReview()
    {
        try
        {
            var input = BuildWizardInput();
            _ = BuildPostProvisionConfiguration(Path.Combine(Path.GetTempPath(), "Baremetal", "PostProvision"));
            var profile = _profiles.Build(input);
            var yaml = _profiles.ToYaml(profile);
            var validation = _profiles.Validate(profile);

            ReviewPage.YamlPreview = yaml;
            ReviewPage.SummaryImagePath = input.ImagePath;
            ReviewPage.SummaryImageIndex = input.ImageIndex;
            ReviewPage.SummaryEditionName = EditionPage.SelectedEdition?.Name ?? string.Empty;
            ReviewPage.SummaryDiskSerial = input.PreferredSerial ?? string.Empty;
            ReviewPage.SummaryDiskDisplay = DiskPage.SelectedDiskDisplay;
            ReviewPage.SummaryHostname = input.Hostname ?? string.Empty;
            ReviewPage.SummaryLanguage = input.Language ?? string.Empty;
            ReviewPage.SummaryRegion = input.Region ?? string.Empty;
            ReviewPage.SummaryKeyboard = input.Keyboard ?? string.Empty;
            ReviewPage.SummaryTimezone = input.Timezone ?? string.Empty;
            ReviewPage.SummaryUserName = input.UserName ?? string.Empty;
            ReviewPage.SummaryPasswordMode = input.PasswordMode ?? string.Empty;
            ReviewPage.SummaryPasswordOutput = input.PasswordOutput ?? string.Empty;
            ReviewPage.ValidationMessage = validation.IsValid
                ? "Profile validates against schema."
                : "Validation issues: " + string.Join("; ", validation.Errors);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ReviewPage.YamlPreview = string.Empty;
            ReviewPage.ValidationMessage = "Image resolve failed: " + ex.Message;
        }

        NotifyNavigationChanged();
    }

    private void EnterStep(WizardStep step)
    {
        switch (step)
        {
            case WizardStep.Edition:
                EditionPage.SyncFrom(
                    SourcePage.Editions,
                    EditionPage.SelectedEdition?.Index);
                break;
            case WizardStep.Disk:
                if (DiskPage.Disks.Count == 0)
                {
                    DiskPage.LoadInventory();
                }

                break;
            case WizardStep.Review:
                RefreshReview();
                break;
            case WizardStep.UsbMedia:
                UsbMediaPage.Prepare(
                    SourcePage.ImagePath,
                    SourcePage.ContainedImageRelativePath,
                    BuildWizardInput());
                break;
            case WizardStep.DryRun:
                // Keep mount alive across WhatIf so PlanOut Image.Path exists on disk.
                RefreshDryRun();
                break;
        }
    }

    public void RefreshDryRun()
    {
        try
        {
            var input = BuildWizardInput();
            var profile = _profiles.Build(input);
            var yaml = _profiles.ToYaml(profile);
            DryRunPage.Prepare(yaml, input.PreferredSerial);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            DryRunPage.Prepare(
                "# image resolve failed — fix source before WhatIf\n",
                DiskPage.PreferredSerial);
            DryRunPage.StatusMessage = "Image resolve failed: " + ex.Message;
        }
    }

    /// <summary>
    /// Profile / PlanOut image.path: volume: media path after USB create, else resolved WIM/ESD payload.
    /// Never returns a raw .iso path.
    /// </summary>
    private string ResolveProfileImagePath()
    {
        if (!string.IsNullOrWhiteSpace(UsbMediaPage.LastMediaImagePath))
        {
            var mediaPath = UsbMediaPage.LastMediaImagePath!.Trim();
            var mediaIso = ImagePathContract.ValidateNotIso(mediaPath);
            if (mediaIso is not null)
            {
                throw new InvalidOperationException(mediaIso);
            }

            return mediaPath;
        }

        var session = EnsureImageSession();
        var payload = session.PayloadFullPath;
        var isoError = ImagePathContract.ValidateNotIso(payload);
        if (isoError is not null)
        {
            ReleaseImageSession();
            throw new InvalidOperationException(
                isoError + " The ISO mount did not expose sources\\install.wim or sources\\install.esd.");
        }

        return payload;
    }

    private WindowsImageResolveSession EnsureImageSession()
    {
        var source = SourcePage.ImagePath.Trim();
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new InvalidOperationException("Image source path is required.");
        }

        if (_imageSession is not null &&
            string.Equals(_imageSessionSourcePath, source, StringComparison.OrdinalIgnoreCase))
        {
            return _imageSession;
        }

        ReleaseImageSession();

        var resolve = _windowsImageResolver.Resolve(source);
        if (!resolve.Succeeded || resolve.Session is null)
        {
            throw new InvalidOperationException(resolve.Error ?? "Image resolve failed.");
        }

        _imageSession = resolve.Session;
        _imageSessionSourcePath = source;
        return _imageSession;
    }

    /// <summary>Dismount ISO (if held) and clear the resolve session.</summary>
    public void ReleaseImageSession()
    {
        try
        {
            _imageSession?.Dispose();
        }
        catch
        {
            // Best-effort dismount.
        }

        _imageSession = null;
        _imageSessionSourcePath = null;
    }

    private void NotifyNavigationChanged()
    {
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(CanGoBack));
        NextCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
