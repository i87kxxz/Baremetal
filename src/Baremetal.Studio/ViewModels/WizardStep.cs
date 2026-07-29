namespace Baremetal.Studio.ViewModels;

/// <summary>Ordered Baremetal Studio wizard pages.</summary>
public enum WizardStep
{
    Source = 0,
    Edition = 1,
    Disk = 2,
    LocaleAccount = 3,
    PostProvision = 4,
    Review = 5,
    UsbMedia = 6,
    DryRun = 7,
}
