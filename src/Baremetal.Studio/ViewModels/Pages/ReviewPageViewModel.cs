using CommunityToolkit.Mvvm.ComponentModel;

namespace Baremetal.Studio.ViewModels.Pages;

/// <summary>
/// Review summary + generated YAML preview. Password value is never included — mode/output only.
/// </summary>
public partial class ReviewPageViewModel : ObservableObject
{
    [ObservableProperty]
    private string _yamlPreview = string.Empty;

    [ObservableProperty]
    private string _summaryImagePath = string.Empty;

    [ObservableProperty]
    private int _summaryImageIndex = 1;

    [ObservableProperty]
    private string _summaryEditionName = string.Empty;

    [ObservableProperty]
    private string _summaryDiskSerial = string.Empty;

    [ObservableProperty]
    private string _summaryDiskDisplay = string.Empty;

    [ObservableProperty]
    private string _summaryHostname = string.Empty;

    [ObservableProperty]
    private string _summaryLanguage = string.Empty;

    [ObservableProperty]
    private string _summaryRegion = string.Empty;

    [ObservableProperty]
    private string _summaryKeyboard = string.Empty;

    [ObservableProperty]
    private string _summaryTimezone = string.Empty;

    [ObservableProperty]
    private string _summaryUserName = string.Empty;

    [ObservableProperty]
    private string _summaryPasswordMode = string.Empty;

    [ObservableProperty]
    private string _summaryPasswordOutput = string.Empty;

    [ObservableProperty]
    private string? _validationMessage;

    public bool CanProceed => !string.IsNullOrWhiteSpace(YamlPreview);

    /// <summary>
    /// Required summary field names for UX-safety checklist tests.
    /// </summary>
    public static IReadOnlyList<string> RequiredSummaryFields { get; } =
    [
        nameof(SummaryImagePath),
        nameof(SummaryImageIndex),
        nameof(SummaryEditionName),
        nameof(SummaryDiskSerial),
        nameof(SummaryDiskDisplay),
        nameof(SummaryHostname),
        nameof(SummaryLanguage),
        nameof(SummaryRegion),
        nameof(SummaryKeyboard),
        nameof(SummaryTimezone),
        nameof(SummaryUserName),
        nameof(SummaryPasswordMode),
        nameof(SummaryPasswordOutput),
        nameof(YamlPreview),
    ];
}
