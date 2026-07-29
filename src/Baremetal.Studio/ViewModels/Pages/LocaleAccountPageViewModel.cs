using System.Security;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Baremetal.Studio.ViewModels.Pages;

/// <summary>
/// Locale + local account. PasswordBox value stays as <see cref="SecurePassword"/> in memory only;
/// profile YAML receives mode/output/destination (generated/file) — never plaintext.
/// </summary>
public partial class LocaleAccountPageViewModel : ObservableObject
{
    public static readonly string[] PasswordModes = ["generated", "prompt"];

    public static readonly string[] PasswordOutputs = ["file"];

    [ObservableProperty]
    private string _language = "en-US";

    [ObservableProperty]
    private string _region = "US";

    [ObservableProperty]
    private string _keyboard = "en-US";

    [ObservableProperty]
    private string _timezone = "UTC";

    [ObservableProperty]
    private string _hostname = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    private string _userName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceed))]
    private string _passwordMode = "generated";

    [ObservableProperty]
    private string _passwordOutput = "file";

    [ObservableProperty]
    private string _passwordDestination = "provisioning-media";

    /// <summary>
    /// In-memory only. Never copied into <c>ProfileWizardInput</c> or YAML.
    /// </summary>
    public SecureString? SecurePassword { get; private set; }

    public bool CanProceed
    {
        get
        {
            if (string.IsNullOrWhiteSpace(UserName))
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(PasswordMode);
        }
    }

    public void SetSecurePassword(SecureString? password)
    {
        SecurePassword?.Dispose();
        SecurePassword = password;
    }

    public void ClearSecurePassword()
    {
        SecurePassword?.Dispose();
        SecurePassword = null;
    }
}
